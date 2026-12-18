using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.ViewModels;
using Xunit;

namespace WinCoreManager.Tests.Network.Dns;

public sealed partial class DnsTransportTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(DnsProtocol.Udp)]
    [InlineData(DnsProtocol.Tcp)]
    [InlineData(DnsProtocol.Doh)]
    [InlineData(DnsProtocol.Dot)]
    public async Task Engine_runs_the_real_plan_offline_and_reports_exact_phase_counts(DnsProtocol protocol)
    {
        using var certificates = protocol is DnsProtocol.Doh or DnsProtocol.Dot ? new DnsTestCertificates() : null;
        await using var server = new LoopbackDnsServer(protocol, certificate: certificates?.Server);
        var endpoint = server.Candidate();
        var request = new DnsBenchmarkRequest(DnsBenchmarkMode.Custom, IncludeCurrent: false,
            Samples: 10, Custom: [new("Local", protocol, [endpoint.Address], endpoint.Port, endpoint.DohUri, endpoint.DotHost)]);
        var plan = DnsPlanningAndRankingTests.Planner().CreatePlan(request).Plan!;
        var operations = new NetworkOperationGate();
        var sockets = new NetworkSocketGate(2);
        var progress = new ProgressRecorder();
        var engine = new DnsBenchmarkEngine(operations, sockets,
            certificates is null ? new DnsTransportFactory() : new DnsTransportFactory(certificates.Trust),
            new FakeNetworkChangeWatcher());

        var result = await engine.RunAsync(plan, progress).WaitAsync(Guard);

        Assert.Equal(DnsBenchmarkState.Completed, result.State);
        Assert.Equal(17, server.Queries);
        Assert.Equal(new DnsPhaseCounts(17, 17, 17, 0, 0, 0, 0), result.Queries);
        var row = Assert.Single(result.Candidates);
        Assert.Equal(10, row.Overall.ValidSamples);
        Assert.Equal(5, row.ByCategory[DnsCategory.Cached].ValidSamples);
        Assert.Equal(3, row.ByCategory[DnsCategory.UncachedApproximation].ValidSamples);
        Assert.Equal(2, row.ByCategory[DnsCategory.DotCom].ValidSamples);
        Assert.Equal(DnsDiagnosis.Passed, row.Dnssec);
        Assert.Equal(DnsDiagnosis.Passed, row.NxDomain);
        Assert.Equal(DnsDiagnosis.Passed, row.Connectivity);
        Assert.NotNull(Assert.Single(result.Ranking).Recommendation);
        Assert.Equal(DnsBenchmarkState.Completed, progress.Updates.Last().State);
        Assert.Equal(1, progress.Updates.Last().FractionFinalized);
        Assert.Contains("\"PlannedQueries\":17", JsonSerializer.Serialize(result));
        Assert.False(operations.IsBusy);
        Assert.Equal(0, sockets.ActiveCount);
    }

    [Fact]
    public async Task Quick_run_keeps_negative_diagnostics_out_of_performance_for_a_resolver_with_inconsistent_negatives()
    {
        var fake = new FakeFactory((_, probe, _) => Task.FromResult(new DnsExchange(
            probe.Expectation switch
            {
                // A valid empty response where the benchmark previously required NXDOMAIN.
                DnsExpectation.NxDomain => new DnsReply(0, false, null, false, []),
                DnsExpectation.BadSignature => new DnsReply(2, false, 6, false, []),
                _ => new DnsReply(0, true, null, true, [IPAddress.Parse("192.0.2.11")]),
            }, null, true, false, 6, null)));
        var engine = new DnsBenchmarkEngine(new NetworkOperationGate(), new NetworkSocketGate(), fake,
            new FakeNetworkChangeWatcher());
        var plan = DnsPlanningAndRankingTests.Planner().CreatePlan(new(DnsBenchmarkMode.Quick,
            IncludeCurrent: false, CatalogProfileIds: [], Custom: [DnsPlanningAndRankingTests.Endpoints(2)])).Plan!;
        var first = await engine.RunAsync(plan).WaitAsync(Guard);
        var second = await engine.RunAsync(plan).WaitAsync(Guard);

        foreach (var item in first.Candidates.Concat(second.Candidates))
        {
            Assert.Equal(10, item.Overall.Successful);
            Assert.Equal(1, item.Overall.SuccessRate);
            Assert.Equal(DnsDiagnosis.Inconclusive, item.NxDomain);
            Assert.Equal(3, item.ByCategory[DnsCategory.UncachedApproximation].ValidSamples);
            var previousSchedule = item.Attempts.Where(attempt => DnsRanking.IsMeasurement(attempt.Category))
                .Select(attempt => attempt.Category == DnsCategory.UncachedApproximation
                    ? attempt with { Status = DnsAttemptStatus.UnexpectedAnswer }
                    : attempt);
            Assert.Equal(.7, DnsRanking.Statistics(previousSchedule).SuccessRate);
        }
    }

    [Fact]
    public async Task Fail_fast_accounts_for_attempted_failures_and_unrun_probes()
    {
        var fake = new FakeFactory((_, _, _) => Task.FromResult(
            new DnsExchange(null, DnsAttemptStatus.Timeout, true, false, 500, null)));
        var engine = new DnsBenchmarkEngine(new NetworkOperationGate(), new NetworkSocketGate(), fake,
            new FakeNetworkChangeWatcher());
        var result = await engine.RunAsync(Plan(DnsPlanningAndRankingTests.Endpoints(1))).WaitAsync(Guard);

        Assert.Equal(DnsBenchmarkState.Partial, result.State);
        Assert.Equal(new DnsPhaseCounts(17, 6, 6, 6, 11, 11, 0), result.Queries);
        var candidate = Assert.Single(result.Candidates);
        Assert.Equal(DnsCandidateState.FailFast, candidate.State);
        Assert.Equal(3, candidate.Overall.Failures);
        Assert.Equal(DnsDiagnosis.NotRun, candidate.Dnssec);
        Assert.Equal(1, fake.Disposed);
    }

    [Fact]
    public async Task Missing_local_IPv6_route_is_distinct_from_resolver_timeout()
    {
        var fake = new FakeFactory((candidate, _, _) => Task.FromResult(
            new DnsExchange(null, candidate.Address.Contains(':')
                ? DnsAttemptStatus.LocalNetworkUnavailable : DnsAttemptStatus.Timeout, false, false, 10, null)));
        var engine = new DnsBenchmarkEngine(new NetworkOperationGate(), new NetworkSocketGate(), fake,
            new FakeNetworkChangeWatcher());

        var result = await engine.RunAsync(Plan(new("IPv4/IPv6", DnsProtocol.Udp, ["192.0.2.1", "2001:db8::1"])))
            .WaitAsync(Guard);

        var v6 = result.Candidates.Single(row => row.Candidate.Address.Contains(':'));
        Assert.Equal(DnsCandidateState.LocalIpv6Unavailable, v6.State);
        Assert.Equal(DnsDiagnosis.Failed, v6.Connectivity);
        Assert.Equal(16, v6.Queries.Omitted);
        Assert.Equal(0, v6.Queries.SkippedByFailFast);
        Assert.Equal(DnsDiagnosis.Inconclusive,
            result.Candidates.Single(row => !row.Candidate.Address.Contains(':')).Connectivity);
    }

    [Fact]
    public async Task Network_socket_limit_is_stricter_than_benchmark_concurrency()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sockets = new NetworkSocketGate(3);
        var fake = new FakeFactory(async (_, _, token) =>
        {
            if (sockets.ActiveCount == 3)
                started.TrySetResult();
            await release.Task.WaitAsync(token);
            return new(null, DnsAttemptStatus.Timeout, true, false, 10, null);
        });
        var engine = new DnsBenchmarkEngine(new NetworkOperationGate(), sockets, fake,
            new FakeNetworkChangeWatcher());
        var running = engine.RunAsync(Plan(DnsPlanningAndRankingTests.Endpoints(30), 24));

        await started.Task.WaitAsync(Guard);
        Assert.Equal(3, sockets.ActiveCount);
        release.SetResult();
        var result = await running.WaitAsync(Guard);
        Assert.Equal(30 * 6, result.Queries.Dispatched);
        Assert.Equal(0, sockets.ActiveCount);
        Assert.Equal(30, fake.Disposed);
    }

    [Theory]
    [InlineData("cancel", DnsBenchmarkState.Cancelled, "UserCancelled")]
    [InlineData("network", DnsBenchmarkState.Interrupted, "NetworkChanged")]
    [InlineData("shutdown", DnsBenchmarkState.Interrupted, "ApplicationClosing")]
    [InlineData("deadline", DnsBenchmarkState.Interrupted, "TimeLimit")]
    public async Task Interruption_preserves_completed_results_and_frees_resources(string interruption,
        DnsBenchmarkState expected, string reason)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource();
        var sockets = new NetworkSocketGate();
        var operations = new NetworkOperationGate();
        var watcher = new FakeNetworkChangeWatcher();
        var calls = 0;
        var fake = new FakeFactory(async (_, _, token) =>
        {
            if (Interlocked.Increment(ref calls) <= 5)
                return new(new(0, false, null, true, [IPAddress.Parse("192.0.2.1")]), null, true, false, 2, null);

            started.TrySetResult();
            try { await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, token); }
            catch (OperationCanceledException) { return new(null, null, true, true, 1, null); }
            throw new InvalidOperationException();
        });
        var engine = new DnsBenchmarkEngine(operations, sockets, fake, watcher);
        var plan = Plan(DnsPlanningAndRankingTests.Endpoints(1));
        if (interruption == "deadline")
            plan = new(plan.Mode, plan.CatalogVersion, plan.AdapterId, plan.Candidates.ToArray(),
                plan.RequestedSamples, plan.SamplesPerCandidate, plan.Concurrency, plan.Timeout, TimeSpan.FromSeconds(1),
                plan.PlannedQueries);

        var running = engine.RunAsync(plan, cancellationToken: cancel.Token);
        await started.Task.WaitAsync(Guard);
        if (interruption == "cancel")
            await cancel.CancelAsync();
        else if (interruption == "network")
            watcher.Raise();
        else if (interruption == "shutdown")
            await engine.ShutdownAsync().WaitAsync(Guard);

        var result = await running.WaitAsync(Guard);
        Assert.Equal(expected, result.State);
        Assert.Equal(reason, result.Reason);
        Assert.Equal(5, result.Queries.Finalized);
        Assert.Equal(1, result.Queries.Interrupted);
        Assert.Equal(6, result.Queries.Dispatched);
        Assert.Equal(11, result.Queries.Omitted);
        Assert.Equal(5, Assert.Single(result.Candidates).Attempts.Count);
        Assert.False(operations.IsBusy);
        Assert.Equal(0, sockets.ActiveCount);
        Assert.False(watcher.Started);
        Assert.Equal(1, fake.Disposed);
    }

    [Fact]
    public async Task Active_scanner_and_DNS_benchmark_block_each_other_using_the_same_gate()
    {
        var networkGate = new NetworkOperationGate();
        var socketGate = new NetworkSocketGate();
        var watcher = new FakeNetworkChangeWatcher();
        var provider = new FakeAdapterProvider { Items = [NetworkTestData.Adapter()] };
        var neighbors = new FakeNeighborProvider();
        var scannerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ping = new FakePingProbe
        {
            Handler = async (_, _, token) =>
            {
                scannerStarted.TrySetResult();
                await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException();
            },
        };
        var scanner = new NetworkScannerViewModel(new NetworkAdapterCatalogService(provider),
            NetworkTestData.Discovery(neighbors, ping, gate: socketGate, watcher: watcher), neighbors,
            networkGate, NetworkTestData.Store());
        scanner.RangeText = "192.168.1.20-192.168.1.20";

        var dnsStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeFactory(async (_, _, token) =>
        {
            dnsStarted.TrySetResult();
            try { await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, token); }
            catch (OperationCanceledException) { return new(null, null, true, true, 1, null); }
            throw new InvalidOperationException();
        });
        var engine = new DnsBenchmarkEngine(networkGate, socketGate, fake, watcher);
        var plan = Plan(DnsPlanningAndRankingTests.Endpoints(1));

        var scan = scanner.StartScanCommand.ExecuteAsync(null);
        await scannerStarted.Task.WaitAsync(Guard);
        var busy = await engine.RunAsync(plan).WaitAsync(Guard);
        Assert.Equal("NetworkOperationBusy", busy.Reason);
        scanner.CancelCommand.Execute(null);
        await scan.WaitAsync(Guard);

        var benchmark = engine.RunAsync(plan);
        await dnsStarted.Task.WaitAsync(Guard);
        var previousPings = ping.Calls;
        await scanner.StartScanCommand.ExecuteAsync(null).WaitAsync(Guard);
        Assert.Equal(previousPings, ping.Calls);
        engine.Cancel();
        await benchmark.WaitAsync(Guard);
        Assert.False(networkGate.IsBusy);
        Assert.Equal(0, socketGate.ActiveCount);
    }

    [Fact]
    public async Task Engine_rejects_inconsistent_or_oversized_plans_before_opening_a_socket()
    {
        var fake = new FakeFactory((_, _, _) => throw new InvalidOperationException());
        var engine = new DnsBenchmarkEngine(new NetworkOperationGate(), new NetworkSocketGate(), fake,
            new FakeNetworkChangeWatcher());
        var plan = Plan(DnsPlanningAndRankingTests.Endpoints(100));
        var excessive = new DnsBenchmarkPlan(plan.Mode, plan.CatalogVersion, null, plan.Candidates.ToArray(),
            50, 50, 24, plan.Timeout, plan.Deadline, 5700);
        Assert.Throws<ArgumentException>(() => { _ = engine.RunAsync(excessive); });
        Assert.Equal(0, fake.Opened);
        await engine.ShutdownAsync();
    }

    private static DnsBenchmarkPlan Plan(DnsEndpointSelection selection, int concurrency = 12) =>
        DnsPlanningAndRankingTests.Planner().CreatePlan(new(DnsBenchmarkMode.Custom, IncludeCurrent: false,
            Custom: [selection], Samples: 10, Concurrency: concurrency)).Plan!;

    private sealed class ProgressRecorder : IProgress<DnsBenchmarkProgress>
    {
        public ConcurrentQueue<DnsBenchmarkProgress> Updates { get; } = new();
        public void Report(DnsBenchmarkProgress value) => Updates.Enqueue(value);
    }

    private sealed class FakeFactory(Func<DnsCandidate, DnsProbe, CancellationToken, Task<DnsExchange>> respond)
        : IDnsTransportFactory
    {
        private int _disposed;
        private int _opened;
        public int Disposed => _disposed;
        public int Opened => _opened;

        public IDnsTransport Open(DnsCandidate candidate)
        {
            Interlocked.Increment(ref _opened);
            return new FakeTransport(this, candidate, respond);
        }

        private sealed class FakeTransport(FakeFactory parent, DnsCandidate candidate,
            Func<DnsCandidate, DnsProbe, CancellationToken, Task<DnsExchange>> respond) : IDnsTransport
        {
            public Task<DnsExchange> QueryAsync(DnsProbe probe, TimeSpan timeout, CancellationToken cancellationToken) =>
                respond(candidate, probe, cancellationToken);
            public void Dispose() => Interlocked.Increment(ref parent._disposed);
        }
    }
}
