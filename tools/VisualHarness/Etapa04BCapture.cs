using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureEtapa04B(IServiceCollection services)
    {
        services.AddSingleton(_ => new DiskHealthService(_ => new DiskHealthReport(ReadingState.NoReading, []), TimeProvider.System));
        services.AddSingleton(sp => new MaintenanceViewModel(
            sp.GetRequiredService<MaintenanceService>(),
            new WindowsEventsViewModel(() => Task.FromResult(new WindowsEventsResult([], [], false)))));
    }

    private static async Task CaptureEtapa04BAsync(MainWindow window, MainViewModel main, string directory, double scale)
    {
        Directory.CreateDirectory(directory);
        var loc = LocalizationService.Current;
        var maintenance = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Maintenance));
        var themes = new (string File, AppTheme Theme, bool HighContrast)[]
        {
            ("escuro", AppTheme.Dark, false),
            ("claro", AppTheme.Light, false),
            ("full-black", AppTheme.FullBlack, false),
            ("full-white", AppTheme.FullWhite, false),
            ("alto-contraste", AppTheme.Light, true),
        };

        foreach (var (file, theme, highContrast) in themes)
        {
            ThemeResources.Install(Application.Current.Resources, theme, highContrast);
            loc.Apply(LocalizationService.Portuguese);
            maintenance.IsSelected = true;
            await Settle(350);
            window.UpdateLayout();
            var page = Descendants<MaintenancePage>(window).Single();
            var scroll = (ScrollViewer)page.FindName("PageScroll");
            scroll.ScrollToTop();
            await Settle(150);
            Shot((FrameworkElement)scroll.Content, Path.Combine(directory, $"manutencao-{file}-completa.png"), scale);

            var reliability = Descendants<Border>(page).Single(border => border.Name == "ReliabilityCard");
            reliability.BringIntoView();
            await Settle(200);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"manutencao-{file}-ferramentas.png"), scale);

            var wmi = (Border)page.FindName("WmiVerificationCard");
            wmi.BringIntoView();
            await Settle(200);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"manutencao-{file}-wmi.png"), scale);

            main.AboutNavItem.IsSelected = true;
            await Settle(300);
            window.UpdateLayout();
            var about = Descendants<AboutPage>(window).Single();
            var aboutScroll = Descendants<ScrollViewer>(about).Single();
            aboutScroll.ScrollToTop();
            await Settle(150);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"sobre-{file}.png"), scale);
            Shot((FrameworkElement)aboutScroll.Content, Path.Combine(directory, $"sobre-{file}-completa.png"), scale);
        }

        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        foreach (var (language, code) in new[] { (LocalizationService.English, "en"), (LocalizationService.Spanish, "es") })
        {
            loc.Apply(language);
            maintenance.IsSelected = true;
            await Settle(300);
            window.UpdateLayout();
            var page = Descendants<MaintenancePage>(window).Single();
            Descendants<Border>(page).Single(border => border.Name == "ReliabilityCard").BringIntoView();
            await Settle(150);
            window.UpdateLayout();
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"manutencao-escuro-{code}.png"), scale);
            main.AboutNavItem.IsSelected = true;
            await Settle(300);
            window.UpdateLayout();
            var about = Descendants<AboutPage>(window).Single();
            Descendants<ScrollViewer>(about).Single().ScrollToTop();
            await Settle(100);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"sobre-escuro-{code}.png"), scale);
        }

        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        loc.Apply(LocalizationService.Portuguese);
        File.WriteAllText(Path.Combine(directory, "README-EVIDENCIAS.txt"),
            "Capturas do XAML real do WinCore Manager (WPF) com VisualHarness --etapa04b." + Environment.NewLine +
            "Páginas Manutenção e Sobre nos cinco temas: Escuro, Claro, Full Black, Full White e Alto Contraste." + Environment.NewLine +
            "Extras em EN-US e ES-ES no tema Escuro." + Environment.NewLine +
            "Nenhum comando de manutenção, perfmon, winmgmt, consulta ao site oficial ou leitura real de discos foi executado." +
            Environment.NewLine);
    }
}
