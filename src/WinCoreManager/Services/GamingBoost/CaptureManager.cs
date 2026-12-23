using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.ProcessMonitor;

namespace WinCoreManager.Services.GamingBoost;

internal static class CaptureLimits
{
    internal static readonly TimeSpan Longest = TimeSpan.FromMinutes(15);
    /// <summary>About 16 MB of samples in memory. At 300 FPS that is 33 minutes, so only extreme frame rates reach it.</summary>
    internal const int MostFrames = 600_000;
    internal const double ShortestSeconds = 5;
    internal const int FewestFrames = 100;
}

/// <summary>What to measure and for how long. Without a duration the user ends the capture, at the latest after the longest time.</summary>
internal sealed record CaptureRequest(ProcessIdentity Process, string Path, TimeSpan? Duration, TimeSpan Delay, CaptureConditions Conditions);

/// <summary>
/// One reading for whoever shows live numbers: the page today, an overlay later. It is immutable and can be read from any thread.
/// Null means that the value is not known at this moment.
/// </summary>
internal sealed record GameTelemetrySnapshot(DateTimeOffset At, Guid Session, string Game, CaptureState State, TimeSpan Elapsed, int Frames,
    double? Fps, double? FrameTime, double? AverageFps, double? LowOnePercent, double? GpuMemoryTotal, double? MemoryTotal, SystemReading System)
{
    public double? LowPointOnePercent { get; init; }
    /// <summary>Stutters found so far, with the rule of the final result. The latest frames are judged once their neighbours arrive.</summary>
    public int Stutters { get; init; }
    /// <summary>How Windows shows the image, as PresentMon names it. "Hardware: Legacy …" is exclusive full screen.</summary>
    public string PresentMode { get; init; } = "";
    /// <summary>The latest <see cref="Fps"/> and <see cref="FrameTime"/> values, one per publication, oldest first; NaN where unknown.</summary>
    public IReadOnlyList<double> FpsHistory { get; init; } = [];
    public IReadOnlyList<double> FrameTimeHistory { get; init; } = [];
}

/// <summary>
/// The only source of live game numbers. A consumer reads Latest or listens to Published, four times per second while a capture
/// runs and never otherwise. No consumer starts a second measurement or reads PresentMon.
/// </summary>
internal interface IGameTelemetry
{
    GameTelemetrySnapshot? Latest { get; }
    /// <summary>Raised on a background thread.</summary>
    event Action<GameTelemetrySnapshot>? Published;
}

/// <summary>A capture from the button to the stored result. Read it from any thread; only the manager changes it.</summary>
internal sealed class GameCapture(GameSession session, CaptureRequest request)
{
    internal Guid Id { get; } = Guid.NewGuid();
    internal GameSession Session { get; } = session;
    internal CaptureRequest Request { get; } = request;
    internal DateTimeOffset Started { get; } = DateTimeOffset.Now;
    internal CaptureState State { get; set; } = CaptureState.Preparing;
    internal string? ReasonKey { get; set; }
    /// <summary>The measurement runs, but the program has not presented a frame for a while.</summary>
    internal bool NoFramesYet { get; set; }
    /// <summary>The result could not be written to disk and exists only until WinCore Manager closes.</summary>
    internal bool NotSaved { get; set; }
    internal bool Discarded { get; set; }
    internal bool IsActive => State is CaptureState.Preparing or CaptureState.WaitingForFrames or CaptureState.Capturing or CaptureState.Finishing;
    internal CancellationTokenSource Stopping { get; } = new();
    internal Task Completion { get; set; } = Task.CompletedTask;
    internal CaptureRecord? Record { get; set; }
    /// <summary>Every image the program drew, kept until the next capture so the user can choose another one.</summary>
    internal IReadOnlyList<FrameStream> Streams { get; set; } = [];
    internal IReadOnlyList<(double Time, SystemReading Reading)> Readings { get; set; } = [];
}

/// <summary>Runs one capture at a time inside a game session. Without a capture there is no helper, timer or counter.</summary>
internal sealed class CaptureManager(IFrameSource source, CaptureStore store, UnhobbleXIntegration unhobbleX) : IGameTelemetry
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);
    /// <summary>Two minutes of publications: the only history of the live numbers, shared by the page and the overlay.</summary>
    internal const int HistoryPoints = 480;
    private readonly Lock _gate = new();
    private readonly Queue<(double Fps, double FrameTime)> _history = new(HistoryPoints + 1);
    private (FrameStream? Stream, int Judged, int Stutters) _stutter;
    private GameTelemetrySnapshot? _latest;

    internal IFrameSource Source => source;
    internal CaptureStore Store => store;
    /// <summary>The sensors every page of WinCore shares. Holding it keeps them running while the game covers the window.</summary>
    internal IBenchmarkTelemetry? Sensors { get; set; }
    internal Func<ProcessIdentity, string, CaptureEnvironment> ReadEnvironment { get; init; } = CaptureEnvironment.Read;
    internal Func<ProcessIdentity, bool> IsGone { get; init; } = Ended;
    internal TimeSpan NoFramesHint { get; init; } = TimeSpan.FromSeconds(15);
    internal TimeSpan NoFramesLimit { get; init; } = TimeSpan.FromSeconds(60);

    internal GameCapture? Current { get; private set; }
    /// <summary>Raised on a background thread after every change of state.</summary>
    internal event Action<GameCapture>? Changed;
    public GameTelemetrySnapshot? Latest => Volatile.Read(ref _latest);
    public event Action<GameTelemetrySnapshot>? Published;

    /// <summary>Starts a capture, or returns null while another one runs or the session is over.</summary>
    internal GameCapture? Start(GameSession session, CaptureRequest request)
    {
        var capture = new GameCapture(session, request);
        lock (_gate)
        {
            if (Current is { IsActive: true } || session.State != SessionState.Running) return null;
            Current = capture;
        }
        capture.Completion = Task.Run(() => RunAsync(capture));
        return capture;
    }

    /// <summary>Ends the capture. What was measured is kept, unless the user cancels it.</summary>
    internal static Task StopAsync(GameCapture capture, bool discard)
    {
        if (discard) capture.Discarded = true;
        capture.Stopping.Cancel();
        return capture.Completion;
    }

    private async Task RunAsync(GameCapture capture)
    {
        var request = capture.Request;
        var parser = (FrameParser?)null;
        _history.Clear();
        _stutter = default;
        var readings = new List<(long At, SystemReading Reading)>();
        // The session that ends takes its capture with it.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(capture.Stopping.Token, capture.Session.Ending.Token);
        FrameSourceResult result;
        var environment = new CaptureEnvironment();
        var (reachedEnd, tooManyFrames, timedOut) = (false, false, false);
        string? unhobbled = null;
        try
        {
            Set(capture, CaptureState.Preparing);
            environment = ReadEnvironment(request.Process, request.Path);
            unhobbled = UnhobbleXState(capture.Session);
            var limit = request.Delay + NoFramesLimit + (request.Duration ?? CaptureLimits.Longest) + TimeSpan.FromSeconds(15);
            long begin = 0;
            var frames = 0;
            var lines = new FrameLines(line =>
            {
                if (parser?.Read(line) is not null && ++frames == CaptureLimits.MostFrames) { tooManyFrames = true; stop.CancelAfter(0); }
                return true;
            });
            using var sensors = Sensors?.Hold();
            using var load = new SystemLoad(request.Process, request.Path);
            var running = source.RunAsync(request.Process, limit, bytes => { lock (capture) lines.Add(bytes); }, () =>
            {
                begin = Stopwatch.GetTimestamp() + (long)(request.Delay.TotalSeconds * Stopwatch.Frequency);
                lock (capture) parser = new(request.Process.Pid, begin, Stopwatch.Frequency);
                Set(capture, CaptureState.WaitingForFrames);
            }, stop.Token);
            var reading = new SystemReading();
            for (var tick = 0; await Task.WhenAny(running, Task.Delay(Tick)).ConfigureAwait(false) != running; tick++)
            {
                if (parser is null) continue;
                var now = Stopwatch.GetTimestamp();
                if (tick % 4 == 0)
                {
                    reading = SystemReading.From(Sensors?.Latest, load.Read(), DateTimeOffset.Now);
                    readings.Add((now, reading));
                    // PresentMon 2.6.1 does not always notice that the program ended.
                    if (IsGone(request.Process)) stop.Cancel();
                }
                if (parser.FirstFrame is not { } first)
                {
                    var waited = Stopwatch.GetElapsedTime(begin, Math.Max(begin, now));
                    if (waited >= NoFramesLimit) { timedOut = true; stop.Cancel(); }
                    else if (waited >= NoFramesHint && !capture.NoFramesYet) { capture.NoFramesYet = true; Set(capture, CaptureState.WaitingForFrames); }
                    Publish(capture, null, now, 0, environment, reading);
                    continue;
                }
                if (capture.State == CaptureState.WaitingForFrames) { capture.NoFramesYet = false; Set(capture, CaptureState.Capturing); }
                Publish(capture, parser, now, first, environment, reading);
                // Half a second more, because the last frames arrive a little late. What is beyond the end is cut off below.
                if (!reachedEnd && Stopwatch.GetElapsedTime(first, now) >= (request.Duration ?? CaptureLimits.Longest) + TimeSpan.FromSeconds(0.5)) { reachedEnd = true; stop.Cancel(); }
            }
            Set(capture, CaptureState.Finishing);
            result = await running.ConfigureAwait(false);
        }
        catch (Exception error) when (error is GamingBoostException or IOException or UnauthorizedAccessException or ExternalException or InvalidOperationException or ArgumentException)
        {
            DiagnosticTrace.Operation("gamingboost.capture", error, "capture ended early");
            result = new(FrameSourceOutcome.Failed, Detail: (error as GamingBoostException)?.ReasonKey ?? error.GetType().Name);
        }
        if (result.Detail.Length > 0) DiagnosticTrace.Operation("gamingboost.capture.helper", new IOException(result.Detail), result.Outcome.ToString());

        if (capture.Discarded) { Finish(capture, CaptureState.Inactive, null); return; }
        try
        {
            var cut = (request.Duration ?? CaptureLimits.Longest).TotalSeconds;
            foreach (var stream in parser?.Streams.Values ?? Enumerable.Empty<FrameStream>())
                stream.Frames.RemoveRange(CountUntil(stream.Frames, cut), stream.Frames.Count - CountUntil(stream.Frames, cut));
            capture.Streams = [.. (parser?.Streams.Values ?? Enumerable.Empty<FrameStream>()).Where(stream => stream.Frames.Count > 0).OrderByDescending(stream => stream.Frames.Count)];
            if (parser?.FirstFrame is { } first) capture.Readings = [.. readings.Select(item => ((item.At - first) / (double)Stopwatch.Frequency, item.Reading))];
            var gameClosed = IsGone(request.Process);
            var stoppedByUser = capture.Stopping.IsCancellationRequested;
            var (state, reason) = Outcome(result, parser, capture.Streams.Count > 0, reachedEnd || tooManyFrames || stoppedByUser, timedOut, gameClosed, capture.Session.Ending.IsCancellationRequested);
            if (tooManyFrames && state == CaptureState.Completed) reason = "GamingBoost.Capture.Reason.FrameLimit";
            if (capture.Streams.Count > 0)
            {
                Keep(capture, capture.Streams[0], new()
                {
                    Id = capture.Id, Session = capture.Session.Id, GameId = capture.Session.Game.Id, Game = capture.Session.Game.Name, Profile = capture.Session.Profile.Name,
                    UnhobbleX = unhobbled, Started = capture.Started, State = state, ReasonKey = reason, RequestedSeconds = request.Duration?.TotalSeconds,
                    Conditions = request.Conditions, Environment = environment,
                });
                (state, reason) = (capture.Record!.State, capture.Record.ReasonKey);
            }
            Finish(capture, state, reason);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The capture must always end in a state, or no other could start.
            DiagnosticTrace.Operation("gamingboost.capture.result", error, "result not available");
            Finish(capture, CaptureState.Failed, "GamingBoost.Capture.Reason.Helper");
        }
    }

    internal static (CaptureState State, string? Reason) Outcome(FrameSourceResult result, FrameParser? parser, bool hasFrames, bool endedAsPlanned, bool timedOut, bool gameClosed, bool sessionEnded)
    {
        const string key = "GamingBoost.Capture.Reason.";
        if (!hasFrames)
            return result.Outcome switch
            {
                FrameSourceOutcome.Declined => (CaptureState.Unavailable, key + "Declined"),
                FrameSourceOutcome.AccessDenied => (CaptureState.Unavailable, key + "AccessDenied"),
                _ when result.Detail.StartsWith(key, StringComparison.Ordinal) => (CaptureState.Unavailable, result.Detail),
                FrameSourceOutcome.Failed => (CaptureState.Failed, key + "Helper"),
                _ when parser?.UnknownFormat == true => (CaptureState.Failed, key + "Format"),
                _ when gameClosed => (CaptureState.Interrupted, key + "GameClosed"),
                _ when sessionEnded => (CaptureState.Interrupted, key + "SessionEnded"),
                _ when endedAsPlanned && !timedOut => (CaptureState.Incomplete, key + "TooShort"),
                _ => (CaptureState.Unavailable, key + "NoFrames"),
            };
        if (result.Outcome != FrameSourceOutcome.Completed) return (CaptureState.Incomplete, key + "Helper");
        if (result.LostEvents) return (CaptureState.Incomplete, key + "LostEvents");
        if (endedAsPlanned) return (CaptureState.Completed, null);
        return (CaptureState.Interrupted, key + (sessionEnded ? "SessionEnded" : gameClosed ? "GameClosed" : "HelperEnded"));
    }

    /// <summary>Computes the result of one image and writes it down. Also used when the user chooses another image of the last capture.</summary>
    internal void Keep(GameCapture capture, FrameStream stream, CaptureRecord record)
    {
        var frames = stream.Frames;
        var metrics = FrameMetrics.From(frames, stream.Invalid);
        if (record.State is CaptureState.Completed or CaptureState.Interrupted or CaptureState.Incomplete)
        {
            var tooShort = metrics is null || metrics.Seconds < CaptureLimits.ShortestSeconds || metrics.Frames < CaptureLimits.FewestFrames;
            if (tooShort) record = record with { State = CaptureState.Incomplete, ReasonKey = record.ReasonKey ?? "GamingBoost.Capture.Reason.TooShort" };
        }
        record = record with
        {
            Runtime = stream.Runtime, PresentMode = stream.PresentMode,
            SyncInterval = frames.CountBy(frame => frame.SyncInterval).MaxBy(group => group.Value).Key,
            // Short flashes such as a splash screen are not worth a question.
            OtherStreams = capture.Streams.Count(other => other != stream && other.Frames.Count >= 0.1 * frames.Count),
            Metrics = metrics, Seconds = SecondsOf(frames, capture.Readings), Distribution = metrics is null ? [] : FrameMetrics.Distribution(frames, metrics),
        };
        try
        {
            capture.Record = store.Save(record, frames);
            capture.NotSaved = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("gamingboost.capture.save", error, "capture kept in memory only");
            capture.Record = record;
            capture.NotSaved = true;
        }
    }

    internal static IReadOnlyList<CaptureSecond> SecondsOf(IReadOnlyList<FrameSample> frames, IReadOnlyList<(double Time, SystemReading Reading)> readings)
    {
        if (frames.Count == 0) return [];
        var stutters = FrameMetrics.Stutter(frames).Frames;
        var bySecond = readings.Where(item => item.Time >= 0).GroupBy(item => (int)item.Time).ToDictionary(group => group.Key, group => group.Last().Reading);
        var seconds = new CaptureSecond[(int)frames[^1].Time + 1];
        var index = 0;
        for (var second = 0; second < seconds.Length; second++)
        {
            int count = 0, stuttered = 0, gpuFrames = 0, cpuFrames = 0;
            double total = 0, longest = 0, gpu = 0, gpuTotal = 0, cpu = 0, cpuTotal = 0;
            for (; index < frames.Count && (int)frames[index].Time <= second; index++)
            {
                var frame = frames[index];
                count++;
                total += frame.FrameTime;
                longest = Math.Max(longest, frame.FrameTime);
                if (stutters[index]) stuttered++;
                if (!float.IsNaN(frame.GpuBusy)) { gpuFrames++; gpu += frame.GpuBusy; gpuTotal += frame.FrameTime; }
                if (!float.IsNaN(frame.CpuBusy)) { cpuFrames++; cpu += frame.CpuBusy; cpuTotal += frame.FrameTime; }
            }
            seconds[second] = new()
            {
                Second = second, Frames = count, FrameTime = count > 0 ? total / count : null, LongestFrame = count > 0 ? longest : null, Stutters = stuttered,
                GpuShare = gpuFrames > 0 ? Math.Min(100, 100 * gpu / gpuTotal) : null, CpuShare = cpuFrames > 0 ? Math.Min(100, 100 * cpu / cpuTotal) : null,
                System = bySecond.GetValueOrDefault(second),
            };
        }
        return seconds;
    }

    private static int CountUntil(List<FrameSample> frames, double seconds)
    {
        var index = frames.FindIndex(frame => frame.Time > seconds);
        return index < 0 ? frames.Count : index;
    }

    private string? UnhobbleXState(GameSession session)
    {
        var install = GameLocator.Identify(session.Game.Root) ??
            (session.Game.Executable is { } executable && Path.GetDirectoryName(executable) is { } folder ? GameLocator.Identify(folder) : null);
        return install?.Game is null ? null : unhobbleX.Inspect(install).State.ToString();
    }

    private static bool Ended(ProcessIdentity id)
    {
        using var process = ProcessNative.Open(ProcessNative.Query | ProcessNative.Synchronize, false, id.Pid);
        return process.IsInvalid || !ProcessNative.Times(process, out var created, out _, out _, out _) || created != id.Created || ProcessNative.Wait(process, 0) != ProcessNative.Pending;
    }

    private void Publish(GameCapture capture, FrameParser? parser, long now, long first, CaptureEnvironment environment, SystemReading reading)
    {
        GameTelemetrySnapshot snapshot;
        lock (capture)
        {
            var stream = parser?.Streams.Values.MaxBy(item => item.Live.Count);
            var live = stream?.Live;
            var elapsed = first == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(first, now);
            var recent = stream?.RecentFrameTime(elapsed.TotalSeconds);
            if (stream is not null)
            {
                _history.Enqueue((1000 / recent ?? double.NaN, recent ?? double.NaN));
                if (_history.Count > HistoryPoints) _history.Dequeue();
            }
            snapshot = new(DateTimeOffset.Now, capture.Session.Id, capture.Session.Game.Name, capture.State, elapsed, live?.Count ?? 0,
                1000 / recent, recent, live?.AverageFps, live?.LowOnePercent, environment.GpuMemory, environment.Memory, reading)
            {
                LowPointOnePercent = live?.LowPointOnePercent, Stutters = CountStutters(stream), PresentMode = stream?.PresentMode ?? "",
                FpsHistory = [.. _history.Select(point => point.Fps)], FrameTimeHistory = [.. _history.Select(point => point.FrameTime)],
            };
        }
        Volatile.Write(ref _latest, snapshot);
        Published?.Invoke(snapshot);
    }

    // The final rule looks 30 frames both ways, so only new frames with all their neighbours are judged: constant work per publication.
    private int CountStutters(FrameStream? stream)
    {
        if (stream is null) return 0;
        if (_stutter.Stream != stream) _stutter = (stream, 0, 0);
        var (_, judged, found) = _stutter;
        var until = stream.Frames.Count - FrameMetrics.StutterReach;
        if (until > judged)
        {
            var from = Math.Max(0, judged - FrameMetrics.StutterReach);
            var stutters = FrameMetrics.Stutter(stream.Frames.GetRange(from, stream.Frames.Count - from)).Frames;
            for (var index = judged - from; index < until - from; index++) if (stutters[index]) found++;
            _stutter = (stream, until, found);
        }
        return found;
    }

    private void Set(GameCapture capture, CaptureState state)
    {
        capture.State = state;
        Changed?.Invoke(capture);
    }

    private void Finish(GameCapture capture, CaptureState state, string? reason)
    {
        capture.ReasonKey = reason;
        Volatile.Write(ref _latest, null);
        Set(capture, state);
    }
}
