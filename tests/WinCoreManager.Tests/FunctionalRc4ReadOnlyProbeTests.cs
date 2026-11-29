using System.IO;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class FunctionalRc4ReadOnlyProbeTests
{
    [Fact]
    public async Task Windows_inventory_probes_when_explicitly_enabled()
    {
        if (Environment.GetEnvironmentVariable("WINCORE_PROBE_FUNCTIONAL_READS") != "1") return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var packages = await OfficialAppx.ReadAsync(deadline.Token);
        Assert.NotNull(packages);
        Assert.NotEmpty(packages);
        Assert.Contains(packages, row => row.Protection == "Framework");
        var protections = await WindowsProtectionInventory.ReadAsync(deadline.Token);
        Assert.Contains(protections, row => row.Id == "uac" && row.State != ProtectionState.Unknown);
        Assert.Contains(protections, row => row.Id == "firewall-public" && row.State != ProtectionState.Unknown);
        var startup = await new StartupInventory([new StartupStoreTaskSource()]).LoadAsync(deadline.Token);
        Assert.All(startup.Entries, row => Assert.False(row.CanChange));
        Assert.NotEmpty(startup.Entries);
    }

    [Fact]
    public async Task Vendor_icons_decode_and_cache_when_explicitly_enabled()
    {
        if (Environment.GetEnvironmentVariable("WINCORE_PROBE_FUNCTIONAL_ICONS") != "1") return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var root = Directory.CreateTempSubdirectory("wincore-icon-probe-").FullName;
        try
        {
            var cache = new AppCenterIcons(new FunctionalStateStore(root));
            foreach (var id in new[] { "git", "vscode", "klite", "desktop8" })
            {
                var icon = await cache.ReadAsync(id, deadline.Token);
                Assert.True(icon is { IsFrozen: true }, id);
                Assert.Same(icon, await cache.ReadAsync(id, deadline.Token));
            }
            Assert.True(File.Exists(Path.Combine(root, "git.json")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Windows_offline_WUA_and_driver_probes_when_explicitly_enabled()
    {
        if (Environment.GetEnvironmentVariable("WINCORE_PROBE_FUNCTIONAL_READS") != "1") return;
        var platform = new WindowsDriverPlatform(online: false);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var service = new DriverUpdateService(platform, string.Empty);
        var installed = await service.InventoryAsync(deadline.Token);
        Assert.NotEmpty(installed);
        Assert.Contains(installed, row => row.IsSigned == true && row.Version.Length > 0);
        _ = await service.HistoryAsync(deadline.Token);
        _ = await service.SearchAsync(deadline.Token);
    }
}
