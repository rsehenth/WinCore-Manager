using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Tests;

public sealed partial class AppCenter2Tests
{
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
