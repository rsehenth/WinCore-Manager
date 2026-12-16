using System.Globalization;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Diagnostics;

internal static class DiagnosticSummaryBuilder
{
    internal const double HighLatencyThresholdMs = 100.0;
    internal const double HighJitterThresholdMs = 30.0;
    internal const double InstabilityLossThresholdPercent = 5.0;

    public static IReadOnlyList<DiagnosticFinding> Build(
        AdapterDetailInfo? adapterDetail,
        ConnectivityDiagnosticResult? connectivity,
        StabilityMonitorResult? monitor,
        TracerouteResult? traceroute,
        CultureInfo culture)
    {
        var findings = new List<DiagnosticFinding>();
        var adapter = adapterDetail?.Adapter;
        void Add(string code, DiagnosticFindingSeverity severity, string key, params string[] arguments) =>
            findings.Add(new DiagnosticFinding(code, severity, key, arguments));

        var httpsCheck = connectivity?.Checks.FirstOrDefault(check => check.Kind == DiagnosticCheckKind.HttpsConnectivity);
        var dnsCheck = connectivity?.Checks.FirstOrDefault(check => check.Kind == DiagnosticCheckKind.DnsResolution);
        var ipv4Check = connectivity?.Checks.FirstOrDefault(check => check.Kind == DiagnosticCheckKind.Ipv4Connectivity);
        var ipv6Check = connectivity?.Checks.FirstOrDefault(check => check.Kind == DiagnosticCheckKind.Ipv6Connectivity);
        var gatewayCheck = connectivity?.Checks.FirstOrDefault(check => check.Kind == DiagnosticCheckKind.Gateway);
        var adapterCheck = connectivity?.Checks.FirstOrDefault(check => check.Kind == DiagnosticCheckKind.Adapter);
        var ipCheck = connectivity?.Checks.FirstOrDefault(check => check.Kind == DiagnosticCheckKind.IpConfiguration);

        if (connectivity is not null)
        {
            var adapterDown = adapterCheck?.State == DiagnosticCheckState.Failed || (adapter is not null && !adapter.IsUp);
            if (adapterDown)
            {
                Add("AdapterDown", DiagnosticFindingSeverity.Danger, "Network.Diagnostics.Finding.AdapterDown",
                    adapter?.Name ?? connectivity.AdapterName);
            }
            if (ipCheck?.State == DiagnosticCheckState.Failed)
            {
                Add("IpConfigurationIssue", DiagnosticFindingSeverity.Danger,
                    "Network.Diagnostics.Finding.IpConfigurationIssue");
            }
            if (gatewayCheck is { State: DiagnosticCheckState.Warning })
            {
                Add("GatewayNoIcmp", DiagnosticFindingSeverity.Warning,
                    "Network.Diagnostics.Finding.GatewayNoIcmp", gatewayCheck.Target ?? string.Empty);
            }

            var httpsPassed = httpsCheck?.State == DiagnosticCheckState.Passed;
            var httpsFailed = httpsCheck?.State == DiagnosticCheckState.Failed;
            var ipv4Failed = ipv4Check?.State == DiagnosticCheckState.Failed;
            var ipv4Passed = ipv4Check?.State == DiagnosticCheckState.Passed;
            var ipv6Unavailable = ipv6Check is
            {
                State: DiagnosticCheckState.Failed or DiagnosticCheckState.Skipped or DiagnosticCheckState.Unavailable
            };

            if (!adapterDown && ipCheck?.State == DiagnosticCheckState.Passed &&
                httpsFailed && ipv4Failed)
            {
                Add("PossibleLocalConnectivityIssue", DiagnosticFindingSeverity.Danger,
                    "Network.Diagnostics.Finding.PossibleLocalConnectivityIssue");
            }
            else if (httpsPassed && ipv4Failed)
            {
                Add("Ipv4CheckInconclusive", DiagnosticFindingSeverity.Warning,
                    "Network.Diagnostics.Finding.Ipv4CheckInconclusive");
            }

            if (dnsCheck?.State == DiagnosticCheckState.Failed)
            {
                Add(httpsPassed ? "PossibleDnsFailureHttpsWorks" : "PossibleDnsFailure",
                    DiagnosticFindingSeverity.Warning,
                    httpsPassed ? "Network.Diagnostics.Finding.PossibleDnsFailureHttpsWorks" : "Network.Diagnostics.Finding.PossibleDnsFailure",
                    dnsCheck.Target ?? string.Empty);
            }

            var icmpBlocked = ipv4Check?.Evidence == DiagnosticCheckEvidence.Tcp ||
                ipv6Check?.Evidence == DiagnosticCheckEvidence.Tcp ||
                gatewayCheck?.State == DiagnosticCheckState.Warning ||
                ipv4Failed || ipv6Check?.State == DiagnosticCheckState.Failed ||
                connectivity.Latency.LossPercent is >= 50;
            if (httpsPassed && icmpBlocked)
            {
                Add("IcmpBlockedHttpsWorks", DiagnosticFindingSeverity.Info,
                    "Network.Diagnostics.Finding.IcmpBlockedHttpsWorks");
            }

            if (ipv4Passed && ipv6Unavailable)
            {
                Add("Ipv6Unavailable", DiagnosticFindingSeverity.Info,
                    "Network.Diagnostics.Finding.Ipv6Unavailable");
            }

            if (connectivity.Latency.MedianMs is { } median && median >= HighLatencyThresholdMs)
            {
                Add("HighLatency", DiagnosticFindingSeverity.Warning,
                    "Network.Diagnostics.Finding.HighLatency",
                    median.ToString("0.0", culture));
            }
            if (connectivity.Latency.JitterMs is { } jitter && jitter >= HighJitterThresholdMs)
            {
                Add("HighJitter", DiagnosticFindingSeverity.Warning,
                    "Network.Diagnostics.Finding.HighJitter",
                    jitter.ToString("0.0", culture));
            }
            if (connectivity.State != DiagnosticRunState.Completed)
            {
                Add("ConnectivityInconclusive", DiagnosticFindingSeverity.Info,
                    connectivity.State == DiagnosticRunState.Busy
                        ? "Network.Diagnostics.Finding.OperationBusy"
                        : "Network.Diagnostics.Finding.ConnectivityInconclusive");
            }
        }

        if (monitor is not null)
        {
            var hasSamples = monitor.Latency.Sent > 0;
            if (monitor.Status == StabilityMonitorStatus.Busy)
            {
                Add("MonitorBusy", DiagnosticFindingSeverity.Info, "Network.Diagnostics.Finding.OperationBusy");
            }
            else if (hasSamples)
            {
                var loss = monitor.LossPercent;
                var jitter = monitor.JitterMs;
                var httpsPassed = httpsCheck?.State == DiagnosticCheckState.Passed;
                var unstable = (loss is >= InstabilityLossThresholdPercent and < 100) ||
                    monitor.Interruptions > 0 ||
                    jitter is >= HighJitterThresholdMs;
                if (unstable)
                {
                    Add("InstabilityDetected", DiagnosticFindingSeverity.Warning,
                        "Network.Diagnostics.Finding.InstabilityDetected",
                        (loss ?? 0).ToString("0.0", culture),
                        (jitter ?? 0).ToString("0.0", culture),
                        monitor.Interruptions.ToString(culture));
                }
                else if (loss == 100)
                {
                    if (httpsPassed)
                    {
                        Add("IcmpBlockedHttpsWorks", DiagnosticFindingSeverity.Info,
                            "Network.Diagnostics.Finding.IcmpBlockedHttpsWorks");
                    }
                    else
                    {
                        Add("InstabilityDetected", DiagnosticFindingSeverity.Warning,
                            "Network.Diagnostics.Finding.InstabilityDetected",
                            "100.0", "0.0", monitor.Interruptions.ToString(culture));
                    }
                }
                if (monitor.Latency.MedianMs is { } median && median >= HighLatencyThresholdMs)
                {
                    Add("HighLatency", DiagnosticFindingSeverity.Warning,
                        "Network.Diagnostics.Finding.HighLatency",
                        median.ToString("0.0", culture));
                }
                if (monitor.IsPartial)
                {
                    Add("MonitorPartial", DiagnosticFindingSeverity.Info,
                        "Network.Diagnostics.Finding.MonitorPartial");
                }
            }
        }

        if (traceroute is not null)
        {
            if (traceroute.Status == TracerouteResultStatus.Busy)
            {
                Add("TracerouteBusy", DiagnosticFindingSeverity.Info, "Network.Diagnostics.Finding.OperationBusy");
            }
            else if (traceroute.Status == TracerouteResultStatus.MaxHopsReached ||
                     traceroute.Status == TracerouteResultStatus.TimeLimit ||
                     traceroute.Status == TracerouteResultStatus.Cancelled ||
                     traceroute.Status == TracerouteResultStatus.ResolutionFailed)
            {
                Add("TracerouteInconclusive", DiagnosticFindingSeverity.Info,
                    "Network.Diagnostics.Finding.TracerouteInconclusive");
            }
        }

        if (connectivity is { InterfaceAttributionLimited: true } ||
            monitor is { InterfaceAttributionLimited: true } ||
            traceroute is { InterfaceAttributionLimited: true })
        {
            Add("InterfaceAttributionLimited", DiagnosticFindingSeverity.Info,
                "Network.Diagnostics.Finding.InterfaceAttributionLimited");
        }

        return findings
            .GroupBy(finding => finding.Code, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();
    }
}
