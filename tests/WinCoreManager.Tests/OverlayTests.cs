using System.Diagnostics;
using System.IO;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>Game overlay: its life follows the session, it never invents numbers and never ends up off screen. Fakes only.</summary>
public sealed class OverlayTests
{
    private const int GamePid = 42;

    [Fact]
    public void Overlay_follows_the_session_and_leaves_nothing_behind()
    {
        var telemetry = new Telemetry
        {
            // A capture of another session must not feed this overlay.
            Latest = new(default, Guid.NewGuid(), "Other", CaptureState.Capturing, TimeSpan.Zero, 10, 99, 10, 99, 99, null, null, new SystemReading()),
        };
        var desktop = new Desktop();
        var windows = new List<Window>();
        var measured = 0;
        using var controller = new OverlayController(telemetry, () => { var window = new Window(); windows.Add(window); return window; }, desktop)
        {
            SettingsOf = _ => OverlaySettings.For(OverlayPreset.Performance) with { ShowInSession = true, MeasureInSession = true },
            Measure = _ => measured++,
        };
        var session = new GameSession(new LibraryGame { Id = "g", Name = "G" }, GameProfile.Default, launch: false) { State = SessionState.Waiting };

        desktop.Process = 7;
        controller.Follow(session);
        Assert.Empty(windows);
        Assert.NotNull(desktop.Pressed);

        session.State = SessionState.Running;
        session.Process = new(new ProcessIdentity(GamePid, 1), "game.exe");
        desktop.Process = GamePid;
        controller.Follow(session);
        controller.Follow(session);

        Assert.Equal(1, measured);
        var overlay = Assert.Single(windows);
        Assert.True(overlay.Visible);
        Assert.Equal("–", overlay.Content!.Items.First(item => item.Metric == OverlayMetric.Fps).Value);
        Assert.Equal("GamingBoost.Overlay.NoCapture", overlay.Content.Note);

        desktop.Process = 7; // Another program in front.
        controller.Tick();
        Assert.False(overlay.Visible);

        desktop.Process = GamePid;
        desktop.Pressed!();
        Assert.False(controller.Requested);
        Assert.False(overlay.Visible);

        controller.Follow(null);
        Assert.True(overlay.Disposed);
        Assert.Null(desktop.Pressed);
        Assert.Null(controller.Session);

        // The next session gets its own window, shortcut and capture request.
        var next = new GameSession(session.Game, GameProfile.Default, launch: false) { State = SessionState.Running, Process = session.Process };
        controller.Follow(next);
        Assert.Equal((2, 2, true), (windows.Count, measured, windows[1].Visible));
        Assert.NotNull(desktop.Pressed);
        controller.Dispose();
        Assert.True(windows[1].Disposed);
        Assert.Null(desktop.Pressed);
    }

    [Fact]
    public void Session_that_ends_while_the_overlay_is_being_positioned_leaves_no_shortcut_behind()
    {
        var desktop = new Desktop();
        using var controller = new OverlayController(new Telemetry(), () => new Window { AnswersOnDispose = true }, desktop);
        var session = new GameSession(new LibraryGame { Id = "g", Name = "G" }, GameProfile.Default, launch: false) { State = SessionState.Running };
        controller.Follow(session);
        controller.Position(OverlaySettings.For(OverlayPreset.Minimal), _ => { });
        controller.Follow(null);
        Assert.Null(desktop.Pressed);
        Assert.Equal((false, false), (controller.Requested, controller.IsOnScreen));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)] // Windows would ask for approval in the middle of the game
    public void Restarted_game_is_monitored_again_only_without_a_new_approval(bool free, int expected)
    {
        var measured = 0;
        using var controller = new OverlayController(new Telemetry(), () => new Window(), new Desktop())
        {
            SettingsOf = _ => OverlaySettings.For(OverlayPreset.Minimal) with { MeasureInSession = true }, Measure = _ => measured++, MayMeasureAgain = () => free,
        };
        var session = new GameSession(new LibraryGame { Id = "g", Name = "G" }, GameProfile.Default, launch: false) { State = SessionState.Running, Process = new(new ProcessIdentity(1, 1), "game.exe") };
        controller.Follow(session);
        session.Process = new(new ProcessIdentity(2, 2), "game.exe");
        controller.Follow(session);
        Assert.Equal(expected, measured);
    }

    [Fact]
    public void An_unchanged_preview_compares_equal_so_it_is_not_redrawn()
    {
        var settings = OverlaySettings.For(OverlayPreset.Neon);
        Assert.Equal(OverlayContent.Sample(settings, "x"), OverlayContent.Sample(settings, "x"));
    }

    [Theory]
    [InlineData(OverlayAnchor.TopLeft)]
    [InlineData(OverlayAnchor.BottomRight)]
    [InlineData(OverlayAnchor.Custom)]
    public void Overlay_stays_inside_the_monitor_it_is_shown_on(OverlayAnchor anchor)
    {
        // Saved on a large screen, shown on a small one to the left of the main screen.
        var monitor = new ScreenArea(-800, 0, 0, 600);
        var settings = OverlaySettings.For(OverlayPreset.Performance) with { Anchor = anchor, X = 1, Y = 1, Margin = 200 };

        var at = OverlayController.Place(settings, monitor, 700, 500, 1.5);

        Assert.InRange(at.X, monitor.Left, monitor.Right - 700);
        Assert.InRange(at.Y, monitor.Top, monitor.Bottom - 500);
    }

    [Theory]
    [InlineData("Ctrl+Shift+O", true)]
    [InlineData("F8", true)]
    [InlineData("O", false)]
    [InlineData("Shift+O", false)]
    [InlineData("Ctrl+Hyper+O", false)]
    public void Shortcut_never_takes_a_typing_key_from_the_game(string gesture, bool accepted) =>
        Assert.Equal(accepted, OverlayController.TryParseHotkey(gesture, out _, out _));

    [Fact]
    public Task Refused_shortcut_keeps_the_one_in_use_and_an_accepted_one_survives_a_restart() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var system = new FakeGamingSystem();
        var page = new GamingBoostViewModel(settings, new FakeHistoryService(), new NoNavigation(),
            new GameLocator { SteamRoots = () => [], OtherRecords = () => [] }, system, new GameSessionManager(system, settings.DataDirectory));
        try
        {
            page.Open();
            await page.Opening!;
            var desktop = new Desktop { Taken = "Ctrl+Alt+P" };
            page.AttachOverlay(() => new Window(), desktop);
            var editor = page.OverlayEditor;
            string? Saved() => new GameLibrary(settings.DataDirectory).Data.OverlayHotkey;

            foreach (var refused in new[] { "O", "Ctrl+Alt+P" })
            {
                editor.SetHotkey(refused);
                Assert.Equal((true, OverlayController.DefaultHotkey), (editor.HotkeyProblem, editor.Hotkey));
                Assert.Contains(refused, editor.HotkeyStatus);
            }
            Assert.Null(Saved());

            editor.SetHotkey("Ctrl+Alt+K");
            Assert.Equal((false, "Ctrl+Alt+K", "Ctrl+Alt+K"), (editor.HotkeyProblem, editor.Hotkey, Saved()));
            Assert.Null(desktop.Pressed); // outside a game the combination stays free for other programs

            // During a game a refused change must give the shortcut in use back.
            page.Overlay!.Follow(new(new LibraryGame { Id = "g", Name = "G" }, GameProfile.Default, launch: false) { State = SessionState.Running });
            editor.SetHotkey("Ctrl+Alt+P");
            Assert.Equal((true, "Ctrl+Alt+K"), (desktop.Pressed is not null, desktop.Gesture));
            editor.ResetHotkeyCommand.Execute(null);
            Assert.Equal((OverlayController.DefaultHotkey, null, OverlayController.DefaultHotkey), (editor.Hotkey, Saved(), desktop.Gesture));
            editor.ClearHotkeyCommand.Execute(null);
            Assert.Equal(("", null), (Saved(), desktop.Pressed));
        }
        finally
        {
            await page.ShutdownAsync();
            Directory.Delete(settings.DataDirectory, recursive: true);
        }
    });

    /// <summary>The text model lays its own lines out, and the user may remove every number from it.</summary>
    [Fact]
    public Task Text_model_draws_with_any_selection() => WpfTestThread.Run(() =>
    {
        var all = OverlaySettings.For(OverlayPreset.Text);
        foreach (var metrics in new[] { all.Metrics, [], [OverlayMetric.FpsGraph], Enum.GetValues<OverlayMetric>() })
        {
            var settings = all with { Metrics = metrics };
            var view = new Components.OverlayView { Settings = settings, Content = OverlayContent.Sample(settings, "Game") };
            view.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            view.Arrange(new(view.DesiredSize));
            Assert.True(metrics.Count == 0 || view.DesiredSize is { Width: > 0, Height: > 0 });
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Overlay_in_games_is_off_until_authorized_and_then_shows_over_a_recognized_game_without_a_session() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var folder = Directory.CreateTempSubdirectory("WinCoreOverlayTests-").FullName;
        var executable = Path.Combine(folder, "portal.exe");
        File.WriteAllText(executable, "exe");
        var system = new FakeGamingSystem();
        var history = new FakeHistoryService();
        var frames = new Frames();
        var page = new GamingBoostViewModel(settings, history, new NoNavigation(),
            new GameLocator { SteamRoots = () => [], OtherRecords = () => [new(folder, GameStore.Gog, "7", "Portal")] }, system,
            new GameSessionManager(system, settings.DataDirectory),
            new CaptureManager(frames, new(settings.DataDirectory)) { ReadEnvironment = (_, _) => new(), IsGone = _ => false });
        try
        {
            page.Open();
            await page.Opening!;
            var desktop = new Desktop();
            var windows = new List<Window>();
            page.AttachOverlay(() => { var window = new Window(); windows.Add(window); return window; }, desktop);
            var game = system.Run(executable);
            desktop.Process = game.Id.Pid;

            page.CheckFrontGame();
            Assert.False(page.OverlayInGames);
            Assert.Empty(windows);
            page.Confirm = (_, _, _) => false;
            page.OverlayInGames = true;
            Assert.False(page.OverlayInGames); // declined: nothing changes

            page.Confirm = (_, _, _) => true;
            page.OverlayInGames = true;
            Assert.True(page.OverlayMeasuresInGames);
            var probe = new GameSession(new LibraryGame { Id = "p", Name = "P" }, GameProfile.Default, launch: false);
            Assert.True(page.Overlay!.SettingsOf!(probe).MeasureInSession);

            page.CheckFrontGame();
            await frames.Started.Task.WaitAsync(TimeSpan.FromSeconds(10)); // measuring starts by itself
            var window = Assert.Single(windows);
            Assert.True(window.Visible);
            Assert.Empty(page.Sessions); // not an optimization session
            Assert.Empty(history.Records);
            Assert.Equal((FakeGamingSystem.Balanced, ProcessPriorityClass.Normal), (system.Plan, game.Priority!.Value));

            game.Exit();
            await frames.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(10)); // and stops with the game
            for (var wait = 0; !window.Disposed && wait < 500; wait++) await Task.Delay(10);
            Assert.True(window.Disposed);
            Assert.Null(page.Overlay.Session);
            Assert.Empty(history.Records);
        }
        finally
        {
            await page.ShutdownAsync();
            Directory.Delete(folder, recursive: true);
            Directory.Delete(settings.DataDirectory, recursive: true);
        }
    });

    private sealed class NoNavigation : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }

    private sealed class Frames : IFrameSource
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously), Stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool NeedsApproval => false;
        public async Task<FrameSourceResult> RunAsync(ProcessIdentity target, TimeSpan limit, FrameBytes receive, Action started, CancellationToken stop)
        {
            started();
            Started.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, stop); }
            catch (OperationCanceledException) { }
            Stopped.TrySetResult();
            return new(FrameSourceOutcome.Completed);
        }
    }

    private sealed class Telemetry : IGameTelemetry
    {
        public GameTelemetrySnapshot? Latest { get; init; }
        public event Action<GameTelemetrySnapshot>? Published { add { } remove { } }
    }

    private sealed class Desktop : IOverlayDesktop
    {
        internal int Process;
        internal Action? Pressed;
        internal string? Taken, Gesture;
        public (nint Window, int Process) Foreground => (1, Process);
        public bool Register(string gesture, Action pressed)
        {
            if (gesture == Taken) return false;
            (Pressed, Gesture) = (pressed, gesture);
            return true;
        }
        public void Unregister() => Pressed = null;
    }

    private sealed class Window : IOverlayWindow
    {
        internal bool Visible, Disposed;
        internal bool AnswersOnDispose { get; init; }
        private Action<OverlaySettings?>? _done;
        internal OverlayContent? Content;
        public void Show(OverlaySettings settings, OverlayContent content, nint game) => (Visible, Content) = (true, content);
        public void Hide() => Visible = false;
        public void Edit(OverlaySettings settings, OverlayContent content, Action<OverlaySettings?> done) { if (AnswersOnDispose) _done = done; else done(null); }
        public void Dispose()
        {
            Disposed = true;
            _done?.Invoke(null); // the real window gives the edit up when it closes
        }
    }
}
