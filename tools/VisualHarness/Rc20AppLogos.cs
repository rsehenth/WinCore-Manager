using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using WinCoreManager;
using WinCoreManager.Components;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// Etapa 8B: Central de Apps sem Atualizar. Registra de onde veio o ícone de cada cartão e captura a lista inteira.
internal static partial class Program
{
    private static async Task CaptureRc20AppLogosAsync(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        main.NavItems.Single(item => item.ViewModel is EssentialsViewModel).IsSelected = true;
        await Settle(2500);
        var hub = Descendant<AppHubView>(window);
        foreach (var expander in DescendantsOf<Expander>(hub).ToList()) expander.IsExpanded = true;
        await Settle(5000);

        var rows = DescendantsOf<AppIcon>(hub).Where(icon => icon.DataContext is AppHubCard)
            .Select(icon => (Card: (AppHubCard)icon.DataContext, icon.Picture.Source))
            .Select(row => $"{row.Card.Name}\t" + row.Source switch
            {
                BitmapImage { UriSource: { } uri } => uri.OriginalString.Split("component/")[^1],
                null => "fallback-vetorial",
                _ => "instalacao-ou-cache",
            }).Distinct().Order(StringComparer.Ordinal).ToList();
        File.WriteAllLines(Path.Combine(directory, $"{tag}-icones.tsv"), rows);

        var scroller = Descendant<ScrollViewer>((ListBox)hub.FindName("CatalogApps")!);
        var step = Math.Max(1, scroller.ViewportHeight - 40);
        var pages = (int)Math.Ceiling(scroller.ScrollableHeight / step) + 1;
        for (var page = 0; page < pages; page++)
        {
            scroller.ScrollToVerticalOffset(page * step);
            await Settle(200);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{page + 1:00}.png"), scale);
        }
    }
}
