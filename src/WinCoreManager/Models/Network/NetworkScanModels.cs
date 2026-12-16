using System.Net;

namespace WinCoreManager.Models.Network;

public enum IpRangeError
{
    None,
    NoAdapter,
    AdapterDown,
    NoUsableAddress,
    InvalidRange,
    OutsideSubnet,
    LimitExceeded,
    Ipv6SequentialNotAllowed,
    Ipv6OutsideSubnet,
}

public enum DiscoveryState
{
    Detected,
    Inconclusive,
    NoResponse,
}

public enum DiscoveryMethod
{
    None,
    Icmp,
    Arp,
    Ndp,
    NeighborTable,
    Tcp,
    Local,
}

public enum DiscoveryEvidenceType
{
    None,
    IcmpEcho,
    TcpConnect,
    ArpResolution,
    NdpResolution,
    NeighborCache,
    LocalAdapter,
}

public enum DiscoveryEvidenceFreshness
{
    None,
    CurrentOperation,
    Cached,
}

public enum ServicePortState
{
    Open,
    Refused,
    NoResponse,
}

public enum ScanOutcome
{
    Completed,
    Cancelled,
    NetworkChanged,
    PartialFailure,
    Failed,
}

public enum ScanAbortReason
{
    None,
    UserCancelled,
    NetworkChanged,
    TimeLimit,
    FatalError,
}

public sealed record ServiceProbeResult(int Port, ServicePortState State);

public sealed class HostResult
{
    public IPAddress Address { get; init; } = IPAddress.None;
    public string? Hostname { get; init; }
    public string? MacAddress { get; init; }
    public bool IsLocallyAdministered { get; init; }
    public string? Vendor { get; init; }
    public double? LatencyMs { get; init; }
    public DiscoveryState State { get; init; }
    public DiscoveryMethod Method { get; init; }
    public DiscoveryEvidenceType EvidenceType { get; init; }
    public DiscoveryEvidenceFreshness EvidenceFreshness { get; init; }
    public bool IsGateway { get; init; }
    public bool IsSelf { get; init; }
    public IReadOnlyList<ServiceProbeResult> Services { get; init; } = [];
    public int? WebPort { get; init; }
    public bool WebUsesHttps { get; init; }
    public bool ProbeFailed { get; init; }

    public string AddressText => Address.ToString();
    public bool HasWebService => WebPort is 80 or 443;
}

public sealed class IpScanPlan
{
    public AdapterInfo? Adapter { get; init; }
    public bool IsIpv6 { get; init; }
    public IpRangeError Error { get; init; }
    public string EffectiveRangeText { get; init; } = string.Empty;
    public IReadOnlyList<IPAddress> Targets { get; init; } = [];
    public int Total => Targets.Count;
    public bool IsSuccess => Error == IpRangeError.None;

    public static IpScanPlan Failure(AdapterInfo? adapter, IpRangeError error) =>
        new() { Adapter = adapter, Error = error };
}

public sealed class NetworkScanOptions
{
    public const int DefaultMaxWorkers = 32;
    public const int MaxWorkersLimit = 32;
    public const int MaxSocketOperations = 64;
    public const int MaxHosts = 4096;
    public static readonly IReadOnlyList<int> DefaultCommonPorts = [80, 443, 22, 445, 3389];

    public int MaxWorkers { get; init; } = DefaultMaxWorkers;
    public int IcmpTimeoutMs { get; init; } = 600;
    public int TcpTimeoutMs { get; init; } = 350;
    public int HostnameTimeoutMs { get; init; } = 250;
    public bool CheckCommonPorts { get; init; }
    public IReadOnlyList<int> CommonPorts { get; init; } = DefaultCommonPorts;
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromMinutes(3);

    internal int EffectiveWorkers => Math.Clamp(MaxWorkers, 1, MaxWorkersLimit);
    internal int EffectiveProbeTimeout => Math.Clamp(TcpTimeoutMs, 50, 5000);
    internal int EffectiveIcmpTimeout => Math.Clamp(IcmpTimeoutMs, 50, 5000);
}

public sealed record NetworkScanProgress(int Completed, int Total, HostResult? Host, TimeSpan Elapsed);

public sealed class NetworkScanResult
{
    public IReadOnlyList<HostResult> Hosts { get; init; } = [];
    public ScanOutcome Outcome { get; init; }
    public ScanAbortReason AbortReason { get; init; }
    public int Completed { get; init; }
    public int Total { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public int FailedHostCount { get; init; }
}

public sealed class NetworkScanDevice
{
    public string Address { get; set; } = string.Empty;
    public string? Hostname { get; set; }
    public string? MacAddress { get; set; }
    public bool IsLocallyAdministered { get; set; }
    public string? Vendor { get; set; }
    public DiscoveryState State { get; set; }
    public DiscoveryMethod Method { get; set; }
    public DiscoveryEvidenceType EvidenceType { get; set; }
    public DiscoveryEvidenceFreshness EvidenceFreshness { get; set; }
    public bool IsGateway { get; set; }
    public bool IsSelf { get; set; }
    public double? LatencyMs { get; set; }

    public static NetworkScanDevice FromHost(HostResult host) => new()
    {
        Address = host.AddressText,
        Hostname = host.Hostname,
        MacAddress = host.MacAddress,
        IsLocallyAdministered = host.IsLocallyAdministered,
        Vendor = host.Vendor,
        State = host.State,
        Method = host.Method,
        EvidenceType = host.EvidenceType,
        EvidenceFreshness = host.EvidenceFreshness,
        IsGateway = host.IsGateway,
        IsSelf = host.IsSelf,
        LatencyMs = host.LatencyMs,
    };
}

public sealed class NetworkScanRun
{
    public string Id { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
    public string AdapterId { get; set; } = string.Empty;
    public string AdapterName { get; set; } = string.Empty;
    public string AdapterKind { get; set; } = string.Empty;
    public string AdapterAddress { get; set; } = string.Empty;
    public string RangeText { get; set; } = string.Empty;
    public ScanOutcome Outcome { get; set; }
    public int TotalEvaluated { get; set; }
    public int DetectedCount { get; set; }
    public int InconclusiveCount { get; set; }
    public int NoResponseCount { get; set; }
    public IReadOnlyList<NetworkScanDevice> Devices { get; set; } = [];
}

public sealed record NetworkIpChange(string MacAddress, string PreviousAddress, string CurrentAddress);

public sealed class NetworkScanComparison
{
    public static NetworkScanComparison Empty { get; } = new();

    public IReadOnlyList<string> NewAddresses { get; init; } = [];
    public IReadOnlyList<string> NotObservedAddresses { get; init; } = [];
    public IReadOnlyList<NetworkIpChange> IpChanges { get; init; } = [];
}
