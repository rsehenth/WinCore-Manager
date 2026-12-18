using System.Net;
using System.Net.NetworkInformation;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public partial class NetworkDiscoveryTests
{
    private static readonly OuiVendorDatabase Oui = OuiVendorDatabase.Parse(
    [
        "00:11:22\tFixture Vendor",
        "00:11:22:3\tMA-M Fixture",
        "00:11:22:33:4\tMA-S Fixture",
    ]);

    [Fact]
    public async Task Discovery_classifies_detected_inconclusive_no_response_self_and_gateway()
    {
        var adapter = NetworkTestData.Adapter(ipv4: "192.168.1.10", prefix: 24, gateway: "192.168.1.1", interfaceIndex: 7);
        var plan = NetworkTestData.Plan(adapter, "192.168.1.1", "192.168.1.2", "192.168.1.3", "192.168.1.4", "192.168.1.10");
        var neighbors = new FakeNeighborProvider
        {
            Table =
            [
                NetworkTestData.Neighbor(IPAddress.Parse("192.168.1.2"), 7, NeighborState.Stale, "00:11:22:33:44:66"),
            ],
            Resolver = (address, _) => address.ToString() switch
            {
                "192.168.1.4" => new(true, NeighborState.Reachable, "00:11:22:33:44:77", false),
                "192.168.1.2" => new(false, NeighborState.Stale, null, false),
                _ => new(false, NeighborState.Unreachable, null, false),
            },
        };
        var ping = new FakePingProbe
        {
            Handler = (address, _, _) => Task.FromResult(address.ToString() == "192.168.1.1"
                ? new PingProbeResult(true, 5.2)
                : new PingProbeResult(false, null)),
        };
        var hostnames = new FakeHostnameResolver
        {
            Handler = (address, _) => Task.FromResult<string?>(address.ToString() switch
            {
                "192.168.1.1" => "gateway.local",
                "192.168.1.4" => "printer.local",
                _ => null,
            }),
        };
        var service = NetworkTestData.Discovery(neighbors, ping, hostnames: hostnames, oui: Oui);

        var result = await service.ScanAsync(plan, new NetworkScanOptions(), null, CancellationToken.None);

        Assert.Equal(ScanOutcome.Completed, result.Outcome);
        var byIp = result.Hosts.ToDictionary(host => host.AddressText);

        var gateway = byIp["192.168.1.1"];
        Assert.Equal(DiscoveryState.Detected, gateway.State);
        Assert.Equal(DiscoveryMethod.Icmp, gateway.Method);
        Assert.Equal(5.2, gateway.LatencyMs);
        Assert.True(gateway.IsGateway);
        Assert.Equal("gateway.local", gateway.Hostname);
        Assert.Equal(DiscoveryEvidenceFreshness.CurrentOperation, gateway.EvidenceFreshness);

        var stale = byIp["192.168.1.2"];
        Assert.Equal(DiscoveryState.Inconclusive, stale.State);
        Assert.Equal(DiscoveryMethod.NeighborTable, stale.Method);
        Assert.Null(stale.LatencyMs);
        Assert.Equal("00:11:22:33:44:66", stale.MacAddress);
        Assert.Equal("MA-S Fixture", stale.Vendor);
        Assert.Equal(DiscoveryEvidenceFreshness.Cached, stale.EvidenceFreshness);
        Assert.DoesNotContain(IPAddress.Parse("192.168.1.2"), hostnames.Addresses);

        var missing = byIp["192.168.1.3"];
        Assert.Equal(DiscoveryState.NoResponse, missing.State);
        Assert.Equal(DiscoveryMethod.None, missing.Method);
        Assert.Null(missing.LatencyMs);
        Assert.DoesNotContain(IPAddress.Parse("192.168.1.3"), hostnames.Addresses);

        var arpDetected = byIp["192.168.1.4"];
        Assert.Equal(DiscoveryState.Detected, arpDetected.State);
        Assert.Equal(DiscoveryMethod.Arp, arpDetected.Method);
        Assert.Null(arpDetected.LatencyMs);
        Assert.Equal("00:11:22:33:44:77", arpDetected.MacAddress);
        Assert.Equal("printer.local", arpDetected.Hostname);
        Assert.Equal(DiscoveryEvidenceFreshness.CurrentOperation, arpDetected.EvidenceFreshness);

        var self = byIp["192.168.1.10"];
        Assert.Equal(DiscoveryState.Detected, self.State);
        Assert.Equal(DiscoveryMethod.Local, self.Method);
        Assert.True(self.IsSelf);
        Assert.Equal("00:11:22:AA:BB:CC", self.MacAddress);
        Assert.Equal("Fixture Vendor", self.Vendor);
    }

    [Fact]
    public async Task Stale_neighbor_table_entry_alone_never_becomes_detected()
    {
        var adapter = NetworkTestData.Adapter(interfaceIndex: 7);
        var plan = NetworkTestData.Plan(adapter, "192.168.1.50");
        var neighbors = new FakeNeighborProvider
        {
            Table = [NetworkTestData.Neighbor(IPAddress.Parse("192.168.1.50"), 7, NeighborState.Stale, "00:11:22:33:44:66")],
        };
        var service = NetworkTestData.Discovery(neighbors);

        var result = await service.ScanAsync(plan, new NetworkScanOptions(), null, CancellationToken.None);

        var host = Assert.Single(result.Hosts);
        Assert.Equal(DiscoveryState.Inconclusive, host.State);
        Assert.Equal(DiscoveryMethod.NeighborTable, host.Method);
        Assert.Equal(DiscoveryEvidenceFreshness.Cached, host.EvidenceFreshness);
    }

    [Fact]
    public async Task Common_tcp_ports_are_off_by_default_and_disabled_probe_is_not_called()
    {
        var adapter = NetworkTestData.Adapter();
        var plan = NetworkTestData.Plan(adapter, "192.168.1.50");
        var tcp = new FakeTcpProbe
        {
            Handler = (_, _, _, _) => Task.FromResult(ServicePortState.Open),
        };
        var service = NetworkTestData.Discovery(tcp: tcp);

        var result = await service.ScanAsync(plan, new NetworkScanOptions(), null, CancellationToken.None);

        Assert.Equal(0, tcp.Calls);
        Assert.Equal(DiscoveryState.NoResponse, Assert.Single(result.Hosts).State);
    }

    [Fact]
    public async Task Optional_tcp_probe_distinguishes_open_refused_and_no_response_and_marks_web_evidence()
    {
        var adapter = NetworkTestData.Adapter();
        var plan = NetworkTestData.Plan(adapter, "192.168.1.20", "192.168.1.21", "192.168.1.22", "192.168.1.23");
        var tcp = new FakeTcpProbe
        {
            Handler = (address, port, _, _) =>
            {
                var ip = address.ToString();
                var state = ip switch
                {
                    "192.168.1.20" => port switch
                    {
                        80 => ServicePortState.Open,
                        443 => ServicePortState.Refused,
                        _ => ServicePortState.NoResponse,
                    },
                    "192.168.1.21" => port == 443 ? ServicePortState.Open : ServicePortState.NoResponse,
                    "192.168.1.22" => port == 3389 ? ServicePortState.Refused : ServicePortState.NoResponse,
                    _ => ServicePortState.NoResponse,
                };
                return Task.FromResult(state);
            },
        };
        var service = NetworkTestData.Discovery(tcp: tcp);

        var result = await service.ScanAsync(plan, new NetworkScanOptions { CheckCommonPorts = true }, null, CancellationToken.None);

        var byIp = result.Hosts.ToDictionary(host => host.AddressText);
        var http = byIp["192.168.1.20"];
        Assert.Equal(DiscoveryState.Detected, http.State);
        Assert.Equal(DiscoveryMethod.Tcp, http.Method);
        Assert.Null(http.LatencyMs);
        Assert.Equal(80, http.WebPort);
        Assert.False(http.WebUsesHttps);
        Assert.Equal(ServicePortState.Open, http.Services.Single(service => service.Port == 80).State);
        Assert.Equal(ServicePortState.Refused, http.Services.Single(service => service.Port == 443).State);
        Assert.Equal(ServicePortState.NoResponse, http.Services.Single(service => service.Port == 22).State);

        var https = byIp["192.168.1.21"];
        Assert.Equal(DiscoveryState.Detected, https.State);
        Assert.Equal(443, https.WebPort);
        Assert.True(https.WebUsesHttps);

        var refusedOnly = byIp["192.168.1.22"];
        Assert.Equal(DiscoveryState.Detected, refusedOnly.State);
        Assert.Equal(DiscoveryMethod.Tcp, refusedOnly.Method);
        Assert.Null(refusedOnly.WebPort);

        Assert.Equal(DiscoveryState.NoResponse, byIp["192.168.1.23"].State);
        Assert.All(result.Hosts, host => Assert.Equal(5, host.Services.Count));
    }

    [Fact]
    public async Task Discovery_respects_worker_limit_and_global_socket_gate()
    {
        var adapter = NetworkTestData.Adapter();
        var targets = Enumerable.Range(1, 24).Select(index => $"192.168.1.{index}").ToArray();
        var plan = NetworkTestData.Plan(adapter, targets);
        var ping = new FakePingProbe
        {
            Handler = async (_, _, token) =>
            {
                await Task.Delay(15, token);
                return new PingProbeResult(false, null);
            },
        };
        var gate = new NetworkSocketGate(3);
        var service = NetworkTestData.Discovery(ping: ping, gate: gate);

        await service.ScanAsync(plan, new NetworkScanOptions { MaxWorkers = 8 }, null, CancellationToken.None);

        Assert.InRange(ping.MaxActive, 1, 3);
        Assert.Equal(0, gate.ActiveCount);
        Assert.Equal(64, new NetworkSocketGate().Limit);
        Assert.Equal(32, new NetworkScanOptions().EffectiveWorkers);
        Assert.Equal(32, new NetworkScanOptions { MaxWorkers = 500 }.EffectiveWorkers);
    }

    [Fact]
    public async Task Cancellation_returns_cancelled_with_partial_results_and_releases_socket_gate()
    {
        var adapter = NetworkTestData.Adapter();
        var plan = NetworkTestData.Plan(adapter, "192.168.1.1", "192.168.1.2", "192.168.1.3", "192.168.1.4");
        var gate = new NetworkSocketGate();
        using var cancellation = new CancellationTokenSource();
        var ping = new FakePingProbe
        {
            Handler = async (address, _, token) =>
            {
                if (address.ToString() == "192.168.1.1") return new PingProbeResult(true, 1);
                await Task.Delay(Timeout.Infinite, token);
                return new PingProbeResult(false, null);
            },
        };
        var service = NetworkTestData.Discovery(ping: ping, gate: gate);

        var result = await service.ScanAsync(plan, new NetworkScanOptions { MaxWorkers = 2 },
            update => { if (update.Completed >= 1) cancellation.Cancel(); }, cancellation.Token);

        Assert.Equal(ScanOutcome.Cancelled, result.Outcome);
        Assert.Equal(ScanAbortReason.UserCancelled, result.AbortReason);
        Assert.InRange(result.Completed, 1, 3);
        Assert.Equal(result.Completed, result.Hosts.Count);
        Assert.Equal(0, gate.ActiveCount);
    }

    [Fact]
    public async Task Global_duration_limit_marks_partial_failure_and_preserves_results()
    {
        var adapter = NetworkTestData.Adapter();
        var plan = NetworkTestData.Plan(adapter, "192.168.1.1", "192.168.1.2", "192.168.1.3");
        var ping = new FakePingProbe
        {
            Handler = async (address, _, token) =>
            {
                if (address.ToString() == "192.168.1.1") return new PingProbeResult(true, 2);
                await Task.Delay(Timeout.Infinite, token);
                return new PingProbeResult(false, null);
            },
        };
        var service = NetworkTestData.Discovery(ping: ping);

        var result = await service.ScanAsync(plan,
            new NetworkScanOptions { MaxWorkers = 1, MaxDuration = TimeSpan.FromMilliseconds(120) },
            null, CancellationToken.None);

        Assert.Equal(ScanOutcome.PartialFailure, result.Outcome);
        Assert.Equal(ScanAbortReason.TimeLimit, result.AbortReason);
        Assert.Single(result.Hosts);
        Assert.Equal("192.168.1.1", result.Hosts[0].AddressText);
    }

    [Fact]
    public async Task Network_change_interrupts_scan_and_preserves_partial_results()
    {
        var adapter = NetworkTestData.Adapter();
        var plan = NetworkTestData.Plan(adapter, "192.168.1.1", "192.168.1.2", "192.168.1.3");
        var watcher = new FakeNetworkChangeWatcher();
        var ping = new FakePingProbe
        {
            Handler = async (address, _, token) =>
            {
                if (address.ToString() == "192.168.1.1") return new PingProbeResult(true, 3);
                await Task.Delay(Timeout.Infinite, token);
                return new PingProbeResult(false, null);
            },
        };
        var service = NetworkTestData.Discovery(ping: ping, watcher: watcher);

        var result = await service.ScanAsync(plan, new NetworkScanOptions { MaxWorkers = 1 },
            update => { if (update.Completed >= 1) watcher.Raise(); }, CancellationToken.None);

        Assert.Equal(ScanOutcome.NetworkChanged, result.Outcome);
        Assert.Equal(ScanAbortReason.NetworkChanged, result.AbortReason);
        Assert.Single(result.Hosts);
        Assert.False(watcher.Started);
    }

    [Fact]
    public async Task Per_host_failure_is_partial_failure_and_all_failure_is_failed()
    {
        var adapter = NetworkTestData.Adapter();
        var plan = NetworkTestData.Plan(adapter, "192.168.1.1", "192.168.1.2");
        var ping = new FakePingProbe
        {
            Handler = (address, _, _) => address.ToString() == "192.168.1.1"
                ? Task.FromResult(new PingProbeResult(true, 1))
                : throw new InvalidOperationException("probe failed"),
        };
        var service = NetworkTestData.Discovery(ping: ping);

        var partial = await service.ScanAsync(plan, new NetworkScanOptions(), null, CancellationToken.None);
        Assert.Equal(ScanOutcome.PartialFailure, partial.Outcome);
        Assert.Equal(1, partial.FailedHostCount);
        Assert.True(partial.Hosts.Single(host => host.AddressText == "192.168.1.2").ProbeFailed);

        var allFailPing = new FakePingProbe
        {
            Handler = (_, _, _) => throw new InvalidOperationException("probe failed"),
        };
        var allFailed = await NetworkTestData.Discovery(ping: allFailPing)
            .ScanAsync(plan, new NetworkScanOptions(), null, CancellationToken.None);
        Assert.Equal(ScanOutcome.Failed, allFailed.Outcome);
        Assert.Equal(2, allFailed.FailedHostCount);
    }

    [Fact]
    public async Task Vpn_adapter_does_not_attempt_layer2_resolution()
    {
        var adapter = NetworkTestData.Adapter(kind: NetworkAdapterKind.Vpn, ipv4: "10.8.0.2", gateway: "10.8.0.1");
        var plan = NetworkTestData.Plan(adapter, "10.8.0.3");
        var neighbors = new FakeNeighborProvider
        {
            Table = [NetworkTestData.Neighbor(IPAddress.Parse("10.8.0.3"), 7, NeighborState.Stale, "00:11:22:33:44:66")],
        };
        var service = NetworkTestData.Discovery(neighbors: neighbors);

        var result = await service.ScanAsync(plan, new NetworkScanOptions(), null, CancellationToken.None);

        Assert.Equal(0, neighbors.ResolveCalls);
        Assert.Equal(DiscoveryState.Inconclusive, Assert.Single(result.Hosts).State);
    }

    [Fact]
    public async Task Locally_administered_and_unknown_mac_are_reported_without_vendor_claim()
    {
        var adapter = NetworkTestData.Adapter();
        var plan = NetworkTestData.Plan(adapter, "192.168.1.30", "192.168.1.31");
        var neighbors = new FakeNeighborProvider
        {
            Resolver = (address, _) => address.ToString() == "192.168.1.30"
                ? new(true, NeighborState.Reachable, "02:11:22:33:44:55", false)
                : new(true, NeighborState.Reachable, "00:AA:BB:CC:DD:EE", false),
        };
        var service = NetworkTestData.Discovery(neighbors: neighbors, oui: Oui);

        var result = await service.ScanAsync(plan, new NetworkScanOptions(), null, CancellationToken.None);

        var byIp = result.Hosts.ToDictionary(host => host.AddressText);
        var local = byIp["192.168.1.30"];
        Assert.True(local.IsLocallyAdministered);
        Assert.Null(local.Vendor);
        Assert.Equal(Localization.LocalizationService.Current["Network.Mac.LocallyAdministered"],
            new NetworkHostRow(local).VendorText);

        var unknown = byIp["192.168.1.31"];
        Assert.False(unknown.IsLocallyAdministered);
        Assert.Null(unknown.Vendor);
        Assert.Equal(Localization.LocalizationService.Current["Network.Vendor.Unknown"],
            new NetworkHostRow(unknown).VendorText);
    }

    [Fact]
    public async Task Unavailable_hostname_is_presented_as_unavailable()
    {
        var adapter = NetworkTestData.Adapter();
        var plan = NetworkTestData.Plan(adapter, "192.168.1.40");
        var ping = new FakePingProbe
        {
            Handler = (_, _, _) => Task.FromResult(new PingProbeResult(true, 1)),
        };
        var service = NetworkTestData.Discovery(ping: ping);
        var result = await service.ScanAsync(plan, new NetworkScanOptions(), null, CancellationToken.None);
        var row = new NetworkHostRow(Assert.Single(result.Hosts));
        Assert.Null(row.Result.Hostname);
        Assert.Equal(Localization.LocalizationService.Current["Network.Hostname.Unavailable"], row.HostnameText);
    }

    [Fact]
    public async Task Operation_gate_is_exclusive_and_release_is_idempotent()
    {
        var gate = new NetworkOperationGate();
        var first = gate.TryAcquire("scanner");
        Assert.NotNull(first);
        Assert.True(gate.IsBusy);
        Assert.Equal("scanner", gate.CurrentOperation);
        Assert.Null(gate.TryAcquire("dns"));

        first!.Dispose();
        first.Dispose();
        Assert.False(gate.IsBusy);
        Assert.Null(gate.CurrentOperation);

        var second = gate.TryAcquire("dns");
        Assert.NotNull(second);
        second!.Dispose();
    }

    [Fact]
    public async Task Socket_gate_enforces_limit_and_releases_waiters()
    {
        var gate = new NetworkSocketGate(2);
        var one = await gate.AcquireAsync();
        var two = await gate.AcquireAsync();
        Assert.Equal(2, gate.ActiveCount);
        var waiting = gate.AcquireAsync();
        await Task.Delay(30);
        Assert.False(waiting.IsCompleted);

        one.Dispose();
        using var three = await waiting.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, gate.ActiveCount);
        two.Dispose();
        three.Dispose();
        Assert.Equal(0, gate.ActiveCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkSocketGate(0));
    }
}
