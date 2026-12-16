using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network;

public interface INetworkAdapterProvider
{
    IReadOnlyList<AdapterInfo> GetAdapters();
}

public sealed class NetworkAdapterCatalogService
{
    private readonly INetworkAdapterProvider _provider;

    public NetworkAdapterCatalogService(INetworkAdapterProvider provider) => _provider = provider;

    public IReadOnlyList<AdapterInfo> GetAdapters()
    {
        try
        {
            return _provider.GetAdapters()
                .OrderByDescending(adapter => adapter.IsUp)
                .ThenBy(adapter => adapter.Kind)
                .ThenBy(adapter => adapter.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or NotSupportedException)
        {
            DiagnosticTrace.Operation("network.adapters", ex, "adapter enumeration failed");
            return [];
        }
    }

    public static AdapterInfo? SelectDefault(IReadOnlyList<AdapterInfo> adapters)
    {
        AdapterInfo? selected = null;
        var best = int.MinValue;
        foreach (var adapter in adapters)
        {
            var score = Rank(adapter);
            if (score > best)
            {
                best = score;
                selected = adapter;
            }
        }
        return best > 0 ? selected : null;
    }

    private static int Rank(AdapterInfo adapter)
    {
        if (!adapter.IsUp || adapter.IsLoopback || adapter.IsVpn || adapter.IsVirtual) return int.MinValue;
        var hasIpv4 = adapter.Ipv4Addresses.Any(address => address.Address.AddressFamily == AddressFamily.InterNetwork);
        var hasIpv6 = adapter.Ipv6Addresses.Any(address => address.Address.AddressFamily == AddressFamily.InterNetworkV6);
        if (!hasIpv4 && !hasIpv6) return int.MinValue;

        var score = hasIpv4 ? 100 : 30;
        if (adapter.HasGateway) score += 50;
        score += adapter.Kind switch
        {
            NetworkAdapterKind.Ethernet => 10,
            NetworkAdapterKind.Wireless => 5,
            _ => 0,
        };
        return score;
    }

    public static AdapterInfo? FindById(IReadOnlyList<AdapterInfo> adapters, string? id) =>
        id is null ? null : adapters.FirstOrDefault(adapter => string.Equals(adapter.Id, id, StringComparison.Ordinal));
}

public static class NetworkAdapterClassifier
{
    public static NetworkAdapterKind Classify(NetworkInterfaceType type, string name, string description)
    {
        var text = $"{name} {description}";
        bool Contains(params string[] terms) =>
            terms.Any(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));

        if (type == NetworkInterfaceType.Loopback || Contains("loopback"))
            return NetworkAdapterKind.Loopback;
        if (Contains("teredo", "isatap", "6to4", "ipip", "gre tunnel"))
            return NetworkAdapterKind.Tunnel;
        if (type == NetworkInterfaceType.Tunnel)
            return NetworkAdapterKind.Vpn;
        if (type == NetworkInterfaceType.Ppp ||
            Contains("wireguard", "openvpn", "tap-windows", "tap adapter", "wintun", "anyconnect",
                "fortinet", "globalprotect", "pulse secure", "tailscale", "zerotier", "vpn", "ras async"))
        {
            return NetworkAdapterKind.Vpn;
        }
        if (Contains("hyper-v", "vethernet", "vmware", "virtualbox", "vbox", "virtual", "wsl",
                "docker", "bluetooth", "wi-fi direct"))
        {
            return NetworkAdapterKind.Virtual;
        }
        if (type == NetworkInterfaceType.Wireless80211)
            return NetworkAdapterKind.Wireless;
        if (type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or
            NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT)
        {
            return NetworkAdapterKind.Ethernet;
        }
        return Contains("tunnel") ? NetworkAdapterKind.Tunnel : NetworkAdapterKind.Other;
    }
}

public sealed class SystemNetworkAdapterProvider : INetworkAdapterProvider
{
    public IReadOnlyList<AdapterInfo> GetAdapters()
    {
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            DiagnosticTrace.Operation("network.adapter.enumerate", ex, "network interfaces unavailable");
            return [];
        }

        var adapters = new List<AdapterInfo>(interfaces.Length);
        foreach (var nic in interfaces)
        {
            try
            {
                var properties = nic.GetIPProperties();
                var ipv4 = new List<AdapterAddress>();
                var ipv6 = new List<AdapterAddress>();
                foreach (var unicast in properties.UnicastAddresses)
                {
                    var address = unicast.Address;
                    if (address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        var prefix = normalizedPrefix(unicast.PrefixLength, unicast.IPv4Mask, 32);
                        ipv4.Add(new AdapterAddress(address, prefix));
                    }
                    else if (address.AddressFamily == AddressFamily.InterNetworkV6)
                    {
                        var prefix = unicast.PrefixLength is >= 0 and <= 128 ? unicast.PrefixLength : 128;
                        ipv6.Add(new AdapterAddress(address, prefix));
                    }
                }

                var gateways = properties.GatewayAddresses
                    .Select(gateway => gateway.Address)
                    .Where(address => address is not null && !address.Equals(IPAddress.Any) &&
                        !address.Equals(IPAddress.IPv6Any) && !IPAddress.IsLoopback(address))
                    .Distinct(IPAddressComparer.ByBytes)
                    .ToArray();

                var ipv6InterfaceIndex = GetInterfaceIndex(properties, AddressFamily.InterNetworkV6);
                var ipv4InterfaceIndex = GetInterfaceIndex(properties, AddressFamily.InterNetwork);
                var kind = NetworkAdapterClassifier.Classify(nic.NetworkInterfaceType, nic.Name, nic.Description);
                adapters.Add(new AdapterInfo
                {
                    Id = nic.Id,
                    Name = nic.Name,
                    Description = nic.Description,
                    InterfaceIndex = ipv4InterfaceIndex > 0 ? ipv4InterfaceIndex : ipv6InterfaceIndex,
                    Ipv4InterfaceIndex = ipv4InterfaceIndex,
                    Ipv6InterfaceIndex = ipv6InterfaceIndex,
                    InterfaceType = nic.NetworkInterfaceType,
                    Kind = kind,
                    OperationalStatus = nic.OperationalStatus,
                    Ipv4Addresses = ipv4,
                    Ipv6Addresses = ipv6,
                    Gateways = gateways,
                    DnsServerAddresses = ReadDnsAddresses(properties),
                    MacAddress = MacAddress.Format(nic.GetPhysicalAddress().GetAddressBytes()),
                });
            }
            catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or NotSupportedException)
            {
                DiagnosticTrace.Operation("network.adapter.read", ex, "adapter properties unavailable");
            }
        }
        return adapters;
    }

    private static IPAddress[] ReadDnsAddresses(IPInterfaceProperties properties)
    {
        try { return properties.DnsAddresses.ToArray(); }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or NotSupportedException)
        {
            DiagnosticTrace.Operation("network.adapter.dns", ex, "configured DNS unavailable");
            return [];
        }
    }

    private static int normalizedPrefix(int prefixLength, IPAddress? mask, int bits)
    {
        if (prefixLength is >= 0 and <= 32 && (prefixLength > 0 || mask is null || mask.Equals(IPAddress.Any)))
            return prefixLength;
        if (mask is null) return prefixLength is >= 0 and <= 32 ? prefixLength : bits;
        var count = 0;
        foreach (var value in mask.GetAddressBytes())
            count += System.Numerics.BitOperations.PopCount(value);
        return count;
    }

    private static int GetInterfaceIndex(IPInterfaceProperties properties, AddressFamily family)
    {
        try
        {
            return (family == AddressFamily.InterNetworkV6
                ? properties.GetIPv6Properties()?.Index : properties.GetIPv4Properties()?.Index) ?? 0;
        }
        catch (Exception error) when (error is NetworkInformationException or NotSupportedException)
        {
            return 0;
        }
    }
}
