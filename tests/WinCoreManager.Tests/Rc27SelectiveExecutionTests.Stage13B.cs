using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

/// <summary>
/// Native KTM control: runs only when the per-user hive accepts registry transactions now. KTM can switch between
/// available and 6801 within a boot (E11-I01); the 6801 routes are covered deterministically by fault injection.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class HkcuKtmFactAttribute : FactAttribute
{
    public HkcuKtmFactAttribute()
    {
        var root = Registry.CurrentUser;
        using var transaction = WindowsStartupRunRegistry.Begin();
        var status = WindowsStartupRunRegistry.RegOpenKeyTransactedW(root.Handle, "Software", 0, 0x20019, out var key, transaction, 0);
        key.Dispose();
        if (status != 0)
            Skip = $"KTM unavailable on HKCU now (RegOpenKeyTransactedW {status}); the transacted route needs native qualification.";
    }
}

// RC.27 Etapa 13B: registry verification without KTM, reconciliation and partial states (E11-A02, M01, B01, B02, B05, I01).
public sealed partial class Rc27SelectiveExecutionTests
{
    private const string FixtureParent = @"SOFTWARE\WOW6432Node\Fixture";
    private const string FixtureLeaf = FixtureParent + @"\Leaf";

    [Fact]
    public async Task Stage13B_A02_MoveRouteProvesRemovalAndRecoveryWithoutRegRenameKey()
    {
        await WithMachineHive(async (hive, root) =>
        {
            var security = SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            // Forced 6801 keeps the branch deterministic. The application hive keeps the test off the real HKCU.
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            var report = await Run(MachineExecutor(registry: registry), [choice], [choice.Item]);
            Assert.True(report.IsFullSuccess, string.Join(" | ", report.Results.Select(r => r.Message)));

            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            Assert.Equal((SelectiveResidueState.Removed, true, SelectiveRegistryMove.Parked),
                (receipt.State, receipt.RegistryRenamed, receipt.RegistryMove));
            Assert.Null(root.OpenSubKey(FixtureLeaf));
            using (var parent = root.OpenSubKey(FixtureParent)!)
                Assert.Equal("WinCoreQuarantine-" + receipt.Id.ToString("N"), Assert.Single(parent.GetSubKeyNames()));
            Assert.Equal(ResidueBackupState.Available, MachineExecutor(registry: registry).Assess(receipt).State);

            var restored = MachineExecutor(registry: registry).Restore(receipt.Id, default);
            Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            var final = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            Assert.Equal((SelectiveResidueState.Restored, SelectiveRegistryMove.Original), (final.State, final.RegistryMove));
            AssertLeafRestored(root, security);
        });
    }

    [Fact]
    public async Task Stage13B_A02_ForcedKtmUnavailabilityBlocksValueBeforeConsentAndWithoutMutation()
    {
        await WithMachineHive(async (hive, root) =>
        {
            using (var values = root.CreateSubKey(FixtureParent))
            {
                values.SetValue("Path", @"%ProgramFiles%\Fixture\app.exe", RegistryValueKind.ExpandString);
                values.SetValue("Canary", 17, RegistryValueKind.DWord);
            }
            SeedLeaf(root);
            var value = MachineRegistryChoice(root, "Fixture", "Path");
            var leaf = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            var executor = MachineExecutor(registry: registry);
            Assert.Equal("Uninstaller.Selective.RegistryValueNeedsKtm", executor.UnsupportedReason(value.Item, _target));
            Assert.Null(executor.UnsupportedReason(leaf.Item, _target));

            // The value is refused without blocking the independent leaf.
            var report = await Run(executor, [value, leaf], [value.Item, leaf.Item]);
            Assert.Equal((1, 1, 0), (report.SuccessCount, report.SkippedCount, report.FailureCount));
            using (var preserved = root.OpenSubKey(FixtureParent)!)
            {
                Assert.Equal(RegistryValueKind.ExpandString, preserved.GetValueKind("Path"));
                Assert.Equal(17, preserved.GetValue("Canary"));
            }
            var blocked = Assert.Single(executor.GetReceipts(), r => r.Category == ResidueCategory.RegistryValue);
            Assert.Equal(SelectiveResidueState.Blocked, blocked.State);
            Assert.Equal(new SelectiveAssessment(ResidueBackupState.NotChanged, false, true), executor.Assess(blocked));
        });
    }

    // Rebuilding under the quarantine name writes the key's security, which an application hive refuses by design
    // (all its keys share one descriptor), so this control uses a disposable per-user key.
    [Theory]
    [InlineData("free")]
    [InlineData("recreated")]
    [InlineData("interrupted-after-final-rename")]
    public async Task Stage13B_A02_TransactedRemovalRecoversWhenKtmBecomesUnavailable(string scenario)
    {
        var parentPath = @"Software\WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        var leafPath = parentPath + @"\Leaf";
        try
        {
            var security = SeedLeaf(Registry.CurrentUser, leafPath);
            var choice = RegistryChoice(leafPath, null);
            var registry = new ResidueRegistryMutation(_env.Rules) { KtmUnavailableForTest = _ => true };
            SelectiveResidueExecution Create() => new(Journal, _env.Rules, registry, _history, (_, _) => true);
            Assert.True((await Run(Create(), [choice], [choice.Item])).IsFullSuccess);
            // Rebuild the receipt a committed transaction leaves (no quarantine key, parent stamp recorded), as if
            // KTM had been available for the removal and became unavailable before the recovery.
            var removed = Assert.Single(Create().GetReceipts());
            long stamp;
            using (var parent = Registry.CurrentUser.OpenSubKey(parentPath, writable: true)!)
            {
                parent.DeleteSubKey("WinCoreQuarantine-" + removed.Id.ToString("N"));
                stamp = WindowsResidueRegistry.QueryLeafInfo(parent.Handle, out _, out _);
            }
            Journal.Save(removed with { RegistryRenamed = false, RegistryMove = SelectiveRegistryMove.None, RegistryGuardStamp = stamp });

            if (scenario == "recreated")
            {
                using (var reinstall = Registry.CurrentUser.CreateSubKey(leafPath)) reinstall.SetValue("Mode", "reinstalled");
                Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, Create().Restore(removed.Id, default).Status);
                using var untouched = Registry.CurrentUser.OpenSubKey(leafPath)!;
                Assert.Equal(new[] { "Mode" }, untouched.GetValueNames());
                Assert.Equal("reinstalled", untouched.GetValue("Mode"));
                using var parent = Registry.CurrentUser.OpenSubKey(parentPath)!;
                Assert.Equal(new[] { "Leaf" }, parent.GetSubKeyNames());
                return;
            }
            if (scenario == "interrupted-after-final-rename")
            {
                registry.AfterRegistryRenameForTest = () => throw new SimulatedInterruption();
                Assert.Throws<SimulatedInterruption>(() => Create().Restore(removed.Id, default));
                registry.AfterRegistryRenameForTest = null;
                var interrupted = Assert.Single(Create().GetReceipts());
                Assert.Equal((SelectiveResidueState.Restoring, SelectiveRegistryMove.Original), (interrupted.State, interrupted.RegistryMove));
                Assert.Equal(ResidueBackupState.Recovered, Create().Assess(interrupted).State);
            }

            var restored = Create().Restore(removed.Id, default);
            Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            var final = Assert.Single(Create().GetReceipts());
            Assert.Equal((SelectiveResidueState.Restored, true), (final.State, final.RegistryRenamed));
            AssertLeafRestored(Registry.CurrentUser, security, leafPath);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(parentPath, throwOnMissingSubKey: false); }
    }

    [Theory]
    [InlineData("legacy-inconclusive-parked")]
    [InlineData("legacy-inconclusive-original-present")]
    [InlineData("restoring-original-present")]
    [InlineData("recreated-original")]
    [InlineData("parked-changed")]
    [InlineData("both-missing")]
    [InlineData("interrupted-before-rename")]
    [InlineData("interrupted-after-rename")]
    public async Task Stage13B_B01_RenameReceiptsReconcileFromCurrentEvidence(string scenario)
    {
        await WithMachineHive(async (hive, root) =>
        {
            var security = SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            var executor = MachineExecutor(registry: registry);
            if (scenario == "interrupted-before-rename")
                executor.AfterBackupForTest = () => throw new SimulatedInterruption();
            if (scenario == "interrupted-after-rename")
                registry.AfterRegistryRenameForTest = () => throw new SimulatedInterruption();
            if (scenario.StartsWith("interrupted", StringComparison.Ordinal))
                await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [choice], [choice.Item]));
            else
                Assert.True((await Run(executor, [choice], [choice.Item])).IsFullSuccess);
            registry.AfterRegistryRenameForTest = null;

            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            var parked = $@"{FixtureParent}\WinCoreQuarantine-{receipt.Id:N}";
            switch (scenario)
            {
                case "legacy-inconclusive-parked":
                    receipt = Persist(receipt with { State = SelectiveResidueState.Inconclusive, RegistryMove = SelectiveRegistryMove.None });
                    break;
                case "legacy-inconclusive-original-present" or "restoring-original-present":
                    // Move the parked copy back without RegRenameKey (it bugchecked build 26300).
                    using (var from = root.OpenSubKey(parked)!)
                    using (var to = root.CreateSubKey(FixtureLeaf))
                        foreach (var name in from.GetValueNames())
                            to.SetValue(name, from.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!,
                                from.GetValueKind(name));
                    root.DeleteSubKey(parked);
                    receipt = Persist(receipt with
                    {
                        State = scenario == "restoring-original-present" ? SelectiveResidueState.Restoring : SelectiveResidueState.Inconclusive,
                        RegistryMove = SelectiveRegistryMove.None,
                    });
                    break;
                case "recreated-original":
                    using (var reinstall = root.CreateSubKey(FixtureLeaf)) reinstall.SetValue("Mode", "reinstalled");
                    break;
                case "parked-changed":
                    using (var key = root.OpenSubKey(parked, writable: true)!) key.SetValue("Mode", "edited");
                    break;
                case "both-missing":
                    root.DeleteSubKey(parked);
                    break;
            }

            var (state, recoverable, discardable, detail) = scenario switch
            {
                "legacy-inconclusive-parked" => (ResidueBackupState.Available, true, false, "Uninstaller.Backup.Detail.Reconciled"),
                "legacy-inconclusive-original-present" => (ResidueBackupState.Inconclusive, false, false, "Uninstaller.Backup.Detail.OriginalPresentUnproven"),
                "restoring-original-present" => (ResidueBackupState.Recovered, true, true, "Uninstaller.Backup.Detail.Reconciled"),
                "recreated-original" => (ResidueBackupState.Conflict, false, false, "Uninstaller.Backup.Detail.Conflict"),
                "parked-changed" => (ResidueBackupState.Inconclusive, false, false, "Uninstaller.Backup.Detail.ParkedChanged"),
                "both-missing" => (ResidueBackupState.Inconclusive, false, false, "Uninstaller.Backup.Detail.Missing"),
                "interrupted-before-rename" => (ResidueBackupState.NotChanged, false, true, "Uninstaller.Backup.Detail.OriginalPreserved"),
                _ => (ResidueBackupState.Available, true, false, "Uninstaller.Backup.Detail.Reconciled"),
            };
            var reader = MachineExecutor(registry: registry);
            Assert.Equal(new SelectiveAssessment(state, recoverable, discardable, detail), reader.Assess(receipt));
            // The recovery list shows what can be recovered and, to report it, a conflict.
            Assert.Equal(recoverable || state == ResidueBackupState.Conflict, reader.IsRecoverable(receipt));
            Assert.True(File.Exists(MachineJournal.Payload(receipt.Id)));

            var result = reader.Restore(receipt.Id, default);
            switch (scenario)
            {
                case "legacy-inconclusive-parked" or "interrupted-after-rename" or "restoring-original-present":
                    Assert.True(result.Status == QuarantineRestoreStatus.Restored, result.Message);
                    Assert.Equal(SelectiveResidueState.Restored, Assert.Single(reader.GetReceipts()).State);
                    AssertLeafRestored(root, security);
                    break;
                case "recreated-original":
                    Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, result.Status);
                    using (var reinstall = root.OpenSubKey(FixtureLeaf)!) Assert.Equal("reinstalled", reinstall.GetValue("Mode"));
                    using (var copy = root.OpenSubKey(parked)!) Assert.Equal("fixture", copy.GetValue("Mode"));
                    break;
                case "parked-changed":
                    Assert.Equal(QuarantineRestoreStatus.Failed, result.Status);
                    Assert.Null(root.OpenSubKey(FixtureLeaf));
                    using (var copy = root.OpenSubKey(parked)!) Assert.Equal("edited", copy.GetValue("Mode"));
                    break;
                default:
                    Assert.Equal(QuarantineRestoreStatus.Failed, result.Status);
                    Assert.Equal(receipt.State, Assert.Single(reader.GetReceipts()).State);
                    break;
            }
        });

        SelectiveResidueReceipt Persist(SelectiveResidueReceipt receipt)
        {
            MachineJournal.Save(receipt);
            return receipt;
        }
    }

    [Fact]
    public async Task Stage13B_B02_EditAfterRenameIsReportedAsChangedContentAndPreserved()
    {
        await WithMachineHive(async (hive, root) =>
        {
            SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            // The source is already deleted; a writer can only still reach the parked copy.
            registry.AfterRegistryRenameForTest = () =>
            {
                using var siblings = root.OpenSubKey(FixtureParent, writable: true)!;
                using var parkedCopy = siblings.OpenSubKey(
                    Assert.Single(siblings.GetSubKeyNames(), name => name.StartsWith("WinCoreQuarantine-", StringComparison.Ordinal)), writable: true)!;
                parkedCopy.SetValue("Mode", "concurrent");
            };
            var report = await Run(MachineExecutor(registry: registry), [choice], [choice.Item]);
            Assert.Equal(1, report.InconclusiveCount);
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            Assert.Equal((SelectiveResidueState.Inconclusive, SelectiveRegistryMove.Parked), (receipt.State, receipt.RegistryMove));
            // The diagnostic names the cause: content changed after the rename, not an unreadable key.
            Assert.Contains(Localization.LocalizationService.Source("Message.TheItemSContentsOrIdentityChangedSince"), receipt.Message);
            Assert.Equal(ResidueBackupState.Inconclusive, MachineExecutor(registry: registry).Assess(receipt).State);
            using var copy = root.OpenSubKey($@"{FixtureParent}\WinCoreQuarantine-{receipt.Id:N}")!;
            Assert.Equal("concurrent", copy.GetValue("Mode"));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stage13B_M01_CancelledTreeIsPartialOrUnchangedInResultHistoryAndBackups(bool afterMutation)
    {
        var (folder, files, items) = TreeFixture(_env.Local);
        var data = Path.Combine(_env.Root, "Stage13BData");
        var journal = new SelectiveResidueJournal(Path.Combine(data, "Quarantine", "Selective"), null);
        SelectiveResidueExecution Create() => new(journal, _env.Rules, new ResidueRegistryMutation(_env.Rules), _history, (_, _) => true);
        var executor = Create();
        using var cts = new CancellationTokenSource();
        if (afterMutation) executor.AfterFileMoveForTest = cts.Cancel;
        else executor.AfterBackupForTest = cts.Cancel;

        var report = await executor.ExecuteAsync([folder], Review(items), NoLegacy, _ => { }, cts.Token);

        var result = Assert.Single(report.Results);
        var top = Assert.Single(executor.GetReceipts());
        var members = executor.GetReceipts(includeTreeMembers: true).Where(r => r.TreeId == top.Id).ToArray();
        var inventory = new ResidueBackupInventory(new ResidueQuarantineService(Path.Combine(_env.Root, "Stage13BLegacy"),
            new FakeResidueRegistryReader(), new FakeResidueRegistryWriter(), _env.Rules), new FixtureSettings(data), _env.Rules);
        var entry = Assert.Single(inventory.Enumerate().Entries, e => e.Id == $"selective:user:{top.Id:N}");
        Assert.True(report.WasCancelledByUser);
        // Every member ends in a settled state: removed with backup or preserved untouched.
        Assert.All(members, m => Assert.Contains(m.State, new[] { SelectiveResidueState.Removed, SelectiveResidueState.Canceled }));
        if (!afterMutation)
        {
            Assert.Equal(ResidueCleanupItemOutcome.SkippedCancelled, result.Outcome);
            Assert.Equal(HistoryStatus.Cancelled, _history.Records.Last().Status);
            Assert.Equal(SelectiveResidueState.Canceled, top.State);
            Assert.All(files, f => Assert.True(File.Exists(f.Item.Location)));
            Assert.Equal((ResidueBackupState.NotChanged, false, true), (entry.State, entry.CanRecover, entry.CanDiscard));
            Assert.False(executor.IsRecoverable(top));
            return;
        }

        Assert.Equal(ResidueCleanupItemOutcome.PartiallyRemoved, result.Outcome);
        Assert.Equal((1, 0), (report.PartialCount, report.FailureCount));
        Assert.Equal(HistoryStatus.Interrupted, _history.Records.Last().Status);
        Assert.Equal(SelectiveResidueState.PartiallyRemoved, top.State);
        Assert.Equal(1, members.Count(m => m.State == SelectiveResidueState.Removed));
        Assert.Equal(1, files.Count(f => !File.Exists(f.Item.Location)));
        Assert.Equal((ResidueBackupState.Partial, true, true), (entry.State, entry.CanRecover, entry.CanDiscard));
        Assert.Contains("1", entry.Detail);
        Assert.True(Create().IsRecoverable(top));
        Assert.Equal(entry.State, Create().Assess(top).State);

        var restored = Create().Restore(top.Id, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.All(files, f => Assert.True(File.Exists(f.Item.Location)));
        Assert.Equal(ResidueBackupState.Recovered,
            Assert.Single(inventory.Enumerate().Entries, e => e.Id == $"selective:user:{top.Id:N}").State);
    }

    [Fact]
    public async Task Stage13B_M01_PartialAndFullTreeRecoveryAgreeAcrossSurfaces()
    {
        var (folder, files, items) = TreeFixture(_env.Local);
        var data = Path.Combine(_env.Root, "Stage13BRecovery");
        var journal = new SelectiveResidueJournal(Path.Combine(data, "Quarantine", "Selective"), null);
        SelectiveResidueExecution Create() => new(journal, _env.Rules, new ResidueRegistryMutation(_env.Rules), _history, (_, _) => true);
        Assert.True((await Create().ExecuteAsync([folder], Review(items), NoLegacy, _ => { }, default)).IsFullSuccess);
        var top = Assert.Single(Create().GetReceipts());
        var inventory = new ResidueBackupInventory(new ResidueQuarantineService(Path.Combine(_env.Root, "Stage13BLegacy2"),
            new FakeResidueRegistryReader(), new FakeResidueRegistryWriter(), _env.Rules), new FixtureSettings(data), _env.Rules);
        ResidueBackupEntry Entry() => Assert.Single(inventory.Enumerate().Entries);
        Assert.Equal((ResidueBackupState.Available, true), (Entry().State, Entry().CanRecover));

        // One backup is held open by another process: the recovery returns the others and keeps that one pending.
        var held = Assert.Single(Create().GetReceipts(includeTreeMembers: true), r => r.Path == files[1].Item.Location);
        using (new FileStream(journal.Payload(held), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.NotEqual(QuarantineRestoreStatus.Restored, Create().Restore(top.Id, default).Status);
        Assert.True(File.Exists(files[0].Item.Location));
        Assert.False(File.Exists(files[1].Item.Location));
        Assert.Equal((ResidueBackupState.Partial, true, false), (Entry().State, Entry().CanRecover, Entry().CanDiscard));
        Assert.True(Create().IsRecoverable(Assert.Single(Create().GetReceipts())));

        var restored = Create().Restore(top.Id, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.All(files, f => Assert.True(File.Exists(f.Item.Location)));
        Assert.Equal((ResidueBackupState.Recovered, false, true), (Entry().State, Entry().CanRecover, Entry().CanDiscard));
    }

    [HkcuKtmFact]
    public async Task Stage13B_I01_NativeKtmRemovalHandlesCommitOutcomeAndRecoversAfterKtmLoss()
    {
        var path = @"Software\WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        // Use distinct guard keys. Rebuilding a child changes the last-write stamp of its parent.
        var leafPath = path + @"\LeafOwner\Leaf";
        var valuePath = path + @"\ValueOwner";
        try
        {
            using (var fixture = Registry.CurrentUser.CreateSubKey(leafPath))
                fixture.SetValue("Mode", "fixture");
            using (var fixture = Registry.CurrentUser.CreateSubKey(valuePath))
                fixture.SetValue("Path", @"C:\Fixture\App.exe");
            var registry = new ResidueRegistryMutation(_env.Rules)
            {
                // The commit happens and then reports an error: the Registry itself shows that it applied.
                KtmUnavailableForTest = phase => phase == "committed",
            };
            var executor = new SelectiveResidueExecution(Journal, _env.Rules, registry, _history, (_, _) => true);
            var value = RegistryChoice(valuePath, "Path");
            var leaf = RegistryChoice(leafPath, null);
            var report = await Run(executor, [value, leaf], [value.Item, leaf.Item]);
            Assert.True(report.IsFullSuccess, string.Join(" | ", report.Results.Select(r => r.Message)));
            Assert.All(executor.GetReceipts(), r => Assert.False(r.RegistryRenamed));

            // KTM becomes unavailable before recovery: the key is rebuilt under its quarantine name and moved back;
            // the value keeps its transaction requirement and stays recoverable later.
            registry.KtmUnavailableForTest = _ => true;
            var leafReceipt = Assert.Single(executor.GetReceipts(), r => r.Category == ResidueCategory.RegistryKey);
            var restored = executor.Restore(leafReceipt.Id, default);
            Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            using (var recovered = Registry.CurrentUser.OpenSubKey(leafPath)!)
                Assert.Equal("fixture", recovered.GetValue("Mode"));
            var valueReceipt = Assert.Single(executor.GetReceipts(), r => r.Category == ResidueCategory.RegistryValue);
            Assert.Equal(QuarantineRestoreStatus.Failed, executor.Restore(valueReceipt.Id, default).Status);
            Assert.Equal(SelectiveResidueState.Removed, Assert.Single(executor.GetReceipts(), r => r.Id == valueReceipt.Id).State);
            registry.KtmUnavailableForTest = null;
            var value2 = executor.Restore(valueReceipt.Id, default);
            Assert.True(value2.Status == QuarantineRestoreStatus.Restored, value2.Message);
            using var valueOwner = Registry.CurrentUser.OpenSubKey(valuePath)!;
            Assert.Equal(@"C:\Fixture\App.exe", valueOwner.GetValue("Path"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
    }

    private async Task WithMachineHive(Func<SafeRegistryHandle, RegistryKey, Task> body)
    {
        var directory = Directory.CreateTempSubdirectory("wincore-13b-hive-").FullName;
        try
        {
            Assert.Equal(0, RegLoadAppKeyW(Path.Combine(directory, "machine.hive"), out var hive, 0xF003F, 1, 0));
            using (hive)
            using (var root = RegistryKey.FromHandle(new SafeRegistryHandle(hive.DangerousGetHandle(), ownsHandle: false)))
            {
                using (root.CreateSubKey(@"SOFTWARE\Fixture\Leaf")) { }
                await body(hive, root);
                // The same logical name in the 64-bit view is a distinct object and is never touched.
                using var otherView = root.OpenSubKey(@"SOFTWARE\Fixture\Leaf")!;
                Assert.Empty(otherView.GetValueNames());
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static byte[] SeedLeaf(RegistryKey root, string leafPath = FixtureLeaf)
    {
        using var leaf = root.CreateSubKey(leafPath);
        leaf.SetValue("Mode", "fixture");
        leaf.SetValue("Expanded", @"%ProgramFiles%\Fixture", RegistryValueKind.ExpandString);
        return leaf.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner | AccessControlSections.Group)
            .GetSecurityDescriptorBinaryForm();
    }

    private static void AssertLeafRestored(RegistryKey root, byte[] security, string leafPath = FixtureLeaf)
    {
        using var leaf = root.OpenSubKey(leafPath)!;
        Assert.Equal("fixture", leaf.GetValue("Mode"));
        Assert.Equal(RegistryValueKind.ExpandString, leaf.GetValueKind("Expanded"));
        Assert.Equal(@"%ProgramFiles%\Fixture", leaf.GetValue("Expanded", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
        Assert.Equal(security, leaf.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner |
            AccessControlSections.Group).GetSecurityDescriptorBinaryForm());
        using var parent = root.OpenSubKey(leafPath[..leafPath.LastIndexOf('\\')])!;
        Assert.Equal(new[] { "Leaf" }, parent.GetSubKeyNames());
    }

    // NtRenameKey bugchecked Windows build 26300 (0x3B in nt!CmpKeySecurityIncrementReferenceCount, 2026-12-11).
    // Neither the app nor the tests may import a key rename again.
    [Fact]
    public void Stage13B_NoAssemblyImportsRegistryKeyRename()
    {
        var imports = new[] { typeof(ResidueRegistryMutation).Assembly, typeof(Rc27SelectiveExecutionTests).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Select(method => method.GetCustomAttribute<DllImportAttribute>() is { } import ? import.EntryPoint ?? method.Name : null)
            .ToArray();
        Assert.Contains("NtDeleteKey", imports);
        Assert.DoesNotContain(imports, name => name is "RegRenameKey" or "NtRenameKey" or "ZwRenameKey");
    }
}
