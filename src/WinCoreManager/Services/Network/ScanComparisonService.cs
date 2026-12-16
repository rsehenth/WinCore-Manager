using System.Net;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network;

public static class ScanComparisonService
{
    public static NetworkScanComparison Compare(NetworkScanRun? previous, NetworkScanRun current)
    {
        if (previous is null) return NetworkScanComparison.Empty;

        var previousDevices = previous.Devices
            .Where(device => device.State != DiscoveryState.NoResponse)
            .ToArray();
        var currentDevices = current.Devices
            .Where(device => device.State != DiscoveryState.NoResponse)
            .ToArray();
        if (previousDevices.Length == 0 && currentDevices.Length == 0) return NetworkScanComparison.Empty;

        var previousByMac = new Dictionary<string, NetworkScanDevice>(StringComparer.OrdinalIgnoreCase);
        var previousByAddress = new Dictionary<string, NetworkScanDevice>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in previousDevices)
        {
            if (ReliableMac(device) is { } mac) previousByMac.TryAdd(mac, device);
            previousByAddress.TryAdd(device.Address, device);
        }

        var matchedPrevious = new HashSet<NetworkScanDevice>(ReferenceEqualityComparer.Instance);
        var newAddresses = new List<string>();
        var ipChanges = new List<NetworkIpChange>();
        foreach (var device in currentDevices)
        {
            NetworkScanDevice? match = null;
            var mac = ReliableMac(device);
            if (mac is not null && previousByMac.TryGetValue(mac, out var byMac))
            {
                match = byMac;
            }
            else if (previousByAddress.TryGetValue(device.Address, out var byAddress))
            {
                match = byAddress;
            }

            if (match is null)
            {
                newAddresses.Add(device.Address);
                continue;
            }

            matchedPrevious.Add(match);
            if (mac is not null && ReliableMac(match) is { } previousMac &&
                string.Equals(mac, previousMac, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(match.Address, device.Address, StringComparison.OrdinalIgnoreCase))
            {
                ipChanges.Add(new NetworkIpChange(mac, match.Address, device.Address));
            }
        }

        var notObserved = previousDevices
            .Where(device => !matchedPrevious.Contains(device))
            .Select(device => device.Address)
            .ToList();

        return new NetworkScanComparison
        {
            NewAddresses = OrderByAddress(newAddresses),
            NotObservedAddresses = OrderByAddress(notObserved),
            IpChanges = ipChanges,
        };
    }

    private static string? ReliableMac(NetworkScanDevice device)
    {
        if (device.IsLocallyAdministered || string.IsNullOrWhiteSpace(device.MacAddress)) return null;
        if (!MacAddress.TryParse(device.MacAddress, out var bytes)) return null;
        if (bytes.Length < 6 || MacAddress.IsLocallyAdministered(bytes)) return null;
        return MacAddress.Format(bytes);
    }

    private static IReadOnlyList<string> OrderByAddress(IEnumerable<string> values) =>
        values.OrderBy(value => IPAddress.TryParse(value, out var address) ? address.GetAddressBytes() : [],
            ByteSequenceComparer.Instance).ToArray();

    private sealed class ByteSequenceComparer : IComparer<byte[]>
    {
        public static readonly ByteSequenceComparer Instance = new();

        public int Compare(byte[]? x, byte[]? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;
            var length = Math.Min(x.Length, y.Length);
            for (var index = 0; index < length; index++)
                if (x[index] != y[index]) return x[index].CompareTo(y[index]);
            return x.Length.CompareTo(y.Length);
        }
    }
}
