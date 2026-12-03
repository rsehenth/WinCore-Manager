using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Tests;

public sealed class AppCenterExpansionTests
{
    private static readonly string[] Added =
    [
        "chrome", "firefox", "brave", "edge", "vivaldi", "opera", "opera-gx", "librewolf", "zen", "tor-browser",
        "discord", "telegram", "whatsapp", "signal", "slack", "teams", "zoom", "thunderbird", "viber", "teamspeak",
        "obs", "mediahuman", "inkscape", "steam", "battlenet", "epic", "gog", "ubisoft", "ea", "xbox",
        "uv", "github-cli", "notepad-plus-plus", "vscodium", "postman", "virtualbox", "7zip", "peazip",
        "adwcleaner", "xna", "webview2", "aspnet10"
    ];

    [Fact]
    public void New_entries_have_distinct_exact_identities_and_localized_descriptions()
    {
        var apps = EssentialAppCatalog.Apps.Where(app => Added.Contains(app.Id)).ToArray();
        Assert.Equal(42, apps.Length);
        Assert.Equal(42, apps.Select(app => app.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var packages = apps.Select(app => AppCenterCatalog.PackageFor(app.Id)!).ToArray();
        Assert.All(packages, package => Assert.True(AppPackageIdentity.IsValid(package.Id, package.Source)));
        Assert.Equal(42, packages.Select(package => AppPackageIdentity.From(package).Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var app in apps)
        {
            Assert.False(string.IsNullOrWhiteSpace(app.Publisher));
            Assert.True(EssentialNavigation.IsApprovedPage(app.Page));
            foreach (var language in new[] { "pt-BR", "en-US" })
                Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString($"Essentials.App.{app.Id}", CultureInfo.GetCultureInfo(language))));
            var package = AppCenterCatalog.PackageFor(app.Id)!;
            Assert.Equal(app.Id, AppCenterCatalog.RecommendedKey(package.Id, package.Source));
        }
        Assert.Equal(("9MV0B5HZVK9Z", "msstore"), (AppCenterCatalog.PackageFor("xbox")!.Id, AppCenterCatalog.PackageFor("xbox")!.Source));
        Assert.Equal(("9NKSQGP7F2NH", "msstore"), (AppCenterCatalog.PackageFor("whatsapp")!.Id, AppCenterCatalog.PackageFor("whatsapp")!.Source));
        Assert.Equal("MediaHuman.YouTubeToMP3Converter", AppCenterCatalog.PackageFor("mediahuman")!.Id);
    }

    [Theory]
    [InlineData(AppCategory.Browser, 10)]
    [InlineData(AppCategory.Communication, 10)]
    [InlineData(AppCategory.Media, 2)]
    [InlineData(AppCategory.Design, 1)]
    [InlineData(AppCategory.Games, 7)]
    [InlineData(AppCategory.Development, 6)]
    [InlineData(AppCategory.Utilities, 2)]
    [InlineData(AppCategory.Security, 1)]
    [InlineData(AppCategory.System, 3)]
    public void New_entries_have_expected_categories(AppCategory category, int expected) =>
        Assert.Equal(expected, EssentialAppCatalog.Apps.Count(app => Added.Contains(app.Id) && app.Category == category));

    [Theory]
    [InlineData("0.0.0.0", false)]
    [InlineData("", false)]
    [InlineData("not-a-version", false)]
    [InlineData("158.0.4370.33", true)]
    public void Edge_registration_requires_a_valid_nonzero_version(string version, bool expected) =>
        Assert.Equal(expected, WinGetService.IsRegisteredEdgeVersion(version));
}
