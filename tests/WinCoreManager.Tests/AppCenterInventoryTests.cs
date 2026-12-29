using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Tests;

public sealed partial class AppCenterInventoryTests
{
    private static readonly WinGetPackage Chrome = AppCenterCatalog.PackageFor("chrome")!;
    private static readonly WinGetPackage Firefox = AppCenterCatalog.PackageFor("firefox")!;
    private static readonly WinGetPackage Teams = AppCenterCatalog.PackageFor("teams")!;

    private static AppInventorySource Source(InventoryReadState state, params WinGetPackage[] positives) =>
        new(state, 1, positives.ToDictionary(AppPackageIdentity.From, _ => new EssentialDetection(EssentialState.Installed, "1")));

    [Theory]
    [InlineData((int)InventoryReadState.Partial)]
    [InlineData((int)InventoryReadState.TimedOut)]
    [InlineData((int)InventoryReadState.Unavailable)]
    public void Partial_sources_keep_exact_positives_and_never_prove_absence(int state)
    {
        var incomplete = (InventoryReadState)state;
        var registry = Source(InventoryReadState.Complete, Chrome);
        var store = Source(incomplete, Teams);
        var winget = Source(incomplete, Firefox, Chrome);
        Assert.Equal(EssentialState.Installed, WinGetService.ConsolidateInventory(AppPackageIdentity.From(Chrome), registry, store, winget).State);
        Assert.Equal(EssentialState.Installed, WinGetService.ConsolidateInventory(AppPackageIdentity.From(Firefox), registry, store, winget).State);
        Assert.Equal(EssentialState.Installed, WinGetService.ConsolidateInventory(AppPackageIdentity.From(Teams), registry, store, winget).State);
        Assert.Equal(EssentialState.NotVerified, WinGetService.ConsolidateInventory(new("Other.App", "winget"), registry, store, winget).State);
        Assert.Equal(EssentialState.NotVerified, WinGetService.ConsolidateInventory(new("Other.App", "winget"), winget, store, registry).State);
    }

    [Fact]
    public void Fresh_complete_sources_can_confirm_removal_and_supersede_a_partial_result()
    {
        var chrome = AppPackageIdentity.From(Chrome);
        var empty = Source(InventoryReadState.Complete);
        var partial = Source(InventoryReadState.Partial, Chrome);
        Assert.Equal(EssentialState.Installed, WinGetService.ConsolidateInventory(chrome, partial, empty, empty).State);
        Assert.Equal(EssentialState.NotInstalled, WinGetService.ConsolidateInventory(chrome, empty, empty, empty).State);
    }

    [Theory]
    [InlineData("Name", "Version", "Available", "Source")]
    [InlineData("Nome", "Versão", "Disponível", "Origem")]
    [InlineData("Nom", "Version", "Disponible", "Source")]
    [InlineData("名前", "バージョン", "利用可能", "ソース")]
    public void Scoped_list_preserves_exact_ids_with_blank_source_and_truncated_display_fields(
        string name, string version, string available, string source)
    {
        // ASCII padding accounts for display cells in these test headers.
        if (name == "名前")
        {
            name = name.PadRight(22);
            version = version.PadRight(15);
            available = available.PadRight(16);
        }
        var output = new ProcessRunResult
        {
            Output = [
                $"{name,-22}  {"ID",-25}  {version,-15}  {available,-16}  {source}",
                new string('-', 95),
                Row("Google Chro…", "Google.Chrome", "1.2.3"),
                Row("Google Chrome machine", "Google.Chrome", "1.2.3", "winget"),
                Row("Mozilla Firefox", "Mozilla.Firefox", "123…"),
            ],
        };
        if (name.StartsWith("名前"))
            output.Output[0] = $"名前{new string(' ', 20)}ID{new string(' ', 25)}バージョン{new string(' ', 7)}利用可能{new string(' ', 10)}ソース";
        var inventory = WinGetService.ReadCatalogInventory(output, AppCatalogState.Ready, "winget", [Chrome, Firefox], 10);
        Assert.True(inventory.Complete);
        Assert.Equal(new(EssentialState.Installed, "1.2.3"), inventory.Matches[AppPackageIdentity.From(Chrome)]);
        Assert.Equal(new(EssentialState.Installed), inventory.Matches[AppPackageIdentity.From(Firefox)]);
    }

    [Fact]
    public void Truncated_capture_keeps_valid_rows_and_never_uses_truncated_ids_or_the_wrong_source()
    {
        var result = new ProcessRunResult
        {
            OutputIncomplete = true,
            Output = [Row("Name", "Id", "Version", "Source"), new string('-', 90),
                Row("Chrome", "Google.Chrome", "1"), Row("Firefox", "Mozilla.Firef…", "2"),
                Row("Firefox", "Mozilla.Firefox", "2", "msstore")],
        };
        var inventory = WinGetService.ReadCatalogInventory(result, AppCatalogState.TimedOut, "winget", [Chrome, Firefox], 12000);
        Assert.Equal(InventoryReadState.TimedOut, inventory.State);
        Assert.Equal(new(EssentialState.Installed, "1"), inventory.Matches[AppPackageIdentity.From(Chrome)]);
        Assert.Single(inventory.Matches);
        var untrusted = WinGetService.ReadCatalogInventory(result, AppCatalogState.UntrustedSource, "winget", [Chrome, Firefox], 1);
        Assert.Empty(untrusted.Matches);
    }

    [Fact]
    public void Exact_id_with_different_versions_is_one_installation_with_version_unknown()
    {
        var output = string.Join('\n', Row("Name", "Id", "Version"), new string('-', 80),
            Row("Chrome user", "Google.Chrome", "2"), Row("Chrome machine", "Google.Chrome", "3"));
        var inventory = WingetTableParser.ParseAppInventory(output, "winget", out var complete)!;
        Assert.True(complete);
        Assert.Single(inventory);
        Assert.Equal(new(EssentialState.Installed), inventory[Chrome.Id]);
    }

    [Fact]
    public void WinGet_alias_matches_the_same_product_and_skips_other_editions()
    {
        var result = new ProcessRunResult
        {
            Output = [Row("Name", "Id", "Version"), new string('-', 80),
                Row("Chrome Beta", "Google.Chrome.Beta", "3"), Row("Chrome", "Google.Chrome.EXE", "2")],
        };
        var inventory = WinGetService.ReadCatalogInventory(result, AppCatalogState.Ready, "winget", [Chrome], 5);
        Assert.True(inventory.Complete);
        Assert.Equal(new(EssentialState.Installed, "2"), inventory.Matches[AppPackageIdentity.From(Chrome)]);
    }

    [Fact]
    public void Msix_partial_capture_keeps_registered_healthy_packages_without_counting_staged_packages()
    {
        var xbox = AppCenterCatalog.PackageFor("xbox")!;
        var result = new ProcessRunResult
        {
            OutputIncomplete = true,
            Output = [
                """{"Family":"MSTeams_8wekyb3d8bbwe","Version":"1.0","Installed":true}""",
                """{"Family":"Microsoft.GamingApp_8wekyb3d8bbwe","Version":"2.0","Installed":false}""",
                """{"Family":"5319275A.WhatsApp"""],
        };
        var source = WinGetService.ReadStoreInventory(result, [Teams, xbox], false, 10);
        Assert.Equal(InventoryReadState.Partial, source.State);
        Assert.Equal(new(EssentialState.Installed, "1.0"), source.Matches[AppPackageIdentity.From(Teams)]);
        Assert.Equal(new(EssentialState.NotVerified), source.Matches[AppPackageIdentity.From(xbox)]);
    }

    [Fact]
    public void Registry_confirms_named_variants_and_msi_but_rejects_components_and_lookalikes()
    {
        var packages = new[] { "firefox", "artcraft", "lightshot", "stirling", "tracedraw", "opencode", "python", "winrar" }
            .Select(key => AppCenterCatalog.PackageFor(key)!).ToArray();
        var registrations = new AppInventoryRegistration[]
        {
            new("Mozilla Firefox ESR", "Mozilla Firefox ESR (x64 pt-BR)", "Mozilla", "1", true),
            new("ArtCraft", "ArtCraft", "artcraft", "1", true),
            new("ArtCraft Launcher", "ArtCraft Launcher", "Learning Machines LLC", "0.21.3", true),
            new("claimed", "ArtCraft Launcher", "Other publisher", "1", true),
            new("{30A5B3C9-2084-4063-A32A-628A98DE512B}_is1", "Lightshot-5.5.0.7", "Skillbrains", "5.5.0.7", true),
            new("{FAF46DE8-C50E-4D41-B65A-E85DA671FAD7}", "Stirling PDF", "Stirling PDF Inc.", "3.5", false),
            new("{FAF46DE8-C50E-4D41-B65A-E85DA671FAD7}", "Stirling PDF", "Stirling PDF Inc.", "3.5", true),
            new("{7E6E3B5C-4C1E-4F7B-9D7A-2B9D5C1A0E11}_is1", "TraceDraw versão 0.59.0", "TraceDraw", "0.59.0", true),
            new("other", "OpenCode 2.5.1", "OpenCode", "2.5.1", true),
            new("python", "Python 3.14.10 (64-bit)", "Python Software Foundation", "3.14.10", true),
            new("WinRAR archiver", "WinRAR 7.23 (64-bit)", "win.rar GmbH", "7.23.0", true),
        };
        var results = WinGetService.MatchRecommendedRegistrations(packages, registrations);
        var installed = results.Where(row => row.Value.State == EssentialState.Installed).Select(row => row.Key).ToArray();
        Assert.Equal(5, installed.Length);
        Assert.Contains(AppPackageIdentity.From(AppCenterCatalog.PackageFor("artcraft")!), installed);
        Assert.Contains(AppPackageIdentity.From(AppCenterCatalog.PackageFor("lightshot")!), installed);
        Assert.Contains(AppPackageIdentity.From(AppCenterCatalog.PackageFor("stirling")!), installed);
        Assert.Contains(AppPackageIdentity.From(AppCenterCatalog.PackageFor("tracedraw")!), installed);
        Assert.Contains(AppPackageIdentity.From(AppCenterCatalog.PackageFor("winrar")!), installed);
    }

    private static string Row(string name, string id, string version, string last = "") =>
        $"{name,-22}  {id,-25}  {version,-15}  {last}";
}
