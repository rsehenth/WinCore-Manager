using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using static WinCoreManager.ViewModels.FunctionalPresentation;

namespace WinCoreManager.ViewModels;

public sealed partial class AppHubPresentation : FunctionalPresentation
{
    private readonly EssentialsViewModel _model;
    private readonly Dictionary<string, AppHubCard> _cards = new(StringComparer.Ordinal);

    public ModuleActivityTracker Activity => _model.Activity;

    internal AppHubPresentation(EssentialsViewModel model)
    {
        _model = model;
        model.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(model.Results): UpdateCatalog(); break;
                case nameof(model.SelectedAppIds): UpdateSelection(); break;
                case nameof(model.AppCenterChecked):
                case nameof(model.AppCenterAvailabilityChecked):
                case nameof(model.InstallationAvailabilityReason):
                case nameof(model.WinGetStep):
                case nameof(model.WinGetProblem):
                    UpdateAvailability();
                    break;
                case nameof(model.AppCenterCheckStage):
                case nameof(model.AppCenterCheckCompleted):
                case nameof(model.AppCenterCheckTotal):
                case nameof(model.AppCenterCheckCurrent):
                case nameof(model.AppCenterCheckElapsedSeconds):
                case nameof(model.AppCenterCheckVerified):
                case nameof(model.AppCenterCheckInstalled):
                case nameof(model.AppCenterCheckNotInstalled):
                case nameof(model.AppCenterCheckNotVerified):
                    NotifyCheck();
                    break;
                case nameof(model.AppCenterError):
                    OnPropertyChanged(nameof(Error));
                    OnPropertyChanged(nameof(QueueMessage));
                    break;
                case nameof(model.OpenFailed):
                    OnPropertyChanged(nameof(Error));
                    break;
                case nameof(model.AppKits):
                    OnPropertyChanged(nameof(Kits));
                    break;
                case nameof(model.AppInstallationHistory):
                    OnPropertyChanged(nameof(History));
                    OnPropertyChanged(nameof(IsHistoryEmpty));
                    break;
                case nameof(model.IsValidatingApps):
                case nameof(model.PendingQueueCancelled):
                case nameof(model.IsRecheckingQueueItem):
                case nameof(model.HasRestoredQueue):
                    NotifyQueue();
                    break;
                case nameof(model.InstallationProgress):
                case nameof(model.LastInstallReport):
                    NotifyQueue();
                    break;
            }
        };
        model.RefreshAppCenterCommand.PropertyChanged += (_, _) => UpdateAvailability();
        model.InstallSelectedAppsCommand.PropertyChanged += (_, _) => UpdateAvailability();
        UpdateCatalog();
    }

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SaveKitCommand))] private string _kitName = "";
    [ObservableProperty] private AppHubFilter _selectedFilter;

    public string SearchText
    {
        get => _model.SearchText;
        set
        {
            value ??= "";
            if (value == _model.SearchText) return;
            if (!string.IsNullOrWhiteSpace(value) && SelectedFilter == AppHubFilter.Selected) SelectedFilter = AppHubFilter.All;
            _model.SearchText = value;
            SearchInputChanged();
        }
    }
    public AppCategory SelectedCategory
    {
        get => _model.Category;
        set
        {
            if (value == _model.Category) return;
            _model.Category = value;
            SearchInputChanged();
        }
    }
    public IReadOnlyList<AppHubCard> CatalogCards => _model.Results
        .Where(Matches).Select(card => _cards[card.App.Id]).ToArray();
    public IReadOnlyList<AppHubCard> Selected => _model.SelectedAppIds.Select(CardFor).ToArray();
    public IReadOnlyList<AppHubCategory> Categories => _cards.Values
        .Where(card => Matches(card.Card!)).GroupBy(card => card.Card!.App.Category)
        .Select(group => new AppHubCategory(group.Key, group.Count()))
        .Prepend(new(AppCategory.All, _cards.Values.Count(card => Matches(card.Card!)))).ToArray();
    public IReadOnlyList<AppHubFilterOption> FilterOptions => Enum.GetValues<AppHubFilter>()
        .Select(value => new AppHubFilterOption(value, L($"Functional.AppFilter.{value}"))).ToArray();

    public string Subtitle => F("Functional.AppCatalog", _cards.Count);
    public bool HasSelection => _model.SelectedAppIds.Count > 0;
    public bool IsLoading => _model.RefreshAppCenterCommand.IsRunning || _model.WinGetStep is not null;
    public bool ShowCheckPanel => IsLoading || ShowCheckSummary;
    public bool ShowCheckProgress => IsLoading;
    public bool ShowCheckSummary => !IsLoading && _model.AppCenterCheckStage is
        AppCenterCheckStage.Completed or AppCenterCheckStage.Partial or AppCenterCheckStage.Cancelled;
    public string CheckPhaseText => _model.WinGetStep is { } step
        ? step.Fraction is { } done ? F(WinGetPreparer.StepKey(step) + "Percent", WinGetPreparer.Percent(done)) : L(WinGetPreparer.StepKey(step))
        : _model.AppCenterCheckStage switch
    {
        AppCenterCheckStage.Availability => L("AppHub.CheckPhaseAvailability"),
        AppCenterCheckStage.Icons => L("AppHub.CheckPhaseIcons"),
        AppCenterCheckStage.LocalInventory => L("AppHub.CheckPhaseInventory"),
        AppCenterCheckStage.Catalog => L("AppHub.CheckPhaseApps"),
        _ => "",
    };
    public bool CheckProgressIndeterminate => _model.WinGetStep is { } step ? step.Fraction is null
        : _model.AppCenterCheckStage is not AppCenterCheckStage.Catalog || _model.AppCenterCheckTotal <= 0;
    public double CheckProgressValue => _model.WinGetStep is { } step ? 100 * (step.Fraction ?? 0) : _model.AppCenterCheckTotal > 0
        ? 100d * _model.AppCenterCheckCompleted / _model.AppCenterCheckTotal : 0;
    public string CheckPercentText => _model.WinGetStep is null && IsLoading && !CheckProgressIndeterminate ? $"{CheckProgressValue:0}%" : "";
    public string CheckCountText => _model.WinGetStep is null && _model.AppCenterCheckTotal > 0
        ? F("AppHub.CheckCount", _model.AppCenterCheckCompleted, _model.AppCenterCheckTotal) : "";
    public string CheckCurrentText => IsLoading && !string.IsNullOrWhiteSpace(_model.AppCenterCheckCurrent)
        ? F("AppHub.CheckCurrent", _model.AppCenterCheckCurrent) : "";
    public string CheckElapsedText => _model.RefreshAppCenterCommand.IsRunning
        ? F("AppHub.CheckElapsed", Clock(_model.AppCenterCheckElapsedSeconds)) : "";
    public string CheckSummaryTitle => _model.AppCenterCheckStage switch
    {
        AppCenterCheckStage.Cancelled => L("AppHub.CheckCancelled"),
        AppCenterCheckStage.Completed => F("AppHub.CheckSummaryTitle", _model.AppCenterCheckVerified),
        AppCenterCheckStage.Partial => L("AppHub.CheckPartial"),
        _ => "",
    };
    public string CheckSummaryDetail => _model.AppCenterCheckStage is AppCenterCheckStage.Completed or AppCenterCheckStage.Partial
        ? F("AppHub.CheckSummaryDetail", _model.AppCenterCheckInstalled, _model.AppCenterCheckNotInstalled,
            _model.AppCenterCheckNotVerified) : "";
    public bool IsEmpty => !IsLoading && !_model.Results.Any(Matches);
    public string EmptyBody => L(!_model.AppCenterChecked && SelectedFilter is AppHubFilter.Installed or AppHubFilter.NotInstalled
        ? "AppHub.EmptyUnchecked" : "AppHub.EmptyBody");
    public string InstalledText => !_model.AppCenterChecked || IsLoading
        ? L("Functional.InstalledUnknown") : F("AppHub.InstalledSummary", _cards.Values.Count(card => !card.ManualOnly && card.Installed),
        _cards.Values.Count(card => !card.ManualOnly));
    public string SelectedText => F("AppHub.SelectedCount", _model.SelectedAppIds.Count);
    public string InstallText => HasSelection ? F("AppHub.InstallCount", _model.SelectedAppIds.Count) : L("AppHub.Install");
    public string? InstallationHint => HasSelection && !HasInstallableSelection ? L("Functional.SelectionAlreadyInstalled") : null;
    private bool HasInstallableSelection => Selected.Any(card => !card.Installed);
    public string? Error => _model.AppCenterError is { } error ? L($"Functional.AppError.{error}")
        : _model.InstallationAvailabilityReason is { } availability
            ? L(_model.WinGetProblem is { } problem ? WinGetPreparer.ProblemKey(problem) : $"Functional.AppError.{availability}")
        : _model.OpenFailed ? L("Essentials.OpenFailed") : Blocked ? L("Functional.AppBlocked") : null;
    public string? QueueMessage => _model.AppCenterError is not null ? Error
        : _model.IsValidatingApps ? L("AppHub.ValidatingApps")
        : _model.LastInstallReport?.RevalidationFailed == true ? L("AppHub.RevalidationFailed")
        : _model.LastInstallReport is { QueueBlocked: true, HistoryIncomplete: true } ? L("Functional.AppBlocked") + " " + L("Functional.AppHistoryIncomplete")
        : _model.LastInstallReport?.QueueBlocked == true ? L("Functional.AppBlocked")
        : _model.LastInstallReport?.HistoryIncomplete == true ? L("Functional.AppHistoryIncomplete")
        : _model.LastInstallReport is { Results.Count: 0 } ? L("Message.Canceled") : null;
    public IReadOnlyList<AppHubKit> Kits => _model.AppKits.Select(kit =>
        new AppHubKit(kit, kit.AppIds.Select(CardFor).ToArray())).ToArray();
    public IReadOnlyList<AppHubQueueRow> Queue => _model.InstallationProgress.Select(progress =>
        new AppHubQueueRow(CardFor(progress.AppId), progress, _model.LastInstallReport?.QueueBlocked == true, IsInstalling, Blocked)).ToArray();
    public bool ShowPackageRecovery => !IsInstalling && (_model.HasPackageRecovery?.Invoke() == true || _model.LastInstallReport?.QueueBlocked == true);
    public bool HasRecoveryHost => _model.RecoveryHost is not null;
    public bool IsCheckingRecovery => _model.RecoveryHost?.IsCheckingInterruption == true;
    public string RecoveryHeadingText => _model.RecoveryHost is { } host
        ? host.RecoveryHeading.Render(LocalizationService.Current.Culture)
        : L("AppHub.Recovery.Heading");
    public string RecoveryTargetText => _model.RecoveryHost is { InterruptionTarget.Length: > 0 } host
        ? PresentationText.Translate(host.InterruptionTarget, LocalizationService.Current.Culture) : "";
    public string RecoveryStatusText => _model.RecoveryHost is { } host && !string.IsNullOrWhiteSpace(host.RecoveryActionStatus)
        ? PresentationText.Translate(host.RecoveryActionStatus, LocalizationService.Current.Culture)
        : L("Functional.AppBlocked");
    public string RecoveryStateText => _model.RecoveryHost is { InterruptionState.Length: > 0 } host
        ? PresentationText.Translate(host.InterruptionState, LocalizationService.Current.Culture) : "";
    public string RecoveryDismissGuidance => _model.RecoveryHost is { WarningDismissalGuidance.Length: > 0 } host
        ? PresentationText.Translate(host.WarningDismissalGuidance, LocalizationService.Current.Culture) : "";
    public bool CanRecheckRecovery => _model.RecoveryHost?.ResolveInterruptionCommand.CanExecute(null) == true;
    public bool CanReviewRecovery => _model.RecoveryHost?.ReviewInterruptionCommand.CanExecute(null) == true;
    public bool CanDismissRecoveryWarning => _model.RecoveryHost?.DismissWarningCommand.CanExecute(null) == true &&
        _model.RecoveryHost?.IsWarningDismissalAvailable == true;
    public bool HasQueue => QueueTotal > 0;
    public bool IsQueueEmpty => !HasQueue;
    public int QueueTotal => _model.InstallationProgress.Count;
    public int QueueDone => _model.InstallationProgress.Count(row => row.State is not (AppInstallState.Waiting or AppInstallState.Installing or AppInstallState.Verifying));
    public int QueueWaitingCount => _model.InstallationProgress.Count(row => row.State == AppInstallState.Waiting);
    public bool HasPendingQueueItems => QueueWaitingCount > 0;
    public bool QueueHasFailures => _model.InstallationProgress.Any(row => row.State is AppInstallState.Failed or AppInstallState.Interrupted);
    public bool QueueHasCancellations => _model.InstallationProgress.Any(row => row.State is AppInstallState.Cancelled);
    public bool ShowPendingCancelledNotice => _model.PendingQueueCancelled && IsInstalling;
    public bool ShowRestoredQueueNotice => _model.HasRestoredQueue && !IsInstalling && HasQueue;
    public string QueueText => F("AppHub.QueueSummary", QueueDone, QueueTotal);
    public bool RestartRequired => _model.InstallationProgress.Any(row => row.State == AppInstallState.RestartRequired);
    public IReadOnlyList<AppHubHistoryRow> History => _model.AppInstallationHistory.Select(row => new AppHubHistoryRow(row)).ToArray();
    public bool IsHistoryEmpty => History.Count == 0;

    private bool Blocked => _model.AppChangesBlocked?.Invoke() == true;
    private bool IsInstalling => _model.InstallSelectedAppsCommand.IsRunning || _isQueueResuming;
    private bool _isQueueResuming;
    private bool CanInstall() => HasInstallableSelection && !IsInstalling && !IsLoading && !Blocked && _model.AppCenterAvailabilityChecked
        && Selected.All(card => _model.IsInstallationAvailable(card.Package)) && _model.ConfirmInstallation is not null;
    private bool CanRefresh() => !IsInstalling && !IsLoading;
    private bool CanEdit() => !IsInstalling;
    private bool CanSaveKit() => CanEdit() && HasSelection && !string.IsNullOrWhiteSpace(KitName);
    private bool CanResumeQueue() => !IsInstalling && !IsLoading && !Blocked && HasPendingQueueItems;
    public bool CanShowResumeQueue => CanResumeQueue();
    private bool CanCancelPendingQueue() => HasPendingQueueItems;
    private bool CanClearQueue() => !IsInstalling && HasQueue && !ShowPackageRecovery;
    public ICommand CancelAllCommand => _model.InstallSelectedAppsCancelCommand;

    [RelayCommand(CanExecute = nameof(CanResumeQueue))]
    private async Task ResumeQueueAsync()
    {
        _isQueueResuming = true;
        UpdateAvailability();
        try { await _model.ResumeQueueAsync(); }
        finally
        {
            _isQueueResuming = false;
            UpdateAvailability();
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelPendingQueue))]
    private void CancelPendingQueue()
    {
        var waiting = QueueWaitingCount;
        if (waiting == 0) return;
        if (_model.ConfirmCancelPending is null)
        {
            var body = IsInstalling
                ? F("AppHub.CancelPendingActiveConfirm", waiting)
                : F("AppHub.CancelPendingConfirm", waiting);
            if (!Views.LocalizedDialog.Confirm(System.Windows.Application.Current?.MainWindow,
                L("AppHub.CancelPending"), body, "AppHub.CancelPending", symbol: "attention"))
                return;
        }
        _model.CancelPendingQueueItems();
    }

    [RelayCommand]
    private void RemoveFromQueue(AppHubQueueRow? row)
    {
        if (row is not null) _model.TryRemovePendingFromQueue(row.Progress.AppId);
    }

    [RelayCommand]
    private async Task RetryQueueItemAsync(AppHubQueueRow? row)
    {
        if (row is null || !row.CanRetry) return;
        _isQueueResuming = true;
        UpdateAvailability();
        try { await _model.RetryQueueItemAsync(row.Progress.AppId); }
        finally
        {
            _isQueueResuming = false;
            UpdateAvailability();
        }
    }

    [RelayCommand]
    private async Task RecheckQueueItemAsync(AppHubQueueRow? row)
    {
        if (row is null || !row.CanRecheck) return;
        await _model.RecheckQueueItemAsync(row.Progress.AppId);
    }

    [RelayCommand]
    private void ViewQueueItemLog(AppHubQueueRow? row)
    {
        if (row is null || string.IsNullOrWhiteSpace(row.Progress.LogExcerpt)) return;
        Views.LocalizedDialog.Inform(System.Windows.Application.Current?.MainWindow,
            F("AppHub.QueueLogTitle", row.Name), row.Progress.LogExcerpt);
    }

    [RelayCommand(CanExecute = nameof(CanClearQueue))]
    private void ClearQueue() => _model.ClearFinishedQueue();

    [RelayCommand(CanExecute = nameof(CanRecheckRecovery))]
    private async Task RecheckRecoveryAsync()
    {
        if (_model.RecoveryHost is { } host)
            await host.ResolveInterruptionCommand.ExecuteAsync(null);
    }

    [RelayCommand(CanExecute = nameof(CanReviewRecovery))]
    private async Task ReviewRecoveryAsync()
    {
        if (_model.RecoveryHost is { } host)
            await host.ReviewInterruptionCommand.ExecuteAsync(null);
    }

    [RelayCommand(CanExecute = nameof(CanDismissRecoveryWarning))]
    private async Task DismissRecoveryWarningAsync()
    {
        if (_model.RecoveryHost is { } host)
            await host.DismissWarningCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private async Task ViewRecoveryDetailsAsync()
    {
        if (_model.RecoveryHost is { } host)
            await host.ViewInterruptionDetailsCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void OpenHistoryTab() => SelectedTab = 3;

    [RelayCommand]
    private void CancelRefresh()
    {
        _model.RefreshAppCenterCancelCommand.Execute(null);
        _model.CancelWinGetPreparation();
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RetryAsync()
    {
        _model.RequestWinGetRetry();
        return RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync()
    {
        await _model.RefreshAppCenterCommand.ExecuteAsync(null);
        await ScheduleSearchAsync(immediate: true, refresh: true);
    }

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        SelectedTab = 2;
        await _model.InstallSelectedAppsCommand.ExecuteAsync(null);
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void ClearSelection() => _model.SelectedAppIds = [];

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Remove(AppHubCard card) => _model.SetAppSelected(card.Key, false);

    [RelayCommand]
    private void OpenPackageRecovery() => _model.OpenAppPackageRecovery?.Invoke();

    [RelayCommand]
    private void OpenPage(AppHubCard card)
    {
        if (card.Card is { } curated) _model.OpenPageCommand.Execute(curated.App.Id);
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void SelectKit(AppHubKit kit)
    {
        EndKitEdit();
        LoadKitSelection(kit);
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void EditKit(AppHubKit kit)
    {
        EditingKit = kit.Name;
        KitName = kit.Name;
        LoadKitSelection(kit);
    }

    private void LoadKitSelection(AppHubKit kit)
    {
        foreach (var card in kit.Apps) Remember(card);
        _model.SelectAppKit(kit.Kit);
        SelectedFilter = AppHubFilter.Selected;
        SelectedCategory = AppCategory.All;
        SearchText = "";
        SelectedTab = 0;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditingKitText), nameof(IsEditingKit))]
    private string? _editingKit;

    public bool IsEditingKit => EditingKit is not null;
    public string? EditingKitText => EditingKit is { } name ? F("AppHub.EditingKit", name) : null;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void EndKitEdit()
    {
        EditingKit = null;
        KitName = "";
    }

    [RelayCommand(CanExecute = nameof(CanSaveKit))]
    private async Task SaveKitAsync()
    {
        await _model.SaveAppKitAsync(KitName, EditingKit);
        if (_model.AppCenterError is null) EndKitEdit();
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task DeleteKitAsync(AppHubKit kit)
    {
        await _model.DeleteAppKitCommand.ExecuteAsync(kit.Name);
        if (_model.AppCenterError is null && EditingKit == kit.Name) EndKitEdit();
    }

    partial void OnSelectedFilterChanged(AppHubFilter value)
    {
        SelectedCategory = AppCategory.All;
        OnPropertyChanged(nameof(Categories));
        OnPropertyChanged(nameof(CatalogCards));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyBody));
        OnPropertyChanged(nameof(ShowRecommendedHeading));
        SearchInputChanged();
    }

    private bool Matches(EssentialAppCard card) => SelectedFilter switch
    {
        AppHubFilter.OfficialLinks => !card.CanInstall,
        AppHubFilter.Installed => card.IsInstalled,
        AppHubFilter.NotInstalled => card.Detection.State == EssentialState.NotInstalled,
        AppHubFilter.Selected => card.CanInstall && _model.IsAppSelected(card.App.Id),
        _ => true,
    };

    private void UpdateCatalog()
    {
        foreach (var card in _model.AllCards)
        {
            if (_cards.TryGetValue(card.App.Id, out var row)) row.Update(card);
            else _cards.Add(card.App.Id, new(_model, card));
        }
        OnPropertyChanged(nameof(CatalogCards));
        OnPropertyChanged(nameof(Categories));
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(InstalledText));
        OnPropertyChanged(nameof(InstallationHint));
        OnPropertyChanged(nameof(IsEmpty));
        NotifySearch();
        InstallCommand.NotifyCanExecuteChanged();
    }

    private void UpdateSelection()
    {
        foreach (var card in _cards.Values) card.NotifySelection();
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(InstallText));
        OnPropertyChanged(nameof(InstallationHint));
        if (SelectedFilter == AppHubFilter.Selected) OnPropertyChanged(nameof(CatalogCards));
        foreach (var card in _searchRows) card.NotifySelection();
        PruneKnownPackages();
        NotifySearch();
        InstallCommand.NotifyCanExecuteChanged();
        SaveKitCommand.NotifyCanExecuteChanged();
    }

    internal void UpdateAvailability()
    {
        foreach (var card in _cards.Values) card.NotifySelection();
        foreach (var card in _searchRows.Concat(_knownPackages.Values).Distinct()) card.NotifySelection();
        foreach (var property in new[] { nameof(IsLoading), nameof(IsEmpty), nameof(EmptyBody), nameof(Error), nameof(QueueMessage), nameof(InstalledText),
            nameof(ShowPackageRecovery), nameof(ShowRecommendedHeading), nameof(HasRecoveryHost), nameof(IsCheckingRecovery),
            nameof(RecoveryHeadingText), nameof(RecoveryTargetText), nameof(RecoveryStatusText), nameof(RecoveryStateText),
            nameof(RecoveryDismissGuidance), nameof(CanRecheckRecovery), nameof(CanReviewRecovery), nameof(CanDismissRecoveryWarning),
            nameof(Queue), nameof(ShowPendingCancelledNotice), nameof(ShowRestoredQueueNotice), nameof(CanShowResumeQueue) })
            OnPropertyChanged(property);
        NotifyCheck();
        RefreshCommand.NotifyCanExecuteChanged();
        RetryCommand.NotifyCanExecuteChanged();
        InstallCommand.NotifyCanExecuteChanged();
        ClearSelectionCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        SaveKitCommand.NotifyCanExecuteChanged();
        DeleteKitCommand.NotifyCanExecuteChanged();
        SelectKitCommand.NotifyCanExecuteChanged();
        EditKitCommand.NotifyCanExecuteChanged();
        EndKitEditCommand.NotifyCanExecuteChanged();
        ResumeQueueCommand.NotifyCanExecuteChanged();
        CancelPendingQueueCommand.NotifyCanExecuteChanged();
        ClearQueueCommand.NotifyCanExecuteChanged();
        RecheckRecoveryCommand.NotifyCanExecuteChanged();
        ReviewRecoveryCommand.NotifyCanExecuteChanged();
        DismissRecoveryWarningCommand.NotifyCanExecuteChanged();
    }

    private void NotifyCheck()
    {
        foreach (var property in new[] { nameof(ShowCheckPanel), nameof(ShowCheckProgress), nameof(ShowCheckSummary),
            nameof(CheckPhaseText), nameof(CheckProgressIndeterminate), nameof(CheckProgressValue), nameof(CheckPercentText),
            nameof(CheckCountText), nameof(CheckCurrentText), nameof(CheckElapsedText), nameof(CheckSummaryTitle),
            nameof(CheckSummaryDetail) })
            OnPropertyChanged(property);
    }

    private static string Clock(long seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        var culture = LocalizationService.Current.Culture;
        return seconds < 3600 ? time.ToString(@"mm\:ss", culture)
            : (seconds / 3600).ToString(culture) + time.ToString(@"\:mm\:ss", culture);
    }

    private void NotifyQueue()
    {
        PruneKnownPackages();
        foreach (var property in new[] { nameof(Queue), nameof(QueueTotal), nameof(QueueDone), nameof(QueueWaitingCount), nameof(HasPendingQueueItems),
            nameof(QueueText), nameof(QueueHasFailures), nameof(QueueHasCancellations), nameof(HasQueue), nameof(IsQueueEmpty),
            nameof(RestartRequired), nameof(QueueMessage), nameof(ShowPackageRecovery), nameof(ShowPendingCancelledNotice),
            nameof(ShowRestoredQueueNotice), nameof(CanShowResumeQueue) })
            OnPropertyChanged(property);
        ResumeQueueCommand.NotifyCanExecuteChanged();
        CancelPendingQueueCommand.NotifyCanExecuteChanged();
        ClearQueueCommand.NotifyCanExecuteChanged();
    }
}

public enum AppHubFilter { All, NotInstalled, Installed, Selected, OfficialLinks }
public sealed record AppHubFilterOption(AppHubFilter Value, string Label)
{
    public override string ToString() => Label;
}
public sealed record AppHubCategory(AppCategory Value, int Count)
{
    public override string ToString() => Name;

    public string Name => L($"Essentials.Category.{Value}");
}
public sealed record AppHubKit(AppKit Kit, IReadOnlyList<AppHubCard> Apps)
{
    public override string ToString() => Name;

    public string Name => Kit.Name;
    public string Description => L("Functional.SavedKit");
    public string CountText => F("Functional.KitCount", Apps.Count);
    public bool IsCustom => true;
}

public sealed class AppHubCard : ObservableObject
{
    public override string ToString() => Name;

    private readonly EssentialsViewModel _model;
    private readonly Action<AppHubCard>? _remember;
    private AppCatalogEntry? _entry;
    private AppCatalogDetail? _detail;

    internal EssentialAppCard? Card { get; private set; }
    internal string Key { get; }
    internal WinGetPackage? Package => _entry?.Package ?? AppCenterCatalog.PackageFor(Key);

    internal AppHubCard(EssentialsViewModel model, EssentialAppCard card)
    {
        _model = model;
        Card = card;
        Key = card.App.Id;
        // Ícone do catálogo oficial (com cache persistente) também para cartões só-manual; o fallback
        // continua sendo o ícone real do programa instalado.
        IconLoader = token => model.LoadAppIconAsync(Key, token);
    }

    internal AppHubCard(EssentialsViewModel model, AppCatalogEntry entry, Action<AppHubCard> remember)
    {
        _model = model;
        _entry = entry;
        _remember = remember;
        Key = AppCenterCatalog.SelectionKey(AppPackageIdentity.From(entry.Package));
        if (AppCenterCatalog.RecommendedKey(entry.Package.Id, entry.Package.Source) is { } curatedKey)
            IconLoader = token => model.LoadAppIconAsync(curatedKey, token);
        else if (entry.Detection.State == EssentialState.Installed)
            IconLoader = token => model.LoadInstalledAppIconAsync(entry.Package.Name, token);
    }

    private EssentialDetection Detection => _entry?.Detection ?? Card?.Detection ?? new(EssentialState.NotVerified);
    public string Name => _entry?.Package.Name ?? Card!.Name;
    public string? Publisher => _detail?.Publisher ?? _entry?.Publisher ?? Card?.Origin;
    public string? Description => Card?.Description;
    // A search row shows the description only for manual apps; an unsigned installer must be said in the others too.
    public string? UnsignedWarning => !ManualOnly && Package is { } found && AppCenterCatalog.HasUnsignedInstaller(found.Id, found.Source)
        ? "⚠ " + L("AppHub.Unsigned") : null;
    public string IdentityText => Package is { } package ? $"{package.Id} · {package.Source}" : "";
    public string? AvailableVersionText => (_detail?.AvailableVersion ?? Package?.AvailableVersion) is { Length: > 0 } version
        ? F("AppHub.AvailableVersion", version) : null;
    public string? DetailText => _detail switch
    {
        { State: AppCatalogState.Ready, Publisher: null } => L("AppHub.PublisherUnavailable"),
        { State: not AppCatalogState.Ready } detail => L($"AppHub.SearchState.{detail.State}"),
        _ => null
    };
    public Func<CancellationToken, Task<BitmapSource?>>? IconLoader { get; }
    public Geometry FallbackGeometry => AppCategoryIcons.For(Card?.App.Category ??
        EssentialAppCatalog.Apps.FirstOrDefault(app => app.Id == Key)?.Category ?? AppCategory.All);
    public bool Installed => Detection.State == EssentialState.Installed;
    public bool ManualOnly => Card is { CanInstall: false };
    public bool NeedsLogoContrast => Key == "soulseek";
    private bool BrowserOnly => Card?.App.BrowserOnly == true;
    public string PageButtonLabel => BrowserOnly ? L("AppHub.OpenInBrowser")
        : L(Key is "vc-aio" or "soulseek" ? "AppHub.ExternalDownload" : "AppHub.OfficialPage");
    public bool CanSelect => !Installed && _model.IsInstallationAvailable(Package) && !_model.InstallSelectedAppsCommand.IsRunning;
    public bool ShowSelectLabel => !Installed && CanSelect;
    public bool CanOpenOfficial => Card is not null &&
        (Installed || ManualOnly || Package?.Source == CuratedAppInstallation.FeatureSource || !_model.IsInstallationAvailable(Package));
    public bool IsMediaCreationTool => Key is "windows11-mct" or "windows10-mct";
    public string? InstallMethod => BrowserOnly ? L("AppHub.MethodBrowser")
        : IsMediaCreationTool ? L("AppHub.MethodMediaTool")
        : Package is { } package ? L(package.Source switch
    {
        CuratedAppInstallation.FeatureSource => "AppHub.MethodFeature",
        CuratedAppInstallation.OfficialSource => "AppHub.MethodOfficial",
        _ when package.Id == CuratedAppInstallation.StirlingId && _model.InstallationAvailabilityReason is not null =>
            "AppHub.MethodOfficial",
        "msstore" => "AppHub.MethodStore",
        _ => "AppHub.MethodWinGet",
    }) : Detection.State == EssentialState.NotApplicable ? L("AppHub.InstallNotApplicable")
        : Key == "orca" ? L("AppHub.OrcaManual") : L("AppHub.MethodManual");
    public bool IsSelected
    {
        get => _model.IsAppSelected(Key);
        set
        {
            if (value && Installed) return;
            _model.SetAppSelected(Key, value);
            if (value && IsSelected) _remember?.Invoke(this);
            NotifySelection();
        }
    }
    public FeatureStatus State => IsMediaCreationTool
        ? new(L(Key == "windows10-mct" ? "AppHub.MediaToolWindows10State" : "AppHub.MediaToolState"),
            Key == "windows10-mct" ? "Warning" : "Neutral")
        : Installed ? new(string.IsNullOrWhiteSpace(Detection.Version) ? L("Functional.Detected") :
            F("Functional.DetectedVersion", Detection.Version), "Success")
        : Detection.State switch
        {
            // Antes de "Verificar instalados" o estado é neutro; depois, não verificado merece atenção.
            EssentialState.NotVerified => new(L("Functional.NotVerified"), _model.AppCenterChecked ? "Warning" : "Neutral"),
            EssentialState.NotApplicable => new(L("AppHub.InstallNotApplicable"), "Neutral"),
            _ => new(L("Functional.NotInstalled"), "Neutral"),
        };
    internal EssentialState InstallationState => Detection.State;

    internal void Update(EssentialAppCard card)
    {
        Card = card;
        OnPropertyChanged(string.Empty);
    }

    internal void UpdateDetail(AppCatalogDetail detail)
    {
        _detail = detail;
        OnPropertyChanged(nameof(Publisher));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(AvailableVersionText));
    }

    internal void ClearDetail()
    {
        _detail = null;
        OnPropertyChanged(nameof(Publisher));
        OnPropertyChanged(nameof(DetailText));
    }

    internal void MarkInstalled(string? version)
    {
        if (_entry is not { } entry) return;
        _entry = entry with { Detection = new(EssentialState.Installed, version) };
        OnPropertyChanged(nameof(Installed));
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(CanSelect));
        OnPropertyChanged(nameof(ShowSelectLabel));
        OnPropertyChanged(nameof(CanOpenOfficial));
    }

    internal void NotifySelection()
    {
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(CanSelect));
        OnPropertyChanged(nameof(ShowSelectLabel));
        OnPropertyChanged(nameof(CanOpenOfficial));
        OnPropertyChanged(nameof(InstallMethod));
    }
}

public sealed record AppHubQueueRow(AppHubCard Card, AppInstallProgress Progress, bool Blocked, bool QueueRunning = false, bool PackageChangesBlocked = false)
{
    public override string ToString() => Name;

    public string Name => Card.Name;
    public Func<CancellationToken, Task<BitmapSource?>>? IconLoader => Card.IconLoader;
    public Geometry FallbackGeometry => Card.FallbackGeometry;
    public bool IsActive => Progress.State is AppInstallState.Installing or AppInstallState.Verifying;
    public bool IsIndeterminate => IsActive && (Progress.State == AppInstallState.Verifying || Progress.Percent is null);
    public double PercentValue => Progress.Percent ?? 0;
    public string? PercentText => Progress.State == AppInstallState.Installing && Progress.Percent?.ToString("0.#", LocalizationService.Current.Culture) is { } percent
        ? percent + "%" : null;
    public bool CanRemovePending => Progress.State == AppInstallState.Waiting;
    public bool CanRecheck => !QueueRunning && Progress.State is AppInstallState.Unconfirmed or AppInstallState.Interrupted;
    public bool CanRetry => !QueueRunning && !PackageChangesBlocked && !Blocked &&
        Progress.State is AppInstallState.Failed or AppInstallState.Cancelled or AppInstallState.Unconfirmed or AppInstallState.Interrupted;
    public bool HasLogExcerpt => !string.IsNullOrWhiteSpace(Progress.LogExcerpt);
    public bool HasRowActions => CanRemovePending || CanRecheck || CanRetry || HasLogExcerpt;
    public FeatureStatus Stage => new(L($"Functional.InstallState.{Progress.State}"), Progress.State switch
    {
        AppInstallState.Installed or AppInstallState.AlreadyInstalled => "Success",
        AppInstallState.Failed => "Danger",
        AppInstallState.RestartRequired or AppInstallState.Interrupted or AppInstallState.Unconfirmed => "Warning",
        AppInstallState.Installing or AppInstallState.Verifying => "Info",
        _ => "Neutral",
    });
    public string Detail => string.Join(" · ", new[]
    {
        Progress.State == AppInstallState.Waiting && Blocked ? L("AppHub.QueueItemPaused") : Progress.Stage switch
        {
            { } catalog when catalog.StartsWith("Catalog.", StringComparison.Ordinal) => L($"AppHub.SearchState.{catalog[8..]}"),
            "WinGetUnavailable" or "WinGetVersionUnsupported" or "AppUnavailable" => L($"Functional.AppError.{Progress.Stage}"),
            { } stage => PresentationText.Translate(L(stage), LocalizationService.Current.Culture),
            _ => null,
        },
        Progress.State is AppInstallState.Installed or AppInstallState.AlreadyInstalled && !string.IsNullOrWhiteSpace(Progress.InstalledVersion)
            ? F("Functional.DetectedVersion", Progress.InstalledVersion) : null,
        Progress.ExitCode is { } code &&
            !(Progress.State is AppInstallState.Installed or AppInstallState.AlreadyInstalled or AppInstallState.Unconfirmed && code == 0)
            ? F("Functional.ExitCode", code) : null,
    }.Where(value => !string.IsNullOrWhiteSpace(value)));
}

public sealed record AppHubHistoryRow(HistoryRecord Record)
{
    public override string ToString() => Name;

    public string WhenText => Date(Record.Timestamp);
    public string Name => TextOrDash(Record.Details);
    public string Version => TextOrDash(Record.VersionTo);
    public FeatureStatus Result => HistoryStatus(Record);
    public string Detail => string.Join(" · ", new[] { Record.Target, L($"Functional.InstallState.{Record.Message}"),
        Record.ExitCode is { } code && !(Record.Status == Models.HistoryStatus.Success && code == 0)
            ? F("Functional.ExitCode", code) : "" }.Where(value => value.Length > 0));
}
