using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.ProcessMonitor;

namespace WinCoreManager.Services.GamingBoost;

internal static class CaptureLimits
{
    internal static readonly TimeSpan Longest = TimeSpan.FromMinutes(15);
    /// <summary>The helper leaves by itself after this time, whatever happens to WinCore Manager. Longer than any reasonable session.</summary>
    internal static readonly TimeSpan LongestHelper = TimeSpan.FromHours(12);
    /// <summary>About 16 MB of samples in memory. At 300 FPS that is 33 minutes, so only extreme frame rates reach it.</summary>
    internal const int MostFrames = 600_000;
    internal const double ShortestSeconds = 5;
    internal const int FewestFrames = 100;
}

/// <summary>What to measure and for how long. Without a duration the user ends the capture, at the latest after the longest time.</summary>
internal sealed record CaptureRequest(ProcessIdentity Process, string Path, TimeSpan? Duration, TimeSpan Delay, CaptureConditions Conditions);

/// <summary>
/// One reading for whoever shows live numbers, the page and the overlay. It is immutable and can be read from any thread.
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
/// or live monitoring runs and never otherwise. No consumer starts a second measurement or reads PresentMon.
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
    /// <summary>Set once the capture reached its last state.</summary>
    internal TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task Completion => Ended.Task;
    internal CaptureRecord? Record { get; set; }
    /// <summary>Every image the program drew, kept until the next capture so the user can choose another one. Empty when there was only one.</summary>
    internal IReadOnlyList<FrameStream> Streams { get; set; } = [];
    internal IReadOnlyList<(double Time, SystemReading Reading)> Readings { get; set; } = [];
}

/// <summary>
/// Measures one program at a time inside a game session. One run of the helper serves live monitoring, which keeps only the latest
/// seconds, one recorded capture, or both. Without them there is no helper, timer or counter.
/// </summary>
internal sealed class CaptureManager(IFrameSource source, CaptureStore store, UnhobbleXIntegration unhobbleX) : IGameTelemetry
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);
    /// <summary>Two minutes of publications: the only history of the live numbers, shared by the page and the overlay.</summary>
    internal const int HistoryPoints = 480;
    /// <summary>What live monitoring keeps of the past: enough for the recent mean, the stutter rule and frames that arrive late.</summary>
    internal const double LiveSeconds = 5;
    private readonly Lock _gate = new();
    private readonly Queue<(double Fps, double FrameTime)> _history = new(HistoryPoints + 1);
    private GameTelemetrySnapshot? _latest;
    private Feed? _feed;

    internal IFrameSource Source => source;
    internal CaptureStore Store => store;
    /// <summary>The sensors every page of WinCore shares. Holding it keeps them running while the game covers the window.</summary>
    internal IBenchmarkTelemetry? Sensors { get; set; }
    /// <summary>Someone still shows the numbers of this session, so the helper stays when a capture ends and no new approval is needed.</summary>
    internal Func<GameSession, bool> KeepsLive { get; set; } = _ => false;
    internal Func<ProcessIdentity, string, CaptureEnvironment> ReadEnvironment { get; init; } = CaptureEnvironment.Read;
    internal Func<ProcessIdentity, bool> IsGone { get; init; } = Ended;
    /// <summary>How long a capture waits for its result while the helper goes on: the last frames arrive late, and lost events are reported once per second.</summary>
    internal TimeSpan Settling { get; init; } = TimeSpan.FromSeconds(1.5);
    internal TimeSpan NoFramesHint { get; init; } = TimeSpan.FromSeconds(15);
    internal TimeSpan NoFramesLimit { get; init; } = TimeSpan.FromSeconds(60);

    internal GameCapture? Current { get; private set; }
    /// <summary>Raised on a background thread after every change of state.</summary>
    internal event Action<GameCapture>? Changed;
    /// <summary>The session whose live numbers are kept up without a capture, or null.</summary>
    internal GameSession? Monitored => Volatile.Read(ref _feed) is { Monitoring: true, Stop.IsCancellationRequested: false } feed ? feed.Session : null;
    /// <summary>Raised after live monitoring started or ended, on any thread. The reason is why it ended by itself, if it did.</summary>
    internal event Action<string?>? MonitoringChanged;
    public GameTelemetrySnapshot? Latest => Volatile.Read(ref _latest);
    public event Action<GameTelemetrySnapshot>? Published;

    /// <summary>One run of the helper for one program.</summary>
    private sealed class Feed(GameSession session, ProcessIdentity process, string path)
    {
        internal GameSession Session { get; } = session;
        internal ProcessIdentity Process { get; } = process;
        internal string Path { get; } = path;
        internal CancellationTokenSource Stop { get; } = new();
        internal Task Completion { get; set; } = Task.CompletedTask;
        internal bool Started { get; set; }
        internal volatile bool Monitoring;
        /// <summary>The user stopped live monitoring, so the end of a capture does not bring it back.</summary>
        internal volatile bool Declined;
        internal FrameParser? Live { get; set; }
        internal Recording? Recording { get; set; }
        private byte[]? _header;

        internal FrameParser Parser(long begin)
        {
            var parser = new FrameParser(Process.Pid, begin, Stopwatch.Frequency);
            if (_header is not null) parser.Read(_header);
            return parser;
        }

        internal bool Read(ReadOnlySpan<byte> line)
        {
            if (_header is null && !line.IsEmpty) _header = line.ToArray();
            Live?.Read(line);
            if (Recording is { Parser: { } parser } recording && recording.Frames < CaptureLimits.MostFrames && parser.Read(line) is not null) recording.Frames++;
            return true;
        }
    }

    /// <summary>What a capture gathers until its result is computed.</summary>
    private sealed class Recording(GameCapture capture, bool late)
    {
        internal GameCapture Capture { get; } = capture;
        /// <summary>It joined a helper that was already running, whose final report also covers the time before it.</summary>
        internal bool Late { get; } = late;
        internal FrameParser? Parser { get; set; }
        internal long Begin { get; set; }
        internal int Frames { get; set; }
        internal List<(long At, SystemReading Reading)> Readings { get; } = [];
        internal CaptureEnvironment? Environment { get; set; }
        internal string? Unhobbled { get; set; }
        internal bool ReachedEnd { get; set; }
        internal bool TimedOut { get; set; }
        internal long? EndedAt { get; set; }
        internal bool TooManyFrames => Frames >= CaptureLimits.MostFrames;
        internal double Longest => (Capture.Request.Duration ?? CaptureLimits.Longest).TotalSeconds;
    }

    /// <summary>Starts a capture, or returns null while another one runs or the session is over.</summary>
    internal GameCapture? Start(GameSession session, CaptureRequest request)
    {
        var capture = new GameCapture(session, request);
        lock (_gate)
        {
            if (Current is { IsActive: true } || session.State != SessionState.Running) return null;
            Current = capture;
            if (Running(session, request.Process) is { } feed)
                lock (feed) feed.Recording = new(capture, late: true);
            else feed = Open(new(session, request.Process, request.Path) { Recording = new(capture, late: false) });
            // The end of a capture nobody watches ends the helper at once, even while Windows still asks for approval.
            capture.Stopping.Token.Register(() => { if (!StaysLive(feed, capture)) feed.Stop.Cancel(); });
        }
        return capture;
    }

    /// <summary>Ends the capture. What was measured is kept, unless the user cancels it.</summary>
    internal static Task StopAsync(GameCapture capture, bool discard)
    {
        if (discard) capture.Discarded = true;
        capture.Stopping.Cancel();
        return capture.Completion;
    }

    /// <summary>Keeps the live numbers of the session up until it ends or the user stops it. Nothing is stored. False while a capture measures another program.</summary>
    internal bool Monitor(GameSession session)
    {
        lock (_gate)
        {
            if (session.State != SessionState.Running || session.Process is not { } process) return false;
            if (Running(session, process.Id) is { } feed) StartLive(feed);
            else if (Current is { IsActive: true }) return false;
            else Open(new(session, process.Id, process.Path) { Monitoring = true });
        }
        MonitoringChanged?.Invoke(null);
        return true;
    }

    internal void StopMonitoring()
    {
        lock (_gate)
        {
            if (_feed is not { Monitoring: true } feed) return;
            lock (feed)
            {
                (feed.Monitoring, feed.Declined, feed.Live) = (false, true, null);
                if (feed.Recording is null) feed.Stop.Cancel();
            }
        }
        MonitoringChanged?.Invoke(null);
    }

    /// <summary>Done once no helper runs. The end of the sessions stops them.</summary>
    internal Task IdleAsync() { lock (_gate) return _feed?.Completion ?? Task.CompletedTask; }

    private Feed? Running(GameSession session, ProcessIdentity process) =>
        _feed is { Stop.IsCancellationRequested: false } feed && feed.Session == session && feed.Process == process ? feed : null;

    // The helper of another program has to be gone first: there is only one at a time.
    private Feed Open(Feed feed)
    {
        var previous = _feed;
        previous?.Stop.Cancel();
        Volatile.Write(ref _feed, feed);
        feed.Completion = Task.Run(() => RunAsync(feed, previous?.Completion ?? Task.CompletedTask));
        return feed;
    }

    private void StartLive(Feed feed)
    {
        lock (feed)
        {
            (feed.Monitoring, feed.Declined) = (true, false);
            if (feed.Started) feed.Live ??= feed.Parser(Stopwatch.GetTimestamp());
        }
    }

    private bool StaysLive(Feed feed, GameCapture capture) =>
        feed.Monitoring || !feed.Declined && feed.Recording is { Parser.FirstFrame: not null } recording && recording.Capture == capture && KeepsLive(feed.Session);

    private async Task RunAsync(Feed feed, Task previous)
    {
        // The session that ends takes its measurement with it.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(feed.Stop.Token, feed.Session.Ending.Token);
        FrameSourceResult result;
        try
        {
            if (feed.Recording is { } first) Set(first.Capture, CaptureState.Preparing);
            await previous.ConfigureAwait(false);
            _history.Clear();
            var environment = ReadEnvironment(feed.Process, feed.Path);
            if (feed.Recording is { } fresh) (fresh.Environment, fresh.Unhobbled) = (environment, UnhobbleXState(feed.Session));
            var lines = new FrameLines(feed.Read);
            using var sensors = Sensors?.Hold();
            using var load = new SystemLoad(feed.Process, feed.Path);
            var running = source.RunAsync(feed.Process, CaptureLimits.LongestHelper, bytes => { lock (feed) lines.Add(bytes); }, () =>
            {
                lock (feed)
                {
                    if (feed.Monitoring) feed.Live = feed.Parser(Stopwatch.GetTimestamp());
                    if (feed.Recording is { } waiting) Begin(feed, waiting);
                    feed.Started = true;
                }
            }, stop.Token);
            var reading = new SystemReading();
            for (var tick = 0; await Task.WhenAny(running, Task.Delay(Tick)).ConfigureAwait(false) != running; tick++)
            {
                var recording = feed.Recording;
                if (!feed.Started)
                {
                    // Live monitoring still waits for approval, but the capture that joined it was cancelled.
                    if (recording is { Capture.Stopping.IsCancellationRequested: true }) { feed.Recording = null; Complete(recording, new(FrameSourceOutcome.Completed)); }
                    continue;
                }
                if (recording is { Environment: null })
                    (recording.Environment, recording.Unhobbled) = (ReadEnvironment(feed.Process, feed.Path), UnhobbleXState(feed.Session));
                if (recording is { Parser: null }) Begin(feed, recording);
                var now = Stopwatch.GetTimestamp();
                if (tick % 4 == 0)
                {
                    reading = SystemReading.From(Sensors?.Latest, load.Read(), DateTimeOffset.Now);
                    recording?.Readings.Add((now, reading));
                    // PresentMon 2.6.1 does not always notice that the program ended.
                    if (IsGone(feed.Process)) stop.Cancel();
                }
                if (recording is not null) Advance(feed, recording, now);
                Publish(feed, now, environment, reading);
            }
            if (feed.Recording is { } last) Set(last.Capture, CaptureState.Finishing);
            result = await running.ConfigureAwait(false);
        }
        catch (Exception error) when (error is GamingBoostException or IOException or UnauthorizedAccessException or ExternalException or InvalidOperationException or ArgumentException)
        {
            stop.Cancel();
            DiagnosticTrace.Operation("gamingboost.capture", error, "capture ended early");
            result = new(FrameSourceOutcome.Failed, Detail: (error as GamingBoostException)?.ReasonKey ?? error.GetType().Name);
        }
        if (result.Detail.Length > 0) DiagnosticTrace.Operation("gamingboost.capture.helper", new IOException(result.Detail), result.Outcome.ToString());

        bool stopped;
        lock (_gate)
        {
            // From here on nobody can join this run.
            stopped = feed.Stop.IsCancellationRequested;
            feed.Stop.Cancel();
            if (_feed == feed) Volatile.Write(ref _feed, null);
            Volatile.Write(ref _latest, null);
        }
        if (feed.Recording is { } open) Complete(open, result);
        if (!feed.Monitoring) return;
        var expected = stopped || feed.Session.Ending.IsCancellationRequested || IsGone(feed.Process);
        MonitoringChanged?.Invoke(expected ? null : Outcome(result, feed.Live, feed.Live?.FirstFrame is not null, false, false, false, false).Reason);
    }

    private void Begin(Feed feed, Recording recording)
    {
        lock (feed)
        {
            recording.Begin = Stopwatch.GetTimestamp() + (long)(recording.Capture.Request.Delay.TotalSeconds * Stopwatch.Frequency);
            recording.Parser = feed.Parser(recording.Begin);
        }
        Set(recording.Capture, CaptureState.WaitingForFrames);
    }

    /// <summary>Follows the capture and ends it when it is time: with its helper, or alone when the live numbers go on.</summary>
    private void Advance(Feed feed, Recording recording, long now)
    {
        var capture = recording.Capture;
        if (recording.Parser!.FirstFrame is not { } first)
        {
            var waited = Stopwatch.GetElapsedTime(recording.Begin, Math.Max(recording.Begin, now));
            if (waited >= NoFramesLimit) recording.TimedOut = true;
            else if (waited >= NoFramesHint && !capture.NoFramesYet) { capture.NoFramesYet = true; Set(capture, CaptureState.WaitingForFrames); }
        }
        else
        {
            if (capture.State == CaptureState.WaitingForFrames) { capture.NoFramesYet = false; Set(capture, CaptureState.Capturing); }
            // Half a second more, because the last frames arrive a little late. What is beyond the end is cut off with the result.
            if (Stopwatch.GetElapsedTime(first, now).TotalSeconds >= recording.Longest + 0.5) recording.ReachedEnd = true;
        }
        if (!recording.ReachedEnd && !recording.TimedOut && !recording.TooManyFrames && !capture.Stopping.IsCancellationRequested) return;
        if (!(recording.EndedAt is null ? StaysLive(feed, capture) : feed.Monitoring)) { feed.Stop.Cancel(); return; }
        if (recording.EndedAt is null)
        {
            recording.EndedAt = now;
            StartLive(feed);
            MonitoringChanged?.Invoke(null);
            if (!capture.Discarded) Set(capture, CaptureState.Finishing);
        }
        if (!capture.Discarded && Stopwatch.GetElapsedTime(recording.EndedAt.Value, now) < Settling) return;
        lock (feed)
        {
            feed.Recording = null;
            if (!feed.Monitoring) feed.Stop.Cancel();
        }
        // Computing and storing a long capture takes a moment; the live numbers do not wait for it.
        _ = Task.Run(() => Complete(recording, new(FrameSourceOutcome.Completed)));
    }

    private void Complete(Recording recording, FrameSourceResult result)
    {
        var (capture, request, parser) = (recording.Capture, recording.Capture.Request, recording.Parser);
        if (capture.Discarded) { Finish(capture, CaptureState.Inactive, null); return; }
        try
        {
            result = result with { LostEvents = parser is { LostEvents: > 0 } || result.LostEvents && !recording.Late };
            var cut = recording.Longest;
            if (recording.EndedAt is { } end && parser?.FirstFrame is { } from) cut = Math.Min(cut, Stopwatch.GetElapsedTime(from, end).TotalSeconds);
            foreach (var stream in parser?.Streams.Values ?? Enumerable.Empty<FrameStream>())
                stream.Frames.RemoveRange(CountUntil(stream.Frames, cut), stream.Frames.Count - CountUntil(stream.Frames, cut));
            capture.Streams = [.. (parser?.Streams.Values ?? Enumerable.Empty<FrameStream>()).Where(stream => stream.Frames.Count > 0).OrderByDescending(stream => stream.Frames.Count)];
            if (parser?.FirstFrame is { } first) capture.Readings = [.. recording.Readings.Select(item => ((item.At - first) / (double)Stopwatch.Frequency, item.Reading))];
            var gameClosed = IsGone(request.Process);
            var endedAsPlanned = recording.ReachedEnd || recording.TooManyFrames || capture.Stopping.IsCancellationRequested;
            var (state, reason) = Outcome(result, parser, capture.Streams.Count > 0, endedAsPlanned, recording.TimedOut, gameClosed, capture.Session.Ending.IsCancellationRequested);
            if (recording.TooManyFrames && state == CaptureState.Completed) reason = "GamingBoost.Capture.Reason.FrameLimit";
            if (capture.Streams.Count > 0)
            {
                Keep(capture, capture.Streams[0], new()
                {
                    Id = capture.Id, Session = capture.Session.Id, GameId = capture.Session.Game.Id, Game = capture.Session.Game.Name, Profile = capture.Session.Profile.Name,
                    UnhobbleX = recording.Unhobbled, Started = capture.Started, State = state, ReasonKey = reason, RequestedSeconds = request.Duration?.TotalSeconds,
                    Conditions = request.Conditions, Environment = recording.Environment ?? new(),
                });
                (state, reason) = (capture.Record!.State, capture.Record.ReasonKey);
                // Millions of samples are not worth keeping when there is no other image to choose.
                if (capture.Streams.Count == 1) (capture.Streams, capture.Readings) = ([], []);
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

    private void Publish(Feed feed, long now, CaptureEnvironment environment, SystemReading reading)
    {
        GameTelemetrySnapshot snapshot;
        lock (feed)
        {
            // While a capture runs its own numbers are shown; before its first frame the live ones stay.
            var recording = feed.Recording is { } running && (feed.Live is null || running.Parser?.FirstFrame is not null) ? running : null;
            if ((recording?.Parser ?? feed.Live) is not { } parser) return;
            var elapsed = parser.FirstFrame is { } first ? Stopwatch.GetElapsedTime(first, now) : TimeSpan.Zero;
            var stream = parser.Shown(elapsed.TotalSeconds);
            var live = stream?.Live;
            var recent = stream?.RecentFrameTime(elapsed.TotalSeconds);
            stream?.CountStutters();
            if (stream is not null)
            {
                _history.Enqueue((1000 / recent ?? double.NaN, recent ?? double.NaN));
                if (_history.Count > HistoryPoints) _history.Dequeue();
            }
            var state = recording?.Capture.State ?? (stream is null ? CaptureState.WaitingForFrames : CaptureState.Capturing);
            // The overlay goes on while a finished capture is being settled.
            if (state == CaptureState.Finishing && feed.Monitoring) state = CaptureState.Capturing;
            snapshot = new(DateTimeOffset.Now, feed.Session.Id, feed.Session.Game.Name, state, elapsed, live?.Count ?? 0,
                1000 / recent, recent, live?.AverageFps, live?.LowOnePercent, environment.GpuMemory, environment.Memory, reading)
            {
                LowPointOnePercent = live?.LowPointOnePercent, Stutters = stream?.Stutters ?? 0, PresentMode = stream?.PresentMode ?? "",
                FpsHistory = [.. _history.Select(point => point.Fps)], FrameTimeHistory = [.. _history.Select(point => point.FrameTime)],
            };
            feed.Live?.Forget(LiveSeconds);
        }
        Volatile.Write(ref _latest, snapshot);
        Published?.Invoke(snapshot);
    }

    private void Set(GameCapture capture, CaptureState state)
    {
        capture.State = state;
        Changed?.Invoke(capture);
    }

    private void Finish(GameCapture capture, CaptureState state, string? reason)
    {
        capture.ReasonKey = reason;
        Set(capture, state);
        capture.Ended.TrySetResult();
    }
}
