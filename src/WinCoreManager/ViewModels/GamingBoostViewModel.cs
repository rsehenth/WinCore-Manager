using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.Services.Notifications;

namespace WinCoreManager.ViewModels;

/// <summary>
/// Gaming Boost page. It works only when the user opens it or presses a button. While a session the user started is running it
/// waits for that one game; without a session no timer, watcher or helper process exists. The library, the profiles and the
/// sessions have their own files.
/// </summary>
public sealed partial class GamingBoostViewModel : ViewModelBase, IModuleActivitySource
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly ModuleActivityRun _activity = new(ModuleIcon.Gaming);
    private readonly ISettingsService _settings;
    private readonly IHistoryService _history;
    private readonly IExternalNavigation _external;
    private readonly GameLocator _locator;
    private (string Key, string Subject)? _notice;

    internal GamingBoostViewModel(ISettingsService settings, IHistoryService history, IExternalNavigation external,
        GameLocator? locator = null, IGamingSystem? system = null, GameSessionManager? sessions = null, CaptureManager? captures = null)
    {
        _settings = settings;
        _history = history;
        _external = external;
        _locator = locator ?? new();
        _system = system ?? new WindowsGamingSystem();
        _sessions = sessions ?? new(_system, settings.DataDirectory);
        _sessions.Changed += OnSessionChanged;
        Performance = new(this, captures ?? new(new PresentMonSource(), new CaptureStore(settings.DataDirectory)), history);
        Title = LocalizationService.Source("GamingBoost.Title");
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
    }

    internal IOperationNotificationService? Notifications { get; set; }
    /// <summary>Title, message, accept key. Unset (as in tests without a window) means the change is not confirmed.</summary>
    internal Func<string, string, string, bool>? Confirm { get; set; }
    internal Func<string?>? PickFolder { get; set; }
    internal Task? Opening { get; private set; }
    /// <summary>Captures, comparisons and bottlenecks.</summary>
    public GamePerformanceViewModel Performance { get; }

    public ModuleActivityTracker Activity => _activity.Tracker;
    // A capture only exists inside a session, so the session covers it.
    private void SyncActivity() => _activity.Sync(HasActiveSession || IsDetecting || IsChanging);
    partial void OnIsDetectingChanged(bool value) => SyncActivity();
    partial void OnIsChangingChanged(bool value) => SyncActivity();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyLibrary))]
    [NotifyCanExecuteChangedFor(nameof(AddFolderCommand), nameof(AddGameCommand), nameof(RemoveGameCommand), nameof(ChangeExecutableCommand))]
    private bool _isDetecting;

    /// <summary>True while an interrupted session is being undone. Closing the app waits for it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(AddFolderCommand), nameof(AddGameCommand),
        nameof(RemoveGameCommand), nameof(ChangeExecutableCommand), nameof(StartSessionCommand), nameof(AttachSessionCommand), nameof(RecoverCommand), nameof(PlayCommand))]
    private bool _isChanging;

    /// <summary>The outcome of the last action that did not go as expected, or that has nothing else to show.</summary>
    public string Notice => _notice is { } notice ? LocalizationService.Current.Format(notice.Key, notice.Subject) : "";

    /// <summary>Detection runs on the first visit only; afterwards the user refreshes when they want to.</summary>
    internal void Open()
    {
        if (Opening is null)
        {
            // The saved list appears at once; the search then brings it up to date.
            ShowLibrary();
            _ = Performance.OpenAsync(); // the overview shows the last stored result
            Opening = Task.WhenAll(LoadPlansAsync(), RefreshCommand.ExecuteAsync(null));
        }
        else if (!RefreshCommand.IsRunning) _ = MarkOpenGamesAsync();
    }

    private bool CanChange => !IsChanging && !IsDetecting;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync(CancellationToken cancellation)
    {
        IsDetecting = true;
        ShowNotice(null);
        try
        {
            await FindGamesAsync(cancellation);
            await MarkOpenGamesAsync();
        }
        catch (OperationCanceledException) { }
        finally { IsDetecting = false; }
    }

    private bool CanRefresh => !IsChanging;

    private void ShowNotice(string? key, string subject = "")
    {
        _notice = key is null ? null : (key, subject);
        OnPropertyChanged(nameof(Notice));
    }

    private static string Text(string key) => LocalizationService.Current[key];

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The language can change on any thread; the bound lists belong to this model's one.
        if (!_dispatcher.CheckAccess())
        {
            if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(() => OnLanguageChanged(sender, e));
            return;
        }

        foreach (var row in LibraryGames) row.RefreshText();
        foreach (var row in Sessions) row.RefreshText();
        Import?.RefreshText();
        // Every computed text of the page follows the language. A refilled drop-down list loses its selection, so it is given back.
        var filter = StoreFilter;
        OnPropertyChanged(string.Empty);
        StoreFilter = filter;
        foreach (var row in Profiles) row.RefreshText();
        GlobalProfile.RefreshText();
        Performance.RefreshText();
        if (SelectedTab == HistoryTab) _ = LoadHistoryAsync();
    }
}
