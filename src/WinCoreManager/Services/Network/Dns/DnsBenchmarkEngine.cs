using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using DnsClient;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Scanner;

namespace WinCoreManager.Services.Network.Dns;

public sealed class DnsBenchmarkEngine
{
    public const string OperationName = "dns.benchmark";
    private const int FailureLimit = 6;
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);
    private static readonly DnsProbe[] WarmQuestions =
    [
        new("microsoft.com", QueryType.A, DnsExpectation.Positive),
        new("wikipedia.org", QueryType.A, DnsExpectation.Positive),
    ];
    // Shared positive names keep performance rounds comparable. Cache residency is unknown.
    private static readonly string[] RotatingQuestions =
    [
        "iana.org", "example.net", "kernel.org", "mozilla.org", "ubuntu.com",
        "www.w3.org", "www.python.org", "www.debian.org", "www.gnu.org", "www.ietf.org",
        "www.ripe.net", "www.icann.org", "www.rfc-editor.org", "www.apache.org", "www.freebsd.org",
    ];
    private static readonly DnsProbe DotCom = new("com", QueryType.NS, DnsExpectation.Positive);
    private readonly INetworkOperationGate _operations;
    private readonly NetworkSocketGate _sockets;
    private readonly IDnsTransportFactory _transports;
    private readonly INetworkChangeWatcher _watcher;
    private readonly object _lifecycle = new();
    private Task<DnsBenchmarkResult>? _active;
    private CancellationTokenSource? _stop;
    private bool _closing;

    internal DnsBenchmarkEngine(INetworkOperationGate operations, NetworkSocketGate sockets,
        IDnsTransportFactory transports, INetworkChangeWatcher watcher)
    {
        _operations = operations;
        _sockets = sockets;
        _transports = transports;
        _watcher = watcher;
    }

    public bool IsRunning
    {
        get { lock (_lifecycle) return _active is { IsCompleted: false }; }
    }

    public Task<DnsBenchmarkResult> RunAsync(DnsBenchmarkPlan plan,
        IProgress<DnsBenchmarkProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var queries = plan.Candidates.Sum(candidate => DnsBenchmarkPlanner.AuxiliaryQueries(candidate, plan.Mode) +
            (DnsBenchmarkPlanner.ShouldMeasure(candidate) ? plan.SamplesPerCandidate : 0));
        if (plan.Candidates.Count is < 1 or > DnsBenchmarkPlanner.MaxCandidates ||
            plan.Candidates.Select(candidate => candidate.Key).Distinct(StringComparer.Ordinal).Count() != plan.Candidates.Count ||
            plan.Concurrency is < 1 or > DnsBenchmarkPlanner.MaxConcurrency || plan.SamplesPerCandidate is < 10 or > 50 ||
            queries != plan.PlannedQueries || queries > DnsBenchmarkPlanner.MaxQueries ||
            plan.Timeout.TotalMilliseconds is < 500 or > 5000 || plan.Deadline <= TimeSpan.Zero ||
            plan.Deadline > TimeSpan.FromSeconds(180))
            throw new ArgumentException("Invalid DNS benchmark plan.", nameof(plan));

        lock (_lifecycle)
        {
            if (_closing)
                return Task.FromResult(EmptyResult(plan, DnsBenchmarkState.Interrupted, "ApplicationClosing"));
            var lease = _operations.TryAcquire(OperationName);
            if (lease is null)
                return Task.FromResult(EmptyResult(plan, DnsBenchmarkState.Failed, "NetworkOperationBusy"));

            var stop = new CancellationTokenSource();
            _stop = stop;
            _active = Task.Run(async () =>
            {
                try
                {
                    using (lease)
                        return await ExecuteAsync(plan, progress, stop.Token, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    lock (_lifecycle)
                    {
                        if (ReferenceEquals(_stop, stop))
                            _stop = null;
                        stop.Dispose();
                    }
                }
            });
            return _active;
        }
    }

    public void Cancel()
    {
        lock (_lifecycle) _stop?.Cancel();
    }

    public async Task ShutdownAsync()
    {
        Task? active;
        lock (_lifecycle)
        {
            _closing = true;
            _stop?.Cancel();
            active = _active;
        }
        if (active is not null)
            await active.ConfigureAwait(false);
    }

    private async Task<DnsBenchmarkResult> ExecuteAsync(DnsBenchmarkPlan plan, IProgress<DnsBenchmarkProgress>? progress,
        CancellationToken stop, CancellationToken caller)
    {
        var timer = Stopwatch.StartNew();
        using var deadline = new CancellationTokenSource(plan.Deadline);
        using var networkChanged = new CancellationTokenSource();
        using var run = CancellationTokenSource.CreateLinkedTokenSource([deadline.Token, networkChanged.Token, stop, caller]);
        var token = run.Token;
        var expectedNx = plan.Mode == DnsBenchmarkMode.Quick ? 1 : 2;
        var states = plan.Candidates.Select(candidate => new CandidateRun(candidate, plan)).ToArray();
        var progressLock = new object();
        var dirty = new HashSet<CandidateRun>();
        var eta = new OperationEta();
        var lastReport = TimeSpan.Zero;
        var status = DnsBenchmarkState.Completed;
        string? reason = null;

        void HandleNetworkChange(object? sender, EventArgs args)
        {
            try { networkChanged.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        _watcher.Changed += HandleNetworkChange;
        try
        {
            _watcher.Start();
            Report(DnsBenchmarkState.Running, [], Sum(states, false), null);
            var measured = states.Where(state => DnsBenchmarkPlanner.ShouldMeasure(state.Candidate)).ToArray();
            await RoundAsync(measured, DnsCategory.Precheck, _ => DnsDiagnostics.Precheck).ConfigureAwait(false);
            foreach (var warm in WarmQuestions)
                await RoundAsync(measured, DnsCategory.Warmup, _ => warm).ConfigureAwait(false);

            var categories = Schedule(plan.SamplesPerCandidate);
            Random.Shared.Shuffle(categories.AsSpan());
            var warmIndex = 0;
            var rotatingIndex = 0;
            var rotatingQuestions = RotatingQuestions.ToArray();
            Random.Shared.Shuffle(rotatingQuestions.AsSpan());
            foreach (var category in categories)
            {
                var fixedProbe = category switch
                {
                    DnsCategory.Cached => WarmQuestions[warmIndex++ % WarmQuestions.Length],
                    DnsCategory.DotCom => DotCom,
                    _ => new DnsProbe(rotatingQuestions[rotatingIndex++ % rotatingQuestions.Length],
                        QueryType.A, DnsExpectation.Positive),
                };
                await RoundAsync(measured, category, _ => fixedProbe).ConfigureAwait(false);
            }

            await RoundAsync(states, DnsCategory.Dnssec, _ => DnsDiagnostics.GoodSignature, Slot.GoodSignature).ConfigureAwait(false);
            await RoundAsync(states, DnsCategory.Dnssec, _ => DnsDiagnostics.BadSignature, Slot.BadSignature).ConfigureAwait(false);
            var invalid = new DnsProbe(RandomLabel() + ".invalid", QueryType.A, DnsExpectation.NxDomain);
            await RoundAsync(states, DnsCategory.NxDomain, _ => invalid, Slot.Invalid).ConfigureAwait(false);
            if (expectedNx == 2)
            {
                var test = new DnsProbe(RandomLabel() + ".test", QueryType.A, DnsExpectation.NxDomain);
                await RoundAsync(states, DnsCategory.NxDomain, _ => test, Slot.Test).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (Volatile.Read(ref _closing) || networkChanged.IsCancellationRequested || deadline.IsCancellationRequested)
            {
                status = DnsBenchmarkState.Interrupted;
                reason = Volatile.Read(ref _closing) ? "ApplicationClosing" :
                    networkChanged.IsCancellationRequested ? "NetworkChanged" : "TimeLimit";
            }
            else
            {
                status = DnsBenchmarkState.Cancelled;
                reason = "UserCancelled";
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.dns", error, "DNS benchmark failed");
            status = DnsBenchmarkState.Failed;
            reason = "UnexpectedError";
        }
        finally
        {
            _watcher.Stop();
            _watcher.Changed -= HandleNetworkChange;
            foreach (var state in states)
                state.Transport?.Dispose();
        }

        var counts = Sum(states, true);
        if (status == DnsBenchmarkState.Completed && counts.Omitted > 0)
        {
            status = DnsBenchmarkState.Partial;
            reason = "CandidatesSkipped";
        }

        var results = states.Select(state => Snapshot(state, true)).ToArray();
        Report(status, results, counts, null);
        return new(plan, status, timer.Elapsed, Array.AsReadOnly(results),
            DnsRanking.Build(results, plan.SamplesPerCandidate), counts, reason);

        async Task RoundAsync(CandidateRun[] candidates, DnsCategory category,
            Func<CandidateRun, DnsProbe> probeFor, Slot slot = Slot.None)
        {
            token.ThrowIfCancellationRequested();
            var scheduled = candidates.Where(candidate => !candidate.SkipRemaining).ToArray();
            Random.Shared.Shuffle(scheduled.AsSpan());
            await Parallel.ForEachAsync(scheduled, new ParallelOptions
            {
                CancellationToken = token,
                MaxDegreeOfParallelism = Math.Min(plan.Concurrency, _sockets.Limit),
            }, async (candidate, roundToken) =>
            {
                var probe = probeFor(candidate);
                DnsExchange exchange;
                using (await _sockets.AcquireAsync(roundToken).ConfigureAwait(false))
                {
                    candidate.Transport ??= _transports.Open(candidate.Candidate);
                    exchange = await candidate.Transport.QueryAsync(probe, plan.Timeout, roundToken).ConfigureAwait(false);
                }

                lock (progressLock)
                {
                    candidate.Observe(category, slot, probe, exchange);
                    if (candidate.SkipRemaining)
                    {
                        candidate.Transport.Dispose();
                        candidate.Transport = null;
                    }
                    if (progress is null)
                        return;
                    dirty.Add(candidate);
                    var now = timer.Elapsed;
                    if (now - lastReport < ProgressInterval)
                        return;
                    lastReport = now;
                    var counts = Sum(states, false);
                    eta.Observe(now, new(counts.Finalized, counts.Planned - counts.Omitted - counts.Interrupted));
                    var estimate = eta.At(now);
                    Report(DnsBenchmarkState.Running, dirty.Select(state => Snapshot(state, false)).ToArray(), counts,
                        estimate.State == NetworkEtaState.Available ? estimate.Remaining : null);
                    dirty.Clear();
                }
            }).ConfigureAwait(false);
        }

        DnsCandidateResult Snapshot(CandidateRun state, bool final)
        {
            // External controls are opt-in and measured once per diagnostic name.
            var controlConfirmed = state.NxStatuses.Any(entry =>
                entry.Value == DnsAttemptStatus.UnexpectedAnswer && states.Any(control =>
                    !ReferenceEquals(state, control) &&
                    control.Candidate.Source.HasFlag(DnsCandidateSource.Control) &&
                    !string.Equals(control.Candidate.Address, state.Candidate.Address, StringComparison.Ordinal) &&
                    control.NxStatuses.TryGetValue(entry.Key, out var value) && value == DnsAttemptStatus.Success));
            return state.Snapshot(expectedNx, controlConfirmed, final);
        }

        void Report(DnsBenchmarkState current, IReadOnlyList<DnsCandidateResult> updates, DnsPhaseCounts counts,
            TimeSpan? remaining)
        {
            if (progress is null)
                return;
            try
            {
                progress.Report(new(current, states.Length, counts.Planned, counts.Finalized, counts.Omitted, counts.Interrupted,
                    (double)counts.Finalized / counts.Planned, remaining, updates));
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                DiagnosticTrace.Operation("network.dns.progress", error, "DNS progress callback failed");
            }
        }
    }

    private static string RandomLabel() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));

    private static DnsCategory[] Schedule(int samples)
    {
        var cached = samples / 2;
        var uncached = samples == 30 ? 10 : (int)Math.Round(samples * .3, MidpointRounding.AwayFromZero);
        return [.. Enumerable.Repeat(DnsCategory.Cached, cached),
            .. Enumerable.Repeat(DnsCategory.UncachedApproximation, uncached),
            .. Enumerable.Repeat(DnsCategory.DotCom, samples - cached - uncached)];
    }

    private static DnsPhaseCounts Sum(IEnumerable<CandidateRun> states, bool final)
    {
        var counts = states.Select(state => state.Counts(final)).ToArray();
        return new(counts.Sum(count => count.Planned), counts.Sum(count => count.Dispatched),
            counts.Sum(count => count.Finalized), counts.Sum(count => count.ObservedFailures),
            counts.Sum(count => count.SkippedByFailFast), counts.Sum(count => count.Omitted), counts.Sum(count => count.Interrupted));
    }

    private static DnsBenchmarkResult EmptyResult(DnsBenchmarkPlan plan, DnsBenchmarkState state, string reason) =>
        new(plan, state, TimeSpan.Zero, [], [], new(plan.PlannedQueries, 0, 0, 0, 0, plan.PlannedQueries, 0), reason);

    private enum Slot { None, GoodSignature, BadSignature, Invalid, Test }

    private sealed class CandidateRun(DnsCandidate candidate, DnsBenchmarkPlan plan)
    {
        private readonly List<DnsAttemptResult> _attempts = [];
        private readonly List<DnsConnection> _connections = [];
        private DnsReply? _goodSignature;
        private DnsReply? _badSignature;
        private DnsDiagnosis _connectivity = DnsDiagnosis.NotRun;
        private int _consecutiveFailures;
        private int _interrupted;
        private int _interruptedDispatched;
        private bool _localIpv6Unavailable;
        private int Planned => DnsBenchmarkPlanner.AuxiliaryQueries(candidate, plan.Mode) +
            (DnsBenchmarkPlanner.ShouldMeasure(candidate) ? plan.SamplesPerCandidate : 0);

        public DnsCandidate Candidate => candidate;
        public IDnsTransport? Transport { get; set; }
        public Dictionary<Slot, DnsAttemptStatus> NxStatuses { get; } = [];
        public bool SkipRemaining => _consecutiveFailures >= FailureLimit || _localIpv6Unavailable;

        public void Observe(DnsCategory category, Slot slot, DnsProbe probe, DnsExchange exchange)
        {
            if (exchange.Connection is { } connection)
                _connections.Add(connection);
            if (exchange.Interrupted)
            {
                _interrupted++;
                if (exchange.Dispatched)
                    _interruptedDispatched++;
                return;
            }

            var result = DnsDiagnostics.Classify(candidate, probe, exchange);
            _attempts.Add(new(category, result, exchange.Reply?.Code, exchange.Dispatched, exchange.Connection is not null,
                double.IsFinite(exchange.ElapsedMs) ? exchange.ElapsedMs : null));
            _consecutiveFailures = exchange.Error is null ? 0 : _consecutiveFailures + 1;
            if (exchange.Reply is not null)
                _connectivity = DnsDiagnosis.Passed;
            else if (category == DnsCategory.Precheck)
                _connectivity = result == DnsAttemptStatus.LocalNetworkUnavailable
                    ? DnsDiagnosis.Failed : DnsDiagnosis.Inconclusive;
            if (!_attempts.Any(attempt => attempt.Status == DnsAttemptStatus.Success) &&
                candidate.Family == AddressFamily.InterNetworkV6 &&
                result == DnsAttemptStatus.LocalNetworkUnavailable)
                _localIpv6Unavailable = true;

            if (slot == Slot.GoodSignature)
                _goodSignature = exchange.Reply;
            else if (slot == Slot.BadSignature)
                _badSignature = exchange.Reply;
            else if (slot != Slot.None)
                NxStatuses[slot] = result;
        }

        public DnsPhaseCounts Counts(bool final)
        {
            var remaining = Planned - _attempts.Count - _interrupted;
            return new(Planned, _attempts.Count(attempt => attempt.QueryDispatched) + _interruptedDispatched,
                _attempts.Count, _attempts.Count(attempt => attempt.Status is not
                    (DnsAttemptStatus.Success or DnsAttemptStatus.DeclaredFilterSuspected)),
                _consecutiveFailures >= FailureLimit ? remaining : 0, final || SkipRemaining ? remaining : 0, _interrupted);
        }

        public DnsCandidateResult Snapshot(int expectedNx, bool controlConfirmed, bool final)
        {
            var measured = _attempts.Where(attempt => DnsRanking.IsMeasurement(attempt.Category)).ToArray();
            var measuredStats = DnsRanking.Statistics(measured);
            var breakdown = Enum.GetValues<DnsCategory>().ToDictionary(category => category,
                category => DnsRanking.Statistics(_attempts.Where(attempt => attempt.Category == category)));
            var nx = DnsDiagnostics.EvaluateNxDomain(NxStatuses.Values.ToArray(), expectedNx, controlConfirmed);
            var anomalous = _attempts.Count(attempt => attempt.Status == DnsAttemptStatus.UnexpectedAnswer &&
                attempt.Category != DnsCategory.NxDomain);
            var anomaly = nx == DnsDiagnosis.Failed || anomalous >= 2 ? DnsDiagnosis.Failed :
                anomalous == 1 ? DnsDiagnosis.Inconclusive : nx;
            var state = _localIpv6Unavailable ? DnsCandidateState.LocalIpv6Unavailable :
                _consecutiveFailures >= FailureLimit ? DnsCandidateState.FailFast :
                !DnsBenchmarkPlanner.ShouldMeasure(candidate) ? DnsCandidateState.ControlOnly :
                measured.Length > 0 ? DnsCandidateState.Measured : DnsCandidateState.Pending;
            var initial = _connections.FirstOrDefault();
            var reconnects = _connections.Skip(1).ToArray();
            return new(candidate, state, measuredStats,
                new ReadOnlyDictionary<DnsCategory, DnsStatistics>(breakdown),
                DnsDiagnostics.EvaluateDnssec(_goodSignature, _badSignature,
                    _attempts.Any(attempt => attempt.Category == DnsCategory.Dnssec)),
                nx, anomaly, _connectivity,
                new(initial?.ConnectMs, initial?.HandshakeMs, reconnects.Length,
                    reconnects.Length == 0 ? null : reconnects.Sum(connection => connection.ConnectMs),
                    reconnects.Any(connection => connection.HandshakeMs.HasValue)
                        ? reconnects.Sum(connection => connection.HandshakeMs ?? 0) : null),
                Counts(final), final ? Array.AsReadOnly(_attempts.ToArray()) : []);
        }
    }
}
