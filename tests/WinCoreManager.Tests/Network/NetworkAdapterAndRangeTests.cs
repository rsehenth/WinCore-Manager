using System.Net;
using System.Net.NetworkInformation;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Scanner;

namespace WinCoreManager.Tests;

public class NetworkAdapterAndRangeTests
{
    [Theory]
    [InlineData(NetworkInterfaceType.Ethernet, "Ethernet", "", NetworkAdapterKind.Ethernet)]
    [InlineData(NetworkInterfaceType.Wireless80211, "Wi-Fi", "", NetworkAdapterKind.Wireless)]
    [InlineData(NetworkInterfaceType.Ethernet, "WireGuard Tunnel", "", NetworkAdapterKind.Vpn)]
    [InlineData(NetworkInterfaceType.Tunnel, "Teredo Tunneling Pseudo-Interface", "", NetworkAdapterKind.Tunnel)]
    [InlineData(NetworkInterfaceType.Ethernet, "vEthernet (WSL)", "", NetworkAdapterKind.Virtual)]
    [InlineData(NetworkInterfaceType.Loopback, "Loopback", "", NetworkAdapterKind.Loopback)]
    [InlineData(NetworkInterfaceType.Ppp, "PPP", "", NetworkAdapterKind.Vpn)]
    public void Adapter_classification_handles_ethernet_wifi_vpn_virtual_tunnel_and_loopback(
        NetworkInterfaceType type, string name, string description, NetworkAdapterKind expected)
    {
        Assert.Equal(expected, NetworkAdapterClassifier.Classify(type, name, description));
    }

    [Fact]
    public void Default_selection_prefers_active_physical_adapter_with_gateway_and_never_presumes_vpn()
    {
        var adapters = new[]
        {
            NetworkTestData.Adapter("vpn", "VPN", NetworkAdapterKind.Vpn, ipv4: "10.8.0.2", gateway: "10.8.0.1"),
            NetworkTestData.Adapter("virtual", "vEthernet", NetworkAdapterKind.Virtual, ipv4: "172.20.0.1"),
            NetworkTestData.Adapter("down", "Ethernet 2", NetworkAdapterKind.Ethernet, OperationalStatus.Down, ipv4: "192.168.2.10"),
            NetworkTestData.Adapter("wifi", "Wi-Fi", NetworkAdapterKind.Wireless, ipv4: "192.168.3.10", gateway: "192.168.3.1"),
            NetworkTestData.Adapter("eth", "Ethernet", NetworkAdapterKind.Ethernet, ipv4: "192.168.1.10", gateway: "192.168.1.1"),
        };

        var selected = NetworkAdapterCatalogService.SelectDefault(adapters);

        Assert.NotNull(selected);
        Assert.Equal("eth", selected!.Id);
        Assert.Null(NetworkAdapterCatalogService.SelectDefault(
            [NetworkTestData.Adapter("vpn", "VPN", NetworkAdapterKind.Vpn)]));
    }

    [Fact]
    public void System_adapter_provider_enumerates_read_only_without_throwing()
    {
        var adapters = new SystemNetworkAdapterProvider().GetAdapters();
        Assert.NotNull(adapters);
        Assert.All(adapters, adapter =>
        {
            Assert.False(string.IsNullOrWhiteSpace(adapter.Id));
            Assert.False(string.IsNullOrWhiteSpace(adapter.Name));
        });
    }

    [Fact]
    public void Adapter_catalog_reports_vpn_and_disconnected_flags_for_manual_selection()
    {
        var provider = new FakeAdapterProvider
        {
            Items =
            [
                NetworkTestData.Adapter("vpn", "WireGuard", NetworkAdapterKind.Vpn, ipv4: "10.0.0.5"),
                NetworkTestData.Adapter("down", "Ethernet", status: OperationalStatus.Down, ipv4: "192.168.0.5"),
            ],
        };
        var catalog = new NetworkAdapterCatalogService(provider);

        var adapters = catalog.GetAdapters();

        Assert.Equal(2, adapters.Count);
        Assert.Equal("vpn", adapters[0].Id);
        Assert.True(adapters[0].IsVpn);
        Assert.True(adapters[0].IsUp);
        Assert.Equal("down", adapters[1].Id);
        Assert.False(adapters[1].IsUp);
    }

    [Fact]
    public void Ipv4_default_range_uses_effective_subnet_and_excludes_network_broadcast_and_reserved()
    {
        var adapter = NetworkTestData.Adapter(ipv4: "192.168.1.10", prefix: 24);

        var plan = IpRangePlanner.Plan(adapter, null);

        Assert.True(plan.IsSuccess);
        Assert.False(plan.IsIpv6);
        Assert.Equal("192.168.1.1-192.168.1.254", plan.EffectiveRangeText);
        Assert.Equal(254, plan.Total);
        Assert.Equal(IPAddress.Parse("192.168.1.1"), plan.Targets[0]);
        Assert.Equal(IPAddress.Parse("192.168.1.254"), plan.Targets[^1]);
        Assert.DoesNotContain(IPAddress.Parse("192.168.1.0"), plan.Targets);
        Assert.DoesNotContain(IPAddress.Parse("192.168.1.255"), plan.Targets);
    }

    [Theory]
    [InlineData("192.168.1.10-192.168.1.20", 11, IpRangeError.None)]
    [InlineData("192.168.1.5", 1, IpRangeError.None)]
    [InlineData("192.168.1.0/28", 14, IpRangeError.None)]
    [InlineData("192.168.2.1-192.168.2.5", 0, IpRangeError.OutsideSubnet)]
    [InlineData("192.168.1.20-192.168.1.10", 0, IpRangeError.InvalidRange)]
    [InlineData("not-an-ip", 0, IpRangeError.InvalidRange)]
    [InlineData("192.168.1.255", 0, IpRangeError.InvalidRange)]
    [InlineData("192.168.1.0", 0, IpRangeError.InvalidRange)]
    public void Ipv4_custom_range_enforces_subnet_bounds_and_parsing(string range, int expectedCount, IpRangeError expectedError)
    {
        var adapter = NetworkTestData.Adapter(ipv4: "192.168.1.10", prefix: 24);

        var plan = IpRangePlanner.Plan(adapter, range);

        Assert.Equal(expectedError, plan.Error);
        if (expectedError == IpRangeError.None) Assert.Equal(expectedCount, plan.Total);
    }

    [Fact]
    public void Ipv4_large_subnet_default_is_capped_to_24_around_local_address_and_manual_limit_is_enforced()
    {
        var adapter = NetworkTestData.Adapter(ipv4: "10.20.30.40", prefix: 16);

        var defaultPlan = IpRangePlanner.Plan(adapter, null);
        Assert.True(defaultPlan.IsSuccess);
        Assert.Equal("10.20.30.1-10.20.30.254", defaultPlan.EffectiveRangeText);
        Assert.Equal(254, defaultPlan.Total);

        var wholeSubnet = IpRangePlanner.Plan(adapter, "10.20.0.0/16");
        Assert.Equal(IpRangeError.LimitExceeded, wholeSubnet.Error);

        var exactlyMax = IpRangePlanner.Plan(NetworkTestData.Adapter(ipv4: "10.20.30.40", prefix: 16),
            "10.20.0.0/20");
        Assert.True(exactlyMax.IsSuccess);
        Assert.Equal(4094, exactlyMax.Total);

        var tooMany = IpRangePlanner.Plan(NetworkTestData.Adapter(ipv4: "10.20.30.40", prefix: 16),
            "10.20.0.1-10.20.16.1");
        Assert.Equal(IpRangeError.LimitExceeded, tooMany.Error);
    }

    [Fact]
    public void Ipv4_special_prefixes_31_and_32_are_handled()
    {
        var pointToPoint = IpRangePlanner.Plan(NetworkTestData.Adapter(ipv4: "10.0.0.1", prefix: 31, gateway: null), "");
        Assert.True(pointToPoint.IsSuccess);
        Assert.Equal(2, pointToPoint.Total);

        var single = IpRangePlanner.Plan(NetworkTestData.Adapter(ipv4: "10.0.0.1", prefix: 32, gateway: null), "");
        Assert.True(single.IsSuccess);
        Assert.Equal(1, single.Total);
        Assert.Equal(IPAddress.Parse("10.0.0.1"), single.Targets[0]);
    }

    [Fact]
    public void Planner_rejects_missing_down_and_addressless_adapters()
    {
        Assert.Equal(IpRangeError.NoAdapter, IpRangePlanner.Plan(null, null).Error);
        Assert.Equal(IpRangeError.AdapterDown,
            IpRangePlanner.Plan(NetworkTestData.Adapter(status: OperationalStatus.Down), null).Error);
        Assert.Equal(IpRangeError.NoUsableAddress,
            IpRangePlanner.Plan(NetworkTestData.Adapter(ipv4: null, gateway: null), null).Error);
    }

    [Fact]
    public void Ipv4_range_may_target_secondary_subnet_of_selected_adapter()
    {
        var adapter = NetworkTestData.Adapter(ipv4Addresses:
        [
            new AdapterAddress(IPAddress.Parse("192.168.1.10"), 24),
            new AdapterAddress(IPAddress.Parse("10.0.5.10"), 24),
        ]);

        var plan = IpRangePlanner.Plan(adapter, "10.0.5.1-10.0.5.3");

        Assert.True(plan.IsSuccess);
        Assert.Equal(3, plan.Total);
    }

    [Fact]
    public void Ipv6_uses_local_discovery_and_neighbor_table_preserving_scope_id()
    {
        var adapter = NetworkTestData.Adapter(ipv4: null, gateway: null, ipv6: "fe80::1%7", ipv6Prefix: 64,
            interfaceIndex: 7);
        var neighbors = new[]
        {
            NetworkTestData.Neighbor(IPAddress.Parse("fe80::2%7"), 7, NeighborState.Reachable, "00:11:22:33:44:55"),
            NetworkTestData.Neighbor(IPAddress.Parse("fe80::3%7"), 9, NeighborState.Reachable, "00:11:22:33:44:66"),
        };

        var plan = IpRangePlanner.Plan(adapter, null, neighbors);

        Assert.True(plan.IsSuccess);
        Assert.True(plan.IsIpv6);
        Assert.Contains(plan.Targets, address => address.Equals(IPAddress.Parse("fe80::1%7")));
        Assert.Contains(plan.Targets, address => address.Equals(IPAddress.Parse("fe80::2%7")));
        Assert.DoesNotContain(plan.Targets, address => address.Equals(IPAddress.Parse("fe80::3%7")));
        Assert.All(plan.Targets, address => Assert.Equal(7, address.ScopeId));
    }

    [Fact]
    public void Ipv6_rejects_sequential_ranges_and_out_of_scope_addresses()
    {
        var adapter = NetworkTestData.Adapter(ipv4: null, gateway: null, ipv6: "fe80::1%7", ipv6Prefix: 64,
            interfaceIndex: 7);

        Assert.Equal(IpRangeError.Ipv6SequentialNotAllowed,
            IpRangePlanner.Plan(adapter, "fe80::1-fe80::20").Error);
        Assert.Equal(IpRangeError.Ipv6SequentialNotAllowed,
            IpRangePlanner.Plan(adapter, "fe80::/64").Error);
        Assert.Equal(IpRangeError.Ipv6OutsideSubnet,
            IpRangePlanner.Plan(adapter, "2001:db8::10").Error);
        Assert.Equal(IpRangeError.Ipv6OutsideSubnet,
            IpRangePlanner.Plan(adapter, "fe80::2%99").Error);

        var single = IpRangePlanner.Plan(adapter, "fe80::2");
        Assert.True(single.IsSuccess);
        Assert.Single(single.Targets);
        Assert.Equal(7, single.Targets[0].ScopeId);
    }
}
