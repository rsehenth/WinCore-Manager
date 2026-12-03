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
        Assert.All(packages, package => Assert.NotNull(OptionalWindowsApps.Find(package.Family)));
        Assert.All(packages, package => Assert.True(package.IsMain));
        var rows = OptionalWindowsApps.Describe(packages);
        Assert.Equal(rows.Count, rows.Select(row => row.Family).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var protections = await WindowsProtectionInventory.ReadAsync(deadline.Token);
        Assert.Contains(protections, row => row.Id == "uac" && row.State != ProtectionState.Unknown);
        Assert.Contains(protections, row => row.Id == "firewall-public" && row.State != ProtectionState.Unknown);
        var startup = await new StartupInventory([new StartupStoreTaskSource()]).LoadAsync(deadline.Token);
        Assert.All(startup.Entries, row => Assert.Equal(row.Protection is null && row.Status != StartupStatus.Unknown, row.CanChange));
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

    [Fact]
    public async Task Windows_online_WUA_driver_search_is_read_only_when_explicitly_enabled()
    {
        if (Environment.GetEnvironmentVariable("WINCORE_PROBE_DRIVER_WUA") != "1") return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var service = new DriverUpdateService(new WindowsDriverPlatform(), string.Empty);
        var inventory = await service.InventoryAsync(deadline.Token);
        Assert.Contains(inventory, item => item is { Present: true, PnpHardwareIds.Length: > 0, IsSigned: true });
        var search = await service.SearchAsync(deadline.Token);
        Assert.True(search.OfficialWindowsUpdate && !search.Partial, "Expected a complete public Windows Update search.");
        Assert.All(search.Candidates, candidate => Assert.True(DriverIdentity.Of(candidate).IsValid));
        Console.WriteLine($"Read-only WUA: {search.Candidates.Count} driver offer(s), {inventory.Count(item => item.Present)} present devices.");
    }
}
