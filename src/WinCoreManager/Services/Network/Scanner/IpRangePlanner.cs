using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Scanner;

internal static class IpRangePlanner
{
    public const int MaxHosts = NetworkScanOptions.MaxHosts;

    public static IpScanPlan Plan(AdapterInfo? adapter, string? rangeText,
        IReadOnlyList<NeighborEntry>? neighbors = null, int maxHosts = MaxHosts)
    {
        if (adapter is null) return IpScanPlan.Failure(null, IpRangeError.NoAdapter);
        if (!adapter.IsUp) return IpScanPlan.Failure(adapter, IpRangeError.AdapterDown);

        var ipv4 = adapter.Ipv4Addresses
            .Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork &&
                address.PrefixLength is >= 0 and <= 32 && !IsGloballyExcluded(ToUint(address.Address)))
            .ToArray();
        if (ipv4.Length > 0)
            return PlanIpv4(adapter, ipv4, rangeText, maxHosts);

        var ipv6 = adapter.Ipv6Addresses
            .Where(address => address.Address.AddressFamily == AddressFamily.InterNetworkV6)
            .ToArray();
        if (ipv6.Length > 0 || adapter.Gateways.Any(address => address.AddressFamily == AddressFamily.InterNetworkV6))
            return PlanIpv6(adapter, ipv6, rangeText, neighbors ?? [], maxHosts);

        return IpScanPlan.Failure(adapter, IpRangeError.NoUsableAddress);
    }

    private static IpScanPlan PlanIpv4(AdapterInfo adapter, IReadOnlyList<AdapterAddress> addresses, string? rangeText, int maxHosts)
    {
        if (string.IsNullOrWhiteSpace(rangeText))
            return DefaultIpv4Plan(adapter, addresses[0], maxHosts);

        if (!TryParseIpv4Range(rangeText.Trim(), out var start, out var end, out var isCidr))
            return IpScanPlan.Failure(adapter, IpRangeError.InvalidRange);

        AdapterAddress? containing = null;
        foreach (var candidate in addresses)
        {
            var network = Network(ToUint(candidate.Address), candidate.PrefixLength);
            var broadcast = Broadcast(network, candidate.PrefixLength);
            if (start >= network && end <= broadcast)
            {
                containing = candidate;
                break;
            }
        }
        if (containing is null)
            return IpScanPlan.Failure(adapter, IpRangeError.OutsideSubnet);

        var subnetNetwork = Network(ToUint(containing.Address), containing.PrefixLength);
        var subnetBroadcast = Broadcast(subnetNetwork, containing.PrefixLength);
        if (isCidr && containing.PrefixLength <= 30)
        {
            start = Math.Max(start, subnetNetwork is uint.MaxValue ? start : subnetNetwork + 1);
            end = Math.Min(end, subnetBroadcast == 0 ? end : subnetBroadcast - 1);
            if (start > end) return IpScanPlan.Failure(adapter, IpRangeError.InvalidRange);
        }

        var span = (ulong)end - start + 1;
        if (span > (ulong)maxHosts + 2)
            return IpScanPlan.Failure(adapter, IpRangeError.LimitExceeded);

        var targets = new List<IPAddress>();
        for (var value = start; ; value++)
        {
            if (!IsGloballyExcluded(value) && !IsSubnetBoundary(value, subnetNetwork, subnetBroadcast, containing.PrefixLength))
            {
                if (targets.Count >= maxHosts)
                    return IpScanPlan.Failure(adapter, IpRangeError.LimitExceeded);
                targets.Add(FromUint(value));
            }
            if (value == end) break;
        }

        if (targets.Count == 0)
            return IpScanPlan.Failure(adapter, IpRangeError.InvalidRange);

        return new IpScanPlan
        {
            Adapter = adapter,
            Error = IpRangeError.None,
            EffectiveRangeText = FormatRange(start, end),
            Targets = targets,
        };
    }

    private static IpScanPlan DefaultIpv4Plan(AdapterInfo adapter, AdapterAddress primary, int maxHosts)
    {
        var value = ToUint(primary.Address);
        var prefix = primary.PrefixLength;
        var network = Network(value, prefix);
        var broadcast = Broadcast(network, prefix);
        var blockSize = prefix >= 31 ? 1UL << (32 - prefix) : (1UL << (32 - prefix)) - 2;
        uint start;
        uint end;
        if (blockSize <= (ulong)maxHosts)
        {
            start = prefix <= 30 ? network + 1 : network;
            end = prefix <= 30 ? broadcast - 1 : broadcast;
        }
        else
        {
            var network24 = value & 0xFFFFFF00u;
            start = network24 + 1;
            end = network24 + 254;
            if (start < network + 1) start = network + 1;
            if (end > broadcast - 1) end = broadcast - 1;
        }

        var targets = new List<IPAddress>();
        for (var current = start; ; current++)
        {
            if (!IsGloballyExcluded(current) && !IsSubnetBoundary(current, network, broadcast, prefix))
                targets.Add(FromUint(current));
            if (current == end) break;
        }

        return new IpScanPlan
        {
            Adapter = adapter,
            Error = targets.Count == 0 ? IpRangeError.InvalidRange : IpRangeError.None,
            EffectiveRangeText = FormatRange(start, end),
            Targets = targets,
        };
    }

    private static IpScanPlan PlanIpv6(AdapterInfo adapter, IReadOnlyList<AdapterAddress> addresses, string? rangeText,
        IReadOnlyList<NeighborEntry> neighbors, int maxHosts)
    {
        var interfaceIndex = adapter.InterfaceIndexFor(AddressFamily.InterNetworkV6);
        if (!string.IsNullOrWhiteSpace(rangeText))
        {
            var text = rangeText.Trim();
            if (text.Contains('-') || text.Contains('/'))
                return IpScanPlan.Failure(adapter, IpRangeError.Ipv6SequentialNotAllowed);
            if (!IPAddress.TryParse(text, out var requested) || requested.AddressFamily != AddressFamily.InterNetworkV6)
                return IpScanPlan.Failure(adapter, IpRangeError.InvalidRange);

            if (requested.IsIPv6LinkLocal && requested.ScopeId != 0 && interfaceIndex > 0 &&
                requested.ScopeId != interfaceIndex)
            {
                return IpScanPlan.Failure(adapter, IpRangeError.Ipv6OutsideSubnet);
            }
            var normalized = NormalizeIpv6(requested, interfaceIndex);
            var allowed = addresses.Any(address => SameIpv6Subnet(normalized, address.Address, address.PrefixLength)) ||
                adapter.Gateways.Any(gateway => gateway.AddressFamily == AddressFamily.InterNetworkV6 &&
                    SameIpv6Subnet(normalized, gateway, 128)) ||
                addresses.Any(address => SameAddress(normalized, address.Address));
            if (!allowed)
                return IpScanPlan.Failure(adapter, IpRangeError.Ipv6OutsideSubnet);

            return new IpScanPlan
            {
                Adapter = adapter,
                IsIpv6 = true,
                Error = IpRangeError.None,
                EffectiveRangeText = normalized.ToString(),
                Targets = [normalized],
            };
        }

        var targets = new List<IPAddress>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(IPAddress address)
        {
            if (address.AddressFamily != AddressFamily.InterNetworkV6) return;
            if (address.IsIPv6Multicast || address.Equals(IPAddress.IPv6Any) || IPAddress.IsLoopback(address)) return;
            var value = NormalizeIpv6(address, interfaceIndex);
            if (seen.Add(AddressKey(value)) && targets.Count < maxHosts)
                targets.Add(value);
        }

        foreach (var address in addresses) Add(address.Address);
        foreach (var gateway in adapter.Gateways) Add(gateway);
        foreach (var neighbor in neighbors)
        {
            if (interfaceIndex > 0 &&
                neighbor.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                neighbor.InterfaceIndex == (uint)interfaceIndex)
            {
                Add(neighbor.Address);
            }
        }

        if (targets.Count == 0)
            return IpScanPlan.Failure(adapter, IpRangeError.NoUsableAddress);

        return new IpScanPlan
        {
            Adapter = adapter,
            IsIpv6 = true,
            Error = IpRangeError.None,
            EffectiveRangeText = addresses.Count > 0 ? addresses[0].Text : "IPv6",
            Targets = targets,
        };
    }

    internal static bool TryParseIpv4Range(string text, out uint start, out uint end, out bool isCidr)
    {
        start = end = 0;
        isCidr = false;
        if (text.Contains('/'))
        {
            var parts = text.Split('/');
            if (parts.Length != 2 || !TryParseIpv4(parts[0].Trim(), out var address) ||
                !int.TryParse(parts[1].Trim(), out var prefix) || prefix is < 0 or > 32)
            {
                return false;
            }
            var network = Network(address, prefix);
            start = network;
            end = Broadcast(network, prefix);
            if (prefix <= 30)
            {
                start++;
                end--;
            }
            isCidr = true;
            return start <= end;
        }

        if (text.Contains('-'))
        {
            var parts = text.Split('-');
            if (parts.Length != 2 || !TryParseIpv4(parts[0].Trim(), out start) ||
                !TryParseIpv4(parts[1].Trim(), out end) || start > end)
            {
                return false;
            }
            return true;
        }

        if (!TryParseIpv4(text, out var single)) return false;
        start = end = single;
        return true;
    }

    private static bool TryParseIpv4(string text, out uint value)
    {
        value = 0;
        if (!IPAddress.TryParse(text, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
            return false;
        value = ToUint(address);
        return true;
    }

    private static bool IsSubnetBoundary(uint value, uint network, uint broadcast, int prefix) =>
        prefix <= 30 && (value == network || value == broadcast);

    private static bool IsGloballyExcluded(uint value)
    {
        var first = (byte)(value >> 24);
        return first is 0 or 127 or >= 224;
    }

    private static uint ToUint(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    private static IPAddress FromUint(uint value) =>
        new([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);

    private static uint Mask(int prefix) =>
        prefix <= 0 ? 0u : prefix >= 32 ? uint.MaxValue : uint.MaxValue << (32 - prefix);

    private static uint Network(uint address, int prefix) => address & Mask(prefix);

    private static uint Broadcast(uint network, int prefix) => network | ~Mask(prefix);

    private static string FormatRange(uint start, uint end) =>
        start == end ? FromUint(start).ToString() : $"{FromUint(start)}-{FromUint(end)}";

    internal static IPAddress NormalizeIpv6(IPAddress address, int interfaceIndex)
    {
        if (address.AddressFamily != AddressFamily.InterNetworkV6 || !address.IsIPv6LinkLocal ||
            address.ScopeId != 0 || interfaceIndex <= 0)
        {
            return address;
        }
        return new IPAddress(address.GetAddressBytes(), interfaceIndex);
    }

    internal static bool SameIpv6Subnet(IPAddress first, IPAddress second, int prefixLength)
    {
        if (first.AddressFamily != AddressFamily.InterNetworkV6 || second.AddressFamily != AddressFamily.InterNetworkV6)
            return false;
        var a = first.GetAddressBytes();
        var b = second.GetAddressBytes();
        var fullBytes = prefixLength / 8;
        var remainingBits = prefixLength % 8;
        for (var index = 0; index < fullBytes && index < a.Length && index < b.Length; index++)
            if (a[index] != b[index]) return false;
        if (remainingBits > 0 && fullBytes < a.Length && fullBytes < b.Length)
        {
            var mask = (byte)(0xFF << (8 - remainingBits));
            if ((a[fullBytes] & mask) != (b[fullBytes] & mask)) return false;
        }
        return true;
    }

    private static bool SameAddress(IPAddress first, IPAddress second) =>
        first.AddressFamily == second.AddressFamily &&
        first.GetAddressBytes().AsSpan().SequenceEqual(second.GetAddressBytes());

    internal static string AddressKey(IPAddress address) =>
        $"{Convert.ToHexString(address.GetAddressBytes())}|{(address.AddressFamily == AddressFamily.InterNetworkV6 ? address.ScopeId : 0)}";
}
