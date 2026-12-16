using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.Network.Scanner;

namespace WinCoreManager.Tests.Network.Diagnostics;

public class MonitorTracerouteSummaryTests
{
    private static StabilityMonitorEngine CreateMonitor(NetworkOperationGate? gate = null, FakePingProbe? ping = null,
        FakeNetworkChangeWatcher? watcher = null, NetworkSocketGate? sockets = null, FakeDiagnosticClock? clock = null) =>
        new(gate ?? new NetworkOperationGate(),
            ping ?? new FakePingProbe(),
            watcher ?? new FakeNetworkChangeWatcher(),
            sockets ?? new NetworkSocketGate(8),
            clock ?? new FakeDiagnosticClock());

    [Fact]
    public async Task Monitor_computes_loss_jitter_interruptions_and_progress()
    {
        var adapter = NetworkTestData.Adapter();
        var primaryValues = new double?[] { 10, null, null, 20, 30 };
        var tick = -1;
        var lastTick = -1;
        var ping = new FakePingProbe
        {
            Handler = (address, _, _) =>
            {
                var currentTick = 0;
                lock (primaryValues)
                {
                    if (address.Equals(IPAddress.Parse("1.1.1.1")))
                    {
                        tick++;
                        lastTick = tick;
                        currentTick = tick;
                        var value = tick < primaryValues.Length ? primaryValues[tick] : 30;
                        return Task.FromResult(new PingProbeResult(value is not null, value));
                    }
                    currentTick = lastTick;
                }
                var gatewaySuccess = currentTick is not (1 or 2);
                return Task.FromResult(new PingProbeResult(gatewaySuccess, gatewaySuccess ? 1.0 : null));
            },
        };
        var clock = new FakeDiagnosticClock();
        var progress = new ConcurrentQueue<StabilityMonitorProgress>();
        var engine = CreateMonitor(ping: ping, clock: clock);
        var options = new StabilityMonitorOptions
        {
            Mode = MonitoringMode.Quick,
            Duration = TimeSpan.FromMilliseconds(100),
            Interval = TimeSpan.FromMilliseconds(20),
            TimeoutMs = 200,
            Targets = [IPAddress.Parse("1.1.1.1"), IPAddress.Parse("192.168.1.1")],
            InterruptionThreshold = 2,
        };

        var result = await engine.RunAsync(adapter, options, new InlineProgress<StabilityMonitorProgress>(progress.Enqueue));

        Assert.Equal(StabilityMonitorStatus.Completed, result.Status);
        Assert.Equal(5, result.Samples.Count);
        Assert.Equal(5, result.Latency.Sent);
        Assert.Equal(3, result.Latency.Received);
        Assert.Equal(40, result.LossPercent!.Value, 3);
        Assert.Equal(10, result.JitterMs!.Value, 3);
        Assert.Equal(1, result.Interruptions);
        Assert.Equal(2, result.InterruptionDetails[0].SampleCount);
        Assert.Equal(2, result.FailedTicks);
        Assert.Equal(TimeSpan.FromMilliseconds(100), result.PlannedDuration);
        Assert.True(result.Elapsed > TimeSpan.Zero);
        Assert.NotEmpty(progress);
        Assert.Equal(5, progress.Last().Samples);
        Assert.True(result.InterfaceAttributionLimited);
    }

    [Fact]
    public async Task Monitor_cancellation_returns_partial_samples_without_throwing()
    {
        var adapter = NetworkTestData.Adapter();
        using var cts = new CancellationTokenSource();
        var calls = 0;
        var ping = new FakePingProbe
        {
            Handler = (_, _, _) =>
            {
                var call = Interlocked.Increment(ref calls);
                if (call >= 3) cts.Cancel();
                return Task.FromResult(new PingProbeResult(true, 5 + call));
            },
        };
        var engine = CreateMonitor(ping: ping, clock: new FakeDiagnosticClock());
        var options = new StabilityMonitorOptions
        {
            Duration = TimeSpan.FromSeconds(5),
            Interval = TimeSpan.FromMilliseconds(10),
            Targets = [IPAddress.Parse("1.1.1.1")],
        };

        var result = await engine.RunAsync(adapter, options, cancellationToken: cts.Token);

        Assert.Equal(StabilityMonitorStatus.Cancelled, result.Status);
        Assert.Equal("UserCancelled", result.Reason);
        Assert.True(result.IsPartial);
        Assert.InRange(result.Samples.Count, 1, 4);
        Assert.NotEmpty(result.Samples);
    }

    [Fact]
    public async Task Monitor_respects_modes_target_limits_and_missing_targets()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        foreach (var (mode, expected) in new[]
                 {
                     (MonitoringMode.Quick, TimeSpan.FromSeconds(30)),
                     (MonitoringMode.Complete, TimeSpan.FromSeconds(60)),
                     (MonitoringMode.Extended, TimeSpan.FromMinutes(5)),
                 })
        {
            var options = StabilityMonitorOptions.ForMode(mode, NetworkTestData.Adapter(
                ipv4: "192.168.1.10", ipv6: "2001:db8::10", gateway: "192.168.1.1"));
            Assert.Equal(expected, options.Duration);
            Assert.True(options.Targets.Count <= StabilityMonitorOptions.MaxTargets);
        }

        var noTargets = NetworkTestData.Adapter(ipv4: null, ipv6: null, gateway: null, ipv4Addresses: [], gateways: []);
        var result = await CreateMonitor(clock: new FakeDiagnosticClock()).RunAsync(noTargets,
            new StabilityMonitorOptions
            {
                Duration = TimeSpan.FromMilliseconds(50),
                Interval = TimeSpan.FromMilliseconds(10),
                Targets = [],
            });
        Assert.Equal(StabilityMonitorStatus.Failed, result.Status);
        Assert.Equal("NoTargets", result.Reason);
        Assert.Equal(now.Date, new FakeDiagnosticClock().UtcNow.Date);
    }

    [Fact]
    public async Task Monitor_busy_when_shared_gate_is_held()
    {
        var gate = new NetworkOperationGate();
        var engine = CreateMonitor(gate: gate);
        using var lease = gate.TryAcquire("dns.benchmark");
        var result = await engine.RunAsync(NetworkTestData.Adapter(), new StabilityMonitorOptions
        {
            Duration = TimeSpan.FromMilliseconds(50),
            Interval = TimeSpan.FromMilliseconds(10),
            Targets = [IPAddress.Parse("1.1.1.1")],
        });
        Assert.Equal(StabilityMonitorStatus.Busy, result.Status);
        Assert.Equal("NetworkOperationBusy", result.Reason);
    }

    private static TracerouteEngine CreateTraceroute(NetworkOperationGate? gate = null,
        FakeTracerouteProbe? probe = null, FakeTracerouteResolver? resolver = null, FakeDiagnosticClock? clock = null) =>
        new(gate ?? new NetworkOperationGate(),
            probe ?? new FakeTracerouteProbe(),
            resolver ?? new FakeTracerouteResolver(),
            clock ?? new FakeDiagnosticClock());

    [Fact]
    public async Task Traceroute_reports_hops_timeout_without_treating_it_as_route_failure()
    {
        var probe = new FakeTracerouteProbe
        {
            Handler = (_, ttl, _, _) => Task.FromResult(ttl switch
            {
                1 => new TracerouteProbeReply(TracerouteHopStatus.TtlExpired, "192.168.1.1", 1.5),
                2 => new TracerouteProbeReply(TracerouteHopStatus.Timeout, null, null),
                3 => new TracerouteProbeReply(TracerouteHopStatus.Reply, "203.0.113.10", 15.0),
                _ => new TracerouteProbeReply(TracerouteHopStatus.Timeout, null, null),
            }),
        };
        var engine = CreateTraceroute(probe: probe);
        var progress = new List<TracerouteProgress>();

        var result = await engine.RunAsync("203.0.113.10", new TracerouteDiagnosticOptions
        {
            MaxHops = 5,
            ProbesPerHop = 2,
            TimeoutMs = 200,
            MaxDuration = TimeSpan.FromSeconds(30),
        }, new InlineProgress<TracerouteProgress>(progress.Add));

        Assert.Equal(TracerouteResultStatus.DestinationReached, result.Status);
        Assert.True(result.IsConclusive);
        Assert.Equal("203.0.113.10", result.ResolvedAddress);
        Assert.Equal(3, result.Hops.Count);
        Assert.Equal(TracerouteHopStatus.TtlExpired, result.Hops[0].Status);
        Assert.Equal("192.168.1.1", result.Hops[0].Address);
        Assert.Equal(TracerouteHopStatus.Timeout, result.Hops[1].Status);
        Assert.Null(result.Hops[1].Address);
        Assert.Equal(TracerouteHopStatus.Reply, result.Hops[2].Status);
        Assert.Equal(6, probe.Calls);
        Assert.NotEmpty(progress);
    }

    [Fact]
    public async Task Traceroute_reports_unreachable_max_hops_cancel_and_resolution_failure()
    {
        var unreachable = new FakeTracerouteProbe
        {
            Handler = (_, _, _, _) => Task.FromResult(new TracerouteProbeReply(
                TracerouteHopStatus.Unreachable, "192.168.1.1", null)),
        };
        var unreachableResult = await CreateTraceroute(probe: unreachable).RunAsync("203.0.113.10",
            new TracerouteDiagnosticOptions { MaxHops = 4, ProbesPerHop = 1 });
        Assert.Equal(TracerouteResultStatus.Unreachable, unreachableResult.Status);
        Assert.True(unreachableResult.IsConclusive);

        var ttlOnly = new FakeTracerouteProbe
        {
            Handler = (_, ttl, _, _) => Task.FromResult(new TracerouteProbeReply(
                TracerouteHopStatus.TtlExpired, $"10.0.0.{ttl}", 2)),
        };
        var maxHopsResult = await CreateTraceroute(probe: ttlOnly).RunAsync("203.0.113.10",
            new TracerouteDiagnosticOptions { MaxHops = 2, ProbesPerHop = 1 });
        Assert.Equal(TracerouteResultStatus.MaxHopsReached, maxHopsResult.Status);
        Assert.False(maxHopsResult.IsConclusive);
        Assert.Equal(2, maxHopsResult.Hops.Count);
        var findings = DiagnosticSummaryBuilder.Build(null, null, null, maxHopsResult, null,
            CultureInfo.GetCultureInfo("en-US"));
        Assert.Contains(findings, finding => finding.Code == "TracerouteInconclusive");

        var resolver = new FakeTracerouteResolver { Result = null };
        var failed = await CreateTraceroute(resolver: resolver).RunAsync("203.0.113.10");
        Assert.Equal(TracerouteResultStatus.ResolutionFailed, failed.Status);
        Assert.Equal("TargetResolutionFailed", failed.Reason);

        var invalid = await CreateTraceroute(resolver: resolver).RunAsync("bad target");
        Assert.Equal(TracerouteResultStatus.ResolutionFailed, invalid.Status);
        Assert.Equal("InvalidTarget", invalid.Reason);

        using var cts = new CancellationTokenSource();
        var cancelProbe = new FakeTracerouteProbe
        {
            Handler = (_, ttl, _, _) =>
            {
                if (ttl >= 2) cts.Cancel();
                return Task.FromResult(new TracerouteProbeReply(TracerouteHopStatus.TtlExpired, $"10.0.0.{ttl}", 2));
            },
        };
        var cancelled = await CreateTraceroute(probe: cancelProbe).RunAsync("203.0.113.10",
            new TracerouteDiagnosticOptions { MaxHops = 5, ProbesPerHop = 1 }, cancellationToken: cts.Token);
        Assert.Equal(TracerouteResultStatus.Cancelled, cancelled.Status);
        Assert.True(cancelled.Hops.Count < 5);
    }

    [Fact]
    public async Task Traceroute_is_busy_when_the_shared_network_gate_is_held()
    {
        var gate = new NetworkOperationGate();
        using var lease = gate.TryAcquire("network.benchmark");
        var probe = new FakeTracerouteProbe();
        var result = await CreateTraceroute(gate: gate, probe: probe).RunAsync("203.0.113.10");
        Assert.Equal(TracerouteResultStatus.Busy, result.Status);
        Assert.Equal("NetworkOperationBusy", result.Reason);
        Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public async Task Traceroute_enforces_time_limit()
    {
        var clock = new FakeDiagnosticClock();
        var probe = new FakeTracerouteProbe
        {
            Handler = (_, ttl, _, _) =>
            {
                if (ttl == 1) clock.Advance(TimeSpan.FromSeconds(70));
                return Task.FromResult(new TracerouteProbeReply(TracerouteHopStatus.TtlExpired, $"10.0.0.{ttl}", 1));
            },
        };
        var result = await CreateTraceroute(probe: probe, clock: clock).RunAsync("203.0.113.10",
            new TracerouteDiagnosticOptions { MaxHops = 10, ProbesPerHop = 1, MaxDuration = TimeSpan.FromSeconds(60) });
        Assert.Equal(TracerouteResultStatus.TimeLimit, result.Status);
        Assert.False(result.IsConclusive);
        Assert.Single(result.Hops);
    }

    [Fact]
    public void Summary_builder_reports_required_evidence_without_blame_and_speed_link_limits()
    {
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        var adapter = NetworkTestData.Adapter(kind: NetworkAdapterKind.Ethernet, ipv4: "192.168.1.10");
        var detail = new AdapterDetailInfo
        {
            Adapter = adapter,
            ReceiveLinkSpeedBps = 100_000_000,
            TransmitLinkSpeedBps = 100_000_000,
        };
        var connectivity = new ConnectivityDiagnosticResult
        {
            AdapterId = adapter.Id,
            AdapterName = adapter.Name,
            AdapterAddress = "192.168.1.10",
            Checks =
            [
                new DiagnosticCheck(DiagnosticCheckKind.Adapter, DiagnosticCheckState.Passed,
                    "Network.Diagnostics.Check.AdapterUp"),
                new DiagnosticCheck(DiagnosticCheckKind.IpConfiguration, DiagnosticCheckState.Passed,
                    "Network.Diagnostics.Check.IpValid"),
                new DiagnosticCheck(DiagnosticCheckKind.Gateway, DiagnosticCheckState.Warning,
                    "Network.Diagnostics.Check.GatewayNoIcmp", "192.168.1.1", Evidence: DiagnosticCheckEvidence.Icmp),
                new DiagnosticCheck(DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Failed,
                    "Network.Diagnostics.Check.Ipv4Unreachable", "1.1.1.1", Evidence: DiagnosticCheckEvidence.IcmpOrTcp),
                new DiagnosticCheck(DiagnosticCheckKind.Ipv6Connectivity, DiagnosticCheckState.Skipped,
                    "Network.Diagnostics.Check.Ipv6NotConfigured"),
                new DiagnosticCheck(DiagnosticCheckKind.DnsResolution, DiagnosticCheckState.Failed,
                    "Network.Diagnostics.Check.DnsFailed", "probe.invalid"),
                new DiagnosticCheck(DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Passed,
                    "Network.Diagnostics.Check.HttpsReachable", "probe.invalid", 12),
            ],
            Latency = new LatencySummary(8, 6, 25, 40, 120, 150, 260, 35),
        };
        var monitor = new StabilityMonitorResult
        {
            Status = StabilityMonitorStatus.Cancelled,
            LossPercent = 12.5,
            JitterMs = 45,
            Interruptions = 2,
            Latency = new LatencySummary(30, 27, 10, 20, 90, 80, 300, 45),
            Samples = [new StabilitySample(DateTimeOffset.Now, 30, true)],
        };
        var traceroute = new TracerouteResult { Status = TracerouteResultStatus.MaxHopsReached };
        var speed = new SpeedTestResult
        {
            Provider = SpeedTestProvider.Cloudflare,
            Status = SpeedTestStatus.Completed,
            DownloadMbps = 92,
            UploadMbps = 20,
            IdleLatencyMs = 15,
            BufferbloatMs = 80,
            LimitedByCap = true,
            DataCapBytes = 50L * 1024 * 1024,
        };

        var findings = DiagnosticSummaryBuilder.Build(detail, connectivity, monitor, traceroute, speed, culture);
        var codes = findings.Select(finding => finding.Code).ToHashSet();

        Assert.Contains("GatewayNoIcmp", codes);
        Assert.Contains("PossibleDnsFailureHttpsWorks", codes);
        Assert.Contains("IcmpBlockedHttpsWorks", codes);
        Assert.Contains("Ipv4CheckInconclusive", codes);
        Assert.Contains("HighLatency", codes);
        Assert.Contains("HighJitter", codes);
        Assert.Contains("InstabilityDetected", codes);
        Assert.Contains("MonitorPartial", codes);
        Assert.Contains("TracerouteInconclusive", codes);
        Assert.Contains("SpeedTestDataLimit", codes);
        Assert.Contains("BufferbloatDetected", codes);
        Assert.Contains("EthernetLinkLimitation", codes);
        Assert.Contains("InterfaceAttributionLimited", codes);
        Assert.DoesNotContain("PossibleLocalConnectivityIssue", codes);

        var localIssue = connectivity with
        {
            Checks = connectivity.Checks.Select(check =>
                check.Kind == DiagnosticCheckKind.HttpsConnectivity
                    ? check with { State = DiagnosticCheckState.Failed }
                    : check).ToArray(),
        };
        var localFindings = DiagnosticSummaryBuilder.Build(detail, localIssue, null, null, null, culture);
        Assert.Contains(localFindings, finding => finding.Code == "PossibleLocalConnectivityIssue");

        var ipv6Findings = DiagnosticSummaryBuilder.Build(null, connectivity with
        {
            Checks =
            [
                connectivity.Checks[0],
                connectivity.Checks[1],
                new DiagnosticCheck(DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Passed,
                    "Network.Diagnostics.Check.Ipv4Reachable"),
                new DiagnosticCheck(DiagnosticCheckKind.Ipv6Connectivity, DiagnosticCheckState.Skipped,
                    "Network.Diagnostics.Check.Ipv6NotConfigured"),
                new DiagnosticCheck(DiagnosticCheckKind.DnsResolution, DiagnosticCheckState.Passed,
                    "Network.Diagnostics.Check.DnsResolved"),
                new DiagnosticCheck(DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Passed,
                    "Network.Diagnostics.Check.HttpsReachable"),
            ],
        }, null, null, null, culture);
        Assert.Contains(ipv6Findings, finding => finding.Code == "Ipv6Unavailable");

        var failedSpeed = DiagnosticSummaryBuilder.Build(null, null, null, null, new SpeedTestResult
        {
            Provider = SpeedTestProvider.LibreSpeed,
            Status = SpeedTestStatus.Failed,
            Reason = "TlsFailure",
        }, culture);
        Assert.Contains(failedSpeed, finding => finding.Code == "SpeedTestFailed");
    }

    private sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
