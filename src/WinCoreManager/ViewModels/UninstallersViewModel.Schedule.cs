using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.ViewModels;

internal enum ScheduledUninstallState { WaitingForUpdates, Verifying, WaitingForResources }

/// <summary>
/// S1: one uninstall the person confirmed while the update queue held the package reservation. It lives only in
/// memory, never runs beside an update and starts through the normal uninstall path after a full revalidation.
/// </summary>
public partial class UninstallersViewModel
{
    private sealed record ScheduledUninstall(UninstallerItemRow Row, InstalledProgram Program, UninstallPlan Plan,
        UninstallConfirmationRequest Request, bool Machine);

    private ScheduledUninstall? _scheduled;
    private bool _revalidatingSchedule;

    internal Func<bool>? UpdateQueueHoldsPackages { get; set; }
    internal Func<bool>? ShutdownPending { get; set; }
    internal ScheduledUninstallState? ScheduleState { get; private set; }
    /// <summary>The revalidation and start of the last scheduled uninstall, for tests and shutdown.</summary>
    internal Task ScheduledStart { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    private string _scheduleNotice = string.Empty;

    public bool HasScheduledUninstall => _scheduled is not null;
    internal string? ScheduledUninstallName => _scheduled is null ? null : UninstallConfirmationRequest.DisplayName(_scheduled.Program);

    public string? ScheduledUninstallText => _scheduled is null ? null : LocalizationService.Source(ScheduleState switch
    {
        ScheduledUninstallState.Verifying => "Message.Uninstaller.ScheduledVerifying",
        ScheduledUninstallState.WaitingForResources => "Message.Uninstaller.ScheduledWaitingResources",
        _ => "Message.Uninstaller.ScheduledWaitingUpdates",
    }, ScheduledUninstallName);

    /// <summary>The action appears only while the update queue is what blocks a normal uninstall.</summary>
    public bool ShowScheduleUninstall => _scheduled is null && UpdateQueueHoldsPackages?.Invoke() == true;

    public string? ScheduleDisabledReason
    {
        get
        {
            if (_scheduled is not null) return LocalizationService.Source("Message.Uninstaller.ScheduleExists");
            if (ShutdownPending?.Invoke() == true || UpdateQueueHoldsPackages?.Invoke() != true)
                return LocalizationService.Source("Message.Uninstaller.ScheduleUnavailable");
            if (DisabledReason(ignoreUpdateQueue: true) is { } reason) return reason;
            if (SelectedCount != 1) return LocalizationService.Source("Message.Uninstaller.ScheduleOneApp");
            return HasReliableIdentity(Catalog.Single(IsMarked).Program) ? null
                : LocalizationService.Source("Message.Uninstaller.ScheduleIdentity");
        }
    }

    private bool CanScheduleUninstall() => ScheduleDisabledReason is null;

    [RelayCommand(CanExecute = nameof(CanScheduleUninstall))]
    private async Task ScheduleUninstallAfterUpdatesAsync()
    {
        if (!CanScheduleUninstall()) return;
        var row = Catalog.Single(IsMarked);
        var plan = _planner.CreatePlan(row.Program, silentPreferred: false);
        var unavailable = await _batch.CheckConsentPlansAsync([plan]).ConfigureAwait(true);
        if (unavailable.Count > 0)
        {
            AppendLog($"{row.Program.Name}: {unavailable[0].Reason}");
            row.MarkUnavailable(unavailable[0].Reason);
            return;
        }

        var name = UninstallConfirmationRequest.DisplayName(row.Program);
        var machine = MachineUninstallPolicy.IsMachine(row.Program);
        var warnings = plan.Warnings.ToList();
        if (machine) warnings.Add(LocalizationService.Source("Message.Uninstaller.UacWarning"));
        var request = new UninstallConfirmationRequest
        {
            Title = LocalizationService.Source("Message.Uninstaller.ScheduleQuestion", name),
            Description = LocalizationService.Source("Message.Uninstaller.ScheduleNotice"),
            Effects = LocalizationService.Source("Uninstaller.Confirm.OfficialEffects"),
            Warnings = warnings,
            ItemCount = 1,
            Programs = [row.Program],
            Plans = [plan],
            ConfirmButtonText = LocalizationService.Current["Uninstaller.ScheduleConfirm"],
        };
        // Selecting an app is never consent: only this confirmation is.
        if (ConfirmHandler is null || !await ConfirmHandler(request).ConfigureAwait(true))
        {
            AppendLog(LocalizationService.Source("Message.Uninstaller.ScheduleDeclined"));
            return;
        }
        // The queue may have ended, the selection changed or the app started closing while the dialog was open.
        if (!CanScheduleUninstall() || !ReferenceEquals(Catalog.SingleOrDefault(IsMarked), row))
        {
            ScheduleNotice = LocalizationService.Source("Message.Uninstaller.ScheduleNotRegistered");
            AppendLog(ScheduleNotice);
            return;
        }

        plan.ConsentGranted = true;
        _scheduled = new(row, row.Program, plan, request, machine);
        ScheduleState = ScheduledUninstallState.WaitingForUpdates;
        ScheduleNotice = string.Empty;
        AppendLog(LocalizationService.Source("Message.Uninstaller.ScheduleRegistered", name));
        NotifyScheduleState();
    }

    [RelayCommand(CanExecute = nameof(HasScheduledUninstall))]
    private void CancelScheduledUninstall() => Discard("Message.Uninstaller.ScheduleCancelled");

    internal void DiscardScheduledForShutdown() => Discard("Message.Uninstaller.ScheduleShutdown");

    /// <summary>Called once per finished update queue with its real outcome; no polling.</summary>
    internal void OnUpdateQueueFinished(UpdateQueueOutcome outcome)
    {
        if (_scheduled is not { } scheduled) return;
        if (outcome != UpdateQueueOutcome.Completed)
        {
            Discard(outcome switch
            {
                UpdateQueueOutcome.Stopped => "Message.Uninstaller.ScheduleQueueStopped",
                UpdateQueueOutcome.Failed => "Message.Uninstaller.ScheduleQueueFailed",
                _ => "Message.Uninstaller.ScheduleQueueUncertain",
            });
            return;
        }
        ScheduledStart = RevalidateAndStartAsync(scheduled);
    }

    private async Task RevalidateAndStartAsync(ScheduledUninstall scheduled)
    {
        ScheduleState = ScheduledUninstallState.Verifying;
        NotifyScheduleState();
        _revalidatingSchedule = true;
        try { await ScanAsync().ConfigureAwait(true); }
        finally { _revalidatingSchedule = false; }
        if (!ReferenceEquals(_scheduled, scheduled)) return; // Cancelled or discarded by shutdown meanwhile.
        if (ScanFailed)
        {
            Discard("Message.Uninstaller.ScheduleInventory");
            return;
        }

        // Identity comes from registry key, MSI ProductCode, bundle and AppX package, never from the visible name.
        var matches = Rows.Where(row => SameScheduledIdentity(row.Program, scheduled.Program)).ToList();
        if (matches.Count == 0)
        {
            Discard("Message.Uninstaller.ScheduleMissing");
            return;
        }
        var current = matches[0];
        var plan = _planner.CreatePlan(current.Program, silentPreferred: false);
        if (matches.Count > 1 || !SameScheduledState(current.Program, scheduled.Program) ||
            MachineUninstallPolicy.IsMachine(current.Program) != scheduled.Machine ||
            current.Classification.Policy == RemovalPolicy.Blocked || GetUnavailableReason(plan) is not null ||
            plan.Method != scheduled.Plan.Method || plan.ExecutablePath != scheduled.Plan.ExecutablePath ||
            plan.Arguments != scheduled.Plan.Arguments)
        {
            Discard("Message.Uninstaller.ScheduleChanged");
            return;
        }
        var unavailable = await _batch.CheckConsentPlansAsync([plan]).ConfigureAwait(true);
        if (!ReferenceEquals(_scheduled, scheduled)) return;
        if (unavailable.Count > 0)
        {
            Discard("Message.Uninstaller.ScheduleChanged");
            return;
        }

        plan.ConsentGranted = true;
        _revalidatingSchedule = true;
        try { current.IsSelected = true; } // The selection keeps pointing at the scheduled app, never another one.
        finally { _revalidatingSchedule = false; }
        _scheduled = scheduled with { Row = current, Program = current.Program, Plan = plan };
        ScheduleState = ScheduledUninstallState.WaitingForResources;
        TryStartScheduled();
    }

    /// <summary>Synchronous on the UI thread: the last checks, the reservation and the start cannot interleave with a close.</summary>
    private void TryStartScheduled(bool revalidate = false)
    {
        if (_scheduled is not { } scheduled || ScheduleState != ScheduledUninstallState.WaitingForResources) return;
        if (ShutdownPending?.Invoke() == true)
        {
            Discard("Message.Uninstaller.ScheduleShutdown");
            return;
        }
        if (PendingRecoveryNotice is not null || ScanFailed)
        {
            Discard("Message.Uninstaller.ScheduleQueueUncertain");
            return;
        }
        // Work WinCore can see ending (another uninstall, a repair, an install) is waited for; it notifies on release.
        if (IsScanning || IsUninstalling || MaintenanceRunning || ApplicationBusy || PackageChangesBlocked?.Invoke() == true ||
            PackageActivityReason?.Invoke() is not null)
        {
            NotifyScheduleState();
            return;
        }
        // An external Windows Installer transaction sends no notification: do not wait for it blindly.
        if (WinGetNative.WindowsInstallerBusy())
        {
            Discard("Message.Uninstaller.ScheduleInstallerBusy");
            return;
        }

        if (revalidate)
        {
            // The previous holder may have changed the scheduled app while we waited.
            ScheduledStart = RevalidateAndStartAsync(scheduled);
            return;
        }

        ScheduleState = ScheduledUninstallState.Verifying; // Re-entrant notifications must not retry meanwhile.
        PackageChangeReservation? reservation = null;
        var reserve = ReserveFor([scheduled.Plan], scheduled.Request.Title, TryReservePackageChange);
        if (reserve is not null && !reserve(PackageChangeKind.Uninstall, scheduled.Row.Program.Name, out reservation))
        {
            ScheduleState = ScheduledUninstallState.WaitingForResources;
            NotifyScheduleState();
            return;
        }

        _scheduled = null;
        ScheduleState = null;
        AppendLog(LocalizationService.Source("Message.Uninstaller.ScheduleStarting", UninstallConfirmationRequest.DisplayName(scheduled.Program)));
        NotifyScheduleState();
        ScheduledStart = ExecuteReservedAsync([scheduled.Row], [scheduled.Plan], scheduled.Request, reservation,
            notifyCompletion: false);
    }

    private void CheckScheduledSelection()
    {
        if (_scheduled is { } scheduled && !_revalidatingSchedule &&
            ScheduleState is ScheduledUninstallState.WaitingForUpdates or ScheduledUninstallState.WaitingForResources &&
            (SelectedCount != 1 || !ReferenceEquals(Catalog.SingleOrDefault(IsMarked), scheduled.Row)))
            Discard("Message.Uninstaller.ScheduleSelectionChanged");
        NotifyScheduleState();
    }

    private void Discard(string reasonKey)
    {
        if (_scheduled is not { } scheduled) return;
        _scheduled = null;
        ScheduleState = null;
        ScheduleNotice = LocalizationService.Source(reasonKey, UninstallConfirmationRequest.DisplayName(scheduled.Program));
        AppendLog(ScheduleNotice);
        NotifyScheduleState();
    }

    private void NotifyScheduleState()
    {
        OnPropertyChanged(nameof(HasScheduledUninstall));
        OnPropertyChanged(nameof(ScheduledUninstallText));
        OnPropertyChanged(nameof(ShowScheduleUninstall));
        OnPropertyChanged(nameof(ScheduleDisabledReason));
        ScheduleUninstallAfterUpdatesCommand.NotifyCanExecuteChanged();
        CancelScheduledUninstallCommand.NotifyCanExecuteChanged();
    }

    // A waiting request retries only when a state it depends on really changes; never on a timer.
    private void RetryScheduled()
    {
        NotifyScheduleState();
        if (ScheduleState == ScheduledUninstallState.WaitingForResources && _scheduled is not null)
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() => TryStartScheduled(revalidate: true));
    }

    partial void OnIsScanningChanged(bool value)
    {
        _activity.Sync(IsRunning);
        RetryScheduled();
    }

    partial void OnIsUninstallingChanged(bool value)
    {
        _activity.Sync(IsRunning);
        RetryScheduled();
    }

    partial void OnIsAnalyzingPostUninstallChanged(bool value) => _activity.Sync(IsRunning);
    partial void OnMaintenanceRunningChanged(bool value) => RetryScheduled();
    partial void OnApplicationBusyChanged(bool value) => RetryScheduled();

    internal static bool HasReliableIdentity(InstalledProgram program) =>
        program.RegistryPath.Length > 0 || program.MsiProductCode != Guid.Empty || !string.IsNullOrEmpty(program.OptionalPackageFullName);

    private static bool SameScheduledIdentity(InstalledProgram first, InstalledProgram second) =>
        HasReliableIdentity(first) && first.Kind == second.Kind && first.Is64Bit == second.Is64Bit &&
        string.Equals(first.RegistryPath, second.RegistryPath, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(first.RegistryKeyName, second.RegistryKeyName, StringComparison.OrdinalIgnoreCase) &&
        first.MsiProductCode == second.MsiProductCode && first.BundleProviderKey == second.BundleProviderKey &&
        string.Equals(first.OptionalPackageFullName, second.OptionalPackageFullName, StringComparison.OrdinalIgnoreCase);

    private static bool SameScheduledState(InstalledProgram first, InstalledProgram second) =>
        string.Equals(first.DisplayVersion, second.DisplayVersion, StringComparison.Ordinal) &&
        string.Equals(first.UninstallString, second.UninstallString, StringComparison.Ordinal) &&
        string.Equals(first.QuietUninstallString, second.QuietUninstallString, StringComparison.Ordinal) &&
        string.Equals(first.InstallLocation, second.InstallLocation, StringComparison.OrdinalIgnoreCase);
}
