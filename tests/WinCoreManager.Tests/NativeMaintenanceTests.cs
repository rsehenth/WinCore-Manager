using System.ComponentModel;
using System.Diagnostics;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public class NativeMaintenanceTests
{
    [Theory]
    [InlineData("mrt.exe")]
    [InlineData("mdsched.exe")]
    public void ResolvesOnlyAnAbsoluteNativeSystemPath(string name)
    {
        var path = NativeMaintenanceLauncher.Resolve(name);
        var root = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var directory = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32";
        Assert.Equal(Path.Combine(root, directory, name), path, ignoreCase: true);
        Assert.Throws<ArgumentException>(() => NativeMaintenanceLauncher.Resolve("other.exe"));
    }

    [Theory]
    [InlineData(1223, 3)]
    [InlineData(5, 2)]
    [InlineData(2, 4)]
    public void ClassifiesLaunchFailures(int code, int expected)
    {
        var launcher = new NativeMaintenanceLauncher { Exists = _ => true, Start = _ => throw new Win32Exception(code) };
        Assert.Equal((NativeLaunchStatus)expected, launcher.Launch("mdsched.exe").Status);
    }

    [Fact]
    public void MissingToolDoesNotStartAnything()
    {
        var launcher = new NativeMaintenanceLauncher { Exists = _ => false, Start = _ => throw new Exception("unexpected launch") };
        Assert.Equal(NativeLaunchStatus.Missing, launcher.Launch("mrt.exe").Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LaunchUsesNoArgumentsOrSearchPath(bool elevated)
    {
        ProcessStartInfo? captured = null;
        var launcher = new NativeMaintenanceLauncher
        {
            Elevated = () => elevated,
            Exists = _ => true,
            Start = info => { captured = info; return Process.GetCurrentProcess(); },
        };
        var (status, process) = launcher.Launch("mrt.exe");
        using (process)
        {
            Assert.Equal(NativeLaunchStatus.Opened, status);
            Assert.Equal(NativeMaintenanceLauncher.Resolve("mrt.exe"), captured!.FileName);
            Assert.Equal(!elevated, captured.UseShellExecute);
            Assert.Equal("", captured.Arguments);
        }
    }

    [Fact]
    public void NativeSummaryNeverClaimsDiagnosticSuccess()
    {
        var summary = new MaintenanceSummary("memory", "Memory", new(MaintenanceFinding.Inconclusive), []);
        var display = MaintenanceSummaryDisplay.Create(summary);
        Assert.Contains("did not receive", display.Result.Render(System.Globalization.CultureInfo.GetCultureInfo("en-US")), StringComparison.OrdinalIgnoreCase);
    }
}
