using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests.Network.Diagnostics;

public class DiagnosticHistoryAndViewModelTests
{
    private static NetworkDiagnosticSnapshot Snapshot(DateTimeOffset? at = null, string adapter = "Ethernet") => new()
    {
        At = at ?? DateTimeOffset.Now,
        AdapterId = "eth",
        AdapterName = adapter,
        AdapterAddress = "192.168.1.10",
        Checks =
        [
            new DiagnosticCheck(DiagnosticCheckKind.Adapter, DiagnosticCheckState.Passed,
                "Network.Diagnostics.Check.AdapterUp", adapter),
            new DiagnosticCheck(DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Passed,
                "Network.Diagnostics.Check.HttpsReachable", "probe.invalid", 12.5),
        ],
        Latency = new LatencySummary(4, 4, 0, 10, 15, 15, 20, 2.5),
        Interruptions = 0,
        Monitor = new StabilityMonitorResult
        {
            Mode = MonitoringMode.Complete,
            Status = StabilityMonitorStatus.Completed,
            PlannedDuration = TimeSpan.FromSeconds(60),
            Elapsed = TimeSpan.FromSeconds(59),
            Targets = ["1.1.1.1"],
            PrimaryTarget = "1.1.1.1",
            Samples = [new StabilitySample(DateTimeOffset.Now, 12, true)],
            Latency = new LatencySummary(1, 1, 0, 12, 12, 12, 12, null),
            LossPercent = 0,
            JitterMs = 2,
        },
        Traceroute = new TracerouteResult
        {
            TargetText = "203.0.113.10",
            ResolvedAddress = "203.0.113.10",
            Status = TracerouteResultStatus.DestinationReached,
            Hops =
            [
                new TracerouteHopResult
                {
                    Hop = 1,
                    Address = "192.168.1.1",
                    LatencyMs = 1.2,
                    Status = TracerouteHopStatus.TtlExpired,
                    Probes = [new TracerouteProbeReply(TracerouteHopStatus.TtlExpired, "192.168.1.1", 1.2)],
                },
            ],
        },
        Findings =
        [
            new DiagnosticFinding("Test", DiagnosticFindingSeverity.Info,
                "Network.Diagnostics.Finding.IcmpBlockedHttpsWorks", []),
        ],
    };

    [Fact]
    public void Diagnostic_history_store_limits_runs_and_quarantines_only_corruption()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new NetworkDiagnosticHistoryStore(Path.Combine(root, "diagnostics.json"));
            var baseAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            for (var index = 0; index < 25; index++)
                store.Save(Snapshot(baseAt.AddMinutes(index), $"Ethernet {index}"));

            var loaded = store.Load();
            Assert.Equal(NetworkDiagnosticHistoryStore.MaxRuns, loaded.Count);
            Assert.Equal(baseAt.AddMinutes(24), loaded[0].At);
            Assert.Equal(loaded.Count, loaded.Select(run => run.Id).Distinct().Count());

            File.WriteAllText(store.Path, "{ not valid json");
            Assert.Empty(store.Load());
            Assert.True(File.Exists(store.Path + ".bad"));
            Assert.False(File.Exists(store.Path));
            store.Save(Snapshot());
            Assert.Single(store.Load());
            Assert.Equal(1, store.Clear());
            Assert.Empty(store.Load());
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Locked_diagnostic_history_propagates_io_errors_without_quarantine_or_overwrite()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new NetworkDiagnosticHistoryStore(Path.Combine(root, "diagnostics.json"));
            store.Save(Snapshot(adapter: "Original"));
            var before = File.ReadAllText(store.Path);
            using (new FileStream(store.Path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                AssertIoError(() => store.Load());
                AssertIoError(() => store.Save(Snapshot(adapter: "Replacement")));
                AssertIoError(() => store.Clear());
            }
            Assert.False(File.Exists(store.Path + ".bad"));
            Assert.Equal(before, File.ReadAllText(store.Path));
            Assert.Equal("Original", Assert.Single(store.Load()).AdapterName);
            Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Diagnostic_exports_are_localized_bom_neutralize_formulas_and_show_unavailable_as_dash()
    {
        var snapshot = Snapshot(adapter: "=CMD|' /C calc'!A0");
        snapshot = new NetworkDiagnosticSnapshot
        {
            Id = snapshot.Id,
            At = snapshot.At,
            AdapterId = snapshot.AdapterId,
            AdapterName = snapshot.AdapterName,
            AdapterAddress = "=1+1",
            Checks =
            [
                new DiagnosticCheck(DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Failed,
                    "Network.Diagnostics.Check.HttpsFailed", "=HYPERLINK(\"http://evil\")", 12.5),
            ],
            Latency = snapshot.Latency,
            Monitor = snapshot.Monitor,
            Traceroute = snapshot.Traceroute,
            Findings =
            [
                new DiagnosticFinding("HighLatency", DiagnosticFindingSeverity.Warning,
                    "Network.Diagnostics.Finding.HighLatency", ["=150"]),
                new DiagnosticFinding("IcmpBlockedHttpsWorks", DiagnosticFindingSeverity.Info,
                    "Network.Diagnostics.Finding.IcmpBlockedHttpsWorks", []),
            ],
        };
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        using var root = new TempDirectory();
        var csvPath = Path.Combine(root.Path, "diagnostic.csv");
        var txtPath = Path.Combine(root.Path, "diagnostic.txt");

        await NetworkReportExporter.WriteDiagnosticCsvAsync(csvPath, snapshot, pt);
        await NetworkReportExporter.WriteDiagnosticTxtAsync(txtPath, snapshot, CultureInfo.GetCultureInfo("en-US"),
            DateTimeOffset.Now);

        var csvBytes = await File.ReadAllBytesAsync(csvPath);
        var txtBytes = await File.ReadAllBytesAsync(txtPath);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, csvBytes[..3]);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, txtBytes[..3]);
        var csv = Encoding.UTF8.GetString(csvBytes, 3, csvBytes.Length - 3);
        var txt = Encoding.UTF8.GetString(txtBytes, 3, txtBytes.Length - 3);

        Assert.Contains(NetworkReportExporter.Text(pt, "Network.Diagnostics.Export.Column.Section"), csv);
        Assert.Contains("'=CMD", csv);
        Assert.Contains("'=1+1", csv);
        Assert.Contains("'=HYPERLINK", csv);
        Assert.Contains("'=150", csv);
        Assert.Contains("Network Diagnostics — WinCore Manager", txt);
        Assert.Contains("ICMP no response, but HTTPS is working.", txt);
        Assert.Contains("traffic cannot be guaranteed to originate", txt);
        Assert.Contains("not automatically assign responsibility", txt);
        Assert.Contains("—", txt);

        foreach (var culture in new[]
                 {
                     CultureInfo.GetCultureInfo("pt-BR"),
                     CultureInfo.GetCultureInfo("en-US"),
                     CultureInfo.GetCultureInfo("es-ES"),
                 })
        {
            var localizedCsv = NetworkReportExporter.BuildDiagnosticCsv(snapshot, culture);
            var localizedTxt = NetworkReportExporter.BuildDiagnosticTxt(snapshot, culture, DateTimeOffset.Now);
            Assert.Contains(NetworkReportExporter.Text(culture, "Network.Diagnostics.Export.ReportTitle"), localizedTxt);
            Assert.False(string.IsNullOrWhiteSpace(localizedCsv));
        }
    }

    [Fact]
    public Task Diagnostic_history_load_export_localization_and_external_links_work_in_view_model() => WpfTestThread.Run(async () =>
    {
        var previousLanguage = LocalizationService.Current.CultureName;
        LocalizationService.Current.Apply(LocalizationService.Portuguese);
        try
        {
            using var fixture = new VmFixture();
            var vm = fixture.ViewModel;
            var opened = new List<Uri>();
            vm.LaunchUri = uri => { opened.Add(uri); return true; };

            vm.LoadHistoryRun(Snapshot());
            Assert.True(vm.HasAnyResults);
            Assert.False(string.IsNullOrWhiteSpace(vm.ActionFeedbackText));

            using var root = new TempDirectory();
            var csvPath = Path.Combine(root.Path, "vm.csv");
            var txtPath = Path.Combine(root.Path, "vm.txt");
            vm.PickSavePath = (name, _) => name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? csvPath : txtPath;
            await vm.ExportCsvCommand.ExecuteAsync(null);
            await vm.ExportTxtCommand.ExecuteAsync(null);
            Assert.True(File.Exists(csvPath));
            Assert.True(File.Exists(txtPath));
            vm.SaveToHistoryCommand.Execute(null);
            Assert.Single(fixture.HistoryStore.Load());

            LocalizationService.Current.Apply(LocalizationService.English);
            Assert.Equal("Network Diagnostics", LocalizationService.Current["Network.Diagnostics.Title"]);
            LocalizationService.Current.Apply(LocalizationService.Spanish);
            Assert.Equal("Diagnóstico de Red", LocalizationService.Current["Network.Diagnostics.Title"]);
            LocalizationService.Current.Apply(LocalizationService.Portuguese);

            vm.OpenCloudflareCommand.Execute(null);
            Assert.Equal(new Uri("https://speed.cloudflare.com/"), opened[^1]);
            vm.OpenLibreSpeedCommand.Execute(null);
            Assert.Equal(new Uri("https://librespeed.org/"), opened[^1]);
            vm.OpenFastCommand.Execute(null);
            Assert.Equal(new Uri("https://fast.com/"), opened[^1]);
            vm.OpenSpeedtestCommand.Execute(null);
            Assert.Equal(new Uri("https://www.speedtest.net/pt"), opened[^1]);
            Assert.Equal(LocalizationService.Current["Network.Diagnostics.External.Opened"], vm.ActionFeedbackText);

            LocalizationService.Current.Apply(LocalizationService.English);
            vm.OpenSpeedtestCommand.Execute(null);
            Assert.Equal(new Uri("https://www.speedtest.net/"), opened[^1]);
            LocalizationService.Current.Apply(LocalizationService.Spanish);
            vm.OpenSpeedtestCommand.Execute(null);
            Assert.Equal(new Uri("https://www.speedtest.net/"), opened[^1]);
        }
        finally
        {
            LocalizationService.Current.Apply(previousLanguage);
        }
    });

    [Fact]
    public void Connection_summary_keeps_one_primary_address_and_groups_unique_dns_addresses()
    {
        using var fixture = new VmFixture();
        var adapter = new AdapterInfo
        {
            Id = "multi", Name = "Wi-Fi", Kind = NetworkAdapterKind.Wireless,
            OperationalStatus = System.Net.NetworkInformation.OperationalStatus.Up,
            Ipv4Addresses = [new(IPAddress.Parse("192.0.2.5"), 24), new(IPAddress.Parse("192.0.2.6"), 24)],
            Ipv6Addresses = [new(IPAddress.Parse("fe80::1%7"), 64), new(IPAddress.Parse("2001:db8::12"), 64)],
            Gateways = [IPAddress.Parse("fe80::ffff%7"), IPAddress.Parse("192.0.2.1")],
            DnsServerAddresses = [IPAddress.Parse("192.0.2.53"), IPAddress.Parse("192.0.2.53"),
                IPAddress.Parse("2001:db8::53"), IPAddress.Parse("2001:db8::54"), IPAddress.Parse("fec0:0:0:ffff::1")],
        };
        fixture.AdapterProvider.Items = [adapter];
        var vm = fixture.ViewModel;
        vm.ReloadAdaptersCommand.Execute(null);

        Assert.Equal("192.0.2.5", vm.AdapterPrimaryIpv4Text);
        Assert.Equal("192.0.2.1", vm.AdapterPrimaryGatewayText);
        Assert.Equal("192.0.2.53", vm.AdapterDnsIpv4Text);
        Assert.Equal("2001:db8::53, 2001:db8::54", vm.AdapterDnsIpv6Text);
        Assert.Contains("2001:db8::12/64", vm.AdapterIpv6Text);
        Assert.Contains("fe80::1%7/64", vm.AdapterIpv6Text);
        Assert.Equal(5, vm.SelectedAdapter!.Adapter.DnsServerAddresses.Count);
    }

    [Fact]
    public void External_measurement_links_allow_only_the_four_authorized_https_urls()
    {
        Assert.True(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://speed.cloudflare.com/")));
        Assert.True(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://librespeed.org/")));
        Assert.True(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://fast.com/")));
        Assert.True(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://www.speedtest.net/")));
        Assert.True(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://www.speedtest.net/pt")));
        Assert.False(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("http://fast.com/")));
        Assert.False(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://fast.com/?x=1")));
        Assert.False(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://fast.com/#x")));
        Assert.False(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://user@fast.com/")));
        Assert.False(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://fast.com:8443/")));
        Assert.False(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://speed.cloudflare.com/__down")));
        Assert.False(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://librespeed.org/backend-servers/servers.php")));
        Assert.False(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://www.speedtest.net/en")));
        Assert.False(NetworkDiagnosticViewModel.IsAllowedExternalUri(new Uri("https://example.com/")));
        Assert.False(NetworkDiagnosticViewModel.IsAllowedExternalUri(null));
    }

    [Theory]
    [InlineData("pt-BR", "https://www.speedtest.net/pt")]
    [InlineData("en-US", "https://www.speedtest.net/")]
    [InlineData("es-ES", "https://www.speedtest.net/")]
    public void Speedtest_link_uses_the_official_localized_path_only_for_portuguese(string culture, string expected)
    {
        Assert.Equal(new Uri(expected), NetworkDiagnosticViewModel.SpeedtestUri(CultureInfo.GetCultureInfo(culture)));
    }

    [Fact]
    public Task View_model_shows_adapter_details_runs_connectivity_and_builds_findings() => WpfTestThread.Run(async () =>
    {
        var previousLanguage = LocalizationService.Current.CultureName;
        LocalizationService.Current.Apply(LocalizationService.Portuguese);
        try
        {
            using var fixture = new VmFixture();
            var vm = fixture.ViewModel;
            vm.SelectedAdapter = vm.Adapters.Single(choice => choice.Adapter.Id == "wifi");
            Assert.True(vm.HasSelectedAdapter);
            Assert.True(vm.HasWifiDetails);
            Assert.Equal("Fixture Corp", vm.AdapterManufacturerText);
            Assert.Equal(LocalizationService.Current["Network.Diagnostics.Adapter.DhcpStatic"], vm.AdapterDhcpText);
            Assert.Contains("Gbps", vm.AdapterReceiveSpeedText);
            Assert.Contains("Mbps", vm.AdapterTransmitSpeedText);
            Assert.Equal("80 %", vm.AdapterWifiSignalText);
            Assert.Equal("5180 MHz", vm.AdapterWifiFrequencyText);
            Assert.Equal("36", vm.AdapterWifiChannelText);
            Assert.Equal("802.11ac", vm.AdapterWifiStandardText);
            Assert.False(string.IsNullOrWhiteSpace(vm.AdapterErrorsText));

            vm.SelectedAdapter = vm.Adapters.Single(choice => choice.Adapter.Id == "eth");
            fixture.Ping.Handler = (_, _, _) => Task.FromResult(new PingProbeResult(false, null));
            fixture.Tcp.Handler = (address, port, _, _) => Task.FromResult(
                address.Equals(IPAddress.Parse("1.1.1.1")) && port == 443
                    ? ServicePortState.Open
                    : ServicePortState.NoResponse);
            fixture.Https.Handler = (_, _) => Task.FromResult(new ExternalHttpsProbeResult(true, 9, null));
            fixture.Dns.Handler = (_, _) => Task.FromResult(new DnsResolutionProbeResult(true,
                [IPAddress.Parse("203.0.113.10")], 3, null));

            await vm.StartConnectivityCommand.ExecuteAsync(null);

            Assert.False(vm.IsRunning);
            Assert.True(vm.HasConnectivityResult);
            Assert.Equal(7, vm.ConnectivityChecks.Count);
            Assert.Equal(LocalizationService.Current["Network.Diagnostics.Status.Completed"], vm.ConnectivityStatusText);
            // Unanswered ICMP is a warning, not a confirmed failure, and the tallies cover every check.
            Assert.NotEqual("Success", vm.SummaryTone);
            Assert.Equal(7, vm.PassedCount + vm.AttentionCount + vm.FailedCount + vm.NotEvaluatedCount);
            Assert.Equal(vm.FailedCount > 0 ? "Danger" : "Warning", vm.SummaryTone);
            Assert.True(vm.HasFindings);
            await vm.ShutdownAsync();
        }
        finally
        {
            LocalizationService.Current.Apply(previousLanguage);
        }
    });

    [Fact]
    public async Task View_model_shutdown_cancels_active_operation_safely()
    {
        using var fixture = new VmFixture();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Ping.Handler = async (address, _, token) =>
        {
            if (address.Equals(IPAddress.Parse("1.1.1.1")))
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            return new PingProbeResult(false, null);
        };
        var task = fixture.ViewModel.StartConnectivityCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.ViewModel.ShutdownAsync();
        await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(fixture.ViewModel.IsRunning);
        Assert.StartsWith(LocalizationService.Current["Network.Diagnostics.Status.Cancelled"],
            fixture.ViewModel.ConnectivityStatusText);
        // A cancelled run never reads as healthy or as a confirmed problem.
        Assert.Equal(LocalizationService.Current["Network.Diagnostics.Summary.Incomplete"], fixture.ViewModel.SummaryTitle);
        Assert.Equal("Warning", fixture.ViewModel.SummaryTone);
    }

    private static void AssertIoError(Action action)
    {
        var error = Record.Exception(action);
        Assert.True(error is IOException or UnauthorizedAccessException, error?.GetType().FullName);
    }

    private sealed class VmFixture : IDisposable
    {
        private readonly DirectoryInfo _tempDir = Directory.CreateTempSubdirectory("wincore-diagnostics-vm-");

        public VmFixture()
        {
            AdapterProvider = new FakeAdapterProvider
            {
                Items =
                [
                    NetworkTestData.Adapter(id: "eth", name: "Ethernet", ipv4: "192.168.1.10",
                        gateway: "192.168.1.1", interfaceIndex: 7),
                    NetworkTestData.Adapter(id: "wifi", name: "Wi-Fi", kind: NetworkAdapterKind.Wireless,
                        ipv4: "192.168.2.10", gateway: "192.168.2.1", interfaceIndex: 8),
                ],
            };
            DetailProvider = new FakeAdapterDetailProvider
            {
                Handler = adapter => adapter.Id == "wifi"
                    ? new AdapterDetailInfo
                    {
                        Adapter = adapter,
                        Manufacturer = "Fixture Corp",
                        DhcpEnabled = false,
                        ReceiveLinkSpeedBps = 1_000_000_000,
                        TransmitLinkSpeedBps = 100_000_000,
                        IncomingErrors = 1,
                        OutgoingErrors = 2,
                        IncomingDiscards = 3,
                        OutgoingDiscards = 4,
                        Wifi = new WifiInfo(80, 5180, 36, WifiStandard.Dot11Ac),
                    }
                    : new AdapterDetailInfo
                    {
                        Adapter = adapter,
                        ReceiveLinkSpeedBps = 100_000_000,
                        TransmitLinkSpeedBps = 100_000_000,
                    },
            };
            var adapters = new NetworkAdapterCatalogService(AdapterProvider);
            Clock = new FakeDiagnosticClock();
            Watcher = new FakeNetworkChangeWatcher();
            Sockets = new NetworkSocketGate(8);
            Gate = new NetworkOperationGate();
            Ping = new FakePingProbe();
            Tcp = new FakeTcpProbe();
            Https = new FakeExternalHttpsProbe
            {
                Handler = (_, _) => Task.FromResult(new ExternalHttpsProbeResult(true, 4, null)),
            };
            Dns = new FakeDnsResolutionProbe
            {
                Handler = (_, _) => Task.FromResult(new DnsResolutionProbeResult(true,
                    [IPAddress.Parse("203.0.113.10")], 3, null)),
            };
            TracerouteProbe = new FakeTracerouteProbe();
            TracerouteResolver = new FakeTracerouteResolver();
            HistoryStore = new NetworkDiagnosticHistoryStore(Path.Combine(_tempDir.FullName, "diagnostics.json"));
            var connectivity = new ConnectivityDiagnosticEngine(Gate, Ping, Tcp, Https, Dns, Watcher, Sockets, Clock);
            var monitor = new StabilityMonitorEngine(Gate, Ping, Watcher, Sockets, Clock);
            var traceroute = new TracerouteEngine(Gate, TracerouteProbe, TracerouteResolver, Clock);
            ViewModel = new NetworkDiagnosticViewModel(adapters, DetailProvider, connectivity, monitor,
                traceroute, HistoryStore);
        }

        public FakeAdapterProvider AdapterProvider { get; }
        public FakeAdapterDetailProvider DetailProvider { get; }
        public FakeDiagnosticClock Clock { get; }
        public FakeNetworkChangeWatcher Watcher { get; }
        public NetworkSocketGate Sockets { get; }
        public NetworkOperationGate Gate { get; }
        public FakePingProbe Ping { get; }
        public FakeTcpProbe Tcp { get; }
        public FakeExternalHttpsProbe Https { get; }
        public FakeDnsResolutionProbe Dns { get; }
        public FakeTracerouteProbe TracerouteProbe { get; }
        public FakeTracerouteResolver TracerouteResolver { get; }
        public NetworkDiagnosticHistoryStore HistoryStore { get; }
        public NetworkDiagnosticViewModel ViewModel { get; }

        public void Dispose()
        {
            try
            {
                if (_tempDir.Exists) _tempDir.Delete(recursive: true);
            }
            catch (IOException) { }
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
