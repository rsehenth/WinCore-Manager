using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

/// <summary>Shows the automatic preparation of WinGet that runs before the scan.</summary>
public partial class UpdatesViewModel
{
    private WinGetPreparer? _preparer;
    private bool _winGetMissing;

    internal WinGetPreparer? Preparer
    {
        get => _preparer;
        set
        {
            _preparer = value;
            if (value is not null) value.Attempted += OnPreparationAttempted;
        }
    }

    internal Func<Uri, bool>? OpenWeb { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPreparationNotice))]
    private string _preparationProblem = string.Empty;

    public bool ShowPreparationNotice => PreparationProblem.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScanPercent), nameof(ScanIndeterminate))]
    private double? _scanFraction;

    public double ScanPercent => 100 * (ScanFraction ?? 0);
    public bool ScanIndeterminate => ScanFraction is null;

    private void ShowPreparationResult(WinGetAvailability? availability) =>
        PreparationProblem = _preparer?.ProblemFor(availability) is { } problem ? L(WinGetPreparer.ProblemKey(problem)) : string.Empty;

    private async Task<WinGetAvailability> PrepareAndDetectAsync(WinGetPreparer preparer, bool retry, CancellationToken token)
    {
        try
        {
            var availability = await preparer.EnsureAsync(step =>
            {
                PreparationProblem = string.Empty;
                var key = WinGetPreparer.StepKey(step);
                StatusText = CurrentOperation = L(key);
                ScanProgress = step.Fraction is { } done ? LocalizationService.Source(key + "Percent", WinGetPreparer.Percent(done)) : StatusText;
                ScanFraction = step.Fraction;
            }, token, retry).ConfigureAwait(true);
            _winGetMissing = !WinGetService.SupportsSupervision(availability);
            return availability;
        }
        catch (OperationCanceledException)
        {
            ShowPreparationResult(_winGet.LastDetection);
            throw;
        }
        finally { ScanFraction = null; }
    }

    private void OnPreparationAttempted()
    {
        // App Center may have prepared WinGet: only an attempt this page waited for belongs to its log and progress.
        if (IsScanning)
        {
            var last = _preparer!.Last!;
            AppendLog(L(last.Completed ? "WinGetPrep.Ready" : WinGetPreparer.ProblemKey(last.Outcome)));
            StatusText = CurrentOperation = ScanProgress = L("WinGetPrep.Preparing");
            ScanFraction = null;
        }
        else if (_preparer!.Last is { Completed: true }) PreparationProblem = string.Empty;
        RefreshInterruptionState();
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RetryPreparationAsync()
    {
        if (!CanRefresh() || _preparer is null) return;
        await DetectAndScanAsync(preserveSelection: true, prepare: true, retry: true).ConfigureAwait(true);
        if (HasInterruptedUpdate) await RecheckInterruptionAsync();
    }

    [RelayCommand]
    private void OpenAppInstallerPage()
    {
        if (OpenWeb?.Invoke(WindowsExternalNavigation.AppInstallerPage) != true) StatusText = L("WinGetPrep.PageFailed");
    }

    [RelayCommand]
    private void DismissPreparation()
    {
        PreparationProblem = string.Empty;
        _preparer?.Dismiss();
    }
}
