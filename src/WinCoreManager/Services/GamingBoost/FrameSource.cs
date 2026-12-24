using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.ProcessMonitor;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>The audited PresentMon release that ships with WinCore Manager. See docs/GAMING-BOOST.md.</summary>
internal static class PresentMonComponent
{
    internal const string Version = "2.6.1";
    internal const string Commit = "95d0312ab564d89f4b98278a3501ba347259f6cb";
    internal const string Sha256 = "809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A";
    /// <summary>One fixed name, so a trace left by a helper that was killed is taken over by the next capture instead of piling up.</summary>
    internal const string SessionName = "WinCoreManager-FrameCapture";
    /// <summary>The .exe under a .dll name: the only place for it that the 1.1.7 updater accepts.</summary>
    internal static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "PresentMon.dll");

    /// <summary>Opens the program so that nobody can change it until the returned stream is closed, and checks that it is the audited one.</summary>
    internal static FileStream Open(string path, string sha256)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new GamingBoostException("GamingBoost.Capture.Reason.Component", error);
        }
        if (Convert.ToHexString(SHA256.HashData(stream)) == sha256) return stream;
        stream.Dispose();
        throw new GamingBoostException("GamingBoost.Capture.Reason.Component");
    }

    /// <summary>
    /// Only the target process, no keyboard or mouse events, and a time limit the helper enforces by itself. --track_etw_status must stay out:
    /// PresentMon 2.6.1 prints that report into the same standard output as the CSV, even before the header.
    /// </summary>
    internal static string[] Arguments(int pid, int seconds) =>
    [
        "--process_id", pid.ToString(CultureInfo.InvariantCulture), "--output_stdout", "--qpc_time", "--no_track_input",
        "--terminate_on_proc_exit", "--timed", seconds.ToString(CultureInfo.InvariantCulture), "--terminate_after_timed",
        "--session_name", SessionName, "--stop_existing_session",
    ];
}

internal enum FrameSourceOutcome { Completed, Declined, AccessDenied, Failed }

/// <summary>How the helper ended. LostEvents: Windows or PresentMon reported frame events that were lost.</summary>
internal sealed record FrameSourceResult(FrameSourceOutcome Outcome, bool LostEvents = false, string Detail = "");

/// <summary>Receives the raw CSV bytes in the order they arrive, on one thread at a time.</summary>
internal delegate void FrameBytes(ReadOnlySpan<byte> bytes);

/// <summary>Where the frame events come from. Tests replace it; nothing else in the app reads PresentMon.</summary>
internal interface IFrameSource
{
    /// <summary>Windows will ask for approval, because this user may not read frame events.</summary>
    bool NeedsApproval { get; }
    /// <summary>Measures one process until it ends, the limit passes or <paramref name="stop"/> is cancelled. Started is called once the helper runs.</summary>
    Task<FrameSourceResult> RunAsync(ProcessIdentity target, TimeSpan limit, FrameBytes receive, Action started, CancellationToken stop);
}

/// <summary>
/// Runs the PresentMon console for one capture or one spell of live monitoring and nothing longer. Windows lets administrators and members of
/// "Performance Log Users" read frame events; anyone else is asked for approval. Either way a second WinCore process lives as long as the
/// measurement and relays the output through a pipe only the two processes can use. PresentMon does not end when WinCore Manager is
/// killed; that second process notices the closed pipe and ends PresentMon and its trace.
/// </summary>
internal sealed class PresentMonSource : IFrameSource
{
    internal const string WorkerOption = "--capture-worker";
    private const string PipePrefix = "WinCoreManager-";

    internal string Component { get; init; } = PresentMonComponent.DefaultPath;
    internal string Sha256 { get; init; } = PresentMonComponent.Sha256;
    /// <summary>Replaces the program and its arguments, after the component was checked.</summary>
    internal Func<ProcessStartInfo>? Program { get; init; }
    internal Func<bool> MayTrace { get; init; } = MayTraceEvents;
    public bool NeedsApproval => !MayTrace();

    private static bool MayTraceEvents()
    {
        if (Environment.IsPrivilegedProcess) return true;
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(new SecurityIdentifier(WellKnownSidType.BuiltinPerformanceLoggingUsersSid, null));
    }

    public async Task<FrameSourceResult> RunAsync(ProcessIdentity target, TimeSpan limit, FrameBytes receive, Action started, CancellationToken stop)
    {
        var seconds = (int)Math.Ceiling(limit.TotalSeconds);
        if (NeedsApproval || (Program is null && ElevatedMaintenanceRunner.CanUseWinCoreWorker()))
            return await RunWorkerAsync(target, seconds, receive, started, stop).ConfigureAwait(false);
        using var component = PresentMonComponent.Open(Component, Sha256);
        var (code, messages) = await ExecuteAsync(Program?.Invoke() ?? Start(Component, target.Pid, seconds),
            (bytes, _) => { receive(bytes.Span); return ValueTask.CompletedTask; }, started, stop).ConfigureAwait(false);
        return Result(code, messages);
    }

    private static ProcessStartInfo Start(string component, int pid, int seconds) =>
        new(component, PresentMonComponent.Arguments(pid, seconds)) { WorkingDirectory = Environment.SystemDirectory };

    // Exit codes and messages of PresentMon 2.6.1: 6 means that the trace could not be started.
    internal static FrameSourceResult Result(int code, IReadOnlyList<string> messages)
    {
        var detail = string.Join(' ', messages);
        var lost = messages.Any(line => line.Contains("lost", StringComparison.OrdinalIgnoreCase) || line.Contains("overflowed", StringComparison.OrdinalIgnoreCase));
        return new(code == 0 ? FrameSourceOutcome.Completed
            : detail.Contains("access denied", StringComparison.OrdinalIgnoreCase) ? FrameSourceOutcome.AccessDenied : FrameSourceOutcome.Failed,
            lost, code == 0 && !lost ? "" : $"PresentMon {code}: {(detail.Length > 400 ? detail[..400] : detail)}");
    }

    /// <summary>
    /// Runs PresentMon to its end and hands over its output. A stop ends the Windows trace, which PresentMon answers by writing what
    /// it still has and leaving. Killing it is the last resort, because the trace would outlive it.
    /// </summary>
    private static async Task<(int Code, IReadOnlyList<string> Messages)> ExecuteAsync(ProcessStartInfo info, Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> receive,
        Action started, CancellationToken stop)
    {
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardOutput = info.RedirectStandardError = true;
        using var process = Process.Start(info) ?? throw new GamingBoostException("GamingBoost.Capture.Reason.Helper");
        var messages = new List<string>();
        using var finished = new CancellationTokenSource();
        var stopping = StopAsync(process, stop, finished.Token);
        try
        {
            started();
            var errors = ReadMessagesAsync(process.StandardError, messages);
            var buffer = new byte[1 << 16];
            var output = process.StandardOutput.BaseStream;
            int read;
            while ((read = await output.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(false)) > 0)
                await receive(buffer.AsMemory(0, read), CancellationToken.None).ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            if (process.ExitCode != 0) StopTrace(); // a helper that was killed leaves its trace running
            return (process.ExitCode, messages);
        }
        catch
        {
            // Nobody takes the output any more, for example because the other side of the pipe is gone.
            await EndAsync(process).ConfigureAwait(false);
            throw;
        }
        finally
        {
            finished.Cancel();
            await stopping.ConfigureAwait(false);
        }
    }

    private static async Task ReadMessagesAsync(StreamReader reader, List<string> messages)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            if (line.Length > 0 && messages.Count < 20) messages.Add(line.Trim());
    }

    private static async Task StopAsync(Process process, CancellationToken stop, CancellationToken finished)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, finished);
        try { await Task.Delay(Timeout.Infinite, either.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        if (!finished.IsCancellationRequested) await EndAsync(process).ConfigureAwait(false);
    }

    private static async Task EndAsync(Process process)
    {
        // Repeated: a stop can arrive before PresentMon has created the trace.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            StopTrace();
            using var wait = new CancellationTokenSource(250);
            try { await process.WaitForExitAsync(wait.Token).ConfigureAwait(false); return; }
            catch (OperationCanceledException) { }
        }
        try { process.Kill(); }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception) { }
        StopTrace();
    }

    // ------------------------------------------------------------------ through the second process

    private async Task<FrameSourceResult> RunWorkerAsync(ProcessIdentity target, int seconds, FrameBytes receive, Action started, CancellationToken stop)
    {
        if (!ElevatedMaintenanceRunner.CanUseWinCoreWorker()) throw new GamingBoostException("GamingBoost.Capture.Reason.NoWorker");
        var name = $"{PipePrefix}{Guid.NewGuid():N}";
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1 << 16, 0);
        await using var control = new NamedPipeServerStream(name + "-ctl", PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var self = Process.GetCurrentProcess();
        var info = new ProcessStartInfo(Environment.ProcessPath!,
        [
            WorkerOption, Text(self.Id), Text(self.StartTime.ToFileTimeUtc()), name, Text(target.Pid), Text(target.Created), Text(seconds),
        ]) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory };
        if (NeedsApproval) (info.UseShellExecute, info.Verb, info.WindowStyle) = (true, "runas", ProcessWindowStyle.Hidden);
        Process? launched;
        var launch = Task.Run(() => Process.Start(info), CancellationToken.None);
        try { launched = await launch.WaitAsync(TimeSpan.FromMinutes(2), stop).ConfigureAwait(false); }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223) { return new(FrameSourceOutcome.Declined); }
        catch (Win32Exception error) { return new(FrameSourceOutcome.Failed, Detail: error.Message); }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            // Without the pipes a worker that is approved later ends at once.
            _ = launch.ContinueWith(late => { if (late.IsCompletedSuccessfully) late.Result?.Dispose(); else _ = late.Exception; }, TaskScheduler.Default);
            return new(FrameSourceOutcome.Declined);
        }
        using var worker = launched ?? throw new GamingBoostException("GamingBoost.Capture.Reason.Helper");
        _ = worker.SafeHandle;
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var signal = new ElevatedMaintenanceRunner.CancellationSignal(control, worker.Id, stop, outputConnection: connected.Task);
        using var gone = new CancellationTokenSource();
        using var finished = new CancellationTokenSource();
        var watch = WatchExitAsync();
        var messages = new List<string>();
        int? code = null;
        try
        {
            await ElevatedMaintenanceRunner.AcceptAsync(pipe, worker.Id, gone.Token).ConfigureAwait(false);
            connected.TrySetResult();
            var trailer = new FrameLines(line =>
            {
                // Lines of the worker itself. A data row always has commas, whatever the program is called.
                if (line.IsEmpty || line[0] != '#' || line.Contains((byte)',')) return false;
                if (line.StartsWith("#started"u8)) started();
                else if (line.StartsWith("#exit "u8)) code = int.TryParse(line[6..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : -1;
                else if (messages.Count < 20) messages.Add(Encoding.UTF8.GetString(line[1..]));
                return true;
            }, receive);
            var buffer = new byte[1 << 16];
            int read;
            while ((read = await pipe.ReadAsync(buffer, gone.Token).ConfigureAwait(false)) > 0) trailer.Add(buffer.AsSpan(0, read));
        }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            DiagnosticTrace.Operation("gamingboost.capture.relay", error, "the helper stopped answering");
        }
        finally
        {
            connected.TrySetCanceled(CancellationToken.None);
            finished.Cancel();
            await watch.ConfigureAwait(false);
        }
        if (messages.Contains("GamingBoost.Capture.Reason.Component")) throw new GamingBoostException("GamingBoost.Capture.Reason.Component");
        if (code is { } final) return Result(final, messages);
        StopTrace(); // the second process was killed; ends PresentMon too when this process may do it
        return new(FrameSourceOutcome.Failed, Detail: "the helper ended without a result");

        // What is still in the pipe when the helper ends gets a moment to arrive.
        async Task WatchExitAsync()
        {
            try
            {
                await worker.WaitForExitAsync(finished.Token).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromSeconds(3), finished.Token).ConfigureAwait(false);
                gone.Cancel();
            }
            catch (OperationCanceledException) { }
        }
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The side of the second process. It accepts one process to measure from the WinCore process that started it, and nothing else.</summary>
    internal static Task<int> ServeWorkerAsync(string[] args) => MayTraceEvents() ? ServeWorkerCoreAsync(args, null) : Task.FromResult(1);

    internal static async Task<int> ServeWorkerCoreAsync(string[] args, Func<ProcessStartInfo>? program)
    {
        if (args is not [WorkerOption, var parentText, var parentCreatedText, var name, var pidText, var createdText, var secondsText] ||
            !Number(parentText, out var parentPid) || !Number(parentCreatedText, out var parentCreated) || !Number(pidText, out var pid) ||
            !Number(createdText, out var created) || !Number(secondsText, out var seconds) || seconds > CaptureLimits.LongestHelper.TotalSeconds ||
            parentPid > int.MaxValue || pid > int.MaxValue || !ElevatedMaintenanceRunner.IsValidPipeToken(name, PipePrefix)) return 1;
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        await using var control = new NamedPipeClientStream(".", name + "-ctl", PipeDirection.In, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        try
        {
            using var parent = ElevatedMaintenanceRunner.OpenVerifiedParent((int)parentPid, parentCreated);
            if (parent is null) return 1;
            // Held open for the whole capture, so its number cannot pass to another program.
            using var target = ProcessNative.Open(ProcessNative.Query | ProcessNative.Synchronize, false, (int)pid);
            if (target.IsInvalid || !ProcessNative.Times(target, out var actual, out _, out _, out _) || actual != created) return 1;
            await pipe.ConnectAsync(10_000).ConfigureAwait(false);
            await control.ConnectAsync(10_000).ConfigureAwait(false);
            if (!ElevatedMaintenanceRunner.IsServedBy(pipe, (int)parentPid) || !ElevatedMaintenanceRunner.IsServedBy(control, (int)parentPid)) return 1;
            var ready = new byte[1];
            using (var handshake = new CancellationTokenSource(10_000))
                if (await control.ReadAsync(ready, handshake.Token).ConfigureAwait(false) != 1 || ready[0] != 1) return 1;

            using var stop = new CancellationTokenSource();
            // A cancel request, or the end of WinCore, which closes this pipe.
            var watch = WatchAsync(control, stop);
            async Task Line(string text) => await pipe.WriteAsync(Encoding.UTF8.GetBytes($"#{text.Replace(',', ';').ReplaceLineEndings(" ")}\n")).ConfigureAwait(false);
            try
            {
                using var component = program is null ? PresentMonComponent.Open(PresentMonComponent.DefaultPath, PresentMonComponent.Sha256) : null;
                var (code, messages) = await ExecuteAsync(program?.Invoke() ?? Start(PresentMonComponent.DefaultPath, (int)pid, (int)seconds),
                    pipe.WriteAsync, () => pipe.Write("#started\n"u8), stop.Token).ConfigureAwait(false);
                foreach (var message in messages) await Line(message).ConfigureAwait(false);
                await Line($"exit {code.ToString(CultureInfo.InvariantCulture)}").ConfigureAwait(false);
                return 0;
            }
            catch (Exception error) when (error is GamingBoostException or Win32Exception)
            {
                await Line((error as GamingBoostException)?.ReasonKey ?? error.Message).ConfigureAwait(false);
                await Line("exit -1").ConfigureAwait(false);
                return 1;
            }
            finally
            {
                await control.DisposeAsync().ConfigureAwait(false);
                await watch.ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or Win32Exception or ArgumentException or InvalidOperationException)
        {
            return 1;
        }

        static bool Number(string text, out long value) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    private static async Task WatchAsync(NamedPipeClientStream control, CancellationTokenSource stop)
    {
        try { await control.ReadAsync(new byte[16]).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or ObjectDisposedException or OperationCanceledException) { }
        try { stop.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    // ------------------------------------------------------------------ the Windows trace

    /// <summary>Asks Windows to end the capture trace by name. Does nothing when there is none.</summary>
    internal static uint StopTrace()
    {
        // EVENT_TRACE_PROPERTIES (120 bytes) and room for the two names Windows writes back.
        var properties = new byte[120 + 2 * 2048];
        BitConverter.TryWriteBytes(properties, properties.Length);
        BitConverter.TryWriteBytes(properties.AsSpan(112), 120 + 2048);
        BitConverter.TryWriteBytes(properties.AsSpan(116), 120);
        return ControlTraceW(0, PresentMonComponent.SessionName, properties, 1);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint ControlTraceW(ulong trace, string name, byte[] properties, uint control);
}

/// <summary>Cuts a byte stream into lines without creating strings. The handler sees each line first; what it leaves goes on whole.</summary>
internal sealed class FrameLines(FrameLines.Handler handler, FrameBytes? rest = null)
{
    internal delegate bool Handler(ReadOnlySpan<byte> line);
    private const int LongestLine = 1 << 16;
    private byte[] _pending = new byte[1024];
    private int _length;
    private bool _skipping;

    internal void Add(ReadOnlySpan<byte> bytes)
    {
        while (!bytes.IsEmpty)
        {
            var end = bytes.IndexOf((byte)'\n');
            var part = end < 0 ? bytes : bytes[..(end + 1)];
            bytes = bytes[part.Length..];
            if (_length == 0 && end >= 0 && !_skipping) Take(part);
            else
            {
                Keep(part);
                if (end >= 0)
                {
                    if (!_skipping) Take(_pending.AsSpan(0, _length));
                    _length = 0;
                    _skipping = false;
                }
            }
        }
    }

    private void Keep(ReadOnlySpan<byte> part)
    {
        if (_skipping || _length + part.Length > LongestLine) { _skipping = true; return; }
        if (_length + part.Length > _pending.Length) Array.Resize(ref _pending, Math.Max(_pending.Length * 2, _length + part.Length));
        part.CopyTo(_pending.AsSpan(_length));
        _length += part.Length;
    }

    private void Take(ReadOnlySpan<byte> line)
    {
        if (!handler(line.TrimEnd("\r\n"u8))) rest?.Invoke(line);
    }
}
