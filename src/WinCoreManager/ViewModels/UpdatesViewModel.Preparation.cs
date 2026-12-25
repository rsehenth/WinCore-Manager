using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

/// <summary>Checks, installs or updates WinGet on its own before the scan, at most once a day while nothing is missing.</summary>
public partial class UpdatesViewModel
{
    private WinGetComponentState? _preparationState;
    private WinGetPreparation? _lastPreparation;

    internal Func<Action<WinGetComponentProgress>, CancellationToken, Task<WinGetComponentOutcome>>? PrepareWinGet { get; set; }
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

    /// <summary>False while the last attempt of this profile is recent.</summary>
    private bool PreparationIsDue()
    {
        if (PrepareWinGet is null || _interruptionStore is null) return false;
        _preparationState ??= new(_interruptionStore.ComponentStatePath);
        try
        {
            _lastPreparation = _preparationState.ReadPreparation();
            return _lastPreparation?.IsDue(DateTimeOffset.UtcNow) ?? true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "state unavailable");
        }
        return false;
    }

    /// <summary>A WinGet that works needs no notice: its own update can wait for the next check.</summary>
    private void ShowPreparationResult(WinGetAvailability? availability) =>
        PreparationProblem = _lastPreparation is { Completed: false, Dismissed: false } last &&
            (availability is null || !WinGetService.SupportsSupervision(availability)) ? ProblemText(last.Outcome) : string.Empty;

    private async Task PrepareWinGetAsync(CancellationToken token)
    {
        PreparationProblem = string.Empty;
        WinGetPreparation? previous;
        try
        {
            previous = _preparationState!.ReadPreparation();
            // Recorded first: a crash during the attempt must not repeat it on every visit.
            _preparationState.WritePreparation(new(WinGetComponentOutcome.Interrupted, AtUtc: DateTimeOffset.UtcNow));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "state unavailable");
            _lastPreparation = new(WinGetComponentOutcome.Failed);
            return;
        }

        var active = true;
        StatusText = CurrentOperation = ScanProgress = L("WinGetPrep.Checking");
        var progress = new Progress<WinGetComponentProgress>(step =>
        {
            if (!active) return;
            var key = !step.Updating ? "WinGetPrep.Checking" : step.Downloading ? "WinGetPrep.Downloading"
                : step.Installing ? "WinGetPrep.Installing" : "WinGetPrep.Updating";
            StatusText = CurrentOperation = L(key);
            ScanProgress = step.Fraction is { } done
                ? LocalizationService.Source(key + "Percent", (int)(Math.Clamp(done, 0, 1) * 100)) : StatusText;
            ScanFraction = step.Fraction;
        });
        WinGetComponentOutcome outcome;
        try { outcome = await PrepareWinGet!(((IProgress<WinGetComponentProgress>)progress).Report, token).ConfigureAwait(true); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { outcome = WinGetComponentOutcome.Cancelled; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "preparation failed");
            outcome = WinGetComponentOutcome.Failed;
        }
        finally
        {
            active = false;
            ScanFraction = null;
        }

        var result = _lastPreparation = new(outcome, AtUtc: DateTimeOffset.UtcNow);
        // Nothing was attempted: another package operation or a session without the desktop user.
        var notAttempted = outcome is WinGetComponentOutcome.Busy or WinGetComponentOutcome.SessionUnavailable;
        try { _preparationState.WritePreparation(notAttempted ? previous : result); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "result not saved");
        }
        AppendLog(result.Completed ? L("WinGetPrep.Ready") : ProblemText(outcome));
        RefreshInterruptionState();
    }

    private static string ProblemText(WinGetComponentOutcome outcome) => L($"WinGetPrep.Problem.{outcome switch
    {
        WinGetComponentOutcome.Offline or WinGetComponentOutcome.TimedOut or WinGetComponentOutcome.PolicyBlocked or
            WinGetComponentOutcome.ConsentRequired or WinGetComponentOutcome.Cancelled or WinGetComponentOutcome.Interrupted or
            WinGetComponentOutcome.Busy or WinGetComponentOutcome.SessionUnavailable or WinGetComponentOutcome.Unverified or
            WinGetComponentOutcome.VerificationFailed => outcome.ToString(),
        WinGetComponentOutcome.RegistrationUnavailable => "NotInstalled",
        WinGetComponentOutcome.SourceUnavailable or WinGetComponentOutcome.UpdateUnavailable => "SourceUnavailable",
        _ => "Failed",
    }}");

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RetryPreparationAsync()
    {
        if (!CanRefresh() || _preparationState is null) return;
        await DetectAndScanAsync(preserveSelection: true, prepare: true).ConfigureAwait(true);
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
        if (_lastPreparation is { } last) _lastPreparation = last with { Dismissed = true };
        try
        {
            if (_preparationState?.ReadPreparation() is { } state) _preparationState.WritePreparation(state with { Dismissed = true });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "dismissal not saved");
        }
    }
}
