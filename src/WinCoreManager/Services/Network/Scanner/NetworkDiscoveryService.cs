using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Scanner;

internal sealed class NetworkDiscoveryService
{
    private readonly INeighborProvider _neighbors;
    private readonly IHostPingProbe _ping;
    private readonly ITcpProbe _tcp;
    private readonly ILocalHostnameResolver _hostnames;
    private readonly OuiVendorDatabase _oui;
    private readonly NetworkSocketGate _sockets;
    private readonly INetworkChangeWatcher _watcher;

    public NetworkDiscoveryService(
        INeighborProvider neighbors,
        IHostPingProbe ping,
        ITcpProbe tcp,
        ILocalHostnameResolver hostnames,
        OuiVendorDatabase oui,
        NetworkSocketGate sockets,
        INetworkChangeWatcher watcher)
    {
        _neighbors = neighbors;
        _ping = ping;
        _tcp = tcp;
        _hostnames = hostnames;
        _oui = oui;
        _sockets = sockets;
        _watcher = watcher;
    }

    public async Task<NetworkScanResult> ScanAsync(
        IpScanPlan plan,
        NetworkScanOptions options,
        Action<NetworkScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        if (!plan.IsSuccess || plan.Adapter is not { } adapter)
        {
            return new NetworkScanResult
            {
                Outcome = ScanOutcome.Failed,
                AbortReason = ScanAbortReason.FatalError,
                StartedAt = started,
                FinishedAt = DateTimeOffset.UtcNow,
            };
        }

        var targets = plan.Targets;
        var total = targets.Count;
        var results = new HostResult?[total];
        var completed = 0;
        var failed = 0;
        var networkChanged = 0;
        var fatal = 0;
        var stopwatch = Stopwatch.StartNew();
        CancellationTokenSource? linked = null;
        var watcherHandler = new EventHandler((_, _) =>
        {
            Interlocked.Exchange(ref networkChanged, 1);
            try { linked?.Cancel(); }
            catch (ObjectDisposedException) { }
        });

        IReadOnlyList<NeighborEntry> table;
        using (await _sockets.AcquireAsync(cancellationToken).ConfigureAwait(false))
            table = ReadNeighborTableSafe();

        var initialNeighbors = new Dictionary<IPAddress, NeighborEntry>(IPAddressComparer.ByBytes);
        foreach (var entry in table)
        {
            var index = adapter.InterfaceIndexFor(entry.Address.AddressFamily);
            if (index > 0 && entry.InterfaceIndex == (uint)index)
                initialNeighbors[entry.Address] = entry;
        }

        var allowL2 = !adapter.IsVpn && !adapter.IsLoopback;
        try
        {
            using var duration = new CancellationTokenSource(
                options.MaxDuration > TimeSpan.Zero ? options.MaxDuration : TimeSpan.FromMinutes(3));
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, duration.Token);
            _watcher.Changed += watcherHandler;
            _watcher.Start();
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = options.EffectiveWorkers,
                CancellationToken = linked.Token,
            };
            try
            {
                await Parallel.ForEachAsync(Enumerable.Range(0, total), parallelOptions, async (index, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    var target = targets[index];
                    HostResult? observation = null;
                    try
                    {
                        observation = await ProbeHostAsync(adapter, target, initialNeighbors, allowL2, options, token)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        Interlocked.Increment(ref failed);
                        DiagnosticTrace.Operation("network.scan.host", ex, "host probe failed");
                        observation = new HostResult
                        {
                            Address = target,
                            State = DiscoveryState.NoResponse,
                            Method = DiscoveryMethod.None,
                            EvidenceType = DiscoveryEvidenceType.None,
                            EvidenceFreshness = DiscoveryEvidenceFreshness.None,
                            IsSelf = IsAdapterAddress(adapter, target),
                            IsGateway = IsGatewayAddress(adapter, target),
                            ProbeFailed = true,
                        };
                    }
                    results[index] = observation;
                    var done = Interlocked.Increment(ref completed);
                    progress?.Invoke(new NetworkScanProgress(done, total, observation, stopwatch.Elapsed));
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref fatal, 1);
                DiagnosticTrace.Operation("network.scan", ex, "scan loop failed");
            }
            finally
            {
                _watcher.Changed -= watcherHandler;
                _watcher.Stop();
            }

            stopwatch.Stop();
            var userCancelled = cancellationToken.IsCancellationRequested;
            var wasNetworkChanged = Volatile.Read(ref networkChanged) != 0;
            var timedOut = duration.IsCancellationRequested && !userCancelled && !wasNetworkChanged;
            ScanOutcome outcome;
            ScanAbortReason reason;
            if (Volatile.Read(ref fatal) != 0)
            {
                outcome = ScanOutcome.Failed;
                reason = ScanAbortReason.FatalError;
            }
            else if (wasNetworkChanged)
            {
                outcome = ScanOutcome.NetworkChanged;
                reason = ScanAbortReason.NetworkChanged;
            }
            else if (timedOut)
            {
                outcome = ScanOutcome.PartialFailure;
                reason = ScanAbortReason.TimeLimit;
            }
            else if (userCancelled)
            {
                outcome = ScanOutcome.Cancelled;
                reason = ScanAbortReason.UserCancelled;
            }
            else if (failed > 0)
            {
                outcome = total > 0 && failed >= total ? ScanOutcome.Failed : ScanOutcome.PartialFailure;
                reason = outcome == ScanOutcome.Failed ? ScanAbortReason.FatalError : ScanAbortReason.None;
            }
            else
            {
                outcome = ScanOutcome.Completed;
                reason = ScanAbortReason.None;
            }

            var hosts = new List<HostResult>(completed);
            for (var index = 0; index < results.Length; index++)
                if (results[index] is { } host) hosts.Add(host);

            return new NetworkScanResult
            {
                Hosts = hosts,
                Outcome = outcome,
                AbortReason = reason,
                Completed = completed,
                Total = total,
                StartedAt = started,
                FinishedAt = DateTimeOffset.UtcNow,
                FailedHostCount = failed,
            };
        }
        finally
        {
            _watcher.Changed -= watcherHandler;
            _watcher.Stop();
            linked?.Dispose();
            stopwatch.Stop();
        }
    }

    private IReadOnlyList<NeighborEntry> ReadNeighborTableSafe()
    {
        try
        {
            return _neighbors.ReadTable() ?? [];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.neighbors", ex, "neighbor table unavailable");
            return [];
        }
    }

    private async Task<HostResult> ProbeHostAsync(
        AdapterInfo adapter,
        IPAddress target,
        IReadOnlyDictionary<IPAddress, NeighborEntry> initialNeighbors,
        bool allowL2,
        NetworkScanOptions options,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var isSelf = IsAdapterAddress(adapter, target);
        var isGateway = IsGatewayAddress(adapter, target);
        initialNeighbors.TryGetValue(target, out var cached);
        var state = DiscoveryState.NoResponse;
        var method = DiscoveryMethod.None;
        var evidenceType = DiscoveryEvidenceType.None;
        var freshness = DiscoveryEvidenceFreshness.None;
        double? latency = null;
        var fresh = false;
        string? mac = null;
        var source = SelectSourceAddress(adapter, target);
        var interfaceIndex = adapter.InterfaceIndexFor(target.AddressFamily);

        if (!isSelf)
        using (await _sockets.AcquireAsync(cancellationToken).ConfigureAwait(false))
        {
            var ping = await _ping.ProbeAsync(target, source, options.EffectiveIcmpTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (ping.Succeeded)
            {
                state = DiscoveryState.Detected;
                method = DiscoveryMethod.Icmp;
                evidenceType = DiscoveryEvidenceType.IcmpEcho;
                freshness = DiscoveryEvidenceFreshness.CurrentOperation;
                latency = ping.RoundtripMs;
                fresh = true;
            }
        }
        cancellationToken.ThrowIfCancellationRequested();

        NeighborLookupResult? resolved = null;
        if (fresh && cached is { State: NeighborState.Reachable, MacAddress: not null })
            mac = cached.MacAddress;
        if (allowL2 && interfaceIndex > 0 && !isSelf && mac is null)
        {
            using (await _sockets.AcquireAsync(cancellationToken).ConfigureAwait(false))
                resolved = _neighbors.Resolve(target, (uint)interfaceIndex, source);
            cancellationToken.ThrowIfCancellationRequested();
            if (resolved is not null)
            {
                if (resolved.MacAddress is not null) mac = resolved.MacAddress;
                if (resolved.IsActivelyReachable && !fresh)
                {
                    state = DiscoveryState.Detected;
                    method = target.AddressFamily == AddressFamily.InterNetworkV6
                        ? DiscoveryMethod.Ndp
                        : DiscoveryMethod.Arp;
                    evidenceType = target.AddressFamily == AddressFamily.InterNetworkV6
                        ? DiscoveryEvidenceType.NdpResolution
                        : DiscoveryEvidenceType.ArpResolution;
                    freshness = DiscoveryEvidenceFreshness.CurrentOperation;
                    fresh = true;
                }
            }
        }

        if (!fresh && resolved is { Succeeded: true, MacAddress: not null, State:
                NeighborState.Stale or NeighborState.Probe or NeighborState.Delay or NeighborState.Permanent })
        {
            state = DiscoveryState.Inconclusive;
            method = DiscoveryMethod.NeighborTable;
            evidenceType = DiscoveryEvidenceType.NeighborCache;
            freshness = DiscoveryEvidenceFreshness.Cached;
        }

        if (cached is { IsPositive: true, MacAddress: not null })
        {
            if (!fresh && mac is null) mac = cached.MacAddress;
            if (!fresh)
            {
                state = DiscoveryState.Inconclusive;
                method = DiscoveryMethod.NeighborTable;
                evidenceType = DiscoveryEvidenceType.NeighborCache;
                freshness = DiscoveryEvidenceFreshness.Cached;
            }
        }

        if (isSelf && !fresh)
        {
            state = DiscoveryState.Detected;
            method = DiscoveryMethod.Local;
            evidenceType = DiscoveryEvidenceType.LocalAdapter;
            freshness = DiscoveryEvidenceFreshness.CurrentOperation;
            fresh = true;
        }
        if (isSelf) mac = adapter.MacAddress;

        var services = Array.Empty<ServiceProbeResult>();
        var webPort = (int?)null;
        var webHttps = false;
        if (options.CheckCommonPorts)
        {
            var ports = options.CommonPorts.Where(port => port is > 0 and <= 65535).Distinct().Take(8).ToArray();
            var tasks = ports.Select(port => ProbePortAsync(target, source, port, options, cancellationToken)).ToArray();
            services = await Task.WhenAll(tasks).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!fresh && services.Any(service => service.State is ServicePortState.Open or ServicePortState.Refused))
            {
                state = DiscoveryState.Detected;
                method = DiscoveryMethod.Tcp;
                evidenceType = DiscoveryEvidenceType.TcpConnect;
                freshness = DiscoveryEvidenceFreshness.CurrentOperation;
                fresh = true;
            }
            if (services.FirstOrDefault(service => service.Port == 443 && service.State == ServicePortState.Open) is not null)
            {
                webPort = 443;
                webHttps = true;
            }
            else if (services.FirstOrDefault(service => service.Port == 80 && service.State == ServicePortState.Open) is not null)
            {
                webPort = 80;
            }
        }

        var hostname = isSelf ? LocalHostnameResolver.CleanHostname(Environment.MachineName) : null;
        if (hostname is null && state == DiscoveryState.Detected)
        {
            using (await _sockets.AcquireAsync(cancellationToken).ConfigureAwait(false))
                hostname = await SafeResolveHostnameAsync(target, source, interfaceIndex, cancellationToken).ConfigureAwait(false);
        }

        var vendor = (string?)null;
        var locallyAdministered = false;
        if (mac is not null && MacAddress.TryParse(mac, out var macBytes))
        {
            mac = MacAddress.Format(macBytes);
            locallyAdministered = MacAddress.IsLocallyAdministered(macBytes);
            if (!locallyAdministered) vendor = _oui.Lookup(macBytes);
        }
        else
        {
            mac = null;
        }

        return new HostResult
        {
            Address = target,
            Hostname = hostname,
            MacAddress = mac,
            IsLocallyAdministered = locallyAdministered,
            Vendor = vendor,
            LatencyMs = latency,
            State = state,
            Method = method,
            EvidenceType = evidenceType,
            EvidenceFreshness = freshness,
            IsGateway = isGateway,
            IsSelf = isSelf,
            Services = services.OrderBy(service => service.Port).ToArray(),
            WebPort = webPort,
            WebUsesHttps = webHttps,
        };
    }

    private async Task<ServiceProbeResult> ProbePortAsync(IPAddress target, IPAddress? source, int port, NetworkScanOptions options,
        CancellationToken cancellationToken)
    {
        try
        {
            using (await _sockets.AcquireAsync(cancellationToken).ConfigureAwait(false))
            {
                var state = await _tcp.ProbeAsync(target, source, port, options.EffectiveProbeTimeout, cancellationToken)
                    .ConfigureAwait(false);
                return new ServiceProbeResult(port, state);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException)
        {
            return new ServiceProbeResult(port, ServicePortState.NoResponse);
        }
    }

    private async Task<string?> SafeResolveHostnameAsync(IPAddress target, IPAddress? source, int interfaceIndex, CancellationToken cancellationToken)
    {
        try
        {
            return LocalHostnameResolver.CleanHostname(
                await _hostnames.ResolveAsync(target, source, interfaceIndex, cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private static IPAddress? SelectSourceAddress(AdapterInfo adapter, IPAddress target)
    {
        if (target.AddressFamily == AddressFamily.InterNetwork)
            return adapter.Ipv4Addresses.FirstOrDefault(candidate => SameSubnet(candidate, target))?.Address;

        var routeSource = LocalHostnameResolver.LocalSourceFor(target);
        return routeSource is not null && adapter.Ipv6Addresses.Any(candidate =>
            SameAddress(candidate.Address, routeSource)) &&
            (!routeSource.IsIPv6LinkLocal || routeSource.ScopeId == adapter.InterfaceIndexFor(target.AddressFamily))
            ? routeSource : null;
    }

    private static bool SameSubnet(AdapterAddress local, IPAddress target)
    {
        if (target.AddressFamily != AddressFamily.InterNetwork) return false;
        if (local.PrefixLength is < 0 or > 32) return false;
        var mask = local.PrefixLength == 0 ? 0u : uint.MaxValue << (32 - local.PrefixLength);
        var a = BinaryPrimitives.ReadUInt32BigEndian(local.Address.GetAddressBytes());
        var b = BinaryPrimitives.ReadUInt32BigEndian(target.GetAddressBytes());
        return (a & mask) == (b & mask);
    }

    private static bool IsAdapterAddress(AdapterInfo adapter, IPAddress target) =>
        adapter.Ipv4Addresses.Any(address => SameAddress(address.Address, target)) ||
        adapter.Ipv6Addresses.Any(address => SameAddress(address.Address, target));

    private static bool IsGatewayAddress(AdapterInfo adapter, IPAddress target) =>
        adapter.Gateways.Any(address => SameAddress(address, target));

    private static bool SameAddress(IPAddress first, IPAddress second) =>
        first.AddressFamily == second.AddressFamily &&
        first.GetAddressBytes().AsSpan().SequenceEqual(second.GetAddressBytes());
}
