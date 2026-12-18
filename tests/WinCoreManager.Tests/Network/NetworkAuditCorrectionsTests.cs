using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public partial class NetworkDiscoveryTests
{
    [Fact]
    public async Task Discovery_uses_the_ipv6_index_for_link_local_targets_and_neighbor_evidence()
    {
        var address = IPAddress.Parse("fe80::42%18");
        var adapter = new AdapterInfo
        {
            InterfaceIndex = 7, Ipv4InterfaceIndex = 7, Ipv6InterfaceIndex = 18,
            OperationalStatus = System.Net.NetworkInformation.OperationalStatus.Up,
            Ipv6Addresses = [new(IPAddress.Parse("fe80::10%18"), 64)],
        };
        var neighbors = new FakeNeighborProvider
        {
            Table =
            [
                NetworkTestData.Neighbor(address, 7, NeighborState.Reachable, "00:00:00:12:34:56"),
                NetworkTestData.Neighbor(address, 18, NeighborState.Stale, "00:11:22:12:34:56"),
            ],
        };
        var plan = new IpScanPlan { Adapter = adapter, IsIpv6 = true, Targets = [address] };
        var service = NetworkTestData.Discovery(neighbors);
        var result = await service.ScanAsync(plan, new NetworkScanOptions(), null, CancellationToken.None);

        Assert.Equal(18u, Assert.Single(neighbors.Resolved).InterfaceIndex);
        Assert.Equal("00:11:22:12:34:56", Assert.Single(result.Hosts).MacAddress);
        Assert.Equal(DiscoveryState.Inconclusive, Assert.Single(result.Hosts).State);
    }

    [Fact]
    public void Locked_network_history_propagates_io_errors_without_quarantine_or_overwrite()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new NetworkHistoryStore(Path.Combine(root, "network-scans.json"));
            var original = new NetworkScanRun
            {
                AdapterId = "eth",
                AdapterName = "Ethernet",
                RangeText = "192.168.1.1-192.168.1.2",
            };
            store.Save(original);
            var path = store.Path;
            var before = File.ReadAllText(path);

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                AssertIoError(() => store.Load());
                AssertIoError(() => store.FindPreviousEquivalent(NetworkTestData.Adapter(id: "eth"), original.RangeText));
                AssertIoError(() => store.Save(new NetworkScanRun
                {
                    AdapterId = "eth",
                    AdapterName = "Ethernet",
                    RangeText = "192.168.1.3-192.168.1.4",
                }));
                AssertIoError(() => store.Clear());
            }

            Assert.False(File.Exists(path + ".bad"));
            Assert.Equal(before, File.ReadAllText(path));
            var loaded = Assert.Single(store.Load());
            Assert.Equal(original.RangeText, loaded.RangeText);
            Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Locked_dns_history_propagates_io_errors_without_quarantine_or_overwrite()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DnsBenchmarkHistoryStore(Path.Combine(root, "dns-history.json"));
            var candidate = new DnsCandidate("Udp|192.0.2.53|53|", "Sample", "Sample", DnsFiltering.Unfiltered,
                true, DnsProtocol.Udp, AddressFamily.InterNetwork, "192.0.2.53", 53, null, null, DnsCandidateSource.Custom);
            var plan = new DnsBenchmarkPlan(DnsBenchmarkMode.Custom, 1, "eth0", [candidate], 10, 10, 12,
                TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60), 17);
            var result = new DnsBenchmarkResult(plan, DnsBenchmarkState.Completed, TimeSpan.FromSeconds(1),
                [new DnsCandidateResult(candidate, DnsCandidateState.Measured,
                    new DnsStatistics(10, 10, 10, 0, 0, 0, 1, 10, 10, 10, 10, 12, 1, 1),
                    new Dictionary<DnsCategory, DnsStatistics>(), DnsDiagnosis.Passed, DnsDiagnosis.Passed,
                    DnsDiagnosis.Passed, DnsDiagnosis.Passed, new(null, null, 0, null, null),
                    new(17, 17, 17, 0, 0, 0, 0), [])],
                [], new(17, 17, 17, 0, 0, 0, 0), null);
            store.Save(result, "Ethernet");
            var path = store.Path;
            var before = File.ReadAllText(path);

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                AssertIoError(() => store.Load());
                AssertIoError(() => store.Save(result, "Ethernet"));
                AssertIoError(() => store.Clear());
            }

            Assert.False(File.Exists(path + ".bad"));
            Assert.Equal(before, File.ReadAllText(path));
            Assert.Single(store.Load());
            Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Neighbor_isolation_requires_known_interface_for_cache_planner_and_resolution()
    {
        var neighborSameInterface = NetworkTestData.Neighbor(IPAddress.Parse("fe80::10"), 7, NeighborState.Reachable);
        var neighborOtherInterface = NetworkTestData.Neighbor(IPAddress.Parse("fe80::20"), 8, NeighborState.Reachable);

        var indexed = NetworkTestData.Adapter(ipv4: null, ipv6: "fe80::1", gateway: "fe80::2", interfaceIndex: 7);
        var indexedPlan = IpRangePlanner.Plan(indexed, null, [neighborSameInterface, neighborOtherInterface]);
        Assert.Contains(indexedPlan.Targets, target => SameBytes(target, "fe80::10"));
        Assert.DoesNotContain(indexedPlan.Targets, target => SameBytes(target, "fe80::20"));

        var unknown = NetworkTestData.Adapter(ipv4: null, ipv6: "fe80::1", gateway: "fe80::2", interfaceIndex: 0);
        var unknownPlan = IpRangePlanner.Plan(unknown, null, [neighborSameInterface, neighborOtherInterface]);
        Assert.DoesNotContain(unknownPlan.Targets, target => SameBytes(target, "fe80::10"));
        Assert.DoesNotContain(unknownPlan.Targets, target => SameBytes(target, "fe80::20"));
    }

    [Fact]
    public async Task Discovery_does_not_use_neighbors_from_unknown_or_other_interfaces()
    {
        var neighbor = NetworkTestData.Neighbor(IPAddress.Parse("192.168.1.50"), 7, NeighborState.Stale,
            "00:11:22:33:44:66");
        var ping = new FakePingProbe();

        var unknownNeighbors = new FakeNeighborProvider { Table = [neighbor] };
        var unknownAdapter = NetworkTestData.Adapter(interfaceIndex: 0, ipv4: "192.168.1.10");
        var unknownResult = await NetworkTestData.Discovery(unknownNeighbors, ping).ScanAsync(
            NetworkTestData.Plan(unknownAdapter, "192.168.1.50"), new NetworkScanOptions(), null, CancellationToken.None);
        var unknownHost = Assert.Single(unknownResult.Hosts);
        Assert.Equal(DiscoveryState.NoResponse, unknownHost.State);
        Assert.Null(unknownHost.MacAddress);
        Assert.Equal(0, unknownNeighbors.ResolveCalls);

        var otherNeighbors = new FakeNeighborProvider { Table = [neighbor] };
        var otherAdapter = NetworkTestData.Adapter(interfaceIndex: 9, ipv4: "192.168.1.10");
        var otherResult = await NetworkTestData.Discovery(otherNeighbors, ping).ScanAsync(
            NetworkTestData.Plan(otherAdapter, "192.168.1.50"), new NetworkScanOptions(), null, CancellationToken.None);
        var otherHost = Assert.Single(otherResult.Hosts);
        Assert.Equal(DiscoveryState.NoResponse, otherHost.State);
        Assert.Null(otherHost.MacAddress);
        Assert.Equal((uint)9, Assert.Single(otherNeighbors.Resolved).InterfaceIndex);

        var sameNeighbors = new FakeNeighborProvider { Table = [neighbor] };
        var sameAdapter = NetworkTestData.Adapter(interfaceIndex: 7, ipv4: "192.168.1.10");
        var sameResult = await NetworkTestData.Discovery(sameNeighbors, ping).ScanAsync(
            NetworkTestData.Plan(sameAdapter, "192.168.1.50"), new NetworkScanOptions(), null, CancellationToken.None);
        var sameHost = Assert.Single(sameResult.Hosts);
        Assert.Equal(DiscoveryState.Inconclusive, sameHost.State);
        Assert.Equal(IPAddress.Parse("192.168.1.10"), Assert.Single(sameNeighbors.Resolved).SourceAddress);
    }

    [Fact]
    public void Dns_quick_mode_states_measured_providers_in_plan_result_and_export()
    {
        using var fixture = new DnsFixture();
        var vm = fixture.CreateViewModel();
        vm.SelectedMode = DnsBenchmarkMode.Quick;

        Assert.Contains("Cloudflare", vm.PlanScopeNoticeText);
        Assert.Contains("Google", vm.PlanScopeNoticeText);
        Assert.Contains("Quad9", vm.PlanScopeNoticeText);

        var candidate = new DnsCandidate("Udp|1.1.1.1|53|", "Cloudflare 1.1.1.1", "Cloudflare", DnsFiltering.Unfiltered,
            true, DnsProtocol.Udp, AddressFamily.InterNetwork, "1.1.1.1", 53, null, null, DnsCandidateSource.Catalog);
        var plan = new DnsBenchmarkPlan(DnsBenchmarkMode.Quick, 1, "eth0", [candidate], 10, 10, 12,
            TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60), 16);
        var attempt = new DnsAttemptResult(DnsCategory.Cached, DnsAttemptStatus.Success, 0, true, false, 10);
        var result = new DnsBenchmarkResult(plan, DnsBenchmarkState.Completed, TimeSpan.FromSeconds(1),
            [new DnsCandidateResult(candidate, DnsCandidateState.Measured, DnsRanking.Statistics([attempt]),
                new Dictionary<DnsCategory, DnsStatistics>(), DnsDiagnosis.NotRun, DnsDiagnosis.NotRun,
                DnsDiagnosis.NotRun, DnsDiagnosis.Passed, new(null, null, 0, null, null),
                new(16, 1, 1, 0, 0, 15, 0), [attempt])],
            [], new(16, 1, 1, 0, 0, 15, 0), null);
        vm.LoadHistoryRun(DnsHistoryRun.FromResult(result, "Ethernet"));

        Assert.Contains("Cloudflare", vm.ResultScopeNoticeText);
        Assert.DoesNotContain("Google", vm.ResultScopeNoticeText);
        Assert.DoesNotContain("Quad9", vm.ResultScopeNoticeText);

        var txt = NetworkReportExporter.BuildDnsTxt(result, "Ethernet",
            CultureInfo.GetCultureInfo("pt-BR"), DateTimeOffset.Now);
        Assert.Contains("Cloudflare", txt);
        Assert.Contains(DnsTextFormatter.ModeText(DnsBenchmarkMode.Quick, CultureInfo.GetCultureInfo("pt-BR")), txt);
        Assert.Contains("Provedores medidos", txt);
    }

    private static bool SameBytes(IPAddress address, string expected) =>
        address.GetAddressBytes().AsSpan().SequenceEqual(IPAddress.Parse(expected).GetAddressBytes());

    private static void AssertIoError(Action action)
    {
        var error = Record.Exception(action);
        Assert.True(error is IOException or UnauthorizedAccessException, error?.GetType().FullName);
    }

    private sealed class DnsFixture : IDisposable
    {
        public DirectoryInfo TempDir { get; } = Directory.CreateTempSubdirectory("wincore-audit-fix-");
        public FakeAdapterProvider AdapterProvider { get; } = new()
        {
            Items =
            [
                new AdapterInfo
                {
                    Id = "eth0",
                    Name = "Ethernet",
                    Kind = NetworkAdapterKind.Ethernet,
                    OperationalStatus = OperationalStatus.Up,
                    Ipv4Addresses = [new(IPAddress.Parse("192.168.1.10"), 24)],
                    Gateways = [IPAddress.Parse("192.168.1.1")],
                    DnsServerAddresses = [IPAddress.Parse("192.0.2.53")],
                },
            ],
        };

        public DnsBenchmarkViewModel CreateViewModel()
        {
            var adapters = new NetworkAdapterCatalogService(AdapterProvider);
            var catalog = new DnsCatalog();
            var planner = new DnsBenchmarkPlanner(catalog, adapters);
            var engine = new DnsBenchmarkEngine(new NetworkOperationGate(), new NetworkSocketGate(4),
                new EmptyTransportFactory(), new FakeNetworkChangeWatcher());
            return new DnsBenchmarkViewModel(catalog, planner, engine, adapters, new NetworkOperationGate(),
                new DnsBenchmarkHistoryStore(Path.Combine(TempDir.FullName, "dns-history.json")),
                new DnsBenchmarkReportStore(TempDir.FullName));
        }

        public void Dispose()
        {
            try
            {
                if (TempDir.Exists) TempDir.Delete(recursive: true);
            }
            catch (IOException) { }
        }

        private sealed class EmptyTransportFactory : IDnsTransportFactory
        {
            public IDnsTransport Open(DnsCandidate candidate) => throw new InvalidOperationException("Not executed");
        }
    }
}
