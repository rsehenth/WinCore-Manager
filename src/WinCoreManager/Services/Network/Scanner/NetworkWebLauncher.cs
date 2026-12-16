using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Scanner;

internal static class NetworkWebLauncher
{
    public static bool TryCreateUri(IPAddress address, int port, bool https, out Uri? uri)
    {
        uri = null;
        if (address.Equals(IPAddress.None) || address.IsIPv6Multicast || IPAddress.IsLoopback(address))
            return false;
        if (address.AddressFamily == AddressFamily.InterNetwork && (address.GetAddressBytes()[0] is 0 or >= 224))
            return false;
        if (port is not (80 or 443) || (https && port != 443) || (!https && port != 80))
            return false;

        var scheme = https ? "https" : "http";
        var host = address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
        return Uri.TryCreate($"{scheme}://{host}/", UriKind.Absolute, out uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
            uri.Port == port;
    }

    public static bool TryCreateUri(HostResult host, out Uri? uri)
    {
        uri = null;
        if (!host.HasWebService || host.WebPort is not { } port) return false;
        return TryCreateUri(host.Address, port, host.WebUsesHttps, out uri);
    }

    public static bool IsAllowedUri(Uri uri, IPAddress expectedAddress)
    {
        if (uri.Scheme is not ("http" or "https")) return false;
        if (!IPAddress.TryParse(uri.Host.Trim('[', ']'), out var parsed)) return false;
        return parsed.AddressFamily == expectedAddress.AddressFamily &&
            parsed.GetAddressBytes().AsSpan().SequenceEqual(expectedAddress.GetAddressBytes());
    }
}
