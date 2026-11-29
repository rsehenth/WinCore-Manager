using System.IO;
using WinCoreManager.Services.Functional;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class DriverFunctionalClosureTests
{
    private static readonly InstalledDriver Device = new("device-1", "Adapter", "Maker", "Provider", "1", "oem1.inf", "HW1", true, "Signer");
    private static readonly DriverCandidate Candidate = new(Guid.NewGuid(), 7, "Adapter 2.0.0", "Maker", "Provider",
        "HW1", "2.0.0", null, DriverRebootBehavior.MayRequire);
    private static DriverSearch Scan(params DriverCandidate[] candidates) => new(candidates, false, false, OfficialWindowsUpdate: true);
    private static DriverIdentity Identity(DriverCandidate candidate) => new(candidate.Id, candidate.Revision);

    [Fact]
    public void Exact_plan_declines_stale_revision_and_exposes_conservative_impact()
    {
        var scan = Scan(Candidate, Candidate with { Revision = 8 });
        var plan = DriverUpdateService.PrepareExact(scan, [Identity(Candidate)], [Device]);
        Assert.Equal(7, Assert.Single(plan.Candidates).Revision);
        Assert.Equal("oem1.inf", Assert.Single(plan.BackupEligibleInf));
        Assert.True(plan.ImpactVerified);
        Assert.False(plan.ExecutorEnabled);
        Assert.Throws<ArgumentException>(() => DriverUpdateService.PrepareExact(scan, [new(Candidate.Id, 9)], [Device]));
        Assert.Throws<ArgumentException>(() => DriverUpdateService.PrepareExact(scan, [Identity(Candidate), new(Candidate.Id, 8)], [Device]));
        Assert.False(DriverUpdateService.PrepareExact(scan with { Partial = true }, [Identity(Candidate)], [Device]).ImpactVerified);
        Assert.False(DriverUpdateService.PrepareExact(scan with { OfficialWindowsUpdate = false }, [Identity(Candidate)], [Device]).ImpactVerified);
        Assert.False(DriverUpdateService.PrepareExact(scan, [Identity(Candidate)], []).ImpactVerified);
    }

    [Fact]
    public async Task Distribution_gate_precedes_confirmation_journal_and_platform()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var service = new DriverUpdateService(new WindowsDriverPlatform(false), root);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.InstallAsync(null!, _ => throw new Xunit.Sdk.XunitException("Unexpected confirmation"), CancellationToken.None));
        Assert.Throws<InvalidOperationException>(() => new WindowsDriverPlatform().InstallOfficial(Guid.NewGuid(), Candidate,
            () => throw new Xunit.Sdk.XunitException("Unexpected impact review"),
            () => throw new Xunit.Sdk.XunitException("Unexpected native checkpoint"), CancellationToken.None));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Changed_impact_and_declined_confirmation_never_execute_or_create_history()
    {
        using var fixture = new Fixture();
        var plan = fixture.Plan;
        var calls = 0;
        Assert.Null(fixture.Run(plan, [Device with { Version = "3" }], _ => { calls++; return true; }));
        Assert.Null(fixture.Run(plan, [Device], _ => { calls++; return false; }));
        Assert.Equal(1, calls);
        Assert.Empty(fixture.Executor.Read());
    }

    [Fact]
    public void Reboot_and_cancel_leave_remaining_updates_unstarted_and_survive_reopen()
    {
        using var fixture = new Fixture();
        var other = Candidate with { Id = Guid.NewGuid() };
        var plan = DriverUpdateService.PrepareExact(Scan(Candidate, other), [Identity(Candidate), Identity(other)], [Device]);
        using var cancellation = new CancellationTokenSource();
        var report = fixture.Run(plan, [Device], _ => true, (execution, candidate, checkpoint, _) =>
        {
            checkpoint();
            cancellation.Cancel();
            return new(Identity(candidate), candidate.Title, DriverInstallState.Succeeded, 2, 0, true);
        }, cancellation.Token)!;
        Assert.Collection(report.Items,
            first => { Assert.Equal(DriverInstallState.Succeeded, first.State); Assert.True(first.RestartRequired); },
            second => Assert.Equal(DriverInstallState.NotStarted, second.State));
        Assert.Equal(report.OperationId, Assert.Single(fixture.Reopen().Read()).OperationId);
    }

    [Fact]
    public void Interruption_is_persisted_and_exact_WUA_history_resolves_without_duplicates()
    {
        using var fixture = new Fixture();
        Assert.Throws<InvalidOperationException>(() => fixture.Run(fixture.Plan, [Device], _ => true,
            (_, _, checkpoint, _) => { checkpoint(); throw new InvalidOperationException("Lost native result"); }));
        var attempt = Assert.Single(fixture.Reopen().Read());
        Assert.Equal(DriverInstallState.Installing, Assert.Single(attempt.Items).State);
        var related = new DriverHistoryEntry(Candidate.Id, Candidate.Revision, Candidate.Title, DateTime.UtcNow, 1, 2, 0,
            DriverInstallExecutor.ClientId(attempt.OperationId), OfficialWindowsUpdate: true);
        var unrelated = related with { ClientApplicationId = "AutomaticUpdates" };
        var wrongRevision = related with { Revision = Candidate.Revision + 1 };
        var merged = DriverInstallExecutor.MergeHistory([related, unrelated, wrongRevision, related], [attempt]);
        Assert.Equal(3, merged.Count);
        Assert.Contains(merged, row => row.ExecutionState == DriverInstallState.Succeeded && row.Revision == Candidate.Revision);
        Assert.Contains(merged, row => row == unrelated);
        Assert.Contains(merged, row => row == wrongRevision);
        Assert.Single(DriverInstallExecutor.MergeHistory([related with { Operation = 2 },
            related with { OfficialWindowsUpdate = false }, related with { Date = attempt.StartedAt.AddMinutes(-5) }], [attempt]),
            row => row.ExecutionState == DriverInstallState.Installing);

        var blocked = fixture.Run(fixture.Plan, [Device], _ => true)!;
        Assert.Equal(Guid.Empty, blocked.OperationId);
        Assert.Equal(DriverInstallDetail.PreviousAttemptUnresolved, Assert.Single(blocked.Items).Detail);
        var next = fixture.Executor.Run(fixture.Plan, [Device], _ => true,
            (_, candidate, _, _) => DriverInstallItem.For(candidate, DriverInstallState.Rejected, DriverInstallDetail.RestartPending),
            () => [related], CancellationToken.None)!;
        Assert.NotEqual(Guid.Empty, next.OperationId);
        Assert.Equal(DriverInstallState.Succeeded, Assert.Single(fixture.Reopen().Read()
            .Single(row => row.OperationId == attempt.OperationId).Items).State);
    }

    [Fact]
    public async Task Driver_refresh_failure_clears_previous_inventory_plan_and_last_search()
    {
        var platform = new ReadPlatform();
        var model = new ViewModels.DriversViewModel(new DriverUpdateService(platform, ""));
        await model.Presentation.ReadInventoryCommand.ExecuteAsync(null);
        await model.Presentation.SearchCommand.ExecuteAsync(null);
        Assert.Single(model.Presentation.Updates).IsSelected = true;
        model.Presentation.PrepareCommand.Execute(null);
        Assert.NotNull(model.Plan);
        Assert.NotNull(model.LastSearchAt);

        platform.Fail = true;
        await model.Presentation.ReadInventoryCommand.ExecuteAsync(null);
        Assert.Empty(model.Installed);
        Assert.False(model.InventoryRead);
        Assert.Null(model.Plan);
        Assert.False(model.Presentation.PrepareCommand.CanExecute(null));
        await model.Presentation.SearchCommand.ExecuteAsync(null);
        Assert.Null(model.LastSearchAt);
        Assert.Equal("SearchFailed", model.Error);
    }

    [Fact]
    public void Native_trust_failure_is_not_projected_as_an_install_success()
    {
        const int trustFailure = unchecked((int)0x800B0109);
        Assert.Equal(DriverInstallState.TrustRejected, WindowsDriverPlatform.ClassifyResult(4, trustFailure));
        Assert.Equal(DriverInstallState.TrustRejected, WindowsDriverPlatform.ClassifyResult(2, trustFailure));
        Assert.Equal(DriverInstallState.Cancelled, WindowsDriverPlatform.ClassifyResult(5, 0));
        Assert.Equal(DriverInstallState.Partial, WindowsDriverPlatform.ClassifyResult(3, 0));
        Assert.Equal(DriverInstallState.Indeterminate, WindowsDriverPlatform.ClassifyResult(1, 0));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("wincore-driver-closure-").FullName;
        internal DriverInstallExecutor Executor => Reopen();
        internal DriverInstallExecutor Reopen() => new(new FunctionalStateStore(_root));
        internal DriverInstallPlan Plan => DriverUpdateService.PrepareExact(Scan(Candidate), [Identity(Candidate)], [Device]);

        internal DriverInstallAttempt? Run(DriverInstallPlan plan, IReadOnlyList<InstalledDriver> inventory,
            Func<DriverInstallPlan, bool> confirm, DriverInstallStep? execute = null, CancellationToken token = default) =>
            Executor.Run(plan, inventory, confirm, execute ??
                ((_, _, _, _) => throw new Xunit.Sdk.XunitException("Unexpected native execution")), () => [], token);

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    private sealed class ReadPlatform : IDriverPlatform
    {
        public bool CanExport => true;
        internal bool Fail { get; set; }
        public IReadOnlyList<InstalledDriver> Inventory(CancellationToken token) => Fail ? throw new IOException() : [Device];
        public DriverSearch Search(CancellationToken token) => Fail ? throw new IOException() : Scan(Candidate);
        public IReadOnlyList<DriverHistoryEntry> History(CancellationToken token) => [];
        public Task<bool> ExportAsync(string inf, string directory, CancellationToken token) => throw new NotSupportedException();
    }
}
