using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.ViewModels;

public partial class UninstallersViewModel
{
    internal WindowsAppsViewModel? WindowsApps { get; set; }
    internal bool CanManageOptionalApps => !IsBusy;
    internal bool CanStartWindowsAppRemoval => CanManageOptionalApps && !ApplicationBusy && !MaintenanceRunning
        && PackageChangesBlocked?.Invoke() != true
        && TryReservePackageChange is not null;

    internal async Task<UninstallBatchReport?> RemoveOptionalAppsAsync(IReadOnlyList<OptionalApp> apps,
        Func<UninstallConfirmationRequest, bool> confirm, Action<UninstallExecutionResult> progress,
        CancellationToken token,
        WindowsAppScope scope = WindowsAppScope.CurrentUser,
        IReadOnlyDictionary<string, string[]>? appxTargets = null, Action<InstalledProgram>? onItemStarted = null)
    {
        if (!CanStartWindowsAppRemoval || TryReservePackageChange is not { } reserve || apps.Count == 0 ||
            apps.Any(app => app.State != OptionalAppState.Available || app.Program is null))
            return null;

        var programs = apps.Select(app => app.Program!).ToArray();
        var plans = programs.Select(program => _planner.CreatePlan(program, silentPreferred: false)).ToArray();
        foreach (var plan in plans)
        {
            plan.OptionalWin32 = plan.Program.Kind != ProgramKind.StoreApp;
            if (plan.Method != UninstallMethod.CurrentUserAppx) continue;
            plan.AppxScope = scope;
            if (scope != WindowsAppScope.CurrentUser)
                plan.ApprovedAppxTargets = appxTargets?[plan.Program.Origin];
        }
        token.ThrowIfCancellationRequested();
        var blocked = await _batch.CheckConsentPlansAsync(plans);
        if (blocked.Count != 0)
        {
            progress(new UninstallExecutionResult { Program = blocked[0].Plan.Program, Outcome = UninstallOutcome.NotExecutable,
                Message = string.Join(" ", blocked.Select(item => $"{item.Plan.Program.Name} — {item.Reason}")) });
            return null;
        }

        var warnings = apps.Where(app => !app.Definition.CanSuggest).Select(app =>
            $"{app.Definition.DisplayName} · {app.Definition.Impact}").Concat(plans.SelectMany(plan => plan.Warnings)).ToList();
        if (programs.Any(MachineUninstallPolicy.IsMachine))
            warnings.Add(LocalizationService.Source("Message.Uninstaller.UacWarning"));
        if (plans.Any(plan => plan.Method == UninstallMethod.CurrentUserAppx && plan.AppxScope != WindowsAppScope.CurrentUser))
            warnings.Add(LocalizationService.Source("Uninstaller.Confirm.ElevationRequired"));
        var request = new UninstallConfirmationRequest
        {
            Title = UninstallConfirmationRequest.DescribeTitle(plans),
            Description = appxTargets is null ? LocalizationService.Source("Optional.Review")
                : LocalizationService.Source($"Functional.AppxConfirm.{scope}"),
            Effects = LocalizationService.Source("Optional.DataLoss"),
            Warnings = warnings,
            ItemCount = programs.Length,
            Programs = programs,
            Plans = plans,
        };
        token.ThrowIfCancellationRequested();
        if (!confirm(request))
            return null;

        foreach (var plan in plans)
            plan.ConsentGranted = true;

        token.ThrowIfCancellationRequested();
        reserve = ReserveFor(plans, request.Title, reserve)!;
        if (!CanStartWindowsAppRemoval || !reserve(PackageChangeKind.Uninstall, request.Title, out var lease) || lease is null)
        {
            progress(new UninstallExecutionResult { Program = programs[0], Outcome = UninstallOutcome.NotExecutable,
                Message = PendingRecoveryNotice ?? PackageActivityReason?.Invoke() ??
                    (MaintenanceRunning ? LocalizationService.Source("Message.PackageAction.Maintenance") : null) ??
                    ServicingBusyReason ?? ReservationUnavailableReason() });
            return null;
        }

        UninstallBatchReport report;
        IReadOnlyList<PostUninstallTarget> targets = [];
        var hasInterrupted = false;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        _uninstallCts = cancellation;
        var batchStarted = false;
        try
        {
            IsUninstalling = true;
            targets = await CaptureResidueTargetsAsync(programs, cancellation.Token);
            batchStarted = true;
            report = await _batch.RunAsync(programs, null, progress, cancellation.Token, programs.Length == 1, lease, plans,
                onItemStarted, residueSnapshots: SavedResidueSnapshots(targets));
            hasInterrupted = report.Results.Any(result => result.Outcome == UninstallOutcome.Interrupted);
            if (!hasInterrupted)
            {
                await lease.CompleteAsync();
                lease.Dispose();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested && !batchStarted)
        {
            await lease.CompleteAsync();
            throw;
        }
        finally
        {
            _uninstallCts = null;
            IsUninstalling = false;
            lease.Dispose();
        }

        await ScanAsync();
        await HandlePostUninstallFlowAsync(report, targets, hasInterrupted);
        return report;
    }
}
