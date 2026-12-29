using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// Usage: VisualHarness --whats-new --out <folder> [--scale 1.0] [--high-contrast]
// The news window in every theme and language, the two Settings actions and the App Center cards added in 1.2.0.
internal static partial class Program
{
    private static async Task CaptureWhatsNewAsync(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        var loc = LocalizationService.Current;
        var root = (FrameworkElement)window.Content;
        _ = UpdateVersion.TryParse("1.2.0", out var installed);

        async Task News(string name, string? from, double? width = null, double? height = null, bool bottom = false)
        {
            var news = new WhatsNewWindow(from, installed!, new WinCoreManager.Services.WindowsExternalNavigation()) { Owner = window };
            if (width is { } w) news.Width = w;
            if (height is { } h) news.Height = h;
            news.Show();
            await Settle(400);
            Shot((FrameworkElement)news.Content, Path.Combine(directory, name + ".png"), scale);
            if (bottom)
            {
                news.Body.ScrollToBottom();
                await Settle(300);
                Shot((FrameworkElement)news.Content, Path.Combine(directory, name + "-fim.png"), scale);
            }
            news.Close();
        }

        string[] themes = Args.ContainsKey("high-contrast") ? ["Dark"] : ["Light", "Dark", "FullWhite"];
        foreach (var theme in themes)
        {
            ApplyTheme(theme);
            foreach (var language in new[] { LocalizationService.Portuguese, LocalizationService.English, LocalizationService.Spanish })
            {
                loc.Apply(language);
                await Settle(200);
                await News($"novidades-{(themes.Length == 1 ? "AltoContraste" : theme)}-{language}", "1.1.10", bottom: true);
            }
        }
        if (themes.Length == 1) return;

        ApplyTheme("Dark");
        loc.Apply(LocalizationService.Portuguese);
        await News("versoes-puladas", "1.1.8", bottom: true);
        await News("versao-anterior-desconhecida", "earlier");
        await News("instalacao-nova-reaberta", null);
        loc.Apply(LocalizationService.Spanish);
        await News("estreita-es-ES", "1.1.9", 480, 640, true);
        await News("minima-es-ES", "1.1.9", 480, 380);

        loc.Apply(LocalizationService.Portuguese);
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Settings)).IsSelected = true;
        await Settle(600);
        Descendants<Button>(window).Single(button => button.Name == "OpenWhatsNewButton").BringIntoView(new(0, -160, 100, 260));
        await Settle(400);
        Shot(root, Path.Combine(directory, "configuracoes.png"), scale);

        var hub = vm.Essentials.AppHub!;
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Essentials)).IsSelected = true;
        await Settle(400);
        foreach (var language in new[] { LocalizationService.Portuguese, LocalizationService.English, LocalizationService.Spanish })
        {
            loc.Apply(language);
            foreach (var id in new[] { "shadetube", "zapfast", "rustdesk", "skills-manager", "image-viewer" })
            {
                hub.SearchText = WinCoreManager.Models.EssentialAppCatalog.Apps.Single(app => app.Id == id).Name;
                await hub.SearchTask;
                await Settle(400);
                Shot(root, Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"app-{id}-{language}.png")), scale);
            }
        }
    }
}
