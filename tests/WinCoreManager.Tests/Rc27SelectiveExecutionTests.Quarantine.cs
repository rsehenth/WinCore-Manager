using System.IO;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

public sealed partial class Rc27SelectiveExecutionTests
{
    [Theory]
    [InlineData("restore")]
    [InlineData("interruption")]
    [InlineData("edit-before-rename")]
    [InlineData("edit-after-rename")]
    [InlineData("child")]
    [InlineData("single-value")]
    public async Task InactiveKtmQuarantinesOnlyTheVerifiedLeafAndPreservesConcurrentData(string scenario)
    {
        var directory = Directory.CreateTempSubdirectory("wincore-07b-quarantine-");
        const string parentPath = @"SOFTWARE\WOW6432Node\Fixture";
        const string originalPath = parentPath + @"\Leaf";
        try
        {
            Assert.Equal(0, RegLoadAppKeyW(Path.Combine(directory.FullName, "fixture.hive"), out var hive, 0xF003F, 1, 0));
            using (hive)
            using (var root = RegistryKey.FromHandle(new SafeRegistryHandle(hive.DangerousGetHandle(), ownsHandle: false)))
            using (var leaf = root.CreateSubKey(originalPath))
            {
                leaf.SetValue("", "default");
                leaf.SetValue("Expanded", @"%ProgramFiles%\Fixture", RegistryValueKind.ExpandString);
                if (scenario == "child")
                    leaf.CreateSubKey("Canary").Dispose();
                using (var otherView = root.CreateSubKey(@"SOFTWARE\Fixture\Leaf"))
                    otherView.SetValue("Canary", "64-bit");

                var choice = MachineRegistryChoice(root, @"Fixture\Leaf", scenario == "single-value" ? "Expanded" : null);
                var registry = new ResidueRegistryMutation(_env.Rules, hive);
                var executor = MachineExecutor(registry: registry);
                if (scenario == "edit-before-rename")
                    executor.AfterBackupForTest = () => leaf.SetValue("Expanded", "concurrent");
                if (scenario == "edit-after-rename")
                    // The source is already deleted; a writer can only still reach the parked copy.
                    registry.AfterRegistryRenameForTest = () =>
                    {
                        using var siblings = root.OpenSubKey(parentPath, writable: true)!;
                        using var parkedCopy = siblings.OpenSubKey(Assert.Single(siblings.GetSubKeyNames()), writable: true)!;
                        parkedCopy.SetValue("Expanded", "concurrent");
                    };
                if (scenario == "interruption")
                {
                    executor.AfterRegistryCommitForTest = () => throw new SimulatedInterruption();
                    await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [choice], [choice.Item]));
                }
                else
                {
                    var result = await Run(executor, [choice], [choice.Item]);
                    Assert.Equal(scenario == "restore", result.IsFullSuccess);
                }

                using var preservedView = root.OpenSubKey(@"SOFTWARE\Fixture\Leaf")!;
                Assert.Equal("64-bit", preservedView.GetValue("Canary"));
                var reopened = MachineExecutor(registry: registry);
                var receipt = Assert.Single(reopened.GetReceipts());
                if (scenario is "single-value" or "child" or "edit-before-rename")
                {
                    using var untouched = root.OpenSubKey(originalPath)!;
                    Assert.Equal(scenario == "edit-before-rename" ? "concurrent" : @"%ProgramFiles%\Fixture",
                        untouched.GetValue("Expanded", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
                    // A value has no route without KTM: refused before any mutation (E11-A02).
                    Assert.Equal(scenario == "single-value" ? SelectiveResidueState.Blocked : SelectiveResidueState.Failed, receipt.State);
                    return;
                }

                Assert.True(receipt.RegistryRenamed);
                Assert.True(File.Exists(MachineJournal.Payload(receipt.Id)));
                Assert.Null(root.OpenSubKey(originalPath));
                using var parent = root.OpenSubKey(parentPath, writable: true)!;
                var parked = Assert.Single(parent.GetSubKeyNames());
                if (scenario == "edit-after-rename")
                {
                    Assert.Equal(SelectiveResidueState.Inconclusive, receipt.State);
                    Assert.Equal(QuarantineRestoreStatus.Failed, reopened.Restore(receipt.Id, default).Status);
                    using var modified = parent.OpenSubKey(parked)!;
                    Assert.Equal("concurrent", modified.GetValue("Expanded"));
                    return;
                }

                Assert.Equal(scenario == "interruption" ? SelectiveResidueState.BackedUp : SelectiveResidueState.Removed, receipt.State);
                Assert.True(reopened.IsRecoverable(receipt));
                using (var newInstall = root.CreateSubKey(originalPath))
                    newInstall.SetValue("Expanded", "new install");
                Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, reopened.Restore(receipt.Id, default).Status);
                using (var newInstall = root.OpenSubKey(originalPath)!)
                    Assert.Equal("new install", newInstall.GetValue("Expanded"));
                root.DeleteSubKey(originalPath);
                var restored = reopened.Restore(receipt.Id, default);
                Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
                Assert.Null(parent.OpenSubKey(parked));
                using var recovered = root.OpenSubKey(originalPath)!;
                Assert.Equal("default", recovered.GetValue(""));
                Assert.Equal(RegistryValueKind.ExpandString, recovered.GetValueKind("Expanded"));
                Assert.Equal(@"%ProgramFiles%\Fixture", recovered.GetValue("Expanded", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void HistoricalIdentityUsesOnlyLiveAnchorAndRequiresProtectedAttestation()
    {
        var now = DateTimeOffset.UtcNow;
        var sid = WindowsSessionCapabilities.CurrentUserSid();
        const string image = @"C:\Program Files\Fixture\Fixture.exe";
        const string forged = @"C:\Program Files\Other\Other.exe";
        var anchor = new HistoricalMachineAnchor(image, default, default, "live digest",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\Fixture.exe", @"\REGISTRY\MACHINE\Live", RegistryInvestigationView.Registry64, 12,
            "live fingerprint", new("Fixture", "Vendor", "Fixture.exe", "Fixture", "1.0"));
        var hint = Snapshot("Fixture") with
        {
            Observations =
            [
                new(ResidueIdentitySource.Arp, ResidueIdentityKind.RegistryKey,
                    @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Fixture") { Is64BitView = true },
                new(ResidueIdentitySource.DisplayIcon, ResidueIdentityKind.Executable, image),
                new(ResidueIdentitySource.ExecutableMetadata, ResidueIdentityKind.Executable, forged),
            ],
        };
        HistoricalMachineAnchor? Read(string path) => path == image ? anchor : null;
        Assert.Null(PostUninstallResidues.ReconstructHistoricalTarget(hint, _ => null, sid, now, default));
        Assert.Null(PostUninstallResidues.ReconstructHistoricalTarget(hint, Read, "different-account", now, default));
        Assert.Null(PostUninstallResidues.ReconstructHistoricalTarget(hint with { DisplayVersion = "99.0" }, Read, sid, now, default));
        var target = PostUninstallResidues.ReconstructHistoricalTarget(hint, Read, sid, now, default);
        Assert.NotNull(target);
        var fresh = Assert.IsType<ResidueIdentitySnapshot>(target.IdentitySnapshot);
        Assert.NotEqual(hint.Id, fresh.Id);
        Assert.DoesNotContain(fresh.Observations, item => item.Location == forged);
        Assert.Equal(now, fresh.CapturedAt);
        Assert.True(PostUninstallResidues.IsHistoricalRegistrationAbsent(target.Program, _ => false));
        Assert.False(PostUninstallResidues.IsHistoricalRegistrationAbsent(target.Program, _ => null));
        if (Environment.Is64BitOperatingSystem)
            Assert.False(PostUninstallResidues.IsHistoricalRegistrationAbsent(target.Program,
                registration => registration.Is64Bit != target.Program.Is64Bit));
        Assert.Equal(anchor.RegistryWrite, Assert.Single(fresh.Observations, item => item.Source == ResidueIdentitySource.AppPaths).RegistryLastWrite);
        var evidence = new MachineResidueEvidence(Path.Combine(_env.Root, "FreshEvidence")) { TrustCurrentUserForTest = true };
        Assert.False(evidence.IsAttested(fresh));
        Assert.True(evidence.Attest(fresh, now));
        Assert.False(evidence.IsAttested(hint));
        Assert.True(evidence.IsAttested(fresh));
        Assert.False(evidence.IsAttested(fresh with { Publisher = "Changed" }));
    }

    [Fact]
    public async Task HistoricalMachineFixtureCanReviewAndQuarantineSignedImageClaimAndBlockReinstallation()
    {
        const string product = "WinCore Manager";
        var folder = Directory.CreateDirectory(Path.Combine(_env.ProgramFilesX86, product)).FullName;
        var image = Path.Combine(folder, "WinCoreManager.exe");
        File.Copy(typeof(SelectiveResidueExecution).Assembly.Location, image);
        var publisher = System.Diagnostics.FileVersionInfo.GetVersionInfo(image).CompanyName!;
        using var imageHandle = ResidueFileGuard.OpenCleanupFile(image, deleting: false);
        var fileIdentity = ResidueFileGuard.ReadCleanupIdentity(imageHandle, image)!.Value;
        using var folderHandle = ResidueFileGuard.OpenCleanupFile(folder, deleting: false);
        var directoryIdentity = ResidueFileGuard.ReadCleanupDirectoryIdentity(folderHandle, folder)!.Value;
        imageHandle.Dispose();
        folderHandle.Dispose();
        var sid = WindowsSessionCapabilities.CurrentUserSid();
        var now = DateTimeOffset.UtcNow;
        var anchor = new HistoricalMachineAnchor(image, fileIdentity, directoryIdentity, "verified in fixture",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\WinCoreManager.exe",
            @"\REGISTRY\MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\WinCoreManager.exe",
            RegistryInvestigationView.Registry64, 12, "verified in fixture",
            new(product, publisher, "WinCoreManager.exe", "WinCoreManager", "1.0"));
        var history = Snapshot(product) with
        {
            Publisher = publisher,
            Observations =
            [
                new(ResidueIdentitySource.Arp, ResidueIdentityKind.RegistryKey,
                    @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\WinCoreFixture") { Is64BitView = true },
                new(ResidueIdentitySource.DisplayIcon, ResidueIdentityKind.Executable, image),
            ],
        };
        var target = PostUninstallResidues.ReconstructHistoricalTarget(history, _ => anchor, sid, now, default)!;
        HistoricalMachineAnchor? live = anchor;
        IProgramInventoryService inventory = new FakeProgramInventory();
        using var reader = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, reader, null, _ => false, historicalAnchorForTest: _ => live);
        var review = await scanner.ScanAsync(target, inventory, default);
        Assert.True(review.Items.Count == 1, $"{review.Limitation}: {string.Join(" | ", review.NonEligibleItems.Select(item =>
            $"{Path.GetFileName(item.Location)} {item.Policy?.Reason} {item.Investigation?.Flags} {item.Investigation?.Executable}"))}");
        var item = Assert.Single(review.Items);
        Assert.Equal(image, item.Location);
        Assert.True(review.AbsenceVerified);
        Assert.Contains(review.NonEligibleItems, item => item.Location == folder);
        var evidence = new MachineResidueEvidence(Path.Combine(_env.Root, "HistoricalEvidence")) { TrustCurrentUserForTest = true };
        Assert.True(evidence.Attest(target.IdentitySnapshot!, now));
        var executor = new SelectiveResidueExecution(MachineJournal, _env.Rules, new(_env.Rules), _history,
            (_, _) => true, elevated: true, machineEvidence: evidence.IsAttested);
        var choice = new ReviewedResidueSelection(target, item, true);

        inventory = new FakeProgramInventory(new InstalledProgram { Name = "Other registration", InstallLocation = folder });
        var report = await Execute();
        Assert.Equal(1, report.SkippedCount);
        Assert.True(File.Exists(image));

        inventory = new FakeProgramInventory();
        live = anchor with { Digest = "changed after review" };
        report = await Execute();
        Assert.Equal(1, report.SkippedCount);
        Assert.True(File.Exists(image));

        live = anchor;
        report = await Execute();
        Assert.True(report.IsFullSuccess, string.Join(" | ", report.Results.Select(result => result.Message)));
        Assert.False(File.Exists(image));
        var receipt = Assert.Single(executor.GetReceipts(), receipt => receipt.State == SelectiveResidueState.Removed);
        Assert.Equal(QuarantineRestoreStatus.Restored, executor.Restore(receipt.Id, default).Status);
        Assert.True(File.Exists(image));

        Task<ResidueCleanupReport> Execute() => executor.ExecuteAsync([choice],
            (selected, token) => scanner.ScanAsync(selected, inventory, token),
            (_, _, _) => throw new InvalidOperationException(), _ => { }, default);
    }
}
