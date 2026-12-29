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
    public bool ShowOptimization => HasOptimization;
    public bool ShowAnimationRecovery => _animationUndo is not null || AnimationStatus.Length != 0 ||
        AnimationResult.Length != 0 || _changingSetting == TweakSetting.ControlAnimation;
    public bool ShowHibernationRecovery => _hibernationControls is { HasReceipt: true } ||
        HibernationResult.Length != 0 || IsChangingHibernation;
    private bool IsChangingHibernation { get; set; }
    internal Task AdvancedRead => _advancedRead ?? Task.CompletedTask;

    internal void ConfigureSession()
    {
        _active = false;
        Page.EnableSession();
        Page.CancelCommand = CancelInitialLoadCommand;
        if (BackgroundApps is { } apps)
        {
            apps.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(apps.IsChanging)) Page.Writing = IsChanging || apps.IsChanging;
            };
        }
    }

    private void NotifyRecoveryVisibility()
    {
        OnPropertyChanged(nameof(ShowAnimationRecovery));
        OnPropertyChanged(nameof(ShowHibernationRecovery));
    }

    private Task OpenSessionAsync()
    {
        if (_stopped || IsChanging) return Task.CompletedTask;
        if (_opening is { IsCompleted: false } pending) return pending;
        if (_completed.Count == SessionPhaseCount) return Task.CompletedTask;
        return _opening = LoadSessionAsync();
    }

    private const int SessionPhaseCount = 10;

    private async Task LoadSessionAsync()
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
            Phase("SettingsPage.Phase.MenuDelay", LoadMenuDelayAsync,
                () => _menuDelayService is null || MenuDelay is { RestrictionText.Length: 0 }),
            Phase("SettingsPage.Phase.PrintScreen", LoadPrintScreenAsync,
                () => _printScreenService is null || PrintScreen is { RestrictionText.Length: 0 })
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
        _completed.Remove(key);
        Page.Stale = true;
    }

    private async Task ReloadPhaseAsync(string key, Func<Task> read, Func<bool> available)
    {
        InvalidatePhase(key);
        if (!_active || _stopped) return;
        var token = _queries.Token;
        await read();
        if (!token.IsCancellationRequested)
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
        if (!_nativeSettingsOpened || !_active) return;
        _nativeSettingsOpened = false;
        _advancedLoaded = false;
        _optimization?.InvalidateDelivery();
        Page.Stale = true;
        if (_opening is not { IsCompleted: false }) _ = OpenSessionAsync();
        _ = LoadAdvancedIfNeededAsync();
    }

    internal async void InvalidateSessionContext()
    {
        if (_stopped) return;
        var previous = _queries;
        _queries = new();
        previous.Cancel();
        previous.Dispose();
        CancelDelivery();
        _completed.Clear();
        _advancedLoaded = false;
        Page.Stale = true;
        Power = ReplaceRows(Power, []);
        FolderOptions = ReplaceRows(FolderOptions, []);
        PublishUndo(null, "");
        Animation = null;
        _animationUndo = null;
        PublishHibernation(null);
        ResetMenuDelay();
        ResetPrintScreen();
        OptimizationRows = [];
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
            var index = -1;
            for (var i = 0; i < OptimizationRows.Count; i++)
                if (OptimizationRows[i].Reading.Definition == reading.Definition) { index = i; break; }
            if (index < 0) return;
            var rows = OptimizationRows.ToArray();
            rows[index] = new OptimizationRow(reading);
            OptimizationRows = rows;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("tweaks.delivery", error, "delivery optimization query failed");
            OptimizationStatus = LocalizationService.Source("Tweaks.CategoryReadFailed");
        }
    }

    private void CancelDelivery() => RefreshDeliveryCommand.Cancel();

    [RelayCommand]
    private void CancelInitialLoad()
    {
        if (_stopped || !Page.Load.Running) return;
        var before = _queries;
        _queries = new();
        before.Cancel();
        before.Dispose();
        CancelDelivery();
        Page.Stale = true;
        IsPowerLoading = IsFolderLoading = IsPerformanceLoading = IsProtectionLoading = IsRestoreLoading
            = IsUndoLoading = IsOptimizationLoading = IsAnimationLoading = IsHibernationLoading
            = IsMenuDelayLoading = IsPrintScreenLoading = false;
    }
}
