using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services.Startup;

internal interface IElevatedStartupExecutor
{
    Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token);

    async Task<IReadOnlyList<StartupChangeResult>> ApplyBatchAsync(IReadOnlyList<StartupIntent> intents, CancellationToken token)
    {
        var results = new List<StartupChangeResult>(intents.Count);
        foreach (var intent in intents)
            results.Add(await SetEnabledAsync(intent.Entry, intent.Enabled, token));
        return results;
    }
}

internal sealed record StartupElevationRequest(
    StartupSource Source, string Id, string Name, string Location,
    string ExpectedFingerprint, StartupStatus ExpectedStatus, bool ExpectedStored, bool TargetEnabled);

internal sealed class ElevatedStartupRunner : IElevatedStartupExecutor
{
    internal const string WorkerOption = "--startup-worker";
    private const string PipePrefix = "WinCoreManager-Startup-";
    private const int MaxMessageBytes = 2 * 1024 * 1024;
    private const int MaxBatchEntries = 256;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static bool IsElevatableSource(StartupSource source) =>
        source is StartupSource.MachineRun64 or StartupSource.MachineRun32
            or StartupSource.CommonFolder or StartupSource.ScheduledTask;

    public async Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token) =>
        (await ApplyBatchAsync([new(expected, enabled)], token))[0];

    public async Task<IReadOnlyList<StartupChangeResult>> ApplyBatchAsync(IReadOnlyList<StartupIntent> intents, CancellationToken token)
    {
        if (intents.Count == 0) return [];
        if (token.IsCancellationRequested) return Repeat(StartupChangeStatus.Cancelled, "Message.TheChangeWasCanceledBeforeWriting");
        if (intents.Count > MaxBatchEntries || intents.Any(intent => !IsElevatableSource(intent.Entry.Source) ||
                intent.Entry.Fingerprint is null || !intent.Entry.CanChange))
            return Repeat(StartupChangeStatus.Protected, "Message.ThisEntryIsProtectedAgainstChanges");
        if (!ElevatedMaintenanceRunner.CanUseWinCoreWorker())
            return Repeat(StartupChangeStatus.AccessDenied, "Startup.ElevationUnavailable");

        var pipeName = $"{PipePrefix}{Guid.NewGuid():N}";
        await using var pipe = new NamedPipeServerStream(
            pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);

        var startInfo = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Environment.SystemDirectory,
        };
        startInfo.ArgumentList.Add(WorkerOption);
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(pipeName);

        Process? started;
        try
        {
            var launch = Task.Run(() => Process.Start(startInfo));
            try
            {
                started = await launch.WaitAsync(TimeSpan.FromMinutes(2), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                _ = launch.ContinueWith(completed =>
                {
                    if (completed.IsCompletedSuccessfully) completed.Result?.Dispose();
                    else _ = completed.Exception;
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return Repeat(StartupChangeStatus.Cancelled, "Message.TheChangeWasCanceledBeforeWriting");
            }
            catch (TimeoutException)
            {
                return Repeat(StartupChangeStatus.Cancelled, "Message.AdministratorApprovalWasCanceled");
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return Repeat(StartupChangeStatus.Cancelled, "Message.AdministratorApprovalWasCanceled");
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
        {
            return Repeat(StartupChangeStatus.Failed, "Message.CouldNotFinishChangingTheEntry");
        }

        using var process = started;
        if (process is null)
            return Repeat(StartupChangeStatus.Failed, "Message.CouldNotFinishChangingTheEntry");

        _ = process.SafeHandle;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(100));

        try
        {
            var connect = pipe.WaitForConnectionAsync(deadline.Token);
            var exit = process.WaitForExitAsync(deadline.Token);
            if (await Task.WhenAny(connect, exit).ConfigureAwait(false) != connect)
                return Repeat(StartupChangeStatus.Failed, "Message.CouldNotFinishChangingTheEntry");
            await connect.ConfigureAwait(false);

            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var clientPid) || clientPid != (uint)process.Id)
                return Repeat(StartupChangeStatus.Failed, "Message.CouldNotFinishChangingTheEntry");

            var requests = intents.Select(intent => new StartupElevationRequest(
                intent.Entry.Source, intent.Entry.Id, intent.Entry.Name, intent.Entry.Location,
                intent.Entry.Fingerprint!, intent.Entry.Status, intent.Entry.Stored, intent.Enabled)).ToArray();
            var response = await ExchangeBatchAsync(pipe, requests, deadline.Token).ConfigureAwait(false);
            try { await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            return response;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return Repeat(StartupChangeStatus.Cancelled, "Message.TheChangeWasCanceledBeforeWriting");
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is OperationCanceledException or InvalidDataException)
        {
            return Repeat(StartupChangeStatus.Failed, "Message.CouldNotFinishChangingTheEntry");
        }

        StartupChangeResult[] Repeat(StartupChangeStatus status, string key) =>
            Enumerable.Repeat(new StartupChangeResult(status, LocalizationService.Source(key)), intents.Count).ToArray();
    }

    // Once the whole request frame is written, the worker may apply it on its own deadline. A later cancellation,
    // timeout, disconnect or unreadable answer is therefore indeterminate, never "canceled before writing".
    // A failed write leaves an incomplete frame that the worker rejects, so it keeps the caller's pre-send handling.
    internal static async Task<StartupChangeResult[]> ExchangeBatchAsync(Stream pipe, StartupElevationRequest[] requests, CancellationToken token)
    {
        await WriteFrameAsync(pipe, requests, token).ConfigureAwait(false);
        try
        {
            if (await ReadFrameAsync<StartupChangeResult[]>(pipe, token).ConfigureAwait(false) is { } response &&
                response.Length == requests.Length && response.All(result => result is { Message: not null } && Enum.IsDefined(result.Status)))
                return response;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is OperationCanceledException or InvalidDataException) { }
        return Enumerable.Repeat(new StartupChangeResult(StartupChangeStatus.Unconfirmed,
            LocalizationService.Source("Startup.ElevatedChangeUnconfirmed")), requests.Length).ToArray();
    }

    internal static async Task<int> ServeWorkerAsync(string[] args)
    {
        if (!Environment.IsPrivilegedProcess || args is not [WorkerOption, var pidText, var pipeName]
            || !int.TryParse(pidText, NumberStyles.None, CultureInfo.InvariantCulture, out var parentPid) || parentPid <= 0
            || !ValidPipeName(pipeName))
            return 1;

        try
        {
            using var parent = Process.GetProcessById(parentPid);
            _ = parent.SafeHandle;
            using var current = Process.GetCurrentProcess();
            if (parent.SessionId != current.SessionId ||
                !string.Equals(parent.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                return 1;

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(95));
            await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid) || serverPid != (uint)parentPid)
                return 1;

            var requests = await ReadFrameAsync<StartupElevationRequest[]>(pipe, deadline.Token).ConfigureAwait(false);
            if (requests is null || requests.Length is < 1 or > MaxBatchEntries || requests.Any(request =>
                    request is null || !IsElevatableSource(request.Source) || string.IsNullOrWhiteSpace(request.Id)
                    || string.IsNullOrWhiteSpace(request.ExpectedFingerprint)) ||
                requests.Select(request => (request.Source, request.Id)).Distinct().Count() != requests.Length)
                return 1;
            var results = await ExecuteRealElevatedAsync(requests, deadline.Token).ConfigureAwait(false);
            await WriteFrameAsync(pipe, results, deadline.Token).ConfigureAwait(false);
            await pipe.FlushAsync(deadline.Token).ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is OperationCanceledException or InvalidOperationException or InvalidDataException)
        {
            return 1;
        }
    }

    internal static async Task<StartupChangeResult> ExecuteElevatedAsync(
        StartupElevationRequest request, IStartupInventory inventory, IStartupChanges changes, CancellationToken token)
    {
        if (!IsElevatableSource(request.Source) || string.IsNullOrWhiteSpace(request.Id)
            || string.IsNullOrWhiteSpace(request.ExpectedFingerprint))
            return new(StartupChangeStatus.Protected, LocalizationService.Source("Message.ThisEntryIsProtectedAgainstChanges"));

        var loaded = await inventory.LoadAsync(token).ConfigureAwait(false);
        return await ExecuteValidatedAsync(request, loaded, changes, token).ConfigureAwait(false);
    }

    private static async Task<StartupChangeResult> ExecuteValidatedAsync(StartupElevationRequest request,
        StartupInventoryResult loaded, IStartupChanges changes, CancellationToken token)
    {
        var live = loaded.Entries.SingleOrDefault(entry =>
            entry.Source == request.Source && entry.Id == request.Id);
        if (live is null)
            return new(StartupChangeStatus.Conflict, LocalizationService.Source("Message.TheEntryChangedIsInUseOrIs"));
        if (!live.CanChange)
            return new(StartupChangeStatus.Protected, live.Protection ?? LocalizationService.Source("Message.ThisEntryIsProtectedAgainstChanges"));
        if (live.Fingerprint != request.ExpectedFingerprint
            || live.Status != request.ExpectedStatus
            || live.Stored != request.ExpectedStored
            || !string.Equals(live.Location, request.Location, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(live.Name, request.Name, StringComparison.Ordinal))
            return new(StartupChangeStatus.Conflict, LocalizationService.Source("Message.TheEntryChangedIsInUseOrIs"));

        return await changes.SetEnabledAsync(live, request.TargetEnabled, token).ConfigureAwait(false);
    }

    private static async Task<StartupChangeResult[]> ExecuteRealElevatedAsync(StartupElevationRequest[] requests, CancellationToken token)
    {
        var registry = new WindowsStartupRegistry();
        var products = new WindowsStartupProductReader();
        var shortcuts = new WindowsStartupShortcutReader();
        var policy = new StartupPolicy(products);
        var approvalStore = new WindowsStartupApprovalStore(static () => false);
        var programFilesRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinCoreManager.StartupBackups");
        var localDataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager");
        var roamingRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinCoreManager", "StartupBackups");

        StartupRunSource MachineRun(StartupSource scope) => new(
            new WindowsStartupRunRegistry(scope, static () => false),
            registry, products, policy,
            new StartupRunBackups(Path.Combine(programFilesRoot, scope.ToString()), machineScoped: true), scope,
            new StartupRunBackups(Path.Combine(localDataRoot, "StartupRunBackups", scope.ToString())));

        var machine64 = MachineRun(StartupSource.MachineRun64);
        var machine32 = MachineRun(StartupSource.MachineRun32);
        var machineSources = new MachineStartupSources(machine64, machine32);
        var backups = new StartupBackupStore(roamingRoot);
        var folders = new StartupFolderSource(
            Environment.GetFolderPath(Environment.SpecialFolder.Startup, Environment.SpecialFolderOption.DoNotVerify),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup, Environment.SpecialFolderOption.DoNotVerify),
            registry, shortcuts, products, policy, backups, approvalStore,
            new FunctionalStateStore(Path.Combine(localDataRoot, "StartupFolderApproval")),
            new FunctionalStateStore(Path.Combine(programFilesRoot, "CommonFolderApproval"), machineScoped: true));
        var tasks = new StartupTaskSource(products, policy,
            new FunctionalStateStore(Path.Combine(localDataRoot, "StartupTaskBackups")),
            new FunctionalStateStore(Path.Combine(programFilesRoot, "Tasks"), machineScoped: true),
            static () => false);

        IStartupSource Source(StartupSource source) => source switch
        {
            StartupSource.MachineRun64 => machine64,
            StartupSource.MachineRun32 => machine32,
            StartupSource.CommonFolder => folders,
            StartupSource.ScheduledTask => tasks,
            _ => throw new InvalidOperationException("Unsupported elevated startup source."),
        };

        var inventory = await new StartupInventory(requests.Select(request => request.Source)
            .Distinct().Select(Source).ToArray()).LoadAsync(token).ConfigureAwait(false);
        var changes = new StartupChanges(folders, backups, new WindowsStartupFileMove(),
            NoOpHistoryService.Instance, run: null, machine: machineSources, tasks: tasks, elevated: null);
        var results = new StartupChangeResult[requests.Length];
        for (var index = 0; index < requests.Length; index++)
            results[index] = await ExecuteValidatedAsync(requests[index], inventory, changes, token).ConfigureAwait(false);
        return results;
    }

    private static bool ValidPipeName(string name) =>
        name.Length is > 24 and <= 80
        && name.StartsWith(PipePrefix, StringComparison.Ordinal)
        && name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-');

    private static async Task WriteFrameAsync<T>(Stream stream, T payload, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        if (bytes.Length > MaxMessageBytes) throw new InvalidDataException("Startup elevation payload exceeds limit.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
    }

    private static async Task<T?> ReadFrameAsync<T>(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxMessageBytes) throw new InvalidDataException("Invalid startup elevation frame length.");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(payload, JsonOptions);
    }

    private sealed class NoOpHistoryService : IHistoryService
    {
        public static NoOpHistoryService Instance { get; } = new();
        public Task AddAsync(HistoryRecord record) => Task.CompletedTask;
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) => Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) => Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => Task.FromResult(0);
        public Task<int> ClearAsync() => Task.FromResult(0);
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
}
