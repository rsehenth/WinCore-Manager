using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// Matriz de validação visual do ajuste final de Tweaks: página unificada, sem seletor de modo,
// sem categorias expansíveis e sem a seção arquivada de aplicativos em segundo plano.
internal static partial class Program
{
    private static void ConfigureTweaksRemoval(IServiceCollection services) => ConfigureEtapa15Capture(services);

    private static async Task CaptureTweaksRemovalAsync(MainWindow window, MainViewModel main, string directory, double scale)
    {
        using var bindingLog = new TextWriterTraceListener(Path.Combine(directory, "bindings.log"));
        var source = PresentationTraceSources.DataBindingSource;
        source.Switch.Level = SourceLevels.Warning;
        source.Listeners.Add(bindingLog);
        var tweaks = main.Tweaks;
        try
        {
            main.NavItems.Single(item => item.ViewModel == tweaks).IsSelected = true;
            await tweaks.OpenAsync().WaitAsync(TimeSpan.FromSeconds(15));
            await tweaks.AdvancedRead.WaitAsync(TimeSpan.FromSeconds(15));
            await Settle(400);
            var page = Descendants<TweaksPage>(window).Single();
            var scroll = (ScrollViewer)page.FindName("TweaksScroll");

            // Guards: the removed UI must not exist, and every setting must be a card on the page.
            if (page.FindName("OptimizationExpansion") is not null) throw new InvalidOperationException("Mode expander remains.");
            if (Descendants<RadioButton>(page).Any(radio => radio.Name is "BasicMode" or "AdvancedMode"))
                throw new InvalidOperationException("Mode selector remains.");
            if (page.FindName("BackgroundAppsCard") is not null || page.FindName("BackgroundAppsList") is not null ||
                page.FindName("BackgroundSearch") is not null)
                throw new InvalidOperationException("The archived background section is still rendered.");
            var options = (ItemsControl)page.FindName("OptimizationOptions");
            if (options.Items.Count != tweaks.OptimizationRows.Count || options.Items.Count == 0)
                throw new InvalidOperationException("Optimization cards are not all rendered.");
            var counts = Descendants<TextBlock>(page).Count(text => text.Text == tweaks.OptimizationRows.Count.ToString());
            if (counts != 0) throw new InvalidOperationException("Numeric category counters remain.");

            scroll.ScrollToTop();
            await Settle(200);
            Shot(window, Path.Combine(directory, "01-top.png"), scale);

            window.UpdateLayout();
            var firstCard = options.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
            if (firstCard is null) throw new InvalidOperationException("First optimization card was not generated.");
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + firstCard.TranslatePoint(new Point(), scroll).Y - 8);
            await Settle(200);
            Shot(window, Path.Combine(directory, "02-settings.png"), scale);

            scroll.ScrollToBottom();
            await Settle(200);
            Shot(window, Path.Combine(directory, "03-bottom.png"), scale);

            // Delivery Optimization keeps its own query control inside its card.
            var delivery = Descendants<Border>(page).FirstOrDefault(card => card.DataContext is OptimizationRow { IsDelivery: true });
            if (delivery is null) throw new InvalidOperationException("Delivery Optimization card is missing.");
            var query = Descendants<Button>(delivery).FirstOrDefault(button =>
                Equals(button.Content, LocalizationService.Current["SettingsPage.ReadDelivery"]));
            if (query is null || !query.IsVisible)
                throw new InvalidOperationException("Delivery Optimization lost its query control.");
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + delivery.TranslatePoint(new Point(), scroll).Y - 8);
            await Settle(200);
            Shot(window, Path.Combine(directory, "04-delivery.png"), scale);
        }
        finally
        {
            source.Listeners.Remove(bindingLog);
            bindingLog.Flush();
        }
    }
}
