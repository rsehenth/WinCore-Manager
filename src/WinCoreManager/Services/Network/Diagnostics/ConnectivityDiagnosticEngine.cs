// Independent connectivity checks and multiple-evidence classification informed by NETworkManager (GPL-3.0,
// commit 7ce8a82032ee9106399d9c899d0a8113f9b332f0). See distribution/licenses/NOTICE-NETworkManager.md.
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Scanner;

namespace WinCoreManager.Services.Network.Diagnostics;

internal sealed class ConnectivityDiagnosticOptions
{
    public const int MaxSamples = 20;

    public int SampleCount { get; init; } = 8;
    public int SampleIntervalMs { get; init; } = 250;
    public int TimeoutMs { get; init; } = 1000;
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromSeconds(30);
    public IPAddress Ipv4Anchor { get; init; } = IPAddress.Parse("1.1.1.1");
    public IPAddress Ipv6Anchor { get; init; } = IPAddress.Parse("2606:4700:4700::1111");
    public string DnsHost { get; init; } = "www.msftconnecttest.com";
    // www.msftconnecttest.com serves only an Akamai certificate over HTTPS (SEC_E_WRONG_PRINCIPAL), so it always failed.
    // This endpoint has a valid certificate, returns an empty 204 and is independent of the 1.1.1.1 ICMP/TCP anchor.
    public Uri HttpsUri { get; init; } = new("https://www.google.com/generate_204");
    public int TcpPort { get; init; } = 443;
    public int InterruptionThreshold { get; init; } = 2;
}

internal sealed class ConnectivityDiagnosticEngine
{
    private readonly INetworkOperationGate _gate;
    private readonly IHostPingProbe _ping;
    private readonly ITcpProbe _tcp;
    private readonly IExternalHttpsProbe _https;
    private readonly IDnsResolutionProbe _dns;
    private readonly INetworkChangeWatcher _watcher;
    private readonly NetworkSocketGate _sockets;
    private readonly IDiagnosticClock _clock;

    internal ConnectivityDiagnosticEngine(
        INetworkOperationGate gate,
        IHostPingProbe ping,
        ITcpProbe tcp,
        IExternalHttpsProbe https,
        IDnsResolutionProbe dns,
        INetworkChangeWatcher watcher,
        NetworkSocketGate sockets,
        IDiagnosticClock? clock = null)
    {
        _gate = gate;
        _ping = ping;
        _tcp = tcp;
        _https = https;
        _dns = dns;
        _watcher = watcher;
        _sockets = sockets;
        _clock = clock ?? SystemDiagnosticClock.Instance;
    }

    public async Task<ConnectivityDiagnosticResult> RunAsync(AdapterInfo adapter,
        ConnectivityDiagnosticOptions? options = null,
        IProgress<ConnectivityDiagnosticProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        options ??= new ConnectivityDiagnosticOptions();
        var sampleCount = Math.Clamp(options.SampleCount, 1, ConnectivityDiagnosticOptions.MaxSamples);
        var interval = TimeSpan.FromMilliseconds(Math.Clamp(options.SampleIntervalMs, 0, 5000));
        var timeoutMs = Math.Clamp(options.TimeoutMs, 100, 5000);
        var threshold = Math.Clamp(options.InterruptionThreshold, 1, 10);
        var maxDuration = options.MaxDuration <= TimeSpan.Zero
            ? TimeSpan.FromSeconds(30)
            : options.MaxDuration > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : options.MaxDuration;

        var lease = _gate.TryAcquire(DiagnosticOperations.Connectivity);
        if (lease is null)
        {
            return new ConnectivityDiagnosticResult
            {
                AdapterId = adapter.Id,
                AdapterName = adapter.Name,
                AdapterAddress = adapter.PrimaryIpv4Text ?? adapter.PrimaryIpv6Text ?? string.Empty,
                At = _clock.UtcNow,
                State = DiagnosticRunState.Busy,
                Reason = "NetworkOperationBusy",
                Checks = [new DiagnosticCheck(DiagnosticCheckKind.Adapter, DiagnosticCheckState.Skipped,
                    "Network.Diagnostics.Check.Busy")],
            };
        }

        var checks = new List<DiagnosticCheck>();
        var samples = new List<LatencySample>();
        var state = DiagnosticRunState.Completed;
        string? reason = null;
        var startedAt = _clock.UtcNow;
        var adapterUp = false;
        var hasIp = false;
        IPAddress? primaryAnchor = null;
        var stopwatch = Stopwatch.StartNew();
        var networkChanged = 0;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = linked.Token;
        var handler = new EventHandler((_, _) =>
        {
            Interlocked.Exchange(ref networkChanged, 1);
            try { linked.Cancel(); }
            catch (ObjectDisposedException) { }
        });

        void Report(int completed, double? lastRtt) =>
            progress?.Report(new ConnectivityDiagnosticProgress(state, checks.ToArray(), completed, sampleCount, lastRtt));

        _watcher.Changed += handler;
        try
        {
            _watcher.Start();
            Report(0, null);

            adapterUp = adapter.IsUp;
            checks.Add(new DiagnosticCheck(
                DiagnosticCheckKind.Adapter,
                adapterUp ? DiagnosticCheckState.Passed : DiagnosticCheckState.Failed,
                adapterUp ? "Network.Diagnostics.Check.AdapterUp" : "Network.Diagnostics.Check.AdapterDown",
                adapter.Name,
                Evidence: DiagnosticCheckEvidence.AdapterState));

            var hasIpv4 = adapter.Ipv4Addresses.Any(address =>
                address.Address.AddressFamily == AddressFamily.InterNetwork &&
                !IPAddress.IsLoopback(address.Address) && !address.Address.Equals(IPAddress.Any));
            var hasIpv6 = adapter.Ipv6Addresses.Any(address =>
                address.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                !IPAddress.IsLoopback(address.Address) && !address.Address.Equals(IPAddress.IPv6Any) &&
                !address.Address.IsIPv6LinkLocal);
            var hasLinkLocalIpv6 = adapter.Ipv6Addresses.Any(address =>
                address.Address.AddressFamily == AddressFamily.InterNetworkV6 && address.Address.IsIPv6LinkLocal);
            hasIp = hasIpv4 || hasIpv6 || hasLinkLocalIpv6;

            checks.Add(new DiagnosticCheck(
                DiagnosticCheckKind.IpConfiguration,
                hasIp ? DiagnosticCheckState.Passed : DiagnosticCheckState.Failed,
                hasIp ? "Network.Diagnostics.Check.IpValid" : "Network.Diagnostics.Check.IpInvalid",
                adapter.PrimaryIpv4Text ?? adapter.PrimaryIpv6Text ?? adapter.Name,
                Evidence: DiagnosticCheckEvidence.IpConfiguration));

            primaryAnchor = hasIpv4 ? options.Ipv4Anchor : options.Ipv6Anchor;

            if (!adapterUp || !hasIp)
            {
                checks.Add(Skipped(DiagnosticCheckKind.Gateway));
                checks.Add(Skipped(DiagnosticCheckKind.Ipv4Connectivity));
                checks.Add(Skipped(DiagnosticCheckKind.Ipv6Connectivity));
                checks.Add(Skipped(DiagnosticCheckKind.DnsResolution));
                checks.Add(Skipped(DiagnosticCheckKind.HttpsConnectivity));
            }
            else
            {
                await ProbeGatewayAsync(adapter, timeoutMs, token, checks).ConfigureAwait(false);
                await ProbeIpv4Async(options, timeoutMs, token, checks, hasIpv4).ConfigureAwait(false);
                await ProbeIpv6Async(options, timeoutMs, token, checks, hasIpv6, hasLinkLocalIpv6).ConfigureAwait(false);
                await ProbeDnsAsync(options, token, checks).ConfigureAwait(false);
                await ProbeHttpsAsync(options, token, checks).ConfigureAwait(false);

                for (var index = 0; index < sampleCount; index++)
                {
                    token.ThrowIfCancellationRequested();
                    if (_clock.UtcNow - startedAt >= maxDuration)
                    {
                        reason = "TimeLimit";
                        break;
                    }

                    var ping = await ProbePingAsync(primaryAnchor, timeoutMs, token).ConfigureAwait(false);
                    samples.Add(new LatencySample(_clock.UtcNow, ping.Succeeded ? ping.RoundtripMs : null));
                    Report(samples.Count, ping.Succeeded ? ping.RoundtripMs : null);
                    if (index < sampleCount - 1 && _clock.UtcNow - startedAt + interval < maxDuration)
                        await _clock.DelayAsync(interval, token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                state = DiagnosticRunState.Cancelled;
                reason = "UserCancelled";
            }
            else if (Volatile.Read(ref networkChanged) != 0)
            {
                state = DiagnosticRunState.Cancelled;
                reason = "NetworkChanged";
            }
            else
            {
                state = DiagnosticRunState.Cancelled;
                reason = "Cancelled";
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.diagnostics.connectivity", ex, "connectivity diagnostic failed");
            state = DiagnosticRunState.Failed;
            reason = "UnexpectedError";
        }
        finally
        {
            _watcher.Changed -= handler;
            _watcher.Stop();
            stopwatch.Stop();
            lease.Dispose();
        }

        var summary = LatencyMetrics.Summarize(samples);
        var interruptions = LatencyMetrics.FindInterruptions(
            samples.Select(sample => (sample.At, sample.Succeeded)).ToArray(), threshold).Count;

        return new ConnectivityDiagnosticResult
        {
            AdapterId = adapter.Id,
            AdapterName = adapter.Name,
            AdapterAddress = adapter.PrimaryIpv4Text ?? adapter.PrimaryIpv6Text ?? string.Empty,
            At = startedAt,
            State = state,
            Reason = reason,
            Checks = checks.ToArray(),
            Latency = summary,
            PrimaryTarget = adapterUp && hasIp && primaryAnchor is not null ? primaryAnchor.ToString() : null,
            Interruptions = interruptions,
            Elapsed = stopwatch.Elapsed,
            InterfaceAttributionLimited = true,
        };
    }

    private static DiagnosticCheck Skipped(DiagnosticCheckKind kind) =>
        new(kind, DiagnosticCheckState.Skipped, "Network.Diagnostics.Check.Skipped");

    private async Task ProbeGatewayAsync(AdapterInfo adapter, int timeoutMs, CancellationToken token,
        List<DiagnosticCheck> checks)
    {
        if (adapter.Gateways.Count == 0)
        {
            checks.Add(new DiagnosticCheck(DiagnosticCheckKind.Gateway, DiagnosticCheckState.Skipped,
                "Network.Diagnostics.Check.GatewayNotConfigured"));
            return;
        }
        var gateway = adapter.Gateways[0];
        var ping = await ProbePingAsync(gateway, timeoutMs, token).ConfigureAwait(false);
        checks.Add(ping.Succeeded
            ? new DiagnosticCheck(DiagnosticCheckKind.Gateway, DiagnosticCheckState.Passed,
                "Network.Diagnostics.Check.GatewayReachable", gateway.ToString(), ping.RoundtripMs,
                DiagnosticCheckEvidence.Icmp)
            : new DiagnosticCheck(DiagnosticCheckKind.Gateway, DiagnosticCheckState.Warning,
                "Network.Diagnostics.Check.GatewayNoIcmp", gateway.ToString(), null,
                DiagnosticCheckEvidence.Icmp));
    }

    private async Task ProbeIpv4Async(ConnectivityDiagnosticOptions options, int timeoutMs, CancellationToken token,
        List<DiagnosticCheck> checks, bool hasIpv4)
    {
        if (!hasIpv4)
        {
            checks.Add(new DiagnosticCheck(DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Skipped,
                "Network.Diagnostics.Check.Ipv4NotConfigured"));
            return;
        }
        var anchor = options.Ipv4Anchor;
        var ping = await ProbePingAsync(anchor, timeoutMs, token).ConfigureAwait(false);
        if (ping.Succeeded)
        {
            checks.Add(new DiagnosticCheck(DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Passed,
                "Network.Diagnostics.Check.Ipv4Reachable", anchor.ToString(), ping.RoundtripMs,
                DiagnosticCheckEvidence.Icmp));
            return;
        }
        var tcp = await ProbeTcpAsync(anchor, options.TcpPort, timeoutMs, token).ConfigureAwait(false);
        checks.Add(tcp is ServicePortState.Open or ServicePortState.Refused
            ? new DiagnosticCheck(DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Passed,
                "Network.Diagnostics.Check.Ipv4ReachableTcpFallback", anchor.ToString(), null,
                DiagnosticCheckEvidence.Tcp)
            : new DiagnosticCheck(DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Failed,
                "Network.Diagnostics.Check.Ipv4Unreachable", anchor.ToString(), null,
                DiagnosticCheckEvidence.IcmpOrTcp));
    }

    private async Task ProbeIpv6Async(ConnectivityDiagnosticOptions options, int timeoutMs, CancellationToken token,
        List<DiagnosticCheck> checks, bool hasGlobalIpv6, bool hasLinkLocalIpv6)
    {
        if (!hasGlobalIpv6)
        {
            checks.Add(new DiagnosticCheck(DiagnosticCheckKind.Ipv6Connectivity, DiagnosticCheckState.Skipped,
                hasLinkLocalIpv6
                    ? "Network.Diagnostics.Check.Ipv6LocalOnly"
                    : "Network.Diagnostics.Check.Ipv6NotConfigured"));
            return;
        }
        var anchor = options.Ipv6Anchor;
        var ping = await ProbePingAsync(anchor, timeoutMs, token).ConfigureAwait(false);
        if (ping.Succeeded)
        {
            checks.Add(new DiagnosticCheck(DiagnosticCheckKind.Ipv6Connectivity, DiagnosticCheckState.Passed,
                "Network.Diagnostics.Check.Ipv6Reachable", anchor.ToString(), ping.RoundtripMs,
                DiagnosticCheckEvidence.Icmp));
            return;
        }
        var tcp = await ProbeTcpAsync(anchor, options.TcpPort, timeoutMs, token).ConfigureAwait(false);
        checks.Add(tcp is ServicePortState.Open or ServicePortState.Refused
            ? new DiagnosticCheck(DiagnosticCheckKind.Ipv6Connectivity, DiagnosticCheckState.Passed,
                "Network.Diagnostics.Check.Ipv6ReachableTcpFallback", anchor.ToString(), null,
                DiagnosticCheckEvidence.Tcp)
            : new DiagnosticCheck(DiagnosticCheckKind.Ipv6Connectivity, DiagnosticCheckState.Failed,
                "Network.Diagnostics.Check.Ipv6Unreachable", anchor.ToString(), null,
                DiagnosticCheckEvidence.IcmpOrTcp));
    }

    private async Task ProbeDnsAsync(ConnectivityDiagnosticOptions options, CancellationToken token,
        List<DiagnosticCheck> checks)
    {
        var result = await _dns.ResolveAsync(options.DnsHost, token).ConfigureAwait(false);
        checks.Add(result.Succeeded
            ? new DiagnosticCheck(DiagnosticCheckKind.DnsResolution, DiagnosticCheckState.Passed,
                "Network.Diagnostics.Check.DnsResolved",
                $"{options.DnsHost} ({result.Addresses[0]})", result.ElapsedMs,
                DiagnosticCheckEvidence.Dns)
            : new DiagnosticCheck(DiagnosticCheckKind.DnsResolution, DiagnosticCheckState.Failed,
                "Network.Diagnostics.Check.DnsFailed", options.DnsHost, result.ElapsedMs,
                DiagnosticCheckEvidence.Dns));
    }

    private async Task ProbeHttpsAsync(ConnectivityDiagnosticOptions options, CancellationToken token,
        List<DiagnosticCheck> checks)
    {
        var result = await _https.ProbeAsync(options.HttpsUri, token).ConfigureAwait(false);
        checks.Add(result.Succeeded
            ? new DiagnosticCheck(DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Passed,
                "Network.Diagnostics.Check.HttpsReachable", options.HttpsUri.Host, result.ElapsedMs,
                DiagnosticCheckEvidence.Https)
            : new DiagnosticCheck(DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Failed,
                "Network.Diagnostics.Check.HttpsFailed", options.HttpsUri.Host, result.ElapsedMs,
                DiagnosticCheckEvidence.Https));
    }

    private async Task<PingProbeResult> ProbePingAsync(IPAddress address, int timeoutMs, CancellationToken token)
    {
        using (await _sockets.AcquireAsync(token).ConfigureAwait(false))
            return await _ping.ProbeAsync(address, timeoutMs, token).ConfigureAwait(false);
    }

    private async Task<ServicePortState> ProbeTcpAsync(IPAddress address, int port, int timeoutMs, CancellationToken token)
    {
        using (await _sockets.AcquireAsync(token).ConfigureAwait(false))
            return await _tcp.ProbeAsync(address, port, timeoutMs, token).ConfigureAwait(false);
    }
}
