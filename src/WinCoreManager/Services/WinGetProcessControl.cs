using System.IO;
using System.Threading;
using System.Diagnostics;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Models;

namespace WinCoreManager.Services;

internal enum WinGetControlState { Waiting, Running, Cancelling, NeedsDecision, Finished }

internal enum ControlledProcessState { NotObserved, Active, Exited }
internal enum DelegatedProcessState { Possible, KnownActive, CompletionVerified }
internal enum WinGetCompletionContract { None, MsiTransaction, MsixRegistration }

internal readonly record struct ExternalProcessObservation(
    ControlledProcessState ControlledProcesses, DelegatedProcessState Delegation,
    WinGetCompletionContract Contract = WinGetCompletionContract.None)
{
    // Generic completion contract: every process the supervisor could observe (Job Object members
    // and known delegates) has ended and no Windows Installer transaction remains. Invisible delegation
    // cannot be excluded for a generic installer; it is a documented residual risk, not proof of activity.
    // CompletionVerified only labels the stronger per-technology evidence (MSI log, MSIX registration).
    internal bool IsConclusive => ControlledProcesses == ControlledProcessState.Exited &&
        Delegation != DelegatedProcessState.KnownActive;
}

// The caller can request actions. Only the worker holds process and job handles.
internal sealed class WinGetProcessControl
{
    private int _state;
    private int _force;
    private int _detach;
    private int _batchStop;
    private WinGetProcessIdentity? _rootIdentity;
    internal Func<WinGetPackage, CancellationToken, Task<string?>>? ChooseInstallLocation { get; init; }
    internal Func<WinGetPackage, BattleNetInstallation, CancellationToken, Task<string?>>? ConfirmBattleNetLocation { get; init; }
    internal WinGetPackage? PreparedPackage { get; set; }
    internal WinGetInventoryBaseline InventoryBaseline { get; set; }
    internal string? InstallLocation { get; set; }
    internal BattleNetUpgradeAuthorization? BattleNetAuthorization { get; set; }
    internal Action? PersistLaunchIntent { get; set; }
    internal bool LaunchIntentPersisted { get; set; }
    internal bool DetachOnCancellation { get; init; }
    internal Action<WinGetProcessIdentity>? PersistRoot { get; set; }
    internal Action<WinGetProcessIdentity[]>? PersistDelegates { get; set; }
    internal WinGetMsixUpgrade? MsixUpgrade { get; set; }
    internal WinGetMsiUpgrade? MsiUpgrade { get; set; }

    /// <summary>
    /// Nota de degradação do preflight (ex.: manifesto indisponível na leitura) para o Registro
    /// da operação — o upgrade segue no modo padrão do WinGet, que valida o manifesto na origem.
    /// </summary>
    internal string? PreflightNote { get; set; }
    internal Func<WinGetProcessIdentity, bool>? IsPostInstallApp { get; set; }
    internal Func<IReadOnlyList<WinGetProcessIdentity>, CancellationToken, Task<bool>>? CheckPostInstallSurvivorsAsync { get; set; }
    internal TimeSpan PostInstallCheckDelay { get; set; } = TimeSpan.FromMilliseconds(1500);
    // How long a known delegate or MSI transaction may keep working after WinGet exits before the attempt is
    // reported as "installer still active". Zero disables the wait.
    internal TimeSpan DelegateSettleWindow { get; set; } = TimeSpan.FromMinutes(2);
    internal string? IdentityPersistenceError { get; private set; }
    internal bool IdentityPersisted { get; private set; }
    private readonly HashSet<WinGetProcessIdentity> _delegates = [];
    private readonly HashSet<WinGetProcessIdentity> _confirmedPostInstallApps = [];
    private bool _delegatesDirty;

    internal void MarkConfirmedPostInstallApps(IEnumerable<WinGetProcessIdentity> processes) =>
        _confirmedPostInstallApps.UnionWith(processes);

    internal IReadOnlyList<WinGetProcessIdentity> ReadActiveDelegates() =>
        _delegates.Where(identity => WinGetNative.OriginalProcessMayStillBeActive(identity, out _)).ToArray();

    internal void CaptureRoot(Process process) => CaptureRoot(process.SafeHandle, process.Id);

    internal void CaptureRoot(SafeProcessHandle handle, int pid)
    {
        // Reset proof for each launch under a multi-step reservation.
        IdentityPersisted = false;
        RootIdentity = null;
        try { RootIdentity = WinGetNative.CaptureIdentity(handle, (uint)pid); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        { IdentityPersistenceError = ex.Message; }
    }

    internal void TrackJobMembers(IReadOnlyList<WinGetProcessIdentity> members)
    {
        var root = RootIdentity;
        foreach (var member in members)
        {
            if (member != root && _delegates.Add(member))
                _delegatesDirty = true;
        }
    }

    // Recheck after inventory/history I/O, while the receipt and batch lease are still owned.
    internal bool HasActivityAtRelease() => ObserveDelegates() || WinGetNative.WindowsInstallerBusy();

    internal bool ObserveDelegates()
    {
        if (RootIdentity is not { } root) return false;
        var added = _delegatesDirty;
        _delegatesDirty = false;
        foreach (var identity in WinGetNative.FindDescendants(root, _delegates))
            added |= _delegates.Add(identity);
        if (added) Persist(() => PersistDelegates?.Invoke([.. _delegates]));
        var active = _delegates.Where(identity => WinGetNative.OriginalProcessMayStillBeActive(identity, out _)).ToArray();
        if (active.Length == 0) return false;
        if (_confirmedPostInstallApps.Count > 0 &&
            active.All(identity => _confirmedPostInstallApps.Contains(identity) || WinGetNative.IsSystemConsoleHost(identity)))
            return false;
        if (IsPostInstallApp is null) return true;
        return !OnlyPostInstallAppAndConsoleHosts(active);
    }

    internal bool OnlyPostInstallAppAndConsoleHosts(IReadOnlyList<WinGetProcessIdentity> active) =>
        OnlyPostInstallAppAndConsoleHosts(active, IsPostInstallApp);

    internal static bool OnlyPostInstallAppAndConsoleHosts(IReadOnlyList<WinGetProcessIdentity> active,
        Func<WinGetProcessIdentity, bool>? isApp)
    {
        if (isApp is null) return false;
        var foundApp = false;
        foreach (var identity in active)
        {
            if (isApp(identity)) foundApp = true;
            else if (!WinGetNative.IsSystemConsoleHost(identity)) return false;
        }
        return foundApp;
    }

    internal bool RememberJobMembers(IReadOnlyList<WinGetProcessIdentity> members)
    {
        _delegates.UnionWith(members);
        Persist(() => PersistDelegates?.Invoke([.. _delegates]));
        return IdentityPersisted && IdentityPersistenceError is null && PersistDelegates is not null;
    }

    internal WinGetProcessIdentity? RootIdentity
    {
        get => Volatile.Read(ref _rootIdentity);
        set
        {
            Volatile.Write(ref _rootIdentity, value);
            if (value is null) return;
            Persist(() =>
            {
                PersistRoot?.Invoke(value);
                IdentityPersisted = PersistRoot is not null;
            });
        }
    }

    private void Persist(Action write)
    {
        try { write(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { IdentityPersistenceError = ex.Message; }
    }

    internal WinGetControlState State
    {
        get => (WinGetControlState)Volatile.Read(ref _state);
        set => Volatile.Write(ref _state, (int)value);
    }

    internal bool RequestForce() => State == WinGetControlState.NeedsDecision &&
        Interlocked.CompareExchange(ref _force, 1, 0) == 0;

    internal bool RequestDetach() => State == WinGetControlState.NeedsDecision &&
        Interlocked.CompareExchange(ref _detach, 1, 0) == 0;

    internal bool TakeForceRequest() => Interlocked.Exchange(ref _force, 0) != 0;
    internal bool DetachRequested => Volatile.Read(ref _detach) != 0;
    internal void RequestBatchStop() => Volatile.Write(ref _batchStop, 1);
    internal bool BatchStopRequested => Volatile.Read(ref _batchStop) != 0;
    internal volatile bool ObserverDisconnected;
}

internal sealed record WinGetProcessIdentity(uint Pid, long Created);
