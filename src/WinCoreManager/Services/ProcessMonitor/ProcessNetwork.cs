using System.Diagnostics;
using System.Runtime.InteropServices;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Services.ProcessMonitor;

internal readonly record struct InterfaceOctets(ulong Received, ulong Sent);

internal sealed record NetworkCounters(long Stamp, ReadingState State, Dictionary<ulong, InterfaceOctets> Interfaces)
{
    internal (double Received, double Sent)? RateFrom(NetworkCounters? previous)
    {
        if (State != ReadingState.Available || previous is not { State: ReadingState.Available } ||
            Interfaces.Count != previous.Interfaces.Count) return null;

        var seconds = Stopwatch.GetElapsedTime(previous.Stamp, Stamp).TotalSeconds;
        if (seconds is < 0.25 or > 10) return null;
        double received = 0, sent = 0;
        foreach (var (id, current) in Interfaces)
        {
            if (!previous.Interfaces.TryGetValue(id, out var old) ||
                current.Received < old.Received || current.Sent < old.Sent) return null;
            received += current.Received - old.Received;
            sent += current.Sent - old.Sent;
        }
        return (received / seconds, sent / seconds);
    }
}

internal static class ProcessNetwork
{
    internal static unsafe NetworkCounters Read()
    {
        var stamp = Stopwatch.GetTimestamp();
        if (GetIfTable2(out var table) != 0 || table == 0) return new(stamp, ReadingState.Error, []);
        try
        {
            var count = *(uint*)table;
            if (count > 4096) return new(stamp, ReadingState.Error, []);
            var rows = (InterfaceRow*)((byte*)table + Marshal.OffsetOf<InterfaceTable>(nameof(InterfaceTable.First)).ToInt32());
            var interfaces = new Dictionary<ulong, InterfaceOctets>();
            var hasHardware = false;
            for (var index = 0; index < count; index++)
            {
                ref readonly var row = ref rows[index];
                // Report traffic crossing hardware interfaces once, beneath VPN/virtual/filter layers.
                if ((row.Flags & 3) != 1) continue;
                hasHardware = true;
                if (row.OperStatus == 1 && !interfaces.TryAdd(row.Luid, new(row.InOctets, row.OutOctets)))
                    return new(stamp, ReadingState.Error, []);
            }
            return new(stamp, hasHardware ? ReadingState.Available : ReadingState.Unsupported, interfaces);
        }
        finally { FreeMibTable(table); }
    }

    // Native NETIOAPI layout, including padding before the first MIB_IF_ROW2.
    [StructLayout(LayoutKind.Sequential)]
    private struct InterfaceTable
    {
        public uint Count;
        public InterfaceRow First;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct InterfaceRow
    {
        public ulong Luid;
        public uint Index;
        public Guid InterfaceGuid;
        public fixed char Names[2 * 257];
        public uint PhysicalAddressLength;
        public fixed byte Addresses[2 * 32];
        public fixed uint InterfaceMetadata[7];
        public byte Flags;
        public uint OperStatus, AdminStatus, MediaConnectState;
        public Guid NetworkGuid;
        public uint ConnectionType;
        public ulong TransmitLinkSpeed, ReceiveLinkSpeed;
        public ulong InOctets;
        public fixed ulong InDetails[8];
        public ulong OutOctets;
        public fixed ulong OutDetails[8];
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetIfTable2(out nint table);
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern void FreeMibTable(nint table);
}
