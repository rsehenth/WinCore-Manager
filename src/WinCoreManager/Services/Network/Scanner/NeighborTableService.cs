using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Scanner;

public enum NeighborState
{
    Unreachable = 0,
    Incomplete = 1,
    Probe = 2,
    Delay = 3,
    Stale = 4,
    Reachable = 5,
    Permanent = 6,
}

public sealed record NeighborEntry(
    IPAddress Address,
    uint InterfaceIndex,
    NeighborState State,
    string? MacAddress,
    bool IsRouter,
    uint ReachabilityTime)
{
    public bool IsPositive => State is NeighborState.Probe or NeighborState.Delay or NeighborState.Stale
        or NeighborState.Reachable or NeighborState.Permanent;
    public bool IsActivelyReachable => State is NeighborState.Reachable or NeighborState.Permanent;
}

public sealed record NeighborLookupResult(bool Succeeded, NeighborState State, string? MacAddress, bool IsRouter)
{
    public bool IsActivelyReachable => Succeeded && State == NeighborState.Reachable && MacAddress is not null;
}

internal interface INeighborProvider
{
    IReadOnlyList<NeighborEntry> ReadTable();
    NeighborLookupResult Resolve(IPAddress address, uint interfaceIndex, IPAddress? sourceAddress = null);
}

internal interface INeighborNativeApi
{
    uint GetIpNetTable2(int family, out nint table);
    void FreeMibTable(nint table);
    uint ResolveIpNetEntry2(ref NativeNeighborRow row, nint sourceAddress);
    uint SendARP(uint destination, uint source, byte[] macAddress, ref uint length);
}

internal static class NativeNeighborLayout
{
    internal const int RowSize = 88;
    internal const int TableHeaderOffset64 = 8;
    internal const int TableHeaderOffset32 = 8;
    internal const int InterfaceIndexOffset = 28;
    internal const int InterfaceLuidOffset = 32;
    internal const int PhysicalAddressOffset = 40;
    internal const int PhysicalAddressLengthOffset = 72;
    internal const int StateOffset = 76;
    internal const int FlagsOffset = 80;
    internal const int ReachabilityTimeOffset = 84;

    internal static int TableOffset =>
        (int)Marshal.OffsetOf<NativeNeighborTableHeader>(nameof(NativeNeighborTableHeader.FirstRow));
}

[StructLayout(LayoutKind.Explicit, Size = 28)]
internal struct NativeSockaddrInet
{
    [FieldOffset(0)] public ushort Family;
    [FieldOffset(2)] public ushort Port;
    [FieldOffset(4)] public uint Ipv4Address;
    [FieldOffset(8)] public ulong Ipv6AddressLow;
    [FieldOffset(16)] public ulong Ipv6AddressHigh;
    [FieldOffset(24)] public uint ScopeId;

    internal static NativeSockaddrInet FromAddress(IPAddress address)
    {
        var result = new NativeSockaddrInet();
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            result.Family = (ushort)AddressFamily.InterNetwork;
            result.Ipv4Address = BitConverter.ToUInt32(bytes, 0);
        }
        else
        {
            result.Family = (ushort)AddressFamily.InterNetworkV6;
            result.Ipv6AddressLow = BitConverter.ToUInt64(bytes, 0);
            result.Ipv6AddressHigh = BitConverter.ToUInt64(bytes, 8);
            result.ScopeId = (uint)address.ScopeId;
        }
        return result;
    }

    internal readonly IPAddress ToAddress()
    {
        if (Family == (ushort)AddressFamily.InterNetwork)
            return new IPAddress(BitConverter.GetBytes(Ipv4Address));
        if (Family == (ushort)AddressFamily.InterNetworkV6)
        {
            var bytes = new byte[16];
            BitConverter.GetBytes(Ipv6AddressLow).CopyTo(bytes, 0);
            BitConverter.GetBytes(Ipv6AddressHigh).CopyTo(bytes, 8);
            return new IPAddress(bytes, ScopeId);
        }
        return IPAddress.None;
    }
}

[StructLayout(LayoutKind.Explicit, Size = NativeNeighborLayout.RowSize)]
internal struct NativeNeighborRow
{
    [FieldOffset(0)] public NativeSockaddrInet Address;
    [FieldOffset(NativeNeighborLayout.InterfaceIndexOffset)] public uint InterfaceIndex;
    [FieldOffset(NativeNeighborLayout.InterfaceLuidOffset)] public ulong InterfaceLuid;
    [FieldOffset(NativeNeighborLayout.PhysicalAddressOffset)] public ulong PhysicalAddress0;
    [FieldOffset(NativeNeighborLayout.PhysicalAddressOffset + 8)] public ulong PhysicalAddress1;
    [FieldOffset(NativeNeighborLayout.PhysicalAddressOffset + 16)] public ulong PhysicalAddress2;
    [FieldOffset(NativeNeighborLayout.PhysicalAddressOffset + 24)] public ulong PhysicalAddress3;
    [FieldOffset(NativeNeighborLayout.PhysicalAddressLengthOffset)] public uint PhysicalAddressLength;
    [FieldOffset(NativeNeighborLayout.StateOffset)] public uint State;
    [FieldOffset(NativeNeighborLayout.FlagsOffset)] public byte Flags;
    [FieldOffset(NativeNeighborLayout.ReachabilityTimeOffset)] public uint ReachabilityTime;

    internal static NativeNeighborRow Create(IPAddress address, uint interfaceIndex, NeighborState state, byte[]? mac = null, bool isRouter = false)
    {
        var row = new NativeNeighborRow
        {
            Address = NativeSockaddrInet.FromAddress(address),
            InterfaceIndex = interfaceIndex,
            State = (uint)state,
            Flags = (byte)(isRouter ? 0x01 : 0),
        };
        if (mac is not null)
        {
            var buffer = new byte[32];
            var length = Math.Min(mac.Length, 32);
            Array.Copy(mac, buffer, length);
            row.PhysicalAddress0 = BitConverter.ToUInt64(buffer, 0);
            row.PhysicalAddress1 = BitConverter.ToUInt64(buffer, 8);
            row.PhysicalAddress2 = BitConverter.ToUInt64(buffer, 16);
            row.PhysicalAddress3 = BitConverter.ToUInt64(buffer, 24);
            row.PhysicalAddressLength = (uint)length;
        }
        return row;
    }

    internal readonly IPAddress GetAddress() => Address.ToAddress();

    internal readonly string? GetMacAddress()
    {
        var length = (int)Math.Min(PhysicalAddressLength, 32u);
        if (length <= 0) return null;
        var bytes = new byte[32];
        BitConverter.GetBytes(PhysicalAddress0).CopyTo(bytes, 0);
        BitConverter.GetBytes(PhysicalAddress1).CopyTo(bytes, 8);
        BitConverter.GetBytes(PhysicalAddress2).CopyTo(bytes, 16);
        BitConverter.GetBytes(PhysicalAddress3).CopyTo(bytes, 24);
        return MacAddress.Format(bytes.AsSpan(0, length));
    }

    internal readonly NeighborState GetState() => State <= 6 ? (NeighborState)State : NeighborState.Unreachable;

    internal readonly bool GetIsRouter() => (Flags & 0x01) != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeNeighborTableHeader
{
    public uint NumEntries;
    public NativeNeighborRow FirstRow;
}

internal sealed class WindowsNeighborNativeApi : INeighborNativeApi
{
    public uint GetIpNetTable2(int family, out nint table) => NativeMethods.GetIpNetTable2((uint)family, out table);
    public void FreeMibTable(nint table) => NativeMethods.FreeMibTable(table);
    public uint ResolveIpNetEntry2(ref NativeNeighborRow row, nint sourceAddress) =>
        NativeMethods.ResolveIpNetEntry2(ref row, sourceAddress);
    public uint SendARP(uint destination, uint source, byte[] macAddress, ref uint length) =>
        NativeMethods.SendARP(destination, source, macAddress, ref length);

    private static class NativeMethods
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        internal static extern uint GetIpNetTable2(uint family, out nint table);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        internal static extern void FreeMibTable(nint memory);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        internal static extern uint ResolveIpNetEntry2(ref NativeNeighborRow row, nint sourceAddress);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        internal static extern uint SendARP(uint destination, uint source, byte[] macAddress, ref uint length);
    }
}

internal sealed class NeighborTableService : INeighborProvider
{
    private const int AddressFamilyUnspecified = 0;
    private const int MaxReasonableEntries = 65536;
    private readonly INeighborNativeApi _native;

    public NeighborTableService(INeighborNativeApi? native = null) => _native = native ?? new WindowsNeighborNativeApi();

    public IReadOnlyList<NeighborEntry> ReadTable()
    {
        nint table = nint.Zero;
        try
        {
            var result = _native.GetIpNetTable2(AddressFamilyUnspecified, out table);
            if (result != 0 || table == nint.Zero) return [];
            var count = Marshal.ReadInt32(table);
            if (count <= 0 || count > MaxReasonableEntries) return [];

            var entries = new List<NeighborEntry>(Math.Min(count, 1024));
            var offset = NativeNeighborLayout.TableOffset;
            for (var index = 0; index < count; index++)
            {
                var pointer = IntPtr.Add(table, offset + index * NativeNeighborLayout.RowSize);
                var row = Marshal.PtrToStructure<NativeNeighborRow>(pointer);
                var address = row.GetAddress();
                if (address.Equals(IPAddress.None) || (address.AddressFamily != AddressFamily.InterNetwork &&
                    address.AddressFamily != AddressFamily.InterNetworkV6))
                {
                    continue;
                }
                entries.Add(new NeighborEntry(address, row.InterfaceIndex, row.GetState(), row.GetMacAddress(),
                    row.GetIsRouter(), row.ReachabilityTime));
            }
            return entries;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or AccessViolationException)
        {
            DiagnosticTrace.Operation("network.neighbors.read", ex, "neighbor table parse failed");
            return [];
        }
        finally
        {
            if (table != nint.Zero)
            {
                try { _native.FreeMibTable(table); }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                {
                    DiagnosticTrace.Operation("network.neighbors.free", ex, "neighbor table release failed");
                }
            }
        }
    }

    public NeighborLookupResult Resolve(IPAddress address, uint interfaceIndex, IPAddress? sourceAddress = null)
    {
        if (interfaceIndex == 0)
            return new(false, NeighborState.Unreachable, null, false);
        try
        {
            var row = NativeNeighborRow.Create(address, interfaceIndex, NeighborState.Unreachable);
            var result = TryResolveIpNetEntry(ref row);
            if (result == 0)
            {
                var state = row.GetState();
                var mac = row.GetMacAddress();
                if (state is NeighborState.Reachable or NeighborState.Permanent || mac is not null)
                    return new(true, state, mac, row.GetIsRouter());
            }

            // A failed resolution is already a full ARP/NDP attempt. Use legacy ARP only
            // if the newer operation is unavailable, and only with an explicit local address.
            if (result is 50 or 120 && address.AddressFamily == AddressFamily.InterNetwork &&
                sourceAddress is { AddressFamily: AddressFamily.InterNetwork })
            {
                var destination = BitConverter.ToUInt32(address.GetAddressBytes(), 0);
                var source = BitConverter.ToUInt32(sourceAddress.GetAddressBytes(), 0);
                var macBytes = new byte[6];
                uint length = (uint)macBytes.Length;
                var arpResult = _native.SendARP(destination, source, macBytes, ref length);
                if (arpResult == 0 && length == 6)
                {
                    var bytes = macBytes.AsSpan(0, (int)length).ToArray();
                    return new(true, NeighborState.Reachable, MacAddress.Format(bytes), false);
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            DiagnosticTrace.Operation("network.neighbors.resolve", ex, "neighbor resolution unavailable");
        }
        return new(false, NeighborState.Unreachable, null, false);
    }

    private uint TryResolveIpNetEntry(ref NativeNeighborRow row)
    {
        try { return _native.ResolveIpNetEntry2(ref row, nint.Zero); }
        catch (EntryPointNotFoundException) { return 120; }
    }
}
