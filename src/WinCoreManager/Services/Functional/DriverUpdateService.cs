using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services.Functional;

public sealed record InstalledDriver(string DeviceId, string Name, string Manufacturer, string Provider, string Version,
    string Inf, string HardwareId, bool? IsSigned, string? Signer);
public enum DriverRebootBehavior { Unknown, Never, Always, MayRequire }
public sealed record DriverCandidate(Guid Id, int Revision, string Title, string Manufacturer, string Provider,
    string HardwareId, string? Version, DateTime? DriverDate, DriverRebootBehavior Restart, bool? SignatureVerified = null);
public readonly record struct DriverIdentity(Guid Id, int Revision)
{
    internal bool IsValid => Id != Guid.Empty && Revision > 0;
    internal static DriverIdentity Of(DriverCandidate candidate) => new(candidate.Id, candidate.Revision);
}
public sealed record DriverSearch(IReadOnlyList<DriverCandidate> Candidates, bool Partial, bool? RestartPending,
    bool OfficialWindowsUpdate = false);
public sealed record DriverHistoryEntry(Guid Id, int Revision, string Title, DateTime Date, int Operation, int Result, int HResult,
    string? ClientApplicationId = null, DriverInstallState? ExecutionState = null, bool? RestartRequired = null,
    DriverInstallDetail? Detail = null, bool OfficialWindowsUpdate = false);
public sealed record DriverBackup(string Directory, IReadOnlyList<string> Exported, IReadOnlyList<string> Failed, bool Cancelled);
public sealed record DriverInstallPlan(IReadOnlyList<DriverCandidate> Candidates, IReadOnlyList<InstalledDriver> MatchingDrivers,
    IReadOnlyList<string> BackupEligibleInf, bool MayRequireRestart, bool ExecutorEnabled, bool ImpactVerified = false);

internal interface IDriverPlatform
{
    IReadOnlyList<InstalledDriver> Inventory(CancellationToken token);
    DriverSearch Search(CancellationToken token);
    IReadOnlyList<DriverHistoryEntry> History(CancellationToken token);
    Task<bool> ExportAsync(string inf, string directory, CancellationToken token);
    bool CanExport { get; }
}

internal sealed partial class DriverUpdateService(IDriverPlatform platform, string backupRoot, bool machineScoped = false)
{
    private readonly SemaphoreSlim _search = new(1);
    internal static bool InstallationEnabled => false;
    internal bool CanExport => platform.CanExport;
    private DriverInstallExecutor Executor => new(new FunctionalStateStore(backupRoot, machineScoped));

    internal async Task<DriverInstallAttempt?> InstallAsync(DriverInstallPlan plan, Func<DriverInstallPlan, bool> confirm,
        CancellationToken token)
    {
        if (!InstallationEnabled || platform is not WindowsDriverPlatform windows || !Environment.IsPrivilegedProcess ||
            !machineScoped)
            throw new InvalidOperationException("Driver installation is locked pending VM qualification.");
        var live = await InventoryAsync(token);
        if (!plan.ExecutorEnabled || !DriverInstallExecutor.HasSameImpact(plan, live) || !confirm(plan)) return null;
        return await Task.Run(() => Executor.Run(plan, live, _ => true,
            (operation, candidate, checkpoint, cancellation) =>
            {
                if (!DriverInstallExecutor.HasSameImpact(plan, windows.Inventory(cancellation), candidate))
                    return DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.ImpactChanged);
                return windows.InstallOfficial(operation, candidate,
                    () => DriverInstallExecutor.HasSameImpact(plan, windows.Inventory(cancellation), candidate), checkpoint, cancellation);
            }, () => windows.History(token), token), token);
    }

    internal Task<IReadOnlyList<InstalledDriver>> InventoryAsync(CancellationToken token) =>
        Task.Run(() => platform.Inventory(token), token);

    internal async Task<DriverSearch> SearchAsync(CancellationToken token)
    {
        await _search.WaitAsync(token);
        var worker = Task.Run(() =>
        {
            try { return platform.Search(token); }
            finally { _search.Release(); }
        }, CancellationToken.None);
        try { return await worker.WaitAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _ = worker.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }

    internal Task<IReadOnlyList<DriverHistoryEntry>> HistoryAsync(CancellationToken token) =>
        Task.Run(() => platform.History(token), token);

    internal Task<(IReadOnlyList<DriverHistoryEntry> Entries, bool Complete)> ReadHistorySnapshotAsync(CancellationToken token) =>
        Task.Run(() =>
        {
            bool complete = true;
            IReadOnlyList<DriverHistoryEntry> native = [];
            IReadOnlyList<DriverInstallAttempt> local = [];
            try { native = platform.History(token); }
            catch (Exception ex) when (DriverInstallExecutor.Expected(ex)) { complete = false; }
            try { if (!string.IsNullOrEmpty(backupRoot)) local = Executor.Read(); }
            catch (Exception ex) when (DriverInstallExecutor.Expected(ex)) { complete = false; }
            token.ThrowIfCancellationRequested();
            return (DriverInstallExecutor.MergeHistory(native, local), complete);
        }, token);

    internal static DriverInstallPlan Prepare(DriverSearch scan, IEnumerable<Guid> selection,
        IReadOnlyList<InstalledDriver> installed)
    {
        var ids = selection.Distinct().Take(101).ToArray();
        if (ids.Length is < 1 or > 100) throw new ArgumentException("Invalid driver selection.", nameof(selection));
        var options = scan.Candidates.Where(candidate => ids.Contains(candidate.Id)).ToArray();
        if (options.Length != ids.Length || options.Select(candidate => candidate.Id).Distinct().Count() != options.Length)
            throw new ArgumentException("Driver selection is absent or ambiguous.", nameof(selection));
        return PrepareExact(scan, options.Select(DriverIdentity.Of), installed);
    }

    internal static DriverInstallPlan PrepareExact(DriverSearch scan, IEnumerable<DriverIdentity> selection,
        IReadOnlyList<InstalledDriver> installed)
    {
        var ids = selection.Take(101).ToArray();
        if (ids.Length is < 1 or > 100 || ids.Any(id => !id.IsValid) || ids.Select(id => id.Id).Distinct().Count() != ids.Length)
            throw new ArgumentException("Invalid driver selection.", nameof(selection));
        var options = scan.Candidates.Where(candidate => ids.Contains(DriverIdentity.Of(candidate))).ToArray();
        if (options.Length != ids.Length || options.Select(DriverIdentity.Of).Distinct().Count() != ids.Length)
            throw new ArgumentException("Driver selection is absent or ambiguous.", nameof(selection));
        var matches = installed.Where(item => options.Any(option => Matches(option, item))).ToArray();
        var impactVerified = scan is { OfficialWindowsUpdate: true, Partial: false, RestartPending: false } &&
            options.All(option => option.SignatureVerified != false && option.Restart != DriverRebootBehavior.Unknown &&
                matches.Any(item => Matches(option, item)));
        return new(Array.AsReadOnly(options), Array.AsReadOnly(matches), Array.AsReadOnly(matches.Select(item => item.Inf)
            .Where(IsExportableInf).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()),
            options.Any(option => option.Restart != DriverRebootBehavior.Never), InstallationEnabled && impactVerified, impactVerified);
    }

    internal static bool Matches(DriverCandidate candidate, InstalledDriver driver) =>
        !string.IsNullOrWhiteSpace(candidate.HardwareId) && !string.IsNullOrWhiteSpace(driver.DeviceId) &&
        candidate.HardwareId.Equals(driver.HardwareId, StringComparison.OrdinalIgnoreCase);

    internal async Task<DriverBackup?> BackupAsync(IEnumerable<string> selection, Func<IReadOnlyList<string>, bool> confirm,
        CancellationToken token)
    {
        var ids = selection.Take(129).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (ids.Length is < 1 or > 128 || ids.Any(inf => !IsExportableInf(inf)))
            throw new ArgumentException("Select published OEM INF names.", nameof(selection));
        if (token.IsCancellationRequested || !platform.CanExport) return null;
        var live = await InventoryAsync(token);
        if (ids.Any(inf => !live.Any(item => item.Inf.Equals(inf, StringComparison.OrdinalIgnoreCase))) ||
            !confirm(Array.AsReadOnly(ids)) || token.IsCancellationRequested) return null;

        var destination = Path.Combine(backupRoot, Guid.NewGuid().ToString("N"));
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(backupRoot, create: true);
        if (machineScoped && !MachineUninstallPolicy.IsProtectedProgramFilesDirectory(backupRoot))
            throw new UnauthorizedAccessException("Driver backup directory is not administrator-controlled.");
        pins.Pin(destination, create: true);
        var exported = new List<string>();
        var failed = new List<string>();
        foreach (var id in ids)
        {
            if (token.IsCancellationRequested) break;
            var folder = Path.Combine(destination, Path.GetFileNameWithoutExtension(id));
            try
            {
                pins.Pin(folder, create: true);
                if (await platform.ExportAsync(id, folder, token) &&
                    Directory.EnumerateFiles(folder, "*.inf", new System.IO.EnumerationOptions
                    {
                        RecurseSubdirectories = true, MaxRecursionDepth = 5, AttributesToSkip = FileAttributes.ReparsePoint,
                    }).Any(StartupPaths.IsSafeFile))
                    exported.Add(id);
                else if (!token.IsCancellationRequested) failed.Add(id);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { failed.Add(id); }
        }
        var report = new DriverBackup(destination, exported.ToArray(), failed.ToArray(), token.IsCancellationRequested);
        StartupJournalFile.Save(Path.Combine(destination, "backup.json"), report, replace: false);
        return report;
    }

    internal static bool IsExportableInf(string? value) => value is not null && PublishedInf().IsMatch(value);

    [GeneratedRegex(@"\Aoem[0-9]{1,10}\.inf\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PublishedInf();
}

internal sealed partial class WindowsDriverPlatform(bool online = true) : IDriverPlatform
{
    private const string DriverCategory = "ebfc1fc5-71a4-4f7b-9aca-3b9a503104a0";
    public bool CanExport => Environment.IsPrivilegedProcess;

    public IReadOnlyList<InstalledDriver> Inventory(CancellationToken token)
    {
        using var query = new ManagementObjectSearcher(
            "SELECT DeviceID, DeviceName, Manufacturer, DriverProviderName, DriverVersion, InfName, HardWareID, IsSigned, Signer FROM Win32_PnPSignedDriver")
            { Options = { ReturnImmediately = true, Timeout = TimeSpan.FromSeconds(15) } };
        using var rows = query.Get();
        var result = new List<InstalledDriver>();
        foreach (ManagementBaseObject row in rows)
        {
            using (row)
            {
                token.ThrowIfCancellationRequested();
                string Read(string field) => row[field] as string ?? "";
                var id = Read("DeviceID");
                if (id.Length > 0)
                    result.Add(new(id, Read("DeviceName"), Read("Manufacturer"), Read("DriverProviderName"),
                        Read("DriverVersion"), Read("InfName"), Read("HardWareID"), row["IsSigned"] as bool?, Read("Signer")));
            }
        }
        return result;
    }

    public DriverSearch Search(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(4));
        using var com = new ComScope();
        dynamic session = CreateSession(com, "WinCore Manager");
        var searcher = CreateOfficialSearcher((object)session, com, online);
        dynamic result = SearchNative(searcher, DriverCriteria, com, token);
        var code = (int)result.ResultCode;
        if (code is not (2 or 3)) throw new InvalidOperationException($"Windows Update search result {code}.");
        dynamic updates = com.Own(result.Updates);
        var candidates = new List<DriverCandidate>();
        var count = (int)updates.Count;
        for (var i = 0; i < count; i++)
        {
            if (deadline.IsCancellationRequested)
            {
                token.ThrowIfCancellationRequested();
                throw new TimeoutException("Windows Update driver search timed out.");
            }
            using var item = new ComScope();
            dynamic update = item.Own(updates.Item(i));
            dynamic identity = item.Own(update.Identity);
            if (!Guid.TryParse((string)identity.UpdateID, out Guid id) ||
                !new DriverIdentity(id, (int)identity.RevisionNumber).IsValid) continue;
            string title = update.Title;
            var version = VersionSuffix().Match(title);
            candidates.Add(new(id, (int)identity.RevisionNumber, title, (string)update.DriverManufacturer,
                (string)update.DriverProvider, (string)update.DriverHardwareID, version.Success ? version.Value : null,
                (DateTime)update.DriverVerDate, ReadRestart(update, item)));
        }
        return new(candidates, code == 3 || candidates.Count != count, ReadPendingRestart(com), OfficialWindowsUpdate: online);
    }

    public IReadOnlyList<DriverHistoryEntry> History(CancellationToken token)
    {
        using var com = new ComScope();
        dynamic session = com.Create("Microsoft.Update.Session");
        dynamic searcher = com.Own(session.CreateUpdateSearcher());
        var remaining = Math.Min(1000, (int)searcher.GetTotalHistoryCount());
        var results = new List<DriverHistoryEntry>();
        for (var offset = 0; offset < remaining; offset += 100)
        {
            token.ThrowIfCancellationRequested();
            using var page = new ComScope();
            dynamic batch = page.Own(searcher.QueryHistory(offset, Math.Min(remaining - offset, 100)));
            for (int i = 0, count = batch.Count; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                using var entry = new ComScope();
                dynamic row = entry.Own(batch.Item(i));
                string? client = row.ClientApplicationID;
                var isDriver = IsDriverClient(client);
                if (!isDriver)
                {
                    dynamic categories = entry.Own(row.Categories);
                    for (int j = 0, categoryCount = categories.Count; j < categoryCount; j++)
                    {
                        dynamic category = entry.Own(categories.Item(j));
                        if (DriverCategory.Equals((string)category.CategoryID, StringComparison.OrdinalIgnoreCase))
                        { isDriver = true; break; }
                    }
                }
                if (!isDriver) continue;
                dynamic identity = entry.Own(row.UpdateIdentity);
                if (Guid.TryParse((string)identity.UpdateID, out Guid id))
                    results.Add(new(id, (int)identity.RevisionNumber, (string)row.Title,
                        DateTime.SpecifyKind((DateTime)row.Date, DateTimeKind.Utc), (int)row.Operation,
                        (int)row.ResultCode, (int)row.HResult, client, OfficialWindowsUpdate: (int)row.ServerSelection == WindowsUpdateServer));
            }
        }
        return results;
    }

    public async Task<bool> ExportAsync(string inf, string directory, CancellationToken token)
    {
        if (!CanExport || !DriverUpdateService.IsExportableInf(inf) || !StartupPaths.IsSafeDirectory(directory))
            return false;
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"))
        { WorkingDirectory = Environment.SystemDirectory };
        foreach (var value in new[] { "/export-driver", inf, directory }) start.ArgumentList.Add(value);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        var result = await ProcessRunner.RunAsync(start, cancellationToken: deadline.Token);
        return result is { ExitCode: 0, HasExitCode: true, Cancelled: false, Interrupted: false, StartFailed: false };
    }

    private static DriverRebootBehavior ReadRestart(dynamic update, ComScope com)
    {
        try
        {
            dynamic behavior = com.Own(update.InstallationBehavior);
            return (int)behavior.RebootBehavior switch
            { 0 => DriverRebootBehavior.Never, 1 => DriverRebootBehavior.Always, 2 => DriverRebootBehavior.MayRequire, _ => DriverRebootBehavior.Unknown };
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return DriverRebootBehavior.Unknown; }
    }

    private static bool? ReadPendingRestart(ComScope com)
    {
        try { return (bool)((dynamic)com.Create("Microsoft.Update.SystemInfo")).RebootRequired; }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }

    [GeneratedRegex(@"[0-9]+(?:\.[0-9]+){2,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionSuffix();


    private sealed class ComScope : IDisposable
    {
        private readonly List<object> _objects = [];
        public object Create(string progId) => Own(Activator.CreateInstance(Type.GetTypeFromProgID(progId, true)!)!);
        public object Own(object rcw)
        {
            _objects.Add(rcw);
            return rcw;
        }
        public void Dispose()
        {
            for (var i = _objects.Count - 1; i >= 0; i--)
                if (Marshal.IsComObject(_objects[i])) Marshal.ReleaseComObject(_objects[i]);
        }
    }
}
