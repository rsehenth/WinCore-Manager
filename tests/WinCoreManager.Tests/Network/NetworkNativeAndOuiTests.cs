using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Scanner;

namespace WinCoreManager.Tests;

public class NetworkNativeAndOuiTests
{
    [Fact]
    public void Native_neighbor_structs_match_windows_x64_layout()
    {
        Assert.Equal(28, Marshal.SizeOf<NativeSockaddrInet>());
        Assert.Equal(88, Marshal.SizeOf<NativeNeighborRow>());
        Assert.Equal(NativeNeighborLayout.InterfaceIndexOffset,
            (int)Marshal.OffsetOf<NativeNeighborRow>(nameof(NativeNeighborRow.InterfaceIndex)));
        Assert.Equal(NativeNeighborLayout.InterfaceLuidOffset,
            (int)Marshal.OffsetOf<NativeNeighborRow>(nameof(NativeNeighborRow.InterfaceLuid)));
        Assert.Equal(NativeNeighborLayout.PhysicalAddressOffset,
            (int)Marshal.OffsetOf<NativeNeighborRow>(nameof(NativeNeighborRow.PhysicalAddress0)));
        Assert.Equal(NativeNeighborLayout.PhysicalAddressLengthOffset,
            (int)Marshal.OffsetOf<NativeNeighborRow>(nameof(NativeNeighborRow.PhysicalAddressLength)));
        Assert.Equal(NativeNeighborLayout.StateOffset,
            (int)Marshal.OffsetOf<NativeNeighborRow>(nameof(NativeNeighborRow.State)));
        Assert.Equal(NativeNeighborLayout.FlagsOffset,
            (int)Marshal.OffsetOf<NativeNeighborRow>(nameof(NativeNeighborRow.Flags)));
        Assert.Equal(NativeNeighborLayout.ReachabilityTimeOffset,
            (int)Marshal.OffsetOf<NativeNeighborRow>(nameof(NativeNeighborRow.ReachabilityTime)));
        Assert.Equal(NativeNeighborLayout.TableOffset,
            (int)Marshal.OffsetOf<NativeNeighborTableHeader>(nameof(NativeNeighborTableHeader.FirstRow)));
        Assert.Equal(8, NativeNeighborLayout.TableOffset);
    }

    [Fact]
    public void Native_neighbor_row_roundtrips_ipv4_ipv6_mac_and_router_flag()
    {
        var mac = new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44, 0x66 };
        var ipv4 = NativeNeighborRow.Create(IPAddress.Parse("192.168.1.20"), 12, NeighborState.Reachable, mac, isRouter: true);
        Assert.Equal(IPAddress.Parse("192.168.1.20"), ipv4.GetAddress());
        Assert.Equal("00:11:22:33:44:66", ipv4.GetMacAddress());
        Assert.Equal(NeighborState.Reachable, ipv4.GetState());
        Assert.True(ipv4.GetIsRouter());
        Assert.Equal(12u, ipv4.InterfaceIndex);

        var address = IPAddress.Parse("fe80::1234%7");
        var ipv6 = NativeNeighborRow.Create(address, 7, NeighborState.Stale, mac);
        var roundTripped = ipv6.GetAddress();
        Assert.Equal(AddressFamily.InterNetworkV6, roundTripped.AddressFamily);
        Assert.Equal(address.GetAddressBytes(), roundTripped.GetAddressBytes());
        Assert.Equal(7, roundTripped.ScopeId);
        Assert.Equal(NeighborState.Stale, ipv6.GetState());
    }

    [Fact]
    public void Neighbor_table_parser_reads_rows_and_always_frees_native_memory()
    {
        var row1 = NativeNeighborRow.Create(IPAddress.Parse("192.168.1.1"), 5, NeighborState.Reachable,
            new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44, 0x55 }, isRouter: true);
        var row2 = NativeNeighborRow.Create(IPAddress.Parse("fe80::2%5"), 5, NeighborState.Stale,
            new byte[] { 0x02, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE });
        var header = NativeNeighborLayout.TableOffset;
        var pointer = Marshal.AllocHGlobal(header + 2 * NativeNeighborLayout.RowSize);
        for (var index = 0; index < header + 2 * NativeNeighborLayout.RowSize; index++) Marshal.WriteByte(pointer, index, 0);
        Marshal.WriteInt32(pointer, 0, 2);
        Marshal.StructureToPtr(row1, IntPtr.Add(pointer, header), false);
        Marshal.StructureToPtr(row2, IntPtr.Add(pointer, header + NativeNeighborLayout.RowSize), false);
        var native = new FakeNativeNeighborApi
        {
            GetTable = _ => (0, pointer),
            OnFree = Marshal.FreeHGlobal,
        };
        var service = new NeighborTableService(native);

        var entries = service.ReadTable();

        Assert.Equal(2, entries.Count);
        Assert.Equal(IPAddress.Parse("192.168.1.1"), entries[0].Address);
        Assert.Equal(NeighborState.Reachable, entries[0].State);
        Assert.True(entries[0].IsRouter);
        Assert.Equal("00:11:22:33:44:55", entries[0].MacAddress);
        Assert.Equal(5u, entries[0].InterfaceIndex);
        Assert.Equal(AddressFamily.InterNetworkV6, entries[1].Address.AddressFamily);
        Assert.Equal("02:AA:BB:CC:DD:EE", entries[1].MacAddress);
        Assert.Equal(1, native.FreeCalls);
        Assert.Equal(pointer, native.FreedPointer);
    }

    [Fact]
    public void Neighbor_table_parser_frees_on_empty_oversized_and_error_results()
    {
        foreach (var count in new[] { 0, 70000 })
        {
            var pointer = Marshal.AllocHGlobal(8);
            Marshal.WriteInt32(pointer, 0, count);
            var native = new FakeNativeNeighborApi
            {
                GetTable = _ => (0, pointer),
                OnFree = Marshal.FreeHGlobal,
            };
            var entries = new NeighborTableService(native).ReadTable();
            Assert.Empty(entries);
            Assert.Equal(1, native.FreeCalls);
        }

        var errorNative = new FakeNativeNeighborApi { GetTable = _ => (5, nint.Zero) };
        Assert.Empty(new NeighborTableService(errorNative).ReadTable());
        Assert.Equal(0, errorNative.FreeCalls);
    }

    [Fact]
    public void Resolve_uses_native_resolution_and_sendarp_fallback_for_ipv4_only()
    {
        var reachableMac = new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44, 0x55 };
        var native = new FakeNativeNeighborApi
        {
            Resolve = row => (0, NativeNeighborRow.Create(row.GetAddress(), row.InterfaceIndex,
                NeighborState.Reachable, reachableMac, true)),
        };
        var result = new NeighborTableService(native).Resolve(IPAddress.Parse("192.168.1.5"), 9);
        Assert.True(result.Succeeded);
        Assert.True(result.IsActivelyReachable);
        Assert.Equal("00:11:22:33:44:55", result.MacAddress);
        Assert.True(result.IsRouter);
        Assert.Equal(0, native.ArpCalls);

        var arpMac = new byte[] { 0x00, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE };
        uint arpSource = 0;
        var fallback = new FakeNativeNeighborApi
        {
            Resolve = row => (50, row),
            SendArp = (_, source, _, _) => { arpSource = source; return (0, arpMac, 6); },
        };
        var sourceAddress = IPAddress.Parse("192.168.1.10");
        var arpResult = new NeighborTableService(fallback).Resolve(IPAddress.Parse("192.168.1.6"), 9, sourceAddress);
        Assert.True(arpResult.Succeeded);
        Assert.True(arpResult.IsActivelyReachable);
        Assert.Equal("00:AA:BB:CC:DD:EE", arpResult.MacAddress);
        Assert.Equal(1, fallback.ArpCalls);
        Assert.Equal(BitConverter.ToUInt32(sourceAddress.GetAddressBytes(), 0), arpSource);

        var noSource = new FakeNativeNeighborApi
        {
            Resolve = row => (50, row),
            SendArp = (_, _, _, _) => (0, arpMac, 6),
        };
        var noSourceResult = new NeighborTableService(noSource).Resolve(IPAddress.Parse("192.168.1.6"), 9);
        Assert.False(noSourceResult.Succeeded);
        Assert.Equal(0, noSource.ArpCalls);

        var unknownInterface = new FakeNativeNeighborApi
        {
            Resolve = row => (0, row),
            SendArp = (_, _, _, _) => (0, arpMac, 6),
        };
        var unknownResult = new NeighborTableService(unknownInterface)
            .Resolve(IPAddress.Parse("192.168.1.6"), 0, sourceAddress);
        Assert.False(unknownResult.Succeeded);
        Assert.Equal(0, unknownInterface.ResolveCalls);
        Assert.Equal(0, unknownInterface.ArpCalls);

        var ipv6Fallback = new FakeNativeNeighborApi
        {
            Resolve = row => (50, row),
            SendArp = (_, _, _, _) => (0, arpMac, 6),
        };
        var ipv6Result = new NeighborTableService(ipv6Fallback).Resolve(IPAddress.Parse("fe80::2%7"), 7);
        Assert.False(ipv6Result.Succeeded);
        Assert.Equal(0, ipv6Fallback.ArpCalls);

        var noResponse = new FakeNativeNeighborApi { Resolve = row => (67, row) };
        Assert.False(new NeighborTableService(noResponse).Resolve(IPAddress.Parse("192.168.1.6"), 9, sourceAddress).Succeeded);
        Assert.Equal(0, noResponse.ArpCalls);
    }

    [Fact]
    public void Native_neighbor_table_can_be_read_without_elevation()
    {
        var entries = new NeighborTableService().ReadTable();
        Assert.NotNull(entries);
    }

    [Fact]
    public void Oui_database_supports_ma_l_ma_m_and_ma_s_with_longest_prefix_match()
    {
        var database = OuiVendorDatabase.Parse(
        [
            "# comment",
            "",
            "00:11:22\tBase Vendor",
            "00:11:22:3\tMAM Vendor",
            "00-11-22-33-4\tMAS Vendor",
            "invalid\tIgnored",
        ]);

        Assert.Equal(3, database.Count);
        Assert.Equal("MAS Vendor", database.Lookup(new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44, 0x55 }));
        Assert.Equal("MAM Vendor", database.Lookup(new byte[] { 0x00, 0x11, 0x22, 0x35, 0x44, 0x55 }));
        Assert.Equal("Base Vendor", database.Lookup(new byte[] { 0x00, 0x11, 0x22, 0x45, 0x44, 0x55 }));
        Assert.Null(database.Lookup(new byte[] { 0x00, 0x11, 0x23, 0x45, 0x44, 0x55 }));
        Assert.Null(database.Lookup(new byte[] { 0x02, 0x11, 0x22, 0x33, 0x44, 0x55 }));
        Assert.Null(database.Lookup(new byte[] { 0x00, 0x11 }));
        var published = OuiVendorDatabase.CreateDefault();
        Assert.Equal(52_480, published.Count);
        Assert.Contains("Cisco", published.Lookup(new byte[] { 0, 0, 0x0c, 0x33, 0x44, 0x55 }), StringComparison.OrdinalIgnoreCase);
        Assert.Null(published.Lookup(new byte[] { 0x02, 0, 0x0c, 0x33, 0x44, 0x55 }));
        Assert.Null(published.Lookup(new byte[] { 0x01, 0, 0x0c, 0x33, 0x44, 0x55 }));
    }

    [Theory]
    [InlineData("00:11:22:33:44:55", true, false, "00:11:22:33:44:55")]
    [InlineData("00-11-22-33-44-55", true, false, "00:11:22:33:44:55")]
    [InlineData("001122334455", true, false, "00:11:22:33:44:55")]
    [InlineData("02:11:22:33:44:55", true, true, "02:11:22:33:44:55")]
    [InlineData("zz:11:22:33:44:55", false, false, "")]
    public void Mac_address_parser_and_laa_detection(string input, bool parsed, bool locallyAdministered, string expectedFormat)
    {
        Assert.Equal(parsed, MacAddress.TryParse(input, out var bytes));
        if (!parsed) return;
        Assert.Equal(expectedFormat, MacAddress.Format(bytes));
        Assert.Equal(locallyAdministered, MacAddress.IsLocallyAdministered(bytes));
    }
}
