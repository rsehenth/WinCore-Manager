using System.IO;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureRc21AppCenterAsync(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        main.NavItems.Single(item => item.ViewModel is EssentialsViewModel).IsSelected = true;
        await Settle(1500);
        var hub = main.Essentials.AppHub!;
        var view = Descendant<AppHubView>(window);
        foreach (var query in new[] { "Opera", "Visual C++", "uv", "K-Lite", ".NET Framework 3.5", "Soulseek" })
        {
            hub.SearchText = query;
            await hub.SearchTask;
            await Settle(450);
            if (!view.IsVisible) throw new InvalidOperationException("App Center is not visible.");
            var name = query.Replace(" ", "-").Replace("+", "plus");
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{name}.png"), scale);
            if (window.Height <= 420 && view.FindName("WinGetResults") is ListBox results)
            {
                Descendant<ScrollViewer>(results).ScrollToVerticalOffset(80);
                await Settle(150);
                Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{name}-scroll.png"), scale);
            }
        }
    }
}
