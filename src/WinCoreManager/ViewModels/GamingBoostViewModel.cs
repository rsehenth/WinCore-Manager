using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.Services.Notifications;

namespace WinCoreManager.ViewModels;

/// <summary>One game found on this PC. Every text is computed from the last inspection, so it follows the display language.</summary>
public sealed class GamingBoostGameRow : ObservableObject
{
    private string? _failureKey;
    private IReadOnlyList<string> _kept = [];

    internal GamingBoostGameRow(GameInstall install) => Install = install;

    internal GameInstall Install { get; }
    internal GameInspection Inspection { get; private set; } = new(GameState.Checking, "");
    internal GameState State => Inspection.State;

    public string Name => Install.Game?.Name ?? Install.Incompatible!.Name;
    public string Folder => Install.Directory;
    public string? ExecutablePath => Install.Game is { } game ? Path.Combine(Install.Directory, game.Executable) : null;
    public string StoreText => TextOf(Install.Store);
    internal static string TextOf(GameStore store) => store switch
    {
        GameStore.Steam => "Steam",
        GameStore.Gog => "GOG",
        GameStore.Epic => "Epic Games",
        GameStore.Manual => Text("GamingBoost.Store.Manual"),
        _ => Text("GamingBoost.Store.Windows"),
    };
    public bool IsExperimental => Install.Game?.Experimental == true;
    public string StateText => Text($"GamingBoost.State.{State}");
    public string AccessibleName => $"{Name}, {StateText}";
    public string DetailText => Inspection.ReasonKey.Length == 0 ? "" :
        LocalizationService.Current.Format(Inspection.ReasonKey, Inspection.Subject);
    public string CoreText => Inspection.Core is { } core
        ? LocalizationService.Current.Format(core.Cloth ? "GamingBoost.Scope.Cloth" : "GamingBoost.Scope.Particles", core.Version) : "";
    public string EffectsText => State is GameState.Compatible or GameState.Active && Install.Game?.EffectsSetting is { Length: > 0 } setting
        ? LocalizationService.Current.Format("GamingBoost.EffectsSetting", setting) : "";
    public string WorkText => State != GameState.Active ? "" : Inspection.ParallelWorkSeen is { } seen
        ? LocalizationService.Current.Format("GamingBoost.WorkSeen", seen.ToString("g", LocalizationService.Current.Culture))
        : Text("GamingBoost.WorkNotSeen");

    /// <summary>Tone of the state symbol: Neutral, Info, Success, Warning or Danger.</summary>
    public string Tone => State switch
    {
        GameState.Active => "Success",
        GameState.Checking or GameState.Activating or GameState.Restoring => "Info",
        GameState.Unconfirmed or GameState.RecoveryNeeded => "Warning",
        GameState.Failed => "Danger",
        _ => "Neutral",
    };

    public bool HasAction => State is GameState.Compatible or GameState.Active or GameState.RecoveryNeeded or GameState.Activating or GameState.Restoring;
    public string ActionText => Text(State switch
    {
        GameState.Active => "GamingBoost.Action.Restore",
        GameState.RecoveryNeeded or GameState.Restoring => "GamingBoost.Action.Recover",
        _ => "GamingBoost.Action.Activate",
    });
    public string FailureText => _failureKey is null ? "" : $"{Text("GamingBoost.State.Failed")}: {Text(_failureKey)}";
    public string KeptText => _kept.Count == 0 ? "" : LocalizationService.Current.Format("GamingBoost.Kept", string.Join(", ", _kept));
    public bool NeedsAdministrator { get; private set; }

    internal void Show(GameInspection inspection)
    {
        Inspection = inspection;
        RefreshText();
    }

    internal void Finish(GamingBoostException? failure, IReadOnlyList<string> kept)
    {
        _failureKey = failure?.ReasonKey;
        NeedsAdministrator = failure?.NeedsAdministrator == true;
        _kept = kept;
        RefreshText();
    }

    internal void RefreshText() => OnPropertyChanged(string.Empty);

    private static string Text(string key) => LocalizationService.Current[key];
}

/// <summary>One line of the audited compatibility list.</summary>
public sealed record PublishedResult(string Game, int Original, int Optimized)
{
    public string AccessibleName => $"{Game}: {Original} FPS, UnhobbleX {Optimized} FPS";
}

public sealed partial class GamingBoostCatalogRow(string id, string name, string physX, bool experimental) : ObservableObject
{
    internal string Id { get; } = id;
    public string Name { get; } = name;
    public string PhysXText { get; } = $"PhysX {physX}";
    public bool IsExperimental { get; } = experimental;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText))] private bool _isFound;
    public string StateText => LocalizationService.Current[IsFound ? "GamingBoost.State.Found" : "GamingBoost.State.NotFound"];
    internal void RefreshText() => OnPropertyChanged(nameof(StateText));
}

/// <summary>
/// Gaming Boost page. It works only when the user opens it or presses a button. While a session the user started is running it
/// waits for that one game; without a session no timer, watcher or helper process exists. This part is the UnhobbleX tab;
/// the library, the profiles and the sessions have their own files.
/// </summary>
public sealed partial class GamingBoostViewModel : ViewModelBase, IModuleActivitySource
{
    private readonly ModuleActivityRun _activity = new(ModuleIcon.Gaming);
    private readonly ISettingsService _settings;
    private readonly IHistoryService _history;
    private readonly IExternalNavigation _external;
    private readonly GameLocator _locator;
    private readonly PhysXRuntime _runtime;
    private readonly UnhobbleXIntegration _integration;
    private (string Key, string Subject)? _notice;

    internal GamingBoostViewModel(ISettingsService settings, IHistoryService history, IExternalNavigation external,
        GameLocator? locator = null, PhysXRuntime? runtime = null, UnhobbleXIntegration? integration = null,
        IGamingSystem? system = null, GameSessionManager? sessions = null, CaptureManager? captures = null)
    {
        _settings = settings;
        _history = history;
        _external = external;
        _locator = locator ?? new();
        _runtime = runtime ?? new();
        _integration = integration ?? new(_runtime);
        _system = system ?? new WindowsGamingSystem();
        _sessions = sessions ?? new(_system, _integration, settings.DataDirectory);
        _sessions.Changed += OnSessionChanged;
        Performance = new(this, captures ?? new(new PresentMonSource(), new CaptureStore(settings.DataDirectory), _integration), history);
        Title = LocalizationService.Source("GamingBoost.Title");
        Catalog = UnhobbleXCatalog.Games.Select(game =>
            new GamingBoostCatalogRow(game.Id, game.Name, game.RuntimeVersion, game.Experimental)).ToArray();
        Games.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ShowEmpty));
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
    }

    internal IOperationNotificationService? Notifications { get; set; }
    /// <summary>Title, message, accept key. Unset (as in tests without a window) means the change is not confirmed.</summary>
    internal Func<string, string, string, bool>? Confirm { get; set; }
    internal Func<string?>? PickFolder { get; set; }
    internal Func<Task>? RequestAdministratorRestart { get; set; }
    internal Task? Opening { get; private set; }
    /// <summary>Captures, comparisons and bottlenecks.</summary>
    public GamePerformanceViewModel Performance { get; }

    public ObservableCollection<GamingBoostGameRow> Games { get; } = [];
    public ModuleActivityTracker Activity => _activity.Tracker;
    // A capture only exists inside a session, so the session covers it.
    private void SyncActivity() => _activity.Sync(HasActiveSession || IsDetecting || IsChanging);
    partial void OnIsDetectingChanged(bool value) => SyncActivity();
    partial void OnIsChangingChanged(bool value) => SyncActivity();
    public IReadOnlyList<GamingBoostCatalogRow> Catalog { get; }
    /// <summary>Instantaneous FPS of specific scenes, as published by the UnhobbleX project (assets/readme/results.webp).</summary>
    public static IReadOnlyList<PublishedResult> PublishedResults { get; } =
    [
        new("Metro: Last Light", 16, 245), new("Metro 2033", 15, 133), new("Mafia II Classic", 16, 60),
        new("Borderlands 2", 37, 73), new("Cryostasis Tech Demo", 11, 125),
    ];
    public string ComponentText => LocalizationService.Current.Format("GamingBoost.Component.Version",
        UnhobbleXComponent.Version, UnhobbleXComponent.Commit[..7]);
    public string ProjectText => "github.com/villevu/UnhobbleX";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowEmptyLibrary))]
    [NotifyCanExecuteChangedFor(nameof(RunActionCommand), nameof(RestoreAllCommand), nameof(AddFolderCommand), nameof(AddGameCommand), nameof(RemoveGameCommand), nameof(ChangeExecutableCommand))]
    private bool _isDetecting;

    /// <summary>True while files of a game are being changed. Closing the app waits for it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(RunActionCommand), nameof(RestoreAllCommand), nameof(AddFolderCommand), nameof(AddGameCommand),
        nameof(RemoveGameCommand), nameof(ChangeExecutableCommand), nameof(StartSessionCommand), nameof(AttachSessionCommand), nameof(RecoverCommand), nameof(PlayCommand))]
    private bool _isChanging;

    [ObservableProperty] private bool _isPhysXOnGpu;
    [ObservableProperty] private string _linkMessage = "";

    public bool ShowEmpty => !IsDetecting && Games.Count == 0;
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
        Games.Clear();
        foreach (var row in Catalog) row.IsFound = false;
        try
        {
            IsPhysXOnGpu = await Task.Run(_runtime.IsGpuSelected, cancellation);
            var others = await Task.Run(_locator.ReadOthers, cancellation);
            await FindGamesAsync(others, cancellation);
            using var found = _locator.Find(UnhobbleXFolders(), others, cancellation).GetEnumerator();
            while (await Task.Run(found.MoveNext, cancellation)) await AddAsync(found.Current);
            await MarkOpenGamesAsync();
        }
        catch (OperationCanceledException) { }
        finally { IsDetecting = false; }
    }

    private bool CanRefresh => !IsChanging;

    private async Task AddAsync(GameInstall install)
    {
        var row = new GamingBoostGameRow(install);
        Games.Add(row);
        if (Catalog.FirstOrDefault(entry => entry.Id == install.Game?.Id) is { } entry) entry.IsFound = true;
        await InspectAsync(row);
    }

    private async Task InspectAsync(GamingBoostGameRow row)
    {
        row.Show(await Task.Run(() => _integration.Inspect(row.Install)));
        RunActionCommand.NotifyCanExecuteChanged();
        foreach (var game in LibraryGames) game.RefreshText();
    }

    private bool CanRunAction(GamingBoostGameRow? row) => CanChange && row?.HasAction == true;

    /// <summary>Activates, deactivates or recovers, depending on what the files on disk say at this moment.</summary>
    [RelayCommand(CanExecute = nameof(CanRunAction))]
    private async Task RunActionAsync(GamingBoostGameRow? row)
    {
        if (row is null) return;
        var offered = row.State;
        IsChanging = true;
        try
        {
            row.Finish(null, []);
            await InspectAsync(row);
            // The files changed since the button was drawn: show the new state and let the user decide again.
            if (row.State != offered) return;
            if (offered == GameState.Compatible)
            {
                if (Confirm?.Invoke(LocalizationService.Current.Format("GamingBoost.Confirm.Title", row.Name), ActivationText(row), "GamingBoost.Action.Activate") != true) return;
                // Remembered before the first change, so an interrupted activation is found again wherever the game is.
                if (!Library.Data.UnhobbleXFolders.Contains(row.Folder, StringComparer.OrdinalIgnoreCase)) Library.Data.UnhobbleXFolders.Add(row.Folder);
                SaveLibrary();
                await ChangeAsync(row, GameState.Activating, async () => { await _integration.ApplyAsync(row.Install); return []; });
            }
            else await ChangeAsync(row, GameState.Restoring, () => Task.FromResult(_integration.Restore(row.Install)));
        }
        finally { IsChanging = false; }
    }

    /// <summary>
    /// Restores every game where WinCore Manager turned UnhobbleX on, including one that left the library. Copies installed by
    /// another program are never touched.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task RestoreAllAsync()
    {
        var folders = UnhobbleXFolders();
        var managed = await Task.Run(() => folders.Select(UnhobbleXIntegration.FindManaged).OfType<GameInstall>()
            .DistinctBy(install => install.Directory, StringComparer.OrdinalIgnoreCase).ToArray());
        if (managed.Length == 0)
        {
            ShowNotice("GamingBoost.RestoreAll.None");
            return;
        }
        if (Confirm?.Invoke(Text("GamingBoost.RestoreAll.Title"), LocalizationService.Current.Format("GamingBoost.RestoreAll.Body",
                string.Join(Environment.NewLine, managed.Select(install => $"{install.Game!.Name} · {install.Directory}"))), "GamingBoost.RestoreAll") != true) return;
        IsChanging = true;
        try
        {
            foreach (var install in managed)
            {
                if (Games.FirstOrDefault(item => GameLibrary.SamePath(item.Folder, install.Directory)) is not { } row) Games.Add(row = new(install));
                row.Finish(null, []);
                await ChangeAsync(row, GameState.Restoring, () => Task.FromResult(_integration.Restore(install)));
            }
            var left = await Task.Run(() => managed.Count(install => UnhobbleXIntegration.FindManaged(install.Directory) is not null));
            if (left == 0) ShowNotice("GamingBoost.RestoreAll.Done", managed.Length.ToString(LocalizationService.Current.Culture));
            else ShowNotice("GamingBoost.RestoreAll.Partial", left.ToString(LocalizationService.Current.Culture));
        }
        finally { IsChanging = false; }
    }

    private async Task ChangeAsync(GamingBoostGameRow row, GameState working, Func<Task<IReadOnlyList<string>>> change)
    {
        var started = Stopwatch.GetTimestamp();
        GamingBoostException? failure = null;
        IReadOnlyList<string> kept = [];
        row.Show(row.Inspection with { State = working, ReasonKey = "" });
        try { kept = await Task.Run(change); }
        catch (GamingBoostException error)
        {
            failure = error;
            DiagnosticTrace.Operation("gamingboost.change", error.InnerException ?? error, error.ReasonKey);
        }
        await InspectAsync(row);
        row.Finish(failure, kept);
        if (row.State is not (GameState.Active or GameState.RecoveryNeeded or GameState.Failed) && Library.Data.UnhobbleXFolders.Contains(row.Folder, StringComparer.OrdinalIgnoreCase))
        {
            Library.Data.UnhobbleXFolders.RemoveAll(folder => GameLibrary.SamePath(folder, row.Folder));
            SaveLibrary();
        }

        var activating = working == GameState.Activating;
        await _history.AddAsync(new HistoryRecord
        {
            Type = HistoryType.GamingBoost,
            Target = row.Name,
            Details = LocalizationService.Source(activating ? "GamingBoost.History.Activate" : "GamingBoost.History.Restore"),
            Status = failure is null ? HistoryStatus.Success : HistoryStatus.Failure,
            Message = LocalizationService.Source(failure?.ReasonKey ??
                (activating ? "GamingBoost.History.Activated" : kept.Count > 0 ? "GamingBoost.History.RestoredKept" : "GamingBoost.History.Restored"), row.Inspection.Subject),
            VersionTo = activating ? $"UnhobbleX {UnhobbleXComponent.Version}" : "",
            DurationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
        });
        Notifications?.Publish(ModuleNotificationFactory.ForGamingBoost($"gamingboost:{Guid.NewGuid():N}", activating, failure is not null, kept.Count > 0));
    }

    private string ActivationText(GamingBoostGameRow row)
    {
        var loc = LocalizationService.Current;
        var lines = new List<string> { loc["GamingBoost.Confirm.What"] };
        lines.Add(loc[File.Exists(Path.Combine(row.Folder, UnhobbleXIntegration.LoaderName))
            ? row.Inspection.ThirdPartyLoader ? "GamingBoost.Confirm.ThirdParty" : "GamingBoost.Confirm.Backup" : "GamingBoost.Confirm.Added"]);
        if (row.Inspection.Bundle is { } bundle) lines.Add(loc.Format("GamingBoost.Confirm.Bundle", bundle.Core.Version));
        if (row.EffectsText.Length > 0) lines.Add(row.EffectsText);
        if (IsPhysXOnGpu) lines.Add(loc["GamingBoost.Gpu"]);
        if (row.Install.Game?.NoteKey is { } note) lines.Add(loc[note]);
        return string.Join(Environment.NewLine + Environment.NewLine, lines);
    }

    [RelayCommand]
    private void OpenFolder(GamingBoostGameRow? row)
    {
        if (row is not null) _external.OpenFolder(row.Folder);
    }

    [RelayCommand]
    private void OpenProject() =>
        LinkMessage = _external.OpenWeb(UnhobbleXComponent.Project) ? "" : LocalizationService.Source("Message.CouldNotOpenTheDefaultBrowser");

    [RelayCommand]
    private Task RestartAsAdministratorAsync() => RequestAdministratorRestart?.Invoke() ?? Task.CompletedTask;

    private void ShowNotice(string? key, string subject = "")
    {
        _notice = key is null ? null : (key, subject);
        OnPropertyChanged(nameof(Notice));
    }

    private static string Text(string key) => LocalizationService.Current[key];

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        foreach (var row in Games) row.RefreshText();
        foreach (var row in Catalog) row.RefreshText();
        foreach (var row in LibraryGames) row.RefreshText();
        foreach (var row in Sessions) row.RefreshText();
        Import?.RefreshText();
        // Every computed text of the page follows the language. A refilled drop-down list loses its selection, so it is given back.
        var filter = StoreFilter;
        OnPropertyChanged(string.Empty);
        StoreFilter = filter;
        foreach (var row in Profiles) row.RefreshText();
        Performance.RefreshText();
        if (SelectedTab == HistoryTab) _ = LoadHistoryAsync();
    }
}
