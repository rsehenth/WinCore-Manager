using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Components;
using WinCoreManager.Views;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class Rc21AppCenterCatalogTests
{
    [Fact]
    public Task Contrast_halo_is_local_to_opted_in_icons() => WpfTestThread.Run(() =>
    {
        var pixel = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 255, 0, 40, 255 }, 4);
        var plain = new AppIcon { Source = pixel };
        var highlighted = new AppIcon { Source = pixel, ContrastHalo = true };
        Assert.Null(plain.Picture.Effect);
        Assert.NotNull(highlighted.Picture.Effect);
        Assert.Same(pixel, highlighted.Picture.Source);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Compact_filters_scroll_without_changing_standard_layout() => WpfTestThread.Run(() =>
    {
        var view = new AppHubView();
        var window = new Window { Content = view, Width = 600, Height = 390, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        try
        {
            window.Show(); window.UpdateLayout();
            var filters = Assert.IsType<ScrollViewer>(view.FindName("FilterScroll"));
            Assert.Equal(ScrollBarVisibility.Auto, filters.HorizontalScrollBarVisibility);
            window.Height = 720; window.UpdateLayout();
            Assert.Equal(ScrollBarVisibility.Disabled, filters.HorizontalScrollBarVisibility);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });
    [Fact]
    public void Catalog_and_legacy_kit_keep_distinct_identities()
    {
        Assert.Equal(74, EssentialAppCatalog.Apps.Count);
        Assert.Equal(74, EssentialAppCatalog.Apps.Select(app => app.Id).Distinct(StringComparer.Ordinal).Count());
        foreach (var (id, package) in new[] { ("rufus", "Rufus.Rufus"), ("ventoy", "Ventoy.Ventoy") })
        {
            Assert.Equal(AppCategory.Utilities, Assert.Single(EssentialAppCatalog.Apps, app => app.Id == id).Category);
            Assert.Equal(package, AppCenterCatalog.PackageFor(id)?.Id);
            Assert.Equal("winget", AppCenterCatalog.PackageFor(id)?.Source);
        }
        Assert.Single(EssentialAppCatalog.Apps, app => app.Id == "opera-gx");
        Assert.DoesNotContain(EssentialAppCatalog.Apps, app => app.Id == "vc-redist");
        Assert.Null(AppCenterCatalog.PackageFor("vc-redist"));
        var legacy = Assert.Single(AppCenterCatalog.ConvertLegacyKit(["vc-redist"]));
        Assert.Equal(new AppPackageIdentity("Microsoft.VCRedist.2015+.x64", "winget"), legacy);
        Assert.Equal(legacy.Id, AppCenterCatalog.PackageByIdentity(legacy.Id)?.Id);
        Assert.Equal("winget:Microsoft.VCRedist.2015+.x64", AppCenterCatalog.SelectionKey(legacy));
        Assert.Null(AppCenterCatalog.PackageFor("vc-aio"));
        Assert.Null(AppCenterCatalog.PackageFor("soulseek"));
        Assert.Equal(AppCategory.Utilities, Assert.Single(EssentialAppCatalog.Apps, app => app.Id == "soulseek").Category);
    }

    [Fact]
    public Task Portable_descriptions_are_localized_without_corruption() => WpfTestThread.Run(() =>
    {
        try
        {
            LocalizationService.Current.Apply("pt-BR");
            Assert.Equal("Ferramenta para criar unidades USB inicializ\u00e1veis a partir de imagens ISO, utilizada na instala\u00e7\u00e3o e recupera\u00e7\u00e3o de sistemas operacionais.", EssentialAppCatalog.Apps.Single(app => app.Id == "rufus").Description);
            Assert.Equal("Ferramenta para criar unidades USB multiboot, permitindo inicializar diferentes imagens de sistemas operacionais sem precisar formatar novamente a unidade a cada imagem adicionada.", EssentialAppCatalog.Apps.Single(app => app.Id == "ventoy").Description);
            LocalizationService.Current.Apply("en-US");
            Assert.Equal("Utility for creating bootable USB drives from ISO images, used for operating system installation and recovery.", EssentialAppCatalog.Apps.Single(app => app.Id == "rufus").Description);
            Assert.Equal("Tool for creating multiboot USB drives, allowing different operating system images to be booted without reformatting the drive for each additional image.", EssentialAppCatalog.Apps.Single(app => app.Id == "ventoy").Description);
        }
        finally { LocalizationService.Current.Apply("pt-BR"); }
        return Task.CompletedTask;
    });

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
                Assert.Equal(language == "pt-BR"
                    ? "Cliente de compartilhamento de arquivos ponto a ponto (P2P), voltado principalmente à música, com pesquisa de arquivos, compartilhamento de pastas e comunicação entre usuários."
                    : "Peer-to-peer (P2P) file-sharing client focused primarily on music, featuring file search, folder sharing and communication between users.",
                    model.Results.Single(row => row.App.Id == "soulseek").Description);
            }
        }
        finally { LocalizationService.Current.Apply("pt-BR"); }
        return Task.CompletedTask;
    });
}
