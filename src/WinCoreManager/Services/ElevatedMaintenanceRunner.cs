using WinCoreManager.Localization;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Helpers;

namespace WinCoreManager.Services;

internal static class ElevatedMaintenanceRunner
{
    public static Task<ProcessRunResult> RunAsync(string executablePath, string arguments, Encoding encoding,
        Action<string>? onOutputLine, CancellationToken cancellationToken, WinGetProcessControl? control = null)
    {
        var tool = MaintenanceService.Tools.SingleOrDefault(candidate => candidate.RequiresElevation
            && string.Equals(candidate.SystemExecutable, executablePath, StringComparison.OrdinalIgnoreCase)
            && (candidate.Key == "chkdsk_scan"
                ? arguments.Length == 8 && char.IsAsciiLetter(arguments[0]) && arguments[1..] == ": /scan"
                  && MaintenanceService.IsValidDriveLetter(arguments[..1])
                : candidate.Arguments == arguments));
        if (tool is null)
        {
            return Task.FromResult(new ProcessRunResult
            {
                StartFailed = true,
                StartError = LocalizationService.Source("Message.TheProcessCouldNotBeStarted"),
            });
        }

        return Task.Run(() => RunCoreAsync(tool.SystemExecutable, arguments, cancellationToken, elevate: true,
            encoding, onOutputLine, control: control));
    }

    internal static async Task<ProcessRunResult> RunCoreAsync(
        string executablePath, string arguments, CancellationToken cancellationToken, bool elevate,
        Encoding? encoding = null, Action<string>? onOutputLine = null, ProcessObservationPolicy? observation = null,
        WinGetProcessControl? control = null)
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
        startInfo.ArgumentList.Add(BuildCommand(pipeName, completionMarker, executablePath, arguments,
            (encoding ?? NativeMethods.OemEncoding).CodePage));

        var stopwatch = Stopwatch.StartNew();
        cancellationToken.ThrowIfCancellationRequested();
        Process? started;
        try
        {
            if (!elevate) started = Process.Start(startInfo);
            else
            {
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
                    return new ProcessRunResult { Interrupted = true, HasExitCode = false, DurationMs = stopwatch.ElapsedMilliseconds };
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

        control?.CaptureRoot(process);
        // Observe the delegated tool without terminating the launcher or its children.
        using var captureDeadline = new CancellationTokenSource();
        await using var cancellationSignal = new CancellationSignal(controlPipe, process.Id, cancellationToken);
        var output = new List<string>();
        var capture = ReadOutputAsync(pipe, process.Id, output, onOutputLine, completionMarker, captureDeadline.Token);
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
        var cancelUnconfirmed = cancellationToken.IsCancellationRequested && !childCompleted;
        return new ProcessRunResult
        {
            ExitCode = observed.Exited ? process.ExitCode : -1,
            HasExitCode = observed.Exited,
            Interrupted = !observed.Exited || cancelUnconfirmed,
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
            TimeSpan? connectTimeout = null)
        {
            _pipe = pipe;
            Connection = AcceptAsync(pipe, (uint)processId, connectTimeout ?? TimeSpan.FromSeconds(30), _lifetime.Token);
            // A cancellation requested before the wrapper connects is still delivered once it does.
            _registration = cancellationToken.Register(static state => _ = ((CancellationSignal)state!).SendAsync(), this);
        }

        /// <summary>True once the expected wrapper PID is connected; false on timeout, disposal or failure.</summary>
        internal Task<bool> Connection { get; }

        /// <summary>Completes after the cancel request was written (or could not be).</summary>
        internal Task Sent { get; private set; } = Task.CompletedTask;

        private static async Task<bool> AcceptAsync(NamedPipeServerStream pipe, uint processId, TimeSpan timeout,
            CancellationToken lifetime)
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

    private static async Task<(bool Completed, bool Drained)> ReadOutputAsync(NamedPipeServerStream pipe, int processId, List<string> lines,
        Action<string>? onOutputLine, string completionMarker, CancellationToken cancellationToken)
    {
        while (true)
        {
            await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            if (GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var clientId) && clientId == (uint)processId)
            {
                break;
            }

            pipe.Disconnect();
        }

        using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        var drainedMarker = completionMarker + DrainedSuffix;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            // The authenticated wrapper emits exactly one terminal marker, after the tool exits.
            if (string.Equals(line, drainedMarker, StringComparison.Ordinal)) return (true, true);
            if (string.Equals(line, completionMarker, StringComparison.Ordinal)) return (true, false);
            lines.Add(line);
            onOutputLine?.Invoke(line);
        }
        return (false, false);
    }

    private static string BuildCommand(string pipeName, string completionMarker, string executablePath, string arguments, int codePage)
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
                                if ($signal -eq 'cancel') {
                                    try { if (-not $child.HasExited) { Stop-Process -Id $child.Id -Force } } catch { }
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
}
