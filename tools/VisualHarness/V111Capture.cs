using System.IO;
using System.Reflection;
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
    private static void ConfigureV111(IServiceCollection services) => ConfigureEtapa06EDesign(services);

    private static async Task CaptureV111Async(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        Directory.CreateDirectory(directory);
        var loc = LocalizationService.Current;
        var root = (FrameworkElement)window.Content;
        var network = vm.Network!;
        var diagnostics = network.Diagnostics!;
        var dns = network.DnsBenchmark!;
        var scanner = network.Scanner;

        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, network)).IsSelected = true;
        await Settle(500);
        FillSimulatedScan(scanner);

        network.SelectedTab = 1;
        await Settle(300);
        _dnsTransportFixture!.EnableIpv6 = true;
        _dnsTransportFixture.Mode = SimulationMode.CompletedMixed;
        await dns.StartBenchmarkCommand.ExecuteAsync(null);
        var networkPage = Descendant<NetworkPage>(window);
        ((Expander)networkPage.FindName("DnsConfigExpander")).IsExpanded = false;
        ((Expander)networkPage.FindName("DnsAdvancedExpander")).IsExpanded = false;

        var hardware = vm.Hardware;
        App.Services.GetRequiredService<Rc20HardwareFixture>().Ready.TrySetResult();
        typeof(DriverInformationViewModel).GetField("_read", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(hardware.Drivers, (Func<CancellationToken, Task<DriverInformationResult>>)(_ =>
                Task.FromResult(new DriverInformationResult(SimulatedDrivers(), false))));

        var variants = new (string Name, AppTheme Theme, bool HighContrast, string Language)[]
        {
            ("claro-pt", AppTheme.Light, false, LocalizationService.Portuguese),
            ("claro-en", AppTheme.Light, false, LocalizationService.English),
            ("claro-es", AppTheme.Light, false, LocalizationService.Spanish),
            ("escuro-pt", AppTheme.Dark, false, LocalizationService.Portuguese),
            ("escuro-en", AppTheme.Dark, false, LocalizationService.English),
            ("escuro-es", AppTheme.Dark, false, LocalizationService.Spanish),
            ("alto-contraste-pt", AppTheme.Light, true, LocalizationService.Portuguese),
            ("alto-contraste-en", AppTheme.Light, true, LocalizationService.English),
            ("alto-contraste-es", AppTheme.Light, true, LocalizationService.Spanish),
        };

        foreach (var variant in variants)
        {
            ThemeResources.Install(Application.Current.Resources, variant.Theme, highContrast: variant.HighContrast);
            loc.Apply(variant.Language);

            vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, network)).IsSelected = true;
            network.SelectedTab = 0;
            await Settle(250);
            networkPage = Descendant<NetworkPage>(window);
            ((ScrollViewer)networkPage.FindName("ScannerScroll")).ScrollToTop();
            await Settle(150);
            Shot(root, Path.Combine(directory, $"{variant.Name}-scanner.png"), scale);

            network.SelectedTab = 1;
            await Settle(250);
            networkPage = Descendant<NetworkPage>(window);
            ((ScrollViewer)networkPage.FindName("DnsScroll")).ScrollToTop();
            ((Expander)networkPage.FindName("DnsConfigExpander")).IsExpanded = false;
            ((Expander)networkPage.FindName("DnsAdvancedExpander")).IsExpanded = false;
            await Settle(200);
            var allButton = (Button)networkPage.FindName("DnsAllProvidersButton");
            if (!allButton.IsEnabled)
                throw new InvalidOperationException("The View all DNS button is not enabled with existing results.");
            Shot(root, Path.Combine(directory, $"{variant.Name}-dns.png"), scale);

            var dialog = new DnsAllProvidersWindow(dns, window) { ShowInTaskbar = false, ShowActivated = false };
            try
            {
                dialog.Show();
                await Settle(300);
                var providersGrid = (DataGrid)dialog.FindName("ProvidersGrid");
                if (!providersGrid.EnableRowVirtualization || !providersGrid.CanUserResizeColumns || providersGrid.Items.Count == 0)
                    throw new InvalidOperationException("DNS modal provider grid is not virtualized, resizable or populated.");
                Shot((FrameworkElement)dialog.Content, Path.Combine(directory, $"{variant.Name}-dns-modal-provedores.png"), scale);

                var tabs = (TabControl)dialog.FindName("ProviderTabs");
                tabs.SelectedIndex = 1;
                await Settle(250);
                var measurements = (DataGrid)dialog.FindName("MeasurementsGrid");
                if (!measurements.EnableRowVirtualization || !measurements.CanUserResizeColumns || measurements.Items.Count == 0)
                    throw new InvalidOperationException("DNS modal measurement grid is not virtualized, resizable or populated.");
                Shot((FrameworkElement)dialog.Content, Path.Combine(directory, $"{variant.Name}-dns-modal-medicoes.png"), scale);
            }
            finally { dialog.Close(); }

            network.SelectedTab = 2;
            diagnostics.LoadHistoryRun(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, loc.Culture));
            networkPage = Descendant<NetworkPage>(window);
            var diagnosticsScroll = (ScrollViewer)networkPage.FindName("DiagnosticsScrollViewer");
            diagnosticsScroll.ScrollToTop();
            await Settle(150);
            var speedSection = (FrameworkElement)networkPage.FindName("DiagnosticsExternalSpeedSection");
            diagnosticsScroll.ScrollToVerticalOffset(speedSection.TransformToAncestor((FrameworkElement)diagnosticsScroll.Content).Transform(new Point()).Y);
            await Settle(250);
            if (networkPage.FindName("DiagnosticsInternetTestPanel") is not null ||
                networkPage.FindName("InternetTestStartButton") is not null)
                throw new InvalidOperationException("The disabled integrated speed-test panel is still visible.");
            Shot(root, Path.Combine(directory, $"{variant.Name}-diagnostico-velocidade.png"), scale);

            await Settle(150);
            vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, hardware)).IsSelected = true;
            await Settle(350);
            if (!hardware.ShowDriversTab)
                await hardware.ShowDriversViewCommand.ExecuteAsync(null);
            await Settle(250);
            hardware.Drivers.SelectProblemDevicesCommand.Execute(null);
            await Settle(200);
            var hardwarePage = Descendant<HardwarePage>(window);
            var hardwareScroll = (ScrollViewer)hardwarePage.FindName("HardwareScroll");
            hardwareScroll.ScrollToTop();
            await Settle(100);
            var driverTab = (FrameworkElement)hardwarePage.FindName("DriverInfoTab");
            hardwareScroll.ScrollToVerticalOffset(driverTab.TransformToAncestor((FrameworkElement)hardwareScroll.Content).Transform(new Point()).Y);
            await Settle(250);
            var driverGrid = (DataGrid)hardwarePage.FindName("DriverInfoGrid");
            if (driverGrid.Items.Count != hardware.Drivers.ProblemCount || !hardware.Drivers.IsProblemFilter)
                throw new InvalidOperationException("Driver quick filter did not synchronize with the grid.");
            Shot(root, Path.Combine(directory, $"{variant.Name}-drivers-filtros.png"), scale);

            if (variant.Name == "escuro-pt")
            {
                hardware.Drivers.SelectMissingDevicesCommand.Execute(null);
                await Settle(250);
                Shot(root, Path.Combine(directory, $"{variant.Name}-drivers-sem-driver.png"), scale);
                hardware.Drivers.SelectAllDevicesCommand.Execute(null);
                await Settle(150);
            }
        }

        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        loc.Apply(LocalizationService.Portuguese);
        File.WriteAllText(Path.Combine(directory, "README-EVIDENCIAS.txt"),
            "Capturas do XAML real do WinCore Manager (WPF) com dados simulados (VisualHarness --v111)." + Environment.NewLine +
            "Matriz: Claro, Escuro e Alto Contraste em PT-BR, EN-US e ES-ES." + Environment.NewLine +
            "Nenhuma varredura de rede, consulta DNS pública, teste de velocidade real ou leitura de drivers do computador foi executada." + Environment.NewLine +
            "O cursor efetivo nas três abas é verificado pelo teste WPF NetworkImprovementTests." + Environment.NewLine);
    }
}
