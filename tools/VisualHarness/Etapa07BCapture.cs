using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureEtapa07B(IServiceCollection services) => ConfigureEtapa06EDesign(services);

    private static async Task CaptureEtapa07BAsync(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        Directory.CreateDirectory(directory);
        var loc = LocalizationService.Current;
        loc.Apply(LocalizationService.Portuguese);
        ApplyTheme("Dark");
        var network = vm.Network!;
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, network)).IsSelected = true;
        var root = (FrameworkElement)window.Content;
        var compact = window.Width < 1000;
        var variant = compact ? "compacta" : "maximizada";
        if (!compact) window.WindowState = WindowState.Maximized;
        else vm.IsSidebarCollapsed = true;
        await Settle(400);
        var page = Descendant<NetworkPage>(window);

        T Find<T>(string name) where T : FrameworkElement => (T)page.FindName(name);
        async Task SaveAsync(string name)
        {
            await Settle(300);
            Shot(root, Path.Combine(directory, $"{variant}-{name}.png"), scale);
        }
        async Task ScrollAsync(string scrollName, string targetName)
        {
            var scroll = Find<ScrollViewer>(scrollName);
            var target = Find<FrameworkElement>(targetName);
            scroll.ScrollToVerticalOffset(target.TransformToAncestor((Visual)scroll.Content).Transform(new Point()).Y);
            await Settle(250);
        }

        App.Services.GetRequiredService<BenchmarkHistory>().Save(new BenchmarkRun
        {
            Kind = BenchmarkKind.Network,
            At = DateTimeOffset.Now,
            Outcome = BenchmarkOutcome.Completed,
            Seconds = 22,
            Network = new NetworkResult("speed.cloudflare.com", "GRU", 11.8, 1.4, 482.6, 241.9,
                194_000_000, 187_000_000, 22),
        });

        network.SelectedTab = 0;
        FillSimulatedScan(network.Scanner, sparse: true);
        await SaveAsync("scanner");
        var scannerGrid = Find<DataGrid>("DeviceGrid");
        if (scannerGrid.Items.Count != 6 || scannerGrid.ActualWidth < 420 || scannerGrid.ActualHeight < 145 ||
            !scannerGrid.CanUserResizeColumns || !scannerGrid.EnableRowVirtualization)
            throw new InvalidOperationException("Scanner results did not use the available area with resizable virtualized columns.");
        if (compact)
        {
            await ScrollAsync("ScannerScroll", "DeviceGrid");
            await SaveAsync("scanner-tabela");
        }

        network.SelectedTab = 1;
        var dns = network.DnsBenchmark!;
        _dnsTransportFixture!.EnableIpv6 = true;
        _dnsTransportFixture.Mode = SimulationMode.CompletedMixed;
        await dns.StartBenchmarkCommand.ExecuteAsync(null);
        Find<Expander>("DnsConfigExpander").IsExpanded = false;
        if (dns.RecommendedServers.Count != 5 || dns.TestedProviderCount != 7 || dns.EligibleProviderCount != 7)
            throw new InvalidOperationException("DNS recommendations did not include the simulated providers.");
        await SaveAsync("dns-recomendacoes");
        var copy = Find<FrameworkElement>("DnsRecommendationsSection");
        var buttons = VisualChildren<Button>(copy).Where(button => button.CommandParameter is DnsRecommendedServerOption).ToArray();
        if (buttons.Length != 10 || buttons.Any(button => button.Command?.CanExecute(button.CommandParameter) != true))
            throw new InvalidOperationException("Manual DNS copy buttons are not bound.");
        dns.RecommendedFamily = AddressFamily.InterNetworkV6;
        await SaveAsync("dns-recomendacoes-ipv6");
        dns.RecommendedFamily = AddressFamily.InterNetwork;

        Find<Expander>("DnsAdvancedExpander").IsExpanded = true;
        dns.ResultSubTabIndex = 1;
        dns.ShowAllCandidates = true;
        await Settle(350);
        await ScrollAsync("DnsScroll", "DnsResultsGrid");
        await SaveAsync("dns-tabela");
        var dnsGrid = Find<DataGrid>("DnsResultsGrid");
        if (!dnsGrid.CanUserResizeColumns || dnsGrid.Items.Count < 30)
            throw new InvalidOperationException("DNS table unexpectedly collapsed or clipped.");
        Find<Expander>("DnsAdvancedExpander").IsExpanded = false;

        network.SelectedTab = 2;
        var diagnostics = network.Diagnostics!;
        diagnostics.RefreshInternetTestHistory();
        diagnostics.LoadHistoryRun(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, loc.Culture));
        await SaveAsync("diagnostico-topo");
        if (page.FindName("DiagnosticsSummarySection") is not null)
            throw new InvalidOperationException("The interpretive summary section is still present.");
        await ScrollAsync("DiagnosticsScrollViewer", "DiagnosticsExternalSpeedSection");
        await SaveAsync("diagnostico-velocidade");
        if (page.FindName("DiagnosticsInternetTestPanel") is not null || page.FindName("InternetTestStartButton") is not null ||
            VisualChildren<Button>(Find<FrameworkElement>("DiagnosticsExternalSpeedSection")).Count(button =>
                button.Name is "ExternalCloudflareButton" or "ExternalLibreSpeedButton" or "ExternalFastButton" or "ExternalSpeedtestButton") != 4)
            throw new InvalidOperationException("External speed-test section is not clean or the internal panel is still visible.");
        await ScrollAsync("DiagnosticsScrollViewer", "DiagnosticsTracerouteSection");
        await SaveAsync("diagnostico-traceroute");

        var hardware = vm.Hardware;
        App.Services.GetRequiredService<Rc20HardwareFixture>().Ready.TrySetResult();
        typeof(DriverInformationViewModel).GetField("_read", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(hardware.Drivers, (Func<CancellationToken, Task<DriverInformationResult>>)(_ =>
                Task.FromResult(new DriverInformationResult(SimulatedDrivers(), false))));
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, hardware)).IsSelected = true;
        await Settle(500);
        await hardware.ShowDriversViewCommand.ExecuteAsync(null);
        var hardwarePage = Descendant<HardwarePage>(window);
        var hardwareScroll = (ScrollViewer)hardwarePage.FindName("HardwareScroll");
        var driverGrid = (DataGrid)hardwarePage.FindName("DriverInfoGrid");
        hardwareScroll.ScrollToTop();
        await Settle(150);
        var tab = (FrameworkElement)hardwarePage.FindName("DriverInfoTab");
        hardwareScroll.ScrollToVerticalOffset(tab.TransformToAncestor((FrameworkElement)hardwareScroll.Content).Transform(new Point()).Y);
        await Settle(250);
        await SaveAsync("drivers");
        if (!driverGrid.CanUserResizeColumns || !driverGrid.EnableRowVirtualization)
            throw new InvalidOperationException("Driver table does not keep resizable virtualized columns.");

        File.WriteAllText(Path.Combine(directory, "README-EVIDENCIAS.txt"),
            "Capturas do XAML real do WinCore Manager (WPF) com dados simulados (VisualHarness --etapa07b)." + Environment.NewLine +
            "Nenhuma varredura de rede, consulta DNS pública, teste de velocidade real ou leitura de drivers do computador foi executada." +
            Environment.NewLine);
    }
}
