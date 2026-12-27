using System.Text.Json.Serialization;
using WinCoreManager.Models;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Services.FixMyPc;

/// <summary>How a step ended. NotRun is a step that never started, and Reason says why.</summary>
internal enum FixStepState { Verified, Unverified, Partial, Failed, Cancelled, RestartRequired, ProblemPersists, NotRun }

internal enum FixReason
{
    None, NotConfirmed, PlanChanged, AlreadyUsed, Busy, PackageChange, DependencyFailed, DiskAtRisk, DiskUnknown, MaintenanceOnly, ScopeChanged, Protected,
    PermissionRefused, AccessDenied, Stopped, ItemsLeft, ToolFailed, Inconclusive, ProblemFound,
}

internal enum FixStepPhase { Checking, AwaitingPermission, Running, Finished }

/// <param name="Fraction">From 0 to 1, only when the service counts its items.</param>
internal sealed record FixRunProgress(int Index, int Total, FixPlanStep Step, FixStepPhase Phase, double? Fraction = null);

/// <param name="Check">The interpreted answer of a maintenance tool.</param>
/// <param name="Detail">Message of the service, for the screen. It may name files, so it never goes to a report.</param>
internal sealed record FixStepResult(FixPlanStep Step, FixStepState State, FixReason Reason, IReadOnlyList<DiagnosticEvidence> Before,
    IReadOnlyList<DiagnosticEvidence> After, TimeSpan Took, MaintenanceDiagnostic? Check = null, [property: JsonIgnore] string? Detail = null)
{
    internal bool Succeeded => State is FixStepState.Verified or FixStepState.Unverified;
    internal bool CanUndo => Step.Action.Undo == FixUndo.Automatic && Succeeded;
}

/// <summary>The consolidated answer of one plan. After is the analysis with what changed, without reading the computer again.</summary>
internal sealed record FixRun(Guid PlanId, DateTimeOffset StartedAt, DateTimeOffset FinishedAt, IReadOnlyList<FixStepResult> Results, [property: JsonIgnore] FixAnalysis After);

/// <summary>
/// Runs a confirmed plan, one step at a time, through the services that already own each operation. It has no command of its own: a step is an
/// entry of FixActions plus a target that the analysis found. The locks are the ones of the existing pages, so it must run on their thread.
/// </summary>
internal sealed class FixMyPcExecutor(MaintenanceService maintenance, CleanupService cleanup, IStartupInventory inventory, IStartupChanges startup,
    TweakService tweaks, TimeProvider? time = null)
{
    private readonly TimeProvider _clock = time ?? TimeProvider.System;
    private readonly HashSet<Guid> _used = [];

    /// <summary>Whether another page is already doing something that this action would disturb.</summary>
    internal Func<FixAction, bool> Busy { get; set; } = _ => false;
    internal TryReserveOperation? TryReservePackageChange { get; set; }
    internal WindowsServicingGate? ServicingGate { get; set; }

    /// <param name="stop">Ends after what is safe to end. A repair that already started goes on.</param>
    /// <param name="interrupt">Also stops a repair in the middle. Only after the person accepts that it may stay half done.</param>
    internal async Task<FixRun> RunAsync(FixAnalysis analysis, FixPlan plan, FixConfirmation? confirmation, IProgress<FixRunProgress>? progress,
        CancellationToken stop, CancellationToken interrupt = default)
    {
        var started = _clock.GetLocalNow();
        var refusal = confirmation is null ? FixReason.NotConfirmed
            : plan.AnalysisId != analysis.Id || confirmation.PlanId != plan.Id || confirmation.Fingerprint != plan.Fingerprint() ? FixReason.PlanChanged
            : !_used.Add(plan.Id) ? FixReason.AlreadyUsed : FixReason.None;
        var results = new List<FixStepResult>();
        for (var index = 0; index < plan.Steps.Count; index++)
        {
            var step = plan.Steps[index];
            var since = _clock.GetTimestamp();
            void Report(FixStepPhase phase, double? fraction = null) => progress?.Report(new(index, plan.Steps.Count, step, phase, fraction));
            Report(FixStepPhase.Checking);
            FixStepResult result;
            try
            {
                var reason = refusal != FixReason.None ? refusal : stop.IsCancellationRequested ? FixReason.Stopped
                    : step.After.Any(earlier => earlier >= results.Count || !results[earlier].Succeeded) ? FixReason.DependencyFailed
                    : FixMyPcRules.HoldOf(analysis.Facts, step.Action.Id) is var hold and not FixReason.None ? hold
                    : Busy(step.Action) ? FixReason.Busy : FixReason.None;
                result = reason != FixReason.None ? NotRun(step, reason) : step.Action.Service switch
                {
                    FixService.Maintenance => await MaintainAsync(step, Report, stop, interrupt),
                    FixService.Cleanup => await CleanAsync(analysis.Facts, step, Report, stop),
                    FixService.Startup => await DisableAsync(analysis.Facts, step, Report, stop),
                    _ => await TweakAsync(analysis.Facts, step, Report),
                };
            }
            catch (OperationCanceledException) { result = NotRun(step, FixReason.Stopped) with { State = FixStepState.Cancelled }; }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // The service may have changed something before it failed, so this is never told as "nothing happened".
                DiagnosticTrace.Operation("fixmypc.run." + step.Action.Id, error, "step failed");
                result = NotRun(step, FixReason.ToolFailed) with { State = FixStepState.Failed };
            }
            results.Add(result with { Took = _clock.GetElapsedTime(since) });
            Report(FixStepPhase.Finished);
        }
        return new(plan.Id, started, _clock.GetLocalNow(), results, Conclude(analysis, results));
    }

    /// <summary>Puts one change back through the backup of the service that made it.</summary>
    internal async Task<FixStepResult> UndoAsync(FixStepResult done, CancellationToken token)
    {
        if (!done.CanUndo) return NotRun(done.Step, FixReason.Protected);
        if (Busy(done.Step.Action)) return NotRun(done.Step, FixReason.Busy);
        try { return await PutBackAsync(done, token); }
        catch (OperationCanceledException) { return NotRun(done.Step, FixReason.Stopped) with { State = FixStepState.Cancelled }; }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("fixmypc.undo." + done.Step.Action.Id, error, "undo failed");
            return NotRun(done.Step, FixReason.ToolFailed) with { State = FixStepState.Failed };
        }
    }

    private async Task<FixStepResult> PutBackAsync(FixStepResult done, CancellationToken token)
    {
        if (done.Step.Action.Service == FixService.Startup)
        {
            var entry = (await inventory.LoadAsync(token)).Entries.FirstOrDefault(entry => "startup/" + entry.Id == done.Step.Target);
            return entry is null ? NotRun(done.Step, FixReason.ScopeChanged) : Changed(done.Step, await startup.SetEnabledAsync(entry, true, token), enabled: true);
        }
        var (change, _) = await tweaks.ReadUndoAsync(token);
        // The record keeps only the last change of any page: it has to be the one made here.
        if (change is not { Address.Setting: TweakSetting.FileExtensions, Before.Number: 0, After.Number: 1 }) return NotRun(done.Step, FixReason.ScopeChanged);
        var result = await tweaks.UndoAsync(change, confirmed: true);
        return new(done.Step, result.Success ? FixStepState.Verified : FixStepState.Failed, result.Success ? FixReason.None : FixReason.ToolFailed,
            [Seen("Enabled", true)], result.Success ? [Seen("Enabled", false)] : [], default, Detail: result.Message);
    }

    private async Task<FixStepResult> MaintainAsync(FixPlanStep step, Action<FixStepPhase, double?> report, CancellationToken stop, CancellationToken interrupt)
    {
        var tool = step.Action.Definition!;
        // Same order as the Maintenance page. The servicing gate keeps no receipt, so a refusal of the second lock leaves nothing behind.
        IDisposable? servicing = null;
        if (tool.UsesServicingStack && ServicingGate is { } gate && !gate.TryEnter(tool.DisplayName, out servicing)) return NotRun(step, FixReason.Busy);
        using var servicingLease = servicing;
        PackageChangeReservation? reservation = null;
        if (tool.SharesPackageChangeResources && TryReservePackageChange is { } reserve && !reserve(PackageChangeKind.Maintenance, tool.Key, out reservation))
            return NotRun(step, FixReason.PackageChange);
        using var packageLease = reservation;

        var token = step.Action.Cancel switch { FixCancel.Anytime => stop, FixCancel.Interrupting => interrupt, _ => CancellationToken.None };
        var drive = step.Action.Id == FixActions.ScanVolume ? step.Target["volume/".Length..].TrimEnd(':') : null;
        var outcome = await maintenance.RunAsync(tool, drive, null, token, reservation,
            onAwaitingAuthorization: _ => report(FixStepPhase.AwaitingPermission, null),
            onStarted: _ => report(FixStepPhase.Running, null));
        if (outcome.ExitObserved && reservation is not null) await reservation.CompleteAsync();
        var check = MaintenanceInterpreter.Interpret(outcome);
        var (state, reason) = Judge(step.Action, check);
        // Nobody asked to stop and the tool never started: the person said no to Windows.
        if (outcome.Process is { Cancelled: true, StartFailed: true } && !token.IsCancellationRequested) reason = FixReason.PermissionRefused;
        return new(step, state, reason, [], [], default, check, outcome.Message);
    }

    /// <summary>A check that finds a problem did its job. A repair is only Verified when the tool says there was nothing wrong.</summary>
    internal static (FixStepState State, FixReason Reason) Judge(FixAction action, MaintenanceDiagnostic check)
    {
        var (state, reason) = check.Finding switch
        {
            MaintenanceFinding.SfcClean or MaintenanceFinding.DismClean or MaintenanceFinding.DiskClean or MaintenanceFinding.WmiRepositoryConsistent => (FixStepState.Verified, FixReason.None),
            MaintenanceFinding.SfcViolations or MaintenanceFinding.DismRepairable or MaintenanceFinding.DismNotRepairable or MaintenanceFinding.WmiRepositoryInconsistent
                or MaintenanceFinding.DiskProblems => (action.Repairs ? FixStepState.ProblemPersists : FixStepState.Verified, FixReason.ProblemFound),
            MaintenanceFinding.SfcRepaired or MaintenanceFinding.DismRestored or MaintenanceFinding.DiskRepaired or MaintenanceFinding.DnsFlushed => (FixStepState.Unverified, FixReason.None),
            MaintenanceFinding.SfcPartial or MaintenanceFinding.DismPartial => (FixStepState.Partial, FixReason.ProblemFound),
            MaintenanceFinding.SfcUnrepaired or MaintenanceFinding.DismRepairPending or MaintenanceFinding.DiskOfflineRepair => (FixStepState.ProblemPersists, FixReason.ProblemFound),
            MaintenanceFinding.Cancelled => (FixStepState.Cancelled, FixReason.Stopped),
            MaintenanceFinding.AccessDenied => (FixStepState.Failed, FixReason.AccessDenied),
            MaintenanceFinding.Inconclusive or MaintenanceFinding.Interrupted => (FixStepState.Partial, FixReason.Inconclusive),
            _ => (FixStepState.Failed, FixReason.ToolFailed),
        };
        return check.RestartRequired && state is (FixStepState.Verified or FixStepState.Unverified) ? (FixStepState.RestartRequired, reason) : (state, reason);
    }

    private async Task<FixStepResult> CleanAsync(FixFacts facts, FixPlanStep step, Action<FixStepPhase, double?> report, CancellationToken stop)
    {
        // The same scan the person reviewed. The service checks each file against it and leaves alone what changed or appeared since.
        if (facts.Cleanup is not { } snapshot || snapshot.Categories.FirstOrDefault(category => "cleanup/" + category.Id == step.Target) is not { FileScan: { } scan } category ||
            !FixMyPcRules.CleanupCategories.Contains(category.Id)) return NotRun(step, FixReason.ScopeChanged);
        report(FixStepPhase.Running, null);
        var progress = new Progress<CleanupProgress>(value => report(FixStepPhase.Running, value.Total > 0 ? (double)value.Completed / value.Total : null));
        var done = await cleanup.CleanFilesAsync(snapshot, [category], confirmed: true, stop, progress);
        if (done.FileResult is not { } files) return NotRun(step, FixReason.ScopeChanged) with { Detail = done.Message };
        var left = files.Skipped + files.Failed + files.Remaining;
        var state = files.Cancelled ? files.Removed + files.RemovedFolders > 0 ? FixStepState.Partial : FixStepState.Cancelled
            : left == 0 ? FixStepState.Verified : files.Removed + files.RemovedFolders > 0 ? FixStepState.Partial : FixStepState.Failed;
        return new(step, state, files.Cancelled ? FixReason.Stopped : left > 0 ? FixReason.ItemsLeft : FixReason.None, step.Scope,
            [Seen("Items", (ulong)left), Seen("Recovered", (ulong)Math.Max(0, files.Recovered), "B")], default, Detail: done.Message);
    }

    private async Task<FixStepResult> DisableAsync(FixFacts facts, FixPlanStep step, Action<FixStepPhase, double?> report, CancellationToken stop)
    {
        if (facts.Startup.FirstOrDefault(entry => "startup/" + entry.Id == step.Target) is not { } entry) return NotRun(step, FixReason.ScopeChanged);
        report(entry.RequiresElevation && !Environment.IsPrivilegedProcess ? FixStepPhase.AwaitingPermission : FixStepPhase.Running, null);
        return Changed(step, await startup.SetEnabledAsync(entry, false, stop), enabled: false);
    }

    private FixStepResult Changed(FixPlanStep step, StartupChangeResult change, bool enabled)
    {
        var (state, reason) = change.Status switch
        {
            StartupChangeStatus.Applied => (FixStepState.Verified, FixReason.None),
            StartupChangeStatus.Unchanged => (FixStepState.NotRun, FixReason.ScopeChanged),
            StartupChangeStatus.Unconfirmed => (FixStepState.Unverified, FixReason.Inconclusive),
            StartupChangeStatus.Conflict => (FixStepState.NotRun, FixReason.ScopeChanged),
            StartupChangeStatus.Protected => (FixStepState.NotRun, FixReason.Protected),
            StartupChangeStatus.Cancelled => (FixStepState.Cancelled, FixReason.Stopped),
            StartupChangeStatus.AccessDenied => (FixStepState.Failed, FixReason.AccessDenied),
            _ => (FixStepState.Failed, FixReason.ToolFailed),
        };
        return new(step, state, reason, [Seen("Enabled", !enabled)], state == FixStepState.Verified ? [Seen("Enabled", enabled)] : [], default, Detail: change.Message);
    }

    private async Task<FixStepResult> TweakAsync(FixFacts facts, FixPlanStep step, Action<FixStepPhase, double?> report)
    {
        if (step.Action.Id != FixActions.ShowExtensions || facts.FileExtensions is not { } reading) return NotRun(step, FixReason.ScopeChanged);
        report(FixStepPhase.Running, null);
        var result = await tweaks.ApplyAsync(reading, new(1), confirmed: true);
        // Read again: the service answers in words, and the setting itself is what tells how it ended.
        var now = (await tweaks.ReadFolderOptionsAsync(CancellationToken.None)).FirstOrDefault(item => item.Address == reading.Address)?.Current?.Number;
        var (state, reason) = (result.Success, now) switch
        {
            (true, 1) => (FixStepState.Verified, FixReason.None),
            (true, _) => (FixStepState.Unverified, FixReason.Inconclusive),
            (false, 1) => (FixStepState.NotRun, FixReason.ScopeChanged), // Someone else already did it.
            _ => (FixStepState.Failed, FixReason.ToolFailed),
        };
        return new(step, state, reason, [Seen("Enabled", false)], now is { } value ? [Seen("Enabled", value == 1)] : [], default, Detail: result.Message);
    }

    private static readonly string[][] SamePart = [[FixActions.CheckImage, FixActions.ScanImage, FixActions.RepairImage], [FixActions.VerifyFiles, FixActions.RepairFiles]];

    /// <summary>A tool that stopped or failed knows nothing new, so what was known before it stays.</summary>
    private static bool Tells(MaintenanceFinding finding) => finding is not (MaintenanceFinding.Cancelled or MaintenanceFinding.AccessDenied or MaintenanceFinding.StartFailed
        or MaintenanceFinding.Interrupted or MaintenanceFinding.Inconclusive or MaintenanceFinding.SfcOperationFailed or MaintenanceFinding.DismInvalidArguments
        or MaintenanceFinding.WmiCheckFailed or MaintenanceFinding.DnsFailed);

    /// <summary>What is still worth telling after the run: finished work leaves the list and the answers of the tools enter the rules.</summary>
    private static FixAnalysis Conclude(FixAnalysis before, IReadOnlyList<FixStepResult> results)
    {
        var facts = before.Facts;
        var checks = facts.Checks.ToDictionary();
        foreach (var result in results.Where(result => result.State != FixStepState.NotRun))
        {
            if (result.Check is { } check && Tells(check.Finding))
            {
                // The last clear answer about the same part of Windows replaces the older ones.
                foreach (var older in SamePart.FirstOrDefault(part => part.Contains(result.Step.Action.Id)) ?? []) checks.Remove((older, result.Step.Target));
                checks[(result.Step.Action.Id, result.Step.Target)] = check;
            }
            // A touched category must be analyzed again before anyone can clean it again.
            if (result.Step.Action.Service == FixService.Cleanup && facts.Cleanup is { } snapshot)
                facts = facts with { Cleanup = snapshot with { Categories = [.. snapshot.Categories.Where(category => "cleanup/" + category.Id != result.Step.Target)] } };
            if (result.Step.Action.Service == FixService.Startup && result.Succeeded)
                facts = facts with { Startup = [.. facts.Startup.Where(entry => "startup/" + entry.Id != result.Step.Target)] };
            if (result.Step.Action.Id == FixActions.ShowExtensions && result.Succeeded) facts = facts with { FileExtensions = null };
        }
        return results.All(result => result.State == FixStepState.NotRun) ? before
            : FixMyPcAnalyzer.Conclude(facts with { Checks = checks }, before.Outcome, before.StartedAt);
    }

    private static FixStepResult NotRun(FixPlanStep step, FixReason reason) => new(step, FixStepState.NotRun, reason, step.Scope, [], default);
    private DiagnosticEvidence Seen(string key, object value, string unit = "") => new(key, value, unit, "FixMyPc", _clock.GetLocalNow());
}
