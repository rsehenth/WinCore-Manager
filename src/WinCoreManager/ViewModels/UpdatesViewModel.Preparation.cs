using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.ViewModels;

/// <summary>First visit to Updates: checks, installs or updates WinGet once, before the normal scan.</summary>
public partial class UpdatesViewModel
{
    private WinGetComponentState? _preparationState;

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

    internal static bool ConfirmWinGetDownload(long? size) => LocalizedDialog.Confirm(System.Windows.Application.Current?.MainWindow,
        LocalizationService.Current["WinGetPrep.Consent.Title"], DownloadNotice(size), "WinGetPrep.Consent.Accept");

    /// <summary>What will be downloaded and its published size; an unknown size is said, never estimated.</summary>
    internal static string DownloadNotice(long? size) => size is { } bytes
        ? LocalizationService.Current.Format("WinGetPrep.Consent.Install", (bytes + (1 << 20) - 1) >> 20)
        : LocalizationService.Current["WinGetPrep.Consent.Update"];

    /// <summary>True when no attempt was recorded for this profile; otherwise shows the pending notice of an unfinished one.</summary>
    private bool PreparationIsDue()
    {
        if (PrepareWinGet is null || _interruptionStore is null) return false;
        _preparationState ??= new(_interruptionStore.ComponentStatePath);
        try
        {
            if (_preparationState.ReadPreparation() is not { } previous) return true;
            if (previous is { Completed: false, Dismissed: false }) PreparationProblem = ProblemText(previous.Outcome);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "state unavailable");
        }
        return false;
    }

    private async Task PrepareWinGetAsync(CancellationToken token)
    {
        PreparationProblem = string.Empty;
        WinGetPreparation? previous;
        try
        {
            previous = _preparationState!.ReadPreparation();
            // Recorded first: a crash during the attempt must not repeat it on every visit.
            _preparationState.WritePreparation(new(WinGetComponentOutcome.Interrupted));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "state unavailable");
            PreparationProblem = ProblemText(WinGetComponentOutcome.Failed);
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

        var result = new WinGetPreparation(outcome);
        // Nothing was attempted: another package operation or a session without the desktop user.
        var notAttempted = outcome is WinGetComponentOutcome.Busy or WinGetComponentOutcome.SessionUnavailable;
        try { _preparationState.WritePreparation(notAttempted ? previous : result); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "result not saved");
        }
        if (!result.Completed && !(notAttempted && previous is null)) PreparationProblem = ProblemText(outcome);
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
