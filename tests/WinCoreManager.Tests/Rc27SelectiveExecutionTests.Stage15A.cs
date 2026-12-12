using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

// RC.27 Etapa 15A complementar: the no-KTM move route after the RegRenameKey removal. Application hives only, except the
// planted-link control (B03), which needs the real HKCU because application hives refuse to follow registry links.
// No test reproduces a bugcheck and none calls a key rename.
public sealed partial class Rc27SelectiveExecutionTests
{
    private static string Parked(Guid id) => $@"{FixtureParent}\WinCoreQuarantine-{id:N}";

    // E15A-M01: removal interrupted after creating the copy and before deleting the original.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stage15A_M01_InterruptedRemovalCopyIsDiscardableAndTheOriginalStays(bool full)
    {
        await WithMachineHive(async (hive, root) =>
        {
            var security = SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            var executor = MachineExecutor(registry: registry);
            executor.AfterBackupForTest = () => throw new SimulatedInterruption();
            await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [choice], [choice.Item]));
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            CopyValues(root, FixtureLeaf, Parked(receipt.Id), full);

            var reader = MachineExecutor(registry: registry);
            Assert.Equal(new SelectiveAssessment(ResidueBackupState.NotChanged, false, true, "Uninstaller.Backup.Detail.InterruptedCopy"),
                reader.Assess(receipt));
            Assert.False(reader.IsRecoverable(receipt));

            // What a consented discard does first: drop the copy, which holds nothing beyond the backup.
            var backup = SelectiveResidueExecution.ReadRegistryBackup(MachineJournal, receipt)!;
            registry.RemoveInterruptedCopy(receipt, backup, parkedSide: true, evidence => evidence != SelectiveLeafEvidence.Absent);
            Assert.Null(root.OpenSubKey(Parked(receipt.Id)));
            AssertLeafRestored(root, security);
            Assert.Equal(new SelectiveAssessment(ResidueBackupState.NotChanged, false, true, "Uninstaller.Backup.Detail.OriginalPreserved"),
                MachineExecutor(registry: registry).Assess(receipt));
        });
    }

    // E15A-M01 + B02 through the Backups surface: the stuck receipt becomes a discardable entry that says what the
    // backup lacks, and the discard removes WinCore's incomplete copy while the original key stays.
    [Fact]
    public async Task Stage15A_M01_BackupsDiscardResolvesTheInterruptedRemoval()
    {
        var parentPath = @"Software\WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        var leafPath = parentPath + @"\Leaf";
        try
        {
            var security = SeedLeaf(Registry.CurrentUser, leafPath);
            var data = Path.Combine(_env.Root, "Stage15ABackups");
            var journal = new SelectiveResidueJournal(Path.Combine(data, "Quarantine", "Selective"), null);
            var registry = new ResidueRegistryMutation(_env.Rules) { KtmUnavailableForTest = _ => true };
            var executor = new SelectiveResidueExecution(journal, _env.Rules, registry, _history, (_, _) => true)
            {
                AfterBackupForTest = () => throw new SimulatedInterruption(),
            };
            var choice = RegistryChoice(leafPath, null);
            await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [choice], [choice.Item]));
            var receipt = Assert.Single(new SelectiveResidueExecution(journal, _env.Rules, registry, _history, (_, _) => true).GetReceipts());
            var copy = $@"{parentPath}\WinCoreQuarantine-{receipt.Id:N}";
            CopyValues(Registry.CurrentUser, leafPath, copy, full: false);

            var inventory = new ResidueBackupInventory(new ResidueQuarantineService(Path.Combine(_env.Root, "Stage15ALegacy"),
                new FakeResidueRegistryReader(), new FakeResidueRegistryWriter(), _env.Rules), new FixtureSettings(data), _env.Rules);
            var entry = Assert.Single(inventory.Enumerate().Entries);
            Assert.Equal((ResidueBackupState.NotChanged, false, true), (entry.State, entry.CanRecover, entry.CanDiscard));
            Assert.Contains(LocalizationService.Source("Uninstaller.Backup.Detail.InterruptedCopy"), entry.Detail);
            Assert.Contains(LocalizationService.Source("Uninstaller.Backup.Detail.SaclNotRead"), entry.Detail);

            Assert.Equal(1, inventory.Discard([entry.Id]).Discarded);
            Assert.Null(Registry.CurrentUser.OpenSubKey(copy));
            Assert.Empty(inventory.Enumerate().Entries);
            AssertLeafRestored(Registry.CurrentUser, security, leafPath);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(parentPath, throwOnMissingSubKey: false); }
    }

    // E15A-M01, negative: a copy that holds data the backup lacks is neither reported as WinCore's nor deleted.
    [Fact]
    public async Task Stage15A_M01_CopyWithForeignDataIsKeptAndNotOffered()
    {
        await WithMachineHive(async (hive, root) =>
        {
            SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            var executor = MachineExecutor(registry: registry);
            executor.AfterBackupForTest = () => throw new SimulatedInterruption();
            await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [choice], [choice.Item]));
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            CopyValues(root, FixtureLeaf, Parked(receipt.Id), full: true);
            using (var copy = root.OpenSubKey(Parked(receipt.Id), writable: true)!) copy.SetValue("Foreign", "third-party");

            var assessment = MachineExecutor(registry: registry).Assess(receipt);
            Assert.NotEqual("Uninstaller.Backup.Detail.InterruptedCopy", assessment.Detail);
            Assert.False(assessment.CanDiscard);
            var backup = SelectiveResidueExecution.ReadRegistryBackup(MachineJournal, receipt)!;
            Assert.ThrowsAny<IOException>(() => registry.RemoveInterruptedCopy(receipt, backup, parkedSide: true,
                evidence => evidence != SelectiveLeafEvidence.Absent));
            using var kept = root.OpenSubKey(Parked(receipt.Id))!;
            Assert.Equal("third-party", kept.GetValue("Foreign"));
        });
    }

    // E15A-M01: recovery interrupted after creating the copy at the original name and before deleting the parked key.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stage15A_M01_InterruptedRecoveryCompletesWhenRecoveredAgain(bool full)
    {
        await WithMachineHive(async (hive, root) =>
        {
            var security = SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            Assert.True((await Run(MachineExecutor(registry: registry), [choice], [choice.Item])).IsFullSuccess);
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts()) with { State = SelectiveResidueState.Restoring };
            MachineJournal.Save(receipt);
            CopyValues(root, Parked(receipt.Id), FixtureLeaf, full);

            var reader = MachineExecutor(registry: registry);
            Assert.Equal(new SelectiveAssessment(ResidueBackupState.Available, true, false, "Uninstaller.Backup.Detail.InterruptedRestore"),
                reader.Assess(receipt));
            var result = reader.Restore(receipt.Id, default);
            Assert.True(result.Status == QuarantineRestoreStatus.Restored, result.Message);
            Assert.Equal(SelectiveResidueState.Restored, Assert.Single(reader.GetReceipts()).State);
            Assert.Null(root.OpenSubKey(Parked(receipt.Id)));
            AssertLeafRestored(root, security);
        });
    }

    // E15A-M01, negative: the original name holds data the backup lacks, so it is someone else's key, not the copy.
    [Fact]
    public async Task Stage15A_M01_RecoveryNeverReplacesAThirdPartyKeyAtTheOriginalName()
    {
        await WithMachineHive(async (hive, root) =>
        {
            SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            Assert.True((await Run(MachineExecutor(registry: registry), [choice], [choice.Item])).IsFullSuccess);
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts()) with { State = SelectiveResidueState.Restoring };
            MachineJournal.Save(receipt);
            using (var reinstall = root.CreateSubKey(FixtureLeaf)) reinstall.SetValue("Mode", "reinstalled");

            var reader = MachineExecutor(registry: registry);
            Assert.Equal(ResidueBackupState.Conflict, reader.Assess(receipt).State);
            Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, reader.Restore(receipt.Id, default).Status);
            using var untouched = root.OpenSubKey(FixtureLeaf)!;
            Assert.Equal("reinstalled", untouched.GetValue("Mode"));
            using var parked = root.OpenSubKey(Parked(receipt.Id));
            Assert.NotNull(parked);
        });
    }

    // E15A-M01: no-KTM recovery of a transacted removal interrupted while rebuilding the key under its quarantine name.
    [Fact]
    public async Task Stage15A_M01_InterruptedRebuildUnderQuarantineNameIsFinishedAndRecovered()
    {
        await WithMachineHive(async (hive, root) =>
        {
            var security = SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            Assert.True((await Run(MachineExecutor(registry: registry), [choice], [choice.Item])).IsFullSuccess);
            var removed = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            // The receipt a committed transacted removal leaves, then a no-KTM recovery that stopped mid-rebuild:
            // the key under the quarantine name holds only the first backed-up value.
            using (var parked = root.OpenSubKey(Parked(removed.Id), writable: true)!) parked.DeleteValue("Mode");
            long stamp;
            using (var parent = root.OpenSubKey(FixtureParent)!) stamp = WindowsResidueRegistry.QueryLeafInfo(parent.Handle, out _, out _);
            var receipt = removed with
            {
                State = SelectiveResidueState.Restoring, RegistryRenamed = true, RegistryMove = SelectiveRegistryMove.None,
                RegistryGuardStamp = stamp,
            };
            MachineJournal.Save(receipt);

            var reader = MachineExecutor(registry: registry);
            Assert.Equal(new SelectiveAssessment(ResidueBackupState.Pending, true, false, "Uninstaller.Backup.Detail.InterruptedRestore"),
                reader.Assess(receipt));
            var result = reader.Restore(receipt.Id, default);
            Assert.True(result.Status == QuarantineRestoreStatus.Restored, result.Message);
            Assert.Null(root.OpenSubKey(Parked(receipt.Id)));
            AssertLeafRestored(root, security);
        });
    }

    // E15A-B01: a write after the last verification and before the final check keeps the source; nothing moves.
    [Fact]
    public async Task Stage15A_B01_WriteSeenBeforeTheDeleteKeepsTheSourceWithIt()
    {
        await WithMachineHive(async (hive, root) =>
        {
            SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            registry.RegistryPhaseForTest = (phase, path) =>
            {
                if (phase != "verified" || path?.EndsWith(@"\Fixture\Leaf", StringComparison.OrdinalIgnoreCase) != true) return;
                using var writer = root.OpenSubKey(FixtureLeaf, writable: true)!;
                writer.SetValue("Late", "written while the copy was verified");
            };
            var report = await Run(MachineExecutor(registry: registry), [choice], [choice.Item]);
            Assert.False(report.IsFullSuccess);
            using var source = root.OpenSubKey(FixtureLeaf)!;
            Assert.Equal("written while the copy was verified", source.GetValue("Late"));
            Assert.Equal("fixture", source.GetValue("Mode"));
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            Assert.Null(root.OpenSubKey(Parked(receipt.Id)));
        });
    }

    // E15A-B01: a write that lands between the final check and the delete is reported, never silent.
    [Fact]
    public async Task Stage15A_B01_WriteRacingTheDeleteIsReportedAndTheVerifiedBackupStaysRecoverable()
    {
        await WithMachineHive(async (hive, root) =>
        {
            var security = SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            registry.RegistryPhaseForTest = (phase, path) =>
            {
                if (phase != "checked" || path?.EndsWith(@"\Fixture\Leaf", StringComparison.OrdinalIgnoreCase) != true) return;
                using var writer = root.OpenSubKey(FixtureLeaf, writable: true)!;
                writer.SetValue("Late", "lost with the source");
            };
            var report = await Run(MachineExecutor(registry: registry), [choice], [choice.Item]);
            Assert.False(report.IsFullSuccess);
            registry.RegistryPhaseForTest = null;
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            Assert.Equal((SelectiveResidueState.Inconclusive, SelectiveRegistryMove.Parked), (receipt.State, receipt.RegistryMove));
            Assert.Contains(LocalizationService.Source("Uninstaller.Selective.RegistryConcurrentWrite"), receipt.Message);
            Assert.Null(root.OpenSubKey(FixtureLeaf));

            var reader = MachineExecutor(registry: registry);
            Assert.True(reader.Assess(receipt).CanRecover);
            var restored = reader.Restore(receipt.Id, default);
            Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            AssertLeafRestored(root, security);
        });
    }

    // E15A-B01: a writer holding a handle to the source is told by Windows that the key is gone.
    [Fact]
    public async Task Stage15A_B01_WriterHoldingTheSourceHandleGetsAnErrorAfterTheMove()
    {
        await WithMachineHive(async (hive, root) =>
        {
            SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            using var writer = root.OpenSubKey(FixtureLeaf, writable: true)!;
            Assert.True((await Run(MachineExecutor(registry: registry), [choice], [choice.Item])).IsFullSuccess);
            Assert.ThrowsAny<IOException>(() => writer.SetValue("Late", "after the move"));
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            using var parked = root.OpenSubKey(Parked(receipt.Id))!;
            Assert.Null(parked.GetValue("Late"));
        });
    }

    // E15A-B02: class and volatility travel with the key; the backup says its audit SACL was not read.
    [Fact]
    public async Task Stage15A_B02_ClassAndVolatilitySurviveParkingAndRecovery()
    {
        await WithMachineHive(async (hive, root) =>
        {
            using (var parent = root.CreateSubKey(FixtureParent)) { }
            root.DeleteSubKey(FixtureLeaf, throwOnMissingSubKey: false);
            using (var parent = root.OpenSubKey(FixtureParent, writable: true)!)
            {
                Assert.Equal(0, Stage15ACreateKey(parent.Handle, "Leaf", 0, "WinCoreFixtureClass", 1, 0xF003F, 0, out var leaf, out _));
                using (leaf) { }
            }
            var security = SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            var report = await Run(MachineExecutor(registry: registry), [choice], [choice.Item]);
            Assert.True(report.IsFullSuccess, string.Join(" | ", report.Results.Select(r => r.Message)));
            Assert.Equal(LocalizationService.Source("Uninstaller.Selective.RegistryQuarantinedSaclNotRead"), Assert.Single(report.Results).Message);
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            var backup = SelectiveResidueExecution.ReadRegistryBackup(MachineJournal, receipt)!;
            Assert.Equal(new SelectiveRegistryKeyMetadata("WinCoreFixtureClass", true, SelectiveRegistrySacl.NotReadable),
                backup.Key! with { SystemAcl = null });
            Assert.False(backup.Key!.Complete);
            using (var parked = root.OpenSubKey(Parked(receipt.Id))!)
                Assert.Equal(("WinCoreFixtureClass", true), Shape(parked));

            var restored = MachineExecutor(registry: registry).Restore(receipt.Id, default);
            Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            AssertLeafRestored(root, security);
            using var original = root.OpenSubKey(FixtureLeaf)!;
            Assert.Equal(("WinCoreFixtureClass", true), Shape(original));
        });

        static (string? Class, bool Volatile) Shape(RegistryKey key)
        {
            var metadata = ResidueRegistryMutation.CaptureKeyMetadata(key.Handle);
            return (metadata.Class, metadata.Volatile);
        }
    }

    // E15A-B02, negative: a backup that holds a system ACL this context cannot write is refused, not restored without it.
    [Fact]
    public async Task Stage15A_B02_KnownSystemAclThatCannotBeWrittenRefusesTheRecovery()
    {
        await WithMachineHive(async (hive, root) =>
        {
            SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            Assert.True((await Run(MachineExecutor(registry: registry), [choice], [choice.Item])).IsFullSuccess);
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            var backup = SelectiveResidueExecution.ReadRegistryBackup(MachineJournal, receipt)!;
            // An audit SACL read by a context that held SeSecurityPrivilege: S:(AU;SA;KA;;;WD).
            var sacl = new System.Security.AccessControl.RawSecurityDescriptor("S:(AU;SA;KA;;;WD)");
            var bytes = new byte[sacl.BinaryLength];
            sacl.GetBinaryForm(bytes, 0);
            var payload = JsonSerializer.SerializeToUtf8Bytes(backup with { Key = backup.Key! with { Sacl = SelectiveRegistrySacl.Captured, SystemAcl = bytes } });
            File.WriteAllBytes(MachineJournal.Payload(receipt.Id), payload);
            receipt = receipt with { Integrity = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)) };
            MachineJournal.Save(receipt);

            var result = MachineExecutor(registry: registry).Restore(receipt.Id, default);
            Assert.NotEqual(QuarantineRestoreStatus.Restored, result.Status);
            Assert.Null(root.OpenSubKey(FixtureLeaf));
            using var parked = root.OpenSubKey(Parked(receipt.Id))!;
            Assert.Equal("fixture", parked.GetValue("Mode"));
        });
    }

    // E15A-B03: a link planted on the destination name sends the creation elsewhere; nothing is written there.
    [Fact]
    public async Task Stage15A_B03_LinkPlantedOnTheDestinationReceivesNoDataAndIsRefused()
    {
        var parentPath = @"Software\WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        var leafPath = parentPath + @"\Leaf";
        string? planted = null;
        try
        {
            var security = SeedLeaf(Registry.CurrentUser, leafPath);
            var choice = RegistryChoice(leafPath, null);
            var registry = new ResidueRegistryMutation(_env.Rules) { KtmUnavailableForTest = _ => true };
            int? valuesWhenRemoved = null;
            registry.RegistryPhaseForTest = (phase, path) =>
            {
                if (phase == "destination-free" && path is not null)
                {
                    planted = path;
                    using var target = Registry.CurrentUser.OpenSubKey(parentPath)!;
                    PlantLink(target.Handle, path[(path.LastIndexOf('\\') + 1)..], WindowsStartupRunRegistryPath(target) + @"\Elsewhere");
                }
                if (phase == "verified" && path?.EndsWith(@"\Elsewhere", StringComparison.OrdinalIgnoreCase) == true)
                {
                    using var redirected = Registry.CurrentUser.OpenSubKey(parentPath + @"\Elsewhere")!;
                    valuesWhenRemoved = redirected.ValueCount;
                }
            };
            var report = await Run(new SelectiveResidueExecution(Journal, _env.Rules, registry, _history, (_, _) => true),
                [choice], [choice.Item]);
            Assert.NotNull(planted);
            DeleteLink(parentPath + "\\" + planted![(planted.LastIndexOf('\\') + 1)..]);
            planted = null;
            Assert.False(report.IsFullSuccess);
            Assert.Equal(0, valuesWhenRemoved);
            Assert.Null(Registry.CurrentUser.OpenSubKey(parentPath + @"\Elsewhere"));
            AssertLeafRestored(Registry.CurrentUser, security, leafPath);
        }
        finally
        {
            if (planted is not null) DeleteLink(parentPath + "\\" + planted[(planted.LastIndexOf('\\') + 1)..]);
            Registry.CurrentUser.DeleteSubKeyTree(parentPath, throwOnMissingSubKey: false);
        }

        static string WindowsStartupRunRegistryPath(RegistryKey key) =>
            WinCoreManager.Services.Startup.WindowsStartupRunRegistry.KeyPath(key.Handle) ?? throw new IOException();
    }

    private static void CopyValues(RegistryKey root, string from, string to, bool full)
    {
        using var source = root.OpenSubKey(from)!;
        using var copy = root.CreateSubKey(to);
        foreach (var name in source.GetValueNames().Order(StringComparer.OrdinalIgnoreCase).Take(full ? int.MaxValue : 1))
            copy.SetValue(name, source.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!, source.GetValueKind(name));
    }

    private static void PlantLink(SafeRegistryHandle parent, string name, string target)
    {
        const int createLink = 0x2, keyCreateLink = 0x20, keyAll = 0xF003F, regLink = 6;
        Assert.Equal(0, Stage15ACreateKey(parent, name, 0, null, createLink, keyAll | keyCreateLink, 0, out var link, out _));
        using (link)
        {
            var bytes = Encoding.Unicode.GetBytes(target);
            Assert.Equal(0, Stage15ASetValue(link, "SymbolicLinkValue", 0, regLink, bytes, bytes.Length));
        }
    }

    // A link key is deleted through a handle opened on the link itself, never through its target.
    private static void DeleteLink(string path)
    {
        using var hkcu = new SafeRegistryHandle(new IntPtr(unchecked((int)0x80000001)), ownsHandle: false);
        if (Stage15AOpenKey(hkcu, path, 8, 0x10000 | 0x20019, out var link) != 0) { link.Dispose(); return; }
        using (link) _ = Stage15ADeleteKey(link);
    }

    [DllImport("advapi32.dll", EntryPoint = "RegCreateKeyExW", CharSet = CharSet.Unicode)]
    private static extern int Stage15ACreateKey(SafeRegistryHandle parent, string name, int reserved, string? keyClass, int options,
        int access, nint security, out SafeRegistryHandle key, out int disposition);

    [DllImport("advapi32.dll", EntryPoint = "RegSetValueExW", CharSet = CharSet.Unicode)]
    private static extern int Stage15ASetValue(SafeRegistryHandle key, string name, int reserved, int type, byte[] data, int size);

    [DllImport("advapi32.dll", EntryPoint = "RegOpenKeyExW", CharSet = CharSet.Unicode)]
    private static extern int Stage15AOpenKey(SafeRegistryHandle key, string name, int options, int access, out SafeRegistryHandle result);

    [DllImport("ntdll.dll", EntryPoint = "NtDeleteKey")]
    private static extern int Stage15ADeleteKey(SafeRegistryHandle key);
}
