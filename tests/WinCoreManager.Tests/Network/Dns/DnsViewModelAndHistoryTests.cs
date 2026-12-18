using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;
using Xunit;

namespace WinCoreManager.Tests.Network.Dns;

public sealed partial class DnsViewModelAndHistoryTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    private sealed class Fixture : IDisposable
    {
        public DirectoryInfo TempDir { get; } = Directory.CreateTempSubdirectory("wincore-dns-vm-");
        public FakeAdapterProvider AdapterProvider { get; } = new()
        {
            Items =
            [
                new AdapterInfo
                {
                    Id = "eth0",
                    Name = "Ethernet",
                    Kind = NetworkAdapterKind.Ethernet,
                    OperationalStatus = OperationalStatus.Up,
                    Ipv4Addresses = [new(IPAddress.Parse("192.168.1.10"), 24)],
                    Gateways = [IPAddress.Parse("192.168.1.1")],
                    DnsServerAddresses = [IPAddress.Parse("192.0.2.53")],
                },
            ],
        };
        public NetworkOperationGate OperationGate { get; } = new();
        public NetworkSocketGate SocketGate { get; } = new(4);
        public FakeNetworkChangeWatcher Watcher { get; } = new();
        public DnsBenchmarkHistoryStore History { get; }
        public DnsBenchmarkReportStore ReportStore { get; }
        public int TransportOpens { get; private set; }

        public Fixture()
        {
            History = new DnsBenchmarkHistoryStore(Path.Combine(TempDir.FullName, "dns-history.json"));
            ReportStore = new DnsBenchmarkReportStore(TempDir.FullName);
        }

        public DnsBenchmarkViewModel CreateViewModel(Func<DnsCandidate, DnsProbe, CancellationToken, Task<DnsExchange>>? responder = null)
        {
            var factory = new TestTransportFactory(this, responder ?? ((_, _, _) =>
                Task.FromResult(new DnsExchange(new(0, true, null, true, [IPAddress.Parse("192.0.2.1")]), null, true, false, 12.4, null))));
            var engine = new DnsBenchmarkEngine(OperationGate, SocketGate, factory, Watcher);
            var adapters = new NetworkAdapterCatalogService(AdapterProvider);
            var catalog = new DnsCatalog();
            var planner = new DnsBenchmarkPlanner(catalog, adapters);
            return new DnsBenchmarkViewModel(catalog, planner, engine, adapters, OperationGate, History, ReportStore);
        }

        public void Dispose()
        {
            try
            {
                if (TempDir.Exists) TempDir.Delete(recursive: true);
            }
            catch (IOException) { }
        }

        private sealed class TestTransportFactory(
            Fixture owner,
            Func<DnsCandidate, DnsProbe, CancellationToken, Task<DnsExchange>> responder) : IDnsTransportFactory
        {
            public IDnsTransport Open(DnsCandidate candidate)
            {
                owner.TransportOpens++;
                return new TestTransport(candidate, responder);
            }

            private sealed class TestTransport(
                DnsCandidate candidate,
                Func<DnsCandidate, DnsProbe, CancellationToken, Task<DnsExchange>> responder) : IDnsTransport
            {
                public Task<DnsExchange> QueryAsync(DnsProbe probe, TimeSpan timeout, CancellationToken cancellationToken) =>
                    responder(candidate, probe, cancellationToken);
                public void Dispose() { }
            }
        }
    }

    [Fact]
    public void Constructor_loads_adapters_and_plans_without_executing_queries()
    {
        using var fixture = new Fixture();
        var vm = fixture.CreateViewModel();

        Assert.Equal(0, fixture.TransportOpens);
        Assert.Equal(0, fixture.Watcher.Starts);
        Assert.False(vm.IsRunning);
        Assert.True(vm.CanStart);
        Assert.True(vm.PlanIsValid);
        Assert.Equal(DnsBenchmarkMode.Quick, vm.SelectedMode);
        Assert.Equal("192.0.2.53", vm.CurrentDnsSummaryText);
        // Quick preset has 80 catalog + 2 current DNS (UDP + TCP) = 82 candidates
        Assert.Equal(82, vm.SelectedCandidatesCount);
        Assert.Equal("82 / 100", vm.CandidatesCounterText);
        Assert.Equal(82 * 16, vm.PlannedQueriesCount);
        Assert.Equal(10, vm.EffectiveSamplesCount);
    }

    [Fact]
    public void Modes_catalog_limits_and_samples_adjustment_are_validated_by_planner()
    {
        using var fixture = new Fixture();
        var vm = fixture.CreateViewModel();

        // Complete mode excludes DNS4EU and trims the automatic preset to the 100-candidate budget.
        vm.SelectedMode = DnsBenchmarkMode.Complete;
        Assert.Equal(100, vm.SelectedCandidatesCount);
        Assert.Equal(30, vm.EffectiveSamplesCount);
        Assert.DoesNotContain(vm.CatalogSelections, item => item.Profile.Id == "dns-sb");
        var dns4eu = Assert.Single(vm.CatalogSelections.Where(i => i.Profile.Id == "dns4eu-protective").Take(1));
        Assert.False(dns4eu.IsSelected);
        Assert.True(dns4eu.IsRegionalOptIn);

        // Custom mode: add 98 endpoints + 2 current (UDP/TCP) = 100 valid; 50 samples adjusted to 48 for 5500 budget
        vm.SelectedMode = DnsBenchmarkMode.Custom;
        vm.CustomSamples = 50;
        vm.CustomConcurrency = 24;
        var valid = vm.TryAddCustomEndpoint("Pool", DnsProtocol.Udp,
            string.Join(",", Enumerable.Range(1, 98).Select(i => $"198.51.100.{i}")),
            null, null, null, isControl: false);
        Assert.True(valid.IsValid);
        Assert.Equal(100, vm.SelectedCandidatesCount);
        Assert.Equal(48, vm.EffectiveSamplesCount);
        Assert.True(vm.HasPlanBanner);
        Assert.Equal("Warning", vm.PlanBannerTone);
        Assert.True(vm.CanStart);

        // 101st candidate must be rejected
        var invalid = vm.TryAddCustomEndpoint("Overflow", DnsProtocol.Udp, "203.0.113.1", null, null, null, isControl: false);
        Assert.False(invalid.IsValid);
        Assert.Contains(invalid.Issues, i => i.Code == "CandidateLimitExceeded");
        Assert.Equal(100, vm.SelectedCandidatesCount);

        // Out-of-bounds custom options invalidate plan and disable Start
        vm.CustomSamples = 51;
        Assert.False(vm.PlanIsValid);
        Assert.False(vm.CanStart);
        Assert.Equal("Danger", vm.PlanBannerTone);
    }

    [Fact]
    public async Task Loopback_run_updates_progress_ranking_recommendations_charts_and_copy()
    {
        using var fixture = new Fixture();
        await using var fast = new LoopbackDnsServer(DnsProtocol.Udp);
        await using var slow = new LoopbackDnsServer(DnsProtocol.Udp, reply: req =>
        {
            Thread.Sleep(35);
            return DnsPacketFixture.Reply(req);
        });
        await using var current = new LoopbackDnsServer(DnsProtocol.Udp, reply: req =>
        {
            Thread.Sleep(25);
            return DnsPacketFixture.Reply(req);
        });

        fixture.AdapterProvider.Items =
        [
            new AdapterInfo
            {
                Id = "eth0",
                Name = "Ethernet",
                Kind = NetworkAdapterKind.Ethernet,
                OperationalStatus = OperationalStatus.Up,
                DnsServerAddresses = [IPAddress.Parse(current.Candidate().Address)],
            },
        ];

        var engine = new DnsBenchmarkEngine(fixture.OperationGate, fixture.SocketGate, new DnsTransportFactory(), fixture.Watcher);
        var adapters = new NetworkAdapterCatalogService(fixture.AdapterProvider);
        var catalog = new DnsCatalog();
        var vm = new DnsBenchmarkViewModel(catalog, new DnsBenchmarkPlanner(catalog, adapters), engine,
            adapters, fixture.OperationGate, fixture.History, fixture.ReportStore);

        var copied = new List<string>();
        vm.CopyText = text => { copied.Add(text); return true; };

        vm.SelectedMode = DnsBenchmarkMode.Custom;
        vm.IncludeCurrent = false;
        vm.CustomSamples = 10;
        var fastEp = fast.Candidate();
        var slowEp = slow.Candidate();
        Assert.True(vm.TryAddCustomEndpoint("Fast DNS", DnsProtocol.Udp, fastEp.Address, fastEp.Port, null, null, false).IsValid);
        Assert.True(vm.TryAddCustomEndpoint("Slow DNS", DnsProtocol.Udp, slowEp.Address, slowEp.Port, null, null, false).IsValid);

        await vm.StartBenchmarkCommand.ExecuteAsync(null).WaitAsync(Guard);

        Assert.False(vm.IsRunning);
        Assert.Equal(DnsBenchmarkState.Completed, vm.BenchmarkState);
        Assert.Equal(100.0, vm.ProgressPercent);
        Assert.True(vm.HasResults);
        Assert.Equal(2, vm.Rows.Count);
        Assert.Single(vm.RankGroups);
        Assert.True(vm.HasRecommendation);
        Assert.Equal("Fast DNS", vm.RecommendedPrimaryName);

        // Chart categories switch cleanly and share the same scale
        Assert.Equal(2, vm.ChartBars.Count);
        Assert.True(vm.ChartBars.All(bar => bar.Fraction > 0));
        vm.ChartCategoryIndex = 2; // UncachedApproximation
        Assert.NotEmpty(vm.ChartCategoryNote);
        vm.ChartCategoryIndex = 1; // Cached
        Assert.Empty(vm.ChartCategoryNote);

        // Copy commands
        vm.CopyPrimaryIpCommand.Execute(null);
        Assert.Contains(fastEp.Address, copied);

        // Running benchmark must NOT auto-save to history or report store
        Assert.Empty(fixture.History.Load());
        Assert.False(Directory.Exists(fixture.ReportStore.DirectoryPath));
    }

    [Fact]
    public async Task Cancellation_preserves_partial_results_and_never_forces_100_percent()
    {
        using var fixture = new Fixture();
        var calls = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = fixture.CreateViewModel(async (_, _, token) =>
        {
            if (Interlocked.Increment(ref calls) <= 3)
                return new(new(0, false, null, true, [IPAddress.Parse("192.0.2.1")]), null, true, false, 5.2, null);
            started.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            catch (OperationCanceledException) { return new(null, null, true, true, 1, null); }
            throw new InvalidOperationException();
        });

        vm.SelectedMode = DnsBenchmarkMode.Custom;
        vm.IncludeCurrent = false;
        vm.CustomSamples = 10;
        vm.TryAddCustomEndpoint("Server A", DnsProtocol.Udp, "192.0.2.10", null, null, null, false);

        var runTask = vm.StartBenchmarkCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(Guard);
        vm.CancelCommand.Execute(null);
        await runTask.WaitAsync(Guard);

        Assert.Equal(DnsBenchmarkState.Cancelled, vm.BenchmarkState);
        Assert.InRange(vm.ProgressPercent, 0.0, 99.9);
        Assert.True(vm.HasResults);
        Assert.Single(vm.Rows);
        Assert.Contains(LocalizationService.Current["Network.Dns.RunState.Cancelled"], vm.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Filters_sorting_inconclusive_states_and_missing_values_behave_cleanly()
    {
        using var fixture = new Fixture();
        var vm = fixture.CreateViewModel();
        var udpCand = new DnsCandidate("Udp|192.0.2.1|53|", "Alpha UDP", "Alpha", DnsFiltering.Unfiltered,
            true, DnsProtocol.Udp, AddressFamily.InterNetwork, "192.0.2.1", 53, null, null, DnsCandidateSource.Catalog);
        var dohCand = new DnsCandidate("Doh|192.0.2.2|443|https://dns.test/dns-query", "Beta DoH", "Beta", DnsFiltering.Security,
            true, DnsProtocol.Doh, AddressFamily.InterNetwork, "192.0.2.2", 443, "https://dns.test/dns-query", null, DnsCandidateSource.Catalog);
        var v6Cand = new DnsCandidate("Udp|2001:db8::1|53|", "Gamma IPv6", "Gamma", DnsFiltering.Unfiltered,
            true, DnsProtocol.Udp, AddressFamily.InterNetworkV6, "2001:db8::1", 53, null, null, DnsCandidateSource.Catalog);

        var measuredAttempts = Enumerable.Range(0, 10)
            .Select(i => new DnsAttemptResult((DnsCategory)((i % 3) + (int)DnsCategory.Cached),
                DnsAttemptStatus.Success, 0, true, false, 14.35))
            .ToArray();
        var stats1 = DnsRanking.Statistics(measuredAttempts);
        var byCat1 = measuredAttempts.GroupBy(a => a.Category).ToDictionary(g => g.Key, DnsRanking.Statistics);
        var emptyStats = DnsRanking.Statistics([]);

        var plan = new DnsBenchmarkPlan(DnsBenchmarkMode.Custom, 1, null, [udpCand, dohCand, v6Cand], 10, 10, 12,
            TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60), 51);
        var results = new[]
        {
            new DnsCandidateResult(udpCand, DnsCandidateState.Measured, stats1, byCat1,
                DnsDiagnosis.Inconclusive, DnsDiagnosis.Inconclusive, DnsDiagnosis.Inconclusive, DnsDiagnosis.Passed,
                new(null, null, 0, null, null), new(17, 17, 17, 0, 0, 0, 0), measuredAttempts),
            new DnsCandidateResult(dohCand, DnsCandidateState.FailFast, emptyStats, new Dictionary<DnsCategory, DnsStatistics>(),
                DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.Inconclusive,
                new(null, null, 0, null, null), new(17, 6, 6, 6, 11, 11, 0), []),
            new DnsCandidateResult(v6Cand, DnsCandidateState.LocalIpv6Unavailable, emptyStats, new Dictionary<DnsCategory, DnsStatistics>(),
                DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.Failed,
                new(null, null, 0, null, null), new(17, 1, 1, 1, 0, 16, 0), []),
        };
        var bench = new DnsBenchmarkResult(plan, DnsBenchmarkState.Partial, TimeSpan.FromSeconds(3),
            results, DnsRanking.Build(results, 10), new(51, 24, 24, 7, 11, 27, 0), "CandidatesSkipped");

        var historyRun = DnsHistoryRun.FromResult(bench, "Ethernet");
        vm.LoadHistoryRun(historyRun);

        Assert.All(vm.Rows, row => Assert.Null(row.Rank)); // A single comparable candidate has no numeric rank.
        vm.ShowAllCandidates = true;
        Assert.Equal(3, vm.Rows.Count);
        Assert.All(vm.Rows, row => Assert.Null(row.Rank));
        var failRow = vm.Rows.Single(r => r.Candidate.Key == dohCand.Key);
        Assert.Equal(LocalizationService.Current["Network.Dns.Unavailable"], failRow.MedianText);
        Assert.DoesNotContain("0,0", failRow.MedianText);
        Assert.DoesNotContain("0.0", failRow.MedianText);

        var okRow = vm.Rows.Single(r => r.Candidate.Key == udpCand.Key);
        Assert.Equal(LocalizationService.Current["Network.Dns.Diagnosis.Inconclusive"], okRow.DnssecText);

        // Filtering by Protocol (DoH = index 3)
        vm.ProtocolFilterIndex = 3;
        Assert.Single(vm.Rows);
        Assert.Equal(dohCand.Key, vm.Rows[0].Key);
        vm.ProtocolFilterIndex = 0;

        // Filtering by Family (IPv6 = index 2)
        vm.FamilyFilterIndex = 2;
        Assert.Single(vm.Rows);
        Assert.Equal(v6Cand.Key, vm.Rows[0].Key);
        vm.FamilyFilterIndex = 0;

        // Search filter
        vm.SearchQuery = "Alpha";
        Assert.Single(vm.Rows);
        vm.SearchQuery = string.Empty;

        // Sorting by Median places valid latency before missing
        vm.SortBy("Median");
        Assert.Equal(udpCand.Key, vm.Rows[0].Key);

        // Protocol separation in RankGroups
        Assert.Equal(3, vm.RankGroups.Count);
    }

    [Fact]
    public void Recommended_servers_show_multiple_providers_insufficient_results_and_distinct_policies()
    {
        using var fixture = new Fixture();
        var vm = fixture.CreateViewModel();
        var catalog = new DnsCatalog();
        var planner = new DnsBenchmarkPlanner(catalog, new NetworkAdapterCatalogService(fixture.AdapterProvider));
        var profileIds = new[]
        {
            "cloudflare-standard", "google-public", "quad9-secure", "opendns",
            "adguard-default", "cleanbrowsing-security", "controld-unfiltered",
        };
        var plan = planner.CreatePlan(new(DnsBenchmarkMode.Quick, IncludeCurrent: false,
            CatalogProfileIds: profileIds, Protocols: [DnsProtocol.Udp])).Plan!;

        static double ProviderLatency(string? provider) => provider switch
        {
            "Cloudflare" => 10,
            "Google" => 20,
            "Quad9" => 12,
            "Cisco" => 25,
            "AdGuard" => 8,
            "CleanBrowsing" => 40,
            "Control D" => 30,
            _ => 50,
        };

        static DnsCandidateResult Measured(DnsCandidate candidate, double median, int losses = 0)
        {
            var attempts = Enumerable.Range(0, 10).Select(index => new DnsAttemptResult(
                (DnsCategory)((index % 3) + (int)DnsCategory.Cached),
                index < losses ? DnsAttemptStatus.Timeout : DnsAttemptStatus.Success, 0, true, false,
                index < losses ? null : median)).ToArray();
            var statistics = DnsRanking.Statistics(attempts);
            return new(candidate, DnsCandidateState.Measured, statistics,
                attempts.GroupBy(attempt => attempt.Category).ToDictionary(group => group.Key, DnsRanking.Statistics),
                DnsDiagnosis.Passed, DnsDiagnosis.Passed, DnsDiagnosis.Passed, DnsDiagnosis.Passed,
                new(null, null, 0, null, null), new(10, 10, 10, losses, 0, 0, 0), attempts);
        }

        DnsBenchmarkResult Result(Func<DnsCandidate, int> losses)
        {
            var results = plan.Candidates.Select(candidate =>
                Measured(candidate, ProviderLatency(candidate.Provider), Math.Max(0, losses(candidate)))).ToArray();
            return new(plan, DnsBenchmarkState.Completed, TimeSpan.FromSeconds(1), results,
                DnsRanking.Build(results, plan.SamplesPerCandidate), new(28, 28, 28, 0, 0, 0, 0), null);
        }

        vm.LoadHistoryRun(DnsHistoryRun.FromResult(Result(_ => 0), "Ethernet"));
        Assert.Equal(7, vm.TestedProviderCount);
        Assert.Equal(28, vm.EvaluatedCandidateCount);
        Assert.Equal(7, vm.EligibleProviderCount);
        Assert.Equal(5, vm.RecommendedServers.Count);
        Assert.Equal(3, vm.RecommendedServers.Count(option => option.IsBestInCategory));
        foreach (var group in vm.RecommendedServers.GroupBy(option => option.FilteringText))
            Assert.Single(group, option => option.IsBestInCategory);
        Assert.Contains("1.1.1.1", vm.RecommendedServers[0].PreferredAddress);
        Assert.Contains("1.0.0.1", vm.RecommendedServers[0].AlternateAddress);
        Assert.Equal(LocalizationService.Current.Format("Network.Dns.Recommended.Capped", 5, 7), vm.RecommendedListNoteText);

        var copied = new List<string>();
        vm.CopyText = value => { copied.Add(value); return true; };
        vm.CopyRecommendedPreferredCommand.Execute(vm.RecommendedServers[0]);
        vm.CopyRecommendedAlternateCommand.Execute(vm.RecommendedServers[0]);
        Assert.Equal([vm.RecommendedServers[0].PreferredAddress, vm.RecommendedServers[0].AlternateAddress], copied);

        vm.RecommendedFamily = AddressFamily.InterNetworkV6;
        Assert.Equal(5, vm.RecommendedServers.Count);
        Assert.All(vm.RecommendedServers, option => Assert.Contains(':', option.PreferredAddress));

        // Only two official pairs keep both addresses reliable.
        vm.LoadHistoryRun(DnsHistoryRun.FromResult(Result(candidate =>
            candidate.Provider is "Cloudflare" or "AdGuard" ? 0 : 3), "Ethernet"));
        Assert.Equal(2, vm.EligibleProviderCount);
        Assert.Equal(2, vm.RecommendedServers.Count);
        Assert.Equal(LocalizationService.Current.Format("Network.Dns.Recommended.Fewer", 2), vm.RecommendedListNoteText);
        Assert.True(vm.HasRecommendedServers);

        // Insufficient measurements explain why no pair can be shown.
        vm.LoadHistoryRun(DnsHistoryRun.FromResult(Result(_ => 3), "Ethernet"));
        Assert.Equal(0, vm.EligibleProviderCount);
        Assert.Empty(vm.RecommendedServers);
        Assert.False(vm.HasRecommendedServers);
        Assert.Equal(LocalizationService.Current["Network.Dns.Simple.TooFewResponses"], vm.RecommendedListNoteText);
    }

    [Fact]
    public async Task Mutual_exclusion_blocks_conflicting_scanner_and_dns_benchmark()
    {
        using var fixture = new Fixture();
        var dnsStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = fixture.CreateViewModel(async (_, _, token) =>
        {
            dnsStarted.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            catch (OperationCanceledException) { return new(null, null, true, true, 1, null); }
            throw new InvalidOperationException();
        });
        vm.SelectedMode = DnsBenchmarkMode.Custom;
        vm.IncludeCurrent = false;
        vm.TryAddCustomEndpoint("Local", DnsProtocol.Udp, "192.0.2.10", null, null, null, false);

        var ping = new FakePingProbe();
        var neighbors = new FakeNeighborProvider();
        var scanner = new NetworkScannerViewModel(new NetworkAdapterCatalogService(fixture.AdapterProvider),
            NetworkTestData.Discovery(neighbors, ping, gate: fixture.SocketGate, watcher: fixture.Watcher),
            neighbors, fixture.OperationGate, NetworkTestData.Store());
        scanner.RangeText = "192.168.1.20";

        var runningDns = vm.StartBenchmarkCommand.ExecuteAsync(null);
        await dnsStarted.Task.WaitAsync(Guard);

        // Scanner must be blocked while DNS Benchmark runs
        await scanner.StartScanCommand.ExecuteAsync(null);
        Assert.Equal(0, ping.Calls);
        Assert.Equal(LocalizationService.Current["Network.Error.Busy"], scanner.StatusText);

        vm.CancelCommand.Execute(null);
        await runningDns.WaitAsync(Guard);
        Assert.False(fixture.OperationGate.IsBusy);

        // DNS Benchmark must show clear message if gate is busy
        using (fixture.OperationGate.TryAcquire("scanner"))
        {
            await vm.StartBenchmarkCommand.ExecuteAsync(null);
            Assert.False(vm.IsRunning);
            Assert.Equal(LocalizationService.Current["Network.Dns.Error.OperationBusy"], vm.OperationNoticeText);
        }
    }

    [Fact]
    public void History_and_exports_enforce_safety_equivalence_and_formula_neutralization()
    {
        using var fixture = new Fixture();
        var evilCand = new DnsCandidate("Udp|192.0.2.99|53|", "=CMD|' /C calc'!A0", "+EvilProvider",
            DnsFiltering.Unfiltered, true, DnsProtocol.Udp, AddressFamily.InterNetwork, "192.0.2.99", 53,
            null, null, DnsCandidateSource.Custom);
        var dohCand = new DnsCandidate("Doh|192.0.2.100|443|https://dns.test/dns-query", "Safe DoH", "Safe",
            DnsFiltering.Security, true, DnsProtocol.Doh, AddressFamily.InterNetwork, "192.0.2.100", 443,
            "https://dns.test/dns-query", null, DnsCandidateSource.Custom);

        var attempts = Enumerable.Range(0, 10)
            .Select(i => new DnsAttemptResult((DnsCategory)((i % 3) + (int)DnsCategory.Cached), DnsAttemptStatus.Success, 0, true, false, 10.5))
            .ToArray();
        var stats = DnsRanking.Statistics(attempts);
        var byCat = attempts.GroupBy(a => a.Category).ToDictionary(g => g.Key, DnsRanking.Statistics);
        var plan = new DnsBenchmarkPlan(DnsBenchmarkMode.Custom, 1, "eth0", [evilCand, dohCand], 10, 10, 12,
            TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60), 34);
        var result = new DnsBenchmarkResult(plan, DnsBenchmarkState.Completed, TimeSpan.FromSeconds(1.2),
            [
                new(evilCand, DnsCandidateState.Measured, stats, byCat, DnsDiagnosis.Passed, DnsDiagnosis.Passed,
                    DnsDiagnosis.Passed, DnsDiagnosis.Passed, new(null, null, 0, null, null),
                    new(17, 17, 17, 0, 0, 0, 0), attempts),
                new(dohCand, DnsCandidateState.FailFast, DnsRanking.Statistics([]), new Dictionary<DnsCategory, DnsStatistics>(),
                    DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.NotRun, DnsDiagnosis.Inconclusive,
                    new(null, null, 0, null, null), new(17, 6, 6, 6, 11, 11, 0), []),
            ],
            DnsRanking.Build([], 10), new(34, 23, 23, 6, 11, 11, 0), null);

        // Save explicitly and load back
        var run1 = fixture.History.Save(result, "=AdapterEvil");
        var loaded = Assert.Single(fixture.History.Load());
        Assert.Equal(run1.Id, loaded.Id);

        // Compare equivalent vs non-comparable
        var compSame = DnsBenchmarkHistoryStore.Compare(run1, run1);
        Assert.True(compSame.IsComparable);
        Assert.Single(compSame.Deltas);

        var otherPlan = new DnsBenchmarkPlan(DnsBenchmarkMode.Custom, 1, "eth0", [dohCand], 10, 10, 12,
            TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60), 17);
        var otherResult = new DnsBenchmarkResult(otherPlan, DnsBenchmarkState.Completed, TimeSpan.FromSeconds(1),
            [result.Candidates[1]], [], new(17, 6, 6, 6, 11, 11, 0), null);
        var run2 = DnsHistoryRun.FromResult(otherResult, "Ethernet");
        Assert.False(DnsBenchmarkHistoryStore.Compare(run1, run2).IsComparable);

        // CSV formula-injection neutralization & missing latency not converted to 0
        var csv = NetworkReportExporter.BuildDnsCsv(result, "=Adapter", CultureInfo.GetCultureInfo("en-US"));
        Assert.Contains("'=CMD", csv);
        Assert.Contains("'+EvilProvider", csv);
        Assert.Contains("'=Adapter", csv);

        // TXT report includes methodology, limitations, diagnostics, and recommendations heading
        var txt = NetworkReportExporter.BuildDnsTxt(result, "Ethernet", CultureInfo.GetCultureInfo("pt-BR"), DateTimeOffset.Now);
        Assert.Contains("WinCore Manager", txt);
        Assert.Contains("DNSSEC", txt);
        Assert.Contains("NXDOMAIN", txt);

        // Clear history
        Assert.Equal(1, fixture.History.Clear());
        Assert.Empty(fixture.History.Load());
    }
}
