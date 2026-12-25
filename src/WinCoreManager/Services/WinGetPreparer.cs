using System.IO;
using System.Text.Json;

namespace WinCoreManager.Services;

/// <summary>Checks, installs, repairs or updates WinGet for every page that depends on it. The pages share this instance, so they
/// also share the record of the last attempt and never run two at once. Nothing runs without a visit: there is no timer.</summary>
internal sealed class WinGetPreparer(WinGetInterruptionStore store, Func<CancellationToken, Task<WinGetAvailability>> detect,
    Func<Action<WinGetComponentProgress>, CancellationToken, Task<WinGetComponentOutcome>> run)
{
    private readonly WinGetComponentState _state = new(store.ComponentStatePath);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Action<WinGetComponentProgress>? _reports;
    private WinGetComponentProgress? _step;
    private int _attempts;

    internal WinGetPreparation? Last { get; private set; }

    /// <summary>Raised on the thread of the page after each attempt.</summary>
    internal event Action? Attempted;

    internal static WinGetPreparer ForWindows(WinGetService service, WinGetInterruptionStore store) =>
        new(store, service.DetectAsync, async (report, token) =>
        {
            var maintenance = WinGetComponentMaintenance.ForWindows(service, store, WinGetComponentMaintenance.PreparationLimit);
            var outcome = await Task.Run(() => maintenance.RunAsync(report, token, checkForUpdate: true), CancellationToken.None);
            service.ComponentLimitationKey = WinGetComponentMaintenance.LimitationKey(outcome);
            System.Diagnostics.Trace.TraceInformation("WinGet preparation: {0}", outcome);
            return outcome;
        });

    /// <param name="retry">The person asked to try again: ignores the interval, unless another page has just tried.</param>
    internal async Task<WinGetAvailability> EnsureAsync(Action<WinGetComponentProgress> report, CancellationToken token, bool retry = false)
    {
        _reports += report;
        var entered = false;
        var attempting = _step is not null;
        try
        {
            entered = _gate.Wait(0, CancellationToken.None);
            if (!entered)
            {
                var attempts = _attempts;
                if (_step is { } current) report(current);
                await _gate.WaitAsync(token).ConfigureAwait(true);
                entered = true;
                // The attempt of the other page answers this request too.
                retry &= attempts == _attempts && !attempting;
            }
            if (!retry)
            {
                if (!TryReadLast()) return await detect(token).ConfigureAwait(true);
                if (Last is { } last && !last.IsDue(DateTimeOffset.UtcNow, operational: true))
                {
                    var current = await detect(token).ConfigureAwait(true);
                    if (WinGetService.SupportsSupervision(current) || !last.IsDue(DateTimeOffset.UtcNow, operational: false)) return current;
                }
            }
            await AttemptAsync(token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            return await detect(token).ConfigureAwait(true);
        }
        finally
        {
            _reports -= report;
            if (entered) _gate.Release();
        }
    }

    /// <summary>A WinGet that works needs no notice: its own update can wait for the next check.</summary>
    internal WinGetComponentOutcome? ProblemFor(WinGetAvailability? availability) =>
        Last is { Completed: false, Dismissed: false } last &&
        (availability is null || !WinGetService.SupportsSupervision(availability)) ? last.Outcome : null;

    internal void Dismiss()
    {
        if (Last is { } last) Last = last with { Dismissed = true };
        try
        {
            if (_state.ReadPreparation() is { } state) _state.WritePreparation(state with { Dismissed = true });
        }
        catch (Exception ex) when (IsStateFailure(ex))
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "dismissal not saved");
        }
    }

    private bool TryReadLast()
    {
        try
        {
            Last = _state.ReadPreparation();
            return true;
        }
        catch (Exception ex) when (IsStateFailure(ex))
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "state unavailable");
            return false;
        }
    }

    private async Task AttemptAsync(CancellationToken token)
    {
        WinGetPreparation? previous;
        try
        {
            previous = _state.ReadPreparation();
            // Recorded first: a crash during the attempt must not repeat it on every visit.
            _state.WritePreparation(new(WinGetComponentOutcome.Interrupted, AtUtc: DateTimeOffset.UtcNow));
        }
        catch (Exception ex) when (IsStateFailure(ex))
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "state unavailable");
            Last = new(WinGetComponentOutcome.Failed);
            return;
        }

        var active = true;
        _attempts++;
        Report(new(false));
        var progress = new Progress<WinGetComponentProgress>(step => { if (active) Report(step); });
        void Report(WinGetComponentProgress step)
        {
            _step = step;
            _reports?.Invoke(step);
        }
        WinGetComponentOutcome outcome;
        try { outcome = await run(((IProgress<WinGetComponentProgress>)progress).Report, token).ConfigureAwait(true); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { outcome = WinGetComponentOutcome.Cancelled; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "preparation failed");
            outcome = WinGetComponentOutcome.Failed;
        }
        finally
        {
            active = false;
            _step = null;
        }

        Last = new(outcome, AtUtc: DateTimeOffset.UtcNow);
        // Nothing was attempted: another package operation or a session without the desktop user.
        var notAttempted = outcome is WinGetComponentOutcome.Busy or WinGetComponentOutcome.SessionUnavailable;
        try { _state.WritePreparation(notAttempted ? previous : Last); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("updates.winget-preparation", ex, "result not saved");
        }
        Attempted?.Invoke();
    }

    private static bool IsStateFailure(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;

    internal static string StepKey(WinGetComponentProgress step) => !step.Updating ? "WinGetPrep.Checking"
        : step.Downloading ? "WinGetPrep.Downloading" : step.Installing ? "WinGetPrep.Installing" : "WinGetPrep.Updating";

    internal static int Percent(double fraction) => (int)(Math.Clamp(fraction, 0, 1) * 100);

    internal static string ProblemKey(WinGetComponentOutcome outcome) => $"WinGetPrep.Problem.{outcome switch
    {
        WinGetComponentOutcome.Offline or WinGetComponentOutcome.TimedOut or WinGetComponentOutcome.PolicyBlocked or
            WinGetComponentOutcome.ConsentRequired or WinGetComponentOutcome.Cancelled or WinGetComponentOutcome.Interrupted or
            WinGetComponentOutcome.Busy or WinGetComponentOutcome.SessionUnavailable or WinGetComponentOutcome.Unverified or
            WinGetComponentOutcome.VerificationFailed => outcome.ToString(),
        WinGetComponentOutcome.RegistrationUnavailable => "NotInstalled",
        WinGetComponentOutcome.SourceUnavailable or WinGetComponentOutcome.UpdateUnavailable => "SourceUnavailable",
        _ => "Failed",
    }}";
}
