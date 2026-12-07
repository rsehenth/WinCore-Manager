using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.ViewModels;

public partial class TweaksViewModel
{
    private readonly Dictionary<string, bool> _completed = new(StringComparer.Ordinal);
    private bool _advancedLoaded;
    private bool _nativeSettingsOpened;
    private Task? _advancedRead;

    public SettingsPageState Page { get; }
    public bool ShowOptimization => HasOptimization && (!Page.ShowSelector || Page.Advanced);
    public bool ShowAnimationRecovery => Page.ShowSelector && !Page.Advanced &&
        (_animationUndo is not null || AnimationStatus.Length != 0 || AnimationResult.Length != 0 || _changingSetting == TweakSetting.ControlAnimation);
    public bool ShowHibernationRecovery => Page.ShowSelector && !Page.Advanced &&
        (_hibernationControls is { HasReceipt: true } || HibernationResult.Length != 0 || IsChangingHibernation);
    private bool IsChangingHibernation { get; set; }
    internal Task AdvancedRead => _advancedRead ?? Task.CompletedTask;

    internal void ConfigureSession(ISettingsService settings)
    {
        _active = false;
        Page.Configure(settings.Settings.TweaksMode, value =>
        {
            settings.Settings.TweaksMode = value;
            settings.Save();
        });
        OptimizationExpanded = Page.Advanced;
        Page.CancelCommand = CancelInitialLoadCommand;
        Page.PropertyChanged += OnPageChanged;
        if (BackgroundApps is { } apps)
        {
            apps.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(apps.IsChanging)) Page.Writing = IsChanging || apps.IsChanging;
            };
            apps.NativeSettingsOpened = () =>
            {
                _nativeSettingsOpened = true;
                _refreshBackgroundOnReturn = true;
                Page.Stale = true;
            };
        }
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(Page.Advanced)) return;
        OptimizationExpanded = Page.Advanced;
        OnPropertyChanged(nameof(ShowOptimization));
        NotifyAnimationActions();
        NotifyHibernationActions();
        if (Page.Advanced) _ = LoadAdvancedIfNeededAsync();
        else CancelDelivery();
    }

    private void NotifyRecoveryVisibility()
    {
        OnPropertyChanged(nameof(ShowAnimationRecovery));
        OnPropertyChanged(nameof(ShowHibernationRecovery));
    }

    private Task OpenSessionAsync()
    {
        if (_stopped || IsChanging) return Task.CompletedTask;
        if (_opening is { IsCompleted: false } pending)
            return BackgroundApps?.SessionInventoryCancelling == true ? ResumeAfterAsync(pending) : pending;
        if (_completed.Count == SessionPhaseCount) return Task.CompletedTask;
        return _opening = LoadSessionAsync(force: false);
    }

    private async Task ResumeAfterAsync(Task pending)
    {
        await pending;
        if (_active && !_stopped) await OpenSessionAsync();
    }

    private const int SessionPhaseCount = 9;

    private async Task LoadSessionAsync(bool force)
    {
        var token = _queries.Token;
        await Page.Load.RunAsync(
        [
            Phase("SettingsPage.Phase.Power", LoadPowerAsync, () => Power.All(row => row.Reading.Current is not null) && Power.Count > 0),
            Phase("SettingsPage.Phase.Folders", LoadFoldersAsync, () => FolderOptions.All(row => row.Reading.Current is not null) && FolderOptions.Count > 0),
            Phase("SettingsPage.Phase.Visual", LoadVisualToolAsync, () => PerformanceAvailable),
            Phase("SettingsPage.Phase.Protection", LoadProtectionToolAsync, () => ProtectionAvailable),
            Phase("SettingsPage.Phase.Recovery", LoadUndoAsync, () => !Status.Keys.Any()),
            Phase("SettingsPage.Phase.RestorePoints", LoadRestoreAsync, () => _restoreQueryAvailable),
            Phase("SettingsPage.Phase.Animation", () => _optimization is null ? Task.CompletedTask : LoadAnimationAsync(),
                () => _optimization is null || Animation is { Reading.Current: not null } && AnimationStatus.Length == 0),
            Phase("SettingsPage.Phase.Hibernation", LoadHibernationAsync, () => _hibernationService is null || _hibernationControls?.Current is not null),
            ("SettingsPage.Phase.Background", async () =>
            {
                if (BackgroundApps is null) return Cache("SettingsPage.Phase.Background", true);
                if (_completed.TryGetValue("SettingsPage.Phase.Background", out var found)) return found;
                await BackgroundApps.ResumeSessionInventoryAsync(force);
                if (token.IsCancellationRequested || BackgroundApps.SessionInventoryCancelled) return null;
                return Cache("SettingsPage.Phase.Background", BackgroundApps.SessionInventoryComplete);
            })
        ], token);
        if (!token.IsCancellationRequested && _completed.Count == SessionPhaseCount) Page.Stale = false;

        (string, Func<Task<bool?>>) Phase(string key, Func<Task> read, Func<bool> available) => (key, async () =>
        {
            if (_completed.TryGetValue(key, out var found)) return found;
            await read();
            return token.IsCancellationRequested ? null : Cache(key, available());
        });
    }

    private bool Cache(string key, bool available)
    {
        _completed[key] = available;
        return available;
    }

    private void InvalidatePhase(string key)
    {
        if (!Page.ShowSelector) return;
        _completed.Remove(key);
        Page.Stale = true;
    }

    private async Task ReloadPhaseAsync(string key, Func<Task> read, Func<bool> available)
    {
        InvalidatePhase(key);
        if (!_active || _stopped) return;
        var token = _queries.Token;
        await read();
        if (Page.ShowSelector && !token.IsCancellationRequested)
        {
            Cache(key, available());
            Page.Stale = _completed.Count != SessionPhaseCount;
        }
    }

    private Task LoadAdvancedIfNeededAsync()
    {
        if (!_active || _stopped || !ShowOptimization || _advancedLoaded) return Task.CompletedTask;
        return _advancedRead is { IsCompleted: false } ? _advancedRead : _advancedRead = LoadAsync();

        async Task LoadAsync()
        {
            var token = _queries.Token;
            await LoadOptimizationStatesAsync(includeDelivery: false);
            if (!token.IsCancellationRequested) _advancedLoaded = true;
        }
    }

    internal void RefreshAfterNativeSettings()
    {
        if (!Page.ShowSelector || !_nativeSettingsOpened || !_active) return;
        _nativeSettingsOpened = false;
        if (_refreshBackgroundOnReturn)
        {
            _refreshBackgroundOnReturn = false;
            BackgroundApps?.InvalidateSessionInventory();
            InvalidatePhase("SettingsPage.Phase.Background");
        }
        _advancedLoaded = false;
        _optimization?.InvalidateDelivery();
        Page.Stale = true;
        if (_opening is not { IsCompleted: false }) _ = OpenSessionAsync();
        _ = LoadAdvancedIfNeededAsync();
    }

    internal async void InvalidateSessionContext()
    {
        if (_stopped || !Page.ShowSelector) return;
        var previous = _queries;
        _queries = new();
        previous.Cancel();
        previous.Dispose();
        CancelDelivery();
        BackgroundApps?.InvalidateSessionInventory();
        _completed.Clear();
        _advancedLoaded = false;
        Page.Stale = true;
        Power = ReplaceRows(Power, []);
        FolderOptions = ReplaceRows(FolderOptions, []);
        PublishUndo(null, "");
        Animation = null;
        _animationUndo = null;
        PublishHibernation(null);
        OptimizationGroups = [];
        await Task.WhenAll(_opening ?? Task.CompletedTask, AdvancedRead);
        if (_active && !_stopped) _ = OpenAsync();
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RefreshDeliveryAsync(CancellationToken token)
    {
        if (_optimization is null || !_active || !ShowOptimization) return;
        try
        {
            var reading = await _optimization.ReadDeliveryAsync(token);
            if (!_active || token.IsCancellationRequested || !ShowOptimization) return;
            OptimizationGroups = OptimizationGroups.Select(group => group.Rows.Any(row => row.Reading.Definition == reading.Definition)
                ? group with { Rows = group.Rows.Select(row => row.Reading.Definition == reading.Definition ? new OptimizationRow(reading) : row).ToArray() }
                : group).ToArray();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("tweaks.delivery", error, "delivery optimization query failed");
            OptimizationStatus = LocalizationService.Source("Tweaks.CategoryReadFailed");
        }
    }

    private void CancelDelivery() => RefreshDeliveryCommand.Cancel();
    private bool _refreshBackgroundOnReturn;

    [RelayCommand]
    private void CancelInitialLoad()
    {
        if (_stopped || !Page.Load.Running) return;
        var before = _queries;
        _queries = new();
        before.Cancel();
        before.Dispose();
        BackgroundApps?.CancelLoadCommand.Execute(null);
        CancelDelivery();
        Page.Stale = true;
        IsPowerLoading = IsFolderLoading = IsPerformanceLoading = IsProtectionLoading = IsRestoreLoading
            = IsUndoLoading = IsOptimizationLoading = IsAnimationLoading = IsHibernationLoading = false;
    }
}
