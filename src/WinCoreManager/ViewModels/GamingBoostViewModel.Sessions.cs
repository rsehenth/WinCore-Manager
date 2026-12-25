using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.Services.Notifications;

namespace WinCoreManager.ViewModels;

/// <summary>A session on the page. It reads the live session, so a refresh is all it needs.</summary>
public sealed class GameSessionRow : ObservableObject
{
    internal GameSessionRow(GameSession session) => Session = session;

    internal GameSession Session { get; }
    public string Name => Session.Game.Name;
    public bool IsActive => Session.IsActive;
    public bool IsWaiting => Session.State == SessionState.Waiting;
    public bool CanEnd => Session.IsActive && Session.State != SessionState.Restoring && !Session.Ending.IsCancellationRequested;
    public string StateText => LocalizationService.Current[$"GamingBoost.Session.State.{Session.State}"];
    public string Tone => Session.State switch
    {
        SessionState.Finished => "Success",
        SessionState.FinishedWithWarnings or SessionState.RecoveryNeeded => "Warning",
        SessionState.Failed => "Danger",
        _ => "Info",
    };
    public string ProfileText => LocalizationService.Current.Format("GamingBoost.Session.Profile", GamingBoostViewModel.NameOf(Session.Profile));
    public string TimeText => LocalizationService.Current.Format("GamingBoost.Session.Time",
        Session.Started.LocalDateTime.ToString("t", LocalizationService.Current.Culture), GamingBoostViewModel.DurationText(Session.Played));
    public IReadOnlyList<string> Results => Session.Adjustments.Select(item => GamingBoostViewModel.ResultOf(item, LocalizationService.Current.Format)).ToArray();
    public string FailureText => Session.FailureKey is { } key ? LocalizationService.Current[key]
        : !Session.IsActive && !Session.GameSeen ? LocalizationService.Current["GamingBoost.Result.NotSeen"] : "";
    public string AccessibleName => $"{Name}, {StateText}";

    internal void RefreshText() => OnPropertyChanged(string.Empty);
    internal void RefreshTime() => OnPropertyChanged(nameof(TimeText));
}

/// <summary>One line of the history tab, taken from the history every module shares.</summary>
public sealed record GamingBoostHistoryRow(string Target, string Details, string Message, string When, string Duration)
{
    public string Art => Details == LocalizationService.Source("GamingBoost.History.Comparison") ? "compare" : "session";
}

public sealed partial class GamingBoostViewModel
{
    internal const int LibraryTab = 1, ProfilesTab = 2, OverlayTab = 3, PerformanceTab = 4, HistoryTab = 5;
    internal const int MeasureSection = 0, ComparisonSection = 1, DiagnosisSection = 2;
    private readonly IGamingSystem _system;
    private readonly GameSessionManager _sessions;
    private readonly List<Task> _observed = [];
    private SynchronizationContext? _ui;
    private DispatcherTimer? _clock;
    private bool _visible;

    /// <summary>Running sessions, and the last one that ended until the next begins.</summary>
    public ObservableCollection<GameSessionRow> Sessions { get; } = [];
    public ObservableCollection<GamingBoostHistoryRow> History { get; } = [];

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private bool _isHistoryEmpty;

    public bool HasSession => Sessions.Count > 0;
    public bool HasActiveSession => Sessions.Any(row => row.IsActive);
    public bool NeedsRecovery => _sessions.JournalUnreadable || _sessions.Interrupted.Count > 0;
    public string RecoveryText => _sessions.JournalUnreadable ? Text("GamingBoost.Recovery.Unreadable")
        : string.Join(Environment.NewLine, _sessions.Interrupted.Select(record => LocalizationService.Current.Format("GamingBoost.Recovery.Session",
            record.Game, record.Started.LocalDateTime.ToString("g", LocalizationService.Current.Culture))));

    partial void OnSelectedTabChanged(int value)
    {
        if (value == HistoryTab) _ = LoadHistoryAsync();
        if (value == PerformanceTab) _ = Performance.OpenAsync();
    }

    internal static string DurationText(TimeSpan time) => time.TotalSeconds < 1 ? "–"
        : string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time:mm\\:ss}");

    internal bool IsInSession(LibraryGame game) => _sessions.Active.Any(session => session.Game == game);

    /// <summary>One option and what became of it, either in the display language or as the source text the history stores.</summary>
    internal static string ResultOf(Adjustment item, Func<string, object?[], string> format)
    {
        var state = format($"GamingBoost.Adjustment.{item.State}", []);
        return format($"GamingBoost.Result.{item.Kind}", item.Kind == AdjustmentKind.CloseApp ? [item.Subject, state] : [state]);
    }

    // ------------------------------------------------------------------ session

    private bool CanStart => !IsChanging && SelectedGame is { } row && !NeedsRecovery && !IsInSession(row.Game);

    /// <summary>Applies the profile and opens the game.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private void StartSession() => Begin(launch: true);

    /// <summary>Applies the profile to a game the user already opened, or will open some other way.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private void AttachSession() => Begin(launch: false);

    private void Begin(bool launch)
    {
        if (SelectedGame is not { } game) return;
        _ui = SynchronizationContext.Current;
        ShowNotice(null);
        if (_sessions.Start(game.Game, Library.ProfileOf(game.Game), launch) is not { } session) return;
        EndGameOverlay();
        foreach (var ended in Sessions.Where(row => !row.IsActive).ToArray()) Sessions.Remove(ended);
        Sessions.Insert(0, new(session));
        _observed.RemoveAll(task => task.IsCompleted);
        _observed.Add(ObserveAsync(session));
        RefreshSessions();
    }

    [RelayCommand]
    private void EndSession(GameSessionRow? row)
    {
        if (row is null) return;
        _ = _sessions.EndAsync(row.Session);
        row.RefreshText();
    }

    internal void EndSessions()
    {
        foreach (var row in Sessions.Where(row => row.IsActive).ToArray()) EndSession(row);
    }

    /// <summary>The user says which open program is the game a session is waiting for.</summary>
    internal void PickProcess(GameSessionRow row, RunningAppRow app) => _sessions.Pick(row.Session, app.App.Id);

    private void OnSessionChanged(GameSession session)
    {
        if (_ui is { } ui) ui.Post(_ => RefreshSessions(), null);
        else RefreshSessions();
    }

    private void RefreshSessions()
    {
        foreach (var row in Sessions) row.RefreshText();
        foreach (var row in LibraryGames) row.RefreshText();
        Performance.RefreshSessions(Sessions);
        _overlay?.Follow(CurrentSession);
        RefreshOverview();
        OnPropertyChanged(nameof(HasSession));
        OnPropertyChanged(nameof(HasActiveSession));
        SyncActivity();
        OnPropertyChanged(nameof(NeedsRecovery));
        OnPropertyChanged(nameof(RecoveryText));
        StartSessionCommand.NotifyCanExecuteChanged();
        AttachSessionCommand.NotifyCanExecuteChanged();
        PlayCommand.NotifyCanExecuteChanged();
        RemoveGameCommand.NotifyCanExecuteChanged();
        ChangeExecutableCommand.NotifyCanExecuteChanged();
        UpdateClock();
    }

    private async Task ObserveAsync(GameSession session)
    {
        await session.Completion;
        if (session.GameSeen)
        {
            session.Game.LastSession = session.Started;
            session.Game.PlayedSeconds += (long)session.Played.TotalSeconds;
        }
        SaveLibrary();
        RefreshSessions();
        var cancelled = !session.GameSeen && session.Ending.IsCancellationRequested;
        await RecordAsync("GamingBoost.History.Session", session.Record, session.State, session.Played, cancelled,
            session.FailureKey ?? (session.GameSeen ? null : "GamingBoost.Result.NotSeen"), await Performance.HistoryLinesAsync(session));
        Notifications?.Publish(ModuleNotificationFactory.ForGamingSession($"gamingsession:{session.Id:N}", session.State));
    }

    // The entry carries the start of the session as its time. A later measurement can be matched to it by game and start.
    private async Task RecordAsync(string details, SessionRecord record, SessionState state, TimeSpan? played, bool cancelled, string? noteKey, IReadOnlyList<string>? captures = null)
    {
        var profile = record.Profile is "GamingBoost.Profile.Default" or "GamingBoost.Profile.Performance" or "GamingBoost.Profile.Nothing" or "GamingBoost.Profile.Global"
            ? LocalizationService.Source(record.Profile) : record.Profile;
        var lines = new List<string>
        {
            LocalizationService.Source("GamingBoost.Result.Final", LocalizationService.Source($"GamingBoost.Session.State.{state}")),
            LocalizationService.Source("GamingBoost.Result.Profile", profile),
        };
        if (noteKey is not null) lines.Add(LocalizationService.Source(noteKey));
        lines.AddRange(record.Adjustments.Select(item => ResultOf(item, LocalizationService.Source)));
        lines.AddRange(captures ?? []);
        await _history.AddAsync(new HistoryRecord
        {
            Timestamp = record.Started,
            Type = HistoryType.GamingBoost,
            Target = record.Game,
            Details = LocalizationService.Source(details),
            Status = state switch
            {
                SessionState.Failed => HistoryStatus.Failure,
                SessionState.RecoveryNeeded => HistoryStatus.Interrupted,
                _ => cancelled ? HistoryStatus.Cancelled : HistoryStatus.Success,
            },
            Message = string.Join('\n', lines),
            DurationMs = played is { } time ? (long)time.TotalMilliseconds : null,
        });
        await RefreshHistoryAsync();
    }

    internal Task RefreshHistoryAsync() => SelectedTab == HistoryTab ? LoadHistoryAsync() : Task.CompletedTask;

    // ------------------------------------------------------------------ recovery

    /// <summary>Undoes what a session interrupted by a crash, a restart or a power loss left behind.</summary>
    [RelayCommand(CanExecute = nameof(CanRecover))]
    private async Task RecoverAsync()
    {
        IsChanging = true;
        try
        {
            var records = await Task.Run(_sessions.Recover);
            foreach (var record in records)
            {
                var pending = record.Adjustments.Any(item => item.NeedsRestore);
                await RecordAsync("GamingBoost.History.Recovery", record, pending ? SessionState.RecoveryNeeded
                    : record.Adjustments.Any(item => item.IsWarning) ? SessionState.FinishedWithWarnings : SessionState.Finished, null, false, null);
            }
            ShowNotice(NeedsRecovery ? "GamingBoost.Recovery.Pending" : "GamingBoost.Recovery.Done");
        }
        finally
        {
            IsChanging = false;
            RefreshSessions();
        }
    }

    private bool CanRecover => !IsChanging;

    /// <summary>Called once after the window opens. The check already happened: it is whether the session file exists.</summary>
    internal void AnnounceInterruptedSession()
    {
        if (NeedsRecovery) Notifications?.Publish(ModuleNotificationFactory.ForGamingSession("gamingsession:interrupted", SessionState.RecoveryNeeded));
    }

    /// <summary>Ends every session, so closing WinCore Manager never leaves a temporary change behind. The games stay open.</summary>
    internal async Task ShutdownAsync()
    {
        _gameWatch?.Stop();
        EndGameOverlay();
        _overlay?.Dispose();
        await _sessions.EndAllAsync();
        await Task.WhenAll(_observed);
        await Performance.Captures.IdleAsync();
    }

    /// <summary>Windows is shutting down: no time for history, only for the settings. Safe to wait for on the interface thread.</summary>
    internal bool RestoreBeforeWindowsEnds(TimeSpan limit) => _sessions.Active.Count == 0 || Task.Run(_sessions.EndAllAsync).Wait(limit);

    // ------------------------------------------------------------------ clock and history

    /// <summary>The elapsed time only ticks while someone can see it and a game is running.</summary>
    internal void SetActive(bool visible)
    {
        _visible = visible;
        UpdateClock();
        Performance.SetActive(visible);
    }

    internal bool IsClockRunning => _clock?.IsEnabled == true;

    private void UpdateClock()
    {
        if (!_visible || Sessions.All(row => row.Session.RunningSince is null))
        {
            _clock?.Stop();
            return;
        }
        if (_clock is null)
        {
            _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _clock.Tick += (_, _) => { foreach (var row in Sessions) row.RefreshTime(); };
        }
        _clock.Start();
    }

    private async Task LoadHistoryAsync()
    {
        var records = await _history.QueryAsync(new() { Type = HistoryType.GamingBoost, Limit = 200 });
        var culture = LocalizationService.Current.Culture;
        History.Clear();
        foreach (var record in records)
            History.Add(new(record.Target, record.Details, record.Message, record.Timestamp.LocalDateTime.ToString("g", culture),
                record.DurationMs is >= 1000 and { } duration ? DurationText(TimeSpan.FromMilliseconds(duration)) : ""));
        IsHistoryEmpty = History.Count == 0;
    }

    /// <summary>Opens the Windows page of an option no documented interface lets a program change.</summary>
    [RelayCommand]
    private void OpenWindowsSettings(string? page)
    {
        if (page is not null && !WindowsGamingSystem.OpenSettings(page)) ShowNotice("GamingBoost.Settings.NotOpened");
    }
}
