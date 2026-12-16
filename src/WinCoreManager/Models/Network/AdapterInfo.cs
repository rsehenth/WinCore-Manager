using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace WinCoreManager.Models.Network;

public enum NetworkAdapterKind
{
    Ethernet,
    Wireless,
    Vpn,
    Virtual,
    Loopback,
    Tunnel,
    Other,
}

public sealed record AdapterAddress(IPAddress Address, int PrefixLength)
{
    public string Text => PrefixLength >= 0 ? $"{Address}/{PrefixLength}" : Address.ToString();

    public override string ToString() => Text;
}

public sealed class AdapterInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public int InterfaceIndex { get; init; }
    public int? Ipv4InterfaceIndex { get; init; }
    public int? Ipv6InterfaceIndex { get; init; }

    internal int InterfaceIndexFor(AddressFamily family) =>
        family == AddressFamily.InterNetworkV6 ? Ipv6InterfaceIndex ?? InterfaceIndex : Ipv4InterfaceIndex ?? InterfaceIndex;
    public NetworkInterfaceType InterfaceType { get; init; } = NetworkInterfaceType.Unknown;
    public NetworkAdapterKind Kind { get; init; } = NetworkAdapterKind.Other;
    public OperationalStatus OperationalStatus { get; init; } = OperationalStatus.Unknown;
    public IReadOnlyList<AdapterAddress> Ipv4Addresses { get; init; } = [];
    public IReadOnlyList<AdapterAddress> Ipv6Addresses { get; init; } = [];
    public IReadOnlyList<IPAddress> Gateways { get; init; } = [];
    public IReadOnlyList<IPAddress> DnsServerAddresses { get; init; } = [];
    public string? MacAddress { get; init; }

    public bool IsUp => OperationalStatus == OperationalStatus.Up;
    public bool IsVpn => Kind is NetworkAdapterKind.Vpn or NetworkAdapterKind.Tunnel;
    public bool IsVirtual => Kind == NetworkAdapterKind.Virtual;
    public bool IsLoopback => Kind == NetworkAdapterKind.Loopback;
    public bool HasGateway => Gateways.Count > 0;

    public string KindKey => Kind switch
    {
        NetworkAdapterKind.Ethernet => "Network.Kind.Ethernet",
        NetworkAdapterKind.Wireless => "Network.Kind.Wireless",
        NetworkAdapterKind.Vpn => "Network.Kind.Vpn",
        NetworkAdapterKind.Virtual => "Network.Kind.Virtual",
        NetworkAdapterKind.Loopback => "Network.Kind.Loopback",
        NetworkAdapterKind.Tunnel => "Network.Kind.Tunnel",
        _ => "Network.Kind.Other",
    };

    public string StatusKey => OperationalStatus switch
    {
        OperationalStatus.Up => "Network.Status.Up",
        OperationalStatus.Down => "Network.Status.Down",
        OperationalStatus.Testing => "Network.Status.Testing",
        OperationalStatus.Dormant => "Network.Status.Dormant",
        OperationalStatus.NotPresent => "Network.Status.NotPresent",
        OperationalStatus.LowerLayerDown => "Network.Status.LowerLayerDown",
        _ => "Network.Status.Unknown",
    };

    public string? PrimaryIpv4Text => Ipv4Addresses.Count > 0 ? Ipv4Addresses[0].Text : null;

    public string? PrimaryIpv6Text => Ipv6Addresses.Count > 0 ? Ipv6Addresses[0].Text : null;
}

internal static class AdapterScopeComparer
{
    public static bool SameScope(AdapterInfo expected, AdapterInfo current)
    {
        if (!string.Equals(expected.Id, current.Id, StringComparison.Ordinal) ||
            expected.InterfaceIndex != current.InterfaceIndex ||
            expected.InterfaceIndexFor(AddressFamily.InterNetwork) != current.InterfaceIndexFor(AddressFamily.InterNetwork) ||
            expected.InterfaceIndexFor(AddressFamily.InterNetworkV6) != current.InterfaceIndexFor(AddressFamily.InterNetworkV6) ||
            expected.OperationalStatus != current.OperationalStatus ||
            expected.Kind != current.Kind)
        {
            return false;
        }

        return SameAddresses(expected.Ipv4Addresses, current.Ipv4Addresses) &&
            SameAddresses(expected.Ipv6Addresses, current.Ipv6Addresses) &&
            SameGateways(expected.Gateways, current.Gateways);
    }

    private static bool SameAddresses(IReadOnlyList<AdapterAddress> first, IReadOnlyList<AdapterAddress> second) =>
        first.Select(a => $"{a.Address}|{a.PrefixLength}").Order(StringComparer.Ordinal)
            .SequenceEqual(second.Select(a => $"{a.Address}|{a.PrefixLength}").Order(StringComparer.Ordinal), StringComparer.Ordinal);

    private static bool SameGateways(IReadOnlyList<IPAddress> first, IReadOnlyList<IPAddress> second) =>
        first.Select(a => a.ToString()).Order(StringComparer.Ordinal)
            .SequenceEqual(second.Select(a => a.ToString()).Order(StringComparer.Ordinal), StringComparer.Ordinal);
}

internal static class IPAddressComparer
{
    public static readonly IEqualityComparer<IPAddress> ByBytes = new BytesComparer();

    private sealed class BytesComparer : IEqualityComparer<IPAddress>
    {
        public bool Equals(IPAddress? x, IPAddress? y) =>
            x is null ? y is null : y is not null && x.AddressFamily == y.AddressFamily &&
            x.GetAddressBytes().AsSpan().SequenceEqual(y.GetAddressBytes());

        public int GetHashCode(IPAddress obj)
        {
            var hash = new HashCode();
            hash.Add(obj.AddressFamily);
            foreach (var value in obj.GetAddressBytes()) hash.Add(value);
            return hash.ToHashCode();
        }
    }
}
