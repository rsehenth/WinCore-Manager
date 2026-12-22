using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

// Stage 07B. The elevated machine route runs here with a standard token: the journal and evidence trust the
// fixture owner through explicit test seams, and HKLM is replaced by an application hive. UAC, the real HKLM and the
// Administrators-only storage are qualified natively in the isolated VM protocol documented in post-rc26-etapa07b.md.
public sealed partial class Rc27SelectiveExecutionTests
{
    private SelectiveResidueJournal MachineJournal => new(Path.Combine(_env.Root, "MachineJournal"), null, machine: true)
    {
        TrustCurrentUserForTest = true,
    };

    private SelectiveResidueExecution MachineExecutor(bool attested = true, ResidueRegistryMutation? registry = null) =>
        new(MachineJournal, _env.Rules, registry ?? new ResidueRegistryMutation(_env.Rules), _history, (_, _) => true,
            elevated: true, machineEvidence: _ => attested);

    [Fact]
    public async Task ElevatedMachineRouteMovesAndRestoresProgramFilesAndProgramDataFilesWithoutOverwriting()
    {
        var programFiles = FileChoice("machine.dll", parentRoot: _env.ProgramFiles);
        var programData = FileChoice("settings.bin", parentRoot: _env.ProgramData);
        var canary = Path.Combine(Path.GetDirectoryName(programFiles.Item.Location)!, "canary.dll");
        File.WriteAllText(canary, "canary");
        var executor = MachineExecutor();
        Assert.Null(executor.UnsupportedReason(programFiles.Item, _target));

        var report = await Run(executor, [programFiles, programData], [programFiles.Item, programData.Item]);
        Assert.True(report.IsFullSuccess, string.Join(" | ", report.Results.Select(r => r.Message)));
        Assert.False(File.Exists(programFiles.Item.Location));
        Assert.False(File.Exists(programData.Item.Location));
        Assert.Equal("canary", File.ReadAllText(canary));

        var reopened = MachineExecutor();
        var receipts = reopened.GetReceipts();
        Assert.Equal(2, receipts.Count);
        Assert.All(receipts, receipt => Assert.True(reopened.IsRecoverable(receipt)));
        Assert.Empty(Executor().GetReceipts());
        var receipt = Assert.Single(receipts, r => r.Path == programFiles.Item.Location);
        File.WriteAllText(programFiles.Item.Location, "reinstalled");
        Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, reopened.Restore(receipt.Id, default).Status);
        Assert.Equal("reinstalled", File.ReadAllText(programFiles.Item.Location));
        File.Delete(programFiles.Item.Location);
        Assert.Equal(QuarantineRestoreStatus.Restored, reopened.Restore(receipt.Id, default).Status);
        Assert.Equal("machine.dll", File.ReadAllText(programFiles.Item.Location));
        // The standard instance can neither list nor restore a machine receipt.
        Assert.False(Executor().IsRecoverable(Assert.Single(reopened.GetReceipts(), r => r.Path == programData.Item.Location)));
    }

    [Fact]
    public async Task MachineItemsWithoutProtectedEvidenceStayInPlace()
    {
        var choice = FileChoice("unattested.dll", parentRoot: _env.ProgramFilesX86);
        var executor = MachineExecutor(attested: false);
        Assert.Equal("Uninstaller.Selective.MachineEvidence", executor.UnsupportedReason(choice.Item, _target));
        var report = await Run(executor, [choice], [choice.Item]);
        Assert.Equal(1, report.SkippedCount);
        Assert.Equal("unattested.dll", File.ReadAllText(choice.Item.Location));
        Assert.Equal(SelectiveResidueState.Blocked, Assert.Single(executor.GetReceipts()).State);
    }

    [Fact]
    public async Task ElevatedDualStoreSessionCleansAndRestoresProfileAndMachineItemsInSeparateStores()
    {
        var profile = FileChoice("roaming-config.json", parentRoot: _env.Roaming);
        var machine = FileChoice("machine.dll", parentRoot: _env.ProgramFiles);
        var userStore = Journal;
        var elevated = new SelectiveResidueExecution(MachineJournal, _env.Rules, new ResidueRegistryMutation(_env.Rules),
            _history, (_, _) => true, elevated: true, machineEvidence: _ => true, userJournal: userStore);

        Assert.Null(elevated.UnsupportedReason(profile.Item, _target));
        Assert.Null(elevated.UnsupportedReason(machine.Item, _target));

        var report = await Run(elevated, [profile, machine], [profile.Item, machine.Item]);
        Assert.True(report.IsFullSuccess, string.Join(" | ", report.Results.Select(r => r.Message)));
        Assert.False(File.Exists(profile.Item.Location));
        Assert.False(File.Exists(machine.Item.Location));

        // Machine receipt stays exclusively in the machine store; profile receipt stays exclusively in the user store.
        var machineReceipt = Assert.Single(MachineJournal.GetReceipts());
        var profileReceipt = Assert.Single(userStore.GetReceipts());
        Assert.Equal(machine.Item.Location, machineReceipt.Path);
        Assert.Equal(profile.Item.Location, profileReceipt.Path);
        Assert.Equal(2, elevated.GetReceipts().Count);

        // A standard session can see and restore the profile receipt, never the machine receipt.
        var standard = Executor();
        Assert.Single(standard.GetReceipts(), r => r.Id == profileReceipt.Id);
        Assert.False(standard.IsRecoverable(machineReceipt));
        Assert.Equal(QuarantineRestoreStatus.Restored, standard.Restore(profileReceipt.Id, default).Status);
        Assert.Equal("roaming-config.json", File.ReadAllText(profile.Item.Location));

        // The elevated session restores the machine receipt cleanly.
        Assert.Equal(QuarantineRestoreStatus.Restored, elevated.Restore(machineReceipt.Id, default).Status);
        Assert.Equal("machine.dll", File.ReadAllText(machine.Item.Location));
    }

    // The user store is writable by a standard token, so its receipts carry no authority over machine locations.
    [Fact]
    public async Task ForgedUserReceiptsNeverDriveTheElevatedSessionOutsideTheProfile()
    {
        const string unverified = "Message.TheOperationFailedOrCouldNotBeVerified";
        var profile = FileChoice("profile.dll", parentRoot: _env.Roaming);
        var machineFolder = Directory.CreateDirectory(Path.Combine(_env.ProgramFiles, "Victim")).FullName;
        var userStore = Journal;
        var elevated = new SelectiveResidueExecution(MachineJournal, _env.Rules, new ResidueRegistryMutation(_env.Rules),
            _history, (_, _) => true, elevated: true, machineEvidence: _ => true, userJournal: userStore);
        Assert.True((await Run(elevated, [profile], [profile.Item])).IsFullSuccess);
        var genuine = Assert.Single(userStore.GetReceipts());
        var operation = genuine with
        {
            Id = Guid.NewGuid(), Path = _env.Root, Category = ResidueCategory.Folder, Tree = true,
        };
        // Same payload and metadata as the genuine receipt; only the destination is edited.
        var member = genuine with
        {
            TreeId = operation.Id, Path = Path.Combine(machineFolder, "profile.dll"),
            ParentIdentity = ResidueFileGuard.ReadRecoveryIdentity(machineFolder, directory: true),
        };
        var alias = genuine with
        {
            Id = Guid.NewGuid(), Path = @"HKLM\SOFTWARE\Fixture", Category = ResidueCategory.RegistryKey,
            PhysicalRegistryPath = @"\REGISTRY\MACHINE\SOFTWARE\Fixture", RegistryGuardStamp = 1,
        };
        using (userStore.Acquire())
        {
            userStore.Save(operation, first: true);
            userStore.Save(member);
            userStore.Save(alias, first: true);
        }

        var tree = elevated.Restore(operation.Id, default);
        Assert.False(File.Exists(member.Path), tree.Message);
        Assert.Equal(QuarantineRestoreStatus.Failed, tree.Status);
        var registry = elevated.Restore(alias.Id, default);
        Assert.Equal(QuarantineRestoreStatus.Failed, registry.Status);
        Assert.Equal(WinCoreManager.Localization.LocalizationService.Source(unverified), registry.Message);

        // The untouched receipt still restores the profile item.
        using (userStore.Acquire()) userStore.Save(genuine);
        Assert.Equal(QuarantineRestoreStatus.Restored, elevated.Restore(genuine.Id, default).Status);
        Assert.True(File.Exists(profile.Item.Location));
    }

    [Fact]
    public async Task EachModeRejectsTheOtherModesItems()
    {
        var profile = FileChoice("profile.dll");
        var machine = FileChoice("machine.dll", parentRoot: _env.ProgramFiles);
        var elevated = MachineExecutor();
        Assert.Equal("Uninstaller.Selective.ElevatedUserScope", elevated.UnsupportedReason(profile.Item, _target));
        Assert.Equal("Uninstaller.Selective.MachineElevation", Executor().UnsupportedReason(machine.Item, _target));
        var legacy = new ReviewedResidueSelection(_target, FileChoice("legacy.dll").Item.Investigation!.ToReviewItem(policy: null), true);
        var report = await Run(elevated, [profile, legacy], [profile.Item, legacy.Item]);
        Assert.Equal(2, report.SkippedCount);
        Assert.Equal("profile.dll", File.ReadAllText(profile.Item.Location));
        Assert.Equal("legacy.dll", File.ReadAllText(legacy.Item.Location));
        // A machine journal used by a standard process, or a user journal used elevated, is refused as well.
        var mismatched = new SelectiveResidueExecution(Journal, _env.Rules, new ResidueRegistryMutation(_env.Rules), _history,
            (_, _) => true, elevated: true, machineEvidence: _ => true);
        Assert.Equal("Uninstaller.Selective.MachineElevation", mismatched.UnsupportedReason(machine.Item, _target));
        report = await Run(mismatched, [machine], [machine.Item]);
        Assert.Equal(1, report.SkippedCount);
        Assert.Equal("machine.dll", File.ReadAllText(machine.Item.Location));
    }

    [Fact]
    public void MachineStoresRefuseDirectoriesAStandardTokenControls()
    {
        var journal = new SelectiveResidueJournal(Path.Combine(_env.Root, "Untrusted", "Selective"), null, machine: true);
        Directory.CreateDirectory(Path.Combine(_env.Root, "Untrusted"));
        Assert.Throws<UnauthorizedAccessException>(() => journal.Acquire().Dispose());
        Assert.Throws<UnauthorizedAccessException>(() => new SelectiveResidueExecution(journal, _env.Rules,
            new ResidueRegistryMutation(_env.Rules), _history, (_, _) => true, elevated: true).GetReceipts());
        var evidence = new MachineResidueEvidence(Path.Combine(_env.Root, "Untrusted", "Evidence"));
        Assert.False(evidence.Attest(Snapshot("Fixture"), DateTimeOffset.UtcNow));
        Assert.False(evidence.IsAttested(Snapshot("Fixture")));
    }

    [Fact]
    public void EvidenceRecordBindsTheExactSnapshot()
    {
        var directory = Path.Combine(_env.Root, "Evidence");
        var evidence = new MachineResidueEvidence(directory) { TrustCurrentUserForTest = true };
        var snapshot = Snapshot("Fixture");
        Assert.False(evidence.IsAttested(snapshot));
        Assert.True(evidence.Attest(snapshot, DateTimeOffset.UtcNow));
        Assert.True(evidence.IsAttested(snapshot));
        Assert.False(evidence.IsAttested(snapshot with { Name = "Other product" }));
        Assert.False(evidence.IsAttested(snapshot with
        {
            Observations = [new(ResidueIdentitySource.InstallLocation, ResidueIdentityKind.Directory, @"C:\Program Files\Other")],
        }));
        Assert.False(evidence.IsAttested(Snapshot("Fixture")));

        File.WriteAllText(Path.Combine(directory, $"{snapshot.Id:N}.evidence"), new string('0', 64));
        Assert.False(evidence.IsAttested(snapshot));
    }

    [Fact]
    public void SnapshotStoreRecordsEvidenceOnlyWhenTheMachineStoreAcceptsIt()
    {
        var evidence = new MachineResidueEvidence(Path.Combine(_env.Root, "Evidence")) { TrustCurrentUserForTest = true };
        var store = new ResidueIdentitySnapshotStore(Path.Combine(_env.Root, "Snapshots"), machineEvidence: evidence);
        var snapshot = Snapshot("Fixture");
        Assert.True(store.Save(snapshot));
        Assert.True(evidence.IsAttested(snapshot));
        Assert.True(evidence.IsAttested(store.Load(snapshot.Id)));

        var refused = new MachineResidueEvidence(Path.Combine(_env.Root, "Refused"));
        var other = Snapshot("Fixture");
        Assert.True(new ResidueIdentitySnapshotStore(Path.Combine(_env.Root, "Snapshots"), machineEvidence: refused).Save(other));
        Assert.False(evidence.IsAttested(other));
    }

    [Theory]
    [InlineData(@"SOFTWARE\Vendor", @"\REGISTRY\MACHINE\SOFTWARE\Vendor", @"SOFTWARE\Vendor")]
    [InlineData(@"SOFTWARE\Vendor", @"\REGISTRY\MACHINE\SOFTWARE\WOW6432Node\Vendor", @"SOFTWARE\WOW6432Node\Vendor")]
    [InlineData(@"Software\Vendor\Leaf", @"\REGISTRY\MACHINE\SOFTWARE\Wow6432Node\Vendor\Leaf", @"SOFTWARE\Wow6432Node\Vendor\Leaf")]
    [InlineData(@"SOFTWARE\Vendor", @"\REGISTRY\MACHINE\SOFTWARE\Other", null)]
    [InlineData(@"SOFTWARE\Vendor", @"\REGISTRY\USER\S-1-5-21-1\SOFTWARE\Vendor", null)]
    [InlineData(@"SYSTEM\Vendor", @"\REGISTRY\MACHINE\SYSTEM\WOW6432Node\Vendor", null)]
    [InlineData(@"SOFTWARE\Vendor", null, null)]
    public void MachineRegistryPathsAcceptOnlyIdentityAndSoftwareRedirection(string path, string? physical, string? expected) =>
        Assert.Equal(expected, ResidueRegistryMutation.MachinePhysicalPath(path, physical));

    [Fact]
    public async Task MachineRegistryValueAndLeafUseThePhysicalRedirectedKeyAndRestoreWithoutOverwriting()
    {
        var directory = Directory.CreateTempSubdirectory("wincore-07b-hive-").FullName;
        try
        {
            Assert.Equal(0, RegLoadAppKeyW(Path.Combine(directory, "machine.hive"), out var hive, 0xF003F, 1, 0));
            using (hive)
            using (var root = RegistryKey.FromHandle(new SafeRegistryHandle(hive.DangerousGetHandle(), ownsHandle: false)))
            {
                using (var values = root.CreateSubKey(@"SOFTWARE\WOW6432Node\Fixture"))
                {
                    values.SetValue("Path", @"C:\Program Files (x86)\Fixture\app.exe", RegistryValueKind.ExpandString);
                    values.SetValue("Canary", 17, RegistryValueKind.DWord);
                }
                using (var leaf = root.CreateSubKey(@"SOFTWARE\WOW6432Node\Fixture\Leaf"))
                    leaf.SetValue("Mode", "fixture");
                using (root.CreateSubKey(@"SOFTWARE\Fixture"))
                {
                    // Same logical name in the 64-bit view: a distinct object that must stay untouched.
                }

                var ktm = ProbeKtm(hive, @"SOFTWARE\WOW6432Node\Fixture");
                Assert.True(ktm is 0 or 6801, $"Unexpected KTM probe result {ktm}.");
                var value = MachineRegistryChoice(root, @"Fixture", "Path");
                var leafChoice = MachineRegistryChoice(root, @"Fixture\Leaf", null);
                var registry = new ResidueRegistryMutation(_env.Rules, hive);
                var executor = MachineExecutor(registry: registry);
                // The restriction is visible before consent when KTM is unavailable (E11-A02).
                Assert.Equal(ktm == 6801 ? "Uninstaller.Selective.RegistryValueNeedsKtm" : null, executor.UnsupportedReason(value.Item, _target));
                var report = await Run(executor, [value, leafChoice], [value.Item, leafChoice.Item]);
                if (ktm == 6801)
                {
                    Assert.Equal((0, 2, 0), (report.SuccessCount, report.SkippedCount, report.FailureCount));
                    using var preserved = root.OpenSubKey(@"SOFTWARE\WOW6432Node\Fixture")!;
                    Assert.Equal(RegistryValueKind.ExpandString, preserved.GetValueKind("Path"));
                    Assert.Equal(17, preserved.GetValue("Canary"));
                    using var original = preserved.OpenSubKey("Leaf")!;
                    Assert.Equal("fixture", original.GetValue("Mode"));
                    using var otherView = root.OpenSubKey(@"SOFTWARE\Fixture")!;
                    Assert.Empty(otherView.GetSubKeyNames());
                    Assert.Empty(otherView.GetValueNames());

                    var uncommitted = Assert.Single(executor.GetReceipts(), r => r.Category == ResidueCategory.RegistryValue);
                    Assert.Equal(SelectiveResidueState.Blocked, uncommitted.State);
                    Assert.False(File.Exists(MachineJournal.Payload(uncommitted.Id)));
                    var backedUp = Assert.Single(executor.GetReceipts(), r => r.Category == ResidueCategory.RegistryKey);
                    Assert.Equal((SelectiveResidueState.Blocked, false), (backedUp.State, backedUp.RegistryRenamed));
                    Assert.Equal(@"\REGISTRY\MACHINE\SOFTWARE\WOW6432Node\Fixture\Leaf", backedUp.PhysicalRegistryPath);
                    var payload = Assert.IsType<SelectiveRegistryBackup>(SelectiveResidueExecution.ReadRegistryBackup(MachineJournal, backedUp));
                    var mode = Assert.Single(payload.Values);
                    Assert.Equal(("Mode", 1), (mode.Name, mode.Type));
                    Assert.Equal(ResidueRegistryMutation.ReadSecurity(original.Handle), payload.Security);
                    Assert.Equal(QuarantineRestoreStatus.Failed, executor.Restore(backedUp.Id, default).Status);
                    return;
                }
                Assert.True(report.IsFullSuccess, string.Join(" | ", report.Results.Select(r => r.Message)));
                using (var after = root.OpenSubKey(@"SOFTWARE\WOW6432Node\Fixture")!)
                {
                    Assert.Null(after.GetValue("Path"));
                    Assert.Equal(17, after.GetValue("Canary"));
                    Assert.Null(after.OpenSubKey("Leaf"));
                }
                Assert.NotNull(root.OpenSubKey(@"SOFTWARE\Fixture"));

                var receipts = executor.GetReceipts();
                var valueReceipt = Assert.Single(receipts, r => r.Category == ResidueCategory.RegistryValue);
                var leafReceipt = Assert.Single(receipts, r => r.Category == ResidueCategory.RegistryKey);
                Assert.Equal(@"\REGISTRY\MACHINE\SOFTWARE\WOW6432Node\Fixture", valueReceipt.PhysicalRegistryPath);
                Assert.True(executor.IsRecoverable(valueReceipt));
                // A profile-mode executor cannot restore a machine receipt even if it reads one.
                Assert.Equal(QuarantineRestoreStatus.Failed, Executor().Restore(valueReceipt.Id, default).Status);

                using (var occupied = root.OpenSubKey(@"SOFTWARE\WOW6432Node\Fixture", writable: true)!)
                    occupied.SetValue("Path", "replacement");
                Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, executor.Restore(valueReceipt.Id, default).Status);
                using (var occupied = root.OpenSubKey(@"SOFTWARE\WOW6432Node\Fixture", writable: true)!)
                {
                    Assert.Equal("replacement", occupied.GetValue("Path"));
                    occupied.DeleteValue("Path");
                }
                var restoredLeaf = executor.Restore(leafReceipt.Id, default);
                Assert.True(restoredLeaf.Status == QuarantineRestoreStatus.Restored, restoredLeaf.Message);
                var restoredValue = MachineExecutor(registry: registry).Restore(valueReceipt.Id, default);
                Assert.True(restoredValue.Status == QuarantineRestoreStatus.Restored, restoredValue.Message);
                using var recovered = root.OpenSubKey(@"SOFTWARE\WOW6432Node\Fixture")!;
                Assert.Equal(RegistryValueKind.ExpandString, recovered.GetValueKind("Path"));
                Assert.Equal(@"C:\Program Files (x86)\Fixture\app.exe",
                    recovered.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
                using var recoveredLeaf = recovered.OpenSubKey("Leaf")!;
                Assert.Equal("fixture", recoveredLeaf.GetValue("Mode"));
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task MachineRegistryInterruptionAfterCommitKeepsBackupWithoutAuthorizingRestore()
    {
        var directory = Directory.CreateTempSubdirectory("wincore-07b-hive-").FullName;
        try
        {
            Assert.Equal(0, RegLoadAppKeyW(Path.Combine(directory, "machine.hive"), out var hive, 0xF003F, 1, 0));
            using (hive)
            using (var root = RegistryKey.FromHandle(new SafeRegistryHandle(hive.DangerousGetHandle(), ownsHandle: false)))
            {
                using (var values = root.CreateSubKey(@"SOFTWARE\WOW6432Node\Fixture"))
                    values.SetValue("Path", "value");
                var choice = MachineRegistryChoice(root, "Fixture", "Path");
                var registry = new ResidueRegistryMutation(_env.Rules, hive);
                var executor = MachineExecutor(registry: registry);
                executor.AfterRegistryCommitForTest = () => throw new SimulatedInterruption();
                var ktm = ProbeKtm(hive, @"SOFTWARE\WOW6432Node\Fixture");
                Assert.True(ktm is 0 or 6801, $"Unexpected KTM probe result {ktm}.");
                if (ktm == 6801)
                {
                    var result = await Run(executor, [choice], [choice.Item]);
                    Assert.Equal(1, result.SkippedCount);
                    var blocked = Assert.Single(executor.GetReceipts());
                    Assert.Equal(SelectiveResidueState.Blocked, blocked.State);
                    Assert.False(File.Exists(MachineJournal.Payload(blocked.Id)));
                    Assert.False(executor.IsRecoverable(blocked));
                    using var unchanged = root.OpenSubKey(@"SOFTWARE\WOW6432Node\Fixture")!;
                    Assert.Equal("value", unchanged.GetValue("Path"));
                    return;
                }
                await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [choice], [choice.Item]));
                var receipt = Assert.Single(MachineExecutor(registry: registry).GetReceipts());
                Assert.Equal(SelectiveResidueState.BackedUp, receipt.State);
                Assert.True(File.Exists(MachineJournal.Payload(receipt.Id)));
                Assert.False(MachineExecutor(registry: registry).IsRecoverable(receipt));
                Assert.Equal(QuarantineRestoreStatus.Failed, MachineExecutor(registry: registry).Restore(receipt.Id, default).Status);
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    internal static int ProbeKtm(SafeRegistryHandle root, string path)
    {
        using var transaction = WindowsStartupRunRegistry.Begin();
        var error = WindowsStartupRunRegistry.RegOpenKeyTransactedW(root, path, 0, 0x20019, out var handle, transaction, 0);
        handle.Dispose();
        return error;
    }

    private ReviewedResidueSelection MachineRegistryChoice(RegistryKey root, string vendorPath, string? valueName)
    {
        var physical = @"SOFTWARE\WOW6432Node\" + vendorPath;
        using var key = root.OpenSubKey(physical)!;
        var stamp = WindowsResidueRegistry.QueryLeafInfo(key.Handle, out _, out _);
        var names = valueName is null ? key.GetValueNames() : [valueName];
        var observations = names.Select(name =>
        {
            var limited = false;
            return WindowsRegistryInvestigationReader.ReadValue(key.Handle, name, false, ref limited)!;
        }).ToArray();
        var scope = new RegistryInvestigationScope(Machine: true, Sid: null, RegistryInvestigationView.Registry32);
        var finding = new RegistryInvestigationFinding(scope, RegistryInvestigationSource.Software, @"SOFTWARE\" + vendorPath,
            @"\REGISTRY\MACHINE\" + physical, stamp, valueName, valueName is null ? null : observations.Single().TypeName, null, [], null,
            NarrowReference: true, ContentFingerprint: valueName is null
                ? ResidueOwnershipPolicy.Stamp(observations.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
                : observations.Single().Fingerprint);
        return new(_target, finding.ToReviewItem(policy: Decision() with { Classification = ResiduePolicyClass.Review }), true);
    }

    private static ResidueIdentitySnapshot Snapshot(string name) => new(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(),
        DateTimeOffset.UtcNow.AddMinutes(-1), WindowsSessionCapabilities.CurrentUserSid(), name, "Vendor", "1.0", true,
        Guid.Empty, 0, [new(ResidueIdentitySource.InstallLocation, ResidueIdentityKind.Directory, @"C:\Program Files\Fixture")], []);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegLoadAppKeyW(string file, out SafeRegistryHandle hive, int access, int options, int reserved);

    [Fact]
    public void ElevatedSessionListsLegacyBackupsWithTheReasonTheyCannotBeRecoveredThere()
    {
        var root = Path.Combine(_env.Root, "legacy-quarantine");
        ResidueQuarantineService Legacy(bool elevated) => new(root, new FakeResidueRegistryReader(), new FakeResidueRegistryWriter(),
            _env.Rules, isElevatedProcess: elevated);
        var file = Path.Combine(_env.ProgramData, "legacy.log");
        File.WriteAllText(file, "legacy");
        Legacy(elevated: false).MoveToQuarantine(file, ResidueCategory.File, "Fixture", CancellationToken.None);
        ResidueBackupEntry Listed(bool elevated) => Assert.Single(new ResidueBackupInventory(
            Legacy(elevated), new FixtureSettings(Path.Combine(_env.Root, "data")), _env.Rules).Enumerate().Entries);

        var standard = Listed(elevated: false);
        Assert.Equal((true, true, null), (standard.CanRecover, standard.CanDiscard, standard.Detail));
        var elevatedEntry = Listed(elevated: true);
        Assert.Equal((false, false), (elevatedEntry.CanRecover, elevatedEntry.CanDiscard));
        Assert.Equal(Localization.LocalizationService.Source("Message.WinCoreManagerIsRunningAsAnAdministratorQuarantine"), elevatedEntry.Detail);
    }

    [Fact]
    public void StandardTokenCheckTellsUserFoldersFromAdministratorOnes()
    {
        Assert.True(MachineUninstallAcl.StandardTokenCanAddTo(_env.Root));
        // An elevated runner without UAC has no separate standard token.
        if (!Environment.IsPrivilegedProcess) Assert.False(MachineUninstallAcl.StandardTokenCanAddTo(Environment.SystemDirectory));
    }
}
