using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Tests;

public sealed partial class AppCenter2Tests
{
    [Fact]
    public void An_installer_without_signature_is_flagged_wherever_its_description_says_so_and_in_the_install_route()
    {
        var portuguese = CultureInfo.GetCultureInfo("pt-BR");
        Assert.All(EssentialAppCatalog.Apps, app =>
        {
            var text = LocalizationService.Resources.GetString($"Essentials.App.{app.Id}", portuguese)!;
            var warns = text.Contains("não tem assinatura", StringComparison.OrdinalIgnoreCase) || text.Contains("não têm assinatura", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("sem assinatura", StringComparison.OrdinalIgnoreCase) || text.Contains("não tem assinatura de código", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("ainda não tem", StringComparison.OrdinalIgnoreCase) && text.Contains("assinatura de código", StringComparison.OrdinalIgnoreCase);
            Assert.True(warns == app.UnsignedInstaller, app.Id);
        });
        Assert.True(AppCenterCatalog.HasUnsignedInstaller("xingkongliang.SkillsManager", "winget"));
        Assert.False(AppCenterCatalog.HasUnsignedInstaller("Git.Git", "winget"));
    }

    [Fact]
    public void Catalog_entries_have_distinct_exact_identities_and_approved_pages()
    {
        var apps = EssentialAppCatalog.Apps;
        Assert.Equal(apps.Count, apps.Select(app => app.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var packages = apps.Select(app => AppCenterCatalog.PackageFor(app.Id)).Where(p => p is not null).Select(p => p!).ToArray();
        Assert.All(packages, package => Assert.True(AppPackageIdentity.IsValid(package.Id, package.Source)));
        Assert.Equal(packages.Length, packages.Select(package => AppPackageIdentity.From(package).Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var app in apps)
        {
            Assert.True(EssentialNavigation.IsApprovedPage(app.Page));
            foreach (var language in new[] { "pt-BR", "en-US" })
                Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString($"Essentials.App.{app.Id}", CultureInfo.GetCultureInfo(language))));
            if (AppCenterCatalog.PackageFor(app.Id) is { } package)
                Assert.Equal(app.Id, AppCenterCatalog.RecommendedKey(package.Id, package.Source));
        }
    }
}

public sealed partial class AppCenterInventoryTests
{
    [Theory]
    [InlineData("0.0.0.0", false)]
    [InlineData("", false)]
    [InlineData("not-a-version", false)]
    [InlineData("158.0.4370.33", true)]
    public void Edge_registration_requires_a_valid_nonzero_version(string version, bool expected) =>
        Assert.Equal(expected, WinGetService.IsRegisteredEdgeVersion(version));
}
