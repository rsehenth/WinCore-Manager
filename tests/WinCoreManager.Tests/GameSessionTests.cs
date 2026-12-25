using System.Diagnostics;
using System.IO;
using System.Windows.Data;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>Stands in for Windows: no test in this file reads or changes a real power plan, process or priority.</summary>
internal sealed class FakeGamingSystem : IGamingSystem
{
    internal static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    internal static readonly Guid Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    private readonly Lock _gate = new();
    private readonly List<FakeProcess> _processes = [];
    private Guid _plan = Balanced;
    private int _pid = 100;

    internal List<PowerPlanChoice> Plans { get; } = [new(Balanced, "Balanced"), new(GameProfile.HighPerformancePlan, "High performance"), new(Saver, "Power saver")];
    internal Guid Plan { get { lock (_gate) return _plan; } set { lock (_gate) _plan = value; } }
    internal List<string> Closed { get; } = [];
    internal ProcessOutcome CloseOutcome { get; set; } = ProcessOutcome.Closed;
    internal Action? OnSetPlan { get; set; }
    internal Func<LibraryGame, FakeProcess?>? OnLaunch { get; set; }
    internal int Launches { get; private set; }
    internal int Searches { get; private set; }

    internal FakeProcess Run(string path, bool refusesPriority = false, int? pid = null)
    {
        lock (_gate)
        {
            var process = new FakeProcess(new(pid ?? ++_pid, Stopwatch.GetTimestamp()), path) { RefusesPriority = refusesPriority };
            _processes.Add(process);
            return process;
        }
    }

    public IReadOnlyList<PowerPlanChoice> PowerPlans() => Plans;
    public Guid ActivePlan() => Plan;
    public void SetPlan(Guid before, Guid after)
    {
        OnSetPlan?.Invoke();
        Assert.Equal(before, Plan);
        Plan = after;
    }

    public IGameProcess? Find(string executable)
    {
        lock (_gate)
        {
            Searches++;
            return _processes.Find(process => !process.HasExited && GameLibrary.SamePath(process.Path, executable));
        }
    }

    public IGameProcess? Front(int pid) { lock (_gate) return _processes.Find(process => !process.HasExited && process.Id.Pid == pid); }
    public IGameProcess? Open(ProcessIdentity id) { lock (_gate) return _processes.Find(process => !process.HasExited && process.Id == id); }
    public IReadOnlyList<RunningApp> Apps(CancellationToken cancellation) { lock (_gate) return [.. _processes.Where(process => !process.HasExited).Select(process => new RunningApp(process.Id, process.Path))]; }
    public Task<ProcessOutcome> CloseAsync(string executable, CancellationToken cancellation)
    {
        Closed.Add(executable);
        return Task.FromResult(CloseOutcome);
    }

    public void Launch(LibraryGame game)
    {
        Launches++;
        OnLaunch?.Invoke(game);
    }

    internal sealed class FakeProcess(ProcessIdentity id, string path) : IGameProcess
    {
        private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ProcessIdentity Id { get; } = id;
        public string Path { get; } = path;
        public bool HasExited => _ended.Task.IsCompleted;
        internal bool RefusesPriority { get; init; }
        public ProcessPriorityClass? Priority { get; set; } = ProcessPriorityClass.Normal;
        public Task WaitForExitAsync(CancellationToken cancellation) => _ended.Task.WaitAsync(cancellation);
        public bool TrySetPriority(ProcessPriorityClass priority)
        {
            if (RefusesPriority) return false;
            Priority = priority;
            return true;
        }
        internal void Exit() => _ended.TrySetResult();
        public void Dispose() { }
    }
}

public sealed class GameSessionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WinCoreGameSessionTests-").FullName;
    private readonly FakeGamingSystem _system = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Journal => Path.Combine(_root, GameSessionManager.FileName);

    // ------------------------------------------------------------------ life of a session

    [Fact]
    public async Task Session_writes_down_the_original_applies_follows_the_game_and_restores()
    {
        var game = Game("one");
        var written = "";
        _system.OnSetPlan = () => written = written.Length == 0 ? File.ReadAllText(Journal) : written;
        _system.OnLaunch = _ => _system.Run(game.Executable!);
        var manager = Manager();
        var session = manager.Start(game, GameProfile.Performance, launch: true)!;
        Assert.Null(manager.Start(game, GameProfile.Performance, launch: true));

        await Until(() => session.State == SessionState.Running);
        var process = (FakeGamingSystem.FakeProcess)_system.Find(game.Executable!)!;
        Assert.Contains(FakeGamingSystem.Balanced.ToString("D"), written);
        Assert.Equal((GameProfile.HighPerformancePlan, ProcessPriorityClass.AboveNormal, 1), (_system.Plan, process.Priority, _system.Launches));
        Assert.All(session.Adjustments, item => Assert.Equal(AdjustmentState.Applied, item.State));

        process.Exit();
        await session.Completion;
        Assert.Equal((SessionState.Finished, FakeGamingSystem.Balanced), (session.State, _system.Plan));
        Assert.Equal([AdjustmentState.Restored, AdjustmentState.EndedWithGame], session.Adjustments.Select(item => item.State));
        Assert.False(File.Exists(Journal));
        Assert.Empty(manager.Active);

        // Nothing keeps looking for processes once the session is over.
        var searches = _system.Searches;
        await Task.Delay(100);
        Assert.Equal(searches, _system.Searches);
    }

    [Fact]
    public async Task Ending_a_session_restores_and_leaves_the_game_open()
    {
        var game = Game("open");
        var process = _system.Run(game.Executable!);
        var manager = Manager();
        var session = manager.Start(game, GameProfile.Performance, launch: false)!;
        await Until(() => session.State == SessionState.Running);

        await manager.EndAsync(session);

        Assert.False(process.HasExited);
        Assert.Equal((SessionState.Finished, FakeGamingSystem.Balanced, ProcessPriorityClass.Normal, 0),
            (session.State, _system.Plan, process.Priority!.Value, _system.Launches));
    }

    [Fact]
    public async Task Launcher_is_not_the_game_and_a_restarted_game_stays_in_the_same_session()
    {
        var game = Game("slow");
        _system.Run(Path.Combine(game.Root, "launcher.exe"));
        var session = Manager(grace: 2000).Start(game, GameProfile.Performance, launch: true)!;
        await Until(() => session.State == SessionState.Waiting);
        await Task.Delay(60);
        Assert.Equal((SessionState.Waiting, false), (session.State, session.GameSeen));

        var first = _system.Run(game.Executable!);
        await Until(() => session.State == SessionState.Running);
        first.Exit();
        await Until(() => session.State == SessionState.Waiting);
        Assert.Equal(GameProfile.HighPerformancePlan, _system.Plan);
        var second = _system.Run(game.Executable!);
        await Until(() => session.State == SessionState.Running && second.Priority == ProcessPriorityClass.AboveNormal);
        Assert.Single(session.Adjustments, item => item.Kind == AdjustmentKind.Priority);
        second.Exit();
        await session.Completion;
        Assert.Equal(SessionState.Finished, session.State);
    }

    [Fact]
    public async Task Program_picked_by_the_user_becomes_the_game()
    {
        var game = Game("unknown");
        game.Executable = null;
        var process = _system.Run(Path.Combine(_root, "elsewhere", "real.exe"));
        var manager = Manager();
        var session = manager.Start(game, GameProfile.Default, launch: false)!;
        await Until(() => session.State == SessionState.Waiting);

        manager.Pick(session, process.Id with { Created = 1 });
        await Task.Delay(60);
        Assert.Equal(SessionState.Waiting, session.State);
        manager.Pick(session, process.Id);
        await Until(() => session.State == SessionState.Running);
        Assert.Equal((process.Path, true), (game.Executable, game.ExecutableChosen));
        process.Exit();
        await session.Completion;
    }

    [Fact]
    public async Task Failures_and_cancellation_restore_and_are_reported()
    {
        var game = Game("fails");
        _system.OnLaunch = _ => throw new GamingBoostException("GamingBoost.Session.Error.Launch");
        var failed = Manager().Start(game, GameProfile.Performance, launch: true)!;
        await failed.Completion;
        Assert.Equal((SessionState.Failed, "GamingBoost.Session.Error.Launch", FakeGamingSystem.Balanced), (failed.State, failed.FailureKey, _system.Plan));

        _system.OnLaunch = null;
        var manager = Manager();
        var cancelled = manager.Start(game, GameProfile.Performance, launch: true)!;
        await Until(() => cancelled.State == SessionState.Waiting);
        await manager.EndAllAsync();
        Assert.Equal((SessionState.FinishedWithWarnings, false, FakeGamingSystem.Balanced), (cancelled.State, cancelled.GameSeen, _system.Plan));

        // The game never opens: the session does not wait forever.
        var expired = Manager(limit: 50).Start(game, GameProfile.Performance, launch: true)!;
        await expired.Completion;
        Assert.Equal((SessionState.FinishedWithWarnings, FakeGamingSystem.Balanced), (expired.State, _system.Plan));
    }

    [Fact]
    public async Task Refused_options_are_shown_while_the_others_work()
    {
        var game = Game("partial");
        _system.Plans.RemoveAll(plan => plan.Id == GameProfile.HighPerformancePlan);
        _system.CloseOutcome = ProcessOutcome.Unconfirmed;
        var process = _system.Run(game.Executable!, refusesPriority: true);
        var profile = GameProfile.Performance with { Id = "p", CloseApps = ["chat.exe"] };
        var session = Manager().Start(game, profile, launch: false)!;
        await Until(() => session.State == SessionState.Running);
        process.Exit();
        await session.Completion;

        Assert.Equal(["chat.exe"], _system.Closed);
        Assert.Equal([(AdjustmentKind.CloseApp, AdjustmentState.StillOpen), (AdjustmentKind.PowerPlan, AdjustmentState.Unavailable), (AdjustmentKind.Priority, AdjustmentState.Unavailable)],
            session.Adjustments.Select(item => (item.Kind, item.State)));
        Assert.Equal((SessionState.FinishedWithWarnings, FakeGamingSystem.Balanced), (session.State, _system.Plan));
    }

    // ------------------------------------------------------------------ changes made by others

    [Fact]
    public async Task Choice_made_by_the_user_during_the_session_is_kept()
    {
        var game = Game("changed");
        var process = _system.Run(game.Executable!);
        var manager = Manager();
        var session = manager.Start(game, GameProfile.Performance, launch: false)!;
        await Until(() => session.State == SessionState.Running);
        _system.Plan = FakeGamingSystem.Saver;
        process.Priority = ProcessPriorityClass.BelowNormal;

        await manager.EndAsync(session);

        Assert.Equal((FakeGamingSystem.Saver, ProcessPriorityClass.BelowNormal), (_system.Plan, process.Priority));
        Assert.All(session.Adjustments, item => Assert.Equal(AdjustmentState.ChangedByUser, item.State));
        Assert.Equal(SessionState.FinishedWithWarnings, session.State);
    }

    [Fact]
    public async Task Two_games_share_one_power_plan_and_the_last_one_restores_it()
    {
        var manager = Manager();
        var saver = new GameProfile { Id = "s", Name = "s", GameId = "x", PowerPlan = FakeGamingSystem.Saver };
        var (one, two, three) = (Game("a"), Game("b"), Game("c"));
        foreach (var game in new[] { one, two, three }) _system.Run(game.Executable!);
        var first = manager.Start(one, GameProfile.Performance, launch: false)!;
        await Until(() => first.State == SessionState.Running);
        var second = manager.Start(two, GameProfile.Performance, launch: false)!;
        var third = manager.Start(three, saver, launch: false)!;
        await Until(() => second.State == SessionState.Running && third.State == SessionState.Running);

        await manager.EndAsync(third);
        Assert.Equal(AdjustmentState.UsedByOtherSession, Assert.Single(third.Adjustments).State);
        await manager.EndAsync(first);
        Assert.Equal(AdjustmentState.HeldByOtherSession, first.Adjustments[0].State);
        Assert.Equal(GameProfile.HighPerformancePlan, _system.Plan);
        await manager.EndAsync(second);
        Assert.Equal((AdjustmentState.Restored, FakeGamingSystem.Balanced), (second.Adjustments[0].State, _system.Plan));
    }

    // ------------------------------------------------------------------ recovery

    [Fact]
    public async Task Interrupted_session_is_found_on_the_next_start_and_undone_once()
    {
        var game = Game("crash");
        var process = _system.Run(game.Executable!);
        var running = Manager().Start(game, GameProfile.Performance, launch: false)!;
        await Until(() => running.State == SessionState.Running);

        // The next run of WinCore sees only the file the first one left.
        var next = Directory.CreateDirectory(Path.Combine(_root, "next")).FullName;
        File.Copy(Journal, Path.Combine(next, GameSessionManager.FileName));
        var manager = new GameSessionManager(_system, next);
        Assert.Equal("crash", Assert.Single(manager.Interrupted).Game);
        Assert.Null(manager.Start(Game("another"), GameProfile.Performance, launch: false));

        // The process ended and its number now belongs to a program that must not be touched.
        process.Exit();
        var stranger = _system.Run(Path.Combine(_root, "stranger.exe"), pid: process.Id.Pid);
        stranger.Priority = ProcessPriorityClass.AboveNormal;
        var record = Assert.Single(manager.Recover());

        Assert.Equal([AdjustmentState.Restored, AdjustmentState.EndedWithGame], record.Adjustments.Select(item => item.State));
        Assert.Equal((FakeGamingSystem.Balanced, ProcessPriorityClass.AboveNormal), (_system.Plan, stranger.Priority));
        Assert.Empty(manager.Interrupted);
        Assert.False(File.Exists(Path.Combine(next, GameSessionManager.FileName)));
        await running.Completion;
    }

    [Theory]
    [InlineData("before", "10000000-0000-0000-0000-000000000000")]
    [InlineData("before", "not a plan")]
    [InlineData("after", "a1841308-3541-4fab-bc81-f71556f20b4a")]
    public void Edited_session_file_cannot_cause_a_change_wincore_did_not_make(string field, string value)
    {
        _system.Plan = GameProfile.HighPerformancePlan;
        var process = _system.Run(Path.Combine(_root, "x.exe"));
        var (before, after) = field == "before" ? (value, GameProfile.HighPerformancePlan.ToString("D")) : (FakeGamingSystem.Balanced.ToString("D"), value);
        WriteJournal(new(AdjustmentKind.PowerPlan, AdjustmentScope.Machine, "", before, after, AdjustmentState.Applied),
            new(AdjustmentKind.Priority, AdjustmentScope.Process, $"{process.Id.Pid}:{process.Id.Created}", "RealTime", "Idle", AdjustmentState.Applied));
        var manager = Manager();

        manager.Recover();

        Assert.Equal((GameProfile.HighPerformancePlan, ProcessPriorityClass.Normal), (_system.Plan, process.Priority));
        Assert.Empty(manager.Interrupted);
    }

    [Fact]
    public void Unreadable_session_file_is_announced_and_set_aside()
    {
        File.WriteAllText(Journal, "{ broken");
        var manager = Manager();
        Assert.True(manager.JournalUnreadable);
        Assert.Null(manager.Start(Game("any"), GameProfile.Performance, launch: false));

        Assert.Empty(manager.Recover());
        Assert.False(manager.JournalUnreadable || Manager().JournalUnreadable);
        Assert.Equal("{ broken", File.ReadAllText(Journal + ".unreadable"));
    }

    [Fact]
    public async Task Change_that_cannot_be_written_down_is_not_made()
    {
        var game = Game("readonly");
        Directory.CreateDirectory(Journal);
        var process = _system.Run(game.Executable!);
        var session = Manager().Start(game, GameProfile.Performance, launch: false)!;
        await Until(() => session.State == SessionState.Running);
        Assert.Equal((FakeGamingSystem.Balanced, ProcessPriorityClass.Normal), (_system.Plan, process.Priority));
        process.Exit();
        await session.Completion;
        Assert.Equal(SessionState.FinishedWithWarnings, session.State);
    }

    // ------------------------------------------------------------------ real process

    [Fact]
    public async Task Windows_adapter_follows_a_real_helper_process_and_its_priority()
    {
        // The only real process of these tests: a copy of a console tool that waits and changes nothing.
        var executable = Path.Combine(_root, "wincore-session-helper.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "waitfor.exe"), executable);
        using var helper = Process.Start(new ProcessStartInfo(executable, "/t 60 WinCoreSessionTest" + Environment.ProcessId) { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            var system = new WindowsGamingSystem();
            using var game = system.Find(executable);
            Assert.Equal(helper.Id, game!.Id.Pid);
            Assert.Null(system.Open(game.Id with { Created = game.Id.Created + 1 }));
            // The helper inherits the priority of the test process, which CI runs below normal.
            Assert.Equal(helper.PriorityClass, game.Priority);
            Assert.False(game.TrySetPriority(ProcessPriorityClass.RealTime));
            Assert.True(game.TrySetPriority(ProcessPriorityClass.AboveNormal));
            helper.Refresh();
            Assert.Equal(ProcessPriorityClass.AboveNormal, helper.PriorityClass);

            var ended = game.WaitForExitAsync(CancellationToken.None);
            Assert.False(ended.IsCompleted);
            helper.Kill();
            await ended.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(game.HasExited);
            Assert.Null(system.Find(executable));
        }
        finally
        {
            if (!helper.HasExited) helper.Kill();
            await helper.WaitForExitAsync();
        }
    }

    // ------------------------------------------------------------------ page

    [Fact]
    public Task Page_runs_a_session_from_profile_to_history() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var history = new FakeHistoryService();
        var folder = Path.Combine(_root, "Portal");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "portal.exe"), "exe");
        var locator = new GameLocator { SteamRoots = () => [], OtherRecords = () => [new(folder, GameStore.Gog, "7", "Portal")] };
        GamingBoostViewModel Page() => new(settings, history, new NoNavigation(), locator, _system,
            new GameSessionManager(_system, settings.DataDirectory) { PollInterval = TimeSpan.FromMilliseconds(10), RestartGrace = TimeSpan.FromMilliseconds(30) });
        var page = Page();
        // Before the first visit there is no file, search, timer or process.
        Assert.False(Directory.Exists(settings.DataDirectory));
        Assert.Equal(0, _system.Searches);
        page.Open();
        await page.Opening!;
        var game = Assert.Single(page.LibraryGames);
        Assert.Equal(("Portal", "GOG", Path.Combine(folder, "portal.exe")), (game.Name, game.StoreText, game.ExecutablePath));

        // A template cannot be edited; its copy can, and the game uses it only after the user says so.
        page.SelectedProfile = page.Profiles[1];
        page.SelectedProfile.PriorityIndex = 0;
        Assert.Equal(GamePriority.AboveNormal, GameProfile.Performance.Priority);
        Assert.Equal(2, page.SelectedProfile.PriorityIndex);
        page.DuplicateProfileCommand.Execute(null);
        var own = page.SelectedProfile!;
        own.Name = "Quiet";
        own.PriorityIndex = 0;
        Assert.Equal(GameProfile.DefaultId, game.Game.ProfileId);
        page.UseProfileCommand.Execute(null);

        // An exported profile comes back under another name and changes nothing by itself.
        var file = Path.Combine(_root, "shared.json");
        page.PickExportFile = _ => file;
        page.PickImportFile = () => file;
        page.ExportProfileCommand.Execute(null);
        page.ImportProfileCommand.Execute(null);
        Assert.Same(game, page.Import!.Target);
        Assert.Equal(3, page.Profiles.Count);
        page.ConfirmImportCommand.Execute(null);
        Assert.Equal(["Padrão", "Desempenho", "Quiet", "Quiet (2)"], page.Profiles.Select(row => row.Name));
        Assert.Equal((own.Profile.Id, FakeGamingSystem.Balanced), (game.Game.ProfileId, _system.Plan));

        var process = _system.Run(game.ExecutablePath!);
        page.SetActive(true);
        page.AttachSessionCommand.Execute(null);
        var session = Assert.Single(page.Sessions);
        await Until(() => session.Session.State == SessionState.Running && page.IsClockRunning);
        Assert.False(page.StartSessionCommand.CanExecute(null));
        Assert.False(page.RemoveGameCommand.CanExecute(null));
        Assert.Equal(ModuleActivity.Working, page.Activity.Value); // the menu icon moves while a session runs
        page.SetActive(false);
        Assert.False(page.IsClockRunning);
        await Task.Delay(1100);
        process.Exit();
        await Until(() => history.Records.Count == 1);
        await page.ShutdownAsync();
        Assert.Equal(ModuleActivity.Completed, page.Activity.Value);

        var record = history.Records[0];
        Assert.Equal((HistoryType.GamingBoost, HistoryStatus.Success, "Portal"), (record.Type, record.Status, record.Target));
        Assert.Equal(session.Session.Started, record.Timestamp);
        Assert.True(record.DurationMs >= 1000);
        Assert.Equal("Estado final: Finalizada\nPerfil: Quiet\nPlano de energia: original restaurado", record.Message);
        Assert.Equal("Final state: Finished\nProfile: Quiet\nPower plan: original restored",
            PresentationText.Translate(record.Message, System.Globalization.CultureInfo.GetCultureInfo("en-US")));

        page = Page();
        page.Open();
        await page.Opening!;
        game = Assert.Single(page.LibraryGames);
        Assert.Equal(("Quiet", true), (game.ProfileText, game.Game.PlayedSeconds >= 1));
        Assert.Equal(record.Timestamp, game.Game.LastSession);
        Directory.Delete(settings.DataDirectory, recursive: true);
    });

    [Fact]
    public Task Global_profile_acts_only_in_a_session_and_is_undone_at_the_end() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var history = new FakeHistoryService();
        var folder = Directory.CreateDirectory(Path.Combine(_root, "Portal")).FullName;
        File.WriteAllText(Path.Combine(folder, "portal.exe"), "exe");
        var page = new GamingBoostViewModel(settings, history, new NoNavigation(),
            new GameLocator { SteamRoots = () => [], OtherRecords = () => [new(folder, GameStore.Gog, "7", "Portal")] }, _system,
            new GameSessionManager(_system, settings.DataDirectory) { PollInterval = TimeSpan.FromMilliseconds(10), RestartGrace = TimeSpan.FromMilliseconds(30) });
        page.Open();
        await page.Opening!;
        var game = Assert.Single(page.LibraryGames);
        var process = _system.Run(game.ExecutablePath!);

        // Editing, switching on and looking at it leave Windows and the game alone.
        page.EditedProfile!.PriorityIndex = 2;
        page.UseGlobalProfile = true;
        Assert.Equal((GameProfile.GlobalId, "Perfil global"), (page.AssignedProfile!.Profile.Id, page.AssignedProfile.Name));
        Assert.Equal(["Perfil global", "Não alterar nada", "Desempenho"], page.Profiles.Select(row => row.Name));
        Assert.Equal((FakeGamingSystem.Balanced, ProcessPriorityClass.Normal), (_system.Plan, process.Priority!.Value));

        page.AttachSessionCommand.Execute(null);
        var session = Assert.Single(page.Sessions);
        await Until(() => session.Session.State == SessionState.Running);
        Assert.Equal(ProcessPriorityClass.AboveNormal, process.Priority);
        // Switched off in the middle of a session: what was applied is still known and given back.
        page.UseGlobalProfile = false;
        page.EndSessionCommand.Execute(session);
        await Until(() => history.Records.Count == 1);
        Assert.Equal(ProcessPriorityClass.Normal, process.Priority);
        Assert.Contains("Profile: Global profile", PresentationText.Translate(history.Records[0].Message, System.Globalization.CultureInfo.GetCultureInfo("en-US")));
        await page.ShutdownAsync();
        Directory.Delete(settings.DataDirectory, recursive: true);
    });

    [Fact]
    public Task Page_detects_once_and_remembers_an_added_folder() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var searches = 0;
        var page = new GamingBoostViewModel(settings, new FakeHistoryService(), new NoNavigation(),
            new GameLocator { SteamRoots = () => { searches++; return []; }, OtherRecords = () => [] }, _system);
        page.Open();
        await page.Opening!;
        page.Open();
        await page.Opening!;
        Assert.Equal(1, searches);
        Assert.True(page.ShowEmptyLibrary);

        var empty = Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName;
        page.PickFolder = () => empty;
        await page.AddFolderCommand.ExecuteAsync(null);
        Assert.Contains(empty, page.Notice);
        Assert.Empty(page.LibraryGames);

        var program = Path.Combine(_root, "Added", "Binaries", "Win32", "Added.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.WriteAllText(program, "exe");
        page.PickFolder = () => Path.Combine(_root, "Added");
        await page.AddFolderCommand.ExecuteAsync(null);
        Assert.Equal("", page.Notice);
        Assert.Equal(program, Assert.Single(new GameLibrary(settings.DataDirectory).Data.Games).Executable);

        // A language change from another thread must reach the bound lists and the widget texts on their own thread.
        var widget = new WinCoreManager.Views.WidgetBody { Look = WinCoreManager.Models.WidgetLook.Default };
        CollectionViewSource.GetDefaultView(page.Performance.SavedComparisons);
        var thread = Environment.CurrentManagedThreadId;
        var refreshedOn = 0;
        page.PropertyChanged += (_, e) => { if (e.PropertyName == "") refreshedOn = Environment.CurrentManagedThreadId; };
        await Task.Run(() => LocalizationService.Current.Apply(LocalizationService.English));
        Assert.Equal(thread, refreshedOn);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal(LocalizationService.Current["Widget.StatusActive"], widget.StatusText.Text);
        Directory.Delete(settings.DataDirectory, recursive: true);
    });

    // ------------------------------------------------------------------ fixtures

    private LibraryGame Game(string name) => new()
    {
        Id = "manual:" + name, Name = name, Store = GameStore.Manual, Root = Path.Combine(_root, name), Executable = Path.Combine(_root, name, "game.exe"),
    };

    private GameSessionManager Manager(int limit = 20_000, int grace = 30) => new(_system, _root)
    {
        PollInterval = TimeSpan.FromMilliseconds(10), StartLimit = TimeSpan.FromMilliseconds(limit), RestartGrace = TimeSpan.FromMilliseconds(grace),
    };

    private void WriteJournal(params Adjustment[] adjustments) =>
        GameFiles.WriteJson(Journal, new SessionJournal(1, [new(Guid.NewGuid(), "id", "Game", "Profile", DateTimeOffset.Now, adjustments)]));

    private static async Task Until(Func<bool> condition)
    {
        var limit = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(limit.Elapsed < TimeSpan.FromSeconds(15), "the expected state was not reached");
            await Task.Delay(5);
        }
    }

    private sealed class NoNavigation : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }
}
