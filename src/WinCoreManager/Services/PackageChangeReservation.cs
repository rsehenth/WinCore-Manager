using System.IO;

namespace WinCoreManager.Services;

internal sealed class PackageChangeReservation : IDisposable
{
    private readonly WinGetInterruptionStore.Receipt _receipt;
    private readonly Action _released;

    internal PackageChangeReservation(WinGetInterruptionStore.Receipt receipt, Action released)
    {
        _receipt = receipt;
        _released = released;
        Control = CreateControl();
    }

    internal WinGetProcessControl Control { get; private set; }

    /// <summary>Another resource held for exactly as long as this reservation (the servicing gate).</summary>
    internal IDisposable? Companion { get; set; }

    private WinGetProcessControl CreateControl() => new()
    {
        PersistRoot = _receipt.RememberRoot,
        PersistDelegates = _receipt.RememberDelegates,
    };

    internal void PrepareMaintenanceStep(bool subsequentStep)
    {
        _receipt.MarkMaintenanceLaunchPending();
        if (subsequentStep) Control = CreateControl();
    }

    internal void MarkUninstallLaunchPending(string target) => _receipt.MarkUninstallLaunchPending(target);

    internal WinGetProcessControl CreateAppInstallControl(string target)
    {
        var control = new WinGetProcessControl();
        _receipt.Bind(control);
        control.PersistLaunchIntent = () =>
        {
            _receipt.MarkAppInstallLaunchPending(target);
            control.LaunchIntentPersisted = true;
        };
        return control;
    }

    internal bool RecordUninstallOutcome(ProcessRunResult run) => RecordOutcome(run);

    internal bool RecordOutcome(ProcessRunResult run, WinGetPendingReason pendingReason = WinGetPendingReason.Unspecified)
    {
        try { _receipt.RecordOutcome(run, pendingReason); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // Same generic contract as WinGet updates: the observed tree ended, no known delegate or MSI
    // transaction remains, and the root identity was persisted. Uninstallers are no longer held
    // only because an invisible delegate is theoretically possible.
    internal bool CanAdvance(ProcessRunResult run, WinGetProcessControl? control = null)
    {
        control ??= Control;
        return !run.Interrupted && (run.StartFailed && control.RootIdentity is null ||
            run.HasExitCode && run.Observation.IsConclusive && !control.HasActivityAtRelease() &&
            !WingetExitCodes.RequiresReboot(run.ExitCode) && !WingetExitCodes.InstallationInProgress(run.ExitCode) &&
            control.IdentityPersisted && control.IdentityPersistenceError is null);
    }

    internal Task CompleteAsync() => Task.Run(_receipt.ClearOwned);

    private int _disposed;
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _receipt.Dispose();
        Companion?.Dispose();
        _released();
    }
}
