using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.ViewModels;

public sealed class OptimizationRow
{
    internal const string ResourcePrefix = "Optimization.";
    internal OptimizationRow(OptimizationReading reading) => Reading = reading;
    internal OptimizationReading Reading { get; }

    public string Name => Reading.Definition.Title;
    public string Description => Reading.Definition.Description;
    public string Consequences => Reading.Definition.Consequences;
    public string State => LocalizationService.Source(ResourcePrefix + Reading.Observation.State);
    public string Detail => Reading.Observation.Detail;
    public string Scope => LocalizationService.Source(Reading.Definition.Scope == OptimizationScope.User
        ? "Optimization.UserScope" : "Optimization.DeviceScope");
    public bool CanOpen => Reading.CanOpen;
    public bool IsHibernation => Reading.Definition.Surface == OptimizationSurface.Hibernation;

    // The row says what its action does: WinCore writes only for hibernation; every other row opens a native screen.
    public string ActionKind => IsHibernation ? "Direct"
        : Reading.Definition.Surface is OptimizationSurface.EdgeBackground or OptimizationSurface.EdgeStartup ? "Edge" : "Windows";
    public string ActionKindText => LocalizationService.Source(ActionKind switch
    {
        "Direct" => "SettingsPage.Kind.Direct",
        "Edge" => "SettingsPage.Kind.Edge",
        _ => "SettingsPage.Kind.Windows",
    });
    public string ActionLabel => LocalizationService.Source(ActionKind == "Edge" ? "Optimization.OpenEdge" : "Optimization.OpenSettings");
    public string ActionGlyph => ActionKind switch { "Direct" => "", "Edge" => "", _ => "" };

    // Preference states are neutral on purpose: on or off is the person's choice, not a security verdict.
    public string StateTone => Reading.Observation.State switch
    {
        OptimizationState.Managed or OptimizationState.Unsupported => "Locked",
        OptimizationState.Partial or OptimizationState.Unavailable => "Warning",
        OptimizationState.Pending => "Info",
        _ => "Neutral",
    };
    public string StateGlyph => Reading.Observation.State switch
    {
        OptimizationState.Enabled => "",
        OptimizationState.Disabled => "",
        OptimizationState.NotConfigured => "",
        OptimizationState.Managed or OptimizationState.Unsupported => "",
        OptimizationState.Partial or OptimizationState.Unavailable => "",
        OptimizationState.Pending => "",
        _ => "",
    };
}

public sealed record OptimizationGroup(string Name, IReadOnlyList<OptimizationRow> Rows)
{
    public bool IsExpanded { get; set; }
}

public partial class TweaksViewModel
{
    private OptimizationService? _optimization;
    private HibernationService? _hibernationService;
    private HibernationControls? _hibernationControls;
    private Task? _optimizationRead;
    private bool _readingDelivery;
    private Task? _animationRead;
    private Task? _hibernationRead;
    private TweakChange? _animationUndo;

    [ObservableProperty] private IReadOnlyList<OptimizationGroup> _optimizationGroups = [];
    [ObservableProperty] private bool _hasOptimization;
    [ObservableProperty] private bool _optimizationExpanded;
    [ObservableProperty] private bool _isOptimizationLoading;
    [ObservableProperty] private string _optimizationStatus = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditAnimation))]
    [NotifyCanExecuteChangedFor(nameof(ApplyAnimationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreAnimationCommand))]
    private bool _isAnimationLoading;

    [ObservableProperty] private TweakRow? _animation;
    [ObservableProperty] private string _animationStatus = "";
    [ObservableProperty] private string _animationResult = "";
    [ObservableProperty] private string _hibernationStatus = "";
    [ObservableProperty] private string _hibernationResult = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DisableHibernationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreHibernationCommand))]
    private bool _isHibernationLoading;

    [ObservableProperty] private bool _canElevateForHibernation;

    public bool CanEditAnimation => _active && !_stopped && !IsChanging && !IsAnimationLoading &&
        Animation is { CanEdit: true } && _animationUndo is null && AnimationStatus.Length == 0;

    internal void AttachOptimization(OptimizationService service, HibernationService? hibernation = null)
    {
        _optimization = service;
        _hibernationService = hibernation;
        HasOptimization = true;
    }

    private Task RefreshOptimizationAsync(bool includeDelivery)
    {
        if (_optimization is null) return Task.CompletedTask;
        var categories = LoadOptimizationStatesAsync(includeDelivery);
        return IsChanging ? categories : Task.WhenAll(categories, ReadOnce(ref _animationRead, LoadAnimationAsync),
            ReadOnce(ref _hibernationRead, LoadHibernationAsync));
    }

    private Task LoadOptimizationStatesAsync(bool includeDelivery)
    {
        if (_optimizationRead is { IsCompleted: false } running)
            return includeDelivery && !_readingDelivery ? RefreshAfterInitialAsync(running) : running;
        _readingDelivery = includeDelivery;
        return _optimizationRead = LoadOptimizationAsync(includeDelivery);
    }

    private async Task RefreshAfterInitialAsync(Task initial)
    {
        var queries = _queries;
        await initial;
        if (_active && !_stopped && ReferenceEquals(queries, _queries)) await LoadOptimizationStatesAsync(includeDelivery: true);
    }

    private Task LoadOptimizationAsync(bool includeDelivery) => LoadAsync(
        token => _optimization!.ReadAsync(includeDelivery, token), readings =>
        {
            var previous = OptimizationGroups.SelectMany(group => group.Rows).Select(row => row.Reading);
            var byCategory = readings.GroupBy(item => item.Definition.Category).ToArray();
            if (!previous.SequenceEqual(byCategory.SelectMany(group => group)))
            {
                var expanded = OptimizationGroups.Where(group => group.IsExpanded).Select(group => group.Name).ToHashSet();
                OptimizationGroups = byCategory.Select(group =>
                {
                    var title = LocalizationService.Source(OptimizationRow.ResourcePrefix + group.Key);
                    return new OptimizationGroup(title, group.Select(item => new OptimizationRow(item)).ToArray())
                    {
                        IsExpanded = expanded.Contains(title),
                    };
                }).ToArray();
            }
            OptimizationStatus = "";
        }, () => OptimizationStatus = LocalizationService.Source("Tweaks.CategoryReadFailed"), busy => IsOptimizationLoading = busy);

    private Task LoadAnimationAsync() => LoadAsync(async token =>
    {
        var reading = await _service.ReadAnimationAsync(token);
        var undo = await _service.ReadAnimationUndoAsync(token);
        return (reading, undo);
    }, result =>
    {
        _animationUndo = result.undo.Change;
        AnimationStatus = result.undo.StatusKey.Length == 0 ? "" : LocalizationService.Source(result.undo.StatusKey);
        Animation = new(result.reading);
        NotifyAnimationActions();
    }, () =>
    {
        _animationUndo = null;
        Animation = null;
        AnimationStatus = LocalizationService.Source("Tweaks.CategoryReadFailed");
        NotifyAnimationActions();
    }, loading => IsAnimationLoading = loading);

    partial void OnAnimationChanging(TweakRow? value)
    {
        if (Animation is { } before) before.PropertyChanged -= OnAnimationChoiceChanged;
    }

    partial void OnAnimationChanged(TweakRow? value)
    {
        if (value is not null) value.PropertyChanged += OnAnimationChoiceChanged;
        NotifyAnimationActions();
    }

    partial void OnIsChangingChanged(bool value)
    {
        Page.Writing = value || BackgroundApps?.IsChanging == true;
        NotifyAnimationActions();
        NotifyHibernationActions();
    }

    private void OnAnimationChoiceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(TweakRow.Choice)) ApplyAnimationCommand.NotifyCanExecuteChanged();
    }

    private void NotifyAnimationActions()
    {
        NotifyRecoveryVisibility();
        OnPropertyChanged(nameof(CanEditAnimation));
        ApplyAnimationCommand.NotifyCanExecuteChanged();
        RestoreAnimationCommand.NotifyCanExecuteChanged();
    }

    private bool CanApplyAnimation() => ShowOptimization && CanEditAnimation && Animation is { Changed: true };

    private bool CanRestoreAnimation() => _active && !_stopped && !IsChanging && !IsAnimationLoading && _animationUndo is not null;

    [RelayCommand(CanExecute = nameof(CanApplyAnimation))]
    private Task ApplyAnimationAsync() => CanApplyAnimation() && Animation is { Choice: { } choice } row
        ? ChangeAnimationAsync(choice.Label, () => _service.ApplyAsync(row.Reading, choice.Value, confirmed: true))
        : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanRestoreAnimation))]
    private Task RestoreAnimationAsync() => CanRestoreAnimation() && _animationUndo is { } change
        ? ChangeAnimationAsync(LocalizationService.Source("Optimization.RestorePrevious"), () => _service.UndoAsync(change, confirmed: true))
        : Task.CompletedTask;

    private async Task ChangeAnimationAsync(string requested, Func<Task<WindowsActionResult>> action)
    {
        _changingSetting = TweakSetting.ControlAnimation;
        IsChanging = true;
        try
        {
            var definition = OptimizationCatalog.Animation;
            var prompt = LocalizationService.Source("Optimization.AnimationConfirm", Animation?.CurrentText ?? "", requested,
                definition.Consequences);
            if (!_confirmation.Confirm(definition.Title, prompt) || _stopped || !_active) return;
            var result = await action();
            await (_animationRead = ReloadPhaseAsync("SettingsPage.Phase.Animation", LoadAnimationAsync, () => Animation is { Reading.Current: not null }));
            AnimationResult = result.Message;
        }
        finally { IsChanging = false; _changingSetting = null; }
    }

    [RelayCommand]
    private Task OpenOptimizationAsync(OptimizationRow row)
    {
        if (!_active || _stopped || _optimization is null || !row.CanOpen ||
            !OptimizationGroups.Any(group => group.Rows.Contains(row))) return Task.CompletedTask;
        string[] phases = row.IsHibernation
            ? ["SettingsPage.Phase.Hibernation", "SettingsPage.Phase.Power", "SettingsPage.Phase.Recovery"]
            : row.Reading.Definition.Surface == OptimizationSurface.Animation
                ? ["SettingsPage.Phase.Animation"]
                : [];
        return LaunchOptimizationAsync(() => _optimization.Open(row.Reading), phases);
    }

    [RelayCommand]
    private Task OpenAnimationSettingsAsync()
    {
        if (!_active || _stopped) return Task.CompletedTask;
        return LaunchOptimizationAsync(() => WindowsOptimizationPlatform.OpenForDesktop(
            OptimizationCatalog.Animation.Settings(Environment.OSVersion.Version.Build)),
            "SettingsPage.Phase.Animation");
    }

    private async Task LaunchOptimizationAsync(Func<bool> open, params string[] phases)
    {
        var opened = await Task.Run(open);
        if (_active && !_stopped)
        {
            OptimizationStatus = opened ? "" : LocalizationService.Source("Optimization.OpenFailed");
            if (opened)
            {
                _nativeSettingsOpened = true;
                foreach (var phase in phases) InvalidatePhase(phase);
            }
        }
    }

    private Task LoadHibernationAsync() => _hibernationService is { } service
        ? LoadAsync(service.ReadAsync, PublishHibernation, () => PublishHibernation(null),
            busy => IsHibernationLoading = busy)
        : Task.CompletedTask;

    private void PublishHibernation(HibernationControls? controls)
    {
        _hibernationControls = controls;
        CanElevateForHibernation = controls?.RequiresElevationForChange == true;
        var key = controls switch
        {
            { Review: true } => "Message.APreviousChangeNeedsReviewItsRecoveryRecord",
            { CanRestore: true } => "Optimization.HibernationRestorable",
            { CanDisable: true } => "Optimization.HibernationReversible",
            { Access: OperationAccess.PolicyManaged } => "Optimization.HibernationPolicy",
            { Access: OperationAccess.WrongUser } => "Optimization.WrongUser",
            { Access: OperationAccess.Unsupported } => "Optimization.HibernationEdition",
            _ when CanElevateForHibernation => "Optimization.HibernationElevate",
            _ => "Optimization.HibernationNative",
        };
        HibernationStatus = LocalizationService.Source(key);
        NotifyHibernationActions();
    }

    private bool CanDisableHibernation() => _active && !_stopped && !IsChanging && !IsHibernationLoading &&
        ShowOptimization && _hibernationControls?.CanDisable == true;

    private bool CanRestoreHibernation() => _active && !_stopped && !IsChanging && !IsHibernationLoading &&
        _hibernationControls?.CanRestore == true;

    private void NotifyHibernationActions()
    {
        NotifyRecoveryVisibility();
        DisableHibernationCommand.NotifyCanExecuteChanged();
        RestoreHibernationCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanDisableHibernation))]
    private Task DisableHibernationAsync() => CanDisableHibernation() ? ChangeHibernationAsync(restore: false) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanRestoreHibernation))]
    private Task RestoreHibernationAsync() => CanRestoreHibernation() ? ChangeHibernationAsync(restore: true) : Task.CompletedTask;

    private async Task ChangeHibernationAsync(bool restore)
    {
        if (_hibernationControls is not { } controls || _hibernationService is not { } service) return;
        IsChangingHibernation = true;
        IsChanging = true;
        try
        {
            var prompt = LocalizationService.Source(restore ? "Optimization.HibernationRestoreConfirm" : "Optimization.HibernationDisableConfirm");
            if (!_confirmation.Confirm(LocalizationService.Source("Optimization.Hibernation"), prompt) || _stopped || !_active) return;
            var result = await service.ChangeAsync(controls, restore, confirmed: true);
            _advancedLoaded = false;
            await Task.WhenAll(_hibernationRead = ReloadPhaseAsync("SettingsPage.Phase.Hibernation", LoadHibernationAsync, () => _hibernationControls?.Current is not null),
                ShowOptimization ? RefreshAfterHibernationAsync() : Task.CompletedTask);
            HibernationResult = result.Message;
        }
        finally { IsChangingHibernation = false; IsChanging = false; }
    }

    private async Task RefreshAfterHibernationAsync()
    {
        if (_optimizationRead is { IsCompleted: false } pending) await pending;
        if (_active && !_stopped) await LoadOptimizationStatesAsync(includeDelivery: false);
    }
}
