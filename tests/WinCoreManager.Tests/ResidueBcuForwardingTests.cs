using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

public class ResidueBcuForwardingTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("bcu");

    public void Dispose() => _env.Dispose();

    [Fact]
    public void SameNameIsInsufficientAndUnapprovedPathsNeverStart()
    {
        var approved = FixtureInstall(out var hashes);
        var other = Path.Combine(_env.ProgramFilesX86, "BCUninstaller");
        Directory.CreateDirectory(other);
        File.Copy(Path.Combine(approved, "BCUninstaller.exe"), Path.Combine(other, "BCUninstaller.exe"));

        var starts = new List<ProcessStartInfo>();
        var bcu = Integration(approved, hashes, starts);
        Assert.False(bcu.Launch(Path.Combine(other, "BCUninstaller.exe")));
        File.WriteAllText(Path.Combine(approved, "BCUninstaller.exe"), "unverified fixture");
        Assert.Null(bcu.FindInstallation());
        Assert.False(bcu.Launch(Path.Combine(approved, "BCUninstaller.exe")));
        Assert.Empty(starts);
    }

    [Fact]
    public void VerifiedStartupHasNoArgumentsAndRevalidatesAfterDetection()
    {
        var approved = FixtureInstall(out var hashes);
        var starts = new List<ProcessStartInfo>();
        var bcu = Integration(approved, hashes, starts);
        var install = Assert.IsType<BcuInstallation>(bcu.FindInstallation());
        Assert.Empty(starts);
        Assert.True(bcu.Launch(install.ExecutablePath));

        var start = Assert.Single(starts);
        Assert.Equal(install.ExecutablePath, start.FileName);
        Assert.Equal(approved, start.WorkingDirectory);
        Assert.Empty(start.Arguments);
        Assert.Empty(start.ArgumentList);
        Assert.Empty(start.Verb);

        File.AppendAllText(Path.Combine(approved, "BCUninstaller.dll"), "changed");
        Assert.False(bcu.Launch(install.ExecutablePath));
        Assert.Single(starts);
    }

    [Fact]
    public void ElevatedWinCoreDoesNotStartBcu()
    {
        var approved = FixtureInstall(out var hashes);
        var starts = new List<ProcessStartInfo>();
        var bcu = Integration(approved, hashes, starts, elevated: true);
        Assert.Null(bcu.FindInstallation());
        Assert.False(bcu.Launch(Path.Combine(approved, "BCUninstaller.exe")));
        Assert.Empty(starts);
    }

    [Fact]
    public void DirectoryJunctionIsRejectedBeforeReadingItsAcl()
    {
        var physical = FixtureInstall(out var hashes);
        var junction = Path.Combine(_env.ProgramFilesX86, "BCUninstaller");
        var command = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/d /c mklink /J \"{junction}\" \"{physical}\"") { UseShellExecute = false, CreateNoWindow = true };
        using var linkProcess = Process.Start(command)!;
        Assert.True(linkProcess.WaitForExit(5000));
        Assert.Equal(0, linkProcess.ExitCode);
        try
        {
            var bcu = new BcuIntegration([junction], hashes, (item, _) =>
            {
                Assert.NotEqual(junction, item.FullName);
                return true;
            }, _ => throw new InvalidOperationException("Unexpected launch"), () => false);
            Assert.Null(bcu.FindInstallation());
            Assert.False(bcu.Launch(Path.Combine(junction, "BCUninstaller.exe")));
        }
        finally { Directory.Delete(junction); }
    }

    [Theory]
    [InlineData("O:BAG:BAD:(A;;FA;;;BA)(A;;FRFX;;;BU)", false, true)]
    [InlineData("O:BAG:BAD:(A;OICIIO;GA;;;CO)(A;;FA;;;SY)(A;;FRFX;;;BU)", false, true)]
    [InlineData("O:BAG:BAD:(A;;GA;;;AU)", false, false)]
    [InlineData("O:BAG:BAD:(A;;GW;;;AU)", false, false)]
    [InlineData("O:BUG:BAD:(A;;FRFX;;;BU)", false, false)]
    [InlineData("O:BAG:BAD:(A;;LC;;;AU)", false, false)]
    [InlineData("O:BAG:BAD:(A;;LC;;;AU)", true, true)]
    [InlineData("O:BAG:BAD:(A;;0x40;;;AU)", true, false)]
    [InlineData("O:BAG:BA", false, false)]
    public void AccessPolicyEvaluatesOwnershipAndMutationRights(string sddl, bool ancestor, bool expected) =>
        Assert.Equal(expected, BcuIntegration.HasTrustedAcl(new RawSecurityDescriptor(sddl), ancestor));

    private string FixtureInstall(out IReadOnlyDictionary<string, string> hashes)
    {
        var path = Path.Combine(_env.ProgramFiles, "BCUninstaller");
        Directory.CreateDirectory(path);
        var expected = new Dictionary<string, string>();
        foreach (var name in new[] { "BCUninstaller.exe", "BCUninstaller.dll", "BCUninstaller.deps.json", "BCUninstaller.runtimeconfig.json" })
        {
            var data = System.Text.Encoding.UTF8.GetBytes(name);
            File.WriteAllBytes(Path.Combine(path, name), data);
            expected.Add(name, Convert.ToHexString(SHA256.HashData(data)));
        }
        hashes = expected;
        return path;
    }

    private static BcuIntegration Integration(string path, IReadOnlyDictionary<string, string> hashes,
        List<ProcessStartInfo> starts, bool elevated = false) =>
        new([path], hashes, (_, _) => true, start => { starts.Add(start); return true; }, () => elevated);
}
