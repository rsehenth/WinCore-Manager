using System.Diagnostics;
using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed partial class AppCenter2Tests
{
    [Fact]
    public void Saved_legacy_kit_migrates_without_changing_its_winget_target()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.Rc21Kit." + Guid.NewGuid().ToString("N"));
        try
        {
            var state = new FunctionalStateStore(root);
            using (state.Lock()) state.Save("kits", new[] { new { Name = "Antigo", AppIds = new[] { "vc-redist" } } });
            var kit = Assert.Single(new AppKitStore(state).Read());
            Assert.Equal(new AppPackageIdentity("Microsoft.VCRedist.2015+.x64", "winget"), Assert.Single(kit.Packages));
            Assert.Equal("winget:Microsoft.VCRedist.2015+.x64", Assert.Single(kit.AppIds));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("vc-aio", "https://www.techpowerup.com/download/visual-c-redistributable-runtime-package-all-in-one/")]
    [InlineData("soulseek", "https://www.slsknet.org/news/node/1")]
    public void External_pages_use_approved_exact_url_and_report_failure(string id, string url)
    {
        ProcessStartInfo? observed = null;
        var navigation = new EssentialNavigation(info => { observed = info; return false; });
        Assert.False(navigation.OpenAppPage(id));
        Assert.NotNull(observed);
        Assert.Equal(url, observed.FileName);
        Assert.True(observed.UseShellExecute);
        Assert.Equal("", observed.Arguments);
        Assert.False(EssentialNavigation.IsApprovedPage(new Uri(url + "?unexpected=1")));
    }

    [Fact]
    public Task Manual_cards_have_localized_buttons_and_cannot_be_selected() => WpfTestThread.Run(() =>
    {
        try
        {
            var model = new EssentialsViewModel(new EssentialNavigation(_ => false));
            foreach (var (language, label) in new[] { ("pt-BR", "Baixar"), ("en-US", "Download") })
            {
                LocalizationService.Current.Apply(language);
                foreach (var id in new[] { "vc-aio", "soulseek" })
                {
                    var card = new AppHubCard(model, model.Results.Single(row => row.App.Id == id));
                    Assert.Equal(label, card.PageButtonLabel);
                    Assert.True(card.CanOpenOfficial);
                    Assert.False(card.CanSelect);
                    card.IsSelected = true;
                    Assert.False(card.IsSelected);
                }
                // MarkText was replaced by Markdown Core, and Markdown Rust sits beside it as a preview; Argus and AFFiNE install through WinGet; the other new apps open their official GitHub repository.
                Assert.DoesNotContain(EssentialAppCatalog.Apps, app => app.Id == "marktext");
                Assert.Null(AppCenterCatalog.PackageFor("marktext"));
                Assert.Equal(107, EssentialAppCatalog.Apps.Count);
                Assert.Equal(("ArtCraft.CraftLauncher", "winget"), (AppCenterCatalog.PackageFor("artcraft")?.Id, AppCenterCatalog.PackageFor("artcraft")?.Source));
                Assert.Equal(("Skillbrains.Lightshot", "winget"), (AppCenterCatalog.PackageFor("lightshot")?.Id, AppCenterCatalog.PackageFor("lightshot")?.Source));
                Assert.Null(AppCenterCatalog.PackageFor("windows11-mct"));
                Assert.Null(AppCenterCatalog.PackageFor("windows10-mct"));
                Assert.Equal("Ray-lea.Argus", AppCenterCatalog.PackageFor("argus")?.Id);
                Assert.Equal("winget", AppCenterCatalog.PackageFor("argus")?.Source);
                Assert.Equal("ToEverything.AFFiNE", AppCenterCatalog.PackageFor("affine")?.Id);
                Assert.Equal("winget", AppCenterCatalog.PackageFor("affine")?.Source);
                Assert.Equal(("xingkongliang.SkillsManager", "winget"), (AppCenterCatalog.PackageFor("skills-manager")?.Id, AppCenterCatalog.PackageFor("skills-manager")?.Source));
                Assert.Equal(("Google.Antigravity", "winget"), (AppCenterCatalog.PackageFor("antigravity")?.Id, AppCenterCatalog.PackageFor("antigravity")?.Source));
                Assert.Single(EssentialAppCatalog.Apps, app => app.Name.Contains("Antigravity", StringComparison.OrdinalIgnoreCase));
                foreach (var (id, search, page) in new[] { ("rustyfiles", "RustyFiles", "https://github.com/gelenmedya/rustyfiles"),
                    ("framerust", "frame rust", "https://github.com/aliumutidiz/frame-rust"),
                    ("markdown-core", "Markdown Core", "https://github.com/rsehenth/markdown-core"),
                    ("markdown-rust", "Markdown Rust (Preview)", "https://github.com/rsehenth/MarkdownRust"),
                    ("arke", "Arke", "https://github.com/Koimsurai/Arke"),
                    ("prism", "Prism Download Manager", "https://github.com/FortoGraphy/prism-download-manager"),
                    ("rustyrar", "RustyRAR", "https://github.com/Sujalx77/Rustyrar"),
                    ("paperbat", "paperbat", "https://github.com/TargetZero1/paperbat"),
                    ("madify", "Madify", "https://github.com/madriztra/Madify"),
                    ("rscode", "RSCode", "https://github.com/rokartur/rscode"),
                    ("folio", "Folio Browser", "https://github.com/folio-browser/desktop"),
                    ("shadetube", "ShadeTube", "https://github.com/shadesofdeath/ShadeTube"),
                    ("zapfast", "ZapFast", "https://github.com/crmne/zapfast"),
                    ("rustdesk", "RustDesk", "https://github.com/rustdesk/rustdesk"),
                    ("image-viewer", "Image Viewer", "https://github.com/dragonofmercy/image-viewer") })
                {
                    model.SearchText = search;
                    var card = new AppHubCard(model, Assert.Single(model.Results));
                    Assert.Equal((id, page), (card.Key, EssentialAppCatalog.Apps.Single(app => app.Id == id).Page.AbsoluteUri));
                    Assert.True(card.ManualOnly && card.CanOpenOfficial && !card.CanSelect);
                    model.SearchText = "";
                }
                foreach (var id in new[] { "penpot", "excalidraw" })
                {
                    var card = new AppHubCard(model, model.Results.Single(row => row.App.Id == id));
                    Assert.Equal(LocalizationService.Current["AppHub.OpenInBrowser"], card.PageButtonLabel);
                    Assert.Equal(LocalizationService.Current["AppHub.MethodBrowser"], card.InstallMethod);
                    Assert.True(card.CanOpenOfficial);
                    Assert.False(card.CanSelect);
                    card.IsSelected = true;
                    Assert.False(card.IsSelected);
                }
            }
        }
        finally { LocalizationService.Current.Apply("pt-BR"); }
        return Task.CompletedTask;
    });
}
