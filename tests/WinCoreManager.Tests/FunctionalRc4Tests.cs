using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class FunctionalRc4Tests
{
    [Fact]
    public void App_kit_uses_only_catalog_identities()
    {
        Assert.Equal(["git", "vscode"], AppCenterCatalog.ValidateKit(["git", "vscode", "git"]));
        Assert.Throws<ArgumentException>(() => AppCenterCatalog.ValidateKit(["git", "unlisted"]));
        Assert.Null(AppCenterCatalog.PackageFor("nvidia"));
    }

    [Fact]
    public async Task Driver_executor_still_requires_an_elevated_machine_scoped_service()
    {
        var service = new DriverUpdateService(new WindowsDriverPlatform(false), "");
        Assert.Equal(OperationAccess.Unsupported, service.InstallationAccess);
        var plan = new DriverInstallPlan([], [], [], false, true, ImpactVerified: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.InstallAsync(plan, _ => true, CancellationToken.None));
    }

    [Fact]
    public void Privacy_has_a_fixed_catalog_without_security_setters()
    {
        Assert.Equal(8, PrivacyService.Options.Count);
        Assert.DoesNotContain(PrivacyService.Options, option => option.Id == "defender");
        // "Publicação de atividades" foi removida do catálogo a pedido do produto (v1.0).
        Assert.DoesNotContain(PrivacyService.Options, option => option.Id == "activity-history");
    }

    [Fact]
    public void Unknown_Appx_is_inventory_only_even_with_eligible_metadata()
    {
        var package = new OptionalPackage("Contoso.Test_abc", "Contoso.Test_1.0.0.0_x64__abc",
            "Contoso", "1.0.0.0", true);
        Assert.Equal("OutsideCatalog", OptionalWindowsApps.ProtectionReason(package));
    }
}
