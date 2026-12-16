using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

internal static class DnsOfficialPairs
{
    // The catalog lists the official preferred address first within each family.
    private static readonly HashSet<string> VerifiedProfiles = new(StringComparer.Ordinal)
    {
        "cloudflare-standard", "google-public", "quad9-secure",
    };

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
