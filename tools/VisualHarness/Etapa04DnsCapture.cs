using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static SimulatedDnsTransportFactory? _dnsTransportFixture;

    private static void ConfigureEtapa04Dns(IServiceCollection services)
    {
        var adapterProvider = new SimulatedAdapterProvider();
        _dnsTransportFixture = new SimulatedDnsTransportFactory();
        var watcher = new SimulatedNetworkChangeWatcher();

        services.AddSingleton<INetworkAdapterProvider>(adapterProvider);
        services.AddSingleton<INetworkChangeWatcher>(watcher);
        services.AddSingleton(sp => new DnsBenchmarkEngine(
            sp.GetRequiredService<INetworkOperationGate>(),
            sp.GetRequiredService<NetworkSocketGate>(),
            _dnsTransportFixture,
            sp.GetRequiredService<INetworkChangeWatcher>()));
    }

    private static async Task CaptureEtapa04DnsAsync(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        Directory.CreateDirectory(directory);
        var loc = LocalizationService.Current;
        var network = vm.Network!;
        var dns = network.DnsBenchmark!;

        var nav = vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, network));
        nav.IsSelected = true;
        network.SelectedTab = 1;
        await Settle(350);

        // 1. Estado inicial (PT-BR, Dark)
        loc.Apply(LocalizationService.Portuguese);
        ApplyTheme("Dark");
        await Settle(250);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "01-estado-inicial-simulado.png"), scale);

        // 2. Benchmark em execução (dados simulados determinísticos, pausado no meio)
        _dnsTransportFixture!.Mode = SimulationMode.RunningGate;
        _dnsTransportFixture.ResetGate();
        var runTask = dns.StartBenchmarkCommand.ExecuteAsync(null);
        await _dnsTransportFixture.WaitMidRunAsync();
        await Settle(350);
        dns.ResultSubTabIndex = 1; // Mostrar tabela progressiva durante execução
        await Settle(250);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "02-em-execucao-simulado.png"), scale);
        dns.CancelCommand.Execute(null);
        await runTask;
        await Settle(200);

        // 3. Execução simulada concluída: Recomendações e Gráfico Comparativo
        _dnsTransportFixture.Mode = SimulationMode.CompletedMixed;
        dns.SelectedMode = DnsBenchmarkMode.Quick;
        await dns.StartBenchmarkCommand.ExecuteAsync(null);
        dns.ResultSubTabIndex = 0;
        var page = Descendant<NetworkPage>(window);
        if (page.FindName("DnsConfigExpander") is Expander cfgExpander)
            cfgExpander.IsExpanded = false;
        await Settle(350);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "03-resultados-recomendacoes-simulado.png"), scale);

        if (page.FindName("DnsChartList") is FrameworkElement chartElement)
        {
            chartElement.BringIntoView();
            await Settle(250);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, "03b-grafico-comparativo-simulado.png"), scale);
        }

        // Salvar duas execuções simuladas no histórico para capturar histórico e comparação
        dns.SaveToHistoryCommand.Execute(null);
        _dnsTransportFixture.LatencyOffsetMs = 3.2;
        await dns.StartBenchmarkCommand.ExecuteAsync(null);
        dns.SaveToHistoryCommand.Execute(null);
        _dnsTransportFixture.LatencyOffsetMs = 0;
        await Settle(250);

        // 4. Tabela detalhada + linha selecionada com métricas avançadas
        dns.ResultSubTabIndex = 1;
        dns.ShowAdvancedColumns = true;
        dns.SelectedRow = dns.Rows.FirstOrDefault();
        await Settle(300);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "04-resultados-tabela-simulado.png"), scale);
        dns.ShowAdvancedColumns = false;

        // 5. Diálogo de seleção de candidatos (mostrando DNS4EU opt-in + painel personalizado DoH/DoT)
        var selectDialog = new DnsCandidateSelectionWindow(dns, window)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        try
        {
            selectDialog.Show();
            if (selectDialog.FindName("CandidateSearch") is WinCoreManager.Components.SearchField search)
                search.Query = "DNS";
            if (selectDialog.FindName("CustomSection") is Expander expander)
                expander.IsExpanded = true;
            if (selectDialog.FindName("CustomProtocolBox") is ComboBox protoBox)
                protoBox.SelectedIndex = 2; // DoH
            await Settle(300);
            Shot((FrameworkElement)selectDialog.Content, Path.Combine(directory, "05-selecao-candidatos-simulado.png"), scale);
        }
        finally
        {
            selectDialog.Close();
        }

        // 6. Diálogo de histórico com comparação equivalente
        var historyDialog = new DnsHistoryWindow(dns.HistoryStore, dns, window)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        try
        {
            historyDialog.Show();
            if (historyDialog.FindName("HistoryGrid") is DataGrid histGrid && histGrid.Items.Count >= 2)
            {
                histGrid.SelectedItems.Add(histGrid.Items[0]);
                histGrid.SelectedItems.Add(histGrid.Items[1]);
                if (historyDialog.FindName("CompareButton") is Button cmpBtn)
                    cmpBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            await Settle(300);
            Shot((FrameworkElement)historyDialog.Content, Path.Combine(directory, "06-historico-comparacao-simulado.png"), scale);
        }
        finally
        {
            historyDialog.Close();
        }

        // 7. Estado de cancelamento / parcial / inconclusivo
        var partialResult = BuildSimulatedPartialInconclusiveResult();
        dns.LoadHistoryRun(DnsHistoryRun.FromResult(partialResult, "Ethernet (Simulado)"));
        dns.ResultSubTabIndex = 1;
        dns.SelectedRow = dns.Rows.FirstOrDefault();
        await Settle(300);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "07-cancelado-inconclusivo-simulado.png"), scale);

        // 8. Variações de idioma e tema (Recomendações e Gráfico concluídos)
        await dns.StartBenchmarkCommand.ExecuteAsync(null);
        dns.ResultSubTabIndex = 0;

        loc.Apply(LocalizationService.Portuguese);
        ApplyTheme("Light");
        await Settle(300);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "08-pt-br-light-simulado.png"), scale);

        loc.Apply(LocalizationService.English);
        ApplyTheme("Dark");
        await Settle(300);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "09-en-us-dark-simulado.png"), scale);

        loc.Apply(LocalizationService.Spanish);
        ApplyTheme("Dark");
        await Settle(300);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "10-es-es-dark-simulado.png"), scale);

        loc.Apply(LocalizationService.Portuguese);
        ThemeResources.Install(Application.Current.Resources, AppTheme.Light, highContrast: true);
        await Settle(300);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "11-pt-br-alto-contraste-simulado.png"), scale);

        // 9. Janela reduzida + sidebar recolhida
        if (page.FindName("DnsConfigExpander") is Expander cfgExp2)
            cfgExp2.IsExpanded = true;
        ApplyTheme("Dark");
        vm.IsSidebarCollapsed = true;
        window.Width = 860;
        window.Height = 620;
        await Settle(300);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "12-janela-reduzida-sidebar-recolhida-simulado.png"), scale);

        File.WriteAllText(Path.Combine(directory, "README-EVIDENCIAS.txt"),
            "Screenshots renderizados a partir do XAML real do WinCore Manager (WPF) usando dados simulados deterministicamente (VisualHarness --etapa04-dns)." +
            Environment.NewLine +
            "Nenhuma consulta de rede pública foi executada e nenhuma configuração de DNS do sistema foi alterada." +
            Environment.NewLine);
    }

    private static DnsBenchmarkResult BuildSimulatedPartialInconclusiveResult()
    {
        var c1 = new DnsCandidate("Udp|1.1.1.1|53|", "Cloudflare 1.1.1.1", "Cloudflare", DnsFiltering.Unfiltered,
            true, DnsProtocol.Udp, AddressFamily.InterNetwork, "1.1.1.1", 53, null, null, DnsCandidateSource.Catalog);
        var c2 = new DnsCandidate("Udp|9.9.9.9|53|", "Quad9 Secure", "Quad9", DnsFiltering.Security,
            true, DnsProtocol.Udp, AddressFamily.InterNetwork, "9.9.9.9", 53, null, null, DnsCandidateSource.Catalog);
        var c3 = new DnsCandidate("Udp|2606:4700:4700::1111|53|", "Cloudflare 1.1.1.1", "Cloudflare", DnsFiltering.Unfiltered,
            true, DnsProtocol.Udp, AddressFamily.InterNetworkV6, "2606:4700:4700::1111", 53, null, null, DnsCandidateSource.Catalog);

        var partialAttempts = new[]
        {
            new DnsAttemptResult(DnsCategory.Cached, DnsAttemptStatus.Success, 0, true, false, 14.2),
            new DnsAttemptResult(DnsCategory.UncachedApproximation, DnsAttemptStatus.Success, 3, true, false, 28.6),
            new DnsAttemptResult(DnsCategory.DotCom, DnsAttemptStatus.Timeout, null, true, false, 1500),
        };
        var partialStats = DnsRanking.Statistics(partialAttempts);
        var emptyStats = DnsRanking.Statistics([]);
        var plan = new DnsBenchmarkPlan(DnsBenchmarkMode.Quick, 1, "sim-eth", [c1, c2, c3], 10, 10, 12,
            TimeSpan.FromMilliseconds(1500), TimeSpan.FromSeconds(60), 48);

        var r1 = new DnsCandidateResult(c1, DnsCandidateState.Measured, partialStats,
            partialAttempts.GroupBy(a => a.Category).ToDictionary(g => g.Key, DnsRanking.Statistics),
            DnsDiagnosis.Inconclusive, DnsDiagnosis.Inconclusive, DnsDiagnosis.Inconclusive, DnsDiagnosis.Passed,
            new(null, null, 0, null, null), new(16, 3, 3, 1, 0, 13, 1), partialAttempts);
        var r2 = new DnsCandidateResult(c2, DnsCandidateState.FailFast, emptyStats, new Dictionary<DnsCategory, DnsStatistics>(),
            DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.Inconclusive,
            new(null, null, 0, null, null), new(16, 6, 6, 6, 10, 10, 0), []);
        var r3 = new DnsCandidateResult(c3, DnsCandidateState.LocalIpv6Unavailable, emptyStats, new Dictionary<DnsCategory, DnsStatistics>(),
            DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.Failed,
            new(null, null, 0, null, null), new(16, 1, 1, 1, 0, 15, 0), []);

        return new DnsBenchmarkResult(plan, DnsBenchmarkState.Cancelled, TimeSpan.FromSeconds(4.2),
            [r1, r2, r3], DnsRanking.Build([r1, r2, r3], 10), new(48, 10, 10, 8, 10, 38, 1), "UserCancelled");
    }

    private enum SimulationMode { CompletedMixed, RunningGate }

    private sealed class SimulatedAdapterProvider : INetworkAdapterProvider
    {
        public IReadOnlyList<AdapterInfo> GetAdapters() =>
        [
            new AdapterInfo
            {
                Id = "sim-eth",
                Name = "Ethernet (Simulado)",
                Description = "Adaptador Simulado para Evidência Visual",
                Kind = NetworkAdapterKind.Ethernet,
                OperationalStatus = OperationalStatus.Up,
                Ipv4Addresses = [new(IPAddress.Parse("192.168.1.25"), 24)],
                Gateways = [IPAddress.Parse("192.168.1.1")],
                DnsServerAddresses = [IPAddress.Parse("192.168.1.1")],
            },
        ];
    }

    private sealed class SimulatedNetworkChangeWatcher : INetworkChangeWatcher
    {
        public event EventHandler? Changed { add { } remove { } }
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }

    private sealed class SimulatedDnsTransportFactory : IDnsTransportFactory
    {
        private int _calls;
        private TaskCompletionSource _midRun = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SimulationMode Mode { get; set; } = SimulationMode.CompletedMixed;
        public double LatencyOffsetMs { get; set; }
        public bool EnableIpv6 { get; set; }

        public void ResetGate()
        {
            _calls = 0;
            _midRun = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public Task WaitMidRunAsync() => _midRun.Task.WaitAsync(TimeSpan.FromSeconds(5));

        public IDnsTransport Open(DnsCandidate candidate) => new Transport(this, candidate);

        private sealed class Transport(SimulatedDnsTransportFactory owner, DnsCandidate candidate) : IDnsTransport
        {
            public async Task<DnsExchange> QueryAsync(DnsProbe probe, TimeSpan timeout, CancellationToken cancellationToken)
            {
                if (owner.Mode == SimulationMode.RunningGate)
                {
                    var count = Interlocked.Increment(ref owner._calls);
                    if (count <= 45)
                    {
                        await Task.Delay(12, cancellationToken).ConfigureAwait(false);
                        return BuildReply(probe, 14.0);
                    }
                    owner._midRun.TrySetResult();
                    try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return new(null, null, true, true, 1.0, null); }
                }

                await Task.Delay(2, cancellationToken).ConfigureAwait(false);
                if (candidate.Family == AddressFamily.InterNetworkV6 && !owner.EnableIpv6)
                    return new(null, DnsAttemptStatus.LocalNetworkUnavailable, false, false, 1.0, null);

                var baseLatency = candidate.Provider switch
                {
                    "Cloudflare" => 11.4,
                    "Google" => 16.8,
                    "Control D" => 18.9,
                    "AdGuard" => 21.6,
                    "Quad9" => 22.4,
                    "Cisco" => 27.1,
                    "CleanBrowsing" => 31.8,
                    _ => 24.5,
                };
                if (candidate.Protocol == DnsProtocol.Tcp) baseLatency += 4.2;
                if (candidate.Protocol == DnsProtocol.Doh) baseLatency += 9.6;
                if (candidate.Protocol == DnsProtocol.Dot) baseLatency += 7.1;
                if (probe.Expectation == DnsExpectation.NxDomain) baseLatency += 8.5;
                if (probe.Name == "com") baseLatency += 3.0;
                baseLatency += owner.LatencyOffsetMs;

                return BuildReply(probe, baseLatency);
            }

            private DnsExchange BuildReply(DnsProbe probe, double latencyMs)
            {
                if (probe.Expectation == DnsExpectation.BadSignature)
                    return new(new(2, false, 6, false, []), null, true, false, latencyMs, null);
                if (probe.Expectation == DnsExpectation.NxDomain)
                    return new(new(3, false, null, false, []), null, true, false, latencyMs, null);
                var conn = candidate.Protocol is DnsProtocol.Doh or DnsProtocol.Dot ? new DnsConnection(4.5, 11.2) : null;
                return new(new(0, true, null, true, [IPAddress.Parse("93.184.216.34")]), null, true, false, latencyMs, conn);
            }

            public void Dispose() { }
        }
    }
}
