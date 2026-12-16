using System.Net;

namespace WinCoreManager.Models.Network;

public enum DiagnosticCheckKind
{
    Adapter,
    IpConfiguration,
    Gateway,
    Ipv4Connectivity,
    Ipv6Connectivity,
    DnsResolution,
    HttpsConnectivity,
}

public enum DiagnosticCheckState
{
    Passed,
    Warning,
    Failed,
    Skipped,
    Unavailable,
}

public enum DiagnosticCheckEvidence
{
    None,
    AdapterState,
    IpConfiguration,
    Icmp,
    Tcp,
    IcmpOrTcp,
    Dns,
    Https,
}

public enum DiagnosticRunState
{
    Completed,
    Cancelled,
    Failed,
    Busy,
}

public enum DiagnosticCheckStatus
{
    Passed,
    Warning,
    Failed,
    Skipped,
}

public sealed record DiagnosticCheck(
    DiagnosticCheckKind Kind,
    DiagnosticCheckState State,
    string MessageKey,
    string? Target = null,
    double? LatencyMs = null,
    DiagnosticCheckEvidence Evidence = DiagnosticCheckEvidence.None);

public sealed record LatencySample(DateTimeOffset At, double? RttMs)
{
    public bool Succeeded => RttMs is { } value && double.IsFinite(value);
}

public sealed record LatencySummary(
    int Sent,
    int Received,
    double? LossPercent,
    double? MinMs,
    double? MeanMs,
    double? MedianMs,
    double? MaxMs,
    double? JitterMs)
{
    public static LatencySummary Empty { get; } = new(0, 0, null, null, null, null, null, null);
}

public sealed record ConnectivityDiagnosticResult
{
    public string AdapterId { get; init; } = string.Empty;
    public string AdapterName { get; init; } = string.Empty;
    public string AdapterAddress { get; init; } = string.Empty;
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public DiagnosticRunState State { get; init; } = DiagnosticRunState.Completed;
    public string? Reason { get; init; }
    public IReadOnlyList<DiagnosticCheck> Checks { get; init; } = [];
    public LatencySummary Latency { get; init; } = LatencySummary.Empty;
    public string? PrimaryTarget { get; init; }
    public int Interruptions { get; init; }
    public TimeSpan Elapsed { get; init; }
    public bool InterfaceAttributionLimited { get; init; } = true;
}

public sealed record ConnectivityDiagnosticProgress(
    DiagnosticRunState State,
    IReadOnlyList<DiagnosticCheck> Checks,
    int CompletedSamples,
    int TotalSamples,
    double? LastRttMs);

public enum MonitoringMode
{
    Quick,
    Complete,
    Extended,
}

public enum StabilityMonitorStatus
{
    Completed,
    Cancelled,
    Interrupted,
    Failed,
    Busy,
}

public sealed record StabilitySample(DateTimeOffset At, double? RttMs, bool AnyTargetSucceeded);

public sealed record Interruption(int StartIndex, int SampleCount, DateTimeOffset StartedAt, DateTimeOffset EndedAt);

public sealed class StabilityMonitorResult
{
    public MonitoringMode Mode { get; init; } = MonitoringMode.Quick;
    public StabilityMonitorStatus Status { get; init; } = StabilityMonitorStatus.Completed;
    public string? Reason { get; init; }
    public string AdapterId { get; init; } = string.Empty;
    public string AdapterName { get; init; } = string.Empty;
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public TimeSpan PlannedDuration { get; init; }
    public TimeSpan Elapsed { get; init; }
    public IReadOnlyList<string> Targets { get; init; } = [];
    public string? PrimaryTarget { get; init; }
    public IReadOnlyList<StabilitySample> Samples { get; init; } = [];
    public LatencySummary Latency { get; init; } = LatencySummary.Empty;
    public double? LossPercent { get; init; }
    public double? JitterMs { get; init; }
    public int Interruptions { get; init; }
    public IReadOnlyList<Interruption> InterruptionDetails { get; init; } = [];
    public int FailedTicks { get; init; }
    public bool InterfaceAttributionLimited { get; init; } = true;
    public bool IsPartial => Status == StabilityMonitorStatus.Cancelled && Samples.Count > 0;
}

public sealed record StabilityMonitorProgress(
    StabilityMonitorStatus Status,
    TimeSpan Elapsed,
    TimeSpan Remaining,
    double Fraction,
    int Samples,
    double? LastRttMs,
    double? LossPercent,
    double? JitterMs,
    int Interruptions);

public enum TracerouteHopStatus
{
    Reply,
    TtlExpired,
    Timeout,
    Unreachable,
    Error,
}

public sealed record TracerouteProbeReply(
    TracerouteHopStatus Status,
    string? Address,
    double? LatencyMs)
{
    public bool IsLatencyApproximate { get; init; }
}

public enum TracerouteResultStatus
{
    DestinationReached,
    Unreachable,
    MaxHopsReached,
    TimeLimit,
    Cancelled,
    ResolutionFailed,
    Failed,
    Busy,
}

public sealed class TracerouteHopResult
{
    public int Hop { get; init; }
    public string? Address { get; init; }
    public double? LatencyMs { get; init; }
    public bool IsLatencyApproximate { get; init; }
    public TracerouteHopStatus Status { get; init; } = TracerouteHopStatus.Timeout;
    public IReadOnlyList<TracerouteProbeReply> Probes { get; init; } = [];
}

public sealed class TracerouteResult
{
    public string TargetText { get; init; } = string.Empty;
    public string? ResolvedAddress { get; init; }
    public TracerouteResultStatus Status { get; init; } = TracerouteResultStatus.MaxHopsReached;
    public string? Reason { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public IReadOnlyList<TracerouteHopResult> Hops { get; init; } = [];
    public TimeSpan Elapsed { get; init; }
    public bool IsConclusive => Status is TracerouteResultStatus.DestinationReached or TracerouteResultStatus.Unreachable;
    public bool InterfaceAttributionLimited { get; init; } = true;
}

public sealed record TracerouteProgress(int CompletedHops, int MaxHops, TracerouteHopResult? Hop, TracerouteResultStatus Status);

public enum DiagnosticFindingSeverity
{
    Info,
    Success,
    Warning,
    Danger,
}

public sealed record DiagnosticFinding(
    string Code,
    DiagnosticFindingSeverity Severity,
    string MessageKey,
    IReadOnlyList<string> Arguments);

public enum WifiStandard
{
    Unknown,
    Legacy80211,
    Dot11A,
    Dot11B,
    Dot11G,
    Dot11N,
    Dot11Ac,
    Dot11Ad,
    Dot11Ax,
    Dot11Be,
}

public sealed record WifiInfo(
    int SignalQualityPercent,
    int? FrequencyMHz,
    int? Channel,
    WifiStandard Standard);

public sealed class AdapterDetailInfo
{
    public AdapterInfo Adapter { get; init; } = new();
    public string? Manufacturer { get; init; }
    public bool? DhcpEnabled { get; init; }
    public long? TransmitLinkSpeedBps { get; init; }
    public long? ReceiveLinkSpeedBps { get; init; }
    public long? IncomingErrors { get; init; }
    public long? OutgoingErrors { get; init; }
    public long? IncomingDiscards { get; init; }
    public long? OutgoingDiscards { get; init; }
    public WifiInfo? Wifi { get; init; }
}

public sealed class NetworkDiagnosticSnapshot
{
    public string Id { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
    public string AdapterId { get; set; } = string.Empty;
    public string AdapterName { get; set; } = string.Empty;
    public string AdapterKind { get; set; } = string.Empty;
    public string AdapterAddress { get; set; } = string.Empty;
    public IReadOnlyList<DiagnosticCheck> Checks { get; set; } = [];
    public LatencySummary Latency { get; set; } = LatencySummary.Empty;
    public int Interruptions { get; set; }
    public TimeSpan ConnectivityElapsed { get; set; }
    public DiagnosticRunState ConnectivityState { get; set; } = DiagnosticRunState.Completed;
    public string? ConnectivityReason { get; set; }
    public StabilityMonitorResult? Monitor { get; set; }
    public TracerouteResult? Traceroute { get; set; }
    public IReadOnlyList<DiagnosticFinding> Findings { get; set; } = [];
}
