using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

/// <summary>
/// --v1110: the Folio Browser card, the administrator option and the cursor of every Gaming Boost tab (--old-cursor: before the fix).
/// --welcome-offer [minimized]: the automatic welcome board through the real startup. Run it again on the same folder for the next launch.
/// </summary>
internal static partial class Program
{
    private static void ConfigureV1110(IServiceCollection services)
    {
        ConfigureV119(services);
        ConfigureGamingBoost(services);
    }

    private static async Task CaptureV1110Async(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        var root = (FrameworkElement)window.Content;
        void Go(object page) => vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
        var tag = Args.GetValueOrDefault("lang", LocalizationService.Portuguese);
        LocalizationService.Current.Apply(tag);
        ApplyTheme(Args.GetValueOrDefault("theme", "Dark"));

        var hub = vm.Essentials.AppHub!;
        Go(vm.Essentials);
        await Settle(400);
        hub.SearchText = "Folio";
        await hub.SearchTask;
        var card = hub.CatalogCards.Single(item => item.Key == "folio");
        File.WriteAllText(Path.Combine(directory, $"{tag}-folio.txt"), string.Join('\n', card.Name, card.Card!.App.Description,
            card.Card.App.NoteLabel, card.Card.App.Page, card.PageButtonLabel, $"selectable={card.CanSelect}", $"art={EssentialApp.BundledArt("folio") is not null}"));
        await Settle(400);
        Shot(root, Path.Combine(directory, $"{tag}-folio.png"), scale);

        Go(vm.Settings);
        await Settle(400);
        Descendants<CheckBox>(window).Single(box => box.Name == "AlwaysRunAsAdministratorToggle").BringIntoView(new(0, 0, 100, 160));
        await Settle(400);
        Shot(root, Path.Combine(directory, $"{tag}-administrator.png"), scale);

        var page = vm.GamingBoost!;
        Go(page);
        await page.Opening!;
        await Settle(500);
        var view = Descendant<GamingBoostPage>(window);
        var tabs = Descendant<TabControl>(view);
        for (var tab = 0; tab < tabs.Items.Count; tab++)
        {
            tabs.SelectedIndex = tab;
            await Settle(400);
            if (Args.ContainsKey("old-cursor"))
                foreach (var item in Descendants<TabItem>(view).Concat(tabs.Items.Cast<TabItem>())) item.Cursor = Cursors.Hand;
            Shot(new CursorMap(view), Path.Combine(directory, $"{tag}-cursor-{tab}.png"), scale);
        }
    }

    /// <summary>The page with a mark at each point: green for the hand, blue for the text cursor, nothing for the arrow.</summary>
    private sealed class CursorMap : FrameworkElement
    {
        private readonly FrameworkElement _view;
        internal CursorMap(FrameworkElement view)
        {
            _view = view;
            Measure(view.RenderSize);
            Arrange(new(view.RenderSize));
        }

        protected override void OnRender(DrawingContext drawing)
        {
            drawing.DrawRectangle(new VisualBrush(_view) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(_view.RenderSize) }, null, new(_view.RenderSize));
            for (var y = 5d; y < _view.ActualHeight; y += 10)
                for (var x = 5d; x < _view.ActualWidth; x += 10)
                {
                    if (_view.InputHitTest(new(x, y)) is not UIElement hit) continue;
                    var query = new QueryCursorEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.QueryCursorEvent };
                    hit.RaiseEvent(query);
                    if (query.Cursor == Cursors.Hand) drawing.DrawEllipse(Brushes.Lime, null, new(x, y), 2, 2);
                    else if (query.Cursor == Cursors.IBeam) drawing.DrawEllipse(Brushes.DeepSkyBlue, null, new(x, y), 2, 2);
                }
        }
    }

    private static async Task CaptureWelcomeOfferAsync(MainWindow window, SettingsService settings, string directory, double scale)
    {
        var log = new List<string>();
        void Note(string step) => log.Add($"{step}\tstate={window.WindowState}\tboard={window.OwnedWindows.OfType<WelcomeBoardWindow>().Any()}\tsaved={settings.Settings.WelcomeBoardVersion ?? "none"}");
        await Settle(2500);
        Note("started");
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
            window.Activate();
            await Settle(1200);
            Note("restored");
        }
        if (window.OwnedWindows.OfType<WelcomeBoardWindow>().SingleOrDefault() is { } board)
        {
            Shot((FrameworkElement)board.Content, Path.Combine(directory, "welcome-offer.png"), scale);
            board.Close();
            await Settle(400);
            Note("closed");
        }
        File.AppendAllLines(Path.Combine(directory, "welcome-offer.tsv"), log);
    }
}
