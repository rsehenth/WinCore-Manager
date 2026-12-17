using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

internal enum DnsCandidateAssessmentKind
{
    Eligible,
    Pending,
    ControlOnly,
    LocalIpv6Unavailable,
    FailFast,
    NxDomainFailed,
    UnexpectedAnswersFailed,
    InsufficientValidSamples,
    LowReliability,
    InsufficientCompleted,
    MissingCategoryMeasurements,
}

internal readonly record struct DnsCandidateAssessment(DnsCandidateAssessmentKind Kind, string DetailKey, object?[] DetailArgs)
{
    public bool IsEligible => Kind == DnsCandidateAssessmentKind.Eligible;
    public bool IsPending => Kind is DnsCandidateAssessmentKind.Pending or DnsCandidateAssessmentKind.ControlOnly;
}

internal static class DnsCandidateClassification
{
    public static DnsCandidateAssessment Assess(DnsCandidateResult result, int plannedSamples)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (DnsRanking.Eligible(result, plannedSamples))
            return new(DnsCandidateAssessmentKind.Eligible, "Network.Dns.AllProviders.Reason.Eligible", []);
        if (!DnsBenchmarkPlanner.ShouldMeasure(result.Candidate) || result.State == DnsCandidateState.ControlOnly)
            return new(DnsCandidateAssessmentKind.ControlOnly, "Network.Dns.AllProviders.Reason.ControlOnly", []);
        if (result.State == DnsCandidateState.Pending)
            return new(DnsCandidateAssessmentKind.Pending, "Network.Dns.AllProviders.Reason.Pending", []);
        if (result.State == DnsCandidateState.LocalIpv6Unavailable)
            return new(DnsCandidateAssessmentKind.LocalIpv6Unavailable, "Network.Dns.AllProviders.Reason.LocalIpv6Unavailable", []);
        if (result.State == DnsCandidateState.FailFast)
            return new(DnsCandidateAssessmentKind.FailFast, "Network.Dns.AllProviders.Reason.FailFast", []);
        if (result.State != DnsCandidateState.Measured)
            return new(DnsCandidateAssessmentKind.Pending, "Network.Dns.AllProviders.Reason.Pending", []);
        if (result.NxDomain == DnsDiagnosis.Failed)
            return new(DnsCandidateAssessmentKind.NxDomainFailed, "Network.Dns.AllProviders.Reason.NxDomainFailed", []);
        if (result.UnexpectedAnswers == DnsDiagnosis.Failed)
            return new(DnsCandidateAssessmentKind.UnexpectedAnswersFailed, "Network.Dns.AllProviders.Reason.UnexpectedAnswersFailed", []);
        var required = DnsRanking.RequiredValidSamples(plannedSamples);
        if (result.Overall.ValidSamples < required)
            return new(DnsCandidateAssessmentKind.InsufficientValidSamples,
                "Network.Dns.AllProviders.Reason.InsufficientValidSamples", [result.Overall.ValidSamples, required]);
        var reliability = DnsRanking.Reliability(result.Overall);
        if (reliability < DnsRanking.MinimumReliability)
            return new(DnsCandidateAssessmentKind.LowReliability,
                "Network.Dns.AllProviders.Reason.LowReliability", [reliability]);
        if (result.Overall.Successful + result.Overall.Failures + result.Overall.SuspectedFiltered < plannedSamples)
            return new(DnsCandidateAssessmentKind.InsufficientCompleted, "Network.Dns.AllProviders.Reason.InsufficientCompleted", []);
        if (result.ByCategory.Where(entry => DnsRanking.IsMeasurement(entry.Key)).Any(entry => entry.Value.ValidSamples <= 0))
            return new(DnsCandidateAssessmentKind.MissingCategoryMeasurements,
                "Network.Dns.AllProviders.Reason.MissingCategoryMeasurements", []);
        return new(DnsCandidateAssessmentKind.Eligible, "Network.Dns.AllProviders.Reason.Eligible", []);
    }

    public static object?[] FormatArguments(DnsCandidateAssessment assessment, System.Globalization.CultureInfo culture) =>
        assessment.Kind == DnsCandidateAssessmentKind.LowReliability && assessment.DetailArgs is [double reliability]
            ? [DnsTextFormatter.FormatRate(reliability, culture)]
            : assessment.DetailArgs;

    public static bool IsEncrypted(DnsProtocol protocol) => protocol is DnsProtocol.Doh or DnsProtocol.Dot;
}
