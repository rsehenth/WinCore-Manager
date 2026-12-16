using System.Collections;
using System.IO;
using System.Net;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// Uso: VisualHarness --etapa06e-design --out <pasta> [--size 1160x760] [--scale 1.0]
// Somente dados simulados: nenhuma varredura, consulta DNS, sondagem ou leitura de drivers do host.
internal static partial class Program
{
    private static void ConfigureEtapa06EDesign(IServiceCollection services)
    {
        ConfigureEtapa04Dns(services);
        ConfigureEtapa05EDiagnostics(services);
        ConfigureRc20Hardware(services);
    }

    private static async Task CaptureEtapa06EDesignAsync(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        Directory.CreateDirectory(directory);
        var loc = LocalizationService.Current;
        var network = vm.Network!;
        var scanner = network.Scanner;
        var dns = network.DnsBenchmark!;
        var diagnostics = network.Diagnostics!;
        var root = (FrameworkElement)window.Content;

        async Task ShotAsync(string name)
        {
            await Settle(350);
            Shot(root, Path.Combine(directory, name + ".png"), scale);
        }
        void Go(object page) => vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;

        loc.Apply(LocalizationService.Portuguese);
        ApplyTheme("Dark");
        Go(network);
        network.SelectedTab = 0;
        await Settle(500);
        var page = Descendant<NetworkPage>(window);
        T Find<T>(string name) where T : class => (T)page.FindName(name);
        async Task BringAsync(string name)
        {
            Find<ScrollViewer>("DiagnosticsScrollViewer").ScrollToTop();
            await Settle(150);
            var scroll = Find<ScrollViewer>("DiagnosticsScrollViewer");
            var target = Find<FrameworkElement>(name);
            scroll.ScrollToVerticalOffset(target.TransformToAncestor((FrameworkElement)scroll.Content).Transform(new Point()).Y);
        }

        // Scanner
        await ShotAsync("01-scanner-inicial");
        FillSimulatedScan(scanner);
        await ShotAsync("02-scanner-resultados");
        scanner.IsScanning = true;
        scanner.Progress = 46;
        await ShotAsync("03-scanner-em-execucao");
        scanner.IsScanning = false;
        scanner.Progress = 100;
        scanner.SearchQuery = "zzz";
        await ShotAsync("04-scanner-sem-correspondencia");
        scanner.SearchQuery = "";

        // Benchmark DNS
        network.SelectedTab = 1;
        await ShotAsync("05-dns-inicial");
        _dnsTransportFixture!.Mode = SimulationMode.CompletedMixed;
        dns.SelectedMode = DnsBenchmarkMode.Custom;
        await ShotAsync("06-dns-modo-personalizado");
        dns.SelectedMode = DnsBenchmarkMode.Quick;
        await dns.StartBenchmarkCommand.ExecuteAsync(null);
        dns.ResultSubTabIndex = 0;
        var expander = Find<Expander>("DnsConfigExpander");
        expander.IsExpanded = false;
        await ShotAsync("07-dns-recomendacoes");
        Find<Expander>("DnsAdvancedExpander").IsExpanded = true;
        Find<FrameworkElement>("DnsChartList").BringIntoView();
        await ShotAsync("08-dns-grafico");
        dns.ResultSubTabIndex = 1;
        dns.ShowAdvancedColumns = true;
        dns.SelectedRow = dns.Rows.FirstOrDefault();
        await ShotAsync("09-dns-tabela-detalhe");
        dns.ShowAdvancedColumns = false;
        dns.LoadHistoryRun(DnsHistoryRun.FromResult(BuildSimulatedPartialInconclusiveResult(), "Ethernet (Simulado)"));
        dns.ResultSubTabIndex = 0;
        await ShotAsync("10-dns-inconclusivo");

        var dialog = new DnsCandidateSelectionWindow(dns, window) { ShowInTaskbar = false, ShowActivated = false };
        try
        {
            dialog.Show();
            await Settle(400);
            Shot((FrameworkElement)dialog.Content, Path.Combine(directory, "11-dns-selecao-provedores.png"), scale);
        }
        finally { dialog.Close(); }

        // Diagnóstico
        network.SelectedTab = 2;
        diagnostics.SelectedAdapter = diagnostics.Adapters.First(choice => choice.Adapter.Id == "sim-eth");
        await ShotAsync("12-diagnostico-inicial");
        void Load(bool partial = false) =>
            diagnostics.LoadHistoryRun(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), partial, loc.Culture));
        Load();
        Find<ScrollViewer>("DiagnosticsScrollViewer").ScrollToTop();
        await ShotAsync("13-diagnostico-topo");
        await BringAsync("DiagnosticsConnectivitySection");
        await ShotAsync("14-diagnostico-conectividade");
        await BringAsync("DiagnosticsMonitorSection");
        await ShotAsync("15-diagnostico-monitoramento");
        await BringAsync("DiagnosticsTracerouteSection");
        await ShotAsync("16-diagnostico-traceroute");
        Find<ScrollViewer>("DiagnosticsScrollViewer").ScrollToBottom();
        await ShotAsync("17-diagnostico-final");

        // Informações de Drivers
        var hardware = vm.Hardware;
        App.Services.GetRequiredService<Rc20HardwareFixture>().Ready.TrySetResult();
        typeof(DriverInformationViewModel).GetField("_read", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(hardware.Drivers, (Func<CancellationToken, Task<DriverInformationResult>>)(_ =>
                Task.FromResult(new DriverInformationResult(SimulatedDrivers(), false))));
        Go(hardware);
        await Settle(500);
        await hardware.ShowDriversViewCommand.ExecuteAsync(null);
        var hardwarePage = Descendant<HardwarePage>(window);
        var hardwareScroll = (ScrollViewer)hardwarePage.FindName("HardwareScroll");
        var grid = (DataGrid)hardwarePage.FindName("DriverInfoGrid");
        async Task DriversTopAsync()
        {
            hardwareScroll.ScrollToTop();
            await Settle(150);
            var tab = (FrameworkElement)hardwarePage.FindName("DriverInfoTab");
            hardwareScroll.ScrollToVerticalOffset(tab.TransformToAncestor((FrameworkElement)hardwareScroll.Content).Transform(new Point()).Y);
        }
        await DriversTopAsync();
        await ShotAsync("18-drivers-inventario");
        hardware.Drivers.Selected = hardware.Drivers.Devices.Cast<DriverInformationDevice>().First();
        hardwareScroll.ScrollToBottom();
        await ShotAsync("19-drivers-detalhes");
        hardware.Drivers.Selected = null;
        hardware.Drivers.Search = "zzz";
        await DriversTopAsync();
        await ShotAsync("20-drivers-sem-correspondencia");
        hardware.Drivers.Search = "";

        // Temas e idiomas
        async Task VariantAsync(string prefix)
        {
            Go(network);
            network.SelectedTab = 0;
            await Settle(400);
            page = Descendant<NetworkPage>(window);
            await ShotAsync(prefix + "-scanner");
            network.SelectedTab = 1;
            dns.SelectedMode = DnsBenchmarkMode.Quick;
            await dns.StartBenchmarkCommand.ExecuteAsync(null);
            dns.ResultSubTabIndex = 0;
            Find<Expander>("DnsConfigExpander").IsExpanded = false;
            await ShotAsync(prefix + "-dns");
            network.SelectedTab = 2;
            Load();
            await Settle(150);
            Find<ScrollViewer>("DiagnosticsScrollViewer").ScrollToTop();
            await ShotAsync(prefix + "-diagnostico");
            Go(hardware);
            await Settle(400);
            hardwarePage = Descendant<HardwarePage>(window);
            hardwareScroll = (ScrollViewer)hardwarePage.FindName("HardwareScroll");
            await DriversTopAsync();
            await ShotAsync(prefix + "-drivers");
        }

        ApplyTheme("Light");
        await VariantAsync("30-claro-pt");
        ApplyTheme("Dark");
        loc.Apply(LocalizationService.English);
        await VariantAsync("31-escuro-en");
        loc.Apply(LocalizationService.Spanish);
        await VariantAsync("32-escuro-es");
        loc.Apply(LocalizationService.Portuguese);
        ThemeResources.Install(Application.Current.Resources, AppTheme.Light, highContrast: true);
        await VariantAsync("33-alto-contraste-pt");

        ApplyTheme("Dark");
        vm.IsSidebarCollapsed = true;
        window.Width = 900;
        window.Height = 640;
        loc.Apply(LocalizationService.Spanish);
        await VariantAsync("34-compacto-es");

        loc.Apply(LocalizationService.Portuguese);
        File.WriteAllText(Path.Combine(directory, "README-EVIDENCIAS.txt"),
            "Capturas do XAML real do WinCore Manager (WPF) com dados simulados (VisualHarness --etapa06e-design)." + Environment.NewLine +
            "Nenhuma varredura de rede, consulta DNS pública, teste de velocidade ou leitura de drivers do computador foi executada." + Environment.NewLine);
    }

    private static void FillSimulatedScan(NetworkScannerViewModel scanner, bool sparse = false)
    {
        HostResult Host(int last, DiscoveryState state, DiscoveryMethod method, string? name, string? mac, string? vendor,
            double? latency, bool gateway = false, bool self = false) => new()
        {
            Address = IPAddress.Parse($"192.168.1.{last}"),
            State = state, Method = method, Hostname = name, MacAddress = mac, Vendor = vendor,
            LatencyMs = latency, IsGateway = gateway, IsSelf = self,
        };
        HostResult[] hosts =
        [
            Host(1, DiscoveryState.Detected, DiscoveryMethod.Icmp, "roteador.exemplo", "00:11:22:00:00:01", "Fabricante A (Simulado)", 2, gateway: true),
            Host(12, DiscoveryState.Detected, DiscoveryMethod.Icmp, "impressora.exemplo", "00:11:22:00:00:0C", "Fabricante B (Simulado)", 6),
            Host(25, DiscoveryState.Detected, DiscoveryMethod.Local, "este-pc.exemplo", "00:11:22:AA:BB:CC", "Fabricante C (Simulado)", 0, self: true),
            Host(31, DiscoveryState.Detected, DiscoveryMethod.Arp, null, "00:11:22:00:00:1F", "Fabricante D (Simulado)", null),
            Host(42, DiscoveryState.Inconclusive, DiscoveryMethod.NeighborTable, null, "00:11:22:00:00:2A", null, null),
            Host(57, DiscoveryState.Inconclusive, DiscoveryMethod.NeighborTable, "sensor.exemplo", "00:11:22:00:00:39", "Fabricante E (Simulado)", null),
            Host(80, DiscoveryState.NoResponse, DiscoveryMethod.None, null, null, null, null),
            Host(81, DiscoveryState.NoResponse, DiscoveryMethod.None, null, null, null, null),
        ];
        if (sparse)
        {
            hosts[3] = new HostResult
            {
                Address = IPAddress.Parse("192.168.1.31"),
                State = DiscoveryState.Detected,
                Method = DiscoveryMethod.Arp,
                MacAddress = "02:11:22:00:00:1F",
                IsLocallyAdministered = true,
            };
            var occupied = hosts.Select(host => host.Address).ToHashSet();
            hosts = [.. hosts, .. Enumerable.Range(1, 254)
                .Where(last => !occupied.Contains(IPAddress.Parse($"192.168.1.{last}")))
                .Select(last => Host(last, DiscoveryState.NoResponse, DiscoveryMethod.None, null, null, null, null))];
        }
        var type = typeof(NetworkScannerViewModel);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var rows = (IList)type.GetField("_allRows", flags)!.GetValue(scanner)!;
        foreach (var host in hosts) rows.Add(new NetworkHostRow(host));
        type.GetMethod("UpdateCounters", flags)!.Invoke(scanner, null);
        type.GetMethod("ApplyView", flags)!.Invoke(scanner, null);
        type.GetField("_displayCompleted", flags)!.SetValue(scanner, 254);
        type.GetField("_displayTotal", flags)!.SetValue(scanner, 254);
        type.GetMethod("SetStatus", flags)!.Invoke(scanner, ["Network.Outcome.Completed", Array.Empty<object?>()]);
        scanner.Progress = 100;
        scanner.ProgressCountText = LocalizationService.Current.Format("Network.Progress.Count", 254, 254);
    }

    private static IReadOnlyList<DriverInformationDevice> SimulatedDrivers() =>
    [
        new("Adaptador gráfico (Simulado)", "Display", "Fabricante A", true, "OK", 0, "Fornecedor A", "31.0.15.1234", new DateTime(2026, 9, 18), "oem12.inf", true, "Assinante de Exemplo"),
        new("Controlador Ethernet (Simulado)", "Net", "Fabricante B", true, "OK", 0, "Fornecedor B", "10.68.307.2026", new DateTime(2026, 3, 7), "oem4.inf", true, "Assinante de Exemplo"),
        new("Dispositivo de áudio de alta definição (Simulado)", "MEDIA", "Fabricante C", true, "OK", 0, "Fornecedor C", "6.0.9619.1", new DateTime(2025, 11, 2), "oem7.inf", true, "Assinante de Exemplo"),
        new("Dispositivo desconhecido (Simulado)", null, null, true, "Error", 28, null, null, null, null, null, null),
        new("Leitor de cartões (Simulado)", "USB", "Fabricante D", true, "Error", 10, "Fornecedor D", "2.1.0.4", new DateTime(2019, 6, 21), "oem19.inf", false, null),
        new("Controlador SATA AHCI padrão (Simulado)", "HDC", "Microsoft", true, "OK", 0, "Microsoft", "10.0.26100.1", new DateTime(2006, 6, 21), "mshdc.inf", true, "Microsoft Windows"),
        new("Câmera integrada (Simulado)", "Camera", "Fabricante E", true, "OK", 22, "Fornecedor E", "1.4.2.0", new DateTime(2024, 1, 15), "oem22.inf", null, null),
        new("Unidade removível desconectada (Simulado)", "DiskDrive", "Fabricante F", false, null, null, "Microsoft", "10.0.26100.1", new DateTime(2006, 6, 21), "disk.inf", true, "Microsoft Windows"),
    ];
}
