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

namespace WinCoreManager.Services;

internal static class StandardWinGetWorker
{
    internal const string Option = "--winget-standard-worker";
    // The marker is never passed to Windows. The worker resolves the package alias as the desktop user.
    internal const string AliasMarker = "Microsoft.DesktopAppInstaller/winget.exe";
    private const int MaximumFrame = 8 * 1024 * 1024;
    private enum Signal : byte { Cancel = 1, StopBatch, Force, Detach }

    private sealed record Request(string[] Arguments, bool ExternalInstaller, int SettleMilliseconds, bool StreamOutput);
    private sealed record Response(string? Line = null, WinGetProcessIdentity? Root = null,
        WinGetProcessIdentity[]? Delegates = null, WinGetControlState? State = null, ProcessRunResult? Result = null,
        ControlledProcessState Controlled = ControlledProcessState.NotObserved,
        DelegatedProcessState Delegation = DelegatedProcessState.Possible, bool Restart = false);

    internal static Task<ProcessRunResult> RunAsync(ProcessStartInfo start, Action<string>? output,
        CancellationToken token, WinGetProcessControl? control, bool externalInstaller) =>
        Task.Run(() => RunCoreAsync(start, output, token, control, externalInstaller,
            WindowsSessionCapabilities.LaunchStandardWorker));

    internal static async Task<ProcessRunResult> RunCoreAsync(ProcessStartInfo start, Action<string>? output,
        CancellationToken token, WinGetProcessControl? control, bool externalInstaller, Func<string, string, Process> launch)
    {
        var dispatched = false;
        var nonce = Guid.NewGuid();
        try
        {
            token.ThrowIfCancellationRequested();
            var arguments = start.ArgumentList.ToArray();
            if (start.FileName != AliasMarker || !IsAllowed(arguments, externalInstaller))
                return Failure("UpdateOperation.UntrustedAppInstaller");
            var image = Environment.ProcessPath ?? throw new InvalidOperationException();
            using var child = launch(image,
                FormattableString.Invariant($"{Option} {Environment.ProcessId} {nonce:N}"));
            using var pipe = new NamedPipeClientStream(".", PipeName(nonce), PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                handshake.CancelAfter(TimeSpan.FromSeconds(5));
                await pipe.ConnectAsync(handshake.Token).ConfigureAwait(false);
                if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) || pid != child.Id || child.HasExited)
                    return Failure("UpdateOperation.StandardUserContextUnavailable");
            }

            token.ThrowIfCancellationRequested();
            control?.PersistLaunchIntent?.Invoke();
            token.ThrowIfCancellationRequested();
            var settle = Math.Clamp((int)(control?.DelegateSettleWindow.TotalMilliseconds ?? 0), 0, 120_000);
            var request = new Request(arguments, externalInstaller, settle, output is not null);
            dispatched = true;
            await WriteAsync(pipe, request, CancellationToken.None).ConfigureAwait(false);
            var sentCancel = false;
            var sentBatchStop = false;
            var sentDetach = false;
            while (true)
            {
                var next = ReadAsync<Response>(pipe, CancellationToken.None);
                while (!next.IsCompleted)
                {
                    if (token.IsCancellationRequested && !sentCancel) { sentCancel = true; await Send(Signal.Cancel).ConfigureAwait(false); }
                    if (control is { BatchStopRequested: true } && !sentBatchStop) { sentBatchStop = true; await Send(Signal.StopBatch).ConfigureAwait(false); }
                    if (control?.TakeForceRequest() == true) await Send(Signal.Force).ConfigureAwait(false);
                    if (control is { DetachRequested: true } && !sentDetach) { sentDetach = true; await Send(Signal.Detach).ConfigureAwait(false); }
                    await Task.WhenAny(next, Task.Delay(100)).ConfigureAwait(false);
                }
                var frame = await next.ConfigureAwait(false);
                if (frame.Line is { } line) output?.Invoke(line);
                if (control is not null)
                {
                    if (frame.Root is { Pid: > 0, Created: > 0 } root) control.RootIdentity = root;
                    if (frame.Delegates is { } delegates)
                    {
                        if (delegates.Length > 512 || delegates.Any(identity => identity is not { Pid: > 0, Created: > 0 }))
                            throw new InvalidDataException();
                        control.RememberJobMembers(delegates);
                    }
                    if (frame.State is { } state) control.State = state;
                }
                if (frame.Result is { } result) return RestoreResult(frame, result, control);
            }

            async Task Send(Signal signal)
            {
                try { await pipe.WriteAsync(new[] { (byte)signal }).ConfigureAwait(false); }
                catch (IOException) { /* The terminal response may already be buffered. */ }
            }
        }
        catch (Exception ex) when (IsTransportError(ex))
        {
            if (ex is not OperationCanceledException || !token.IsCancellationRequested)
                DiagnosticTrace.Operation("winget.standard-context", ex, dispatched ? "launch may have occurred" : "no WinGet request");
            return new()
            {
                StartFailed = !dispatched && !token.IsCancellationRequested, Cancelled = !dispatched && token.IsCancellationRequested,
                Interrupted = dispatched, HasExitCode = false,
                StartErrorCode = (ex as Win32Exception)?.NativeErrorCode,
                StartError = LocalizationService.Source(dispatched ? "UpdateOperation.PendingEvidence" : "UpdateOperation.StandardUserContextUnavailable"),
            };
        }
        finally { if (control is not null) control.State = WinGetControlState.Finished; }
    }

    internal static async Task<int> ServeAsync(string[] args, Func<string[], Action<string>?, CancellationToken,
        WinGetProcessControl?, bool, Task<ProcessRunResult>>? execute = null)
    {
        if (WindowsSessionCapabilities.IsAdministrator || args is not [Option, var parentValue, var nonceValue] ||
            !int.TryParse(parentValue, NumberStyles.None, CultureInfo.InvariantCulture, out var parent) || parent <= 0 ||
            !Guid.TryParseExact(nonceValue, "N", out var nonce) || nonce == Guid.Empty) return 1;
        try
        {
            using var pipe = new NamedPipeServerStream(PipeName(nonce), PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
            using var handshake = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            await pipe.WaitForConnectionAsync(handshake.Token).ConfigureAwait(false);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var peer) || peer != parent) return 1;
            var request = await ReadAsync<Request>(pipe, handshake.Token).ConfigureAwait(false);
            if (!IsAllowed(request.Arguments, request.ExternalInstaller) || request.SettleMilliseconds is < 0 or > 120_000)
                return 1;
            using var cancel = new CancellationTokenSource();
            using var finished = new CancellationTokenSource();
            var installId = ArgumentValue("--id");
            var installSource = ArgumentValue("--source");
            var control = request.ExternalInstaller ? new WinGetProcessControl
            {
                DetachOnCancellation = WinGetComponentCommands.IsMutation(request.Arguments),
                DelegateSettleWindow = TimeSpan.FromMilliseconds(request.SettleMilliseconds),
                IsPostInstallApp = WinGetPostInstallApp.For(installId, installSource),
                CheckPostInstallSurvivorsAsync = request.Arguments.Length > 0 && request.Arguments[0] == "install" &&
                    AppPackageIdentity.IsValid(installId, installSource)
                    ? async (active, ct) =>
                    {
                        if (active.Count == 0 || WinGetNative.WindowsInstallerBusy()) return false;
                        if (!active.All(identity => WinGetNative.IsSystemConsoleHost(identity) ||
                            WinGetPostInstallApp.IsInstalledApplicationProcess(identity)))
                            return false;
                        return await WinGetService.ConfirmInstalledForWorkerAsync(
                            new WinGetPackage { Id = installId, Name = installId, Source = installSource }, ct)
                            .ConfigureAwait(false);
                    }
                    : null,
                PersistRoot = root => SendFrame(new(Root: root)),
                PersistDelegates = delegates => SendFrame(new(Delegates: delegates)),
            } : null;
            var signals = ReceiveSignalsAsync(pipe, control, cancel, finished.Token);
            var run = (execute ?? ExecuteVerifiedAsync)(request.Arguments,
                request.StreamOutput ? line => SendFrame(new(Line: line)) : null, cancel.Token, control, request.ExternalInstaller);
            WinGetControlState? lastState = null;
            try
            {
                while (!run.IsCompleted)
                {
                    if (control is not null && lastState != control.State)
                    {
                        lastState = control.State;
                        SendFrame(new(State: lastState));
                    }
                    await Task.WhenAny(run, Task.Delay(100)).ConfigureAwait(false);
                }
                var result = await run.ConfigureAwait(false);
                SendFrame(new(Result: result, Controlled: result.Observation.ControlledProcesses,
                    Delegation: result.Observation.Delegation, Restart: result.RestartRequestedByInstaller));
                return 0;
            }
            finally
            {
                finished.Cancel();
                await signals.ConfigureAwait(false);
            }

            void SendFrame(Response frame)
            {
                // All messages have one writer at a time, including process callbacks.
                lock (pipe)
                {
                    try { WriteAsync(pipe, frame, CancellationToken.None).GetAwaiter().GetResult(); }
                    catch (IOException) { cancel.Cancel(); }
                }
            }

            string ArgumentValue(string name) => Array.IndexOf(request.Arguments, name) is var index &&
                index >= 0 && index < request.Arguments.Length - 1 ? request.Arguments[index + 1] : "";
        }
        catch (Exception ex) when (IsTransportError(ex)) { return 1; }
    }

    private static Task<ProcessRunResult> ExecuteVerifiedAsync(string[] arguments, Action<string>? output,
        CancellationToken token, WinGetProcessControl? control, bool externalInstaller)
    {
        if (WinGetComponentCommands.IsRegistration(arguments))
            return WinGetComponentCommands.RunRegistrationAsync(output, token, control);
        if (WinGetComponentCommands.IsPackageInstall(arguments))
            return WinGetComponentCommands.RunPackageInstallAsync(arguments[1], output, token, control);
        var path = WinGetService.ResolveExecutablePath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        return path is null ? Task.FromResult(Failure("UpdateOperation.UntrustedAppInstaller"))
            : WinGetService.RunVerifiedAsync(WinGetTrust.StartInfo(path, arguments), output, token, control, externalInstaller);
    }

    private static async Task ReceiveSignalsAsync(PipeStream pipe, WinGetProcessControl? control,
        CancellationTokenSource cancel, CancellationToken finished)
    {
        var buffer = new byte[1];
        try
        {
            while (await pipe.ReadAsync(buffer, finished).ConfigureAwait(false) != 0)
            {
                switch ((Signal)buffer[0])
                {
                    case Signal.Cancel: cancel.Cancel(); break;
                    case Signal.StopBatch: control?.RequestBatchStop(); break;
                    case Signal.Force: control?.RequestForce(); break;
                    case Signal.Detach: control?.RequestDetach(); break;
                    default: return;
                }
            }
            if (!finished.IsCancellationRequested) Disconnect();
        }
        catch (IOException) { Disconnect(); }
        catch (OperationCanceledException) when (finished.IsCancellationRequested) { }

        void Disconnect()
        {
            if (control is not null)
            {
                control.ObserverDisconnected = true;
                control.RequestBatchStop();
            }
            cancel.Cancel();
        }
    }

    internal static bool IsAllowed(string[] args, bool externalInstaller)
    {
        if (args is null || args.Length is < 1 or > 22 ||
            args.Any(value => string.IsNullOrEmpty(value) || value.Length > 1024 || value.Any(char.IsControl))) return false;
        if (args is ["--version"]) return !externalInstaller;
        if (WinGetComponentCommands.IsMutation(args)) return externalInstaller;
        if (args is ["source", "export", "--name", var name, "--disable-interactivity"])
            return !externalInstaller && WinGetTrust.IsAllowedSource(name);
        var verb = args[0];
        if (verb is not ("list" or "search" or "show" or "install" or "upgrade")) return false;
        var flags = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var index = 1; index < args.Length; index++)
        {
            var flag = args[index];
            string? value = null;
            if (flag is "--source" or "--id" or "--name" or "--count" or "--version" or "--location" or
                "--scope" or "--installer-type" or "--architecture" or "--override")
            {
                if (++index >= args.Length || args[index].StartsWith('-')) return false;
                value = args[index];
            }
            else if (flag is not ("--exact" or "--disable-interactivity" or "--accept-source-agreements" or
                "--accept-package-agreements" or "--include-unknown" or "--interactive" or "--no-upgrade" or
                "--silent" or "--skip-dependencies")) return false;
            if (!flags.TryAdd(flag, value)) return false;
        }
        if (flags.GetValueOrDefault("--source") is not { } source || !WinGetTrust.IsAllowedSource(source) ||
            !flags.ContainsKey("--disable-interactivity") || !flags.ContainsKey("--accept-source-agreements")) return false;
        var id = flags.GetValueOrDefault("--id");
        if (id is not null && (!AppPackageIdentity.IsValid(id, source) || !flags.ContainsKey("--exact"))) return false;
        if (flags.TryGetValue("--override", out var installerArgs) &&
            (id != "GitHub.cli" || source != "winget" || flags.GetValueOrDefault("--version") != "2.106.0" ||
                installerArgs is null || !installerArgs.StartsWith("/passive /norestart /l*v \"", StringComparison.Ordinal) ||
                !installerArgs.EndsWith("\\installer.log\"", StringComparison.Ordinal) || installerArgs.Count(c => c == '"') != 2))
            return false;
        var mutation = verb == "install" || verb == "upgrade" && id is not null;
        if (mutation != externalInstaller) return false;
        if (mutation)
            return id is not null && flags.ContainsKey("--accept-package-agreements") &&
                (verb == "install" ? flags.ContainsKey("--no-upgrade") : flags.ContainsKey("--version"));
        return flags.Keys.All(flag => flag is "--source" or "--id" or "--exact" or "--name" or "--count" or
            "--include-unknown" or "--disable-interactivity" or "--accept-source-agreements");
    }

    private static ProcessRunResult RestoreResult(Response frame, ProcessRunResult result, WinGetProcessControl? control)
    {
        var msi = result.HasExitCode && !result.Interrupted ? control?.MsiUpgrade?.Observe() : null;
        var restart = frame.Restart || msi == WinGetMsiResult.RestartRequired;
        var contract = !restart && !result.Cancelled && !result.Interrupted && result.HasExitCode && result.ExitCode == 0 &&
            frame is { Controlled: ControlledProcessState.Exited, Delegation: not DelegatedProcessState.KnownActive }
            ? msi == WinGetMsiResult.Exited ? WinGetCompletionContract.MsiTransaction
                : control?.MsixUpgrade?.VerifyRegistration() == true ? WinGetCompletionContract.MsixRegistration : WinGetCompletionContract.None
            : WinGetCompletionContract.None;
        return new()
        {
            ExitCode = result.ExitCode, HasExitCode = result.HasExitCode, StartFailed = result.StartFailed,
            StartError = result.StartError, StartErrorCode = result.StartErrorCode, Cancelled = result.Cancelled,
            Interrupted = result.Interrupted, Output = result.Output, Errors = result.Errors, DurationMs = result.DurationMs,
            Observation = new(frame.Controlled, frame.Delegation, contract), MsiResult = msi, RestartRequestedByInstaller = restart,
        };
    }

    private static ProcessRunResult Failure(string key) => new()
        { StartFailed = true, HasExitCode = false, StartError = LocalizationService.Source(key) };

    private static bool IsTransportError(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException or
        Win32Exception or InvalidOperationException or ArgumentException or OperationCanceledException or JsonException;

    private static string PipeName(Guid id) => $"WinCore.Manager.WinGet.{id:N}";

    private static async Task WriteAsync<T>(PipeStream pipe, T value, CancellationToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(value);
        if (payload.Length > MaximumFrame) throw new InvalidDataException();
        var length = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(length, payload.Length);
        await pipe.WriteAsync(length, token).ConfigureAwait(false);
        await pipe.WriteAsync(payload, token).ConfigureAwait(false);
    }

    private static async Task<T> ReadAsync<T>(PipeStream pipe, CancellationToken token)
    {
        var length = new byte[sizeof(int)];
        await pipe.ReadExactlyAsync(length, token).ConfigureAwait(false);
        var size = BinaryPrimitives.ReadInt32LittleEndian(length);
        if (size is <= 0 or > MaximumFrame) throw new InvalidDataException();
        var payload = new byte[size];
        await pipe.ReadExactlyAsync(payload, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(payload) ?? throw new InvalidDataException();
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
