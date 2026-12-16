using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

internal static class DnsOfficialPairs
{
    // The catalog lists the official preferred address first within each family.
    private static readonly HashSet<string> VerifiedProfiles = new(StringComparer.Ordinal)
    {
        "cloudflare-standard", "google-public", "quad9-secure", "opendns",
        "adguard-default", "cleanbrowsing-security", "controld-unfiltered",
    };

    internal sealed record RecommendedPair(string ProfileId, string ProfileName, DnsFiltering Filtering,
        DnsCandidateResult Preferred, DnsCandidateResult Alternate, bool IsBestInCategory);

    internal static IReadOnlyList<RecommendedPair> SelectRecommendations(DnsBenchmarkResult result,
        AddressFamily family, int max = 5)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (max <= 0) return [];
        var pairs = new List<(RecommendedPair Pair, double Reliability, double MedianMs, double JitterMs, double P95Ms)>();
        foreach (var group in result.Ranking.Where(group => group.Protocol == DnsProtocol.Udp &&
                     group.Family == family && group.Filtering != DnsFiltering.Unknown))
        {
            var eligible = group.Ordered.Where(item => DnsRanking.Eligible(item, result.Plan.SamplesPerCandidate)).ToArray();
            foreach (var preferred in eligible)
            {
                if (Find(preferred.Candidate) is not { } official || preferred.Candidate.Address != official.Preferred)
                    continue;
                var alternate = eligible.FirstOrDefault(item => item.Candidate.Address == official.Alternate &&
                    item.Candidate.Protocol == preferred.Candidate.Protocol && item.Candidate.Port == preferred.Candidate.Port &&
                    item.Candidate.Family == preferred.Candidate.Family && item.Candidate.Provider == preferred.Candidate.Provider &&
                    item.Candidate.Filtering == preferred.Candidate.Filtering);
                if (alternate is null)
                    continue;
                var profile = new DnsCatalog().GetSnapshot().Profiles.FirstOrDefault(item =>
                    item.Provider == preferred.Candidate.Provider && item.Filtering == preferred.Candidate.Filtering &&
                    item.Addresses.Any(address => IPAddress.Parse(address).AddressFamily == family));
                var id = profile?.Id ?? preferred.Candidate.Provider ?? preferred.Candidate.Name;
                var name = profile?.Name ?? preferred.Candidate.Name;
                var reliability = Math.Min(preferred.Overall.SuccessRate ?? 0, alternate.Overall.SuccessRate ?? 0);
                pairs.Add((new RecommendedPair(id, name, preferred.Candidate.Filtering, preferred, alternate, false),
                    reliability, preferred.Overall.MedianMs ?? double.MaxValue,
                    Math.Max(preferred.Overall.JitterMs ?? 0, alternate.Overall.JitterMs ?? 0),
                    Math.Max(preferred.Overall.P95Ms ?? double.MaxValue, alternate.Overall.P95Ms ?? double.MaxValue)));
            }
        }

        static int PolicyOrder(DnsFiltering filtering) => filtering switch
        {
            DnsFiltering.Unfiltered => 0,
            DnsFiltering.Security => 1,
            DnsFiltering.AdsAndTracking => 2,
            DnsFiltering.Family => 3,
            _ => 4,
        };

        var grouped = pairs.GroupBy(item => item.Pair.Filtering)
            .OrderBy(group => PolicyOrder(group.Key))
            .Select(group => group
                .OrderByDescending(item => item.Reliability)
                .ThenBy(item => item.MedianMs)
                .ThenBy(item => item.JitterMs)
                .ThenBy(item => item.P95Ms)
                .ThenBy(item => item.Pair.ProfileName, StringComparer.CurrentCultureIgnoreCase)
                .ToArray())
            .ToArray();

        var chosen = new List<(RecommendedPair Pair, double Reliability, double MedianMs, double JitterMs, double P95Ms, int Rank)>();
        for (var rank = 0; chosen.Count < max; rank++)
        {
            var added = false;
            foreach (var group in grouped)
            {
                if (rank >= group.Length) continue;
                var item = group[rank];
                chosen.Add((item.Pair with { IsBestInCategory = rank == 0 }, item.Reliability, item.MedianMs,
                    item.JitterMs, item.P95Ms, rank));
                added = true;
                if (chosen.Count == max) break;
            }
            if (!added) break;
        }

        return chosen.OrderBy(item => PolicyOrder(item.Pair.Filtering)).ThenBy(item => item.Rank)
            .Select(item => item.Pair).ToArray();
    }

    internal static (string Preferred, string Alternate)? Find(DnsCandidate candidate)
    {
        if (candidate.Protocol is not (DnsProtocol.Udp or DnsProtocol.Tcp) || candidate.Port != 53)
            return null;

        foreach (var profile in new DnsCatalog().GetSnapshot().Profiles)
        {
            if (!VerifiedProfiles.Contains(profile.Id) || candidate.Provider != profile.Provider ||
                candidate.Filtering != profile.Filtering || !profile.Protocols.Contains(candidate.Protocol))
                continue;
            var addresses = profile.Addresses.Select(IPAddress.Parse)
                .Where(address => address.AddressFamily == candidate.Family).Select(address => address.ToString()).ToArray();
            if (addresses is [var preferred, var alternate] &&
                (candidate.Address == preferred || candidate.Address == alternate))
                return (preferred, alternate);
        }
        return null;
    }

    internal static DnsCandidate? FindAlternate(DnsCandidate primary, IEnumerable<DnsCandidateResult> eligible)
    {
        if (Find(primary) is not { } pair)
            return null;
        var address = primary.Address == pair.Preferred ? pair.Alternate : pair.Preferred;
        return eligible.Select(result => result.Candidate).FirstOrDefault(candidate =>
            candidate.Address == address && candidate.Protocol == primary.Protocol &&
            candidate.Port == primary.Port && candidate.Family == primary.Family &&
            candidate.Provider == primary.Provider && candidate.Filtering == primary.Filtering);
    }

    internal static (DnsCandidateResult Preferred, DnsCandidateResult Alternate)? SelectWindowsPair(
        DnsBenchmarkResult result, AddressFamily family)
    {
        // Compare within a policy. Prefer the general-purpose policy when both policies have a reliable pair.
        var groups = result.Ranking.Where(group => group.Protocol == DnsProtocol.Udp && group.Family == family)
            .OrderBy(group => group.Filtering == DnsFiltering.Unfiltered ? 0 : 1);
        foreach (var group in groups)
        {
            var eligible = group.Ordered.Where(item => DnsRanking.Eligible(item, result.Plan.SamplesPerCandidate)).ToArray();
            var pairs = eligible.Select(item =>
                {
                    var pair = Find(item.Candidate);
                    return pair is { } official && item.Candidate.Address == official.Preferred &&
                        FindAlternate(item.Candidate, eligible) is { } alternate
                        ? (Preferred: item, Alternate: eligible.First(other => other.Candidate.Key == alternate.Key))
                        : (Preferred: (DnsCandidateResult?)null, Alternate: (DnsCandidateResult?)null);
                })
                .Where(pair => pair.Preferred is not null && pair.Alternate is not null)
                .OrderByDescending(pair => Math.Min(pair.Preferred!.Overall.SuccessRate ?? 0, pair.Alternate!.Overall.SuccessRate ?? 0))
                .ThenBy(pair => pair.Preferred!.Overall.MedianMs)
                .FirstOrDefault();
            if (pairs.Preferred is not null && pairs.Alternate is not null)
                return (pairs.Preferred, pairs.Alternate);
        }
        return null;
    }
}
