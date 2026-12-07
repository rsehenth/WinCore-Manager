using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureRc21MaintenanceAsync(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Maintenance)).IsSelected = true;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var page = Descendants<MaintenancePage>(window).Single();
        var scroll = (ScrollViewer)page.FindName("PageScroll");
        foreach (var name in new[] { "MrtCard", "MemoryCard", "AdvancedRecoveryCard", "DiskSection", "WindowsEventsCard" })
        {
            var card = (FrameworkElement)page.FindName(name);
            card.BringIntoView();
            await Settle(200);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{name}.png"), scale);
        }
        var loc = LocalizationService.Current;
        var dialog = LocalizedDialog.CreateConfirmation(window, loc["Maintenance.AdvancedRecovery.ExternalTitle"],
            loc["Maintenance.AdvancedRecovery.ExternalMessage"], "Message.Yes", "Message.No");
        dialog.ShowActivated = false;
        dialog.Show();
        try
        {
            await Settle(80);
            Shot((FrameworkElement)VisualTreeHelper.GetChild(dialog, 0), Path.Combine(directory, $"{tag}-external-dialog.png"), scale);
        }
        finally { dialog.Close(); }
        File.WriteAllText(Path.Combine(directory, $"{tag}-scroll.txt"), $"extent={scroll.ExtentHeight}, viewport={scroll.ViewportHeight}, offset={scroll.VerticalOffset}");
    }
}
