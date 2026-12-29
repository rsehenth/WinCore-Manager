using WinCoreManager.Localization;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Helpers;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services;

internal static class ElevatedMaintenanceRunner
{
    internal const string WorkerOption = "--maintenance-worker";

    public static Task<ProcessRunResult> RunAsync(string executablePath, string arguments, Encoding encoding,
        Action<string>? onOutputLine, CancellationToken cancellationToken, WinGetProcessControl? control = null,
        Action? onAwaitingAuthorization = null, Action? onStarted = null)
    {
        var tool = MaintenanceService.Tools.SingleOrDefault(candidate => candidate.RequiresElevation
            && string.Equals(candidate.SystemExecutable, executablePath, StringComparison.OrdinalIgnoreCase)
            && (candidate.Key == "chkdsk_scan"
                ? arguments.Length == 8 && char.IsAsciiLetter(arguments[0]) && arguments[1..] == ": /scan"
                  && MaintenanceService.IsValidDriveLetter(arguments[..1])
                : candidate.Key == MaintenanceService.DismRestoreHealthLocalKey
                    ? DismLocalSourceValidator.TryParseAndValidateArguments(arguments, out _)
                    : candidate.Arguments == arguments));
        // The PowerShell fallback cannot re-validate a file source after elevation, so that tool needs the WinCore worker.
        if (tool is null || tool.Key == MaintenanceService.DismRestoreHealthLocalKey && !CanUseWinCoreWorker())
        {
            return Task.FromResult(new ProcessRunResult
            {
                StartFailed = true,
                StartError = LocalizationService.Source("Message.TheProcessCouldNotBeStarted"),
            });
        }

        var extraArg = tool.Key switch
        {
            "chkdsk_scan" => arguments[..1],
            MaintenanceService.DismRestoreHealthLocalKey => arguments,
            _ => null,
        };
        return Task.Run(() => RunCoreAsync(tool.SystemExecutable, arguments, cancellationToken, elevate: true,
            encoding, onOutputLine, control: control, workerToolKey: CanUseWinCoreWorker() ? tool.Key : null,
            workerDrive: extraArg, terminateWorkerTool: tool.UserCancellable, observation: tool.UsesServicingStack ? ProcessObservationPolicy.Servicing : null,
            onAwaitingAuthorization: onAwaitingAuthorization, onStarted: onStarted));
    }

    internal static bool CanUseWinCoreWorker()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        var location = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var expected = Path.Combine(location, "WinCoreManager.exe");
        return string.Equals(path, expected, StringComparison.OrdinalIgnoreCase) &&
               ResidueFileGuard.ResolveLocalDirectory(location) is { } canonical &&
               string.Equals(canonical, location, StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task<ProcessRunResult> RunCoreAsync(
        string executablePath, string arguments, CancellationToken cancellationToken, bool elevate,
        Encoding? encoding = null, Action<string>? onOutputLine = null, ProcessObservationPolicy? observation = null,
        WinGetProcessControl? control = null, string? workerToolKey = null, string? workerDrive = null,
        Action? onAwaitingAuthorization = null, Action? onStarted = null, bool terminateWorkerTool = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // The elevated process writes only to a local pipe. It never reads requests from the UI
        // or opens a log path controlled by the non-elevated user.
        // The non-elevated integration test can run under Windows app-container isolation.
        var pipeName = (elevate ? string.Empty : @"LOCAL\") + $"WinCoreManager-{Guid.NewGuid():N}";
        var completionMarker = $"WinCoreManager-completed-{Guid.NewGuid():N}";
        // Windows grants write access to the creator and administrators by default, including
        // when UAC is approved with a different administrator account. Verify the client PID as well.
        await using var pipe = new NamedPipeServerStream(
            pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        // One-way control channel: an authenticated readiness byte, then an optional "cancel".
        await using var controlPipe = new NamedPipeServerStream(
            pipeName + "-ctl", PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

        var startInfo = workerToolKey is not null
            ? CreateWorkerStartInfo(Environment.ProcessPath!, Environment.ProcessId, pipeName, completionMarker, workerToolKey, workerDrive)
            : CreatePowerShellStartInfo(pipeName, completionMarker, executablePath, arguments,
                (encoding ?? NativeMethods.OemEncoding).CodePage, elevate, terminateWorkerTool);

        var stopwatch = Stopwatch.StartNew();
        cancellationToken.ThrowIfCancellationRequested();
        Process? started;
        try
        {
            if (!elevate)
            {
                started = Process.Start(startInfo);
            }
            else
            {
                onAwaitingAuthorization?.Invoke();
                var launch = Task.Run(() => Process.Start(startInfo));
                try { started = await launch.WaitAsync(TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false); }
                catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
                {
                    // The wrapper cannot start the tool without the pipe. Dispose any late launcher handle.
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    _ = launch.ContinueWith(completed =>
                    {
                        if (completed.IsCompletedSuccessfully) completed.Result?.Dispose();
                        else _ = completed.Exception;
                    }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    var canceledBeforeStart = cancellationToken.IsCancellationRequested;
                    return new ProcessRunResult
                    {
                        StartFailed = canceledBeforeStart,
                        Cancelled = canceledBeforeStart,
                        Interrupted = !canceledBeforeStart,
                        HasExitCode = false,
                        StartError = canceledBeforeStart ? LocalizationService.Source("Message.OperationCanceledBeforeItStarted") : null,
                        DurationMs = stopwatch.ElapsedMilliseconds,
                    };
                }
            }
        }
        catch (Win32Exception ex)
        {
            return new ProcessRunResult
            {
                Cancelled = ex.NativeErrorCode == 1223,
                StartFailed = true,
                StartErrorCode = ex.NativeErrorCode,
                StartError = ex.NativeErrorCode == 1223 ? LocalizationService.Source("Message.AdministratorApprovalWasCanceled") : ex.Message,
                DurationMs = stopwatch.ElapsedMilliseconds,
            };
        }

        using var process = started;
        if (process is null)
        {
            return new ProcessRunResult { StartFailed = true, StartError = LocalizationService.Source("Message.CouldNotStartMaintenanceWithAdministratorPrivileges") };
        }

        // Pin the launched identity until both pipes and the wait have completed.
        _ = process.SafeHandle;
        onStarted?.Invoke();
        control?.CaptureRoot(process);
        // Observe the delegated tool without terminating the launcher or its children.
        using var captureDeadline = new CancellationTokenSource();
        var outputConnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = new List<string>();
        var capture = ReadOutputAsync(pipe, process.Id, output, onOutputLine, completionMarker, outputConnected, captureDeadline.Token);
        await using var cancellationSignal = new CancellationSignal(controlPipe, process.Id, cancellationToken,
            outputConnection: outputConnected.Task);
        var diagnosticLines = new List<string>();
        var diagnostic = startInfo.RedirectStandardError
            ? ReadDiagnosticAsync(process.StandardError, diagnosticLines, captureDeadline.Token) : null;
        var observed = await ProcessRunner.ObserveExitAsync(process, observation ?? ProcessObservationPolicy.Maintenance,
            cancellationToken, control: control).ConfigureAwait(false);
        captureDeadline.CancelAfter(TimeSpan.FromSeconds(3));
        var errors = new List<string>();
        var childCompleted = false;
        var outputComplete = false;
        try
        {
            (childCompleted, outputComplete) = await capture.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            errors.Add(LocalizationService.Source("Message.CouldNotReadOutputFromTheAdministratorMaintenance"));
        }

        if (diagnostic is not null)
        {
            try
            {
                await diagnostic.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException)
            {
                outputComplete = false;
                errors.Add(LocalizationService.Source("Message.CouldNotReadOutputFromTheAdministratorMaintenance"));
            }
            errors.AddRange(diagnosticLines);
        }

        if (!observed.Exited) errors.Add(LocalizationService.Source("Message.ExternalProcessObservationEnded"));
        else if (cancellationToken.IsCancellationRequested)
            errors.Add(LocalizationService.Source("Message.CancellationRequestedTheCurrentStepFinishedBeforeMaintenance"));

        // A cancellation is only reported as such when the wrapper exited AND confirmed (completion
        // marker, written after WaitForExit) that the controlled tool ended. Otherwise the tool may
        // still be alive and the run stays Interrupted, never "cancelled".
        if (observed.Exited && !childCompleted)
            errors.Add(LocalizationService.Source("Message.ExternalProcessObservationEnded"));
        return new ProcessRunResult
        {
            ExitCode = observed.Exited ? process.ExitCode : -1,
            HasExitCode = observed.Exited,
            Interrupted = !observed.Exited || !childCompleted,
            Cancelled = observed.Exited && cancellationToken.IsCancellationRequested && childCompleted,
            Observation = new(!observed.Exited ? ControlledProcessState.Active :
                    childCompleted ? ControlledProcessState.Exited : ControlledProcessState.NotObserved,
                observed.DelegateActive ? DelegatedProcessState.KnownActive : DelegatedProcessState.Possible),
            Output = output,
            Errors = errors,
            OutputIncomplete = !outputComplete,
            DurationMs = stopwatch.ElapsedMilliseconds,
        };
    }

    /// <summary>
    /// Signals "cancel" to the elevated wrapper the moment the user cancels. The wrapper only
    /// ever stops the exact child process it started (by PID captured at spawn, never by name).
    /// If the wrapper never connects, or already exited, nothing is written.
    /// </summary>
    internal sealed class CancellationSignal : IAsyncDisposable
    {
        private static readonly byte[] ReadyMessage = [1];
        private static readonly byte[] CancelMessage = "cancel\r\n"u8.ToArray();
        private readonly NamedPipeServerStream _pipe;
        private readonly CancellationTokenSource _lifetime = new();
        private readonly CancellationTokenRegistration _registration;
        private int _sent;

        public CancellationSignal(NamedPipeServerStream pipe, int processId, CancellationToken cancellationToken,
            TimeSpan? connectTimeout = null, Task? outputConnection = null)
        {
            _pipe = pipe;
            Connection = AcceptAsync(pipe, (uint)processId, connectTimeout ?? TimeSpan.FromSeconds(30), _lifetime.Token, outputConnection);
            // A cancellation requested before the wrapper connects is still delivered once it does.
            _registration = cancellationToken.Register(static state => _ = ((CancellationSignal)state!).SendAsync(), this);
        }

        /// <summary>True once the expected wrapper PID is connected; false on timeout, disposal or failure.</summary>
        internal Task<bool> Connection { get; }

        /// <summary>Completes after the cancel request was written (or could not be).</summary>
        internal Task Sent { get; private set; } = Task.CompletedTask;

        private static async Task<bool> AcceptAsync(NamedPipeServerStream pipe, uint processId, TimeSpan timeout,
            CancellationToken lifetime, Task? outputConnection)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            deadline.CancelAfter(timeout);
            var ready = false;
            try
            {
                while (true)
                {
                    // Exactly one pending wait per pipe: timeout and disposal cancel the native wait itself
                    // instead of abandoning it and starting another on the same handle.
                    await pipe.WaitForConnectionAsync(deadline.Token).ConfigureAwait(false);
                    if (GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var clientId) && clientId == processId)
                    {
                        if (outputConnection is not null)
                            await outputConnection.WaitAsync(deadline.Token).ConfigureAwait(false);
                        await pipe.WriteAsync(ReadyMessage, deadline.Token).ConfigureAwait(false);
                        ready = true;
                        return true;
                    }
                    pipe.Disconnect(); // Wrong client: dropped before anything is transmitted.
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException
                                           or InvalidOperationException)
            {
                return false;
            }
            finally
            {
                if (!ready)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private Task SendAsync()
        {
            if (Interlocked.Exchange(ref _sent, 1) != 0) return Sent;
            return Sent = WriteAsync();
        }

        private async Task WriteAsync()
        {
            try
            {
                if (!await Connection.ConfigureAwait(false)) return;
                await _pipe.WriteAsync(CancelMessage, _lifetime.Token).ConfigureAwait(false);
                await _pipe.FlushAsync(_lifetime.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // The wrapper already exited or the pipe is gone; there is nothing to signal.
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _registration.DisposeAsync().ConfigureAwait(false);
            using var lifetime = _lifetime;
            _lifetime.Cancel();
            await Connection.ConfigureAwait(false);
            await Sent.ConfigureAwait(false);
        }
    }

    private static async Task ReadDiagnosticAsync(StreamReader reader, List<string> lines, CancellationToken token)
    {
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
            lines.Add(line);
    }

    private const string DrainedSuffix = "-drained";

    /// <summary>Waits for the one process that may use the pipe. Any other client is dropped before anything is transmitted.</summary>
    internal static async Task AcceptAsync(NamedPipeServerStream pipe, int processId, CancellationToken cancellationToken)
    {
        while (true)
        {
            await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            if (GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var clientId) && clientId == (uint)processId) return;
            pipe.Disconnect();
        }
    }

    private static async Task<(bool Completed, bool Drained)> ReadOutputAsync(NamedPipeServerStream pipe, int processId, List<string> lines,
        Action<string>? onOutputLine, string completionMarker, TaskCompletionSource connected, CancellationToken cancellationToken)
    {
        await AcceptAsync(pipe, processId, cancellationToken).ConfigureAwait(false);
        connected.TrySetResult();

        using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        var drainedMarker = completionMarker + DrainedSuffix;
        var truncated = false;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            // The authenticated wrapper emits exactly one terminal marker, after the tool exits.
            if (string.Equals(line, drainedMarker, StringComparison.Ordinal)) return (true, !truncated);
            if (string.Equals(line, completionMarker, StringComparison.Ordinal)) return (true, false);
            if (!MaintenanceProgressParser.IsTransientProgressLine(line))
            {
                if (lines.Count < ProcessRunner.MaintenanceCaptureLines) lines.Add(line);
                else truncated = true;
            }
            onOutputLine?.Invoke(line);
        }
        return (false, false);
    }

    private static ProcessStartInfo CreateWorkerStartInfo(string executablePath, int parentPid, string pipeName,
        string completionMarker, string toolKey, string? driveLetter)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = Environment.SystemDirectory,
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        startInfo.ArgumentList.Add(WorkerOption);
        using var parent = Process.GetCurrentProcess();
        startInfo.ArgumentList.Add(parentPid.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(parent.StartTime.ToFileTimeUtc().ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(pipeName);
        startInfo.ArgumentList.Add(completionMarker);
        startInfo.ArgumentList.Add(toolKey);
        if (!string.IsNullOrWhiteSpace(driveLetter)) startInfo.ArgumentList.Add(driveLetter);
        return startInfo;
    }

    private static ProcessStartInfo CreatePowerShellStartInfo(string pipeName, string completionMarker,
        string executablePath, string arguments, int codePage, bool elevate, bool terminateTool)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            WorkingDirectory = Environment.SystemDirectory,
            Verb = elevate ? "runas" : string.Empty,
            UseShellExecute = elevate,
            CreateNoWindow = !elevate,
            RedirectStandardError = !elevate,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-EncodedCommand");
        startInfo.ArgumentList.Add(BuildCommand(pipeName, completionMarker, executablePath, arguments, codePage, terminateTool));
        return startInfo;
    }

    internal static Task<int> ServeWorkerAsync(string[] args) => MaintenanceService.IsCurrentProcessElevated()
        ? ServeWorkerCoreAsync(args)
        : Task.FromResult(1);

    internal static async Task<int> ServeWorkerCoreAsync(string[] args,
        Func<MaintenanceToolDef, ProcessStartInfo, Action<string>?, Action<string>?, CancellationToken, Task<ProcessRunResult>>? execute = null)
    {
        if (args.Length is < 6 or > 7 || args[0] != WorkerOption ||
            !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var parentPid) || parentPid <= 0 ||
            !long.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var parentCreated) || parentCreated <= 0)
        {
            return 1;
        }

        var pipeName = args[3];
        var completionMarker = args[4];
        var toolKey = args[5];
        if (!IsValidPipeToken(pipeName, "WinCoreManager-") ||
            !IsValidPipeToken(completionMarker, "WinCoreManager-completed-"))
        {
            return 1;
        }

        var tool = MaintenanceService.Tools.SingleOrDefault(candidate => candidate.RequiresElevation && candidate.Key == toolKey);
        if (tool is null) return 1;

        string arguments;
        DismLocalSourceSelection? localSource = null;
        if (tool.Key == "chkdsk_scan")
        {
            if (args.Length != 7 || !MaintenanceService.IsValidDriveLetter(args[6])) return 1;
            arguments = $"{args[6].ToUpperInvariant()}: {tool.Arguments}";
        }
        else if (tool.Key == MaintenanceService.DismRestoreHealthLocalKey)
        {
            if (args.Length != 7 || !DismLocalSourceValidator.TryParseAndValidateArguments(args[6], out localSource)) return 1;
            arguments = args[6];
        }
        else
        {
            if (args.Length != 6) return 1;
            arguments = tool.Arguments;
        }

        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out,
            PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Anonymous);
        using var controlPipe = new NamedPipeClientStream(".", pipeName + "-ctl", PipeDirection.In,
            PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Anonymous);
        try
        {
            using var parentHandle = OpenVerifiedParent(parentPid, parentCreated);
            if (parentHandle is null) return 1;

            await pipe.ConnectAsync(10_000).ConfigureAwait(false);
            await controlPipe.ConnectAsync(10_000).ConfigureAwait(false);
            if (!IsServedBy(pipe, parentPid) || !IsServedBy(controlPipe, parentPid)) return 1;

            var ready = new byte[1];
            using var handshake = new CancellationTokenSource(10_000);
            if (await controlPipe.ReadAsync(ready, handshake.Token).ConfigureAwait(false) != 1 || ready[0] != 1 || WinGetNative.HasExited(parentHandle, out _))
                return 1;

            await using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            using var controlReader = new StreamReader(controlPipe, Encoding.UTF8, leaveOpen: true);
            var writeLock = new object();

            void WriteLineSafe(string line)
            {
                lock (writeLock)
                {
                    try { writer.WriteLine(line); }
                    catch (IOException) { }
                    catch (ObjectDisposedException) { }
                }
            }

            using var workerCts = new CancellationTokenSource();
            using var finishedCts = new CancellationTokenSource();
            var cancelWatch = WatchCancelAsync(controlReader, workerCts, finishedCts.Token);

            try
            {
                if (execute is null && !File.Exists(tool.SystemExecutable))
                {
                    WriteLineSafe(LocalizationService.Source("Message.TheExecutable0WasNotFoundOnThis", tool.SystemExecutable));
                    WriteLineSafe(completionMarker + DrainedSuffix);
                    return 1;
                }

                using var sourcePin = localSource is null ? null
                    : DismLocalSourceValidator.Pin(localSource, WindowsInstallationTarget.ReadCurrent());
                if (localSource is not null && sourcePin is null)
                {
                    WriteLineSafe(LocalizationService.Source("Maintenance.DismLocal.InvalidSource"));
                    WriteLineSafe(completionMarker + DrainedSuffix);
                    return 1;
                }

                var encoding = MaintenanceService.OutputEncoding(tool);
                var startInfo = new ProcessStartInfo
                {
                    FileName = tool.SystemExecutable,
                    WorkingDirectory = Environment.SystemDirectory,
                    Arguments = arguments,
                    StandardOutputEncoding = encoding,
                    StandardErrorEncoding = encoding,
                };

                var result = execute is not null
                    ? await execute(tool, startInfo, WriteLineSafe, WriteLineSafe, workerCts.Token).ConfigureAwait(false)
                    : await ProcessRunner.RunObservedAsync(
                        startInfo, WriteLineSafe, WriteLineSafe, workerCts.Token,
                        terminateOnCancellation: tool.UserCancellable,
                        observation: tool.UsesServicingStack ? ProcessObservationPolicy.Servicing : ProcessObservationPolicy.Maintenance,
                        usePseudoConsole: MaintenanceService.UsesPseudoConsole(tool)).ConfigureAwait(false);

                if (result.StartFailed && !string.IsNullOrWhiteSpace(result.StartError))
                    WriteLineSafe(result.StartError);

                if (result.HasExitCode && !result.Interrupted)
                    WriteLineSafe(result.OutputIncomplete ? completionMarker : completionMarker + DrainedSuffix);

                // The observation ended while the tool still runs: exiting would close its console and stop it.
                if (result.HeldConsole is { } held) await held.ConfigureAwait(false);
                return result.HasExitCode ? result.ExitCode : 1;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
            {
                WriteLineSafe(ex.Message);
                return 1;
            }
            finally
            {
                finishedCts.Cancel();
                try { await cancelWatch.ConfigureAwait(false); }
                catch { }
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or Win32Exception or ArgumentException or InvalidOperationException)
        {
            return 1;
        }
    }

    /// <summary>The WinCore process that started this worker, held open, or null when it is anything else.</summary>
    internal static SafeProcessHandle? OpenVerifiedParent(int parentPid, long parentCreated)
    {
        using var parent = Process.GetProcessById(parentPid);
        using var current = Process.GetCurrentProcess();
        var identity = new WinGetProcessIdentity((uint)parentPid, parentCreated);
        var handle = WinGetNative.OpenProcessForObservation(identity.Pid);
        if (!handle.IsInvalid && parent.SessionId == current.SessionId && WinGetNative.CaptureIdentity(handle, identity.Pid) == identity &&
            string.Equals(WinGetNative.ReadOriginalImage(identity), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return handle;
        handle.Dispose();
        return null;
    }

    internal static bool IsServedBy(NamedPipeClientStream pipe, int processId) =>
        GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) && server == (uint)processId;

    private static async Task WatchCancelAsync(StreamReader reader, CancellationTokenSource cancel, CancellationToken finished)
    {
        try
        {
            while (await reader.ReadLineAsync(finished).ConfigureAwait(false) is { } signal)
            {
                if (string.Equals(signal, "cancel", StringComparison.Ordinal))
                {
                    cancel.Cancel();
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Explicit cancel signal stops operations; pipe closure alone must not kill non-cancellable tools.
        }
    }

    internal static bool IsValidPipeToken(string value, string prefix) =>
        value.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(value.AsSpan(prefix.Length), "N", out _);

    private static string BuildCommand(string pipeName, string completionMarker, string executablePath, string arguments, int codePage, bool terminateTool)
    {
        static string Literal(string value) => "'" + value.Replace("'", "''") + "'";

        var controlPipeName = pipeName + "-ctl";
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', {{Literal(pipeName)}}, [IO.Pipes.PipeDirection]::Out,
                [IO.Pipes.PipeOptions]::None, [Security.Principal.TokenImpersonationLevel]::Anonymous)
            $ctl = [IO.Pipes.NamedPipeClientStream]::new('.', {{Literal(controlPipeName)}}, [IO.Pipes.PipeDirection]::In,
                [IO.Pipes.PipeOptions]::None, [Security.Principal.TokenImpersonationLevel]::Anonymous)
            try {
                $pipe.Connect(10000)
                $ctl.Connect(10000)
                # Do not start the tool until the server has accepted this wrapper's PID.
                $ready = [byte[]]::new(1)
                $handshake = $ctl.ReadAsync($ready, 0, 1)
                if ((-not $handshake.Wait(10000)) -or $handshake.GetAwaiter().GetResult() -ne 1 -or $ready[0] -ne 1) {
                    exit 1
                }
                $writer = [IO.StreamWriter]::new($pipe, [Text.Encoding]::UTF8)
                $writer.AutoFlush = $true
                $ctlReader = [IO.StreamReader]::new($ctl, [Text.Encoding]::UTF8)
                try {
                    $info = [Diagnostics.ProcessStartInfo]::new()
                    $info.FileName = {{Literal(executablePath)}}
                    $info.Arguments = {{Literal(arguments)}}
                    $info.WorkingDirectory = [Environment]::SystemDirectory
                    $info.UseShellExecute = $false
                    $info.CreateNoWindow = $true
                    $info.RedirectStandardOutput = $true
                    $info.RedirectStandardError = $true
                    $info.StandardOutputEncoding = [Text.Encoding]::GetEncoding({{codePage}})
                    $info.StandardErrorEncoding = $info.StandardOutputEncoding
                    $child = [Diagnostics.Process]::Start($info)
                    try {
                        $stdout = $child.StandardOutput.ReadLineAsync()
                        $stderr = $child.StandardError.ReadLineAsync()
                        $cancel = $ctlReader.ReadLineAsync()
                        $drain = $null
                        while ((-not $child.HasExited) -or ($null -ne $stdout) -or ($null -ne $stderr)) {
                            [Threading.Tasks.Task[]]$pending = @($stdout, $stderr, $cancel) -ne $null
                            if ($pending.Length -gt 0) { [void][Threading.Tasks.Task]::WaitAny($pending, 100) }
                            else { Start-Sleep -Milliseconds 100 }
                            if (($null -ne $stdout) -and $stdout.IsCompleted) {
                                $line = $stdout.GetAwaiter().GetResult()
                                if ($null -eq $line) { $stdout = $null }
                                else { $writer.WriteLine($line); $stdout = $child.StandardOutput.ReadLineAsync() }
                            }
                            if (($null -ne $stderr) -and $stderr.IsCompleted) {
                                $line = $stderr.GetAwaiter().GetResult()
                                if ($null -eq $line) { $stderr = $null }
                                else { $writer.WriteLine($line); $stderr = $child.StandardError.ReadLineAsync() }
                            }
                            if (($null -ne $cancel) -and $cancel.IsCompleted) {
                                $signal = $cancel.GetAwaiter().GetResult()
                                $cancel = $null
                                if ($signal -eq 'cancel' -and {{(terminateTool ? "$true" : "$false")}}) {
                                    try { if (-not $child.HasExited) { $child.Kill() } } catch { }
                                }
                            }
                            if ($child.HasExited) {
                                if ($null -eq $drain) { $drain = [Diagnostics.Stopwatch]::StartNew() }
                                if ($drain.ElapsedMilliseconds -ge 3000) { break }
                            }
                        }
                        $child.WaitForExit()
                        if (($null -eq $stdout) -and ($null -eq $stderr)) {
                            $writer.WriteLine({{Literal(completionMarker + DrainedSuffix)}})
                        } else {
                            $writer.WriteLine({{Literal(completionMarker)}})
                        }
                        exit $child.ExitCode
                    } finally {
                        $child.Dispose()
                    }
                } catch {
                    $writer.WriteLine($_.Exception.Message)
                    exit 1
                } finally {
                    $ctlReader.Dispose()
                    $writer.Dispose()
                }
            } catch {
                try { $writer.WriteLine($_.Exception.Message) } catch { }
                exit 1
            } finally {
                $ctl.Dispose()
                $pipe.Dispose()
            }
            """;
        return Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);
}
