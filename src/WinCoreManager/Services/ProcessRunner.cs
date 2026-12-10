using WinCoreManager.Localization;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services;

public sealed class ProcessRunResult
{
    public int ExitCode { get; init; }

    public bool Cancelled { get; init; }
    public bool Interrupted { get; init; }
    public bool HasExitCode { get; init; } = true;
    internal ExternalProcessObservation Observation { get; init; }
    internal WinGetMsiResult? MsiResult { get; init; }
    internal bool RestartRequestedByInstaller { get; init; }
    internal string? InstallerFailureDetail { get; set; }

    /// <summary>True quando o processo nem chegou a iniciar (ex.: UAC recusado, exe ausente).</summary>
    public bool StartFailed { get; init; }

    public string? StartError { get; init; }

    /// <summary>Código nativo do Win32Exception quando o processo não pôde ser iniciado (ex.: 5 = acesso negado).</summary>
    public int? StartErrorCode { get; init; }

    public List<string> Output { get; init; } = new();

    public List<string> Errors { get; init; } = new();

    internal bool OutputIncomplete { get; init; }

    /// <summary>Set when the observation ended while a ConPTY tool still ran: completes once that tool exits and its console closes.</summary>
    internal Task? HeldConsole { get; init; }

    public long DurationMs { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string FullOutput => string.Join(Environment.NewLine, Output.Concat(Errors));
}

/// <summary>
/// Executa processos externos de forma controlada: captura de saída,
/// observação com prazo e encerramento opcional do processo iniciado diretamente.
/// Nenhum argumento de usuário é montado aqui — os chamadores usam
/// definições fixas (allowlist) desta aplicação.
/// </summary>
public static partial class ProcessRunner
{
    public static Task<ProcessRunResult> RunAsync(
        ProcessStartInfo startInfo,
        Action<string>? onOutputLine = null,
        Action<string>? onErrorLine = null,
        CancellationToken cancellationToken = default,
        bool terminateOnCancellation = true,
        Action? onStarted = null,
        ProcessObservationPolicy? observation = null) =>
        RunObservedAsync(startInfo, onOutputLine, onErrorLine, cancellationToken, terminateOnCancellation, onStarted, observation);

    internal static async Task<ProcessRunResult> RunObservedAsync(
        ProcessStartInfo startInfo, Action<string>? onOutputLine, Action<string>? onErrorLine,
        CancellationToken cancellationToken, bool terminateOnCancellation, Action? onStarted = null,
        ProcessObservationPolicy? observation = null, WinGetProcessControl? control = null,
        bool usePseudoConsole = false, Action? onDelegatedWait = null)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new ProcessRunResult { Cancelled = true, StartFailed = true, StartError = LocalizationService.Source("Message.OperationCanceledBeforeItStarted") };
        }
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;

        var output = new List<string>();
        var errors = new List<string>();
        var locker = new object();
        var captureTruncated = false;

        void AppendLine(List<string> target, string? text, Action<string>? callback)
        {
            if (text is null) return;
            var formatted = observation?.IsMaintenance == true || observation == ProcessObservationPolicy.Uninstall
                ? text : text.TrimEnd();
            if (observation?.IsMaintenance != true || !MaintenanceProgressParser.IsTransientProgressLine(formatted))
            {
                lock (locker)
                {
                    if (observation?.IsMaintenance == true && target.Count >= MaintenanceCaptureLines)
                        captureTruncated = true;
                    else
                        target.Add(formatted);
                }
            }

            callback?.Invoke(formatted);
        }

        var stopwatch = Stopwatch.StartNew();

        using var process = new Process { StartInfo = startInfo };
        SafeProcessHandle? ownedHandle = null;
        WinGetNative.WinGetPseudoConsole? pseudoConsole = null;
        SafeFileHandle? pseudoOut = null;
        var conPtyPid = 0;

        try
        {
            var started = false;
            try
            {
                if (usePseudoConsole && WinGetNative.TryStartPseudoConsole(
                    startInfo, out ownedHandle, out conPtyPid, out pseudoOut, out pseudoConsole))
                {
                    started = true;
                }
                else
                {
                    started = process.Start();
                }

                if (!started)
                {
                    return new ProcessRunResult { StartFailed = true, StartError = LocalizationService.Source("Message.TheProcessDidNotStart") };
                }
            }
            catch (Win32Exception ex)
            {
                stopwatch.Stop();
                return new ProcessRunResult
                {
                    StartFailed = true,
                    StartError = ex.Message,
                    StartErrorCode = ex.NativeErrorCode,
                    DurationMs = stopwatch.ElapsedMilliseconds,
                };
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                stopwatch.Stop();
                return new ProcessRunResult
                {
                    StartFailed = true,
                    StartError = ex.Message,
                    DurationMs = stopwatch.ElapsedMilliseconds,
                };
            }

            if (ownedHandle is not null) control?.CaptureRoot(ownedHandle, conPtyPid);
            else control?.CaptureRoot(process);
            onStarted?.Invoke();
            pseudoConsole?.Resume();

            var maxLineLength = observation?.IsMaintenance == true ? 4096 : 1_048_576;
            var truncated = false;
            var holdConsole = false;
            using var drain = new CancellationTokenSource();
            var reads = pseudoOut is not null
                ? ReadPseudoConsoleAsync(pseudoOut, line => AppendLine(output, line, onOutputLine), drain.Token)
                : Task.WhenAll(
                    ReadPipeLinesAsync(process.StandardOutput, line => AppendLine(output, line, onOutputLine), drain.Token, maxLineLength,
                        () => truncated = true),
                    ReadPipeLinesAsync(process.StandardError, line => AppendLine(errors, line, onErrorLine), drain.Token, maxLineLength,
                        () => truncated = true));

            var policy = observation ?? ProcessObservationPolicy.Direct;
            var settle = observation == ProcessObservationPolicy.Uninstall;
            var observed = ownedHandle is not null
                ? await ObserveExitAsync(ownedHandle, policy, cancellationToken, terminateOnCancellation, control, settle, onDelegatedWait).ConfigureAwait(false)
                : await ObserveExitAsync(process, policy, cancellationToken, terminateOnCancellation, control, settle, onDelegatedWait).ConfigureAwait(false);

            if (pseudoConsole is not null)
            {
                if (observed.Exited)
                {
                    // Closing the pseudoconsole lets conhost flush any buffered VT output and signal EOF on pseudoOut.
                    pseudoConsole.BeginClose();
                    drain.CancelAfter(TimeSpan.FromSeconds(3));
                }
                else
                {
                    drain.Cancel();
                    // Closing a ConPTY terminates the processes attached to it. A tool that was not asked to stop keeps
                    // its console (drained, output discarded) until it exits on its own.
                    holdConsole = !observed.TerminationRequested;
                }
            }
            else
            {
                drain.CancelAfter(TimeSpan.FromSeconds(3));
            }

            var outputIncomplete = false;
            try
            {
                await reads.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (drain.IsCancellationRequested)
            {
                if (observed.Exited)
                {
                    outputIncomplete = true;
                    errors.Add(LocalizationService.Source("Message.ProcessOutputDrainTimeout"));
                }
            }
            catch (Exception ex) when (ex is IOException or Win32Exception)
            {
                outputIncomplete = true;
                errors.Add(ex.Message);
            }
            // A cut line is not the tool's output: callers must not read it as a complete result.
            if (truncated || captureTruncated) outputIncomplete = true;
            if (!observed.Exited)
                errors.Add(LocalizationService.Source("Message.ExternalProcessObservationEnded"));

            stopwatch.Stop();
            Task? heldConsole = null;
            if (holdConsole)
            {
                heldConsole = HoldPseudoConsoleUntilExitAsync(ownedHandle!, pseudoConsole!, pseudoOut!);
                ownedHandle = null;
                pseudoConsole = null;
            }

            var exitCode = !observed.Exited ? -1
                : ownedHandle is not null ? (WinGetNative.HasExited(ownedHandle, out var code) ? code : -1)
                : process.ExitCode;

            return new ProcessRunResult
            {
                ExitCode = exitCode,
                HasExitCode = observed.Exited,
                Interrupted = !observed.Exited,
                Observation = new(observed.Exited ? ControlledProcessState.Exited : ControlledProcessState.Active,
                    observed.DelegateActive ? DelegatedProcessState.KnownActive : DelegatedProcessState.Possible),
                Cancelled = observed.Exited && observed.TerminationRequested,
                Output = output,
                Errors = errors,
                OutputIncomplete = outputIncomplete,
                HeldConsole = heldConsole,
                DurationMs = stopwatch.ElapsedMilliseconds,
            };
        }
        finally
        {
            pseudoConsole?.Dispose();
            ownedHandle?.Dispose();
        }
    }

    // shortcut: the console lives only as long as this process; the elevated worker awaits HeldConsole before exiting.
    private static async Task HoldPseudoConsoleUntilExitAsync(SafeProcessHandle process,
        WinGetNative.WinGetPseudoConsole console, SafeFileHandle output)
    {
        using var stop = new CancellationTokenSource();
        var discard = ReadPseudoConsoleAsync(output, static _ => { }, stop.Token);
        try { await WinGetNative.WaitForExitAsync(process, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
        finally
        {
            stop.Cancel();
            try { await discard.ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or Win32Exception) { }
            try { console.Dispose(); }
            finally { process.Dispose(); }
        }
    }

    internal const int MaintenanceCaptureLines = 4096;

    private static async Task ReadPipeLinesAsync(StreamReader stream, Action<string> onLine, CancellationToken token, int maxLineLength = 4096,
        Action? onTruncated = null)
    {
        var buffer = new char[4096];
        var line = new StringBuilder(256);
        var lastWasCr = false;
        var cut = false;

        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (read == 0) break;

            for (var index = 0; index < read; index++)
            {
                var ch = buffer[index];
                if (ch == '\r')
                {
                    onLine(line.ToString());
                    line.Clear();
                    lastWasCr = true;
                }
                else if (ch == '\n')
                {
                    if (lastWasCr)
                    {
                        lastWasCr = false;
                        continue;
                    }
                    onLine(line.ToString());
                    line.Clear();
                }
                else if (ch == '\b')
                {
                    lastWasCr = false;
                    if (line.Length > 0) line.Length--;
                }
                else
                {
                    lastWasCr = false;
                    if (line.Length < maxLineLength) line.Append(ch);
                    else if (!cut)
                    {
                        cut = true;
                        onTruncated?.Invoke();
                    }
                }
            }
        }

        if (line.Length > 0) onLine(line.ToString());
    }

    private static async Task ReadPseudoConsoleAsync(SafeFileHandle pipe, Action<string> onLine, CancellationToken token)
    {
        var bytes = new byte[8192];
        var chars = new char[8193];
        var decoder = Encoding.UTF8.GetDecoder();
        var terminal = new PseudoConsoleTerminal(onLine);
        var idleSince = 0L;

        while (!token.IsCancellationRequested)
        {
            var count = WinGetNative.ReadAvailable(pipe, bytes);
            if (count == 0)
            {
                if (terminal.HasPendingRow)
                {
                    if (idleSince == 0) idleSince = Stopwatch.GetTimestamp();
                    else if (Stopwatch.GetElapsedTime(idleSince) >= TimeSpan.FromMilliseconds(150))
                    {
                        terminal.FlushPendingRow();
                        idleSince = 0;
                    }
                }
                await Task.Delay(20, token).ConfigureAwait(false);
                continue;
            }

            idleSince = 0;
            var eof = count < 0;
            var decoded = decoder.GetChars(bytes.AsSpan(0, Math.Max(0, count)), chars, flush: eof);
            terminal.Write(chars.AsSpan(0, decoded));
            if (eof) break;
        }

        terminal.FlushAll();
    }

    internal sealed class PseudoConsoleTerminal
    {
        private const int Rows = 30;
        private const int Cols = 240;

        private readonly Action<string> _onLine;
        private readonly char[,] _cells = new char[Rows, Cols];
        private readonly bool[] _dirty = new bool[Rows];
        private readonly string[] _lastEmitted = new string[Rows];
        private readonly StringBuilder _csi = new(32);
        private int _row;
        private int _col;
        private int _state; // 0=normal, 1=esc, 2=csi, 3=osc, 4=oscEsc

        internal PseudoConsoleTerminal(Action<string> onLine)
        {
            _onLine = onLine;
            ClearAllCells();
        }

        internal bool HasPendingRow => _dirty[_row];

        internal void FlushPendingRow() => EmitRow(_row);

        internal void FlushAll()
        {
            for (var row = 0; row < Rows; row++)
            {
                if (_dirty[row]) EmitRow(row);
            }
        }

        internal void Write(ReadOnlySpan<char> text)
        {
            foreach (var ch in text)
            {
                switch (_state)
                {
                    case 0:
                        if (ch == '\x1b') { _state = 1; }
                        else if (ch == '\r') { EmitRow(_row); _col = 0; }
                        else if (ch == '\n') { EmitRow(_row); MoveToNextLine(); }
                        else if (ch == '\b') { if (_col > 0) _col--; }
                        else if (ch >= ' ' || ch == '\t')
                        {
                            if (_col >= Cols)
                            {
                                EmitRow(_row);
                                MoveToNextLine();
                            }
                            _cells[_row, _col] = ch == '\t' ? ' ' : ch;
                            _dirty[_row] = true;
                            _col++;
                        }
                        break;
                    case 1:
                        if (ch == '[') { _state = 2; _csi.Clear(); }
                        else if (ch == ']') { _state = 3; }
                        else if (ch != '\x1b') { _state = 0; }
                        break;
                    case 2:
                        if (ch is >= '@' and <= '~')
                        {
                            _state = 0;
                            ApplyCsi(ch);
                        }
                        else if (_csi.Length < 64)
                        {
                            _csi.Append(ch);
                        }
                        break;
                    case 3:
                        if (ch == '\x07') _state = 0;
                        else if (ch == '\x1b') _state = 4;
                        break;
                    case 4:
                        _state = ch is '\\' or '\x07' ? 0 : ch == '\x1b' ? 4 : 3;
                        break;
                }
            }
        }

        private void ApplyCsi(char finalChar)
        {
            switch (finalChar)
            {
                case 'H' or 'f':
                {
                    var (r, c) = ParsePosition(_csi);
                    var targetRow = Math.Clamp(r - 1, 0, Rows - 1);
                    var targetCol = Math.Clamp(c - 1, 0, Cols - 1);
                    if (targetRow != _row || (targetCol == 0 && _col > 0)) EmitRow(_row);
                    _row = targetRow;
                    _col = targetCol;
                    break;
                }
                case 'G':
                {
                    var targetCol = Math.Clamp(ParseFirstInt(_csi, 1) - 1, 0, Cols - 1);
                    if (targetCol == 0 && _col > 0) EmitRow(_row);
                    _col = targetCol;
                    break;
                }
                case 'A':
                {
                    var count = Math.Max(1, ParseFirstInt(_csi, 1));
                    EmitRow(_row);
                    _row = Math.Max(0, _row - count);
                    break;
                }
                case 'B' or 'E':
                {
                    var count = Math.Max(1, ParseFirstInt(_csi, 1));
                    EmitRow(_row);
                    _row = Math.Min(Rows - 1, _row + count);
                    if (finalChar == 'E') _col = 0;
                    break;
                }
                case 'F':
                {
                    var count = Math.Max(1, ParseFirstInt(_csi, 1));
                    EmitRow(_row);
                    _row = Math.Max(0, _row - count);
                    _col = 0;
                    break;
                }
                case 'C':
                {
                    var count = Math.Max(1, ParseFirstInt(_csi, 1));
                    _col = Math.Min(Cols - 1, _col + count);
                    break;
                }
                case 'D':
                {
                    var count = Math.Max(1, ParseFirstInt(_csi, 1));
                    _col = Math.Max(0, _col - count);
                    break;
                }
                case 'K':
                {
                    var mode = ParseFirstInt(_csi, 0);
                    if (mode == 0) ClearRange(_row, _col, Cols);
                    else if (mode == 1) ClearRange(_row, 0, Math.Min(Cols, _col + 1));
                    else if (mode == 2) { EmitRow(_row); ClearRange(_row, 0, Cols); _lastEmitted[_row] = string.Empty; }
                    break;
                }
                case 'X':
                {
                    var count = Math.Max(1, ParseFirstInt(_csi, 1));
                    ClearRange(_row, _col, Math.Min(Cols, _col + count));
                    break;
                }
                case 'J':
                {
                    var mode = ParseFirstInt(_csi, 0);
                    if (mode == 2)
                    {
                        FlushAll();
                        ClearAllCells();
                    }
                    else if (mode == 0)
                    {
                        ClearRange(_row, _col, Cols);
                        for (var r = _row + 1; r < Rows; r++)
                        {
                            ClearRange(r, 0, Cols);
                            _lastEmitted[r] = string.Empty;
                        }
                    }
                    break;
                }
            }
        }

        private void MoveToNextLine()
        {
            _col = 0;
            if (_row + 1 < Rows)
            {
                _row++;
                return;
            }
            for (var r = 1; r < Rows; r++)
            {
                for (var c = 0; c < Cols; c++) _cells[r - 1, c] = _cells[r, c];
                _dirty[r - 1] = _dirty[r];
                _lastEmitted[r - 1] = _lastEmitted[r];
            }
            ClearRange(Rows - 1, 0, Cols);
            _dirty[Rows - 1] = false;
            _lastEmitted[Rows - 1] = string.Empty;
        }

        private void EmitRow(int row)
        {
            if (!_dirty[row]) return;
            _dirty[row] = false;
            var end = Cols;
            while (end > 0 && _cells[row, end - 1] == ' ') end--;
            if (end == 0) return;
            var chars = new char[end];
            for (var c = 0; c < end; c++) chars[c] = _cells[row, c];
            var text = new string(chars);
            if (string.Equals(text, _lastEmitted[row], StringComparison.Ordinal)) return;
            _lastEmitted[row] = text;
            _onLine(text);
        }

        private void ClearAllCells()
        {
            for (var r = 0; r < Rows; r++)
            {
                ClearRange(r, 0, Cols);
                _dirty[r] = false;
                _lastEmitted[r] = string.Empty;
            }
        }

        private void ClearRange(int row, int startCol, int endCol)
        {
            for (var c = startCol; c < endCol; c++) _cells[row, c] = ' ';
        }

        private static int ParseFirstInt(StringBuilder csi, int defaultValue)
        {
            if (csi.Length == 0 || csi[0] is '?' or '>' or '<') return defaultValue;
            var value = 0;
            var any = false;
            for (var i = 0; i < csi.Length; i++)
            {
                var ch = csi[i];
                if (ch is >= '0' and <= '9') { value = value * 10 + (ch - '0'); any = true; }
                else break;
            }
            return any ? value : defaultValue;
        }

        private static (int Row, int Col) ParsePosition(StringBuilder csi)
        {
            if (csi.Length == 0) return (1, 1);
            var row = 0;
            var col = 0;
            var hasRow = false;
            var hasCol = false;
            var inCol = false;
            for (var i = 0; i < csi.Length; i++)
            {
                var ch = csi[i];
                if (ch == ';') { inCol = true; continue; }
                if (ch is < '0' or > '9') break;
                if (!inCol) { row = row * 10 + (ch - '0'); hasRow = true; }
                else { col = col * 10 + (ch - '0'); hasCol = true; }
            }
            return (hasRow ? row : 1, hasCol ? col : 1);
        }
    }

    internal static Task<(bool Exited, bool TerminationRequested, bool DelegateActive)> ObserveExitAsync(Process process,
        ProcessObservationPolicy policy, CancellationToken cancellationToken, bool terminateOwnedProcess = false,
        WinGetProcessControl? control = null, bool settleInstallerWork = false, Action? onDelegatedWait = null) =>
        ObserveExitCoreAsync(process.WaitForExitAsync, () => RequestOwnedRootTermination(process),
            policy, cancellationToken, terminateOwnedProcess, control, settleInstallerWork, onDelegatedWait);

    private static Task<(bool Exited, bool TerminationRequested, bool DelegateActive)> ObserveExitAsync(SafeProcessHandle handle,
        ProcessObservationPolicy policy, CancellationToken cancellationToken, bool terminateOwnedProcess = false,
        WinGetProcessControl? control = null, bool settleInstallerWork = false, Action? onDelegatedWait = null) =>
        ObserveExitCoreAsync(ct => WinGetNative.WaitForExitAsync(handle, ct), () => RequestOwnedRootTermination(handle),
            policy, cancellationToken, terminateOwnedProcess, control, settleInstallerWork, onDelegatedWait);

    private static async Task<(bool Exited, bool TerminationRequested, bool DelegateActive)> ObserveExitCoreAsync(
        Func<CancellationToken, Task> waitForExit, Func<bool> terminateRoot,
        ProcessObservationPolicy policy, CancellationToken cancellationToken, bool terminateOwnedProcess,
        WinGetProcessControl? control, bool settleInstallerWork, Action? onDelegatedWait = null)
    {
        using var observationLifetime = new CancellationTokenSource();
        var observation = control is null ? Task.CompletedTask : ObserveDescendantsAsync(control, observationLifetime.Token);
        (bool Exited, bool TerminationRequested) exit;
        var clock = Stopwatch.StartNew();
        try
        {
            exit = await WaitForExitAsync(waitForExit, terminateRoot, policy, cancellationToken, terminateOwnedProcess).ConfigureAwait(false);
        }
        finally
        {
            await observationLifetime.CancelAsync().ConfigureAwait(false);
            await observation.ConfigureAwait(false);
        }
        var settleClock = Stopwatch.StartNew();
        var notifiedDelegated = false;
        // The background poll has stopped. One observer now owns the delegate set.
        while (control is not null && exit is { Exited: true, TerminationRequested: false } &&
               !cancellationToken.IsCancellationRequested && clock.Elapsed < policy.MaximumWait &&
               (!settleInstallerWork || settleClock.Elapsed < control.DelegateSettleWindow) &&
               (control.ObserveDelegates() || settleInstallerWork && WinGetNative.WindowsInstallerBusy()))
        {
            if (!notifiedDelegated)
            {
                notifiedDelegated = true;
                onDelegatedWait?.Invoke();
            }
            await Task.Delay(250, CancellationToken.None).ConfigureAwait(false);
        }
        return (exit.Exited, exit.TerminationRequested, control?.ObserveDelegates() == true);
    }

    private static async Task ObserveDescendantsAsync(WinGetProcessControl control, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                control.ObserveDelegates();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static async Task<(bool Exited, bool TerminationRequested)> WaitForExitAsync(
        Func<CancellationToken, Task> waitForExit, Func<bool> terminateRoot,
        ProcessObservationPolicy policy, CancellationToken cancellationToken, bool terminateOwnedProcess)
    {
        if (policy.SuperviseUntilExit)
        {
            var exit = waitForExit(CancellationToken.None);
            try
            {
                await exit.WaitAsync(terminateOwnedProcess ? cancellationToken : CancellationToken.None).ConfigureAwait(false);
                return (true, false);
            }
            catch (OperationCanceledException) when (terminateOwnedProcess && cancellationToken.IsCancellationRequested)
            {
                var terminated = !exit.IsCompleted && terminateRoot();
                await exit.ConfigureAwait(false);
                return (true, terminated);
            }
        }

        var clock = Stopwatch.StartNew();
        using var waitLifetime = new CancellationTokenSource();
        try
        {
            var exit = waitForExit(waitLifetime.Token);
            try
            {
                await exit.WaitAsync(policy.MaximumWait, cancellationToken).ConfigureAwait(false);
                return (true, false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (exit.IsCompletedSuccessfully) return (true, false);
                var terminated = terminateOwnedProcess && terminateRoot();
                var remaining = policy.MaximumWait - clock.Elapsed;
                var grace = remaining < policy.AfterCancellation ? remaining : policy.AfterCancellation;
                if (grace <= TimeSpan.Zero) return (false, terminated);
                await exit.WaitAsync(grace).ConfigureAwait(false);
                return (true, terminated);
            }
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or Win32Exception)
        { return (false, false); }
        finally { waitLifetime.Cancel(); }
    }

    private static bool RequestOwnedRootTermination(Process process)
    {
        try
        {
            if (process.HasExited) return false;
            process.Kill(entireProcessTree: false);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        { return false; }
    }

    private static bool RequestOwnedRootTermination(SafeProcessHandle handle)
    {
        try
        {
            if (WinGetNative.HasExited(handle, out _)) return false;
            WinGetNative.TerminateRoot(handle);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        { return false; }
    }
}

public sealed record ProcessObservationPolicy(TimeSpan MaximumWait, TimeSpan AfterCancellation)
{
    internal static readonly ProcessObservationPolicy Direct = new(TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(3));
    // O cancelamento de manutenção encerra o processo de forma ativa e confirmada; a pequena
    // carência existe apenas para observar a saída depois da terminação solicitada.
    internal static readonly ProcessObservationPolicy Maintenance = new(TimeSpan.FromMinutes(90), TimeSpan.FromSeconds(5)) { IsMaintenance = true };
    internal static readonly ProcessObservationPolicy Servicing = Maintenance with { SuperviseUntilExit = true };
    internal bool IsMaintenance { get; init; }
    internal bool SuperviseUntilExit { get; init; }
    internal static readonly ProcessObservationPolicy Uninstall = new(TimeSpan.FromMinutes(45), TimeSpan.FromSeconds(20));
}
