using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.Localization;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureFunctional(Window shell, MainViewModel model, string output, string tag, double scale)
    {
        var apps = model.Essentials.AppHub ?? throw new InvalidOperationException("Missing functional AppHub.");
        var privacy = model.Privacy ?? throw new InvalidOperationException("Missing functional privacy.");
        var windowsApps = model.WindowsApps ?? throw new InvalidOperationException("Missing functional Windows Apps.");

        async Task SettleAndSave(FrameworkElement visual, string suffix)
        {
            await Settle(500);
            Shot(visual, Path.Combine(output, $"{tag}-{suffix}.png"), scale);
        }
        void Navigate(ViewModelBase destination) => model.NavItems.Single(item => ReferenceEquals(item.ViewModel, destination)).IsSelected = true;
        async Task Complete(Task? task)
        {
            if (task is not null) await task.WaitAsync(TimeSpan.FromSeconds(100));
            await shell.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }

        var surface = (FrameworkElement)shell.Content;
        Navigate(model.Essentials);
        await Complete(apps.RefreshCommand.ExecutionTask);
        _ = Descendant<AppHubView>(shell);
        await SettleAndSave(surface, "01-apps");

        Navigate(model.Startup);
        await Complete(model.Startup.RefreshCommand.ExecutionTask);
        _ = Descendant<StartupPage>(shell);
        await SettleAndSave(surface, "02-startup");

        Navigate(privacy);
        await Complete(privacy.RefreshCommand.ExecutionTask);
        _ = Descendant<PrivacyView>(shell);
        privacy.Presentation.SelectedTab = 1;
        await SettleAndSave(surface, "03-privacy");
        privacy.Presentation.SelectedTab = 3;
        await SettleAndSave(surface, "03b-protections");

        Navigate(model.Uninstallers);
        await Settle(300);
        var uninstaller = Descendant<UninstallersPage>(shell);
        var open = DescendantsOf<Button>(uninstaller).Single(button => Equals(button.Content, LocalizationService.Current["Optional.Open"]));
        ((IInvokeProvider)new ButtonAutomationPeer(open).GetPattern(PatternInterface.Invoke)).Invoke();
        await Settle(250);
        var appxWindow = Application.Current.Windows.OfType<WindowsAppsWindow>().Single();
        try
        {
            await Complete(windowsApps.RefreshCommand.ExecutionTask);
            await SettleAndSave((FrameworkElement)appxWindow.Content, "04-windows-apps");
        }
        finally { appxWindow.Close(); }

        File.WriteAllLines(Path.Combine(output, tag + "-leituras.txt"),
        [
            $"WinGet suportados: {apps.CatalogCards.Count}; detectados: {apps.CatalogCards.Count(row => row.Installed)}",
            $"Inicializar: {model.Startup.Rows.Count}",
            $"Políticas: {privacy.Options.Count}; leituras de proteção: {privacy.Protections.Count}",
            $"Appx disponível: {windowsApps.InventoryAvailable}; pacotes: {windowsApps.Apps.Count}; elegíveis: {windowsApps.Apps.Count(row => row.CanRemove)}",
        ]);
    }

    private static IEnumerable<T> DescendantsOf<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var item = System.Windows.Media.VisualTreeHelper.GetChild(root, index);
            if (item is T match) yield return match;
            foreach (var descendant in DescendantsOf<T>(item)) yield return descendant;
        }
    }
}
