using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Dns;
using Xunit;

namespace WinCoreManager.Tests.Network.Dns;

public sealed class DnsPlanningAndRankingTests
{
    [Fact]
    public void Embedded_catalog_expands_to_unique_candidates_with_public_sources()
    {
        var catalog = new DnsCatalog().GetSnapshot();
        var expanded = DnsBenchmarkPlanner.ExpandCatalog(catalog);
        Assert.Equal(expanded.Count, expanded.Select(entry => entry.Candidate.Key).Distinct().Count());
        Assert.Equal(112, expanded.Count);
        Assert.DoesNotContain(catalog.Profiles, profile => profile.Id == "dns-sb");
        var dns4eu = Assert.Single(catalog.Profiles, profile => profile.Id == "dns4eu-protective");
        Assert.False(dns4eu.AutoSelect);
        Assert.Equal("Europe", dns4eu.RegionScope);
        Assert.Equal(4, expanded.Select(entry => entry.Candidate.Protocol).Distinct().Count());
        foreach (var profile in catalog.Profiles)
        {
            Assert.StartsWith("https://", profile.EndpointSource);
            Assert.StartsWith("https://", profile.PrivacySource);
            if (profile.DeclaredDnssec.HasValue)
                Assert.StartsWith("https://", profile.DnssecSource);
        }
        var quick = Planner().CreatePlan(new(DnsBenchmarkMode.Quick, IncludeCurrent: false)).Plan!;
        Assert.Equal(80, quick.Candidates.Count);
        Assert.Equal(["AdGuard", "Cisco", "CleanBrowsing", "Cloudflare", "Control D", "Google", "Quad9"],
            quick.Candidates.Select(x => x.Provider!).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.Equal(quick.Candidates.Count * 16, quick.PlannedQueries);
        var fullAuto = Planner().CreatePlan(new(DnsBenchmarkMode.Complete, IncludeCurrent: false)).Plan!;
        Assert.Equal(100, fullAuto.Candidates.Count);
        Assert.Contains(fullAuto.Candidates, candidate => candidate.Protocol == DnsProtocol.Udp && candidate.Port == 53);
        Assert.DoesNotContain(fullAuto.Candidates, candidate => candidate.Provider == "DNS4EU");
        Assert.Equal(fullAuto.Candidates.Count * 37, fullAuto.PlannedQueries);
        var explicitOverflow = Planner().CreatePlan(new(DnsBenchmarkMode.Complete, IncludeCurrent: false,
            CatalogProfileIds: catalog.Profiles.Select(profile => profile.Id).ToArray()));
        Assert.Null(explicitOverflow.Plan);
        Assert.Contains(explicitOverflow.Issues, issue => issue is { Code: "CandidateLimitExceeded", Limit: 100 });
        var explicitQuick = Planner().CreatePlan(new(DnsBenchmarkMode.Complete, IncludeCurrent: false,
            CatalogProfileIds: ["cloudflare-standard", "google-public", "quad9-secure", "opendns",
                "adguard-default", "cleanbrowsing-security", "controld-unfiltered"]));
        Assert.Equal(80, explicitQuick.Plan!.Candidates.Count);
    }

    [Theory]
    [InlineData("1.1.1.1", "1.0.0.1", "cloudflare-standard")]
    [InlineData("2606:4700:4700::1111", "2606:4700:4700::1001", "cloudflare-standard")]
    [InlineData("9.9.9.9", "149.112.112.112", "quad9-secure")]
    [InlineData("2620:fe::fe", "2620:fe::9", "quad9-secure")]
    [InlineData("208.67.222.222", "208.67.220.220", "opendns")]
    [InlineData("2620:119:35::35", "2620:119:53::53", "opendns")]
    [InlineData("94.140.14.14", "94.140.15.15", "adguard-default")]
    [InlineData("2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff", "adguard-default")]
    [InlineData("185.228.168.9", "185.228.169.9", "cleanbrowsing-security")]
    [InlineData("2a0d:2a00:1::2", "2a0d:2a00:2::2", "cleanbrowsing-security")]
    [InlineData("76.76.2.0", "76.76.10.0", "controld-unfiltered")]
    [InlineData("2606:1a40::", "2606:1a40:1::", "controld-unfiltered")]
    public void Windows_recommends_both_official_addresses_only_when_both_are_reliable(
        string primary, string secondary, string profileId)
    {
        var plan = Planner().CreatePlan(new(DnsBenchmarkMode.Quick, IncludeCurrent: false,
            CatalogProfileIds: [profileId], Protocols: [DnsProtocol.Udp])).Plan!;
        var first = plan.Candidates.Single(item => item.Address == primary);
        var second = plan.Candidates.Single(item => item.Address == secondary);
        var fast = Ranked(first.Provider!, primary, 7) with { Candidate = first };
        var alternate = Ranked(second.Provider!, secondary, 12) with { Candidate = second };
        var unrelated = Ranked("Other", first.Family == System.Net.Sockets.AddressFamily.InterNetwork ?
            "192.0.2.7" : "2001:db8::7", 2, filtering: first.Filtering);
        DnsBenchmarkResult Make(params DnsCandidateResult[] items) => new(plan, DnsBenchmarkState.Completed,
            TimeSpan.Zero, items, DnsRanking.Build(items, 10), new(0, 0, 0, 0, 0, 0, 0), null);

        var pair = DnsOfficialPairs.SelectWindowsPair(Make(fast, alternate, unrelated), first.Family);
        Assert.NotNull(pair);
        Assert.Equal(primary, pair.Value.Preferred.Candidate.Address);
        Assert.Equal(secondary, pair.Value.Alternate.Candidate.Address);
        Assert.Null(DnsOfficialPairs.SelectWindowsPair(Make(fast, unrelated), first.Family));
        var spotty = Ranked(second.Provider!, secondary, 6, losses: 3) with { Candidate = second };
        Assert.Null(DnsOfficialPairs.SelectWindowsPair(Make(fast, spotty, unrelated), first.Family));
    }

    [Fact]
    public void Current_custom_catalog_and_controls_deduplicate_by_effective_endpoint_and_keep_provenance()
    {
        var provider = new FakeAdapterProvider
        {
            Items =
            [
                new AdapterInfo
                {
                    Id = "a", OperationalStatus = OperationalStatus.Up,
                    DnsServerAddresses = [IPAddress.Parse("8.8.8.8"), IPAddress.Parse("2001:4860:4860::8888")],
                },
            ],
        };
        var custom = new DnsEndpointSelection("My server", DnsProtocol.Udp, ["::ffff:8.8.8.8", "8.8.8.8", "2001:4860:4860:0::8888"]);
        var request = new DnsBenchmarkRequest(DnsBenchmarkMode.Custom, "a", CatalogProfileIds: ["google-public"],
            Protocols: [DnsProtocol.Udp], Custom: [custom], Controls: [custom], Samples: 10);
        var plan = Planner(provider).CreatePlan(request).Plan!;

        Assert.Equal(4, plan.Candidates.Count);
        Assert.Equal(2, plan.Candidates.Count(candidate => candidate.Family == AddressFamily.InterNetworkV6));
        var merged = plan.Candidates.Single(candidate => candidate.Address == "8.8.8.8");
        Assert.Equal(DnsCandidateSource.Current | DnsCandidateSource.Custom | DnsCandidateSource.Catalog |
            DnsCandidateSource.Control, merged.Source);
        Assert.Equal(DnsFiltering.Unfiltered, merged.Filtering);
        Assert.Equal(68, plan.PlannedQueries);
    }

    [Fact]
    public void Mixed_families_and_TLS_identities_expand_explicitly()
    {
        var result = Planner().CreatePlan(new(DnsBenchmarkMode.Custom, IncludeCurrent: false, Custom:
        [
            new("A", DnsProtocol.Dot, ["192.0.2.100", "2001:db8::1", "2001:db8::0001"], DotHost: "DNS.TEST"),
            new("B", DnsProtocol.Dot, ["192.0.2.100"], DotHost: "different.test"),
            new("C", DnsProtocol.Doh, ["192.0.2.100"], DohUri: "https://dns.test/dns-query"),
        ]));
        var plan = Assert.IsType<DnsBenchmarkPlan>(result.Plan);
        Assert.Equal(4, plan.Candidates.Count);
        Assert.Contains(plan.Candidates, candidate => candidate.Address == "2001:db8::1" && candidate.DotHost == "dns.test");
        Assert.Equal(0, plan.PlannedBootstrapQueries);
    }

    [Theory]
    [InlineData("http://dns.test/dns-query")]
    [InlineData("https://user:password@dns.test/dns-query")]
    [InlineData("https://dns.test/dns-query?token=x")]
    [InlineData("https://dns.test/dns-query#fragment")]
    [InlineData("https://dns.test\\other.test/dns-query")]
    public void Unsafe_DoH_inputs_are_rejected_instead_of_partially_run(string uri)
    {
        var safe = new DnsEndpointSelection("Safe", DnsProtocol.Udp, ["192.0.2.1"]);
        var invalid = new DnsEndpointSelection("Invalid", DnsProtocol.Doh, ["192.0.2.2"], DohUri: uri);
        var result = Planner().CreatePlan(new(DnsBenchmarkMode.Custom, IncludeCurrent: false, Custom: [safe, invalid]));

        Assert.Null(result.Plan);
        Assert.Contains(result.Issues, issue => issue.Code == "InvalidEndpoint");
    }

    [Theory]
    [InlineData("dns.test")]
    [InlineData("224.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    public void DNS_hosts_and_non_unicast_addresses_cannot_become_implicit_fallbacks(string address)
    {
        var result = Planner().CreatePlan(new(DnsBenchmarkMode.Custom, IncludeCurrent: false,
            Custom: [new("Invalid", DnsProtocol.Udp, [address])]));
        Assert.Null(result.Plan);
        Assert.Contains(result.Issues, issue => issue.Code == "InvalidEndpoint");
    }

    [Fact]
    public void Limit_applies_after_deduplication_and_includes_controls_and_current()
    {
        var custom = Endpoints(98);
        var provider = new FakeAdapterProvider
        {
            Items =
            [
                new AdapterInfo
                {
                    Id = "a", OperationalStatus = OperationalStatus.Up,
                    DnsServerAddresses = [IPAddress.Parse("192.0.2.200")],
                },
            ],
        };
        var control = new DnsEndpointSelection("Control", DnsProtocol.Udp, ["192.0.2.201"]);
        var request = new DnsBenchmarkRequest(DnsBenchmarkMode.Custom, "a", Custom: [custom], Controls: [control], Samples: 50);
        var valid = Planner(provider).CreatePlan(request);
        Assert.Equal(100, valid.Plan!.Candidates.Count);
        Assert.Equal(48, valid.Plan.SamplesPerCandidate);
        Assert.Equal(5449, valid.Plan.PlannedQueries);
        Assert.Contains(valid.Issues, issue => issue.Code == "SamplesAdjusted");

        var excess = Planner(provider).CreatePlan(request with
        {
            Controls = [control with { Addresses = [.. control.Addresses, "192.0.2.202"] }],
        });
        Assert.Null(excess.Plan);
        Assert.Contains(excess.Issues, issue => issue is { Code: "CandidateLimitExceeded", Limit: 100, Actual: 101 });
    }

    [Fact]
    public void Full_query_budget_is_applied_before_any_network_call()
    {
        var result = Planner().CreatePlan(new(DnsBenchmarkMode.Custom, IncludeCurrent: false,
            Custom: [Endpoints(100)], Samples: 50, Concurrency: 24));
        var plan = Assert.IsType<DnsBenchmarkPlan>(result.Plan);
        Assert.Equal(5500, plan.PlannedQueries);
        Assert.Equal(48, plan.SamplesPerCandidate);
        Assert.Equal(50, plan.RequestedSamples);
        Assert.Null(Planner().CreatePlan(new(DnsBenchmarkMode.Custom, IncludeCurrent: false,
            Custom: [Endpoints(1)], Samples: 51, Concurrency: 25)).Plan);
    }

    [Fact]
    public void Statistics_use_linear_percentiles_sample_deviation_and_ordered_jitter()
    {
        var attempts = new[] { 1d, 4d, 2d, 3d }
            .Select(ms => new DnsAttemptResult(DnsCategory.Cached, DnsAttemptStatus.Success, 0, true, false, ms))
            .ToList();
        attempts.Add(new(DnsCategory.Cached, DnsAttemptStatus.Success, 0, true, true, 250));
        attempts.Add(new(DnsCategory.Cached, DnsAttemptStatus.Timeout, null, true, false, 500));
        attempts.Add(new(DnsCategory.Cached, DnsAttemptStatus.DeclaredFilterSuspected, 3, true, false, 8));
        var statistics = DnsRanking.Statistics(attempts);

        Assert.Equal(4, statistics.ValidSamples);
        Assert.Equal(1d, statistics.MinMs);
        Assert.Equal(4d, statistics.MaxMs);
        Assert.Equal(2.5, statistics.MedianMs);
        Assert.Equal(2.5, statistics.MeanMs);
        Assert.Equal(3.85, statistics.P95Ms!.Value, 8);
        Assert.Equal(Math.Sqrt(5d / 3), statistics.StandardDeviationMs!.Value, 8);
        Assert.Equal(2d, statistics.JitterMs);
        Assert.Equal(5d / 7, statistics.SuccessRate);
        Assert.Equal(1, statistics.Timeouts);
        Assert.Equal(1, statistics.Failures);
        Assert.Equal(1, statistics.SuspectedFiltered);
        Assert.True(statistics.IsTailEstimateLimited);
        var empty = DnsRanking.Statistics([]);
        Assert.Null(empty.P95Ms);
        Assert.Null(empty.SuccessRate);
        Assert.Null(DnsRanking.Statistics([attempts[0]]).StandardDeviationMs);
        Assert.Contains("\"MedianMs\":null", JsonSerializer.Serialize(empty));
    }

    [Fact]
    public void Ranking_prioritizes_reliability_and_keeps_policy_transport_and_providers_distinct()
    {
        var primary = Ranked("A", "192.0.2.10", 10);
        var sameProvider = Ranked("A", "192.0.2.11", 11);
        var current = Ranked("B", "192.0.2.12", 25, source: DnsCandidateSource.Current);
        var unreliable = Ranked("C", "192.0.2.13", 5, losses: 1);
        var filtered = Ranked("D", "192.0.2.14", 2, filtering: DnsFiltering.Family);
        var encrypted = Ranked("E", "192.0.2.15", 1, protocol: DnsProtocol.Dot);
        var anomaly = Ranked("F", "192.0.2.16", 1) with { NxDomain = DnsDiagnosis.Failed };
        var insufficient = Ranked("G", "192.0.2.17", 0.1, losses: 4);

        var groups = DnsRanking.Build([unreliable, sameProvider, primary, current, filtered, encrypted, anomaly, insufficient], 10);
        var standard = groups.Single(group => group is { Protocol: DnsProtocol.Udp, Filtering: DnsFiltering.Unfiltered });
        var recommendation = standard.Recommendation!;
        Assert.Equal(primary.Candidate, recommendation.Primary);
        Assert.Null(recommendation.Secondary);
        Assert.Equal(15, Assert.Single(recommendation.CurrentComparisons).DifferenceMs);
        Assert.False(recommendation.IsEncrypted);
        Assert.True(groups.Single(group => group.Protocol == DnsProtocol.Dot).Recommendation!.IsEncrypted);
        Assert.Null(groups.Single(group => group.Filtering == DnsFiltering.Family).Recommendation!.Secondary);
        Assert.Null(DnsRanking.Build([insufficient], 10).Single().Recommendation);
    }

    [Fact]
    public void Diagnostics_distinguish_negative_inconclusive_unexecuted_and_declared_filtering()
    {
        var good = new DnsReply(0, true, null, true, [IPAddress.Parse("192.0.2.10")]);
        var bad = new DnsReply(2, false, null, false, []);
        Assert.Equal(DnsDiagnosis.Passed, DnsDiagnostics.EvaluateDnssec(good, bad, true));
        Assert.Equal(DnsDiagnosis.Failed, DnsDiagnostics.EvaluateDnssec(good, good, true));
        Assert.Equal(DnsDiagnosis.Inconclusive, DnsDiagnostics.EvaluateDnssec(good, null, true));
        Assert.Equal(DnsDiagnosis.Inconclusive, DnsDiagnostics.EvaluateDnssec(good with { AuthenticatedData = false }, bad, true));
        Assert.Equal(DnsDiagnosis.NotRun, DnsDiagnostics.EvaluateDnssec(null, null, false));
        Assert.Equal(DnsDiagnosis.Passed, DnsDiagnostics.EvaluateNxDomain([DnsAttemptStatus.Success], 1, false));
        Assert.Equal(DnsDiagnosis.Inconclusive, DnsDiagnostics.EvaluateNxDomain([DnsAttemptStatus.UnexpectedAnswer], 1, false));
        Assert.Equal(DnsDiagnosis.Failed, DnsDiagnostics.EvaluateNxDomain([DnsAttemptStatus.UnexpectedAnswer], 1, true));
        var blocked = good with { Addresses = [IPAddress.Any] };
        Assert.Equal(DnsAttemptStatus.DeclaredFilterSuspected, DnsDiagnostics.Classify(
            Ranked("F", "192.0.2.16", 1, filtering: DnsFiltering.Family).Candidate, DnsDiagnostics.Precheck,
            new(blocked, null, true, false, 10, null)));
    }

    internal static DnsBenchmarkPlanner Planner(FakeAdapterProvider? provider = null) =>
        new(new DnsCatalog(), new NetworkAdapterCatalogService(provider ?? new FakeAdapterProvider()));

    internal static DnsEndpointSelection Endpoints(int count) =>
        new("Synthetic", DnsProtocol.Udp, Enumerable.Range(1, count).Select(id => $"192.0.2.{id}").ToArray());

    private static DnsCandidateResult Ranked(string provider, string address, double time, int losses = 0,
        DnsFiltering filtering = DnsFiltering.Unfiltered, DnsProtocol protocol = DnsProtocol.Udp,
        DnsCandidateSource source = DnsCandidateSource.Catalog)
    {
        var candidate = new DnsCandidate(address, provider, provider, filtering, true, protocol, AddressFamily.InterNetwork,
            address, 53, null, null, source);
        var attempts = Enumerable.Range(0, 10).Select(index => new DnsAttemptResult(
            (DnsCategory)((index % 3) + (int)DnsCategory.Cached),
            index < losses ? DnsAttemptStatus.Timeout : DnsAttemptStatus.Success, 0, true, false, time)).ToArray();
        var stats = DnsRanking.Statistics(attempts);
        return new(candidate, DnsCandidateState.Measured, stats, attempts.GroupBy(attempt => attempt.Category)
            .ToDictionary(group => group.Key, DnsRanking.Statistics),
            DnsDiagnosis.Passed, DnsDiagnosis.Passed, DnsDiagnosis.Passed, DnsDiagnosis.Passed,
            new(null, null, 0, null, null), new(10, 10, 10, losses, 0, 0, 0), attempts);
    }
}
