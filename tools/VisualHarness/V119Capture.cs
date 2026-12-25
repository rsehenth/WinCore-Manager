using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// Usage: VisualHarness --v119 --out <folder> [--scale 1.0] [--high-contrast --theme Dark]
// Simulated data only: no WinGet, Store, network or installer is started.
internal static partial class Program
{
    private static void ConfigureV119(IServiceCollection services)
    {
        ConfigureAppCenter2Capture(services);
        services.AddSingleton<IWinGetService, V119WinGet>();
    }

    private static async Task CaptureV119Async(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        var loc = LocalizationService.Current;
        var root = (FrameworkElement)window.Content;
        var menu = (ScrollViewer)window.FindName("MainNavigationScroll");
        var art = (FrameworkElement)window.FindName("SidebarArt");
        var log = new List<string>();
        async Task ShotAsync(string name)
        {
            await Settle(450);
            Measure(name);
            Shot(root, Path.Combine(directory, name + ".png"), scale);
        }
        void Go(object page) => vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
        void Measure(string step) => log.Add(FormattableString.Invariant(
            $"{step}\t{window.ActualWidth:0}x{window.ActualHeight:0}\thidden={menu.ScrollableHeight:0}\tbar={menu.ComputedVerticalScrollBarVisibility}\tart={art.IsVisible}"));

        loc.Apply(LocalizationService.Portuguese);
        var contrast = Args.ContainsKey("high-contrast");
        ApplyTheme(Args.GetValueOrDefault("theme", "Dark"));
        await Settle(500);
        log.Add($"work area\t{SystemParameters.WorkArea.Width}x{SystemParameters.WorkArea.Height}");
        Measure("initial");
        if (!contrast)
        {
            // The dashboard shows readings of this computer; the App Center page is simulated.
            Go(vm.Essentials);
            await Settle(900);
            await ShotAsync("01-menu-janela-inicial");
            var (initialWidth, initialHeight) = (window.Width, window.Height);
            foreach (var language in new[] { LocalizationService.Portuguese, "en-US", "es-ES" })
            {
                loc.Apply(language);
                foreach (var height in new[] { 640d, 820, 900, 939, 940, 1000 })
                {
                    window.Height = height;
                    await Settle(120);
                    Measure($"{language} {height}");
                }
            }
            loc.Apply(LocalizationService.Portuguese);
            (window.Width, window.Height) = (1000, 620);
            await ShotAsync("02-menu-janela-pequena");
            menu.ScrollToEnd();
            await ShotAsync("03-menu-janela-pequena-fim");
            vm.IsSidebarCollapsed = true;
            await Settle(500);
            Measure("collapsed 620");
            await ShotAsync("04-menu-recolhido-janela-pequena");
            vm.IsSidebarCollapsed = false;
            (window.Width, window.Height) = (initialWidth, initialHeight);
            await Settle(500);
        }

        // First visit to Updates
        var updates = vm.Updates;
        var finish = new TaskCompletionSource<WinGetComponentOutcome>();
        Action<WinGetComponentProgress>? report = null;
        updates.Preparer = new(new WinGetInterruptionStore(Directory.CreateTempSubdirectory("wincore-v119-").FullName),
            _ => Task.FromResult(new WinGetAvailability { IsInstalled = true }), (progress, _) => { report = progress; return finish.Task; });
        Go(updates);
        await ShotAsync("10-winget-verificando");
        // Preparation is automatic: no dialog may open, in any language.
        foreach (var language in contrast ? ["pt-BR"] : new[] { "en-US", "es-ES" })
        {
            loc.Apply(language == "pt-BR" ? LocalizationService.Portuguese : language);
            await ShotAsync($"10-winget-verificando-{language}");
        }
        if (window.OwnedWindows.OfType<LocalizedDialog>().Any()) throw new InvalidOperationException("Unexpected dialog during the WinGet preparation.");
        loc.Apply(LocalizationService.Portuguese);
        report!(new(true, .37, Downloading: true));
        await ShotAsync("11-winget-baixando");
        report(new(true, Installing: true));
        await ShotAsync("11-winget-instalando");
        report(new(true, .42));
        await ShotAsync("12-winget-atualizando");
        finish.SetResult(WinGetComponentOutcome.RegistrationUnavailable);
        await ShotAsync("13-winget-falha-e-nova-tentativa");

        // The same preparation in App Center
        finish = new();
        VisualAppCatalog.Unavailable = "WinGetUnavailable";
        vm.Essentials.WinGetPreparer = new(new WinGetInterruptionStore(Directory.CreateTempSubdirectory("wincore-v119-").FullName),
            _ => Task.FromResult(new WinGetAvailability()), (progress, _) => { report = progress; return finish.Task; });
        Go(vm.Essentials);
        await ShotAsync("14-central-verificando");
        report!(new(true, .42, Downloading: true));
        foreach (var language in contrast ? ["pt-BR"] : new[] { "en-US", "es-ES", "pt-BR" })
        {
            loc.Apply(language == "pt-BR" ? LocalizationService.Portuguese : language);
            await ShotAsync($"14-central-baixando-{language}");
        }
        finish.SetResult(WinGetComponentOutcome.TimedOut);
        await ShotAsync("15-central-falha-e-nova-tentativa");
        if (window.OwnedWindows.OfType<LocalizedDialog>().Any()) throw new InvalidOperationException("Unexpected dialog in App Center.");
        VisualAppCatalog.Unavailable = null;
        vm.Essentials.WinGetPreparer = null;
        Go(updates);

        // Ignored offer and hidden list
        foreach (var theme in contrast ? ["contraste"] : new[] { "Light", "FullBlack", "FullWhite", "Dark" })
        {
            if (!contrast) ApplyTheme(theme);
            await ShotAsync($"20-atualizacoes-{theme}");
        }
        updates.DismissPreparationCommand.Execute(null);
        updates.IgnoreVersionCommand.Execute(updates.Rows.Single(row => row.Id == "Fixture.Hash"));
        await ShotAsync("21-versao-ignorada");
        updates.HideUpdateCommand.Execute(updates.Rows.Single(row => row.Id == "Fixture.3"));
        updates.ToggleHiddenUpdatesCommand.Execute(null);
        await ShotAsync("22-gerenciar-ocultos");
        updates.ShowUpdateCommand.Execute(updates.HiddenUpdates.Single(entry => entry.Version is not null));
        updates.ToggleHiddenUpdatesCommand.Execute(null);
        if (!contrast)
        {
            window.Width = 1000;
            await ShotAsync("23-atualizacoes-janela-estreita");
            window.Width = 1280;
            log.Add($"retry enabled\t{updates.RetryPreparationCommand.CanExecute(null)}");
            foreach (var language in new[] { "en-US", "es-ES" })
            {
                loc.Apply(language);
                await ShotAsync($"24-atualizacoes-{language}");
            }
            loc.Apply(LocalizationService.Portuguese);
        }

        // Identified failures
        updates.ReviewBatch = _ => true;
        foreach (var row in updates.Rows) row.IsSelected = row.Id is "Fixture.Hash" or "Fixture.NotApplicable";
        await updates.UpdateSelectedCommand.ExecuteAsync(null);
        var failures = updates.TakeFailuresToReview();
        log.Add($"failures\t{failures.Count}");
        if (failures.Count > 0)
        {
            _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Background,
                () => UpdateFailureWindow.Open(window, failures, updates.RetryableRow, updates: updates));
        }
        await Settle(700);
        var dialog = window.OwnedWindows.OfType<UpdateFailureWindow>().Single();
        try
        {
            var apps = (Selector)dialog.FindName("FailedApps");
            for (var index = 0; index < apps.Items.Count; index++)
            {
                apps.SelectedIndex = index;
                await Settle(300);
                Shot((FrameworkElement)VisualTreeHelper.GetChild(dialog, 0), Path.Combine(directory, $"30-falha-{index + 1}.png"), scale);
            }
        }
        finally { dialog.Close(); }

        // New App Center entries
        var hub = vm.Essentials.AppHub!;
        Go(vm.Essentials);
        await Settle(500);
        foreach (var (id, name) in new[] { ("paperbat", "Paperbat"), ("madify", "Madify"), ("rscode", "RSCode") })
        {
            hub.SearchText = name;
            await hub.SearchTask;
            var card = hub.CatalogCards.Single(item => item.Key == id);
            log.Add($"{id}\t{card.Name}\t{card.Card!.App.Page}\t{card.PageButtonLabel}\t{EssentialApp.BundledArt(id) is not null}");
            await ShotAsync($"40-central-{id}");
        }
        File.WriteAllLines(Path.Combine(directory, "medidas.tsv"), log);
    }

    private sealed class V119WinGet : IControlledWinGetService
    {
        public string ExecutablePath => @"C:\Fixture\winget.exe";
        public WinGetAvailability LastDetection => new() { IsInstalled = true, Version = "v1.12.470", ExecutablePath = ExecutablePath };
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) => Task.FromResult(LastDetection);
        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) => Task.FromResult(new WinGetScanResult
        {
            Packages =
            [
                Package("Fixture.Hash", "Atlas Download Manager", "6.43.21", "6.43.21.1"),
                Package("Fixture.NotApplicable", "Orchard PDF", "3.6.2", "3.6.3"),
                .. Enumerable.Range(1, 26).Select(index => Package($"Fixture.{index}", $"Aplicativo de exemplo {index}", $"1.{index}.0", $"1.{index + 1}.0")),
            ],
        });
        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<ProcessRunResult> UpgradeControlledAsync(WinGetPackage package, Action<string> onOutputLine,
            WinGetProcessControl control, CancellationToken cancellationToken)
        {
            control.PersistLaunchIntent?.Invoke();
            control.RootIdentity = new(123, 456);
            return Task.FromResult(new ProcessRunResult
            {
                HasExitCode = true, ExitCode = unchecked((int)(package.Id == "Fixture.Hash" ? 0x8A150011u : 0x8A15002Bu)),
                Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible),
            });
        }
        public Task<string?> ReadInstalledVersionAsync(WinGetPackage package) => Task.FromResult<string?>(package.InstalledVersion);

        private static WinGetPackage Package(string id, string name, string installed, string available) => new()
            { Id = id, Name = name, Source = "winget", InstalledVersion = installed, AvailableVersion = available };
    }
}
