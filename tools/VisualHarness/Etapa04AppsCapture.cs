using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using WinCoreManager;
using WinCoreManager.Components;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureEtapa04AppsAsync(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        main.NavItems.Single(item => item.ViewModel is EssentialsViewModel).IsSelected = true;
        await Settle(1200);
        var hub = main.Essentials.AppHub!;
        var view = Descendant<AppHubView>(window);
        if (!view.IsVisible) throw new InvalidOperationException("App Center is not visible.");

        var catalog = (ListBox)view.FindName("CatalogApps")!;
        var targetIds = new[] { "markdown-core", "argus", "arke", "prism", "rustyrar", "affine" };
        var allCount = hub.CatalogCards.Count;
        var hasMarkText = hub.CatalogCards.Any(c => c.Key == "marktext");
        if (allCount != 93) throw new InvalidOperationException($"Expected 93 apps, got {allCount}.");
        if (hasMarkText) throw new InvalidOperationException("MarkText is still present in the catalog.");

        var iconRows = new List<string>();
        var captureSingle = Args.ContainsKey("categories");
        var targets = new (AppCategory Category, string AppId, string FileSlug)[]
        {
            (AppCategory.Productivity, "markdown-core", "productivity-markdown-core"),
            (AppCategory.Utilities, "argus", "utilities-argus-arke"),
            (AppCategory.Media, "prism", "media-prism"),
            (AppCategory.Productivity, "affine", "productivity-affine"),
            (AppCategory.Utilities, "rustyrar", "utilities-rustyrar"),
        };

        foreach (var (category, appId, slug) in targets)
        {
            hub.SelectedFilter = AppHubFilter.All;
            hub.SearchText = "";
            hub.SelectedCategory = category;
            await Settle(450);

            var item = catalog.Items.Cast<AppHubCard>().FirstOrDefault(c => c.Key == appId)
                ?? throw new InvalidOperationException($"Missing card {appId} in {category}.");
            catalog.ScrollIntoView(item);
            await Settle(350);

            var sv = Descendant<ScrollViewer>(catalog);
            sv.ScrollToBottom();
            await Settle(250);

            if (appId is "markdown-core" or "affine" or "rustyrar")
            {
                catalog.ScrollIntoView(item);
                await Settle(250);
            }

            if (captureSingle || category == AppCategory.Utilities)
            {
                Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{slug}.png"), scale);
            }
        }

        // Capture a clean search result check for each new app on dark/light when requested
        hub.SelectedCategory = AppCategory.All;
        hub.SelectedFilter = AppHubFilter.All;
        await Settle(300);

        // Record icon sources across the entire catalog
        foreach (var id in targetIds)
        {
            var card = hub.CatalogCards.First(c => c.Key == id);
            var art = EssentialApp.BundledArt(id);
            var src = art is BitmapImage { UriSource: { } uri } ? uri.OriginalString.Split("component/")[^1]
                : art is not null ? "bitmap-source" : "MISSING";
            iconRows.Add($"{id}\t{card.Name}\t{card.Card!.App.Category}\t{card.InstallMethod}\t{card.PageButtonLabel}\t{src}");
        }
        iconRows.Add($"__summary__\tcount={allCount}\tmarktext_present={hasMarkText}");
        File.WriteAllLines(Path.Combine(directory, $"{tag}-audit.tsv"), iconRows);

        if (Args.ContainsKey("search-check"))
        {
            foreach (var (query, slug) in new[] { ("Markdown Core", "search-markdown-core"), ("Argus", "search-argus"), ("Arke", "search-arke"), ("Prism Download Manager", "search-prism"), ("RustyRAR", "search-rustyrar"), ("AFFiNE", "search-affine") })
            {
                hub.SearchText = query;
                await hub.SearchTask;
                await Settle(350);
                Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{slug}.png"), scale);
            }
        }
    }
}
