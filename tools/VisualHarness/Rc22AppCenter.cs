using System.IO;
using System.Diagnostics;
using System.Windows;
using WinCoreManager;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureRc22AppCenterAsync(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        var clock = Stopwatch.StartNew();
        var measurements = new List<string>();
        main.NavItems.Single(item => item.ViewModel is EssentialsViewModel).IsSelected = true;
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
        measurements.Add($"App Center render callback: {clock.Elapsed.TotalMilliseconds:F1} ms");
        await Settle(800);
        var hub = main.Essentials.AppHub!;
        var view = Descendant<WinCoreManager.Views.AppHubView>(window);
        var sidebar = (System.Windows.Controls.ListBox)view.FindName("CategoryList");
        var list = (System.Windows.Controls.ListBox)view.FindName("CatalogApps");
        if (!sidebar.IsVisible || list.Items.Count != EssentialAppCatalog.Apps.Count)
            throw new InvalidOperationException("The complete catalog and category sidebar must be visible at entry.");
        Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-catalog-all.png"), scale);
        foreach (var name in new[] { "Opera GX", "Rufus", "Ventoy" })
        {
            clock.Restart();
            hub.SearchText = name;
            await hub.SearchTask;
            measurements.Add($"Search {name}: {clock.Elapsed.TotalMilliseconds:F1} ms");
            await Settle(400);
            var card = hub.CatalogCards.Single(app => app.Name == name);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{name.Replace(" ", "-")}.png"), scale);
            if (name != "Opera GX") card.IsSelected = true;
        }
        hub.SearchText = "";
        hub.SelectedCategory = AppCategory.Utilities;
        await hub.SearchTask;
        await Settle(400);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-utilities.png"), scale);
        var receipts = new WinGetInterruptionStore(Path.Combine(directory, "simulated-queue"), () => null);
        main.Essentials.TryReservePackageChange = (PackageChangeKind kind, string target, out PackageChangeReservation? lease) =>
        {
            lease = new(receipts.BeginExternal(kind, target), () => { });
            return true;
        };
        main.Essentials.ConfirmInstallation = _ => true;
        await hub.InstallCommand.ExecuteAsync(null);
        if (hub.Queue.Count != 2 || hub.Queue.Any(row => row.Progress.State != AppInstallState.Installed))
            throw new InvalidOperationException("Simulated portable queue failed.");
        await Settle(400);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-queue.png"), scale);
        using var process = Process.GetCurrentProcess();
        measurements.Add($"Working set: {process.WorkingSet64} bytes; private bytes: {process.PrivateMemorySize64} bytes");
        File.WriteAllLines(Path.Combine(directory, $"{tag}-measurements.txt"), measurements);
    }
}
