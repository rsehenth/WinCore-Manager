using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

public sealed partial class Rc27SelectiveExecutionTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("rc27-selective");
    private readonly FakeHistoryService _history = new();
    private readonly PostUninstallTarget _target = new(new InstalledProgram { Name = "Selective fixture", DisplayVersion = "1.0" });
    private SelectiveResidueJournal Journal => new(Path.Combine(_env.Root, "Journal"), null);
    private SelectiveResidueExecution Executor(Func<PostUninstallTarget, string, bool>? finalCheck = null) =>
        new(Journal, _env.Rules, new ResidueRegistryMutation(_env.Rules), _history, finalCheck ?? ((_, _) => true));

    [Fact]
    public async Task MovesOnlyCheckedFileAndRestoresByReceiptWithoutOverwriting()
    {
        var selected = FileChoice("owned.dll");
        var canary = FileChoice("another.dll");
        var operation = await Run(Executor(), [selected], [selected.Item, canary.Item]);
        Assert.Equal(1, operation.SuccessCount);
        Assert.False(File.Exists(selected.Item.Location));
        Assert.True(File.Exists(canary.Item.Location));
        var reopened = Executor();
        var receipt = Assert.Single(reopened.GetReceipts());
        Assert.Equal(operation.OperationId, receipt.OperationId);
        Assert.Equal(SelectiveResidueState.Removed, receipt.State);
        Assert.Single(_history.Records);
        File.WriteAllText(selected.Item.Location, "new install");
        Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, reopened.Restore(receipt.Id, default).Status);
        Assert.Equal("new install", File.ReadAllText(selected.Item.Location));
        File.Delete(selected.Item.Location);
        Assert.Equal(QuarantineRestoreStatus.Restored, reopened.Restore(receipt.Id, default).Status);
        Assert.Equal("owned.dll", File.ReadAllText(selected.Item.Location));
        Assert.Equal(SelectiveResidueState.Restored, Assert.Single(reopened.GetReceipts()).State);
        Assert.Equal(QuarantineRestoreStatus.Failed, reopened.Restore(receipt.Id, default).Status);
    }

    [Fact]
    public async Task LocalLowDataIsQuarantinedAndRestoredLikeOtherProfileData()
    {
        var localLow = Directory.CreateDirectory(Path.Combine(_env.Rules.UserProfile, "AppData", "LocalLow")).FullName;
        var choice = FileChoice("prefs.dat", ResidueContentKind.Configuration, localLow);
        var operation = await Run(Executor(), [choice], [choice.Item]);
        Assert.Equal(1, operation.SuccessCount);
        Assert.False(File.Exists(choice.Item.Location));
        var receipt = Assert.Single(Journal.GetReceipts());
        Assert.Equal(QuarantineRestoreStatus.Restored, Executor().Restore(receipt.Id, default).Status);
        Assert.Equal("prefs.dat", File.ReadAllText(choice.Item.Location));
        // The root and folders shared by Windows stay protected, as under Local and Roaming.
        Assert.NotNull(_env.Rules.DescribeFileSystemProtection(localLow, false));
        Assert.NotNull(_env.Rules.DescribeFileSystemProtection(Path.Combine(localLow, "Microsoft"), false));
        Assert.Null(_env.Rules.DescribeFileSystemProtection(Path.Combine(localLow, "Fixture Studio"), false));
        Assert.NotNull(_env.Rules.DescribeFileSystemProtection(Path.Combine(_env.Rules.UserProfile, "AppData", "Other"), false));
    }

    [Theory]
    [InlineData("Configuration")]
    [InlineData("Backup")]
    [InlineData("License")]
    public async Task DataRequiresFreshSpecificConsent(string content)
    {
        var choice = FileChoice("app-data.bin", content: Enum.Parse<ResidueContentKind>(content));
        var operation = await Run(Executor(), [choice with { ConsentGranted = false }], [choice.Item]);
        Assert.Equal(1, operation.SkippedCount);
        Assert.True(File.Exists(choice.Item.Location));

        operation = await Run(Executor(), [choice], [choice.Item]);
        Assert.Equal(1, operation.SuccessCount);
        Assert.True(Assert.Single(Journal.GetReceipts(), r => r.OperationId == operation.OperationId).AdditionalConsent);
    }

    [Fact]
    public async Task FreshReviewBlocksSharedProtectedAndReinstalledAndLeavesMixedDirectoryAlone()
    {
        var owned = FileChoice("good.dll");
        var shared = FileChoice("shared.dll");
        var forbidden = FileChoice("protected.dll");
        var folder = new ReviewedResidueSelection(_target, new ResidueItem
        {
            Id = Guid.NewGuid(), Category = ResidueCategory.Folder, Location = Path.GetDirectoryName(owned.Item.Location)!,
            Confidence = ResidueConfidence.High, Policy = Decision(),
        }, true);
        var operation = await Executor().ExecuteAsync([owned, shared, forbidden],
            (_, _) => Task.FromResult(new PostUninstallReview(_target, [owned.Item])
            {
                AbsenceVerified = true,
                NonEligibleItems = [Blocked(shared, ResiduePolicyReason.Shared), Blocked(forbidden, ResiduePolicyReason.Structural)],
            }), NoLegacy, _ => { }, default);
        Assert.Equal(1, operation.SuccessCount);
        Assert.Equal(2, operation.SkippedCount);
        Assert.True(File.Exists(shared.Item.Location));
        Assert.True(File.Exists(forbidden.Item.Location));
        operation = await Run(Executor(), [folder], [folder.Item]);
        Assert.Equal(1, operation.SkippedCount);
        Assert.True(Directory.Exists(folder.Item.Location));

        var pending = await Executor().ExecuteAsync([shared],
            (_, _) => Task.FromResult(new PostUninstallReview(_target, [], "Uninstaller.Residue.InstallationUnverified")),
            NoLegacy, _ => { }, default);
        Assert.Equal(1, pending.SkippedCount);
    }

    [Fact]
    public async Task EmptyDirectoryRemovalAndRecoveryPreserveMetadataAndRejectCollision()
    {
        var choice = EmptyDirectoryChoice("empty");
        var path = choice.Item.Location;
        var metadata = EmptyResidueDirectory.Capture(path).Fingerprint();
        var executor = Executor();
        var report = await Run(executor, [choice], [choice.Item]);
        Assert.True(report.IsFullSuccess, Assert.Single(report.Results).Message);
        Assert.False(Directory.Exists(path));
        var receipt = Assert.Single(executor.GetReceipts());
        Assert.True(executor.IsRecoverable(receipt));

        Directory.CreateDirectory(path);
        var canary = Path.Combine(path, "new.txt");
        File.WriteAllText(canary, "user data");
        Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, executor.Restore(receipt.Id, default).Status);
        Assert.Equal("user data", File.ReadAllText(canary));
        File.Delete(canary);
        Directory.Delete(path);

        var restored = Executor().Restore(receipt.Id, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.Equal(metadata, EmptyResidueDirectory.Capture(path).Fingerprint());
    }

    [Fact]
    public async Task ChildCreatedAtFinalDeleteStaysInPlace()
    {
        var choice = EmptyDirectoryChoice("racing");
        var canary = Path.Combine(choice.Item.Location, "unreviewed.txt");
        var executor = Executor();
        var finalDelete = false;
        executor.BeforeEmptyDirectoryDeleteForTest = () =>
        {
            File.WriteAllText(canary, "unreviewed");
            finalDelete = true;
        };
        var result = await Run(executor, [choice], [choice.Item]);
        Assert.True(finalDelete, Assert.Single(result.Results).Message);
        Assert.Equal(1, result.FailureCount);
        Assert.Equal("unreviewed", File.ReadAllText(canary));
        var receipt = Assert.Single(executor.GetReceipts());
        Assert.Contains("Win32 145", receipt.Message);
        Assert.False(executor.IsRecoverable(receipt));
    }

    [Fact]
    public async Task DirectoryChangedAfterReviewAndCorruptedBackupAreBlocked()
    {
        var choice = EmptyDirectoryChoice("stale");
        var stale = Path.Combine(choice.Item.Location, "unreviewed.txt");
        File.WriteAllText(stale, "preserve");
        var executor = Executor();
        var rejected = await Run(executor, [choice], [choice.Item]);
        Assert.Equal(1, rejected.FailureCount);
        Assert.Equal("preserve", File.ReadAllText(stale));

        var intact = EmptyDirectoryChoice("intact");
        var report = await Run(executor, [intact], [intact.Item]);
        Assert.True(report.IsFullSuccess, Assert.Single(report.Results).Message);
        var receipt = Assert.Single(executor.GetReceipts(), entry => entry.Path == intact.Item.Location);
        File.WriteAllText(Path.Combine(Journal.Payload(receipt.Id), "changed.txt"), "foreign");
        Assert.False(executor.IsRecoverable(receipt));
        Assert.Equal(QuarantineRestoreStatus.Failed, executor.Restore(receipt.Id, default).Status);
        Assert.False(Directory.Exists(intact.Item.Location));
    }

    [Fact]
    public async Task DirectoryCancellationAfterBackupKeepsTheOriginal()
    {
        var choice = EmptyDirectoryChoice("cancel-empty");
        using var cancellation = new CancellationTokenSource();
        var executor = Executor();
        executor.AfterBackupForTest = cancellation.Cancel;
        var result = await executor.ExecuteAsync([choice], Review([choice.Item]), NoLegacy, _ => { }, cancellation.Token);
        Assert.True(result.WasCancelledByUser);
        Assert.True(Directory.Exists(choice.Item.Location));
        var receipt = Assert.Single(executor.GetReceipts());
        Assert.Equal(SelectiveResidueState.Canceled, receipt.State);
        Assert.False(executor.IsRecoverable(receipt));
    }

    [Fact]
    public async Task ExplicitSelectionCannotPromoteMachineObjectsInTheStandardRoute()
    {
        var machineFile = FileChoice("machine.dll", parentRoot: _env.ProgramFiles);
        var scope = new RegistryInvestigationScope(Machine: true, Sid: null, RegistryInvestigationView.Registry64);
        var finding = new RegistryInvestigationFinding(scope, RegistryInvestigationSource.Software, @"Software\Fixture",
            @"\REGISTRY\MACHINE\Software\Fixture", 1, "Path", "REG_SZ", null, [], null, NarrowReference: true,
            ContentFingerprint: "synthetic");
        var machineRegistry = new ReviewedResidueSelection(_target, finding.ToReviewItem(policy: Decision()), true);
        var report = await Run(Executor(), [machineFile, machineRegistry], [machineFile.Item, machineRegistry.Item]);
        Assert.Equal(2, report.SkippedCount);
        Assert.Equal("machine.dll", File.ReadAllText(machineFile.Item.Location));
    }

    [Fact]
    public async Task EmptyDirectoryInterruptionKeepsUnconfirmedBackup()
    {
        var choice = EmptyDirectoryChoice("interrupted-empty");
        var executor = Executor();
        executor.AfterFileMoveForTest = () => throw new SimulatedInterruption();
        await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [choice], [choice.Item]));
        var receipt = Assert.Single(Executor().GetReceipts());
        Assert.Equal(SelectiveResidueState.BackedUp, receipt.State);
        Assert.True(Directory.Exists(Journal.Payload(receipt.Id)));
        // E11-B01: the directory left and its backup matches the receipt, so the interrupted receipt is recoverable.
        Assert.False(Directory.Exists(choice.Item.Location));
        Assert.True(Executor().IsRecoverable(receipt));
        var restored = Executor().Restore(receipt.Id, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.True(Directory.Exists(choice.Item.Location));
    }

    [Fact]
    public async Task ChangedFileAndFinalInstallationCheckInvalidateReview()
    {
        var replaced = FileChoice("changed.dll");
        var active = FileChoice("active.dll");
        File.AppendAllText(replaced.Item.Location, "changed");
        var report = await Run(Executor((_, _) => false), [replaced, active], [replaced.Item, active.Item]);
        Assert.Equal(2, report.FailureCount);
        Assert.True(File.Exists(replaced.Item.Location));
        Assert.True(File.Exists(active.Item.Location));
    }

    [Fact]
    public async Task RedirectionOfReviewedAncestorIsBlocked()
    {
        var choice = FileChoice("redirect.dll");
        var parent = Path.GetDirectoryName(choice.Item.Location)!;
        var outside = parent + "_different";
        Directory.Move(parent, outside);
        using var junction = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{parent}\" \"{outside}\"")
        {
            UseShellExecute = false, CreateNoWindow = true,
        })!;
        Assert.True(junction.WaitForExit(10000));
        Assert.Equal(0, junction.ExitCode);

        var report = await Run(Executor(), [choice], [choice.Item]);
        Assert.Equal(1, report.FailureCount);
        Assert.Equal("redirect.dll", File.ReadAllText(Path.Combine(outside, "redirect.dll")));
    }

    [Fact]
    public async Task BusyAndDeniedFilesStayInPlaceAndIndependentItemCompletes()
    {
        var busy = FileChoice("busy.dll");
        var denied = FileChoice("denied.dll", parentRoot: Directory.CreateDirectory(Path.Combine(_env.Local, "DeniedFixture")).FullName);
        var safe = FileChoice("safe.dll");
        using var lease = File.Open(busy.Item.Location, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        var info = new FileInfo(denied.Item.Location);
        using var identity = WindowsIdentity.GetCurrent();
        var parent = info.Directory!;
        var deniedSecurity = info.GetAccessControl(AccessControlSections.Access);
        var parentSecurity = parent.GetAccessControl(AccessControlSections.Access);
        var originalSecurity = deniedSecurity.GetSecurityDescriptorBinaryForm();
        var originalParent = parentSecurity.GetSecurityDescriptorBinaryForm();
        // NTFS also authorizes deletion through DELETE_CHILD on the parent. Isolate its ACEs
        // from the busy and successful siblings so the test does not depend on TEMP inheritance.
        parentSecurity.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.DeleteSubdirectoriesAndFiles,
            AccessControlType.Deny));
        deniedSecurity.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.Delete, AccessControlType.Deny));
        try
        {
            parent.SetAccessControl(parentSecurity);
            info.SetAccessControl(deniedSecurity);
            using (var deniedProbe = ResidueFileGuard.OpenCleanupFile(info.FullName, deleting: true))
            {
                var error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
                Assert.True(deniedProbe.IsInvalid);
                Assert.Equal(5, error);
            }
            var report = await Run(Executor(), [busy, denied, safe], [busy.Item, denied.Item, safe.Item]);
            Assert.Equal(2, report.FailureCount);
            Assert.Equal(1, report.SuccessCount);
            Assert.True(File.Exists(busy.Item.Location));
            Assert.True(File.Exists(denied.Item.Location));
            Assert.False(File.Exists(safe.Item.Location));
        }
        finally
        {
            deniedSecurity.SetSecurityDescriptorBinaryForm(originalSecurity, AccessControlSections.Access);
            parentSecurity.SetSecurityDescriptorBinaryForm(originalParent, AccessControlSections.Access);
            if (File.Exists(info.FullName)) info.SetAccessControl(deniedSecurity);
            parent.SetAccessControl(parentSecurity);
        }
    }

    [Fact]
    public async Task CancellationAfterOneCompletionAndJournalContentionPreserveRemainingItem()
    {
        var first = FileChoice("first.dll");
        var second = FileChoice("second.dll");
        using var cancellation = new CancellationTokenSource();
        var executor = Executor();
        using (Journal.Acquire())
            await Assert.ThrowsAsync<IOException>(() => Run(executor, [first], [first.Item]));

        var report = await executor.ExecuteAsync([first, second], Review([first.Item, second.Item]),
            NoLegacy, _ => cancellation.Cancel(), cancellation.Token);
        Assert.True(report.WasCancelledByUser);
        Assert.Equal(1, report.SuccessCount);
        Assert.True(File.Exists(second.Item.Location));
        Assert.Contains(executor.GetReceipts(), r => r.State == SelectiveResidueState.Canceled);
    }

    [Fact]
    public async Task InterruptedRenameRetainsReceiptAndOnlyVerifiedPayloadCanBeRestored()
    {
        var choice = FileChoice("interrupted.dll");
        var later = FileChoice("later.dll");
        var settings = new FixtureSettings(Path.Combine(_env.Root, "History"));
        var database = new HistoryService(settings);
        var executor = new SelectiveResidueExecution(Journal, _env.Rules, new ResidueRegistryMutation(_env.Rules), database, (_, _) => true);
        executor.AfterFileMoveForTest = () => throw new SimulatedInterruption();
        await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [choice, later], [choice.Item, later.Item]));

        var reopened = Executor();
        var interrupted = Assert.Single(await new HistoryService(settings).RecentAsync(5));
        Assert.Equal(HistoryStatus.Interrupted, interrupted.Status);
        var receipts = reopened.GetReceipts();
        var pending = Assert.Single(receipts, r => r.Path == choice.Item.Location);
        Assert.Equal(SelectiveResidueState.BackedUp, pending.State);
        Assert.Equal(SelectiveResidueState.Selected, Assert.Single(receipts, r => r.Path == later.Item.Location).State);
        Assert.True(File.Exists(later.Item.Location));
        Assert.True(reopened.IsRecoverable(pending));
        Assert.Equal(QuarantineRestoreStatus.Restored, reopened.Restore(pending.Id, default).Status);
        Assert.Equal("interrupted.dll", File.ReadAllText(choice.Item.Location));
    }

    [Fact]
    public async Task PendingBackupCancellationAndCorruptedPayloadAreSafe()
    {
        var choice = FileChoice("backup-fault.dll");
        using var cancellation = new CancellationTokenSource();
        var executor = Executor();
        executor.AfterBackupForTest = cancellation.Cancel;
        var report = await executor.ExecuteAsync([choice], Review([choice.Item]), NoLegacy, _ => { }, cancellation.Token);
        Assert.True(report.WasCancelledByUser);
        Assert.True(File.Exists(choice.Item.Location));
        Assert.False(executor.IsRecoverable(Assert.Single(executor.GetReceipts())));

        executor = Executor();
        report = await Run(executor, [choice], [choice.Item]);
        Assert.Equal(1, report.SuccessCount);
        var removed = Assert.Single(executor.GetReceipts(), r => r.State == SelectiveResidueState.Removed);
        File.WriteAllText(Journal.Payload(removed.Id), "tampered");
        Assert.Equal(QuarantineRestoreStatus.Failed, executor.Restore(removed.Id, default).Status);
        Assert.False(File.Exists(choice.Item.Location));
    }

    [Fact]
    public async Task PortableOnAnotherVolumeUsesOnlyVerifiedSameVolumeTransport()
    {
        var choice = FileChoice("alternate-volume.dll");
        var localTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp");
        if (Path.GetPathRoot(localTemp) == Path.GetPathRoot(_env.Root)) return;
        var portableRoot = Path.Combine(localTemp, "WinCoreStage07-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(portableRoot);
        var primary = Path.Combine(portableRoot, "Selective");
        var alternate = Path.Combine(_env.Root, "Alternate");
        try
        {
            var unavailable = new SelectiveResidueExecution(new(primary, null), _env.Rules,
                new ResidueRegistryMutation(_env.Rules), _history, (_, _) => true);
            Assert.Equal(1, (await Run(unavailable, [choice], [choice.Item])).FailureCount);
            Assert.True(File.Exists(choice.Item.Location));

            var available = new SelectiveResidueExecution(new(primary, alternate), _env.Rules,
                new ResidueRegistryMutation(_env.Rules), _history, (_, _) => true);
            Assert.Equal(1, (await Run(available, [choice], [choice.Item])).SuccessCount);
            var receipt = Assert.Single(available.GetReceipts(), r => r.State == SelectiveResidueState.Removed);
            Assert.True(receipt.AlternateVolume);
            Assert.Equal(QuarantineRestoreStatus.Restored, available.Restore(receipt.Id, default).Status);
        }
        finally
        {
            Directory.Delete(portableRoot, recursive: true);
        }
    }

    [HkcuKtmFact]
    public async Task RegistryInterruptionAfterCommitPreservesBackupWithoutAuthorizingRestore()
    {
        var path = @"Software\WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var fixture = Registry.CurrentUser.CreateSubKey(path))
            {
                fixture.SetValue("Path", @"C:\Fixture\App.exe");
                fixture.SetValue("Canary", 17);
            }
            var choice = RegistryChoice(path, "Path");
            var executor = Executor();
            executor.AfterRegistryCommitForTest = () => throw new SimulatedInterruption();
            await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [choice], [choice.Item]));

            var reopened = Executor();
            var receipt = Assert.Single(reopened.GetReceipts());
            Assert.Equal(SelectiveResidueState.BackedUp, receipt.State);
            Assert.NotNull(receipt.Integrity);
            Assert.True(File.Exists(Journal.Payload(receipt.Id)));
            Assert.Null(receipt.RegistryGuardStamp);
            Assert.False(reopened.IsRecoverable(receipt));
            Assert.Equal(QuarantineRestoreStatus.Failed, reopened.Restore(receipt.Id, default).Status);
            using var saved = Registry.CurrentUser.OpenSubKey(path)!;
            Assert.Null(saved.GetValue("Path"));
            Assert.Equal(17, saved.GetValue("Canary"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
    }

    [HkcuKtmFact]
    public async Task RegistryValueConflictDoesNotTouchReplacementOrSiblings()
    {
        var path = @"Software\WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(path))
            {
                key.SetValue("Path", @"C:\Fixture\App.exe");
                key.SetValue("Canary", 123, RegistryValueKind.DWord);
            }
            var choice = RegistryChoice(path, "Path");
            var executor = Executor();
            Assert.True((await Run(executor, [choice], [choice.Item])).IsFullSuccess);
            using var occupied = Registry.CurrentUser.OpenSubKey(path, writable: true)!;
            occupied.SetValue("Path", "replacement");
            var receipt = Assert.Single(executor.GetReceipts());
            Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, executor.Restore(receipt.Id, default).Status);
            Assert.Equal("replacement", occupied.GetValue("Path"));
            Assert.Equal(123, occupied.GetValue("Canary"));
            Assert.Equal(SelectiveResidueState.Removed, Assert.Single(executor.GetReceipts()).State);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
    }

    [HkcuKtmFact]
    public async Task RegistryValueAndLeafPreserveNativeTypeAndSiblings()
    {
        var vendor = "WinCoreSelectiveFixture-" + Guid.NewGuid().ToString("N");
        var parentPath = $@"Software\{vendor}";
        var valuePath = parentPath + @"\Values";
        var leafPath = parentPath + @"\Leaf";
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(valuePath))
            {
                key.SetValue("", "%TEMP%", RegistryValueKind.ExpandString);
                key.SetValue("Sibling", new byte[] { 0, 88, 255 }, RegistryValueKind.Binary);
            }
            using (var key = Registry.CurrentUser.CreateSubKey(leafPath))
                key.SetValue("Path", @"C:\Fixture\app.exe", RegistryValueKind.String);
            var value = RegistryChoice(valuePath, "");
            var leaf = RegistryChoice(leafPath, null);
            var executor = Executor();
            var report = await Run(executor, [value, leaf], [value.Item, leaf.Item]);
            using (var inspected = Registry.CurrentUser.OpenSubKey(valuePath))
            using (var inspectedLeaf = Registry.CurrentUser.OpenSubKey(leafPath))
                Assert.True(report.IsFullSuccess, string.Join(" | ", report.Results.Select(r => r.Message)) +
                    $"; value present={inspected?.GetValue("") is not null}; leaf present={inspectedLeaf is not null}; " +
                    string.Join(", ", executor.GetReceipts().Select(r => $"backup: {r.Integrity is not null}")));
            using (var key = Registry.CurrentUser.OpenSubKey(valuePath)!)
            {
                Assert.Null(key.GetValue(""));
                Assert.Equal(new byte[] { 0, 88, 255 }, Assert.IsType<byte[]>(key.GetValue("Sibling")));
            }
            Assert.Null(Registry.CurrentUser.OpenSubKey(leafPath));
            var receipts = executor.GetReceipts();
            var valueReceipt = Assert.Single(receipts, r => r.Category == ResidueCategory.RegistryValue);
            var leafReceipt = Assert.Single(receipts, r => r.Category == ResidueCategory.RegistryKey);
            var restored = executor.Restore(leafReceipt.Id, default);
            Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            restored = executor.Restore(valueReceipt.Id, default);
            Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            using var recovered = Registry.CurrentUser.OpenSubKey(valuePath)!;
            Assert.Equal(RegistryValueKind.ExpandString, recovered.GetValueKind(""));
            Assert.Equal("%TEMP%", recovered.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(parentPath, throwOnMissingSubKey: false); }
    }

    [Fact]
    public async Task NewItemsAreStillRejectedByLegacyExecutor()
    {
        var choice = FileChoice("legacy.dll");
        var reader = new FakeResidueRegistryReader();
        var writer = new FakeResidueRegistryWriter();
        var executor = new ResidueCleanupExecutor(new ResidueQuarantineService(Path.Combine(_env.Root, "Legacy"),
            reader, writer, _env.Rules), reader, writer, _history);
        var report = await executor.ExecuteAsync(new ResidueCleanupPlan
        {
            OperationId = Guid.NewGuid(), Program = _target.Program, Approved = [choice.Item],
        });
        Assert.Equal(1, report.SkippedCount);
        Assert.True(File.Exists(choice.Item.Location));
    }

    private ReviewedResidueSelection RegistryChoice(string path, string? valueName)
    {
        var scope = new RegistryInvestigationScope(false, WindowsSessionCapabilities.CurrentUserSid(), RegistryInvestigationView.Shared);
        var read = new WindowsRegistryInvestigationReader().Read(scope, path, true,
            name => valueName is null || name == valueName, () => { });
        Assert.Null(read.Issue);
        var values = read.Values!;
        var decision = Decision() with { Classification = ResiduePolicyClass.Review };
        var finding = new RegistryInvestigationFinding(scope, RegistryInvestigationSource.Software,
            path, read.PhysicalPath!, read.Stamp, valueName, valueName is null ? null : values.Single().TypeName, null, [], null,
            NarrowReference: true, ContentFingerprint: valueName is null
                ? ResidueOwnershipPolicy.Stamp(values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)) : values.Single().Fingerprint);
        return new(_target, finding.ToReviewItem(policy: decision), true);
    }

    private ReviewedResidueSelection EmptyDirectoryChoice(string name)
    {
        var parent = Directory.CreateDirectory(Path.Combine(_env.Local, "Reviewed")).FullName;
        var path = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        using var handle = ResidueFileGuard.OpenCleanupFile(path, deleting: false);
        var evidence = new ResidueCandidateEvidence(path, ResidueCategory.Folder, ResidueContentKind.Directory,
            _target.Program.Name, Guid.Empty, null, parent, [], [], ResidueInspectionFlags.None, null, null,
            null, ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, path), null)
        {
            ParentIdentity = ResidueFileGuard.ReadRecoveryIdentity(parent, directory: true),
            EmptyDirectoryFingerprint = EmptyResidueDirectory.Capture(path).Fingerprint(),
        };
        return new(_target, evidence.ToReviewItem(policy: Decision() with { Reason = ResiduePolicyReason.WholeDirectory }), true);
    }

    private ReviewedResidueSelection FileChoice(string name, ResidueContentKind content = ResidueContentKind.Library, string? parentRoot = null)
    {
        var parent = Directory.CreateDirectory(Path.Combine(parentRoot ?? _env.Local, "Reviewed")).FullName;
        var path = Path.Combine(parent, name);
        File.WriteAllText(path, name);
        using var handle = ResidueFileGuard.OpenCleanupFile(path, deleting: false);
        var evidence = new ResidueCandidateEvidence(path, ResidueCategory.File, content, _target.Program.Name, Guid.Empty,
            null, parent, [], [], ResidueInspectionFlags.None, name.Length, null, ResidueFileGuard.ReadCleanupIdentity(handle, path),
            null, null) { ParentIdentity = ResidueFileGuard.ReadRecoveryIdentity(parent, directory: true) };
        var decision = Decision();
        if (content != ResidueContentKind.Library)
            decision = decision with { Classification = ResiduePolicyClass.AppData, Reason = ResiduePolicyReason.AppData };
        return new(_target, evidence.ToReviewItem(policy: decision), true);
    }

    private static ResiduePolicyDecision Decision() => new(ResiduePolicyClass.Exclusive, ResidueConfidence.High,
        ResidueOwnership.Exclusive, ResidueRemovalRisk.Routine, ResiduePolicyReason.DirectOwnership,
        Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow.AddHours(1));

    private static ResidueItem Blocked(ReviewedResidueSelection choice, ResiduePolicyReason reason) =>
        choice.Item.Investigation!.ToReviewItem(policy: Decision() with
        {
            Classification = ResiduePolicyClass.Protected, Revision = null, Reason = reason,
        });

    private Func<PostUninstallTarget, CancellationToken, Task<PostUninstallReview>> Review(IReadOnlyList<ResidueItem> items) =>
        (_, _) => Task.FromResult(new PostUninstallReview(_target, items) { AbsenceVerified = true });
    private Task<ResidueCleanupReport> Run(SelectiveResidueExecution executor, IReadOnlyList<ReviewedResidueSelection> choices,
        IReadOnlyList<ResidueItem> current) => executor.ExecuteAsync(choices, Review(current), NoLegacy, _ => { }, default);

    private static Task<ResidueCleanupItemResult> NoLegacy(ReviewedResidueSelection _, PostUninstallReview __, CancellationToken ___) =>
        throw new NotSupportedException();

    private sealed class FixtureSettings(string directory) : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory => directory;
        public string HistoryDatabasePath => Path.Combine(directory, "history.db");
        public void Save() { }
    }

    private sealed class SimulatedInterruption : Exception;
    public void Dispose() => _env.Dispose();
}
