// Result and progress model concepts adapted from DNS Hop v2.4.10 (center2055 and contributors).
// GPL-3.0. See distribution/licenses/NOTICE-DNSHop.md.
using System.Net.Sockets;

namespace WinCoreManager.Models.Network;

public enum DnsProtocol { Udp, Tcp, Doh, Dot }
public enum DnsFiltering { Unknown, Unfiltered, Security, AdsAndTracking, Family }
public enum DnsBenchmarkMode { Quick, Complete, Custom }
public enum DnsBenchmarkState { Running, Completed, Cancelled, Interrupted, Partial, Failed }
public enum DnsCandidateState { Pending, Measured, FailFast, LocalIpv6Unavailable, ControlOnly }
public enum DnsDiagnosis { NotRun, Inconclusive, Passed, Failed }
public enum DnsCategory { Precheck, Warmup, Cached, UncachedApproximation, DotCom, Dnssec, NxDomain }
public enum DnsAttemptStatus
{
    Success, Timeout, TransportError, TlsError, HttpError, InvalidResponse, Truncated,
    NegativeResponse, DeclaredFilterSuspected, UnexpectedAnswer, LocalNetworkUnavailable,
}

[Flags]
public enum DnsCandidateSource { Current = 1, Custom = 2, Catalog = 4, Control = 8 }

public sealed record DnsCatalogProfile(string Id, string Provider, string Name, DnsFiltering Filtering,
    bool? DeclaredDnssec, IReadOnlyList<string> Addresses, IReadOnlyList<DnsProtocol> Protocols,
    string? DohUri, string? DotHost, string EndpointSource, string PrivacySource, string? DnssecSource,
    bool Quick = false, IReadOnlyList<string>? DohAddresses = null, IReadOnlyList<string>? DotAddresses = null,
    bool AutoSelect = true, string? RegionScope = null, string? TermsSource = null);

public sealed record DnsCatalogSnapshot(int Version, DateOnly VerifiedOn, IReadOnlyList<DnsCatalogProfile> Profiles);

public sealed record DnsEndpointSelection(string Name, DnsProtocol Protocol, IReadOnlyList<string> Addresses,
    int? Port = null, string? DohUri = null, string? DotHost = null);

public sealed record DnsBenchmarkRequest(DnsBenchmarkMode Mode, string? AdapterId = null,
    bool IncludeCurrent = true, IReadOnlyList<string>? CatalogProfileIds = null,
    IReadOnlyList<DnsProtocol>? Protocols = null, IReadOnlyList<DnsEndpointSelection>? Custom = null,
    IReadOnlyList<DnsEndpointSelection>? Controls = null, int? Samples = null, int? Concurrency = null,
    int? TimeoutMs = null);

public sealed record DnsCandidate(string Key, string Name, string? Provider, DnsFiltering Filtering,
    bool? DeclaredDnssec, DnsProtocol Protocol, AddressFamily Family, string Address, int Port,
    string? DohUri, string? DotHost, DnsCandidateSource Source);

public sealed record DnsPlanIssue(string Code, string? Selection = null, int? Limit = null, int? Actual = null);

public sealed record DnsPlanResult(DnsBenchmarkPlan? Plan, IReadOnlyList<DnsPlanIssue> Issues)
{
    public bool IsValid => Plan is not null;
}

public sealed class DnsBenchmarkPlan
{
    internal DnsBenchmarkPlan(DnsBenchmarkMode mode, int catalogVersion, string? adapterId,
        DnsCandidate[] candidates, int requestedSamples, int samples, int concurrency, TimeSpan timeout,
        TimeSpan deadline, int plannedQueries)
    {
        Mode = mode;
        CatalogVersion = catalogVersion;
        AdapterId = adapterId;
        Candidates = Array.AsReadOnly(candidates);
        RequestedSamples = requestedSamples;
        SamplesPerCandidate = samples;
        Concurrency = concurrency;
        Timeout = timeout;
        Deadline = deadline;
        PlannedQueries = plannedQueries;
    }

    public DnsBenchmarkMode Mode { get; }
    public int CatalogVersion { get; }
    public string? AdapterId { get; }
    public IReadOnlyList<DnsCandidate> Candidates { get; }
    public int RequestedSamples { get; }
    public int SamplesPerCandidate { get; }
    public int Concurrency { get; }
    public TimeSpan Timeout { get; }
    public TimeSpan Deadline { get; }
    public int PlannedQueries { get; }
    public int PlannedBootstrapQueries => 0;
}

public sealed record DnsStatistics(int Executed, int Successful, int ValidSamples, int Timeouts,
    int Failures, int SuspectedFiltered, double? SuccessRate, double? MinMs, double? MedianMs,
    double? P95Ms, double? MeanMs, double? MaxMs, double? StandardDeviationMs, double? JitterMs)
{
    public bool IsTailEstimateLimited => ValidSamples < 30;
}

public sealed record DnsPhaseCounts(int Planned, int Dispatched, int Finalized, int ObservedFailures,
    int SkippedByFailFast, int Omitted, int Interrupted);

public sealed record DnsConnectionTimings(double? InitialConnectMs, double? InitialHandshakeMs,
    int Reconnects, double? TotalReconnectConnectMs, double? TotalReconnectHandshakeMs);

public sealed record DnsAttemptResult(DnsCategory Category, DnsAttemptStatus Status, int? ResponseCode,
    bool QueryDispatched, bool NewConnection, double? ElapsedMs);

public sealed record DnsCandidateResult(DnsCandidate Candidate, DnsCandidateState State, DnsStatistics Overall,
    IReadOnlyDictionary<DnsCategory, DnsStatistics> ByCategory, DnsDiagnosis Dnssec,
    DnsDiagnosis NxDomain, DnsDiagnosis UnexpectedAnswers, DnsDiagnosis Connectivity, DnsConnectionTimings Connections,
    DnsPhaseCounts Queries, IReadOnlyList<DnsAttemptResult> Attempts);

public sealed record DnsRankGroup(DnsProtocol Protocol, AddressFamily Family, DnsFiltering Filtering,
    IReadOnlyList<DnsCandidateResult> Ordered, DnsRecommendation? Recommendation);

public sealed record DnsCurrentComparison(DnsCandidate Current, double? CurrentMedianMs,
    double? DifferenceMs, double? CurrentSuccessRate, bool PolicyComparable);

public sealed record DnsRecommendation(DnsCandidate Primary, DnsCandidate? Secondary, bool IsEncrypted,
    IReadOnlyList<DnsCurrentComparison> CurrentComparisons, string ReasonCode, IReadOnlyList<string> Limitations);

public sealed record DnsBenchmarkProgress(DnsBenchmarkState State, int Candidates, int PlannedQueries,
    int FinalizedQueries, int OmittedQueries, int InterruptedQueries, double FractionFinalized, TimeSpan? Eta,
    IReadOnlyList<DnsCandidateResult> UpdatedResults);

public sealed record DnsBenchmarkResult(DnsBenchmarkPlan Plan, DnsBenchmarkState State, TimeSpan Elapsed,
    IReadOnlyList<DnsCandidateResult> Candidates, IReadOnlyList<DnsRankGroup> Ranking,
    DnsPhaseCounts Queries, string? Reason);
