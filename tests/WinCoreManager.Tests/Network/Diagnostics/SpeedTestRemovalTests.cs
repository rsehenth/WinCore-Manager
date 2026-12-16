using System.Reflection;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests.Network.Diagnostics;

public sealed class SpeedTestRemovalTests
{
    [Fact]
    public void Assembly_has_no_integrated_speed_test_engine_types()
    {
        var assembly = typeof(NetworkDiagnosticViewModel).Assembly;
        var forbiddenNames = new[]
        {
            "CloudflareSpeedTestEngine",
            "LibreSpeedEngine",
            "NetworkSpeedTestService",
            "SpeedTestSupport",
            "SpeedTestRunner",
            "SpeedTestHttp",
            "SpeedTestResult",
            "SpeedTestProvider",
            "SpeedTestLimits",
            "SpeedTestProgress",
            "SpeedTestStatus",
            "SpeedTestPhase",
        };
        var forbidden = assembly.GetTypes()
            .Where(type => type.Namespace == "WinCoreManager.Services.Network.Diagnostics.SpeedTest" ||
                           forbiddenNames.Contains(type.Name, StringComparer.Ordinal))
            .Select(type => type.FullName)
            .ToArray();
        Assert.Empty(forbidden);
    }

    [Fact]
    public void View_model_has_no_integrated_speed_test_commands_or_state()
    {
        var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var type = typeof(NetworkDiagnosticViewModel);
        foreach (var name in new[]
                 {
                     "StartSpeedTestCommand", "SelectedProvider", "IsCloudflareSelected", "IsLibreSpeedSelected",
                     "SpeedStatusText", "SpeedProgress", "SpeedPhaseText", "SpeedDownloadText", "SpeedUploadText",
                     "HasSpeedResult", "SpeedLimitedByCap", "SpeedDataCapText", "SpeedPrivacyText",
                 })
        {
            Assert.Null(type.GetProperty(name, flags));
        }
        foreach (var name in new[]
                 {
                     "OpenCloudflareCommand", "OpenLibreSpeedCommand", "OpenFastCommand", "OpenSpeedtestCommand",
                 })
        {
            Assert.NotNull(type.GetProperty(name, flags));
        }
        Assert.Null(type.GetField("_speedTest", flags));
    }

    [Fact]
    public void Source_tree_has_no_integrated_speed_test_implementation_or_endpoints()
    {
        var source = SourceRoot();
        var forbiddenTokens = new[]
        {
            "CloudflareSpeedTestEngine",
            "LibreSpeedEngine",
            "NetworkSpeedTestService",
            "SpeedTestRunner",
            "SpeedTestHttp",
            "SpeedTestModels",
            "SpeedTestLimits",
            "SpeedTestProvider",
            "speed.cloudflare.com/__down",
            "librespeed.org/backend-servers/servers.php",
            "garbage.php",
            "empty.php",
            "Network.Diagnostics.Speed.",
            "Network.Diagnostics.Action.StartSpeedTest",
            "NetworkDiagnostics.SpeedTest.",
        };
        var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetExtension(path) is ".cs" or ".xaml")
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToArray();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (var token in forbiddenTokens)
            {
                Assert.False(text.Contains(token, StringComparison.Ordinal), $"{file}: {token}");
            }
        }
        Assert.False(Directory.Exists(Path.Combine(source, "Services", "Network", "Diagnostics", "SpeedTest")));
        Assert.False(File.Exists(Path.Combine(source, "Models", "Network", "SpeedTestModels.cs")));
    }

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WinCoreManager.sln")))
        {
            dir = dir.Parent;
        }
        return Path.Combine(dir!.FullName, "src", "WinCoreManager");
    }
}
