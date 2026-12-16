using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

internal sealed class FakeAdapterProvider : INetworkAdapterProvider
{
    public List<AdapterInfo> Items { get; set; } = [];
    public int Reads { get; private set; }

    public IReadOnlyList<AdapterInfo> GetAdapters()
    {
        Reads++;
        return Items.ToArray();
    }
}

internal sealed class FakeNeighborProvider : INeighborProvider
{
    public IReadOnlyList<NeighborEntry> Table { get; set; } = [];
    public Func<IPAddress, uint, NeighborLookupResult> Resolver { get; set; } =
        (_, _) => new(false, NeighborState.Unreachable, null, false);
    public int ReadCalls { get; private set; }
    public int ResolveCalls { get; private set; }
    public List<(IPAddress Address, uint InterfaceIndex, IPAddress? SourceAddress)> Resolved { get; } = [];

    public IReadOnlyList<NeighborEntry> ReadTable()
    {
        ReadCalls++;
        return Table;
    }

    public NeighborLookupResult Resolve(IPAddress address, uint interfaceIndex, IPAddress? sourceAddress = null)
    {
        ResolveCalls++;
        lock (Resolved) Resolved.Add((address, interfaceIndex, sourceAddress));
        return Resolver(address, interfaceIndex);
    }
}

internal sealed class FakePingProbe : IHostPingProbe
{
    public Func<IPAddress, int, CancellationToken, Task<PingProbeResult>> Handler { get; set; } =
        (_, _, _) => Task.FromResult(new PingProbeResult(false, null));
    private int _active;
    private int _maxActive;
    private int _calls;
    public int Calls => Volatile.Read(ref _calls);
    public int Active => Volatile.Read(ref _active);
    public int MaxActive => Volatile.Read(ref _maxActive);
    public List<IPAddress> Addresses { get; } = [];

    public async Task<PingProbeResult> ProbeAsync(IPAddress address, int timeoutMs, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        var active = Interlocked.Increment(ref _active);
        int max;
        do max = Volatile.Read(ref _maxActive);
        while (active > max && Interlocked.CompareExchange(ref _maxActive, active, max) != max);
        lock (Addresses) Addresses.Add(address);
        try
        {
            return await Handler(address, timeoutMs, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }
}

internal sealed class FakeTcpProbe : ITcpProbe
{
    public Func<IPAddress, int, int, CancellationToken, Task<ServicePortState>> Handler { get; set; } =
        (_, _, _, _) => Task.FromResult(ServicePortState.NoResponse);
    private int _active;
    private int _maxActive;
    private int _calls;
    public int Calls => Volatile.Read(ref _calls);
    public int Active => Volatile.Read(ref _active);
    public int MaxActive => Volatile.Read(ref _maxActive);
    public List<(IPAddress Address, int Port)> Probed { get; } = [];

    public async Task<ServicePortState> ProbeAsync(IPAddress address, int port, int timeoutMs, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        var active = Interlocked.Increment(ref _active);
        int max;
        do max = Volatile.Read(ref _maxActive);
        while (active > max && Interlocked.CompareExchange(ref _maxActive, active, max) != max);
        lock (Probed) Probed.Add((address, port));
        try
        {
            return await Handler(address, port, timeoutMs, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }
}

internal sealed class FakeHostnameResolver : ILocalHostnameResolver
{
    public Func<IPAddress, CancellationToken, Task<string?>> Handler { get; set; } =
        (_, _) => Task.FromResult<string?>(null);
    public int Calls { get; private set; }
    public List<IPAddress> Addresses { get; } = [];

    public Task<string?> ResolveAsync(IPAddress address, CancellationToken cancellationToken)
    {
        Calls++;
        lock (Addresses) Addresses.Add(address);
        return Handler(address, cancellationToken);
    }
}

internal sealed class FakeNetworkChangeWatcher : INetworkChangeWatcher
{
    public event EventHandler? Changed;
    public int Starts { get; private set; }
    public int Stops { get; private set; }
    public bool Started => Starts > Stops;

    public void Start() => Starts++;
    public void Stop() => Stops++;
    public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
}

internal sealed class FakeNativeNeighborApi : INeighborNativeApi
{
    public Func<int, (uint Result, nint Table)> GetTable { get; set; } = _ => (0, nint.Zero);
    public Action<nint>? OnFree { get; set; }
    public Func<NativeNeighborRow, (uint Result, NativeNeighborRow Row)> Resolve { get; set; } =
        row => (1, row);
    public Func<uint, uint, byte[], uint, (uint Result, byte[] Mac, uint Length)> SendArp { get; set; } =
        (_, _, mac, length) => (1, mac, length);
    public int FreeCalls { get; private set; }
    public nint FreedPointer { get; private set; }
    public int ArpCalls { get; private set; }
    public int ResolveCalls { get; private set; }

    public uint GetIpNetTable2(int family, out nint table)
    {
        var (result, pointer) = GetTable(family);
        table = pointer;
        return result;
    }

    public void FreeMibTable(nint table)
    {
        FreeCalls++;
        FreedPointer = table;
        OnFree?.Invoke(table);
    }

    public uint ResolveIpNetEntry2(ref NativeNeighborRow row, nint sourceAddress)
    {
        ResolveCalls++;
        var (result, updated) = Resolve(row);
        row = updated;
        return result;
    }

    public uint SendARP(uint destination, uint source, byte[] macAddress, ref uint length)
    {
        ArpCalls++;
        var (result, mac, newLength) = SendArp(destination, source, macAddress, length);
        Array.Copy(mac, macAddress, Math.Min(mac.Length, macAddress.Length));
        length = newLength;
        return result;
    }
}

internal static class NetworkTestData
{
    public static AdapterInfo Adapter(
        string id = "adapter-1",
        string name = "Ethernet",
        NetworkAdapterKind kind = NetworkAdapterKind.Ethernet,
        OperationalStatus status = OperationalStatus.Up,
        string? ipv4 = "192.168.1.10",
        int prefix = 24,
        string? gateway = "192.168.1.1",
        string? ipv6 = null,
        int ipv6Prefix = 64,
        int interfaceIndex = 7,
        string? mac = "00:11:22:AA:BB:CC",
        IReadOnlyList<AdapterAddress>? ipv4Addresses = null,
        IReadOnlyList<IPAddress>? gateways = null)
    {
        var v4 = ipv4Addresses ?? (ipv4 is null ? [] : [new AdapterAddress(IPAddress.Parse(ipv4), prefix)]);
        var v6 = ipv6 is null ? [] : new AdapterAddress[] { new(IPAddress.Parse(ipv6), ipv6Prefix) };
        var gatewayList = gateways ?? (gateway is null ? [] : new IPAddress[] { IPAddress.Parse(gateway) });
        return new AdapterInfo
        {
            Id = id,
            Name = name,
            Description = name,
            InterfaceIndex = interfaceIndex,
            InterfaceType = kind switch
            {
                NetworkAdapterKind.Wireless => NetworkInterfaceType.Wireless80211,
                NetworkAdapterKind.Loopback => NetworkInterfaceType.Loopback,
                NetworkAdapterKind.Vpn or NetworkAdapterKind.Tunnel => NetworkInterfaceType.Tunnel,
                _ => NetworkInterfaceType.Ethernet,
            },
            Kind = kind,
            OperationalStatus = status,
            Ipv4Addresses = v4,
            Ipv6Addresses = v6,
            Gateways = gatewayList,
            MacAddress = mac,
        };
    }

    public static NeighborEntry Neighbor(IPAddress address, uint interfaceIndex, NeighborState state,
        string? mac = null, bool router = false) =>
        new(address, interfaceIndex, state, mac, router, 0);

    public static IpScanPlan Plan(AdapterInfo adapter, params string[] addresses)
    {
        var targets = addresses.Select(IPAddress.Parse).ToArray();
        return new IpScanPlan
        {
            Adapter = adapter,
            EffectiveRangeText = targets.Length == 0 ? string.Empty : $"{targets[0]}-{targets[^1]}",
            Targets = targets,
        };
    }

    public static NetworkDiscoveryService Discovery(
        FakeNeighborProvider? neighbors = null,
        FakePingProbe? ping = null,
        FakeTcpProbe? tcp = null,
        FakeHostnameResolver? hostnames = null,
        OuiVendorDatabase? oui = null,
        NetworkSocketGate? gate = null,
        FakeNetworkChangeWatcher? watcher = null) =>
        new(neighbors ?? new FakeNeighborProvider(),
            ping ?? new FakePingProbe(),
            tcp ?? new FakeTcpProbe(),
            hostnames ?? new FakeHostnameResolver(),
            oui ?? OuiVendorDatabase.CreateEmpty(),
            gate ?? new NetworkSocketGate(),
            watcher ?? new FakeNetworkChangeWatcher());

    public static NetworkHistoryStore Store() =>
        new(Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"), "network-scans.json"));

    public static NetworkScannerViewModel Scanner(
        FakeAdapterProvider? providers = null,
        NetworkDiscoveryService? discovery = null,
        FakeNeighborProvider? neighbors = null,
        NetworkOperationGate? gate = null,
        NetworkHistoryStore? history = null) =>
        new(new NetworkAdapterCatalogService(providers ?? new FakeAdapterProvider { Items = [Adapter()] }),
            discovery ?? Discovery(),
            neighbors ?? new FakeNeighborProvider(),
            gate ?? new NetworkOperationGate(),
            history ?? Store());
}
