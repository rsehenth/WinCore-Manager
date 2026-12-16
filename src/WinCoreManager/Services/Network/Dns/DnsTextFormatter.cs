using System.Globalization;
using System.Net.Sockets;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

internal static class DnsTextFormatter
{
    public static string Text(CultureInfo culture, string key) =>
        LocalizationService.Resources.GetString(key, culture) ?? key;

    public static string Format(CultureInfo culture, string key, params object?[] arguments) =>
        string.Format(culture, Text(culture, key), arguments);

    public static string ModeText(DnsBenchmarkMode mode, CultureInfo culture) => Text(culture, mode switch
    {
        DnsBenchmarkMode.Quick => "Network.Dns.Mode.Quick",
        DnsBenchmarkMode.Complete => "Network.Dns.Mode.Complete",
        _ => "Network.Dns.Mode.Custom",
    });

    public static string ProtocolText(DnsProtocol protocol) => protocol switch
    {
        DnsProtocol.Udp => "UDP",
        DnsProtocol.Tcp => "TCP",
        DnsProtocol.Doh => "DoH",
        DnsProtocol.Dot => "DoT",
        _ => protocol.ToString(),
    };

    public static string FamilyText(AddressFamily family, CultureInfo culture) => family switch
    {
        AddressFamily.InterNetwork => "IPv4",
        AddressFamily.InterNetworkV6 => "IPv6",
        _ => Text(culture, "Network.Dns.Unavailable"),
    };

    public static string FilteringText(DnsFiltering filtering, CultureInfo culture) => Text(culture, filtering switch
    {
        DnsFiltering.Unfiltered => "Network.Dns.Filtering.Unfiltered",
        DnsFiltering.Security => "Network.Dns.Filtering.Security",
        DnsFiltering.AdsAndTracking => "Network.Dns.Filtering.AdsAndTracking",
        DnsFiltering.Family => "Network.Dns.Filtering.Family",
        _ => "Network.Dns.Filtering.Unknown",
    });

    public static string BenchmarkStateText(DnsBenchmarkState state, CultureInfo culture) => Text(culture, state switch
    {
        DnsBenchmarkState.Running => "Network.Dns.RunState.Running",
        DnsBenchmarkState.Completed => "Network.Dns.RunState.Completed",
        DnsBenchmarkState.Cancelled => "Network.Dns.RunState.Cancelled",
        DnsBenchmarkState.Interrupted => "Network.Dns.RunState.Interrupted",
        DnsBenchmarkState.Partial => "Network.Dns.RunState.Partial",
        _ => "Network.Dns.RunState.Failed",
    });

    public static string CandidateStateText(DnsCandidateState state, CultureInfo culture) => Text(culture, state switch
    {
        DnsCandidateState.Pending => "Network.Dns.CandidateState.Pending",
        DnsCandidateState.Measured => "Network.Dns.CandidateState.Measured",
        DnsCandidateState.FailFast => "Network.Dns.CandidateState.FailFast",
        DnsCandidateState.LocalIpv6Unavailable => "Network.Dns.CandidateState.LocalIpv6Unavailable",
        DnsCandidateState.ControlOnly => "Network.Dns.CandidateState.ControlOnly",
        _ => "Network.Dns.Unavailable",
    });

    public static string DiagnosisText(DnsDiagnosis diagnosis, CultureInfo culture) => Text(culture, diagnosis switch
    {
        DnsDiagnosis.Passed => "Network.Dns.Diagnosis.Passed",
        DnsDiagnosis.Failed => "Network.Dns.Diagnosis.Failed",
        DnsDiagnosis.Inconclusive => "Network.Dns.Diagnosis.Inconclusive",
        _ => "Network.Dns.Diagnosis.NotRun",
    });

    public static string SourceText(DnsCandidateSource source, CultureInfo culture)
    {
        var parts = new List<string>(4);
        if (source.HasFlag(DnsCandidateSource.Current)) parts.Add(Text(culture, "Network.Dns.Source.Current"));
        if (source.HasFlag(DnsCandidateSource.Catalog)) parts.Add(Text(culture, "Network.Dns.Source.Catalog"));
        if (source.HasFlag(DnsCandidateSource.Custom)) parts.Add(Text(culture, "Network.Dns.Source.Custom"));
        if (source.HasFlag(DnsCandidateSource.Control)) parts.Add(Text(culture, "Network.Dns.Source.Control"));
        return parts.Count > 0 ? string.Join(" · ", parts) : Text(culture, "Network.Dns.Unavailable");
    }

    public static string CategoryText(DnsCategory category, CultureInfo culture) => Text(culture, category switch
    {
        DnsCategory.Cached => "Network.Dns.Category.Cached",
        DnsCategory.UncachedApproximation => "Network.Dns.Category.Uncached",
        DnsCategory.DotCom => "Network.Dns.Category.DotCom",
        DnsCategory.Precheck => "Network.Dns.Category.Precheck",
        DnsCategory.Warmup => "Network.Dns.Category.Warmup",
        DnsCategory.Dnssec => "Network.Dns.Category.Dnssec",
        DnsCategory.NxDomain => "Network.Dns.Category.NxDomain",
        _ => "Network.Dns.Category.Overall",
    });

    public static string PlanIssueText(DnsPlanIssue issue, CultureInfo culture) => issue.Code switch
    {
        "InvalidMode" => Text(culture, "Network.Dns.Issue.InvalidMode"),
        "InvalidOptions" => Text(culture, "Network.Dns.Issue.InvalidOptions"),
        "InvalidProtocols" => Text(culture, "Network.Dns.Issue.InvalidProtocols"),
        "AdapterUnavailable" => Format(culture, "Network.Dns.Issue.AdapterUnavailable", issue.Selection ?? string.Empty),
        "UnknownCatalogProfile" => Format(culture, "Network.Dns.Issue.UnknownProfile", issue.Selection ?? string.Empty),
        "NoBenchmarkCandidates" => Text(culture, "Network.Dns.Issue.NoCandidates"),
        "CandidateLimitExceeded" => Format(culture, "Network.Dns.Issue.CandidateLimit", issue.Actual ?? 0, issue.Limit ?? DnsBenchmarkPlanner.MaxCandidates),
        "QueryLimitExceeded" => Format(culture, "Network.Dns.Issue.QueryLimit", issue.Actual ?? 0, issue.Limit ?? DnsBenchmarkPlanner.MaxQueries),
        "SamplesAdjusted" => Format(culture, "Network.Dns.Issue.SamplesAdjusted", issue.Actual ?? 0, issue.Limit ?? 0, DnsBenchmarkPlanner.MaxQueries),
        "ExplicitAddressesRequired" => Text(culture, "Network.Dns.Issue.ExplicitAddressesRequired"),
        "InvalidEndpoint" => Format(culture, "Network.Dns.Issue.InvalidEndpoint", issue.Selection ?? string.Empty),
        _ => issue.Code,
    };

    public static string ResultReasonText(string? reason, CultureInfo culture) => reason switch
    {
        null or "" => string.Empty,
        "ApplicationClosing" => Text(culture, "Network.Dns.Reason.ApplicationClosing"),
        "NetworkOperationBusy" => Text(culture, "Network.Dns.Reason.NetworkOperationBusy"),
        "NetworkChanged" => Text(culture, "Network.Dns.Reason.NetworkChanged"),
        "TimeLimit" => Text(culture, "Network.Dns.Reason.TimeLimit"),
        "UserCancelled" => Text(culture, "Network.Dns.Reason.UserCancelled"),
        "UnexpectedError" => Text(culture, "Network.Dns.Reason.UnexpectedError"),
        "CandidatesSkipped" => Text(culture, "Network.Dns.Reason.CandidatesSkipped"),
        _ => reason,
    };

    public static string RecommendationReasonText(string? reasonCode, CultureInfo culture) => reasonCode switch
    {
        "ReliabilityThenMedianJitterAndP95" => Text(culture, "Network.Dns.Recommend.ReasonReliability"),
        null or "" => string.Empty,
        _ => reasonCode,
    };

    public static string LimitationText(string code, CultureInfo culture) => code switch
    {
        "LocalMeasurements" => Text(culture, "Network.Dns.Limit.LocalMeasurements"),
        "PolicyCategoriesAreApproximate" => Text(culture, "Network.Dns.Limit.PolicyCategoriesAreApproximate"),
        "RoutingByWindows" => Text(culture, "Network.Dns.Limit.RoutingByWindows"),
        "LimitedP95Sample" => Text(culture, "Network.Dns.Limit.LimitedP95Sample"),
        "DiagnosticsIncompleteOrNegative" => Text(culture, "Network.Dns.Limit.DiagnosticsIncompleteOrNegative"),
        "NoCurrentBaselineForThisProtocol" => Text(culture, "Network.Dns.Limit.NoCurrentBaseline"),
        "NoCompatibleSecondary" => Text(culture, "Network.Dns.Limit.NoCompatibleSecondary"),
        _ => code,
    };

    public static string FormatLatency(double? value, CultureInfo culture) =>
        value is { } ms && double.IsFinite(ms)
            ? $"{ms.ToString("0.0", culture)} ms"
            : Text(culture, "Network.Dns.Unavailable");

    public static string FormatLatencyShort(double? value, CultureInfo culture) =>
        value is { } ms && double.IsFinite(ms)
            ? $"{ms.ToString("0.0", culture)} ms"
            : "—";

    public static string FormatRate(double? rate, CultureInfo culture) =>
        rate is { } r && double.IsFinite(r)
            ? $"{(r * 100.0).ToString("0.0", culture)}%"
            : Text(culture, "Network.Dns.Unavailable");

    public static string FormatEndpoint(DnsCandidate candidate) => candidate.Protocol switch
    {
        DnsProtocol.Doh => candidate.DohUri ?? $"{candidate.Address}:{candidate.Port}",
        DnsProtocol.Dot => candidate.DotHost is { Length: > 0 } host ? $"{host} ({candidate.Address}:{candidate.Port})" : $"{candidate.Address}:{candidate.Port}",
        _ => $"{candidate.Address}:{candidate.Port}",
    };

    public static string FormatGroupTitle(DnsProtocol protocol, AddressFamily family, DnsFiltering filtering, CultureInfo culture) =>
        $"{ProtocolText(protocol)} · {FamilyText(family, culture)} · {FilteringText(filtering, culture)}";
}
