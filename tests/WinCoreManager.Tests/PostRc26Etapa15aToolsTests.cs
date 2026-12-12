using System.Diagnostics;
using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Tests;

/// <summary>
/// E15A-B05: elevated, no native shortcut goes through a file or protocol association the user can rewrite in HKCU
/// (mscfile, exefile, ms-settings, http). Nothing here starts a real process: every launcher is a recording fake.
/// </summary>
public sealed class PostRc26Etapa15aToolsTests
{
    private static readonly WindowsTool[] All = Enum.GetValues<WindowsTool>();
    private static string System32(string name) => Path.Combine(Environment.SystemDirectory, name);
    private static string Explorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    [Fact]
    public void Elevated_plan_never_uses_shell_execute_for_any_tool()
    {
        foreach (var tool in All)
        {
            var launch = Plan(tool, elevated: true);
            Assert.NotEqual(WindowsToolLaunchMode.Shell, launch.Mode);
            if (launch.Mode == WindowsToolLaunchMode.Direct)
                Assert.True(Path.IsPathFullyQualified(launch.Image) && launch.Image.EndsWith(".exe", StringComparison.OrdinalIgnoreCase),
                    $"{tool}: {launch.Image}");
        }
    }

    [Theory]
    [InlineData(WindowsTool.DeviceManager, "devmgmt.msc")]
    [InlineData(WindowsTool.DiskManagement, "diskmgmt.msc")]
    [InlineData(WindowsTool.TaskScheduler, "taskschd.msc")]
    public void Elevated_consoles_start_through_the_absolute_mmc(WindowsTool tool, string console)
    {
        var launch = Plan(tool, elevated: true);
        Assert.Equal(new[] { System32(console) }, launch.Arguments);
        Assert.Equal((WindowsToolLaunchMode.Direct, System32("mmc.exe")), (launch.Mode, launch.Image));
    }

    [Theory]
    [InlineData(WindowsTool.Notifications, "ms-settings:notifications")]
    [InlineData(WindowsTool.StartupApps, "ms-settings:startupapps")]
    [InlineData(WindowsTool.InstalledApps, "ms-settings:appsfeatures")]
    [InlineData(WindowsTool.RecycleBin, "shell:RecycleBinFolder")]
    public void Elevated_pages_open_in_the_user_standard_desktop(WindowsTool tool, string target)
    {
        var launch = Plan(tool, elevated: true);
        Assert.Equal((WindowsToolLaunchMode.StandardDesktop, Explorer), (launch.Mode, launch.Image));
        Assert.Equal(new[] { target }, launch.Arguments);
    }

    [Fact]
    public void Standard_context_keeps_shell_execute_and_its_uac_prompt()
    {
        foreach (var tool in All)
            Assert.Equal(WindowsToolLaunchMode.Shell, Plan(tool, elevated: false).Mode);
        Assert.Equal(new[] { "/d", "C" }, WindowsTools.Plan(WindowsTool.DiskCleanup, System32("cleanmgr.exe"), @"C:\", elevated: false)!.Arguments);
    }

    [Fact]
    public void Elevated_open_records_no_shell_execute_and_routes_pages_to_the_desktop_user()
    {
        var started = new List<ProcessStartInfo>();
        var desktop = new List<(string Image, string Arguments)>();
        var tools = new WindowsTools(elevated: true, start: info => { started.Add(info); return null; },
            startAsDesktopUser: (image, arguments) => desktop.Add((image, arguments)));

        Assert.True(tools.Open(WindowsTool.Notifications).Success);
        Assert.Equal([(Explorer, "\"ms-settings:notifications\"")], desktop);
        Assert.False(tools.Open(WindowsTool.DeviceManager).Success);   // the fake returns no process
        var console = Assert.Single(started);
        Assert.False(console.UseShellExecute);
        Assert.Equal(System32("mmc.exe"), console.FileName);
        Assert.Equal(new[] { System32("devmgmt.msc") }, console.ArgumentList);
    }

    [Fact]
    public void Elevated_page_without_a_provable_desktop_user_is_refused_not_opened_elevated()
    {
        var started = new List<ProcessStartInfo>();
        var tools = new WindowsTools(elevated: true, start: info => { started.Add(info); return null; },
            startAsDesktopUser: (_, _) => throw new WindowsSessionCapabilities.DesktopUserMismatchException());
        var result = tools.Open(WindowsTool.Notifications);
        Assert.Equal(new WindowsActionResult(false, LocalizationService.Source("Message.WindowsToolNeedsStandardDesktop")), result);
        Assert.Empty(started);
    }

    [Theory]
    [InlineData("mdsched.exe")]
    [InlineData("mrt.exe")]
    public void Native_maintenance_tools_start_directly_when_elevated(string name)
    {
        var started = new List<ProcessStartInfo>();
        var launcher = new NativeMaintenanceLauncher
        {
            Exists = _ => true, Elevated = () => true, Start = info => { started.Add(info); return null; },
        };
        launcher.Launch(name);
        var info = Assert.Single(started);
        Assert.False(info.UseShellExecute);
        Assert.Equal(NativeMaintenanceLauncher.Resolve(name), info.FileName);

        started.Clear();
        new NativeMaintenanceLauncher { Exists = _ => true, Elevated = () => false, Start = i => { started.Add(i); return null; } }.Launch(name);
        Assert.True(Assert.Single(started).UseShellExecute);
    }

    [Fact]
    public void Event_viewer_console_is_absolute_and_goes_through_mmc_when_elevated()
    {
        var console = System32("eventvwr.msc");
        var elevated = WindowsTools.NativeStart(console, elevated: true);
        Assert.Equal((false, System32("mmc.exe")), (elevated.UseShellExecute, elevated.FileName));
        Assert.Equal(new[] { console }, elevated.ArgumentList);
        var standard = WindowsTools.NativeStart(console, elevated: false);
        Assert.Equal((true, console), (standard.UseShellExecute, standard.FileName));
    }

    [Theory]
    [InlineData("https://github.com/rsehenth/WinCore-Manager")]
    [InlineData("ms-windows-store://pdp/?ProductId=9NBLGGH4NNS1")]
    public void Elevated_web_and_store_addresses_open_as_the_desktop_user(string address)
    {
        var desktop = new List<(string Image, string Arguments)>();
        Assert.True(WindowsExternalNavigation.Start(new ProcessStartInfo(address) { UseShellExecute = true }, elevated: true,
            (image, arguments) => desktop.Add((image, arguments))));
        Assert.Equal([(Explorer, $"\"{new Uri(address).AbsoluteUri}\"")], desktop);
    }

    [Fact]
    public void Elevated_address_without_a_provable_desktop_user_is_not_opened()
    {
        Assert.False(WindowsExternalNavigation.Start(new ProcessStartInfo("https://github.com/rsehenth") { UseShellExecute = true },
            elevated: true, (_, _) => throw new WindowsSessionCapabilities.DesktopUserMismatchException()));
    }

    private static WindowsToolLaunch Plan(WindowsTool tool, bool elevated)
    {
        var path = tool switch
        {
            WindowsTool.StartupApps => "ms-settings:startupapps",
            WindowsTool.InstalledApps => "ms-settings:appsfeatures",
            WindowsTool.RecycleBin => "shell:RecycleBinFolder",
            WindowsTool.Notifications => "ms-settings:notifications",
            WindowsTool.DiskCleanup => System32("cleanmgr.exe"),
            WindowsTool.Performance => System32("SystemPropertiesPerformance.exe"),
            WindowsTool.SystemProtection => System32("SystemPropertiesProtection.exe"),
            WindowsTool.TaskScheduler => System32("taskschd.msc"),
            WindowsTool.DeviceManager => System32("devmgmt.msc"),
            WindowsTool.DiskManagement => System32("diskmgmt.msc"),
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };
        return WindowsTools.Plan(tool, path, tool == WindowsTool.DiskCleanup ? @"C:\" : null, elevated)!;
    }
}
