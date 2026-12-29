using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

public sealed partial class Rc27SelectiveExecutionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stage07C_TreeRemovesAndRestoresEveryApprovedMember(bool machine)
    {
        var (folder, files, items) = TreeFixture(machine ? _env.ProgramFiles : _env.Local);
        var metadata = EmptyResidueDirectory.Capture(folder.Item.Location, requireEmpty: false).Fingerprint();
        var original = ResidueFileGuard.ReadRecoveryIdentity(files[0].Item.Location, directory: false);
        var executor = machine ? MachineExecutor() : Executor();
        var report = await Run(executor, [folder], items);
        Assert.True(report.IsFullSuccess, Assert.Single(report.Results).Message);
        Assert.False(Directory.Exists(folder.Item.Location));

        var reopened = machine ? MachineExecutor() : Executor();
        var receipt = Assert.Single(reopened.GetReceipts());
        Assert.Equal(SelectiveResidueState.Removed, receipt.State);
        Assert.True(receipt.Tree);
        Directory.CreateDirectory(folder.Item.Location);
        var canary = Path.Combine(folder.Item.Location, "new-install.txt");
        File.WriteAllText(canary, "keep");
        Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, reopened.Restore(receipt.Id, default).Status);
        Assert.Equal("keep", File.ReadAllText(canary));
        File.Delete(canary);
        Directory.Delete(folder.Item.Location);
        var restored = reopened.Restore(receipt.Id, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.Equal(metadata, EmptyResidueDirectory.Capture(folder.Item.Location, requireEmpty: false).Fingerprint());
        Assert.All(files, file => Assert.Equal(Path.GetFileName(file.Item.Location), File.ReadAllText(file.Item.Location)));
        Assert.Equal(original, ResidueFileGuard.ReadRecoveryIdentity(files[0].Item.Location, directory: false));
    }

    [Theory]
    [InlineData("added")]
    [InlineData("changed")]
    [InlineData("protected")]
    [InlineData("junction")]
    public async Task Stage07C_ReviewRefusesAnUnapprovedTreeAndPreservesIndependentSelection(string scenario)
    {
        var (folder, files, items) = TreeFixture(_env.Local);
        var original = files[0].Item.Location;
        var root = folder.Item.Location;
        var added = Path.Combine(root, "unreviewed.txt");
        if (scenario == "added") File.WriteAllText(added, "keep");
        if (scenario == "changed") File.AppendAllText(original, " changed");
        if (scenario == "protected")
            items = items.Where(item => item.Location != original).ToArray();
        if (scenario == "junction")
        {
            var outside = Directory.CreateDirectory(Path.Combine(_env.Root, "foreign")).FullName;
            File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");
            var link = Path.Combine(root, "foreign");
            using var junction = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{outside}\"")
            {
                UseShellExecute = false, CreateNoWindow = true,
            })!;
            Assert.True(junction.WaitForExit(10000));
            Assert.Equal(0, junction.ExitCode);
        }
        var executor = Executor();
        Assert.Equal(1, (await Run(executor, [folder], items)).FailureCount);
        Assert.True(File.Exists(original));
        if (scenario == "added") Assert.Equal("keep", File.ReadAllText(added));
        var selected = files[1];
        Assert.True((await Run(executor, [selected], items)).IsFullSuccess);
        Assert.True(File.Exists(original));
        Assert.False(File.Exists(selected.Item.Location));
        var receipt = Assert.Single(executor.GetReceipts(), r => r.Path == selected.Item.Location);
        Assert.Equal(QuarantineRestoreStatus.Restored, executor.Restore(receipt.Id, default).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stage07C_InterruptedOrBusyTreeRestoresOnlyRemovedMembers(bool busy)
    {
        var (folder, files, items) = TreeFixture(_env.Local);
        var last = files[0];
        var first = files[1];
        var executor = Executor();
        if (busy)
        {
            // Read-only with FileShare.Read denies Delete (blocking OpenForMove with a sharing violation) without
            // mutating ChangeTime, which Plan() intentionally treats as a metadata change (tested separately below).
            using var open = File.Open(last.Item.Location, FileMode.Open, FileAccess.Read, FileShare.Read);
            // E11-M01: one member left with a backup and the busy one stayed, so the tree is partial, not failed.
            var report = await Run(executor, [folder], items);
            Assert.Equal(1, report.PartialCount);
            Assert.Equal(0, report.FailureCount);
            Assert.Equal(0, report.SuccessCount);
        }
        else
        {
            executor.AfterFileMoveForTest = () => throw new SimulatedInterruption();
            await Assert.ThrowsAsync<SimulatedInterruption>(() => Run(executor, [folder], items));
        }
        Assert.True(File.Exists(last.Item.Location));
        Assert.False(File.Exists(first.Item.Location));
        var reopened = Executor();
        var receipt = Assert.Single(reopened.GetReceipts());
        if (busy)
        {
            Assert.Equal(SelectiveResidueState.PartiallyRemoved, receipt.State);
            var members = reopened.GetReceipts(includeTreeMembers: true).Where(r => r.TreeId == receipt.Id).ToArray();
            var removedMember = Assert.Single(members, r => string.Equals(r.Path, first.Item.Location, StringComparison.OrdinalIgnoreCase));
            var preservedMember = Assert.Single(members, r => string.Equals(r.Path, last.Item.Location, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(SelectiveResidueState.Removed, removedMember.State);
            Assert.True(File.Exists(Journal.Payload(removedMember)));
            Assert.Equal(SelectiveResidueState.Canceled, preservedMember.State);
            Assert.False(File.Exists(Journal.Payload(preservedMember)));
        }
        var occupied = first.Item.Location;
        var parent = Path.GetDirectoryName(occupied)!;
        var parentRemoved = !Directory.Exists(parent);
        if (parentRemoved) Directory.CreateDirectory(parent);
        File.WriteAllText(occupied, "new");
        Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, reopened.Restore(receipt.Id, default).Status);
        Assert.Equal("new", File.ReadAllText(occupied));
        File.Delete(occupied);
        if (parentRemoved) Directory.Delete(parent);
        var restored = reopened.Restore(receipt.Id, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.True(File.Exists(occupied));
        Assert.True(File.Exists(last.Item.Location));
    }

    [Fact]
    public async Task Stage07C_ChangeTimeChangeAfterReviewBlocksTreeWithoutRemovingAnyMember()
    {
        var (folder, files, items) = TreeFixture(_env.Local);
        var changed = files[0].Item.Location;
        var untouched = files[1].Item.Location;
        var originalIdentity = files[0].Item.Investigation?.FileIdentity ?? throw new InvalidOperationException();
        AdvanceChangeTime(changed, originalIdentity.Change + TimeSpan.TicksPerSecond);

        var executor = Executor();
        var report = await Run(executor, [folder], items);
        Assert.Equal(1, report.FailureCount);
        Assert.Equal(0, report.PartialCount);
        Assert.Equal(0, report.SuccessCount);
        Assert.Equal(ResidueCleanupItemOutcome.Failed, Assert.Single(report.Results).Outcome);

        Assert.True(Directory.Exists(folder.Item.Location));
        Assert.True(File.Exists(changed));
        Assert.True(File.Exists(untouched));
        Assert.Equal("direct.dll", File.ReadAllText(changed));
        Assert.Equal("nested.dll", File.ReadAllText(untouched));

        var receipts = executor.GetReceipts(includeTreeMembers: true).ToArray();
        var rootReceipt = Assert.Single(receipts);
        Assert.Equal(SelectiveResidueState.Failed, rootReceipt.State);
        Assert.Empty(Directory.EnumerateFiles(Journal.Root(false), "*.backup", SearchOption.AllDirectories));
    }

    private static void AdvanceChangeTime(string path, long newChangeFileTime)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        var basic = new byte[40]; // FILE_BASIC_INFO: ChangeTime sits at offset 24; zeros preserve the other fields.
        BitConverter.TryWriteBytes(basic.AsSpan(24), newChangeFileTime);
        if (!SetFileInformationByHandleBasic(stream.SafeFileHandle, 0, basic, (uint)basic.Length))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    [DllImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandleBasic(SafeFileHandle file, int informationClass, byte[] information, uint size);

    [Fact]
    public async Task Stage07C_LateChildRemainsAndHistoryRecordsPartialRecovery()
    {
        var (folder, files, items) = TreeFixture(_env.Local);
        var executor = Executor();
        var added = Path.Combine(Path.GetDirectoryName(files[1].Item.Location)!, "new.txt");
        executor.BeforeEmptyDirectoryDeleteForTest = () => File.WriteAllText(added, "late data");
        var report = await Run(executor, [folder], items);
        Assert.Equal(1, report.PartialCount);
        Assert.Equal("late data", File.ReadAllText(added));
        Assert.False(File.Exists(files[1].Item.Location));
        var receipt = Assert.Single(executor.GetReceipts());
        var result = await Executor().RestoreWithHistoryAsync(receipt.Id, receipt.Program, default);
        Assert.True(result.Status == QuarantineRestoreStatus.Restored, result.Message);
        Assert.Equal("late data", File.ReadAllText(added));
        Assert.True(File.Exists(files[1].Item.Location));
        // A partial removal is recorded as interrupted (E11-M01), then the recovery as a success.
        Assert.Equal(new[] { HistoryStatus.Interrupted, HistoryStatus.Success }, _history.Records.Select(row => row.Status));
    }

    [Stage07CSymbolicLinkFact]
    public async Task Stage07C_DoesNotTraverseSymbolicLink()
    {
        var (folder, _, items) = TreeFixture(_env.Local);
        var outside = Directory.CreateDirectory(Path.Combine(_env.Root, "canary")).FullName;
        var target = Path.Combine(outside, "data.txt");
        File.WriteAllText(target, "outside");
        var link = Path.Combine(folder.Item.Location, "new-link");
        Directory.CreateSymbolicLink(link, outside);
        var report = await Run(Executor(), [folder], items);
        Assert.Equal(1, report.FailureCount);
        Assert.Equal("outside", File.ReadAllText(target));
    }

    [Theory]
    [InlineData(false, FileAttributes.Archive)]
    [InlineData(true, FileAttributes.Archive)]
    [InlineData(false, FileAttributes.Hidden)]
    public async Task Stage07C_OnlyTheArchiveBitOfAFolderMayChangeDuringRemoval(bool machine, FileAttributes added)
    {
        // Backup and security filters set Archive on a folder that is merely opened for writing.
        var (folder, files, items) = TreeFixture(machine ? _env.ProgramFiles : _env.Local);
        var root = folder.Item.Location;
        var executor = machine ? MachineExecutor() : Executor();
        executor.AfterFileMoveForTest = () =>
        {
            if (Directory.Exists(root)) File.SetAttributes(root, File.GetAttributes(root) | added);
        };
        var report = await Run(executor, [folder], items);
        var tolerated = added == FileAttributes.Archive;
        Assert.Equal(tolerated, report.IsFullSuccess);
        Assert.Equal(tolerated ? 0 : 1, report.PartialCount);
        Assert.Equal(!tolerated, Directory.Exists(root));

        if (!tolerated) File.SetAttributes(root, FileAttributes.Directory);
        var reopened = machine ? MachineExecutor() : Executor();
        var restored = reopened.Restore(Assert.Single(reopened.GetReceipts()).Id, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.All(files, file => Assert.Equal(Path.GetFileName(file.Item.Location), File.ReadAllText(file.Item.Location)));
    }

    [Theory]
    [InlineData(FileAttributes.Archive)]
    [InlineData(FileAttributes.Hidden)]
    public async Task Stage07C_QuarantinedEmptyFolderToleratesOnlyTheArchiveBit(FileAttributes added)
    {
        var path = Directory.CreateDirectory(Path.Combine(_env.Local, "Reviewed", "Empty")).FullName;
        var choice = DirectoryChoice(path, []);
        var executor = Executor();
        Assert.True((await Run(executor, [choice], [choice.Item])).IsFullSuccess);
        var receipt = Assert.Single(executor.GetReceipts());
        var payload = Assert.Single(Directory.EnumerateDirectories(_env.Root, "*", SearchOption.AllDirectories),
            directory => Path.GetFileName(directory).Contains(receipt.Id.ToString("N"), StringComparison.OrdinalIgnoreCase));
        // Toggling covers receipts written with or without the bit, including those of earlier versions.
        File.SetAttributes(payload, File.GetAttributes(payload) ^ added);
        var status = Executor().Restore(receipt.Id, default).Status;
        Assert.Equal(added == FileAttributes.Archive, status == QuarantineRestoreStatus.Restored);
        Assert.Equal(added == FileAttributes.Archive, Directory.Exists(path));
    }

    private (ReviewedResidueSelection Root, ReviewedResidueSelection[] Files, ResidueItem[] Items) TreeFixture(string parent)
    {
        var root = Directory.CreateDirectory(Path.Combine(parent, "Reviewed")).FullName;
        var nested = Directory.CreateDirectory(Path.Combine(root, "Reviewed")).FullName;
        var first = FileChoice("direct.dll", parentRoot: parent);
        var second = FileChoice("nested.dll", parentRoot: root);
        var child = DirectoryChoice(nested, [second.Item.Location]);
        var folder = DirectoryChoice(root, [first.Item.Location, nested]);
        return (folder, [first, second], [folder.Item, child.Item, first.Item, second.Item]);
    }

    private ReviewedResidueSelection DirectoryChoice(string path, IReadOnlyList<string> children)
    {
        var parent = Path.GetDirectoryName(path)!;
        using var handle = ResidueFileGuard.OpenCleanupFile(path, deleting: false);
        var evidence = new ResidueCandidateEvidence(path, ResidueCategory.Folder, ResidueContentKind.Directory,
            _target.Program.Name, Guid.Empty, null, parent, children, [], ResidueInspectionFlags.None, null, null,
            null, ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, path), null)
        {
            ParentIdentity = ResidueFileGuard.ReadRecoveryIdentity(parent, directory: true),
            EmptyDirectoryFingerprint = EmptyResidueDirectory.Capture(path, requireEmpty: false).Fingerprint(),
        };
        return new(_target, evidence.ToReviewItem(policy: Decision() with { Reason = ResiduePolicyReason.WholeDirectory }), true);
    }

    [Stage07CCrossVolumeTheory]
    [InlineData("same-volume")]
    [InlineData("transfer")]
    [InlineData("missing-volume")]
    [InlineData("interrupt-copy")]
    [InlineData("interrupt-removal")]
    [InlineData("disk-full")]
    [InlineData("denied")]
    [InlineData("reinstalled")]
    [InlineData("untrusted")]
    public async Task Stage07C_MachineAcrossVolumes(string scenario)
    {
        var second = Assert.IsType<string>(CrossVolumeFactAttribute.SecondVolume);
        var foreign = Directory.CreateDirectory(Path.Combine(second, $"07c-{Guid.NewGuid():N}"));
        try
        {
            var install = Directory.CreateDirectory(Path.Combine(foreign.FullName, "Selective fixture")).FullName;
            var file = Path.Combine(install, "Fixture.dll");
            File.WriteAllText(file, "fixture");
            File.WriteAllText(file + ":test", "alternate stream");
            var original = FileChoiceFromPath(file);
            var target = original.Target;
            var root = Path.Combine(foreign.FullName, "quarantine");
            if (scenario == "untrusted")
                Directory.CreateDirectory(root);
            var journal = new SelectiveResidueJournal(MachineJournal.Root(false), null, machine: true)
            {
                TrustCurrentUserForTest = true,
                SourceVolumeStoreForTest = _ => scenario is "same-volume" or "untrusted" ? root : null,
            };
            bool mayMutate = true;
            SelectiveResidueExecution Create() => new(journal, _env.Rules, new ResidueRegistryMutation(_env.Rules),
                _history, (_, _) => mayMutate, elevated: true, machineEvidence: _ => true);
            var executor = Create();
            Assert.Equal("Uninstaller.Selective.MachineElevation", Executor().UnsupportedReason(original.Item, target));
            Assert.Null(executor.UnsupportedReason(original.Item, target));
            var metadata = ResidueFileTransfer.CaptureMetadata(file);
            var identity = ResidueFileGuard.ReadRecoveryIdentity(file, directory: false);
            var sourceDigest = ResidueFileTransfer.Digest(file, default);

            if (scenario is "disk-full" or "denied")
                executor.DuringTransferForTest = () => throw new IOException("Injected transfer error",
                    unchecked((int)(scenario == "disk-full" ? 0x80070070 : 0x80070005)));
            if (scenario == "interrupt-copy") executor.DuringTransferForTest = () => throw new SimulatedInterruption();
            if (scenario == "interrupt-removal") executor.AfterFileMoveForTest = () => throw new SimulatedInterruption();

            Task<ResidueCleanupReport> Execute() => executor.ExecuteAsync([original],
                (_, _) => Task.FromResult(new PostUninstallReview(target, [original.Item]) { AbsenceVerified = true }),
                NoLegacy, _ => { }, default);

            if (scenario is "interrupt-copy" or "interrupt-removal")
                await Assert.ThrowsAsync<SimulatedInterruption>(Execute);
            else
            {
                var report = await Execute();
                var actual = Assert.Single(Create().GetReceipts());
                var payload = journal.Payload(actual);
                var captured = File.Exists(payload) ? ResidueFileTransfer.CaptureMetadata(payload) : null;
                var diagnostic = captured is null ? "payload missing" :
                    $"identity={ResidueFileGuard.ReadRecoveryIdentity(payload, false) == identity}, " +
                    $"creation={captured.CreationUtc == metadata.CreationUtc}, lastWrite={captured.LastWriteUtc == metadata.LastWriteUtc}, " +
                    $"attributes={captured.Attributes == metadata.Attributes}, ACL={captured.Descriptor.SequenceEqual(metadata.Descriptor)}, " +
                    $"streams={ResidueFileTransfer.Digest(payload, default) == sourceDigest}";
                Assert.True(report.IsFullSuccess == (scenario is not ("disk-full" or "denied")),
                    $"{Assert.Single(report.Results).Message} {diagnostic}");
            }
            var reopened = Create();
            var receipt = Assert.Single(reopened.GetReceipts());
            if (scenario is "interrupt-copy" or "disk-full" or "denied")
            {
                Assert.Equal("fixture", File.ReadAllText(file));
                Assert.False(reopened.IsRecoverable(receipt));
                return;
            }
            Assert.False(File.Exists(file));
            Assert.Equal(scenario == "same-volume", receipt.VolumeStore is not null);
            Assert.Equal(scenario != "same-volume", receipt.Transfer is not null);
            if (scenario == "missing-volume")
            {
                var moved = install + ".offline";
                Directory.Move(install, moved);
                Assert.Equal(QuarantineRestoreStatus.Failed, reopened.Restore(receipt.Id, default).Status);
                Assert.True(File.Exists(journal.Payload(receipt)));
                Directory.Move(moved, install);
            }
            if (scenario == "reinstalled")
            {
                mayMutate = false;
                Assert.Equal(QuarantineRestoreStatus.Failed, reopened.Restore(receipt.Id, default).Status);
                Assert.True(File.Exists(journal.Payload(receipt)));
                mayMutate = true;
            }

            File.WriteAllText(file, "legitimate");
            Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, reopened.Restore(receipt.Id, default).Status);
            Assert.Equal("legitimate", File.ReadAllText(file));
            File.Delete(file);
            var result = reopened.Restore(receipt.Id, default);
            Assert.True(result.Status == QuarantineRestoreStatus.Restored, result.Message);
            Assert.Equal("fixture", File.ReadAllText(file));
            Assert.Equal("alternate stream", File.ReadAllText(file + ":test"));
            Assert.True(ResidueFileTransfer.MatchesMetadata(file, metadata));
            Assert.Equal(scenario == "same-volume", identity == ResidueFileGuard.ReadRecoveryIdentity(file, directory: false));
        }
        finally { foreign.Delete(recursive: true); }
    }

    private ReviewedResidueSelection FileChoiceFromPath(string path)
    {
        var install = Path.GetDirectoryName(path)!;
        var program = new InstalledProgram
        {
            Name = _target.Program.Name,
            InstallLocation = install,
            RegistryPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Fixture",
            RegistryKeyName = "Fixture",
        };
        using var directory = ResidueFileGuard.OpenCleanupFile(install, deleting: false);
        var snapshot = Snapshot(program.Name) with
        {
            Observations =
            [
                new(ResidueIdentitySource.Arp, ResidueIdentityKind.RegistryKey, program.RegistryPath),
                new(ResidueIdentitySource.InstallLocation, ResidueIdentityKind.Directory, install)
                { DirectoryIdentity = ResidueFileGuard.ReadCleanupDirectoryIdentity(directory, install) },
            ],
        };
        using var handle = ResidueFileGuard.OpenCleanupFile(path, deleting: false);
        var evidence = new ResidueCandidateEvidence(path, ResidueCategory.File, ResidueContentKind.Library, program.Name,
            Guid.Empty, null, install, [], [], ResidueInspectionFlags.None, new FileInfo(path).Length, null,
            ResidueFileGuard.ReadCleanupIdentity(handle, path), null, null)
        {
            ParentIdentity = ResidueFileGuard.ReadRecoveryIdentity(install, directory: true),
        };
        return new(new(program, install) { IdentitySnapshot = snapshot }, evidence.ToReviewItem(policy: Decision()), true);
    }
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class Stage07CSymbolicLinkFactAttribute : FactAttribute
    {
        public Stage07CSymbolicLinkFactAttribute()
        {
            if (!Environment.IsPrivilegedProcess && Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock",
                    "AllowDevelopmentWithoutDevLicense", 0) is not 1)
                Skip = "Windows requires an elevated token or Developer Mode to create this fixture.";
        }
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class Stage07CCrossVolumeTheoryAttribute : TheoryAttribute
    {
        public Stage07CCrossVolumeTheoryAttribute()
        {
            if (CrossVolumeFactAttribute.SecondVolume is not { } second ||
                !CrossVolumeFactAttribute.AreSeparateVolumes(Path.GetTempPath(), second))
                Skip = "Requires separate local NTFS volumes for the source and the journal.";
        }
    }
}
