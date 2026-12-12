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

public sealed partial class Rc27SelectiveExecutionTests
{
    private static string Parked(Guid id) => $@"{FixtureParent}\WinCoreQuarantine-{id:N}";

    // E15A-M01: removal interrupted after creating the copy and before deleting the original.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stage15A_M01_InterruptedRemovalCopyAndOriginalArePreserved(bool full)
    {
        await WithMachineHive(async (hive, root) =>
        {
            var security = SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            var executor = MachineExecutor(registry: registry);
            executor.AfterBackupForTest = () => throw new SimulatedInterruption();
            await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [choice], [choice.Item]));
            var receipt = MarkLegacy(MachineJournal, Assert.Single(MachineExecutor(registry: registry).GetReceipts()));
            CopyValues(root, FixtureLeaf, Parked(receipt.Id), full);

            var reader = MachineExecutor(registry: registry);
            Assert.Equal(new SelectiveAssessment(ResidueBackupState.NotChanged, false, false, "Uninstaller.Backup.Detail.LegacyCopyRetained"),
                reader.Assess(receipt));
            Assert.False(reader.IsRecoverable(receipt));

            using var parked = root.OpenSubKey(Parked(receipt.Id));
            Assert.NotNull(parked);
            Assert.True(File.Exists(MachineJournal.Payload(receipt.Id)));
            AssertLeafRestored(root, security, retained: Parked(receipt.Id).Split('\\')[^1]);
        });
    }

    [Fact]
    public async Task Stage15A_M01_BackupsRefusesToDiscardAnUnprovenCopy()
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
            var receipt = MarkLegacy(journal, Assert.Single(executor.GetReceipts()));
            var copy = $@"{parentPath}\WinCoreQuarantine-{receipt.Id:N}";
            CopyValues(Registry.CurrentUser, leafPath, copy, full: false);

            var inventory = new ResidueBackupInventory(new ResidueQuarantineService(Path.Combine(_env.Root, "Stage15ALegacy"),
                new FakeResidueRegistryReader(), new FakeResidueRegistryWriter(), _env.Rules), new FixtureSettings(data), _env.Rules);
            var entry = Assert.Single(inventory.Enumerate().Entries);
            Assert.Equal((ResidueBackupState.NotChanged, false, false), (entry.State, entry.CanRecover, entry.CanDiscard));
            Assert.Contains(LocalizationService.Source("Uninstaller.Backup.Detail.LegacyCopyRetained"), entry.Detail);
            Assert.Contains(LocalizationService.Source("Uninstaller.Backup.Detail.SaclNotRead"), entry.Detail);

            Assert.Equal(0, inventory.Discard([entry.Id]).Discarded);
            using var retained = Registry.CurrentUser.OpenSubKey(copy);
            Assert.NotNull(retained);
            Assert.Single(inventory.Enumerate().Entries);
            AssertLeafRestored(Registry.CurrentUser, security, leafPath, copy.Split('\\')[^1]);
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
            var receipt = MarkLegacy(MachineJournal, Assert.Single(MachineExecutor(registry: registry).GetReceipts()));
            CopyValues(root, FixtureLeaf, Parked(receipt.Id), full: true);
            using (var copy = root.OpenSubKey(Parked(receipt.Id), writable: true)!) copy.SetValue("Foreign", "third-party");

            var assessment = MachineExecutor(registry: registry).Assess(receipt);
            Assert.Equal("Uninstaller.Backup.Detail.ParkedChanged", assessment.Detail);
            Assert.False(assessment.CanDiscard);
            using var kept = root.OpenSubKey(Parked(receipt.Id))!;
            Assert.Equal("third-party", kept.GetValue("Foreign"));
        });
    }

    // E15A-M01: recovery interrupted after creating the copy at the original name and before deleting the parked key.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stage15A_M01_InterruptedRecoveryReconcilesCompleteCopyAndPreservesPartialCopy(bool full)
    {
        await WithMachineHive(async (hive, root) =>
        {
            var security = SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            var receipt = (await SeedLegacyParked(root, choice, registry)) with { State = SelectiveResidueState.Restoring };
            MachineJournal.Save(receipt);
            CopyValues(root, Parked(receipt.Id), FixtureLeaf, full);

            var reader = MachineExecutor(registry: registry);
            Assert.Equal(full ? ResidueBackupState.Recovered : ResidueBackupState.Conflict, reader.Assess(receipt).State);
            Assert.False(reader.Assess(receipt).CanDiscard);
            var result = reader.Restore(receipt.Id, default);
            Assert.Equal(full ? QuarantineRestoreStatus.Restored : QuarantineRestoreStatus.ConflictDestinationExists, result.Status);
            Assert.Equal(full ? SelectiveResidueState.Restored : SelectiveResidueState.Restoring, Assert.Single(reader.GetReceipts()).State);
            using var retained = root.OpenSubKey(Parked(receipt.Id));
            Assert.NotNull(retained);
            if (full)
                AssertLeafRestored(root, security, retained: Parked(receipt.Id).Split('\\')[^1]);
            else
            {
                using var partial = root.OpenSubKey(FixtureLeaf)!;
                Assert.Single(partial.GetValueNames());
            }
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
            var receipt = (await SeedLegacyParked(root, choice, registry)) with { State = SelectiveResidueState.Restoring };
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
    public async Task Stage15A_M01_InterruptedRebuildUnderQuarantineNameWaitsForKtm()
    {
        await WithMachineHive(async (hive, root) =>
        {
            SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            var removed = await SeedLegacyParked(root, choice, registry);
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
            Assert.Equal(new SelectiveAssessment(ResidueBackupState.Pending, true, false, "Uninstaller.Backup.Detail.RegistryRecoveryNeedsKtm"),
                reader.Assess(receipt));
            var result = reader.Restore(receipt.Id, default);
            Assert.Equal(QuarantineRestoreStatus.Failed, result.Status);
            Assert.Equal(LocalizationService.Source("Uninstaller.Selective.RegistryRecoveryNeedsKtm"), result.Message);
            Assert.Null(root.OpenSubKey(FixtureLeaf));
            using var pending = root.OpenSubKey(Parked(receipt.Id))!;
            Assert.Null(pending.GetValue("Mode"));
        });
    }

    [Fact]
    public async Task Stage15B_B01_BackupOnlyPreservesWritesThroughAHandleOpenedBeforeTheOperation()
    {
        await WithMachineHive(async (hive, root) =>
        {
            SeedLeaf(root);
            var choice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
            var registry = new ResidueRegistryMutation(_env.Rules, hive) { KtmUnavailableForTest = _ => true };
            var executor = MachineExecutor(registry: registry);
            using var writer = root.OpenSubKey(FixtureLeaf, writable: true)!;
            executor.AfterBackupForTest = () => writer.SetValue("Mode", "after backup");
            var report = await Run(executor, [choice], [choice.Item]);

            Assert.Equal(1, report.SkippedCount);
            Assert.Equal(LocalizationService.Source("Uninstaller.Selective.RegistryBackupOnly"), Assert.Single(report.Results).Message);
            var receipt = Assert.Single(executor.GetReceipts());
            Assert.Equal((SelectiveResidueState.Blocked, false, SelectiveRegistryMove.None),
                (receipt.State, receipt.RegistryRenamed, receipt.RegistryMove));
            var backup = Assert.IsType<SelectiveRegistryBackup>(SelectiveResidueExecution.ReadRegistryBackup(MachineJournal, receipt));
            Assert.DoesNotContain(backup.Values, value => value.Name == "Later");
            Assert.Null(root.OpenSubKey(Parked(receipt.Id)));
            Assert.Equal("after backup", writer.GetValue("Mode"));
            writer.SetValue("Later", "handle still usable");
            using var source = root.OpenSubKey(FixtureLeaf)!;
            Assert.Equal("handle still usable", source.GetValue("Later"));
        });
    }

    [HkcuKtmFact]
    public async Task Stage15B_B01_KtmLossAfterStagingKeepsSourceAndTheSingleVerifiedBackup()
    {
        var parent = @"Software\WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        var path = parent + @"\Leaf";
        try
        {
            var security = SeedLeaf(Registry.CurrentUser, path);
            var choice = RegistryChoice(path, null);
            var checkedBackup = false;
            var registry = new ResidueRegistryMutation(_env.Rules)
            {
                KtmUnavailableForTest = phase =>
                {
                    if (phase != "commit") return false;
                    var receipt = Assert.Single(Journal.ReadReceipts());
                    Assert.Throws<IOException>(() => File.Delete(Journal.Payload(receipt.Id)));
                    checkedBackup = true;
                    return true;
                },
            };
            var executor = new SelectiveResidueExecution(Journal, _env.Rules, registry, _history, (_, _) => true);
            var report = await Run(executor, [choice], [choice.Item]);
            Assert.True(checkedBackup);
            Assert.Equal(1, report.SkippedCount);
            var blocked = Assert.Single(executor.GetReceipts());
            Assert.Equal(SelectiveResidueState.Blocked, blocked.State);
            Assert.NotNull(SelectiveResidueExecution.ReadRegistryBackup(Journal, blocked));
            AssertLeafRestored(Registry.CurrentUser, security, path);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(parent, throwOnMissingSubKey: false); }
    }

    [HkcuKtmFact]
    public async Task Stage15B_B01_TransactionalRemovalPreservesWritesBeforeStagingAndBeforeCommit()
    {
        var parent = @"Software\WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        try
        {
            foreach (var phaseToWrite in new[] { "mutate", "commit" })
            {
                var path = parent + "\\" + phaseToWrite;
                SeedLeaf(Registry.CurrentUser, path);
                var choice = RegistryChoice(path, null);
                using var writer = Registry.CurrentUser.OpenSubKey(path, writable: true)!;
                var wrote = false;
                var attempted = false;
                var registry = new ResidueRegistryMutation(_env.Rules)
                {
                    KtmUnavailableForTest = phase =>
                    {
                        if (phase != phaseToWrite) return false;
                        attempted = true;
                        try { writer.SetValue("Mode", "concurrent"); wrote = true; }
                        catch (IOException) { } // TxR may refuse a conflicting ordinary write.
                        return false;
                    },
                };
                var executor = new SelectiveResidueExecution(Journal, _env.Rules, registry, _history, (_, _) => true);
                var report = await Run(executor, [choice], [choice.Item]);
                Assert.True(attempted);
                if (wrote)
                {
                    Assert.False(report.IsFullSuccess);
                    using var source = Registry.CurrentUser.OpenSubKey(path)!;
                    Assert.Equal("concurrent", source.GetValue("Mode"));
                }
                else
                    Assert.True(report.IsFullSuccess, Assert.Single(report.Results).Message);
            }
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(parent, throwOnMissingSubKey: false); }
    }

    [Fact]
    public async Task Stage15A_B02_BackupOnlyPreservesClassVolatilityAndSecurity()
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
            Assert.Equal(1, report.SkippedCount);
            var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
            var backup = SelectiveResidueExecution.ReadRegistryBackup(MachineJournal, receipt)!;
            Assert.Equal(new SelectiveRegistryKeyMetadata("WinCoreFixtureClass", true, SelectiveRegistrySacl.NotReadable),
                backup.Key! with { SystemAcl = null });
            Assert.False(backup.Key!.Complete);
            Assert.Null(root.OpenSubKey(Parked(receipt.Id)));
            AssertLeafRestored(root, security);
            using var original = root.OpenSubKey(FixtureLeaf)!;
            Assert.Equal(("WinCoreFixtureClass", true), Shape(original));
            Assert.Equal(ResidueRegistryMutation.ReadSecurity(original.Handle), backup.Security);
        });

        static (string? Class, bool Volatile) Shape(RegistryKey key)
        {
            var metadata = ResidueRegistryMutation.CaptureKeyMetadata(key.Handle);
            return (metadata.Class, metadata.Volatile);
        }
    }

    [HkcuKtmFact]
    public async Task Stage15B_B02_TransactionalRecoveryPreservesClassAndBothVolatilityModes()
    {
        var parentPath = @"Software\WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        try
        {
            using var parent = Registry.CurrentUser.CreateSubKey(parentPath);
            foreach (var option in new[] { 0, 1 })
            {
                Assert.Equal(0, Stage15ACreateKey(parent.Handle, "Leaf", 0, "WinCoreFixtureClass", option, 0xF003F, 0,
                    out var nativeKey, out _));
                nativeKey.Dispose();
                var leafPath = parentPath + @"\Leaf";
                var security = SeedLeaf(Registry.CurrentUser, leafPath);
                var choice = RegistryChoice(leafPath, null);
                var executor = new SelectiveResidueExecution(Journal, _env.Rules, new ResidueRegistryMutation(_env.Rules), _history, (_, _) => true);
                var result = await Run(executor, [choice], [choice.Item]);
                Assert.True(result.IsFullSuccess, Assert.Single(result.Results).Message);
                var receipt = Assert.Single(executor.GetReceipts(), receipt => receipt.State == SelectiveResidueState.Removed);
                var restored = executor.Restore(receipt.Id, default);
                Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
                using (var recovered = Registry.CurrentUser.OpenSubKey(leafPath)!)
                {
                    var metadata = ResidueRegistryMutation.CaptureKeyMetadata(recovered.Handle);
                    Assert.Equal(("WinCoreFixtureClass", option == 1), (metadata.Class, metadata.Volatile));
                }
                AssertLeafRestored(Registry.CurrentUser, security, leafPath);
                Registry.CurrentUser.DeleteSubKey(leafPath);
            }
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(parentPath, throwOnMissingSubKey: false); }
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
            var receipt = await SeedLegacyParked(root, choice, registry);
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

    [Fact]
    public async Task Stage15A_B03_RedirectedSourceIsRefusedWithoutWritingToLinkTarget()
    {
        var parentPath = @"Software\WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        var leafPath = parentPath + @"\Leaf";
        var targetPath = parentPath + @"\Elsewhere";
        var planted = false;
        try
        {
            SeedLeaf(Registry.CurrentUser, leafPath);
            var choice = RegistryChoice(leafPath, null);
            Registry.CurrentUser.DeleteSubKey(leafPath);
            SeedLeaf(Registry.CurrentUser, targetPath);
            using (var parent = Registry.CurrentUser.OpenSubKey(parentPath)!)
            {
                var resolved = WinCoreManager.Services.Startup.WindowsStartupRunRegistry.KeyPath(parent.Handle);
                PlantLink(parent.Handle, "Leaf", resolved + @"\Elsewhere");
                planted = true;
            }
            var registry = new ResidueRegistryMutation(_env.Rules) { KtmUnavailableForTest = _ => true };
            var executor = new SelectiveResidueExecution(Journal, _env.Rules, registry, _history, (_, _) => true);
            var report = await Run(executor, [choice], [choice.Item]);
            Assert.False(report.IsFullSuccess);
            Assert.Null(Assert.Single(executor.GetReceipts()).Integrity);
            using var target = Registry.CurrentUser.OpenSubKey(targetPath)!;
            Assert.Equal("fixture", target.GetValue("Mode"));
            Assert.Equal(2, target.ValueCount);
        }
        finally
        {
            if (planted) DeleteLink(leafPath);
            Registry.CurrentUser.DeleteSubKeyTree(parentPath, throwOnMissingSubKey: false);
        }
    }

    private static SelectiveResidueReceipt MarkLegacy(SelectiveResidueJournal journal, SelectiveResidueReceipt receipt)
    {
        receipt = receipt with { RegistryRenamed = true };
        journal.Save(receipt);
        return receipt;
    }

    private async Task<SelectiveResidueReceipt> SeedLegacyParked(RegistryKey root, ReviewedResidueSelection choice,
        ResidueRegistryMutation registry)
    {
        var executor = MachineExecutor(registry: registry);
        Assert.Equal(1, (await Run(executor, [choice], [choice.Item])).SkippedCount);
        var receipt = Assert.Single(executor.GetReceipts()) with
        {
            State = SelectiveResidueState.Removed, RegistryRenamed = true, RegistryMove = SelectiveRegistryMove.Parked,
        };
        MachineJournal.Save(receipt);
        CopyValues(root, FixtureLeaf, Parked(receipt.Id), full: true);
        root.DeleteSubKey(FixtureLeaf);
        return receipt;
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
