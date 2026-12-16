using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureEtapa05EDiagnostics(IServiceCollection services)
    {
        services.AddSingleton<INetworkAdapterProvider>(new Stage05EAdapterProvider());
        services.AddSingleton<INetworkAdapterDetailProvider>(new Stage05EDetailProvider());
    }

    private static async Task CaptureEtapa05EDiagnosticsAsync(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        Directory.CreateDirectory(directory);
        var loc = LocalizationService.Current;
        var network = vm.Network!;
        var diagnostics = network.Diagnostics!;
        var nav = vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, network));
        nav.IsSelected = true;
        network.SelectedTab = 2;
        await Settle(350);

        var page = Descendant<NetworkPage>(window);
        var scroll = page.FindName("DiagnosticsScrollViewer") as ScrollViewer;
        void ScrollTop() => scroll?.ScrollToTop();
        async Task BringAsync(string name)
        {
            if (page.FindName(name) is FrameworkElement element)
            {
                element.BringIntoView();
                await Settle(250);
            }
        }
        async Task ShotAsync(string name)
        {
            await Settle(250);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, name), scale);
        }
        void Load(NetworkDiagnosticSnapshot snapshot)
        {
            diagnostics.LoadHistoryRun(snapshot);
        }

        try
        {
            diagnostics.HistoryStore.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        loc.Apply(LocalizationService.Portuguese);
        ApplyTheme("Dark");
        diagnostics.SelectedAdapter = diagnostics.Adapters.FirstOrDefault(choice => choice.Adapter.Id == "sim-eth");
        await Settle(200);
        Load(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, loc.Culture));
        ScrollTop();
        await ShotAsync("01-diagnostico-visao-geral-simulado.png");

        await BringAsync("DiagnosticsConnectivitySection");
        await ShotAsync("02-conectividade-simulado.png");

        await BringAsync("DiagnosticsLatencyChart");
        await ShotAsync("03-monitoramento-grafico-simulado.png");

        await BringAsync("DiagnosticsTracerouteSection");
        await ShotAsync("04-traceroute-simulado.png");

        await BringAsync("DiagnosticsSpeedSection");
        await ShotAsync("05-teste-velocidade-simulado.png");

        await BringAsync("DiagnosticsSummarySection");
        await ShotAsync("06-resumo-historico-simulado.png");

        Load(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), true, loc.Culture));
        await BringAsync("DiagnosticsSpeedSection");
        await ShotAsync("07-parcial-limite-dados-simulado.png");

        diagnostics.SelectedAdapter = diagnostics.Adapters.FirstOrDefault(choice => choice.Adapter.Id == "sim-wifi");
        await Settle(200);
        Load(Stage05ESnapshot.Build(Stage05ESimulatedData.Wifi(), false, loc.Culture));
        ScrollTop();
        await ShotAsync("08-wifi-detalhes-simulado.png");

        diagnostics.SelectedAdapter = diagnostics.Adapters.FirstOrDefault(choice => choice.Adapter.Id == "sim-eth");
        await Settle(200);
        Load(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, loc.Culture));

        loc.Apply(LocalizationService.Portuguese);
        ApplyTheme("Light");
        Load(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, loc.Culture));
        ScrollTop();
        await ShotAsync("09-pt-br-light-simulado.png");

        loc.Apply(LocalizationService.English);
        ApplyTheme("Dark");
        Load(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, loc.Culture));
        ScrollTop();
        await ShotAsync("10-en-us-dark-simulado.png");

        loc.Apply(LocalizationService.Spanish);
        ApplyTheme("Dark");
        Load(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, loc.Culture));
        ScrollTop();
        await ShotAsync("11-es-es-dark-simulado.png");

        loc.Apply(LocalizationService.Portuguese);
        ThemeResources.Install(Application.Current.Resources, AppTheme.Light, highContrast: true);
        Load(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, loc.Culture));
        ScrollTop();
        await ShotAsync("12-pt-br-alto-contraste-simulado.png");
        ApplyTheme("Dark");

        diagnostics.HistoryStore.Save(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false,
            CultureInfo.GetCultureInfo("pt-BR")));
        diagnostics.HistoryStore.Save(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), true,
            CultureInfo.GetCultureInfo("pt-BR")));
        var historyWindow = new NetworkDiagnosticHistoryWindow(diagnostics.HistoryStore, diagnostics, window)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        try
        {
            historyWindow.Show();
            if (historyWindow.FindName("HistoryGrid") is DataGrid grid && grid.Items.Count > 0)
                grid.SelectedIndex = 0;
            await Settle(300);
            Shot((FrameworkElement)historyWindow.Content, Path.Combine(directory, "13-historico-diagnostico-simulado.png"),
                scale);
        }
        finally
        {
            historyWindow.Close();
        }

        loc.Apply(LocalizationService.Portuguese);
        ScrollTop();
        File.WriteAllText(Path.Combine(directory, "README-EVIDENCIAS.txt"),
            "Screenshots renderizados a partir do XAML real do WinCore Manager (WPF) usando dados simulados deterministicamente (VisualHarness --etapa05e-diagnostics)." +
            Environment.NewLine +
            "Nenhuma sondagem de rede física, teste de velocidade real ou alteração de configuração do Windows foi executada." +
            Environment.NewLine);
    }

    private sealed class Stage05EAdapterProvider : INetworkAdapterProvider
    {
        public IReadOnlyList<AdapterInfo> GetAdapters() =>
        [
            Stage05ESimulatedData.Ethernet(),
            Stage05ESimulatedData.Wifi(),
        ];
    }

    private sealed class Stage05EDetailProvider : INetworkAdapterDetailProvider
    {
        public Task<AdapterDetailInfo> ReadAsync(AdapterInfo adapter, CancellationToken cancellationToken = default) =>
            Task.FromResult(Stage05ESimulatedData.Detail(adapter));
    }

    internal static class Stage05ESimulatedData
    {
        public static AdapterInfo Ethernet() => new()
        {
            Id = "sim-eth",
            Name = "Ethernet (Simulado)",
            Description = "Adaptador Ethernet simulado para evidência visual",
            Kind = NetworkAdapterKind.Ethernet,
            InterfaceType = NetworkInterfaceType.Ethernet,
            OperationalStatus = OperationalStatus.Up,
            Ipv4Addresses = [new AdapterAddress(IPAddress.Parse("192.168.1.25"), 24)],
            Gateways = [IPAddress.Parse("192.168.1.1")],
            DnsServerAddresses = [IPAddress.Parse("192.168.1.1"), IPAddress.Parse("192.168.1.2")],
            MacAddress = "00:11:22:AA:BB:CC",
            InterfaceIndex = 18,
        };

        public static AdapterInfo Wifi() => new()
        {
            Id = "sim-wifi",
            Name = "Wi-Fi (Simulado)",
            Description = "Adaptador sem fio simulado para evidência visual",
            Kind = NetworkAdapterKind.Wireless,
            InterfaceType = NetworkInterfaceType.Wireless80211,
            OperationalStatus = OperationalStatus.Up,
            Ipv4Addresses = [new AdapterAddress(IPAddress.Parse("192.168.50.25"), 24)],
            Gateways = [IPAddress.Parse("192.168.50.1")],
            DnsServerAddresses = [IPAddress.Parse("192.168.50.1")],
            MacAddress = "02:11:22:AA:BB:CC",
            InterfaceIndex = 8,
        };

        public static AdapterDetailInfo Detail(AdapterInfo adapter) => new()
        {
            Adapter = adapter,
            Manufacturer = adapter.Kind == NetworkAdapterKind.Wireless
                ? "Fabricante Sem Fio (Simulado)"
                : "Fabricante Ethernet (Simulado)",
            DhcpEnabled = true,
            ReceiveLinkSpeedBps = adapter.Kind == NetworkAdapterKind.Wireless ? 866_000_000 : 1_000_000_000,
            TransmitLinkSpeedBps = adapter.Kind == NetworkAdapterKind.Wireless ? 866_000_000 : 1_000_000_000,
            IncomingErrors = adapter.Kind == NetworkAdapterKind.Wireless ? 1 : 0,
            OutgoingErrors = 0,
            IncomingDiscards = adapter.Kind == NetworkAdapterKind.Wireless ? 4 : 1,
            OutgoingDiscards = 0,
            Wifi = adapter.Kind == NetworkAdapterKind.Wireless
                ? new WifiInfo(82, 5180, 36, WifiStandard.Dot11Ac)
                : null,
        };
    }

    internal static class Stage05ESnapshot
    {
        public static NetworkDiagnosticSnapshot Build(AdapterInfo adapter, bool partial, CultureInfo culture)
        {
            var now = DateTimeOffset.Now;
            var detail = Stage05ESimulatedData.Detail(adapter);
            var sampleCount = partial ? 24 : 48;
            var samples = new List<StabilitySample>(sampleCount);
            for (var index = 0; index < sampleCount; index++)
            {
                var at = now.AddMilliseconds(-(sampleCount - index) * 1000);
                if (!partial && (index == 17 || index == 18))
                {
                    samples.Add(new StabilitySample(at, null, false));
                    continue;
                }
                var rtt = 18 + Math.Sin(index / 4.0) * 5 + (index % 7 == 0 ? 4 : 0);
                samples.Add(new StabilitySample(at, rtt, true));
            }
            var latencySamples = samples.Select(sample => new LatencySample(sample.At, sample.RttMs)).ToArray();
            var latency = LatencyMetrics.Summarize(latencySamples);
            var interruptionTicks = samples.Select(sample => (sample.At, sample.AnyTargetSucceeded)).ToArray();
            var interruptionDetails = LatencyMetrics.FindInterruptions(interruptionTicks, 2);

            var connectivity = new ConnectivityDiagnosticResult
            {
                AdapterId = adapter.Id,
                AdapterName = adapter.Name,
                AdapterAddress = adapter.PrimaryIpv4Text ?? string.Empty,
                At = now.AddMinutes(-2),
                State = DiagnosticRunState.Completed,
                Checks =
                [
                    new DiagnosticCheck(DiagnosticCheckKind.Adapter, DiagnosticCheckState.Passed,
                        "Network.Diagnostics.Check.AdapterUp", adapter.Name, Evidence: DiagnosticCheckEvidence.AdapterState),
                    new DiagnosticCheck(DiagnosticCheckKind.IpConfiguration, DiagnosticCheckState.Passed,
                        "Network.Diagnostics.Check.IpValid", adapter.PrimaryIpv4Text ?? adapter.Name,
                        Evidence: DiagnosticCheckEvidence.IpConfiguration),
                    new DiagnosticCheck(DiagnosticCheckKind.Gateway, DiagnosticCheckState.Warning,
                        "Network.Diagnostics.Check.GatewayNoIcmp", adapter.Gateways.FirstOrDefault()?.ToString(),
                        Evidence: DiagnosticCheckEvidence.Icmp),
                    new DiagnosticCheck(DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Passed,
                        "Network.Diagnostics.Check.Ipv4Reachable", "1.1.1.1", 23.4,
                        DiagnosticCheckEvidence.Icmp),
                    new DiagnosticCheck(DiagnosticCheckKind.Ipv6Connectivity, DiagnosticCheckState.Skipped,
                        "Network.Diagnostics.Check.Ipv6NotConfigured"),
                    new DiagnosticCheck(DiagnosticCheckKind.DnsResolution, DiagnosticCheckState.Passed,
                        "Network.Diagnostics.Check.DnsResolved", "www.msftconnecttest.com (203.0.113.10)", 18.2,
                        DiagnosticCheckEvidence.Dns),
                    new DiagnosticCheck(DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Passed,
                        "Network.Diagnostics.Check.HttpsReachable", "www.msftconnecttest.com", 42.1,
                        DiagnosticCheckEvidence.Https),
                ],
                Latency = latency,
                PrimaryTarget = "1.1.1.1",
                Interruptions = interruptionDetails.Count,
                Elapsed = TimeSpan.FromSeconds(4.2),
                InterfaceAttributionLimited = true,
            };
            var monitor = new StabilityMonitorResult
            {
                Mode = partial ? MonitoringMode.Extended : MonitoringMode.Complete,
                Status = partial ? StabilityMonitorStatus.Cancelled : StabilityMonitorStatus.Completed,
                Reason = partial ? "UserCancelled" : null,
                AdapterId = adapter.Id,
                AdapterName = adapter.Name,
                At = now.AddMinutes(-1),
                PlannedDuration = partial ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(60),
                Elapsed = partial ? TimeSpan.FromSeconds(84) : TimeSpan.FromSeconds(60),
                Targets = ["1.1.1.1", adapter.Gateways.FirstOrDefault()?.ToString() ?? "192.168.1.1"],
                PrimaryTarget = "1.1.1.1",
                Samples = samples,
                Latency = latency,
                LossPercent = latency.LossPercent,
                JitterMs = latency.JitterMs,
                Interruptions = interruptionDetails.Count,
                InterruptionDetails = interruptionDetails,
                FailedTicks = samples.Count(sample => !sample.AnyTargetSucceeded),
                InterfaceAttributionLimited = true,
            };
            var hops = new List<TracerouteHopResult>
            {
                Hop(1, "192.168.1.1", 1.4, TracerouteHopStatus.TtlExpired),
                Hop(2, "100.64.0.1", 8.7, TracerouteHopStatus.TtlExpired),
                Hop(3, "187.100.10.1", 14.2, TracerouteHopStatus.TtlExpired),
                Hop(4, null, null, TracerouteHopStatus.Timeout),
                Hop(5, "198.41.0.4", 21.8, TracerouteHopStatus.TtlExpired),
                Hop(6, "1.1.1.1", 23.4, TracerouteHopStatus.Reply),
            };
            var traceroute = new TracerouteResult
            {
                TargetText = "1.1.1.1",
                ResolvedAddress = "1.1.1.1",
                Status = TracerouteResultStatus.DestinationReached,
                At = now.AddSeconds(-40),
                Hops = hops,
                Elapsed = TimeSpan.FromSeconds(12.4),
                InterfaceAttributionLimited = true,
            };
            var speed = new SpeedTestResult
            {
                Provider = SpeedTestProvider.Cloudflare,
                Status = partial ? SpeedTestStatus.Cancelled : SpeedTestStatus.Completed,
                Reason = partial ? "UserCancelled" : null,
                At = now.AddSeconds(-30),
                ServerName = "Cloudflare (GRU · São Paulo)",
                ServerEndpoint = "speed.cloudflare.com",
                DownloadMbps = partial ? 412.6 : 523.4,
                UploadMbps = partial ? null : 247.8,
                IdleLatencyMs = 11.2,
                DownloadLoadedLatencyMs = partial ? 26.4 : 24.1,
                UploadLoadedLatencyMs = partial ? null : 19.3,
                JitterMs = 2.4,
                PacketLossPercent = null,
                BufferbloatMs = partial ? 15.2 : 12.9,
                Duration = partial ? TimeSpan.FromSeconds(6.4) : TimeSpan.FromSeconds(18.7),
                DownloadedBytes = partial ? 12L * 1024 * 1024 : 30L * 1024 * 1024,
                UploadedBytes = partial ? 0 : 20L * 1024 * 1024,
                DataCapBytes = SpeedTestLimits.DefaultDataCapBytes,
                LimitedByCap = partial,
                LatencySamples = 8,
                Limitations = partial ? ["ShortSamples"] : [],
            };
            var findings = DiagnosticSummaryBuilder.Build(detail, connectivity, monitor, traceroute, speed, culture);
            return new NetworkDiagnosticSnapshot
            {
                At = now,
                AdapterId = adapter.Id,
                AdapterName = adapter.Name,
                AdapterKind = adapter.Kind.ToString(),
                AdapterAddress = adapter.PrimaryIpv4Text ?? string.Empty,
                Checks = connectivity.Checks,
                Latency = connectivity.Latency,
                Interruptions = connectivity.Interruptions,
                ConnectivityElapsed = connectivity.Elapsed,
                ConnectivityState = connectivity.State,
                ConnectivityReason = connectivity.Reason,
                Monitor = monitor,
                Traceroute = traceroute,
                SpeedTest = speed,
                Findings = findings,
            };
        }

        private static TracerouteHopResult Hop(int number, string? address, double? latency, TracerouteHopStatus status) =>
            new()
            {
                Hop = number,
                Address = address,
                LatencyMs = latency,
                Status = status,
                Probes =
                [
                    new TracerouteProbeReply(status, address, latency),
                    new TracerouteProbeReply(status, address, latency),
                ],
            };
    }
}
