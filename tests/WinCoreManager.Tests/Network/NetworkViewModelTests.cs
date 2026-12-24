using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public partial class NetworkViewModelTests
{
    private sealed class Fixture
    {
        public required NetworkScannerViewModel Vm { get; init; }
        public required FakeAdapterProvider Providers { get; init; }
        public required FakeNeighborProvider Neighbors { get; init; }
        public required FakePingProbe Ping { get; init; }
        public required FakeTcpProbe Tcp { get; init; }
        public required FakeHostnameResolver Hostnames { get; init; }
        public required NetworkOperationGate Gate { get; init; }
        public required NetworkHistoryStore History { get; init; }
        public required FakeNetworkChangeWatcher Watcher { get; init; }
    }

    private static Fixture CreateFixture(IReadOnlyList<AdapterInfo>? adapters = null, NetworkHistoryStore? history = null)
    {
        var providers = new FakeAdapterProvider { Items = (adapters ?? [NetworkTestData.Adapter()]).ToList() };
        var neighbors = new FakeNeighborProvider();
        var ping = new FakePingProbe();
        var tcp = new FakeTcpProbe();
        var hostnames = new FakeHostnameResolver();
        var watcher = new FakeNetworkChangeWatcher();
        var gate = new NetworkOperationGate();
        var store = history ?? NetworkTestData.Store();
        var discovery = NetworkTestData.Discovery(neighbors, ping, tcp, hostnames, gate: new NetworkSocketGate(), watcher: watcher);
        var vm = new NetworkScannerViewModel(new NetworkAdapterCatalogService(providers), discovery, neighbors, gate, store);
        return new Fixture
        {
            Vm = vm,
            Providers = providers,
            Neighbors = neighbors,
            Ping = ping,
            Tcp = tcp,
            Hostnames = hostnames,
            Gate = gate,
            History = store,
            Watcher = watcher,
        };
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not reached in time.");
            await Task.Delay(15);
        }
    }

    [Fact]
    public void Constructor_loads_adapters_selects_default_and_never_starts_scan()
    {
        var fixture = CreateFixture();

        Assert.Equal(0, fixture.Ping.Calls);
        Assert.Equal(0, fixture.Watcher.Starts);
        Assert.NotNull(fixture.Vm.SelectedAdapter);
        Assert.Equal("Ethernet", fixture.Vm.SelectedAdapter!.Adapter.Name);
        Assert.Equal("192.168.1.1-192.168.1.254", fixture.Vm.RangeText);
        Assert.Equal(LocalizationService.Current["Network.Outcome.Idle"], fixture.Vm.StatusText);
        Assert.False(fixture.Vm.IsScanning);
        Assert.True(fixture.Vm.CanStartScan);
        Assert.True(fixture.Vm.ShowEmpty);
        Assert.Equal("192.168.1.10/24", fixture.Vm.AdapterIpv4Text);
        Assert.Equal("192.168.1.1", fixture.Vm.AdapterGatewayText);
        Assert.Equal(LocalizationService.Current["Network.Adapter.NoIpv6"], fixture.Vm.AdapterIpv6Text);
    }

    [Fact]
    public async Task Range_validation_blocks_out_of_subnet_and_updates_effective_range()
    {
        var fixture = CreateFixture();

        fixture.Vm.RangeText = "192.168.2.1-192.168.2.5";

        Assert.True(fixture.Vm.RangeInfoIsError);
        Assert.Equal(LocalizationService.Current["Network.Error.OutsideSubnet"], fixture.Vm.RangeInfoText);
        Assert.False(fixture.Vm.CanStartScan);
        await fixture.Vm.StartScanCommand.ExecuteAsync(null);
        Assert.Equal(0, fixture.Ping.Calls);

        fixture.Vm.RangeText = "192.168.1.10-192.168.1.20";

        Assert.False(fixture.Vm.RangeInfoIsError);
        Assert.True(fixture.Vm.CanStartScan);
        Assert.Contains("11", fixture.Vm.RangeInfoText);
    }

    [Fact]
    public void Adapter_details_show_vpn_and_disconnected_restrictions()
    {
        var fixture = CreateFixture(
        [
            NetworkTestData.Adapter("vpn", "VPN", NetworkAdapterKind.Vpn, ipv4: "10.0.0.5"),
            NetworkTestData.Adapter("down", "Ethernet", status: OperationalStatus.Down, ipv4: "192.168.0.5"),
        ]);

        Assert.Null(fixture.Vm.SelectedAdapter);
        Assert.False(fixture.Vm.HasSelectedAdapter);
        fixture.Vm.SelectedAdapter = fixture.Vm.Adapters.First(choice => choice.Adapter.Id == "vpn");
        Assert.Equal(LocalizationService.Current["Network.Adapter.VpnNotice"], fixture.Vm.AdapterNoticeText);
        Assert.True(fixture.Vm.HasAdapterNotice);
        fixture.Vm.SelectedAdapter = fixture.Vm.Adapters.First(choice => choice.Adapter.Id == "down");
        Assert.Equal(LocalizationService.Current["Network.Adapter.DownNotice"], fixture.Vm.AdapterNoticeText);
        Assert.False(fixture.Vm.CanStartScan);
    }

    [Fact]
    public async Task Scan_updates_progress_counters_rows_and_saves_history()
    {
        var fixture = CreateFixture();
        fixture.Vm.RangeText = "192.168.1.1-192.168.1.254";
        fixture.Ping.Handler = (address, _, _) => Task.FromResult(address.ToString() switch
        {
            "192.168.1.1" => new PingProbeResult(true, 4),
            "192.168.1.4" => new PingProbeResult(true, 9),
            _ => new PingProbeResult(false, null),
        });
        fixture.Neighbors.Table =
        [
            NetworkTestData.Neighbor(IPAddress.Parse("192.168.1.2"), 7, NeighborState.Stale, "00:11:22:33:44:66"),
        ];
        fixture.Hostnames.Handler = (address, _) => Task.FromResult<string?>(
            address.ToString() == "192.168.1.1" ? "gateway.local" : null);

        await fixture.Vm.StartScanCommand.ExecuteAsync(null);

        Assert.False(fixture.Vm.IsScanning);
        Assert.Equal(ScanOutcome.Completed, fixture.Vm.LastOutcome);
        Assert.Equal(LocalizationService.Current["Network.Outcome.Completed"], fixture.Vm.StatusText);
        Assert.Equal(100d, fixture.Vm.Progress, 3);
        Assert.Equal(LocalizationService.Current.Format("Network.Progress.Count", 254, 254), fixture.Vm.ProgressCountText);
        Assert.False(fixture.Vm.ShowEta);
        Assert.Equal(string.Empty, fixture.Vm.EtaText);
        Assert.Equal(254, fixture.Vm.EvaluatedCount);
        Assert.Equal(3, fixture.Vm.DetectedCount); // Includes this machine.
        Assert.Equal(1, fixture.Vm.InconclusiveCount);
        Assert.Equal(250, fixture.Vm.NoResponseCount);
        Assert.Equal(4, fixture.Vm.Rows.Count);
        Assert.DoesNotContain(fixture.Vm.Rows, row => row.State == DiscoveryState.NoResponse);
        fixture.Vm.FilterIndex = (int)NetworkFilter.NoResponse;
        Assert.Equal(250, fixture.Vm.Rows.Count);
        fixture.Vm.FilterIndex = (int)NetworkFilter.Relevant;
        Assert.False(fixture.Vm.ShowEmpty);

        var gateway = fixture.Vm.Rows.Single(row => row.IpText == "192.168.1.1");
        Assert.True(gateway.IsGateway);
        Assert.Contains(LocalizationService.Current["Network.Tag.Gateway"], gateway.TagsText);
        Assert.Equal("gateway.local", gateway.HostnameText);
        var stale = fixture.Vm.Rows.Single(row => row.IpText == "192.168.1.2");
        Assert.Equal(DiscoveryState.Inconclusive, stale.State);
        Assert.Equal("00:11:22:33:44:66", stale.MacText);
        Assert.Equal("—", stale.LatencyText);

        var runs = fixture.History.Load();
        var saved = Assert.Single(runs);
        Assert.Equal("adapter-1", saved.AdapterId);
        Assert.Equal("192.168.1.1-192.168.1.254", saved.RangeText);
        Assert.Equal(254, saved.TotalEvaluated);
        Assert.Equal(3, saved.DetectedCount);
        Assert.Equal(1, saved.InconclusiveCount);
        Assert.Equal(250, saved.NoResponseCount);
        Assert.Equal(4, saved.Devices.Count);
    }

    [Fact]
    public async Task Second_equivalent_scan_compares_new_not_observed_and_supports_filters_search_sort()
    {
        var fixture = CreateFixture();
        fixture.Vm.RangeText = "192.168.1.1-192.168.1.4";
        fixture.Ping.Handler = (address, _, _) => Task.FromResult(address.ToString() switch
        {
            "192.168.1.1" or "192.168.1.4" => new PingProbeResult(true, 3),
            _ => new PingProbeResult(false, null),
        });
        fixture.Neighbors.Table =
        [
            NetworkTestData.Neighbor(IPAddress.Parse("192.168.1.2"), 7, NeighborState.Stale, "00:11:22:33:44:66"),
        ];
        await fixture.Vm.StartScanCommand.ExecuteAsync(null);

        fixture.Neighbors.Table = [];
        fixture.Ping.Handler = (address, _, _) => Task.FromResult(address.ToString() switch
        {
            "192.168.1.1" or "192.168.1.2" or "192.168.1.3" => new PingProbeResult(true, address.ToString() == "192.168.1.3" ? 20 : 5),
            _ => new PingProbeResult(false, null),
        });
        await fixture.Vm.StartScanCommand.ExecuteAsync(null);

        Assert.Equal(ScanOutcome.Completed, fixture.Vm.LastOutcome);
        Assert.True(fixture.Vm.HasComparison);
        Assert.Equal(1, fixture.Vm.NewCount);
        Assert.Equal(1, fixture.Vm.NotObservedCount);
        Assert.Equal(0, fixture.Vm.IpChangedCount);
        Assert.Equal(LocalizationService.Current["Network.Compare.Note"], fixture.Vm.ComparisonNote);
        Assert.True(fixture.Vm.Rows.Single(row => row.IpText == "192.168.1.3").IsNew);
        Assert.Contains(LocalizationService.Current["Network.Tag.New"], fixture.Vm.Rows.Single(row => row.IpText == "192.168.1.3").TagsText);
        Assert.DoesNotContain(fixture.Vm.Rows, row => row.IpText == "192.168.1.4");
        Assert.Equal(2, fixture.History.Load().Count);

        fixture.Vm.FilterIndex = (int)NetworkFilter.New;
        Assert.Single(fixture.Vm.Rows);
        Assert.Equal("192.168.1.3", fixture.Vm.Rows[0].IpText);

        fixture.Vm.FilterIndex = (int)NetworkFilter.Detected;
        Assert.Equal(3, fixture.Vm.Rows.Count);
        fixture.Vm.FilterIndex = (int)NetworkFilter.Inconclusive;
        Assert.Empty(fixture.Vm.Rows);
        fixture.Vm.FilterIndex = (int)NetworkFilter.NoResponse;
        Assert.Single(fixture.Vm.Rows);
        Assert.Equal("192.168.1.4", fixture.Vm.Rows[0].IpText);
        Assert.False(fixture.Vm.Rows[0].IsNew);
        fixture.Vm.FilterIndex = (int)NetworkFilter.All;

        fixture.Vm.SearchQuery = "192.168.1.3";
        Assert.Single(fixture.Vm.Rows);
        fixture.Vm.SearchQuery = "no-such-device";
        Assert.Empty(fixture.Vm.Rows);
        fixture.Vm.SearchQuery = string.Empty;

        fixture.Vm.SortBy("Ip");
        Assert.False(fixture.Vm.SortAscending);
        Assert.Equal("192.168.1.4", fixture.Vm.Rows[0].IpText);
        fixture.Vm.SortBy("Latency");
        Assert.True(fixture.Vm.SortAscending);
        Assert.Equal(5d, fixture.Vm.Rows[0].Result.LatencyMs);

        fixture.Vm.FilterIndex = (int)NetworkFilter.New;
        Assert.Single(fixture.Vm.Rows);
    }

    [Fact]
    public async Task Cancel_preserves_partial_results_and_releases_operation_gate()
    {
        var fixture = CreateFixture();
        fixture.Vm.RangeText = "192.168.1.1-192.168.1.4";
        fixture.Ping.Handler = async (address, _, token) =>
        {
            if (address.ToString() == "192.168.1.1") return new PingProbeResult(true, 1);
            await Task.Delay(Timeout.Infinite, token);
            return new PingProbeResult(false, null);
        };
        var run = fixture.Vm.StartScanCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => fixture.Vm.Rows.Count >= 1);
        fixture.Vm.CancelCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ScanOutcome.Cancelled, fixture.Vm.LastOutcome);
        Assert.Equal(LocalizationService.Current["Network.Outcome.Cancelled"], fixture.Vm.StatusText);
        Assert.False(fixture.Vm.IsScanning);
        Assert.InRange(fixture.Vm.Rows.Count, 1, 3);
        Assert.True(fixture.Vm.EvaluatedCount >= 1);
        Assert.False(fixture.Vm.ShowEta);
        var lease = fixture.Gate.TryAcquire("probe");
        Assert.NotNull(lease);
        lease!.Dispose();
    }

    [Fact]
    public async Task Busy_gate_rejects_scan_and_releases_after_failure()
    {
        var fixture = CreateFixture();
        fixture.Vm.RangeText = "192.168.1.1-192.168.1.2";
        fixture.Ping.Handler = (_, _, _) => Task.FromResult(new PingProbeResult(true, 2));
        using (var held = fixture.Gate.TryAcquire("other"))
        {
            Assert.NotNull(held);
            await fixture.Vm.StartScanCommand.ExecuteAsync(null);
            Assert.Equal(LocalizationService.Current["Network.Error.Busy"], fixture.Vm.StatusText);
            Assert.Equal(0, fixture.Ping.Calls);
            Assert.False(fixture.Vm.IsScanning);
        }

        await fixture.Vm.StartScanCommand.ExecuteAsync(null);
        Assert.Equal(ScanOutcome.Completed, fixture.Vm.LastOutcome);

        var failing = CreateFixture();
        failing.Vm.RangeText = "192.168.1.1";
        failing.Ping.Handler = (_, _, _) => throw new InvalidOperationException("failure");
        await failing.Vm.StartScanCommand.ExecuteAsync(null);
        Assert.Equal(ScanOutcome.Failed, failing.Vm.LastOutcome);
        var lease = failing.Gate.TryAcquire("probe");
        Assert.NotNull(lease);
        lease!.Dispose();
    }

    [Fact]
    public async Task Scope_change_before_scan_revalidates_adapter_and_does_not_scan()
    {
        var fixture = CreateFixture();
        fixture.Providers.Items = [NetworkTestData.Adapter(ipv4: "192.168.1.99")];

        await fixture.Vm.StartScanCommand.ExecuteAsync(null);

        Assert.Equal(0, fixture.Ping.Calls);
        Assert.Equal(LocalizationService.Current["Network.Error.NetworkChanged"], fixture.Vm.StatusText);
        Assert.False(fixture.Vm.IsScanning);
        Assert.Contains("192.168.1.99/24", fixture.Vm.AdapterIpv4Text);
    }

    [Fact]
    public async Task Network_change_during_scan_marks_interrupted_and_keeps_partial_rows()
    {
        var fixture = CreateFixture();
        fixture.Vm.RangeText = "192.168.1.1-192.168.1.3";
        fixture.Ping.Handler = async (address, _, token) =>
        {
            if (address.ToString() == "192.168.1.1") return new PingProbeResult(true, 1);
            await Task.Delay(Timeout.Infinite, token);
            return new PingProbeResult(false, null);
        };
        var run = fixture.Vm.StartScanCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => fixture.Vm.Rows.Count >= 1);
        fixture.Watcher.Raise();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ScanOutcome.NetworkChanged, fixture.Vm.LastOutcome);
        Assert.Equal(LocalizationService.Current["Network.Outcome.NetworkChanged"], fixture.Vm.StatusText);
        Assert.Single(fixture.Vm.Rows);
        Assert.False(fixture.Watcher.Started);
    }

    [Fact]
    public async Task Copy_export_and_web_actions_follow_safety_and_feedback_rules()
    {
        var temp = Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var empty = CreateFixture();
            empty.Vm.PickSavePath = (_, _) => throw new InvalidOperationException("Should not ask for a path.");
            await empty.Vm.ExportCsvCommand.ExecuteAsync(null);
            Assert.Equal(LocalizationService.Current["Network.Export.Empty"], empty.Vm.StatusText);

            var fixture = CreateFixture();
            fixture.Vm.RangeText = "192.168.1.1";
            fixture.Vm.CheckCommonPorts = true;
            fixture.Ping.Handler = (_, _, _) => Task.FromResult(new PingProbeResult(true, 4));
            fixture.Tcp.Handler = (_, port, _, _) => Task.FromResult(port == 443 ? ServicePortState.Open : ServicePortState.NoResponse);
            await fixture.Vm.StartScanCommand.ExecuteAsync(null);
            var row = Assert.Single(fixture.Vm.Rows);
            Assert.True(row.CanOpenWeb);

            var copied = new List<string>();
            fixture.Vm.CopyText = text => { copied.Add(text); return true; };
            fixture.Vm.CopyIpCommand.Execute(row);
            fixture.Vm.CopyHostnameCommand.Execute(row);
            fixture.Vm.CopyMacCommand.Execute(row);
            Assert.Equal(["192.168.1.1"], copied);
            Assert.Equal(LocalizationService.Current["Network.Copied"], fixture.Vm.StatusText);
            fixture.Vm.CopyText = _ => false;
            fixture.Vm.CopyIpCommand.Execute(row);
            Assert.Equal(LocalizationService.Current["Network.CopyFailed"], fixture.Vm.StatusText);

            var confirmations = new List<string>();
            var launchResults = new Queue<bool>([true, false]);
            Uri? launched = null;
            var confirmCalls = 0;
            fixture.Vm.Confirm = (_, message) => { confirmations.Add(message); confirmCalls++; return true; };
            fixture.Vm.LaunchUri = uri => { launched = uri; return launchResults.Dequeue(); };
            fixture.Vm.OpenWeb(row);
            Assert.Equal("https://192.168.1.1/", launched!.AbsoluteUri);
            Assert.Equal(LocalizationService.Current["Network.Web.Opened"], fixture.Vm.StatusText);
            fixture.Vm.OpenWeb(row);
            Assert.Equal(LocalizationService.Current["Network.Web.OpenFailed"], fixture.Vm.StatusText);
            fixture.Vm.Confirm = (_, _) => { confirmCalls++; return false; };
            var beforeConfirm = confirmCalls;
            launched = null;
            fixture.Vm.OpenWeb(row);
            Assert.Equal(beforeConfirm + 1, confirmCalls);
            Assert.Null(launched);

            var plain = new NetworkHostRow(new HostResult { Address = IPAddress.Parse("192.168.1.99") });
            fixture.Vm.Confirm = (_, _) => throw new InvalidOperationException("No web service.");
            fixture.Vm.OpenWeb(plain);
            Assert.Equal(LocalizationService.Current["Network.Web.OpenFailed"], fixture.Vm.StatusText);

            var csvPath = Path.Combine(temp, "report.csv");
            fixture.Vm.PickSavePath = (_, _) => csvPath;
            await fixture.Vm.ExportCsvCommand.ExecuteAsync(null);
            Assert.True(File.Exists(csvPath));
            var csvBytes = File.ReadAllBytes(csvPath);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, csvBytes.Take(3).ToArray());
            Assert.Contains("192.168.1.1", File.ReadAllText(csvPath));
            Assert.Equal(LocalizationService.Current.Format("Network.Export.Saved", csvPath), fixture.Vm.StatusText);

            var txtPath = Path.Combine(temp, "report.txt");
            fixture.Vm.PickSavePath = (_, _) => txtPath;
            await fixture.Vm.ExportTxtCommand.ExecuteAsync(null);
            Assert.True(File.Exists(txtPath));
            var txt = File.ReadAllText(txtPath, Encoding.UTF8);
            Assert.Equal((byte)0xEF, File.ReadAllBytes(txtPath)[0]);
            Assert.Contains(LocalizationService.Current["Network.Export.ReportTitle"], txt);

            fixture.Vm.PickSavePath = (_, _) => Path.Combine(temp, "missing", "report.csv");
            await fixture.Vm.ExportCsvCommand.ExecuteAsync(null);
            Assert.Equal(LocalizationService.Current["Network.Export.Failed"], fixture.Vm.StatusText);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public Task Localization_switch_updates_adapter_status_and_range_text() => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        var previous = loc.CultureName;
        try
        {
            var fixture = CreateFixture();
            loc.Apply(LocalizationService.English);
            Assert.Equal("Up", fixture.Vm.AdapterStatusText);
            Assert.Equal("Ready to start.", fixture.Vm.StatusText);
            Assert.Equal("Ethernet", fixture.Vm.AdapterTypeText);
            Assert.Contains("Effective range:", fixture.Vm.RangeInfoText);
            loc.Apply(LocalizationService.Spanish);
            Assert.Equal("Activo", fixture.Vm.AdapterStatusText);
            Assert.Equal("Listo para iniciar.", fixture.Vm.StatusText);
        }
        finally
        {
            loc.Apply(previous);
        }
        return Task.CompletedTask;
    });
}
