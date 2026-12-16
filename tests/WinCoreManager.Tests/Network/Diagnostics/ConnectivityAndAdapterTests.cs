using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.Network.Scanner;

namespace WinCoreManager.Tests.Network.Diagnostics;

public class ConnectivityAndAdapterTests
{
    private static ConnectivityDiagnosticEngine CreateEngine(
        NetworkOperationGate? gate = null,
        FakePingProbe? ping = null,
        FakeTcpProbe? tcp = null,
        FakeExternalHttpsProbe? https = null,
        FakeDnsResolutionProbe? dns = null,
        FakeDiagnosticClock? clock = null,
        NetworkSocketGate? sockets = null,
        FakeNetworkChangeWatcher? watcher = null) =>
        new(gate ?? new NetworkOperationGate(),
            ping ?? new FakePingProbe(),
            tcp ?? new FakeTcpProbe(),
            https ?? new FakeExternalHttpsProbe(),
            dns ?? new FakeDnsResolutionProbe(),
            watcher ?? new FakeNetworkChangeWatcher(),
            sockets ?? new NetworkSocketGate(8),
            clock ?? new FakeDiagnosticClock());

    private static ConnectivityDiagnosticOptions Options(int samples = 2, int intervalMs = 0) => new()
    {
        SampleCount = samples,
        SampleIntervalMs = intervalMs,
        TimeoutMs = 200,
        Ipv4Anchor = IPAddress.Parse("1.1.1.1"),
        Ipv6Anchor = IPAddress.Parse("2606:4700:4700::1111"),
        DnsHost = "probe.invalid",
        HttpsUri = new Uri("https://probe.invalid/check"),
        MaxDuration = TimeSpan.FromSeconds(10),
    };

    [Fact]
    public async Task Connectivity_reports_adapter_down_and_skips_dependent_checks()
    {
        var adapter = NetworkTestData.Adapter(status: System.Net.NetworkInformation.OperationalStatus.Down);
        var ping = new FakePingProbe();
        var engine = CreateEngine(ping: ping);

        var result = await engine.RunAsync(adapter, Options());

        Assert.Equal(DiagnosticRunState.Completed, result.State);
        Assert.Equal(DiagnosticCheckState.Failed, result.Checks.Single(check => check.Kind == DiagnosticCheckKind.Adapter).State);
        Assert.Equal(DiagnosticCheckState.Skipped,
            result.Checks.Single(check => check.Kind == DiagnosticCheckKind.HttpsConnectivity).State);
        Assert.Equal(0, ping.Calls);
        Assert.Equal(0, result.Latency.Sent);
        Assert.True(result.InterfaceAttributionLimited);
    }

    [Fact]
    public async Task Connectivity_unavailable_reports_local_issue_and_failed_external_evidence()
    {
        var adapter = NetworkTestData.Adapter(ipv4: "192.168.1.10", gateway: "192.168.1.1");
        var ping = new FakePingProbe { Handler = (_, _, _) => Task.FromResult(new PingProbeResult(false, null)) };
        var tcp = new FakeTcpProbe { Handler = (_, _, _, _) => Task.FromResult(ServicePortState.NoResponse) };
        var https = new FakeExternalHttpsProbe
        {
            Handler = (_, _) => Task.FromResult(new ExternalHttpsProbeResult(false, 5, "Timeout")),
        };
        var dns = new FakeDnsResolutionProbe
        {
            Handler = (_, _) => Task.FromResult(new DnsResolutionProbeResult(false, [], 2, "Timeout")),
        };
        var clock = new FakeDiagnosticClock();
        var engine = CreateEngine(ping: ping, tcp: tcp, https: https, dns: dns, clock: clock);

        var result = await engine.RunAsync(adapter, Options(samples: 3));

        Assert.Equal(DiagnosticCheckState.Warning,
            result.Checks.Single(check => check.Kind == DiagnosticCheckKind.Gateway).State);
        Assert.Equal(DiagnosticCheckState.Failed,
            result.Checks.Single(check => check.Kind == DiagnosticCheckKind.Ipv4Connectivity).State);
        Assert.Equal(DiagnosticCheckState.Skipped,
            result.Checks.Single(check => check.Kind == DiagnosticCheckKind.Ipv6Connectivity).State);
        Assert.Equal(DiagnosticCheckState.Failed,
            result.Checks.Single(check => check.Kind == DiagnosticCheckKind.DnsResolution).State);
        Assert.Equal(DiagnosticCheckState.Failed,
            result.Checks.Single(check => check.Kind == DiagnosticCheckKind.HttpsConnectivity).State);
        Assert.Equal(3, result.Latency.Sent);
        Assert.Equal(0, result.Latency.Received);
        Assert.Equal(100, result.Latency.LossPercent);
        Assert.Equal(1, result.Interruptions);

        var findings = DiagnosticSummaryBuilder.Build(null, result, null, null,
            System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        Assert.Contains(findings, finding => finding.Code == "PossibleLocalConnectivityIssue");
        Assert.Contains(findings, finding => finding.Code == "PossibleDnsFailure");
        Assert.DoesNotContain(findings, finding => finding.Code == "IcmpBlockedHttpsWorks");
    }

    [Fact]
    public async Task Connectivity_icmp_blocked_but_https_works_uses_multiple_evidence()
    {
        var adapter = NetworkTestData.Adapter(ipv4: "192.168.1.10", gateway: "192.168.1.1");
        var ping = new FakePingProbe { Handler = (_, _, _) => Task.FromResult(new PingProbeResult(false, null)) };
        var tcp = new FakeTcpProbe
        {
            Handler = (address, port, _, _) => Task.FromResult(
                address.Equals(IPAddress.Parse("1.1.1.1")) && port == 443
                    ? ServicePortState.Open
                    : ServicePortState.NoResponse),
        };
        var https = new FakeExternalHttpsProbe
        {
            Handler = (_, _) => Task.FromResult(new ExternalHttpsProbeResult(true, 12.3, null)),
        };
        var dns = new FakeDnsResolutionProbe
        {
            Handler = (_, _) => Task.FromResult(new DnsResolutionProbeResult(true,
                [IPAddress.Parse("203.0.113.10")], 4.2, null)),
        };
        var engine = CreateEngine(ping: ping, tcp: tcp, https: https, dns: dns);

        var result = await engine.RunAsync(adapter, Options(samples: 2));

        var ipv4 = result.Checks.Single(check => check.Kind == DiagnosticCheckKind.Ipv4Connectivity);
        Assert.Equal(DiagnosticCheckState.Passed, ipv4.State);
        Assert.Equal(DiagnosticCheckEvidence.Tcp, ipv4.Evidence);
        Assert.Equal("Network.Diagnostics.Check.Ipv4ReachableTcpFallback", ipv4.MessageKey);
        Assert.Equal(DiagnosticCheckState.Passed,
            result.Checks.Single(check => check.Kind == DiagnosticCheckKind.HttpsConnectivity).State);

        var findings = DiagnosticSummaryBuilder.Build(null, result, null, null,
            System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        Assert.Contains(findings, finding => finding.Code == "IcmpBlockedHttpsWorks");
        Assert.DoesNotContain(findings, finding => finding.Code == "PossibleLocalConnectivityIssue");
    }

    [Fact]
    public async Task Connectivity_classifies_ipv6_unavailable_and_computes_latency_statistics()
    {
        var adapter = NetworkTestData.Adapter(ipv4: "192.168.1.10", gateway: "192.168.1.1");
        var anchorCalls = 0;
        var ping = new FakePingProbe
        {
            Handler = (address, _, _) =>
            {
                if (address.Equals(IPAddress.Parse("192.168.1.1")))
                    return Task.FromResult(new PingProbeResult(true, 1.0));
                Interlocked.Increment(ref anchorCalls);
                return Task.FromResult(new PingProbeResult(true, 15));
            },
        };
        var sequence = new double?[] { 10, 20, null, 30 };
        var sampleIndex = 0;
        ping.Handler = (address, _, _) =>
        {
            if (address.Equals(IPAddress.Parse("192.168.1.1")))
                return Task.FromResult(new PingProbeResult(true, 1.0));
            var call = Interlocked.Increment(ref anchorCalls);
            if (call == 1) return Task.FromResult(new PingProbeResult(true, 15));
            var value = sequence[Math.Min(sampleIndex++, sequence.Length - 1)];
            return Task.FromResult(new PingProbeResult(value is not null, value));
        };
        var https = new FakeExternalHttpsProbe
        {
            Handler = (_, _) => Task.FromResult(new ExternalHttpsProbeResult(true, 9, null)),
        };
        var dns = new FakeDnsResolutionProbe
        {
            Handler = (_, _) => Task.FromResult(new DnsResolutionProbeResult(true,
                [IPAddress.Parse("203.0.113.10")], 3, null)),
        };
        var engine = CreateEngine(ping: ping, https: https, dns: dns, tcp: new FakeTcpProbe());

        var result = await engine.RunAsync(adapter, Options(samples: 4));

        var ipv6 = result.Checks.Single(check => check.Kind == DiagnosticCheckKind.Ipv6Connectivity);
        Assert.Equal(DiagnosticCheckState.Skipped, ipv6.State);
        Assert.Equal("Network.Diagnostics.Check.Ipv6NotConfigured", ipv6.MessageKey);
        Assert.Equal(4, result.Latency.Sent);
        Assert.Equal(3, result.Latency.Received);
        Assert.Equal(25, result.Latency.LossPercent!.Value, 3);
        Assert.Equal(10, result.Latency.MinMs!.Value, 3);
        Assert.Equal(30, result.Latency.MaxMs!.Value, 3);
        Assert.Equal(20, result.Latency.MedianMs!.Value, 3);
        Assert.Equal(20, result.Latency.MeanMs!.Value, 3);
        Assert.Equal(10, result.Latency.JitterMs!.Value, 3);
        Assert.Equal(0, result.Interruptions);

        var findings = DiagnosticSummaryBuilder.Build(null, result, null, null,
            System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        Assert.Contains(findings, finding => finding.Code == "Ipv6Unavailable");
    }

    [Fact]
    public async Task Connectivity_cancellation_returns_partial_result()
    {
        var adapter = NetworkTestData.Adapter(ipv4: "192.168.1.10", gateway: "192.168.1.1");
        using var cts = new CancellationTokenSource();
        var anchorCalls = 0;
        var ping = new FakePingProbe
        {
            Handler = (address, _, _) =>
            {
                if (address.Equals(IPAddress.Parse("1.1.1.1")))
                {
                    var call = Interlocked.Increment(ref anchorCalls);
                    if (call >= 3) cts.Cancel();
                    return Task.FromResult(new PingProbeResult(true, 8 + call));
                }
                return Task.FromResult(new PingProbeResult(true, 1));
            },
        };
        var https = new FakeExternalHttpsProbe
        {
            Handler = (_, _) => Task.FromResult(new ExternalHttpsProbeResult(true, 4, null)),
        };
        var dns = new FakeDnsResolutionProbe
        {
            Handler = (_, _) => Task.FromResult(new DnsResolutionProbeResult(true,
                [IPAddress.Parse("203.0.113.10")], 3, null)),
        };
        var engine = CreateEngine(ping: ping, https: https, dns: dns);

        var result = await engine.RunAsync(adapter, Options(samples: 8), cancellationToken: cts.Token);

        Assert.Equal(DiagnosticRunState.Cancelled, result.State);
        Assert.Equal("UserCancelled", result.Reason);
        Assert.True(result.Latency.Sent is >= 1 and < 8);
    }

    [Fact]
    public async Task Connectivity_and_other_operations_respect_shared_mutual_exclusion_gate()
    {
        var gate = new NetworkOperationGate();
        var adapter = NetworkTestData.Adapter();
        var ping = new FakePingProbe();
        var engine = CreateEngine(gate: gate, ping: ping);
        using (var lease = gate.TryAcquire("scanner"))
        {
            Assert.NotNull(lease);
            var busy = await engine.RunAsync(adapter, Options());
            Assert.Equal(DiagnosticRunState.Busy, busy.State);
            Assert.Equal("NetworkOperationBusy", busy.Reason);
            Assert.Equal(0, ping.Calls);
        }

        var result = await engine.RunAsync(adapter, Options(samples: 1));
        Assert.NotEqual(DiagnosticRunState.Busy, result.State);
    }

    [Fact]
    public void Latency_metrics_compute_loss_jitter_interruptions()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var samples = new[]
        {
            new LatencySample(now, 10),
            new LatencySample(now.AddSeconds(1), 20),
            new LatencySample(now.AddSeconds(2), null),
            new LatencySample(now.AddSeconds(3), 30),
            new LatencySample(now.AddSeconds(4), 40),
        };
        var summary = LatencyMetrics.Summarize(samples);
        Assert.Equal(5, summary.Sent);
        Assert.Equal(4, summary.Received);
        Assert.Equal(20, summary.LossPercent!.Value, 3);
        Assert.Equal(10, summary.MinMs!.Value, 3);
        Assert.Equal(40, summary.MaxMs!.Value, 3);
        Assert.Equal(25, summary.MedianMs!.Value, 3);
        Assert.Equal(25, summary.MeanMs!.Value, 3);
        Assert.Equal(10, summary.JitterMs!.Value, 3);

        var ticks = new[]
        {
            (now.AddSeconds(0), true), (now.AddSeconds(1), true),
            (now.AddSeconds(2), false), (now.AddSeconds(3), false),
            (now.AddSeconds(4), true), (now.AddSeconds(5), false),
            (now.AddSeconds(6), false), (now.AddSeconds(7), false),
        };
        var interruptions = LatencyMetrics.FindInterruptions(ticks, 2);
        Assert.Equal(2, interruptions.Count);
        Assert.Equal(2, interruptions[0].StartIndex);
        Assert.Equal(2, interruptions[0].SampleCount);
        Assert.Equal(5, interruptions[1].StartIndex);
        Assert.Equal(3, interruptions[1].SampleCount);
    }

    [Theory]
    [InlineData(4, WifiStandard.Dot11A)]
    [InlineData(6, WifiStandard.Dot11G)]
    [InlineData(7, WifiStandard.Dot11N)]
    [InlineData(8, WifiStandard.Dot11Ac)]
    [InlineData(10, WifiStandard.Dot11Ax)]
    [InlineData(11, WifiStandard.Dot11Be)]
    [InlineData(99, WifiStandard.Unknown)]
    public void Wifi_standard_mapping_matches_windows_phy_types(int phyType, WifiStandard expected)
    {
        Assert.Equal(expected, NativeWifi.MapStandard(phyType));
    }

    [Fact]
    public void Wifi_frequency_is_only_derived_when_band_is_unambiguous()
    {
        Assert.Equal(2412, NativeWifi.FrequencyMHz(1, 6));
        Assert.Equal(2437, NativeWifi.FrequencyMHz(6, 7));
        Assert.Equal(2484, NativeWifi.FrequencyMHz(14, 6));
        Assert.Equal(5180, NativeWifi.FrequencyMHz(36, 8));
        Assert.Equal(5180, NativeWifi.FrequencyMHz(36, 7));
        Assert.Equal(2437, NativeWifi.FrequencyMHz(6, 5));
        Assert.Null(NativeWifi.FrequencyMHz(36, 6));
        Assert.Null(NativeWifi.FrequencyMHz(6, 4));
        Assert.Null(NativeWifi.FrequencyMHz(6, 8));
        Assert.Null(NativeWifi.FrequencyMHz(6, 10));
        Assert.Null(NativeWifi.FrequencyMHz(36, 10));
        Assert.Null(NativeWifi.FrequencyMHz(null, 8));
        Assert.Null(NativeWifi.FrequencyMHz(200, 8));
    }
}
