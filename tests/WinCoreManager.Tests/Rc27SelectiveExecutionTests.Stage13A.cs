using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

public sealed partial class Rc27SelectiveExecutionTests
{
    [Theory]
    [InlineData(0x116)] // Create siblings and write shared-root attributes.
    [InlineData(0x002)]
    [InlineData(0x004)]
    [InlineData(0x040)]
    [InlineData(0x10000)]
    [InlineData(0x40000)]
    [InlineData(0x80000)]
    public void Stage13A_MachineAclDistinguishesRootCreationFromControl(int userRights)
    {
        var descriptor = new RawSecurityDescriptor($"O:BAG:BAD:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;0x{userRights:x};;;BU)");
        Assert.False(ProgramDataResiduePath.AllowsObject(descriptor));
        Assert.Equal((userRights & 0xD0040) == 0, ProgramDataResiduePath.AllowsSharedRoot(descriptor));
        var protectedObject = new RawSecurityDescriptor("O:BAG:BAD:P(A;;FA;;;BA)(A;;FA;;;SY)");
        Assert.True(ProgramDataResiduePath.AllowsObject(protectedObject));
        protectedObject.Owner = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        Assert.False(ProgramDataResiduePath.AllowsObject(protectedObject));
        Assert.False(ProgramDataResiduePath.AllowsSharedRoot(protectedObject));
    }

    [Fact]
    public void Stage13A_RealProgramDataAclIsReadByHandleWithoutMachineTrustOverride()
    {
        var root = Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        using var handle = ResidueFileGuard.OpenForSecurity(root, pin: true);
        var descriptor = MachineUninstallAcl.ReadFile(handle);
        Assert.Equal(Digest(MachineUninstallAcl.ReadFile(root)), Digest(descriptor));
        var strict = ProgramDataResiduePath.AllowsObject(descriptor);
        var binding = ProgramDataResiduePath.AllowsSharedRoot(descriptor);
        Assert.False(strict && !binding);
        Assert.Equal(strict, WindowsRecycleRemover.IsAdministratorControlledChain(root) &&
            WindowsRecycleRemover.IsAdministratorControlledChain(Path.GetDirectoryName(root)!));

        static byte[] Digest(RawSecurityDescriptor security)
        {
            var bytes = new byte[security.BinaryLength];
            security.GetBinaryForm(bytes, 0);
            return bytes;
        }
    }

    [Fact]
    public void Stage13A_NativePinAndGuardedPublishPreserveOccupiedName()
    {
        var root = Directory.CreateDirectory(Path.Combine(_env.Local, "shared-root")).FullName;
        var marker = Path.Combine(root, ".fixture.pin");
        var target = Path.Combine(root, "destination");
        var source = Path.Combine(root, "original");
        using var binding = ResidueFileGuard.OpenForSecurity(root, pin: true);
        using (var anchor = ProgramDataResiduePath.CreateAnchor(binding, Path.GetFileName(marker), descriptor: null))
        {
            Assert.Contains(marker, Directory.EnumerateFileSystemEntries(root));
            Assert.NotEmpty(ResidueFileGuard.ReadRecoveryIdentity(anchor, marker, directory: false));
            Assert.Throws<Win32Exception>(() => ProgramDataResiduePath.CreateAnchor(binding, Path.GetFileName(marker), null));
            Assert.ThrowsAny<IOException>(() => Directory.Move(root, root + "-replacement"));
            File.WriteAllText(source, "backup");
            File.WriteAllText(target, "canary");
            using var file = ResidueFileGuard.OpenForMove(source, ResidueCategory.File, denyWrites: true);
            Assert.Throws<InvalidOperationException>(() => ResidueFileGuard.RenameNoReplace(file.Handle, target));
            Assert.Equal("canary", File.ReadAllText(target));
            File.Delete(target);
            ResidueFileGuard.RenameNoReplace(file.Handle, target);
        }
        Assert.False(File.Exists(marker));
        Assert.False(File.Exists(source));
        Assert.Equal("backup", File.ReadAllText(target));
    }

    [Fact]
    public void Stage13A_JunctionIsRejectedThroughOpenedHandle()
    {
        var outside = Directory.CreateDirectory(Path.Combine(_env.Local, "foreign")).FullName;
        var canary = Path.Combine(outside, "canary");
        File.WriteAllText(canary, "preserve");
        var link = Path.Combine(_env.Local, "junction");
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{outside}\"")
        {
            UseShellExecute = false, CreateNoWindow = true,
        })!;
        Assert.True(process.WaitForExit(10_000));
        Assert.Equal(0, process.ExitCode);
        using var handle = ResidueFileGuard.OpenForSecurity(link);
        Assert.Throws<IOException>(() => ResidueFileGuard.ReadRecoveryIdentity(handle, link, directory: true));
        Assert.Equal("preserve", File.ReadAllText(canary));
    }

    [Fact]
    public async Task Stage13A_MachineEmptyDirectoryRemovalCompletesBeforeVerifyingAbsence()
    {
        var path = Directory.CreateDirectory(Path.Combine(_env.ProgramData, "empty")).FullName;
        var folder = DirectoryChoice(path, []);
        var descriptor = EmptyResidueDirectory.Capture(path).Fingerprint();
        var executor = MachineExecutor();

        var removal = await Run(executor, [folder], [folder.Item]);
        var receipt = Assert.Single(executor.GetReceipts());
        Assert.True(removal.IsFullSuccess, receipt.Message);
        Assert.False(Directory.Exists(path));
        Assert.True(executor.IsRecoverable(receipt));
        Assert.Equal(QuarantineRestoreStatus.Restored, executor.Restore(receipt.Id, default).Status);
        Assert.Equal(descriptor, EmptyResidueDirectory.Capture(path).Fingerprint());
    }

    [Stage13ANativeFact]
    public async Task Stage13A_ElevatedProgramDataDirectoryRoundTripWithoutJournalTrustOverride()
    {
        var rules = ResiduePathRules.ForEnvironment();
        var name = $"WinCore-13A-{Guid.NewGuid():N}";
        var product = Path.Combine(rules.ProgramData, name);
        var store = Path.Combine(rules.ProgramFiles, name);
        var journal = new SelectiveResidueJournal(Path.Combine(store, "Selective"), null, machine: true);
        var installedAgain = false;
        var executor = new SelectiveResidueExecution(journal, rules, new ResidueRegistryMutation(rules), _history,
            (_, _) => true, elevated: true, machineEvidence: _ => true, recoveryInventoryCheck: (_, _, _) => !installedAgain);
        try
        {
            WindowsRecycleRemover.CreateProtectedDirectory(product);
            WindowsRecycleRemover.CreateProtectedDirectory(store);
            var folder = DirectoryChoice(product, []);
            var descriptor = EmptyResidueDirectory.Capture(product).Fingerprint();
            var removal = await Run(executor, [folder], [folder.Item]);
            var receipt = Assert.Single(executor.GetReceipts());
            Assert.True(removal.IsFullSuccess, receipt.Message);
            Assert.False(Directory.Exists(product));

            installedAgain = true;
            Assert.Equal(QuarantineRestoreStatus.Failed, executor.Restore(receipt.Id, default).Status);
            Assert.False(Directory.Exists(product));
            installedAgain = false;

            Directory.CreateDirectory(product);
            var canary = Path.Combine(product, "canary.txt");
            File.WriteAllText(canary, "independent");
            Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, executor.Restore(receipt.Id, default).Status);
            Assert.Equal("independent", File.ReadAllText(canary));
            File.Delete(canary);
            Directory.Delete(product);

            var recovered = executor.Restore(receipt.Id, default);
            Assert.True(recovered.Status == QuarantineRestoreStatus.Restored, recovered.Message);
            Assert.Equal(descriptor, EmptyResidueDirectory.Capture(product).Fingerprint());
        }
        finally
        {
            if (Directory.Exists(product)) Directory.Delete(product, recursive: true);
            if (Directory.Exists(store)) Directory.Delete(store, recursive: true);
        }
    }

    private sealed class Stage13ANativeFactAttribute : FactAttribute
    {
        public Stage13ANativeFactAttribute()
        {
            if (!Environment.IsPrivilegedProcess || Environment.GetEnvironmentVariable("WINCORE_STAGE13A_ELEVATED_FIXTURES") != "1")
                Skip = "Requires an elevated opt-in laboratory session with disposable ProgramData and Program Files fixtures.";
        }
    }
}
