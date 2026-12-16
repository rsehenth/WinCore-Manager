// Provider diversity adapted from DNS Hop RecommendationService.BuildConclusion v2.4.10
// (center2055 and contributors), GPL-3.0. Statistics methodology references dnsbench and VeloDNS.
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

internal static class DnsRanking
{
    public static bool IsMeasurement(DnsCategory category) =>
        category is DnsCategory.Cached or DnsCategory.UncachedApproximation or DnsCategory.DotCom;

    public static DnsStatistics Statistics(IEnumerable<DnsAttemptResult> source)
    {
        var attempts = source.ToArray();
        var successful = attempts.Count(attempt => attempt.Status == DnsAttemptStatus.Success);
        var timeouts = attempts.Count(attempt => attempt.Status == DnsAttemptStatus.Timeout);
        var filtered = attempts.Count(attempt => attempt.Status == DnsAttemptStatus.DeclaredFilterSuspected);
        var sequence = attempts.Where(attempt => attempt.Status == DnsAttemptStatus.Success && !attempt.NewConnection &&
                attempt.ElapsedMs is >= 0 and <= 180_000)
            .Select(attempt => attempt.ElapsedMs!.Value).ToArray();
        var sorted = sequence.Order().ToArray();
        double? mean = sequence.Length > 0 ? sequence.Average() : null;
        double? deviation = null;
        double? jitter = null;
        if (sequence.Length > 1)
        {
            deviation = Math.Sqrt(sequence.Sum(value => Math.Pow(value - mean!.Value, 2)) / (sequence.Length - 1));
            jitter = sequence.Skip(1).Zip(sequence, (current, prior) => Math.Abs(current - prior)).Average();
        }

        return new(attempts.Count(attempt => attempt.QueryDispatched), successful, sequence.Length, timeouts,
            attempts.Length - successful - filtered, filtered, attempts.Length > 0 ? (double)successful / attempts.Length : null,
            sorted.Length > 0 ? sorted[0] : null, Percentile(sorted, .5), Percentile(sorted, .95), mean,
            sorted.Length > 0 ? sorted[^1] : null, deviation, jitter);
    }

    private static double? Percentile(double[] sorted, double percentile)
    {
        if (sorted.Length == 0)
            return null;
        var position = percentile * (sorted.Length - 1);
        var lower = (int)position;
        var upper = (int)Math.Ceiling(position);
        return sorted[lower] + (sorted[upper] - sorted[lower]) * (position - lower);
    }

    public static IReadOnlyList<DnsRankGroup> Build(IReadOnlyList<DnsCandidateResult> results, int plannedSamples)
    {
        var measured = results.Where(result => DnsBenchmarkPlanner.ShouldMeasure(result.Candidate)).ToArray();
        return measured.GroupBy(result => (result.Candidate.Protocol, result.Candidate.Family, result.Candidate.Filtering))
            .Select(group =>
            {
                var ordered = group.OrderByDescending(result => Eligible(result, plannedSamples))
                    .ThenByDescending(result => Reliability(result.Overall))
                    .ThenBy(result => result.Overall.MedianMs ?? double.MaxValue)
                    .ThenBy(result => result.Overall.JitterMs ?? double.MaxValue)
                    .ThenBy(result => result.Overall.P95Ms ?? double.MaxValue)
                    .ThenByDescending(result => result.NxDomain == DnsDiagnosis.Passed)
                    .ThenByDescending(result => result.Dnssec == DnsDiagnosis.Passed)
                    .ThenBy(result => result.Candidate.Key, StringComparer.Ordinal)
                    .ToArray();
                var recommendation = Recommend(ordered, measured, plannedSamples);
                return new DnsRankGroup(group.Key.Protocol, group.Key.Family, group.Key.Filtering,
                    Array.AsReadOnly(ordered), recommendation);
            }).ToArray();
    }

    internal static bool Eligible(DnsCandidateResult result, int plannedSamples) =>
        result.State == DnsCandidateState.Measured && result.NxDomain != DnsDiagnosis.Failed &&
        result.UnexpectedAnswers != DnsDiagnosis.Failed &&
        result.Overall.ValidSamples >= Math.Max(8, (int)Math.Ceiling(plannedSamples * .7)) &&
        Reliability(result.Overall) >= .9 &&
        result.Overall.Successful + result.Overall.Failures + result.Overall.SuspectedFiltered >= plannedSamples &&
        result.ByCategory.Where(entry => IsMeasurement(entry.Key)).All(entry => entry.Value.ValidSamples > 0);

    private static double Reliability(DnsStatistics stats)
    {
        var denominator = stats.Successful + stats.Failures;
        return denominator == 0 ? 0 : (double)stats.Successful / denominator;
    }

    private static DnsRecommendation? Recommend(DnsCandidateResult[] ordered, DnsCandidateResult[] measured,
        int plannedSamples)
    {
        var eligible = ordered.Where(result => Eligible(result, plannedSamples)).ToArray();
        if (eligible.Length == 0)
            return null;
        var first = eligible[0];
        var primary = first.Candidate;

        // Equivalent declared categories only. Unknown policy can describe a primary on its own.
        var alternatives = eligible.Skip(1).Where(result => result.Candidate.Address != primary.Address).ToArray();
        DnsCandidate? secondary = null;
        if (primary.Filtering != DnsFiltering.Unknown)
        {
            secondary = (alternatives.FirstOrDefault(result => primary.Provider is not null &&
                result.Candidate.Provider is not null &&
                !string.Equals(result.Candidate.Provider, primary.Provider, StringComparison.OrdinalIgnoreCase))
                ?? alternatives.FirstOrDefault())?.Candidate;
        }

        var comparisons = measured.Where(result => result.Candidate.Source.HasFlag(DnsCandidateSource.Current) &&
                result.Candidate.Protocol == primary.Protocol && result.Candidate.Family == primary.Family)
            .Select(result =>
            {
                var comparable = result.Candidate.Filtering == primary.Filtering && primary.Filtering != DnsFiltering.Unknown;
                var currentMedian = result.Overall.MedianMs;
                var difference = Eligible(result, plannedSamples)
                    ? currentMedian - first.Overall.MedianMs : null;
                return new DnsCurrentComparison(result.Candidate, currentMedian, difference,
                    result.Overall.SuccessRate, comparable);
            }).ToArray();
        var limits = new List<string> { "LocalMeasurements", "PolicyCategoriesAreApproximate", "RoutingByWindows" };
        if (first.Overall.IsTailEstimateLimited)
            limits.Add("LimitedP95Sample");
        if (first.Dnssec != DnsDiagnosis.Passed || first.NxDomain != DnsDiagnosis.Passed)
            limits.Add("DiagnosticsIncompleteOrNegative");
        if (comparisons.Length == 0)
            limits.Add("NoCurrentBaselineForThisProtocol");
        if (secondary is null)
            limits.Add("NoCompatibleSecondary");

        return new(primary, secondary, primary.Protocol is DnsProtocol.Doh or DnsProtocol.Dot,
            comparisons, "ReliabilityThenMedianJitterAndP95", limits.AsReadOnly());
    }
}
