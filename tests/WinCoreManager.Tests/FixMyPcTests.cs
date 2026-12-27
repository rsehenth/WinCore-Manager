using System.Globalization;
using System.IO;
using System.Text.Json;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.FixMyPc;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;
using static WinCoreManager.Services.FixMyPc.FixStepState;

namespace WinCoreManager.Tests;

public sealed class FixMyPcTests
{
    private const string Heavy = @"startup/C:\Users\SECRET-USER\heavy", Dumps = "cleanup/" + CleanupFiles.UserDumps;

    [Theory]
    [InlineData("healthy", "sources.coverage/Undetermined=Unavailable")]
    [InlineData("missing-information", "sources.coverage/NeedsElevation=Unavailable sources.coverage/Missing=Unavailable sources.coverage/Undetermined=Unavailable updates.winget/NotReady=Unavailable security.protection/Unknown=Unavailable")]
    [InlineData("failing-disk", "alert.disk-failing/Alert=Indication volume.state/Warning=Indication-volume.scan sources.coverage/Undetermined=Unavailable")]
    [InlineData("damaged-volume", "volume.state/Repair=ConfirmedProblem+volume.scan volume.state/Warning=Indication+volume.scan system.devices/Reported=Indication system.devices/NotWorking=Indication system.devices/NoDriver=Indication volume.space/LowSystem=Opportunity volume.space/Low=Opportunity volume.space/Low=Opportunity cleanup.files/NeedsSpace=Opportunity+cleanup.files volume.state/Scan=Prevention+volume.scan sources.coverage/Undetermined=Unavailable")]
    [InlineData("recurring-shutdowns", "system.fatal/Recurring=ConfirmedProblem volume.events/Recurring=Indication+volume.scan gpu.driver/Recurring=Indication disk.events/Recurring=Indication system.shutdown/Recurring=Indication system.corrected/Recurring=Indication windows.check/Suggested=Prevention+windows.scan-image+windows.verify-files sources.coverage/Undetermined=Unavailable")]
    [InlineData("leftover-files", "cleanup.files/Available=Optional+cleanup.files cleanup.recycle-bin/Large=Optional sources.coverage/Undetermined=Unavailable")]
    [InlineData("updates", "updates.failing/Repeated=Indication updates.available/Pending=Prevention updates.unknown/Version=Optional sources.coverage/Undetermined=Unavailable")]
    [InlineData("startup", "startup.missing/NoProgram=ConfirmedProblem+startup.disable startup.impact/High=Opportunity+startup.disable startup.duplicate/SameCommand=Opportunity sources.coverage/Undetermined=Unavailable")]
    [InlineData("busy-programs", "process.load/Cpu=Optional process.load/Memory=Optional sources.coverage/Undetermined=Unavailable")]
    [InlineData("no-network", "network.connection/Disconnected=Indication sources.coverage/Undetermined=Unavailable")]
    [InlineData("no-address", "network.connection/NoAddress=ConfirmedProblem sources.coverage/Undetermined=Unavailable")]
    [InlineData("dns-failing", "network.internet/DnsFailing=Indication+network.flush-dns sources.coverage/Undetermined=Unavailable")]
    [InlineData("ping-blocked", "sources.coverage/Undetermined=Unavailable")]
    [InlineData("protections-off", "security.protection/Uac=ConfirmedProblem security.protection/Defender=Indication security.protection/Firewall=Indication settings.restore/Disabled=Prevention security.protection/MemoryIntegrity=Prevention settings.extensions/Hidden=Prevention+settings.show-extensions privacy.sharing/Review=Optional programs.entries/MissingFolder=Optional sources.coverage/Undetermined=Unavailable")]
    [InlineData("damaged-windows", "windows.files/Damaged=ConfirmedProblem-windows.repair-image-windows.repair-files windows.image/Damaged=ConfirmedProblem windows.wmi/Damaged=ConfirmedProblem volume.scan/Problems=ConfirmedProblem sources.coverage/Undetermined=Unavailable")]
    public void Each_computer_gets_only_the_recommendations_its_evidence_supports(string scenario, string expected)
    {
        var analysis = Conclude(FixMyPcScenarios.All[scenario]());
        Assert.Equal(expected, string.Join(' ', analysis.Recommendations.Select(item => $"{item.RuleId}/{item.Answer.Name}={item.Answer.Level}{string.Concat(item.Offers.Select(offer => "+" + offer.ActionId).Concat(item.Held.Select(held => "-" + held.Offer.ActionId)))}")));
        // An optional suggestion is never dressed up as a problem, and an action is offered once for each target.
        Assert.All(analysis.Recommendations.Where(item => item.Answer.Level is FixLevel.Optional or FixLevel.Unavailable), item => Assert.Equal(DiagnosticSeverity.None, item.Answer.Severity));
        Assert.Equal(analysis.Offers.Count(), analysis.Offers.DistinctBy(offer => (offer.ActionId, offer.Target)).Count());
    }

    [Fact]
    public void The_catalogs_only_name_things_that_exist()
    {
        var hardware = DiagnosticRules.All.SelectMany(rule => rule.Verdicts.Select(verdict => $"{rule.Id}/{verdict.Name}")).ToHashSet();
        Assert.All(FixMyPcRules.HardwareLinks, link => { Assert.Contains(link.Key, hardware); Assert.EndsWith("/" + link.Value.Name, link.Key); });
        Assert.All(FixMyPcRules.All.SelectMany(rule => rule.Answers).Concat(FixMyPcRules.HardwareLinks.Values).SelectMany(answer => answer.Actions), id => Assert.NotNull(FixActions.Find(id)));
        Assert.Equal(FixActions.All.Count, FixActions.All.DistinctBy(action => action.Id).Count());
        // A plan follows the order of the catalog, so what must come first is written first.
        Assert.All(FixActions.All.SelectMany((action, index) => action.After.Select(id => (index, id))), entry =>
            Assert.Contains(FixActions.All.Take(entry.index), action => action.Id == entry.id));
        Assert.All(FixActions.All.Where(action => action.Service == FixService.Maintenance), action => Assert.NotNull(action.Definition));
        // The cleanup engine looks at the categories it is asked for and at nothing else, so no browser is ever read for FixMyPC.
        var cleanup = CleanupFiles.ForUserPaths(@"C:\WinCoreFixMyPcMissing", @"C:\WinCoreFixMyPcMissing", resolveTemp: () => null);
        foreach (var categories in new[] { FixMyPcRules.QuickCleanupCategories, FixMyPcRules.CleanupCategories })
            Assert.Equal(categories.Order(), cleanup.Scan(default, only: categories).Select(category => category.Id).Order());
    }

    [Fact]
    public async Task An_analysis_changes_nothing_and_leaves_the_computer_only_when_asked()
    {
        using var bench = new FixMyPcBench();
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick, true, true, true));
        Assert.Equal((0, 0), (bench.WinGet.Detections, bench.ConnectivityRuns));
        await Complete(bench, new(FixProfile.Complete));
        Assert.Equal((0, 0), (bench.WinGet.Detections, bench.ConnectivityRuns));
        await Complete(bench, new(FixProfile.Complete, OnlineUpdates: true, OnlineConnectivity: true));
        Assert.Equal((1, 1, 1), (bench.WinGet.Detections, bench.WinGet.Scans, bench.ConnectivityRuns));

        bench.WinGet.Installed = false;
        var without = await Complete(bench, new(FixProfile.Complete, OnlineUpdates: true));
        Assert.Contains(without.Recommendations, item => item is { RuleId: "updates.winget", Answer: { Level: FixLevel.Unavailable, Page: FixPage.Updates }, Offers.Count: 0 });
        Assert.Equal(1, bench.WinGet.Scans);
        AssertUntouched(bench);
    }

    [Fact]
    public async Task The_hardware_session_is_kept_as_it_came_and_a_source_that_fails_only_leaves_its_part_out()
    {
        using var bench = new FixMyPcBench();
        var session = FixMyPcScenarios.Session("failing-disk");
        bench.Hardware = (_, _, _) => Task.FromResult(session);
        var analysis = await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        Assert.Same(session, analysis.Facts.Hardware);
        Assert.Equal(FixOutcome.Completed, analysis.Outcome);

        bench.Hardware = (_, _, _) => throw new UnauthorizedAccessException();
        analysis = await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        Assert.Equal(FixOutcome.Partial, analysis.Outcome);
        Assert.Equal(ReadingState.Restricted, analysis.Sources.Single(source => source.Kind == FixSourceKind.Hardware).State);
        Assert.Contains(analysis.Recommendations, item => item is { RuleId: "sources.coverage", Answer.Name: "Missing" });
        Assert.Contains(analysis.Offers, offer => offer.Target == Heavy);
    }

    [Fact]
    public async Task A_cleanup_that_runs_out_of_time_keeps_what_it_read_and_says_that_something_is_missing()
    {
        using var bench = new FixMyPcBench();
        var whole = await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        Assert.DoesNotContain(whole.Recommendations, item => item is { RuleId: "sources.coverage", Answer.Name: "Missing" });
        bench.CleanupBudget = TimeSpan.Zero;
        var cut = await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        Assert.True(cut.Facts.Read(FixSourceKind.Cleanup));
        Assert.Equal(FixOutcome.Partial, cut.Outcome);
        Assert.Contains(cut.Recommendations, item => item is { RuleId: "sources.coverage", Answer.Name: "Missing" });
        Assert.DoesNotContain(cut.Recommendations.SelectMany(item => item.Offers), offer => offer.ActionId == FixActions.CleanFiles);
    }

    [Fact]
    public async Task Cancelling_an_analysis_returns_what_was_read_and_a_second_use_at_the_same_time_is_refused()
    {
        using var bench = new FixMyPcBench();
        var asked = new TaskCompletionSource();
        bench.Hardware = async (_, _, token) => { asked.SetResult(); await Task.Delay(Timeout.Infinite, token); return null!; };
        var running = bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        await asked.Task;
        Assert.True(bench.Engine.IsAnalyzing);
        await Assert.ThrowsAsync<InvalidOperationException>(() => bench.Engine.AnalyzeAsync(new(FixProfile.Quick)));
        bench.Engine.Cancel();
        Assert.Equal(FixOutcome.Cancelled, (await running).Outcome);
        Assert.False(bench.Engine.IsAnalyzing);
    }

    [Fact]
    public async Task Nothing_runs_without_the_confirmation_of_the_exact_plan()
    {
        using var bench = new FixMyPcBench();
        var analysis = await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        var plan = Plan(bench, (FixActions.CleanFiles, Dumps), (FixActions.DisableStartup, Heavy));
        AssertUntouched(bench);

        async Task Refused(FixReason reason, FixAnalysis seen, FixPlan other, FixConfirmation? confirmation) =>
            Assert.All((await bench.Engine.Executor.RunAsync(seen, other, confirmation, null, default)).Results, step => Assert.Equal((NotRun, reason), (step.State, step.Reason)));
        await Refused(FixReason.NotConfirmed, analysis, plan, null);
        await Refused(FixReason.PlanChanged, analysis, plan with { Steps = [.. plan.Steps.Skip(1)] }, plan.Confirm());
        await Refused(FixReason.PlanChanged, analysis, plan with { Steps = [.. plan.Steps.Reverse()] }, plan.Confirm());
        await Refused(FixReason.PlanChanged, analysis, plan with { Steps = [plan.Steps[0] with { Target = "startup/other" }, plan.Steps[1]] }, plan.Confirm());
        await Refused(FixReason.PlanChanged, analysis, plan, Plan(bench, (FixActions.CleanFiles, Dumps)).Confirm());
        var scope = plan.Steps[1].Scope;
        await Refused(FixReason.PlanChanged, analysis, plan with { Steps = [plan.Steps[0], plan.Steps[1] with { Scope = [scope[0] with { Value = 999UL }, scope[1]] }] }, plan.Confirm());
        await Refused(FixReason.PlanChanged, await bench.Engine.AnalyzeAsync(new(FixProfile.Quick)), plan, plan.Confirm());
        AssertUntouched(bench);

        plan = Plan(bench, (FixActions.DisableStartup, Heavy));
        Assert.Equal(Verified, Assert.Single((await bench.Engine.RunAsync(plan, plan.Confirm())).Results).State);
        await Refused(FixReason.PlanChanged, bench.Engine.Current!, plan, plan.Confirm());
        Assert.Single(bench.Startup.Done);
    }

    [Fact]
    public async Task A_confirmed_plan_runs_only_once()
    {
        using var bench = new FixMyPcBench();
        var analysis = await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        var plan = Plan(bench, (FixActions.DisableStartup, Heavy));
        await bench.Engine.Executor.RunAsync(analysis, plan, plan.Confirm(), null, default);
        Assert.Equal(FixReason.AlreadyUsed, Assert.Single((await bench.Engine.Executor.RunAsync(analysis, plan, plan.Confirm(), null, default)).Results).Reason);
        Assert.Single(bench.Startup.Done);
    }

    [Theory]
    [InlineData("volume.scan", "volume/C: & calc")]
    [InlineData("volume.scan", "volume/Z:")]
    [InlineData("cleanup.files", "cleanup/WinCore.Chrome")]
    [InlineData("windows.repair-files", "computer")]
    [InlineData("format.volume", "volume/C:")]
    public async Task Only_what_the_analysis_offered_can_enter_a_plan(string action, string target)
    {
        using var bench = new FixMyPcBench();
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        Assert.Throws<ArgumentException>(() => Plan(bench, (action, target)));
    }

    [Fact]
    public async Task Repairs_follow_the_evidence_in_order_and_are_never_called_verified_by_themselves()
    {
        using var bench = await Damaged();
        var plan = Plan(bench, (FixActions.RepairFiles, "computer"), (FixActions.RepairImage, "computer"), (FixActions.ScanVolume, "volume/C:"));
        Assert.True(plan is { NeedsElevation: true, HasIrreversible: true });
        bench.Answer = (command, _) => Task.FromResult(command switch
        {
            "sfc /scannow" => FixMyPcBench.Says("Windows Resource Protection found corrupt files and successfully repaired them."),
            _ when command.Contains("RestoreHealth", StringComparison.OrdinalIgnoreCase) => FixMyPcBench.Says("The restore operation completed successfully."),
            _ => FixMyPcBench.Healthy(command),
        });
        var run = await bench.Engine.RunAsync(plan, plan.Confirm());
        Assert.Equal(["chkdsk", "dism", "sfc"], bench.Commands.TakeLast(3).Select(command => command.Split(' ')[0]));
        Assert.Equal([Verified, Unverified, Unverified], run.Results.Select(step => step.State));
        Assert.Contains(run.After.Recommendations, item => item is { RuleId: "windows.files", Answer.Name: "Repaired" } && item.Offers.Single().ActionId == FixActions.VerifyFiles);

        // Only a new check confirms the repair, and then there is nothing left to tell.
        plan = Plan(bench, (FixActions.VerifyFiles, "computer"));
        bench.Answer = (command, _) => Task.FromResult(FixMyPcBench.Healthy(command));
        run = await bench.Engine.RunAsync(plan, plan.Confirm());
        Assert.Equal(Verified, Assert.Single(run.Results).State);
        Assert.DoesNotContain(run.After.Recommendations, item => item.RuleId == "windows.files");
    }

    [Theory]
    [InlineData("The restore operation failed.", 1, Failed, FixReason.ToolFailed)]
    [InlineData("The component store is repairable.", 0, ProblemPersists, FixReason.ProblemFound)]
    [InlineData("Something new.", 0, Partial, FixReason.Inconclusive)]
    [InlineData("Error: 0x800f081f\nTotal Detected Corruption: 2\nTotal Repaired Corruption: 1", 1, Partial, FixReason.ProblemFound)]
    [InlineData("The restore operation completed successfully.", 3010, RestartRequired, FixReason.None)]
    [InlineData("refused", 0, Cancelled, FixReason.PermissionRefused)]
    [InlineData("crash", 0, Failed, FixReason.ToolFailed)]
    internal async Task A_step_that_does_not_end_well_says_so_and_stops_what_depends_on_it(string text, int code, FixStepState state, FixReason reason)
    {
        using var bench = await Damaged();
        var plan = Plan(bench, (FixActions.RepairFiles, "computer"), (FixActions.RepairImage, "computer"), (FixActions.DisableStartup, Heavy));
        bench.Answer = (_, _) => text == "crash" ? throw new InvalidOperationException() : Task.FromResult(text == "refused" ? FixMyPcBench.Refused : FixMyPcBench.Says(text, code));
        var before = bench.Commands.Count;
        var run = await bench.Engine.RunAsync(plan, plan.Confirm());
        var results = run.Results;
        // What the check had found is not forgotten because the repair did not work.
        Assert.Contains(run.After.Recommendations, item => item.RuleId == "windows.image");
        Assert.Contains(run.After.Recommendations, item => item is { RuleId: "windows.files", Answer.Name: "Damaged" });
        Assert.Equal((state, reason), (results[0].State, results[0].Reason));
        Assert.Equal((NotRun, FixReason.DependencyFailed), (results[1].State, results[1].Reason));
        // What does not depend on the repair still runs.
        Assert.Equal(Verified, results[2].State);
        Assert.Equal(before + 1, bench.Commands.Count);
    }

    [Fact]
    public async Task Stopping_keeps_what_was_done_and_only_interrupts_a_repair_with_a_second_consent()
    {
        using var bench = await Damaged();
        var started = new TaskCompletionSource();
        bench.Answer = async (_, token) =>
        {
            started.SetResult();
            try { await Task.Delay(Timeout.Infinite, token); } catch (OperationCanceledException) { }
            return new() { Cancelled = true };
        };
        var plan = Plan(bench, (FixActions.RepairImage, "computer"), (FixActions.DisableStartup, Heavy));
        var running = bench.Engine.RunAsync(plan, plan.Confirm());
        await started.Task;
        Assert.True(bench.Engine.IsRepairing);
        bench.Engine.Cancel();
        await Task.Delay(100);
        Assert.False(running.IsCompleted);
        bench.Engine.Cancel(interruptRepair: true);
        var results = (await running).Results;
        Assert.Equal([(Cancelled, FixReason.Stopped), (NotRun, FixReason.Stopped)], results.Select(step => (step.State, step.Reason)));

        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        plan = Plan(bench, (FixActions.DisableStartup, Heavy), (FixActions.CleanFiles, Dumps));
        var progress = new Direct<FixRunProgress>(value => { if (value is { Index: 0, Phase: FixStepPhase.Finished }) bench.Engine.Cancel(); });
        results = (await bench.Engine.RunAsync(plan, plan.Confirm(), progress)).Results;
        Assert.Equal([(Verified, FixReason.None), (NotRun, FixReason.Stopped)], results.Select(step => (step.State, step.Reason)));
        Assert.Equal(3, Directory.GetFiles(bench.Files, "*.dmp").Length);
    }

    [Fact]
    public async Task A_cleanup_deletes_only_what_was_reviewed()
    {
        using var bench = new FixMyPcBench();
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        var plan = Plan(bench, (FixActions.CleanFiles, Dumps));
        Assert.Equal(180UL << 20, plan.Reclaimable);
        var later = bench.Dump("later.dmp");
        File.AppendAllText(Path.Combine(bench.Files, "2.dmp"), "changed");
        var run = await bench.Engine.RunAsync(plan, plan.Confirm());
        Assert.Equal((Partial, FixReason.ItemsLeft), (run.Results[0].State, run.Results[0].Reason));
        Assert.False(run.Results[0].CanUndo);
        Assert.Equal(["2.dmp", "keep.txt", "later.dmp"], Directory.GetFiles(bench.Files).Select(Path.GetFileName).Order());
        Assert.True(File.Exists(later));
        // A new scan has to be reviewed before the same category can be cleaned again.
        Assert.DoesNotContain(run.After.Offers, offer => offer.ActionId == FixActions.CleanFiles);
    }

    [Fact]
    public async Task Startup_and_settings_are_verified_and_can_be_put_back()
    {
        using var bench = new FixMyPcBench();
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        var plan = Plan(bench, (FixActions.ShowExtensions, "settings/extensions"), (FixActions.DisableStartup, Heavy));
        var run = await bench.Engine.RunAsync(plan, plan.Confirm());
        Assert.All(run.Results, step => { Assert.Equal(Verified, step.State); Assert.NotEmpty(step.Before); Assert.NotEmpty(step.After); Assert.True(step.CanUndo); });
        Assert.DoesNotContain(run.After.Offers, offer => plan.Steps.Any(step => step.Target == offer.Target));
        foreach (var step in run.Results) Assert.Equal(Verified, (await bench.Engine.UndoAsync(step)).State);
        Assert.Equal([false, true], bench.Startup.Done.Select(change => change.Enabled));
        Assert.Equal(0u, Assert.Single(bench.Windows.Values).Value.Number);
        // A change made afterwards on another page is not of this run, so undoing it is not offered as if it were.
        var settings = new TweakService(bench.Windows, bench.Windows, bench.History, bench.Windows);
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        plan = Plan(bench, (FixActions.ShowExtensions, "settings/extensions"));
        var shown = Assert.Single((await bench.Engine.RunAsync(plan, plan.Confirm())).Results);
        Assert.True((await settings.ApplyAsync((await settings.ReadFolderOptionsAsync(default))[0], new(0), confirmed: true)).Success);
        Assert.Equal((NotRun, FixReason.ScopeChanged), await Undo(shown));
        Assert.Equal(0u, Assert.Single(bench.Windows.Values).Value.Number);
        async Task<(FixStepState, FixReason)> Undo(FixStepResult step) { var undone = await bench.Engine.UndoAsync(step); return (undone.State, undone.Reason); }
        // A service that breaks while undoing is an answer, not a crash of the page.
        bench.Startup.Failure = new InvalidOperationException("fixture");
        Assert.Equal((Failed, FixReason.ToolFailed), await Undo(run.Results.Single(step => step.Step.Action.Id == FixActions.DisableStartup)));
        bench.Startup.Failure = null;

        bench.Startup.Refusal = StartupChangeStatus.AccessDenied;
        bench.Windows.IgnoreWrite = true;
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        plan = Plan(bench, (FixActions.ShowExtensions, "settings/extensions"), (FixActions.DisableStartup, Heavy));
        run = await bench.Engine.RunAsync(plan, plan.Confirm());
        Assert.Equal([(Failed, FixReason.AccessDenied), (Failed, FixReason.ToolFailed)], run.Results.Select(step => (step.State, step.Reason)));
        Assert.Equal(plan.AnalysisId == run.After.Id, run.Results.All(step => step.State == NotRun));
    }

    [Fact]
    public async Task A_drive_at_risk_is_never_sent_to_a_repair()
    {
        using var bench = new FixMyPcBench("failing-disk");
        var analysis = await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        Assert.DoesNotContain(analysis.Offers, offer => FixActions.StressesDisk(offer.ActionId));
        // Even a plan that did not come from the offers is stopped.
        var plan = new FixPlan(Guid.NewGuid(), analysis.Id, [new(FixActions.Find(FixActions.ScanVolume)!, "volume/C:", null, [], [])]);
        Assert.Equal(FixReason.DiskAtRisk, Assert.Single((await bench.Engine.RunAsync(plan, plan.Confirm())).Results).Reason);
        AssertUntouched(bench);

        // Not being able to ask the drives again is not an answer that they are fine.
        DiagnosticSession Unread(DiagnosticSourceKind missing) => FixMyPcScenarios.Session("healthy", facts => facts with
            { Sources = [.. facts.Sources.Select(source => source.Kind == missing ? source with { State = ReadingState.TimedOut } : source)] });
        foreach (var hardwareOnly in new[] { true, false })
            foreach (var read in new Func<DiagnosticSession>[] { () => throw new IOException("fixture"), () => Unread(DiagnosticSourceKind.Disks), () => Unread(DiagnosticSourceKind.Events) })
            {
                bench.Hardware = (_, _, _) => Task.FromResult(read());
                await bench.Engine.AnalyzeAsync(new(FixProfile.Quick, HardwareOnly: hardwareOnly));
                Assert.DoesNotContain(bench.Engine.Current!.Offers, offer => FixActions.StressesDisk(offer.ActionId));
            }
        bench.Hardware = (_, _, _) => Task.FromResult(FixMyPcScenarios.Session("healthy"));
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick, HardwareOnly: true));
        Assert.Contains(bench.Engine.Current!.Offers, offer => offer.ActionId == FixActions.ScanVolume);
    }

    [Fact]
    public async Task A_drive_that_did_not_answer_holds_back_what_may_write_to_it_and_leaves_the_checks()
    {
        using var bench = new FixMyPcBench();
        DiagnosticSession Without(DiagnosticSourceKind missing) => FixMyPcScenarios.Session("healthy", facts => facts with
            { Sources = [.. facts.Sources.Select(source => source.Kind == missing ? source with { State = ReadingState.NoReading } : source)] });
        var silent = FixMyPcScenarios.Session("healthy");
        silent = silent with { Results = [.. silent.Results.Select(result => result.RuleId == "disk.status" ? result with { Verdict = new("Missing", DiagnosticState.Unavailable) } : result)] };
        foreach (var read in new Func<DiagnosticSession>[] { () => throw new IOException("fixture"), () => Without(DiagnosticSourceKind.Disks), () => Without(DiagnosticSourceKind.Events), () => silent })
        {
            bench.Hardware = (_, _, _) => Task.FromResult(read());
            await AssertHeld(await bench.Engine.AnalyzeAsync(new(FixProfile.Quick)));
        }

        // A new reading that is cancelled does not make the old one current.
        bench.Hardware = (_, _, _) => Task.FromResult(FixMyPcScenarios.Session("healthy"));
        Assert.Empty((await bench.Engine.AnalyzeAsync(new(FixProfile.Quick))).HeldChecks);
        var before = bench.Engine.Current!.Facts.Hardware;
        bench.Hardware = async (_, _, token) => { bench.Engine.Cancel(); await Task.Delay(Timeout.Infinite, token); return null!; };
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick, HardwareOnly: true));
        Assert.Same(before, bench.Engine.Current!.Facts.Hardware);
        await AssertHeld(bench.Engine.Current!);

        async Task AssertHeld(FixAnalysis analysis)
        {
            Assert.DoesNotContain(analysis.Offers, offer => FixActions.StressesDisk(offer.ActionId));
            Assert.Contains(analysis.HeldChecks, held => held is { Offer.ActionId: FixActions.ScanVolume, Reason: FixReason.DiskUnknown });
            Assert.Superset(new HashSet<string> { FixActions.CheckImage, FixActions.ScanImage, FixActions.VerifyFiles, FixActions.VerifyWmi }, analysis.Offers.Select(offer => offer.ActionId).ToHashSet());
            var plan = new FixPlan(Guid.NewGuid(), analysis.Id, [new(FixActions.Find(FixActions.ScanVolume)!, "volume/C:", null, [], [])]);
            Assert.Equal(FixReason.DiskUnknown, Assert.Single((await bench.Engine.RunAsync(plan, plan.Confirm())).Results).Reason);
            AssertUntouched(bench);
        }
    }

    [Fact]
    public async Task The_repairs_of_windows_are_recommended_but_run_only_on_the_maintenance_page()
    {
        using var bench = await Damaged(repairs: false);
        var damaged = bench.Engine.Current!.Recommendations.Where(item => item is { Answer.Name: "Damaged", RuleId: "windows.files" or "windows.image" }).ToArray();
        Assert.Equal(2, damaged.Length);
        Assert.All(damaged, item => Assert.Equal((FixPage.Maintenance, 0), (item.Answer.Page, item.Offers.Count)));
        Assert.Equal([FixActions.RepairFiles, FixActions.RepairImage], damaged.SelectMany(item => item.Held).Select(held => held.Offer.ActionId).Order());
        Assert.All(damaged.SelectMany(item => item.Held), held => Assert.Equal(FixReason.MaintenanceOnly, held.Reason));
        Assert.Throws<ArgumentException>(() => Plan(bench, (FixActions.RepairImage, "computer")));

        var commands = bench.Commands.Count;
        var plan = new FixPlan(Guid.NewGuid(), bench.Engine.Current.Id, [new(FixActions.Find(FixActions.RepairImage)!, "computer", null, [], []), new(FixActions.Find(FixActions.RepairFiles)!, "computer", null, [], [])]);
        Assert.All((await bench.Engine.RunAsync(plan, plan.Confirm())).Results, step => Assert.Equal((NotRun, FixReason.MaintenanceOnly), (step.State, step.Reason)));
        Assert.Equal(commands, bench.Commands.Count);
    }

    [Fact]
    public async Task A_partial_size_and_an_old_list_of_updates_say_so_on_the_card_and_in_the_file()
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        using var bench = new FixMyPcBench();
        var at = new DateTimeOffset(2026, 12, 20, 9, 30, 0, TimeSpan.Zero);
        bench.Engine.Sources.KnownUpdates = () => ([new() { Name = "App", Id = "Vendor.App", InstalledVersion = "1.0", AvailableVersion = "2.0", Source = "winget" }], at);
        var analysis = await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        analysis = FixMyPcAnalyzer.Conclude(analysis.Facts with { Cleanup = analysis.Facts.Cleanup! with { Categories = [.. analysis.Facts.Cleanup.Categories.Select(category =>
            category.FileScan is { } scan ? category with { FileScan = scan with { IsPartial = true } } : category)] } }, analysis.Outcome, analysis.StartedAt);
        string partial = FixMyPcText.Page("Note.Incomplete", culture), old = FixMyPcText.UpdatesNote(at, culture)!;
        Assert.Contains(at.ToLocalTime().ToString("g", culture), old);
        string? Note(string rule) => new ViewModels.FixCard(analysis, analysis.Recommendations.Single(item => item.RuleId == rule), new Dictionary<string, string>(), culture).Note;
        Assert.Equal((partial, old), (Note("cleanup.files"), Note("updates.available")));
        Assert.Contains(analysis.Offers.Single(offer => offer.Target == Dumps).Scope, value => value is { Key: FixMyPcRules.Incomplete, Value: true });
        // The history keeps it, because the file is made of what was saved.
        var saved = System.Text.Json.JsonSerializer.Deserialize<FixReport>(FixReport.From(analysis).ToJson(), FixReport.Options)!;
        var text = FixDocument.Create(saved, culture).ToText();
        Assert.Contains(partial, text);
        Assert.Contains(old, text);

        // A list read by this very analysis needs no warning.
        var fresh = await Complete(bench, new(FixProfile.Complete, OnlineUpdates: true));
        Assert.Null(FixReport.From(fresh).UpdatesAt);
    }

    [Fact]
    public async Task Clearing_the_dns_cache_does_not_hide_the_suggested_check_of_windows()
    {
        using var bench = new FixMyPcBench("recurring-events") { Facts = FixMyPcScenarios.All["dns-failing"]() };
        await bench.Engine.AnalyzeAsync(new(FixProfile.Complete, OnlineConnectivity: true));
        Assert.Contains(bench.Engine.Current!.Recommendations, item => item.RuleId == "windows.check");
        var plan = Plan(bench, (FixActions.FlushDns, "computer"));
        var run = await bench.Engine.RunAsync(plan, plan.Confirm());
        Assert.Contains(run.After.Recommendations, item => item.RuleId == "windows.check");
        plan = Plan(bench, (FixActions.VerifyFiles, "computer"));
        run = await bench.Engine.RunAsync(plan, plan.Confirm());
        Assert.DoesNotContain(run.After.Recommendations, item => item.RuleId == "windows.check");
    }

    [Fact]
    public Task The_assistant_uses_the_locks_of_the_pages_and_the_app_waits_for_it() => WpfTestThread.Run(async () =>
    {
        using var bench = await Damaged();
        var main = StartupPresentationTests.CreateFixtureMain();
        Assert.Same(bench.Engine, main.Attach(bench.Engine));
        var window = new MainWindow(main);
        IEnumerable<string> Operations() => window.CollectShutdownPlan().Operations.Select(operation => operation.Id).Where(id => id.StartsWith("fixmypc", StringComparison.Ordinal));
        Assert.Empty(Operations());

        var started = new TaskCompletionSource();
        var finish = new TaskCompletionSource<ProcessRunResult>();
        bench.Answer = (_, _) => { started.TrySetResult(); return finish.Task; };
        var plan = Plan(bench, (FixActions.RepairImage, "computer"));
        var running = bench.Engine.RunAsync(plan, plan.Confirm());
        await started.Task;
        Assert.Equal(["fixmypc.repair"], Operations());
        finish.SetResult(FixMyPcBench.Says("The restore operation completed successfully."));
        Assert.Equal(Unverified, Assert.Single((await running).Results).State);
        Assert.Empty(Operations());

        // The servicing lock of the Maintenance page is taken, then a page is busy.
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        plan = Plan(bench, (FixActions.CheckImage, "computer"));
        Assert.True(main.ServicingGate.TryEnter("test", out var lease));
        using (lease) Assert.Equal(FixReason.Busy, Assert.Single((await bench.Engine.RunAsync(plan, plan.Confirm())).Results).Reason);
        bench.Engine.Executor.Busy = _ => true;
        plan = Plan(bench, (FixActions.CleanFiles, Dumps));
        Assert.Equal(FixReason.Busy, Assert.Single((await bench.Engine.RunAsync(plan, plan.Confirm())).Results).Reason);
        window.Close();
    });

    [Fact]
    public async Task Only_the_allowed_fields_leave_the_computer_and_nothing_private_is_in_them()
    {
        // A new field in the report has to be written here too, by someone who thought about what it reveals.
        Assert.Equal("""
            FixReport: Version App Profile HardwareOnly DetailedHardware Outcome At Seconds Sources Items Components Hardware Steps HardwareAt UpdatesAt
            FixReportSource: Kind State Seconds
            FixReportItem: Rule Answer Area Level Severity Confidence Target Component Personal Evidence Actions
            FixReportComponent: Id Category Name Details
            FixReportResult: Rule Answer Category State Severity Confidence Target Component Told Evidence
            FixReportStep: At Action Undo Target Name State Reason Before After Seconds
            FixReportValue: Key Value Unit
            """, string.Join(Environment.NewLine, new[] { typeof(FixReport), typeof(FixReportSource), typeof(FixReportItem), typeof(FixReportComponent), typeof(FixReportResult), typeof(FixReportStep), typeof(FixReportValue) }
                .Select(type => $"{type.Name}: {string.Join(' ', type.GetProperties().Select(property => property.Name))}")), ignoreLineEndingDifferences: true);

        foreach (var facts in FixMyPcScenarios.All.Values.Select(scenario => scenario()))
        {
            var report = FixReport.From(Conclude(facts));
            Private(report.ToJson());
            foreach (var language in new[] { "pt-BR", "en-US", "es-ES" }.Select(CultureInfo.GetCultureInfo))
            {
                var document = FixDocument.Create(report, language);
                Private(document.ToText());
                Private(document.ToHtml(language, null));
            }
            // Serializing the wrong object by accident still leaves out the facts, the paths and the names.
            Private(JsonSerializer.Serialize(Conclude(facts)));
            Private(JsonSerializer.Serialize(facts.Hardware));
            Private(facts.ToString());
        }
        using var bench = new FixMyPcBench();
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        var plan = Plan(bench, (FixActions.DisableStartup, Heavy), (FixActions.CleanFiles, Dumps));
        var run = await bench.Engine.RunAsync(plan, plan.Confirm());
        var told = FixReport.From(run.After, run);
        Private(told.ToJson());
        Private(FixDocument.Create(told, CultureInfo.GetCultureInfo("en-US")).ToText());
        // What the history writes is this same projection, and it comes back whole.
        var store = new FixMyPcHistoryStore(Path.Combine(bench.Files, "history", "fixmypc.json"));
        store.Save(new(Guid.NewGuid(), told));
        Private(File.ReadAllText(store.Path));
        Assert.Equal(told.ToJson(), Assert.Single(store.Load()).Report.ToJson());
        Private(JsonSerializer.Serialize(plan));
        Private(JsonSerializer.Serialize(run));

        static void Private(string text)
        {
            Assert.DoesNotContain(FixMyPcScenarios.Secret, text);
            Assert.DoesNotContain("192.168.", text);
            Assert.DoesNotContain("Users", text);
            Assert.DoesNotContain("\"Facts\"", text);
            Assert.DoesNotContain("Harddisk", text);
        }
    }

    [Fact]
    public async Task The_hardware_can_be_analyzed_alone_without_losing_what_is_known_about_the_system()
    {
        using var bench = new FixMyPcBench();
        var alone = await bench.Engine.AnalyzeAsync(new(FixProfile.Quick, HardwareOnly: true));
        Assert.Equal([FixSourceKind.Hardware], FixMyPcAnalyzer.SourcesOf(alone.Request));
        Assert.DoesNotContain(alone.Offers, offer => offer.ActionId is FixActions.DisableStartup or FixActions.CleanFiles or FixActions.ShowExtensions);

        var whole = await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        var offers = whole.Offers.Select(offer => (offer.ActionId, offer.Target)).ToArray();
        Assert.NotEmpty(offers);
        bench.Hardware = (_, _, _) => Task.FromResult(FixMyPcScenarios.Session("recurring-events"));
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick, HardwareOnly: true));
        var merged = bench.Engine.Current!;
        Assert.False(merged.Request.HardwareOnly);
        Assert.Contains(merged.Recommendations, item => item.RuleId == "system.fatal");
        Assert.All(offers, offer => Assert.Contains(offer, merged.Offers.Select(item => (item.ActionId, item.Target))));
        // The system keeps its own date; the hardware read afterwards carries another one, and the report says both.
        Assert.Equal(whole.FinishedAt, merged.FinishedAt);
        Assert.NotNull(merged.Facts.HardwareReadAt);
        Assert.Equal(merged.Facts.HardwareReadAt, FixReport.From(merged).HardwareAt);
        Assert.Null(FixReport.From(whole).HardwareAt);
        var english = CultureInfo.GetCultureInfo("en-US");
        Assert.Contains("Hardware read again on", FixDocument.Create(FixReport.From(merged), english).ToText());
        // A history saved before the field existed still opens.
        var older = System.Text.Json.Nodes.JsonNode.Parse(FixReport.From(whole).ToJson())!.AsObject();
        Assert.True(older.Remove("HardwareAt"));
        Assert.Null(older.Deserialize<FixReport>(FixReport.Options)!.HardwareAt);

        // Giving up on the new reading keeps the one that was complete.
        bench.Hardware = async (_, _, token) => { await Task.Delay(Timeout.Infinite, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); return FixMyPcScenarios.Session("missing-data") with { Outcome = DiagnosticOutcome.Cancelled }; };
        var running = bench.Engine.AnalyzeAsync(new(FixProfile.Quick, HardwareOnly: true));
        bench.Engine.Cancel();
        Assert.Equal(FixOutcome.Cancelled, (await running).Outcome);
        Assert.Contains(bench.Engine.Current!.Recommendations, item => item.RuleId == "system.fatal");
    }

    [Fact]
    public void The_history_survives_a_damaged_file_and_keeps_only_the_newest()
    {
        using var bench = new FixMyPcBench();
        var store = new FixMyPcHistoryStore(Path.Combine(bench.Files, "history", "fixmypc.json"));
        Assert.Empty(store.Load());
        var report = FixReport.From(Conclude(FixMyPcScenarios.Computer()));
        var entries = Enumerable.Range(0, FixMyPcHistoryStore.MaxEntries + 1).Select(day => new FixHistoryEntry(Guid.NewGuid(), report with { At = report.At.AddDays(day) })).ToArray();
        foreach (var entry in entries) store.Save(entry);
        Assert.Equal(entries.Reverse().Take(FixMyPcHistoryStore.MaxEntries).Select(entry => entry.Id), store.Load().Select(entry => entry.Id));
        store.Save(entries[^1]);
        store.Delete(entries[^2].Id);
        Assert.Equal(FixMyPcHistoryStore.MaxEntries - 1, store.Load().Count);

        File.WriteAllText(store.Path, "[{\"Id\":");
        Assert.Empty(store.Load());
        Assert.True(File.Exists(store.Path + ".bad"));
        store.Save(entries[0]);
        Assert.Single(store.Load());
        store.Clear();
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(store.Path)!));
    }

    [Fact]
    public void An_exported_page_is_complete_by_itself_and_treats_every_name_as_text()
    {
        const string Hostile = "<img src=x onerror=alert(1)> & \"GPU\" 'A'";
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        var report = FixReport.From(Conclude(FixMyPcScenarios.Computer()));
        report = report with { Components = [.. report.Components.Select(part => part with { Name = Hostile })] };
        var document = FixDocument.Create(report, culture);
        var html = document.ToHtml(culture, [1, 2, 3]);
        Assert.DoesNotContain("<img src=x", html);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt; &amp;", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http://", html);
        Assert.DoesNotContain("https://", html);
        Assert.Contains("default-src 'none'", html);
        Assert.Contains(Hostile, document.ToText());
    }

    [Fact]
    public void Everything_has_words_in_the_three_languages()
    {
        foreach (var culture in new[] { "pt-BR", "en-US", "es-ES" }.Select(CultureInfo.GetCultureInfo))
        {
            void Written(string? text) { Assert.False(string.IsNullOrWhiteSpace(text)); Assert.DoesNotContain("FixMyPc.", text); Assert.DoesNotContain("Diagnosis.", text); }
            void Names<T>() where T : struct, Enum => Assert.All(Enum.GetValues<T>(), value => Written(FixMyPcText.Name(value, culture)));
            foreach (var rule in FixMyPcRules.All)
                foreach (var answer in rule.Answers)
                {
                    var item = new FixRecommendation(rule.Id, rule.Area, answer, "", null, false, [], [], FixMyPcScenarios.At);
                    Written(FixMyPcText.Title(item, culture));
                    Written(FixMyPcText.Finding(item, culture));
                    if (answer.Level != FixLevel.Unavailable) Written(FixMyPcText.Advice(item, culture));
                }
            foreach (var action in FixActions.All)
            {
                Written(FixMyPcText.Name(action, culture)); Written(FixMyPcText.Changes(action, culture));
                Written(FixMyPcText.Benefit(action, culture)); Written(FixMyPcText.Risk(action, culture));
            }
            Names<FixProfile>(); Names<FixArea>(); Names<FixLevel>(); Names<FixSourceKind>(); Names<FixOutcome>(); Names<FixPage>(); Names<FixRisk>(); Names<FixUndo>();
            Names<FixCancel>(); Names<FixVerification>(); Names<FixStepState>(); Names<FixStepPhase>();
            Assert.All(Enum.GetValues<FixReason>().Where(reason => reason != FixReason.None), reason => Written(FixMyPcText.Name(reason, culture)));
            foreach (var item in FixMyPcScenarios.All.Values.SelectMany(scenario => Conclude(scenario()).Recommendations))
            {
                Written(FixMyPcText.Title(item, culture));
                Written(FixMyPcText.Finding(item, culture));
                Assert.All(item.Evidence, evidence => { Written(FixMyPcText.Label(evidence, culture)); Written(FixMyPcText.Value(evidence, culture)); });
            }
        }
    }

    private static FixAnalysis Conclude(FixFacts facts) => FixMyPcAnalyzer.Conclude(facts, FixOutcome.Completed, facts.At);

    private static Task<FixAnalysis> Complete(FixMyPcBench bench, FixRequest request) =>
        new FixMyPcAnalyzer(bench.Engine.Sources) { ProcessPause = TimeSpan.Zero }.RunAsync(request, null, default);

    private static FixPlan Plan(FixMyPcBench bench, params (string Action, string Target)[] choices) =>
        bench.Engine.CreatePlan(choices.Select(choice => new FixSelection(choice.Action, choice.Target)));

    /// <summary>A computer where the checks already found damaged Windows files, so the repairs are on offer.</summary>
    private static async Task<FixMyPcBench> Damaged(bool repairs = true)
    {
        var bench = new FixMyPcBench(repairs: repairs);
        await bench.Engine.AnalyzeAsync(new(FixProfile.Quick));
        bench.Answer = (command, _) => Task.FromResult(command.StartsWith("sfc", StringComparison.Ordinal)
            ? FixMyPcBench.Says("Windows Resource Protection found integrity violations.", 1) : FixMyPcBench.Says("The component store is repairable."));
        var plan = Plan(bench, (FixActions.ScanImage, "computer"), (FixActions.VerifyFiles, "computer"));
        var run = await bench.Engine.RunAsync(plan, plan.Confirm());
        // A check that finds a problem did its job.
        Assert.All(run.Results, step => Assert.Equal((Verified, FixReason.ProblemFound), (step.State, step.Reason)));
        return bench;
    }

    private static void AssertUntouched(FixMyPcBench bench)
    {
        Assert.Empty(bench.Commands);
        Assert.Empty(bench.Startup.Done);
        Assert.Empty(bench.History.Items);
        Assert.Equal(0, bench.Windows.Writes);
        Assert.Equal(4, Directory.GetFiles(bench.Files).Length);
    }

    private sealed class Direct<T>(Action<T> report) : IProgress<T> { public void Report(T value) => report(value); }
}
