using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Diagnostics;

public interface INetworkAdapterDetailProvider
{
    Task<AdapterDetailInfo> ReadAsync(AdapterInfo adapter, CancellationToken cancellationToken = default);
}

internal sealed class SystemNetworkAdapterDetailProvider : INetworkAdapterDetailProvider
{
    public Task<AdapterDetailInfo> ReadAsync(AdapterInfo adapter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            NetworkInterface? nic = null;
            try
            {
                nic = NetworkInterface.GetAllNetworkInterfaces()
                    .FirstOrDefault(candidate => string.Equals(candidate.Id, adapter.Id, StringComparison.Ordinal));
            }
            catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
            {
                DiagnosticTrace.Operation("network.details.enumerate", ex, "network interface unavailable");
            }

            var manufacturer = ReadManufacturer(adapter.Id);
            if (nic is null)
                return new AdapterDetailInfo { Adapter = adapter, Manufacturer = manufacturer };

            bool? dhcp = null;
            long? inErrors = null, outErrors = null, inDiscards = null, outDiscards = null;
            try
            {
                var properties = nic.GetIPProperties();
                try
                {
                    var v4 = properties.GetIPv4Properties();
                    if (v4 is not null) dhcp = v4.IsDhcpEnabled;
                }
                catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
                {
                }
                try { _ = properties.GetIPv6Properties(); }
                catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
                {
                }
            }
            catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
            {
                DiagnosticTrace.Operation("network.details.properties", ex, "interface properties unavailable");
            }

            try
            {
                var statistics = nic.GetIPStatistics();
                inErrors = statistics.IncomingPacketsWithErrors;
                outErrors = statistics.OutgoingPacketsWithErrors;
                inDiscards = statistics.IncomingPacketsDiscarded;
                outDiscards = statistics.OutgoingPacketsDiscarded;
            }
            catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
            {
                DiagnosticTrace.Operation("network.details.statistics", ex, "interface statistics unavailable");
            }

            var speeds = ReadNativeLinkSpeeds(adapter.InterfaceIndex);
            long? fallback = nic.Speed > 0 ? nic.Speed : null;
            var tx = speeds?.Transmit ?? fallback;
            var rx = speeds?.Receive ?? fallback;
            var wifi = adapter.Kind == NetworkAdapterKind.Wireless ? ReadWifi(adapter) : null;

            return new AdapterDetailInfo
            {
                Adapter = adapter,
                Manufacturer = manufacturer,
                DhcpEnabled = dhcp,
                TransmitLinkSpeedBps = tx,
                ReceiveLinkSpeedBps = rx,
                IncomingErrors = inErrors,
                OutgoingErrors = outErrors,
                IncomingDiscards = inDiscards,
                OutgoingDiscards = outDiscards,
                Wifi = wifi,
            };
        }, cancellationToken);
    }

    private static string? ReadManufacturer(string adapterId)
    {
        if (string.IsNullOrWhiteSpace(adapterId)) return null;
        var normalizedId = adapterId.Trim('{', '}');
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}");
            if (classKey is null) return null;
            foreach (var name in classKey.GetSubKeyNames())
            {
                try
                {
                    using var subKey = classKey.OpenSubKey(name);
                    if (subKey is null) continue;
                    var instanceId = subKey.GetValue("NetCfgInstanceId") as string;
                    if (!string.Equals(instanceId?.Trim('{', '}'), normalizedId, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var manufacturer = subKey.GetValue("Manufacturer") as string;
                    if (!string.IsNullOrWhiteSpace(manufacturer))
                        return TextSanitizer.Clean(manufacturer, 160);
                }
                catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            DiagnosticTrace.Operation("network.details.manufacturer", ex, "adapter manufacturer unavailable");
        }
        return null;
    }

    private static (long? Transmit, long? Receive)? ReadNativeLinkSpeeds(int interfaceIndex)
    {
        if (interfaceIndex <= 0) return null;
        try
        {
            var row = new NativeMibIfRow2 { InterfaceIndex = (uint)interfaceIndex };
            if (NativeIfEntry.GetIfEntry2(ref row) != 0) return null;
            long? tx = row.TransmitLinkSpeed is > 0 and <= long.MaxValue ? (long)row.TransmitLinkSpeed : null;
            long? rx = row.ReceiveLinkSpeed is > 0 and <= long.MaxValue ? (long)row.ReceiveLinkSpeed : null;
            return tx is null && rx is null ? null : (tx, rx);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            DiagnosticTrace.Operation("network.details.linkspeed", ex, "link speed unavailable");
            return null;
        }
    }

    private static WifiInfo? ReadWifi(AdapterInfo adapter)
    {
        try { return NativeWifi.TryRead(adapter); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            DiagnosticTrace.Operation("network.details.wifi", ex, "Wi-Fi information unavailable");
            return null;
        }
    }
}

[StructLayout(LayoutKind.Explicit, Size = 1352)]
internal struct NativeMibIfRow2
{
    [FieldOffset(0)] public ulong InterfaceLuid;
    [FieldOffset(8)] public uint InterfaceIndex;
    [FieldOffset(1192)] public ulong TransmitLinkSpeed;
    [FieldOffset(1200)] public ulong ReceiveLinkSpeed;
}

internal static class NativeIfEntry
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    internal static extern uint GetIfEntry2(ref NativeMibIfRow2 row);
}

internal static class NativeWifi
{
    private const uint ClientVersion = 2;
    private const int OpcodeCurrentConnection = 7;
    private const int OpcodeChannelNumber = 8;
    private const int InterfaceInfoSize = 532;
    private const int InterfaceInfoListHeader = 8;
    private const int ConnectionAttributesSize = 604;
    private const int StateConnected = 1;
    private const int StateAdhocNetworkFormed = 2;
    private const int PhyTypeOffset = 568;
    private const int SignalQualityOffset = 576;

    internal static WifiInfo? TryRead(AdapterInfo adapter)
    {
        var handle = IntPtr.Zero;
        nint interfaceList = nint.Zero;
        nint connectionData = nint.Zero;
        nint channelData = nint.Zero;
        try
        {
            if (WlanOpenHandle(ClientVersion, nint.Zero, out _, out handle) != 0) return null;
            if (WlanEnumInterfaces(handle, nint.Zero, out interfaceList) != 0 || interfaceList == nint.Zero) return null;

            var count = Marshal.ReadInt32(interfaceList, 0);
            if (count is <= 0 or > 128) return null;
            Guid? match = null;
            var idIsGuid = Guid.TryParse(adapter.Id, out var adapterGuid);
            for (var index = 0; index < count; index++)
            {
                var item = nint.Add(interfaceList, InterfaceInfoListHeader + index * InterfaceInfoSize);
                var bytes = new byte[16];
                Marshal.Copy(item, bytes, 0, 16);
                var guid = new Guid(bytes);
                if (idIsGuid && guid == adapterGuid)
                {
                    match = guid;
                    break;
                }
                var description = Marshal.PtrToStringUni(nint.Add(item, 16), 256)?.TrimEnd('\0');
                if (!idIsGuid && !string.IsNullOrWhiteSpace(description) &&
                    (string.Equals(description, adapter.Description, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(description, adapter.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    match = guid;
                    break;
                }
            }
            if (match is not { } interfaceGuid) return null;

            if (WlanQueryInterface(handle, ref interfaceGuid, OpcodeCurrentConnection, nint.Zero,
                    out var connectionSize, out connectionData, out _) != 0 ||
                connectionData == nint.Zero || connectionSize < ConnectionAttributesSize)
                return null;

            var state = Marshal.ReadInt32(connectionData, 0);
            if (state is not (StateConnected or StateAdhocNetworkFormed)) return null;
            var phyType = Marshal.ReadInt32(connectionData, PhyTypeOffset);
            var signalQuality = Marshal.ReadInt32(connectionData, SignalQualityOffset);
            if (signalQuality is < 0 or > 100) return null;

            int? channel = null;
            if (WlanQueryInterface(handle, ref interfaceGuid, OpcodeChannelNumber, nint.Zero,
                    out var channelSize, out channelData, out _) == 0 &&
                channelData != nint.Zero && channelSize >= sizeof(uint))
            {
                var value = (int)Marshal.ReadInt32(channelData, 0);
                if (value is >= 1 and <= 233) channel = value;
            }

            var standard = MapStandard(phyType);
            return new WifiInfo(signalQuality, FrequencyMHz(channel, phyType), channel, standard);
        }
        finally
        {
            if (connectionData != nint.Zero) WlanFreeMemory(connectionData);
            if (channelData != nint.Zero) WlanFreeMemory(channelData);
            if (interfaceList != nint.Zero) WlanFreeMemory(interfaceList);
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, nint.Zero);
        }
    }

    internal static WifiStandard MapStandard(int phyType) => phyType switch
    {
        4 => WifiStandard.Dot11A,
        5 => WifiStandard.Dot11B,
        6 => WifiStandard.Dot11G,
        7 => WifiStandard.Dot11N,
        8 => WifiStandard.Dot11Ac,
        9 => WifiStandard.Dot11Ad,
        10 => WifiStandard.Dot11Ax,
        11 => WifiStandard.Dot11Be,
        1 or 2 or 3 => WifiStandard.Legacy80211,
        _ => WifiStandard.Unknown,
    };

    internal static int? FrequencyMHz(int? channel, int phyType)
    {
        if (channel is not { } value) return null;
        var standard = MapStandard(phyType);
        if (standard is WifiStandard.Dot11A or WifiStandard.Dot11Ac)
            return value is >= 32 and <= 177 ? 5000 + 5 * value : null;
        if (standard is WifiStandard.Dot11B or WifiStandard.Dot11G or WifiStandard.Legacy80211)
            return value switch
            {
                >= 1 and <= 13 => 2407 + 5 * value,
                14 => 2484,
                _ => null,
            };
        if (standard == WifiStandard.Dot11N)
            return value switch
            {
                >= 1 and <= 13 => 2407 + 5 * value,
                14 => 2484,
                >= 32 and <= 177 => 5000 + 5 * value,
                _ => null,
            };
        return null;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wlanapi.dll", ExactSpelling = true)]
    private static extern uint WlanOpenHandle(uint clientVersion, nint reserved, out uint negotiatedVersion, out nint clientHandle);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wlanapi.dll", ExactSpelling = true)]
    private static extern uint WlanCloseHandle(nint clientHandle, nint reserved);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wlanapi.dll", ExactSpelling = true)]
    private static extern uint WlanEnumInterfaces(nint clientHandle, nint reserved, out nint interfaceList);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wlanapi.dll", ExactSpelling = true)]
    private static extern uint WlanQueryInterface(nint clientHandle, ref Guid interfaceGuid, int opcode, nint reserved,
        out int dataSize, out nint data, out int opcodeValue);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wlanapi.dll", ExactSpelling = true)]
    private static extern void WlanFreeMemory(nint memory);
}
