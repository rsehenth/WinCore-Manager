using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>
/// The capture from the helper process to the page, with artificial frames. The real PresentMon needs administrator rights and is
/// only checked for its identity here; its real output is validated in the lab, outside of this suite.
/// </summary>
public sealed class GameCaptureTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WinCoreGameCaptureTests-").FullName;
    private readonly FakeGamingSystem _system = new();
    private readonly FakeSource _source = new();
    private volatile bool _gameEnded;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Stands in for PresentMon. The test pushes frames and decides how the helper ends.</summary>
    private sealed class FakeSource : IFrameSource
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<ulong, long> _clock = [];
        private readonly TaskCompletionSource<FrameSourceResult> _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private FrameBytes? _receive;
        private ProcessIdentity _target;
        internal int Runs { get; private set; }
        internal bool Stopped { get; private set; }
        internal FrameSourceResult? Refusal { get; init; }
        internal FrameSourceResult OnStop { get; init; } = new(FrameSourceOutcome.Completed);
        public bool NeedsApproval => false;

        public async Task<FrameSourceResult> RunAsync(ProcessIdentity target, TimeSpan limit, FrameBytes receive, Action started, CancellationToken stop)
        {
            Runs++;
            if (Refusal is not null) return Refusal;
            started();
            (_target, _receive) = (target, receive);
            receive(Encoding.UTF8.GetBytes(FrameMetricsTests.Header + "\r\n"));
            using var registration = stop.Register(() => { Stopped = true; _end.TrySetResult(OnStop); });
            return await _end.Task;
        }

        internal bool Listening => _receive is not null;
        internal void End(FrameSourceResult result) => _end.TrySetResult(result);

        /// <summary>Frames that follow each other on the clock of Windows. The samples arrive faster than they claim to.</summary>
        internal void Push(int count, double ms, ulong swap = 0x10, int? pid = null)
        {
            lock (_gate)
            {
                if (!_clock.TryGetValue(swap, out var time)) time = Stopwatch.GetTimestamp();
                var text = new StringBuilder();
                for (var index = 0; index < count; index++)
                    text.Append(FrameMetricsTests.Line(pid ?? _target.Pid, time += (long)(ms * Stopwatch.Frequency / 1000), ms, swap, "my game, 2.exe")).Append("\r\n");
                _clock[swap] = time;
                _receive!(Encoding.UTF8.GetBytes(text.ToString()));
            }
        }
    }

    // ------------------------------------------------------------------ component and helper process

    [Fact]
    public void Distributed_presentmon_is_the_audited_release_and_a_changed_one_is_refused()
    {
        // The 1.1.7 updater installs only the paths this rule accepts; anything else blocks its update to this version.
        Assert.True(PortablePackage.IsPayloadPath(Path.GetRelativePath(AppContext.BaseDirectory, PresentMonComponent.DefaultPath).Replace('\\', '/')));
        using (var component = PresentMonComponent.Open(PresentMonComponent.DefaultPath, PresentMonComponent.Sha256)) Assert.Equal(980_320, component.Length);
        var changed = Path.Combine(_root, "PresentMon.exe");
        File.WriteAllText(changed, "changed");
        foreach (var path in new[] { changed, Path.Combine(_root, "absent.exe") })
            Assert.Equal("GamingBoost.Capture.Reason.Component", Assert.Throws<GamingBoostException>(() => PresentMonComponent.Open(path, PresentMonComponent.Sha256)).ReasonKey);
    }

    /// <summary>A console command stands in for PresentMon, so the pipes, the exit code and the messages are real.</summary>
    private PresentMonSource Helper(string command, bool mayTrace = true) => new() { MayTrace = () => mayTrace, Program = () => Command(command) };
    private static ProcessStartInfo Command(string command) => new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c " + command);

    [Fact]
    public async Task Helper_output_exit_code_and_messages_reach_the_capture()
    {
        var file = Path.Combine(_root, "rows.csv");
        var rows = string.Concat(Enumerable.Range(0, 5000).Select(index => FrameMetricsTests.Line(9, index, 10) + "\r\n"));
        File.WriteAllText(file, FrameMetricsTests.Header + "\r\n" + rows);
        var received = new MemoryStream();
        var started = 0;
        var result = await Helper($"type \"{file}\"").RunAsync(new(9, 1), TimeSpan.FromSeconds(5), bytes => received.Write(bytes), () => started++, CancellationToken.None);
        Assert.Equal((FrameSourceOutcome.Completed, false, 1), (result.Outcome, result.LostEvents, started));
        // This option prints status lines into the CSV of PresentMon 2.6.1, and then no frame can be read.
        Assert.DoesNotContain("--track_etw_status", PresentMonComponent.Arguments(1, 1));
        Assert.Equal(File.ReadAllBytes(file), received.ToArray());

        static Task<FrameSourceResult> Run(PresentMonSource source) => source.RunAsync(new(9, 1), TimeSpan.FromSeconds(5), _ => { }, () => { }, CancellationToken.None);
        Assert.Equal(FrameSourceOutcome.AccessDenied, (await Run(Helper("(echo error: failed to start trace session: access denied. 1>&2) & exit 6"))).Outcome);
        result = await Run(Helper("(echo something broke 1>&2) & exit 3"));
        Assert.Equal((FrameSourceOutcome.Failed, "PresentMon 3: something broke"), (result.Outcome, result.Detail));
        Assert.True((await Run(Helper("(echo warning: 12 events were lost. 1>&2) & exit 0"))).LostEvents);
    }

    [Fact]
    public async Task Stop_ends_a_helper_that_does_not_answer()
    {
        using var stop = new CancellationTokenSource();
        var source = new PresentMonSource { MayTrace = () => true, Program = () => new(Path.Combine(Environment.SystemDirectory, "waitfor.exe"), "/t 60 WinCoreCaptureTest" + Environment.ProcessId) };
        var result = await source.RunAsync(new(9, 1), TimeSpan.FromSeconds(5), _ => { }, stop.Cancel, stop.Token).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(FrameSourceOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task Elevated_worker_serves_only_the_wincore_that_started_it()
    {
        using var self = Process.GetCurrentProcess();
        var created = self.StartTime.ToFileTimeUtc();
        var name = $"WinCoreManager-{Guid.NewGuid():N}";
        string[] Arguments(long parentCreated, long targetCreated, string pipe, string seconds = "30") =>
            ["--capture-worker", $"{self.Id}", $"{parentCreated}", pipe, $"{self.Id}", $"{targetCreated}", seconds];
        static ProcessStartInfo Never() => throw new InvalidOperationException("the helper must not start");
        foreach (var refused in new[] { ["--capture-worker"], Arguments(created + 1, created, name), Arguments(created, created + 1, name), Arguments(created, created, "other-" + name),
                     Arguments(created, created, name, "99999"), Arguments(created, created, name, "-1") })
            Assert.Equal(1, await PresentMonSource.ServeWorkerCoreAsync(refused, Never));

        await using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var control = new NamedPipeServerStream(name + "-ctl", PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var worker = PresentMonSource.ServeWorkerCoreAsync(Arguments(created, created, name), () => Command("(echo a,b,c) & (echo late, but harmless 1>&2) & exit 6"));
        await pipe.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await control.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await control.WriteAsync(new byte[] { 1 });
        using var reader = new StreamReader(pipe);
        var lines = (await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(20))).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["#started", "a,b,c", "#late; but harmless", "#exit 6"], lines);
        Assert.Equal(0, await worker);
    }

    [Fact]
    public async Task Worker_ends_the_helper_when_wincore_disappears()
    {
        using var self = Process.GetCurrentProcess();
        var created = $"{self.StartTime.ToFileTimeUtc()}";
        var name = $"WinCoreManager-{Guid.NewGuid():N}";
        Task<int> worker;
        // Closing both pipes is what Windows does when WinCore is killed. The stand-in would run for a minute and writes nothing.
        await using (var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        await using (var control = new NamedPipeServerStream(name + "-ctl", PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            worker = PresentMonSource.ServeWorkerCoreAsync(["--capture-worker", $"{self.Id}", created, name, $"{self.Id}", created, "30"],
                () => new(Path.Combine(Environment.SystemDirectory, "waitfor.exe"), "/t 60 WinCoreWorkerTest" + Environment.ProcessId));
            await pipe.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
            await control.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
            await control.WriteAsync(new byte[] { 1 });
            using var reader = new StreamReader(pipe, leaveOpen: true);
            Assert.Equal("#started", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
        }
        // It returns only after the output of the stand-in ended, so the process is gone.
        Assert.Equal(1, await worker.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    // ------------------------------------------------------------------ capture

    [Fact]
    public async Task Stopped_capture_is_computed_stored_and_read_back()
    {
        var (session, _) = await SessionAsync();
        var captures = Captures();
        var states = new List<CaptureState>();
        captures.Changed += capture => { lock (states) states.Add(capture.State); };
        GameTelemetrySnapshot? seen = null;
        captures.Published += snapshot => { if (snapshot.Fps is not null) seen = snapshot; };
        var capture = captures.Start(session, Request(session))!;
        Assert.Null(captures.Start(session, Request(session))); // one at a time
        await Until(() => _source.Listening);
        _source.Push(3000, 5);
        _source.Push(50, 5, pid: 4); // another program
        _source.Push(200, 16, swap: 0x20); // a second image of the game, never mixed with the first
        _source.Push(400, 16, swap: 0x30);
        await Until(() => seen is not null);
        Assert.Equal((session.Id, 3000, CaptureState.Capturing), (seen!.Session, seen.Frames, seen.State));
        Assert.Equal(200, seen.AverageFps!.Value, 3);
        await CaptureManager.StopAsync(capture, discard: false);

        Assert.Equal([CaptureState.Preparing, CaptureState.WaitingForFrames, CaptureState.Capturing, CaptureState.Finishing, CaptureState.Completed], states);
        Assert.Null(captures.Latest);
        var record = Assert.Single(captures.Store.Load());
        Assert.Equal((capture.Id, session.Id, CaptureState.Completed, 3000, 1), (record.Id, record.Session, record.State, record.Metrics!.Frames, record.OtherStreams));
        Assert.Equal((200d, "DXGI", "Hardware: Independent Flip"), (Math.Round(record.Metrics.AverageFps, 3), record.Runtime, record.PresentMode));
        Assert.Equal(3000, record.Seconds.Sum(second => second.Frames));
        using (var samples = new StreamReader(captures.Store.OpenSamples(record.Id)!))
        {
            var rows = (await samples.ReadToEndAsync()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal((3001, CaptureStore.SampleHeader, "0,5,10,4,6,0,1"), (rows.Length, rows[0], rows[1]));
        }

        // The user says that the other image is the game.
        captures.Keep(capture, capture.Streams[1], capture.Record!);
        Assert.Equal(62.5, Assert.Single(captures.Store.Load()).Metrics!.AverageFps, 3);
        captures.Store.Delete(record.Id);
        Assert.Empty(Directory.GetFiles(captures.Store.Folder));
        await EndAsync(session);
    }

    [Fact]
    public async Task Duration_ends_the_capture_and_cuts_what_is_beyond_it()
    {
        var (session, _) = await SessionAsync();
        var capture = Captures().Start(session, Request(session) with { Duration = TimeSpan.FromSeconds(1) })!;
        await Until(() => _source.Listening);
        _source.Push(400, 10); // claims four seconds
        await capture.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.InRange(capture.Record!.Metrics!.Frames, 99, 102);
        Assert.Equal((CaptureState.Incomplete, "GamingBoost.Capture.Reason.TooShort"), (capture.State, capture.ReasonKey));
        await EndAsync(session);
    }

    [Fact]
    public async Task Live_monitoring_and_captures_share_one_helper_and_the_overlay_keeps_its_numbers()
    {
        var (session, _) = await SessionAsync();
        var watched = true;
        var captures = new CaptureManager(_source, new(_root))
        {
            ReadEnvironment = (_, _) => new() { Executable = "game.exe" }, IsGone = _ => _gameEnded, Settling = TimeSpan.Zero, KeepsLive = _ => watched,
        };
        // The capture ends while the overlay is shown, so the numbers go on without a second approval.
        var capture = captures.Start(session, Request(session))!;
        await Until(() => _source.Listening);
        _source.Push(3000, 5);
        await Until(() => capture.State == CaptureState.Capturing);
        await CaptureManager.StopAsync(capture, discard: false);
        Assert.Equal((CaptureState.Incomplete, false, session), (capture.State, _source.Stopped, captures.Monitored)); // stopped by the user after a moment
        _source.Push(3000, 5);
        await Until(() => captures.Latest is { State: CaptureState.Capturing, Frames: 3000 });

        // A capture that joins has its own clock, duration, conditions and samples.
        var second = captures.Start(session, Request(session) with { Duration = TimeSpan.FromSeconds(0.5) })!;
        await Until(() => second.State == CaptureState.WaitingForFrames);
        Assert.Equal(3000, captures.Latest!.Frames); // until its first frame the live numbers stay
        _source.Push(3000, 5, swap: 0x20);
        await second.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.InRange(second.Record!.Metrics!.Frames, 99, 102);
        Assert.Equal("game.exe", second.Record.Environment.Executable);
        Assert.Empty(second.Streams); // a single image leaves no samples in memory
        Assert.Equal((1, false, session), (_source.Runs, _source.Stopped, captures.Monitored));

        // Cancelling a capture never takes the live numbers away, and stopping them never takes the capture away.
        var third = captures.Start(session, Request(session))!;
        await CaptureManager.StopAsync(third, discard: true);
        Assert.Equal((CaptureState.Inactive, session), (third.State, captures.Monitored));
        var fourth = captures.Start(session, Request(session))!;
        captures.StopMonitoring();
        Assert.False(_source.Stopped);
        await Until(() => fourth.State == CaptureState.WaitingForFrames);
        _source.Push(3000, 5, swap: 0x30);
        await Until(() => fourth.State == CaptureState.Capturing);
        await CaptureManager.StopAsync(fourth, discard: false); // the user stopped the monitoring, so it does not come back
        await captures.IdleAsync();
        Assert.Equal((1, true, null, null), (_source.Runs, _source.Stopped, captures.Monitored, captures.Latest));
        await EndAsync(session);
    }

    [Fact]
    public async Task Live_monitoring_stores_nothing_and_ends_with_the_session()
    {
        var (session, _) = await SessionAsync();
        var captures = Captures();
        var ended = new List<string?>();
        captures.MonitoringChanged += reason => { lock (ended) ended.Add(reason); };
        Assert.True(captures.Monitor(session));
        Assert.True(captures.Monitor(session)); // already on
        await Until(() => _source.Listening);
        _source.Push(3000, 5);
        await Until(() => captures.Latest is { State: CaptureState.Capturing, Frames: 3000 });
        await EndAsync(session);
        await captures.IdleAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((1, true, null, null, false), (_source.Runs, _source.Stopped, captures.Monitored, captures.Latest, Directory.Exists(captures.Store.Folder)));
        Assert.All(ended, Assert.Null);
        Assert.False(captures.Monitor(session));

        // A refused approval is not hidden.
        (session, _) = await SessionAsync();
        captures = Captures(new FakeSource { Refusal = new(FrameSourceOutcome.Declined) });
        string? reason = null;
        captures.MonitoringChanged += why => reason ??= why;
        captures.Monitor(session);
        await Until(() => reason is not null);
        Assert.Equal(("GamingBoost.Capture.Reason.Declined", null), (reason, captures.Monitored));
        await EndAsync(session);
    }

    [Fact]
    public async Task Cancelled_capture_leaves_nothing_behind()
    {
        var (session, _) = await SessionAsync();
        var captures = Captures();
        var capture = captures.Start(session, Request(session))!;
        await Until(() => _source.Listening);
        _source.Push(3000, 5);
        await CaptureManager.StopAsync(capture, discard: true);
        Assert.Equal((CaptureState.Inactive, true, true), (capture.State, capture.Record is null, _source.Stopped));
        Assert.False(Directory.Exists(captures.Store.Folder));
        await EndAsync(session);
    }

    [Fact]
    public async Task End_of_the_session_or_of_the_game_keeps_what_was_measured_as_interrupted()
    {
        var (session, _) = await SessionAsync();
        var captures = Captures();
        var request = Request(session);
        var capture = captures.Start(session, request)!;
        await Until(() => _source.Listening);
        _source.Push(3000, 5);
        await EndAsync(session);
        await capture.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((CaptureState.Interrupted, "GamingBoost.Capture.Reason.SessionEnded", 3000), (capture.State, capture.ReasonKey, capture.Record!.Metrics!.Frames));
        Assert.Null(captures.Start(session, request));

        // PresentMon does not always notice the end of the game, so the capture has to.
        (session, _) = await SessionAsync();
        var source = new FakeSource();
        capture = Captures(source).Start(session, Request(session))!;
        await Until(() => source.Listening);
        source.Push(3000, 5);
        _gameEnded = true;
        await capture.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((CaptureState.Interrupted, "GamingBoost.Capture.Reason.GameClosed", 3000), (capture.State, capture.ReasonKey, capture.Record!.Metrics!.Frames));
        await EndAsync(session);
        _gameEnded = false;
        Assert.Equal((CaptureState.Interrupted, "GamingBoost.Capture.Reason.HelperEnded"), await EndedByHelper(new(FrameSourceOutcome.Completed), frames: 3000));
    }

    [Fact]
    public async Task Every_way_to_fail_has_its_own_state_and_reason()
    {
        const string key = "GamingBoost.Capture.Reason.";
        Assert.Equal((CaptureState.Unavailable, key + "Declined"), await Refused(new(FrameSourceOutcome.Declined)));
        Assert.Equal((CaptureState.Unavailable, key + "AccessDenied"), await Refused(new(FrameSourceOutcome.AccessDenied, Detail: "PresentMon 6")));
        Assert.Equal((CaptureState.Unavailable, key + "Component"), await Refused(new(FrameSourceOutcome.Failed, Detail: key + "Component")));
        Assert.Equal((CaptureState.Failed, key + "Helper"), await Refused(new(FrameSourceOutcome.Failed, Detail: "PresentMon 3")));
        Assert.Equal((CaptureState.Incomplete, key + "Helper"), await EndedByHelper(new(FrameSourceOutcome.Failed, Detail: "PresentMon 3"), frames: 3000));
        Assert.Equal((CaptureState.Incomplete, key + "LostEvents"), await EndedByHelper(new(FrameSourceOutcome.Completed, LostEvents: true), frames: 3000));

        var (session, _) = await SessionAsync();
        var captures = new CaptureManager(new FakeSource(), new(Path.Combine(_root, "none")))
        {
            ReadEnvironment = (_, _) => new(), IsGone = _ => false, NoFramesHint = TimeSpan.Zero, NoFramesLimit = TimeSpan.FromMilliseconds(600),
        };
        var hinted = false;
        captures.Changed += capture => hinted |= capture is { NoFramesYet: true, IsActive: true };
        var silent = captures.Start(session, Request(session))!;
        await silent.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((CaptureState.Unavailable, key + "NoFrames", true, true), (silent.State, silent.ReasonKey, silent.Record is null, hinted));
        await EndAsync(session);
    }

    [Fact]
    public void Store_keeps_results_without_samples_beyond_the_budget_and_leaves_strange_files_alone()
    {
        var store = new CaptureStore(_root) { SampleBudget = 2000 };
        Assert.Empty(store.Load());
        FrameSample[] frames = [.. Enumerable.Range(0, 200).Select(index => new FrameSample(index / 100d, 10, 10, 5, 5, 0, false))];
        CaptureRecord Record() => new() { Id = Guid.NewGuid(), GameId = "g", Game = "G", Metrics = FrameMetrics.From(frames, 0) };
        var saved = Enumerable.Range(0, 6).Select(_ => store.Save(Record(), frames)).ToArray();
        Assert.True(saved[0].SamplesKept);
        Assert.False(saved[^1].SamplesKept);
        Assert.InRange(store.SampleBytes(), 1, 2000);
        Assert.Equal(6, store.Load().Count);
        Assert.Null(store.OpenSamples(saved[^1].Id));

        var damaged = Path.Combine(store.Folder, $"{Guid.NewGuid():N}.json");
        File.WriteAllText(damaged, "{ \"Schema\": 1, ");
        File.Copy(Path.Combine(store.Folder, $"{saved[0].Id:N}.json"), Path.Combine(store.Folder, $"{Guid.NewGuid():N}.json")); // stands for another capture
        var later = Record();
        File.WriteAllText(Path.Combine(store.Folder, $"{later.Id:N}.json"), JsonSerializer.Serialize(later with { Schema = 2 }));
        Assert.Equal((6, 3), (store.Load().Count, store.Unreadable));
        Assert.True(File.Exists(damaged));
    }

    // ------------------------------------------------------------------ page

    /// <summary>The content of a tab is a logical child of its TabItem, so a cursor set there used to reach every empty area.</summary>
    [Fact]
    public Task The_hand_appears_only_over_what_acts_in_every_tab() => WpfTestThread.Run(async () =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "Portal")).FullName;
        File.WriteAllText(Path.Combine(folder, "portal.exe"), "exe");
        var settings = new TestSettings();
        var model = new GamingBoostViewModel(settings, new FakeHistoryService(), new NoNavigation(),
            new GameLocator { SteamRoots = () => [], OtherRecords = () => [new(folder, GameStore.Gog, "7", "Portal")] }, _system);
        model.Open();
        await model.Opening!;
        var window = new Window { Content = new GamingBoostPage { DataContext = model }, Background = Brushes.Black, Width = 1200, Height = 900, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        try
        {
            window.Show();
            var seen = new HashSet<Type>();
            var tabs = Tree(window).OfType<TabControl>().First();
            for (var tab = 0; tab < tabs.Items.Count; tab++)
            {
                tabs.SelectedIndex = tab;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var inner = Tree(window).OfType<TabControl>().FirstOrDefault(control => control != tabs);
                for (var part = 0; part < (inner?.Items.Count ?? 1); part++)
                {
                    if (inner is not null) inner.SelectedIndex = part;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    var empty = 0;
                    for (var y = 4d; y < window.ActualHeight; y += 8)
                        for (var x = 4d; x < window.ActualWidth; x += 8)
                        {
                            if (window.InputHitTest(new(x, y)) is not UIElement hit) continue;
                            var query = new QueryCursorEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.QueryCursorEvent };
                            hit.RaiseEvent(query);
                            var owner = Owner(hit);
                            var place = $"tab {tab}.{part} at {x},{y}: {hit.GetType().Name} in {owner?.GetType().Name ?? "nothing"}";
                            if (owner is TextBox) Assert.True(query.Cursor == Cursors.IBeam, place);
                            else Assert.True(query.Cursor == Cursors.Hand == owner is not null, place);
                            if (owner is null) empty++;
                            else seen.Add(owner.GetType());
                        }
                    Assert.True(empty > 100, $"tab {tab}.{part}");
                }
            }
            Assert.Superset(new HashSet<Type> { typeof(TabItem), typeof(Button), typeof(ListBoxItem), typeof(TextBox), typeof(CheckBox) }, seen);
        }
        finally { window.Close(); }

        // What a click acts on. A history row only shows text, and scroll bars and sliders keep the system arrow.
        static Control? Owner(DependencyObject? element)
        {
            for (; element is not null; element = VisualTreeHelper.GetParent(element))
                switch (element)
                {
                    case RepeatButton: return null;
                    case ListBoxItem { DataContext: GamingBoostHistoryRow }: return null;
                    case ButtonBase or ListBoxItem or ComboBox or TabItem or TextBox: return (Control)element;
                }
            return null;
        }

        static IEnumerable<DependencyObject> Tree(DependencyObject root)
        {
            yield return root;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
                foreach (var child in Tree(VisualTreeHelper.GetChild(root, index))) yield return child;
        }
    });

    [Fact]
    public Task Page_measures_compares_diagnoses_exports_and_writes_history() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var history = new FakeHistoryService();
        var folder = Directory.CreateDirectory(Path.Combine(_root, "Portal")).FullName;
        File.WriteAllText(Path.Combine(folder, "portal.exe"), "exe");
        var locator = new GameLocator { SteamRoots = () => [], OtherRecords = () => [new(folder, GameStore.Gog, "7", "Portal")] };
        var source = new FakeSource();
        var second = new FakeSource();
        var sources = new Queue<FakeSource>([source, second]);
        var captures = new CaptureManager(new Relay(sources.Dequeue), new(settings.DataDirectory)) { ReadEnvironment = (_, path) => new() { Executable = Path.GetFileName(path) }, IsGone = _ => false };
        var page = new GamingBoostViewModel(settings, history, new NoNavigation(), locator, _system,
            new GameSessionManager(_system, settings.DataDirectory) { PollInterval = TimeSpan.FromMilliseconds(10), RestartGrace = TimeSpan.FromMilliseconds(30) }, captures);
        var performance = page.Performance;
        page.Open();
        await page.Opening!;
        page.SetActive(true);
        page.SelectedTab = GamingBoostViewModel.PerformanceTab;
        await performance.Loading!;
        Assert.True(performance.IsEmpty);
        Assert.False(performance.StartCaptureCommand.CanExecute(null)); // no session, nothing to measure

        var process = _system.Run(Path.Combine(folder, "portal.exe"));
        page.AttachSessionCommand.Execute(null);
        await Until(() => performance.StartCaptureCommand.CanExecute(null));
        Assert.Equal((0, false, false), (source.Runs, performance.IsRefreshing, Directory.Exists(captures.Store.Folder))); // a session alone measures nothing

        async Task Measure(FakeSource from, double ms)
        {
            performance.StartCaptureCommand.Execute(null);
            Assert.False(performance.StartCaptureCommand.CanExecute(null));
            await Until(() => from.Listening);
            Assert.True(performance.IsRefreshing);
            from.Push((int)(30_000 / ms), ms);
            page.SetActive(false);
            Assert.False(performance.IsRefreshing); // hidden: the capture goes on, the drawing does not
            page.SetActive(true);
            await Until(() => performance.CaptureStateText == CaptureText.Text("GamingBoost.Capture.State.Capturing"));
            var rows = performance.Rows.Count;
            performance.StopCaptureCommand.Execute(null);
            await Until(() => performance.Rows.Count == rows + 1);
            Assert.False(performance.IsRefreshing);
        }
        (performance.Scenario, performance.FpsLimit, performance.Delay) = ("=Benchmark", "144", performance.Delays[0]);
        await Measure(source, 10);
        await Measure(second, 8);
        Assert.Equal(new double?[] { 125, 100 }, performance.Rows.Select(row => (double?)Math.Round(row.Record.Metrics!.AverageFps, 3)));
        Assert.Equal((144d, "=Benchmark"), (performance.Rows[0].Record.Conditions.FpsLimit, performance.Rows[0].Record.Conditions.Scenario));
        Assert.NotEmpty(performance.Findings);

        performance.Rows[1].IsBefore = true;
        performance.Rows[0].IsBefore = true;
        performance.Rows[0].IsAfter = true; // a capture is on one side only
        Assert.True(performance.HasComparison);
        Assert.Equal(CaptureText.VerdictOf(ComparisonVerdict.ObservedImprovement), performance.Comparison[0].Verdict);
        await performance.SaveComparisonCommand.ExecuteAsync(null);
        Assert.Equal(HistoryType.GamingBoost, Assert.Single(history.Records).Type);
        // The stored line keeps the source language; on screen its metric and verdict follow the current one, old entries included.
        var shown = PresentationText.Translate(history.Records[0].Message!, System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        Assert.StartsWith("Average FPS:", shown);
        Assert.DoesNotContain("Melhora", shown);
        performance.Rows[0].IsAfter = false;
        Assert.False(performance.HasComparison);
        performance.OpenComparisonCommand.Execute(Assert.Single(performance.SavedComparisons));
        Assert.True(performance.HasComparison);

        // Files for other people say what was measured, not whose PC it was.
        var session = Assert.Single(page.Sessions).Session;
        var exported = new List<string>();
        page.PickExportFile = name => { exported.Add(Path.Combine(_root, exported.Count + Path.GetExtension(name))); return exported[^1]; };
        foreach (var export in new[] { performance.ExportReportCommand, performance.ExportMetricsCommand, performance.ExportJsonCommand, performance.ExportSamplesCommand, performance.ExportComparisonCommand })
            await export.ExecuteAsync(null);
        Assert.Equal([".txt", ".csv", ".json", ".csv", ".txt"], exported.Select(Path.GetExtension));
        var texts = exported.Select(File.ReadAllText).ToArray();
        foreach (var text in texts)
            foreach (var secret in new[] { _root, folder, Environment.MachineName, session.Id.ToString(), session.Game.Id }) Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("'=Benchmark", texts[1]); // never a formula in a spreadsheet
        Assert.Equal("wincore-game-capture", JsonDocument.Parse(texts[2]).RootElement.GetProperty("format").GetString());
        Assert.Equal(3751, texts[3].Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);

        process.Exit();
        await Until(() => history.Records.Count == 2);
        Assert.Contains("Captura de 30 s: média de 100 FPS", history.Records.Single(record => record.Message!.Contains("Captura de")).Message);

        page.Confirm = (_, _, _) => false;
        performance.DeleteCaptureCommand.Execute(null);
        Assert.Equal(2, performance.Rows.Count);
        page.Confirm = (_, _, _) => true;
        performance.DeleteCaptureCommand.Execute(null);
        performance.DeleteCaptureCommand.Execute(null);
        Assert.True(performance.IsEmpty);
        await page.ShutdownAsync();
        Directory.Delete(settings.DataDirectory, recursive: true);
    });

    // ------------------------------------------------------------------ fixtures

    private sealed class Relay(Func<IFrameSource> next) : IFrameSource
    {
        public bool NeedsApproval => false;
        public Task<FrameSourceResult> RunAsync(ProcessIdentity target, TimeSpan limit, FrameBytes receive, Action started, CancellationToken stop) => next().RunAsync(target, limit, receive, started, stop);
    }

    private sealed class NoNavigation : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }

    private CaptureManager Captures(IFrameSource? source = null) => new(source ?? _source, new(_root)) { ReadEnvironment = (_, _) => new(), IsGone = _ => _gameEnded };
    private static CaptureRequest Request(GameSession session) => new(session.Process!.Id, session.Process.Path, null, TimeSpan.Zero, new());

    private async Task<(GameSession Session, FakeGamingSystem.FakeProcess Process)> SessionAsync()
    {
        var name = Guid.NewGuid().ToString("N");
        var game = new LibraryGame { Id = "manual:" + name, Name = "Game", Store = GameStore.Manual, Root = Path.Combine(_root, name), Executable = Path.Combine(_root, name, "game.exe") };
        var process = _system.Run(game.Executable);
        var session = new GameSessionManager(_system, _root) { PollInterval = TimeSpan.FromMilliseconds(10), RestartGrace = TimeSpan.FromMilliseconds(30) }.Start(game, GameProfile.Default, launch: false)!;
        await Until(() => session.State == SessionState.Running && session.Process is not null);
        return (session, process);
    }

    private static async Task EndAsync(GameSession session)
    {
        session.Ending.Cancel();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private async Task<(CaptureState, string?)> Refused(FrameSourceResult result)
    {
        var (session, _) = await SessionAsync();
        var capture = Captures(new FakeSource { Refusal = result }).Start(session, Request(session))!;
        await capture.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Null(capture.Record);
        await EndAsync(session);
        return (capture.State, capture.ReasonKey);
    }

    private async Task<(CaptureState, string?)> EndedByHelper(FrameSourceResult result, int frames)
    {
        var (session, _) = await SessionAsync();
        var source = new FakeSource();
        var capture = Captures(source).Start(session, Request(session))!;
        await Until(() => source.Listening);
        source.Push(frames, 5);
        source.End(result);
        await capture.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(frames, capture.Record!.Metrics!.Frames);
        await EndAsync(session);
        return (capture.State, capture.ReasonKey);
    }

    private static async Task Until(Func<bool> condition)
    {
        var limit = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(limit.Elapsed < TimeSpan.FromSeconds(15), "the expected state was not reached");
            await Task.Delay(5);
        }
    }
}
