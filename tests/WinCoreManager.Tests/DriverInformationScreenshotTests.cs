using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Opt-in only. All displayed inventory data is synthetic and deterministic.
[Collection(DriverLocalizationCollection.Name)]
public sealed class DriverInformationScreenshotTests
{
    [Fact]
    public Task Capture_simulated_driver_information() => WpfTestThread.Run(async () =>
    {
        if (Environment.GetEnvironmentVariable("WINCORE_DRIVER_SCREENSHOTS") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var rows = new[]
        {
            new DriverInformationDevice("Synthetic Ethernet Adapter", "Network", "Example Devices", true, "OK", 0, "Example Provider", "2.1.0", new DateTime(2024, 4, 12), "oem42.inf", true, "Example Signer"),
            new DriverInformationDevice("Synthetic Audio Device", "Audio", "Example Audio", true, "Error", 28, null, null, null, null, null, null),
            new DriverInformationDevice("Synthetic Offline Device", "System", "Example Devices", false, null, null, null, null, null, null, null, null),
        };
        var pending = new TaskCompletionSource<DriverInformationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = pending.Task;
        var drivers = new DriverInformationViewModel(_ => answer);
        var model = new HardwareViewModel(new HardwareTestInventory(), new HardwareTestScheduler()) { Drivers = drivers };
        var page = new HardwarePage { DataContext = model };
        var window = new Window { Content = page, Width = 1280, Height = 1050, ShowInTaskbar = false, ShowActivated = false };
        window.SetResourceReference(Window.BackgroundProperty, "PageGradientBrush");
        async Task Capture(string name)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(directory, name + "-simulado.png"));
            encoder.Save(stream);
        }
        try
        {
            LocalizationService.Current.Apply("pt-BR");
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, false);
            window.Show();
            var loading = model.ShowDriversViewCommand.ExecuteAsync(null);
            await Capture("01-inicial");
            pending.SetResult(new DriverInformationResult(rows, false));
            await loading;
            drivers.Selected = rows[0];
            await Capture("02-inventario-detalhes");
            drivers.Search = "Audio";
            drivers.StateFilter = 2;
            drivers.Selected = rows[1];
            await Capture("03-filtros-problema");
            drivers.Search = "";
            drivers.StateFilter = 0;
            answer = Task.FromResult(new DriverInformationResult([], true));
            await drivers.RefreshCommand.ExecuteAsync(null);
            await Capture("04-sem-dados-parcial");
            answer = Task.FromResult(new DriverInformationResult(rows, false));
            await drivers.RefreshCommand.ExecuteAsync(null);
            drivers.Selected = rows[0];
            foreach (var language in new[] { "pt-BR", "en-US", "es-ES" })
            {
                LocalizationService.Current.Apply(language);
                foreach (var style in new[] { "claro", "escuro", "alto-contraste" })
                {
                    ThemeResources.Install(Application.Current.Resources, style == "claro" ? AppTheme.Light : AppTheme.Dark, style == "alto-contraste");
                    await Capture($"05-{language}-{style}");
                }
            }
            LocalizationService.Current.Apply("pt-BR");
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, false);
            var main = StartupPresentationTests.CreateFixtureMain();
            var mainWindow = new MainWindow(main) { Width = 1280, Height = 900, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                mainWindow.Show();
                main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Hardware)).IsSelected = true;
                main.Hardware.ShowOverview = false;
                main.Hardware.ShowDriversTab = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                mainWindow.UpdateLayout();
                Assert.DoesNotContain(main.NavItems, item => item.Glyph == "Art.driver_updater");
                var bitmap = new RenderTargetBitmap((int)mainWindow.ActualWidth, (int)mainWindow.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(mainWindow);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(directory, "06-sidebar-simulado.png"));
                encoder.Save(stream);
            }
            finally { mainWindow.Close(); }
        }
        finally
        {
            window.Close();
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, false);
            LocalizationService.Current.Apply("pt-BR");
        }
    });
}
