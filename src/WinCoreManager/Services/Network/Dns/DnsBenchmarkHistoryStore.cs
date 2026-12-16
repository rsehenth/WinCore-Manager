using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

public sealed class DnsHistoryRun
{
    public string Id { get; init; } = string.Empty;
    public DateTimeOffset At { get; init; }
    public string? AdapterId { get; init; }
    public string AdapterName { get; init; } = string.Empty;
    public DnsBenchmarkMode Mode { get; init; }
    public DnsBenchmarkState State { get; init; }
    public TimeSpan Elapsed { get; init; }
    public string? Reason { get; init; }
    public int CatalogVersion { get; init; }
    public int RequestedSamples { get; init; }
    public int SamplesPerCandidate { get; init; }
    public int Concurrency { get; init; }
    public int TimeoutMs { get; init; }
    public int DeadlineSeconds { get; init; }
    public int PlannedQueries { get; init; }
    public DnsPhaseCounts Queries { get; init; } = new(0, 0, 0, 0, 0, 0, 0);
    public IReadOnlyList<DnsCandidateResult> Candidates { get; init; } = [];
    public IReadOnlyList<DnsRankGroup> Ranking { get; init; } = [];
    public IReadOnlyList<DnsProtocol> Protocols { get; init; } = [];
    public IReadOnlyList<AddressFamily> Families { get; init; } = [];

    public static DnsHistoryRun FromResult(DnsBenchmarkResult result, string? adapterName, DateTimeOffset? at = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        var plan = result.Plan;
        var protocols = plan.Candidates.Select(c => c.Protocol).Distinct().Order().ToArray();
        var families = plan.Candidates.Select(c => c.Family).Distinct().Order().ToArray();
        return new DnsHistoryRun
        {
            At = at ?? DateTimeOffset.Now,
            AdapterId = plan.AdapterId,
            AdapterName = adapterName ?? string.Empty,
            Mode = plan.Mode,
            State = result.State,
            Elapsed = result.Elapsed,
            Reason = result.Reason,
            CatalogVersion = plan.CatalogVersion,
            RequestedSamples = plan.RequestedSamples,
            SamplesPerCandidate = plan.SamplesPerCandidate,
            Concurrency = plan.Concurrency,
            TimeoutMs = (int)Math.Clamp(plan.Timeout.TotalMilliseconds, 500, 5000),
            DeadlineSeconds = (int)Math.Clamp(plan.Deadline.TotalSeconds, 1, 180),
            PlannedQueries = plan.PlannedQueries,
            Queries = result.Queries,
            Candidates = result.Candidates.ToArray(),
            Ranking = result.Ranking.ToArray(),
            Protocols = protocols,
            Families = families,
        };
    }

    public DnsBenchmarkResult ToBenchmarkResult()
    {
        var plan = new DnsBenchmarkPlan(
            Mode,
            CatalogVersion > 0 ? CatalogVersion : 1,
            AdapterId,
            Candidates.Select(c => c.Candidate).ToArray(),
            Math.Clamp(RequestedSamples, 10, 50),
            Math.Clamp(SamplesPerCandidate, 10, 50),
            Math.Clamp(Concurrency, 1, DnsBenchmarkPlanner.MaxConcurrency),
            TimeSpan.FromMilliseconds(Math.Clamp(TimeoutMs, 500, 5000)),
            TimeSpan.FromSeconds(Math.Clamp(DeadlineSeconds, 1, 180)),
            Math.Max(0, PlannedQueries));

        var ranking = Ranking.Count > 0
            ? Ranking
            : DnsRanking.Build(Candidates, plan.SamplesPerCandidate);

        return new DnsBenchmarkResult(plan, State, Elapsed, Candidates, ranking, Queries, Reason);
    }
}

public sealed record DnsHistoryCandidateDelta(
    string CandidateKey,
    string Name,
    string? Provider,
    DnsProtocol Protocol,
    AddressFamily Family,
    string Address,
    double BaselineMedianMs,
    double CurrentMedianMs,
    double MedianDeltaMs,
    double? BaselineSuccessRate,
    double? CurrentSuccessRate,
    double? SuccessRateDelta);

public sealed record DnsHistoryComparison(
    bool IsComparable,
    string? NonComparableReason,
    bool SameMode,
    bool SameSampleCount,
    bool SameAdapter,
    IReadOnlyList<DnsHistoryCandidateDelta> Deltas);

/// <summary>Local atomic history store for explicitly saved DNS benchmark runs.</summary>
public sealed class DnsBenchmarkHistoryStore
{
    public const int MaxRuns = 20;
    public const long MaxFileBytes = 8L * 1024 * 1024;
    private readonly Lock _lock = new();

    public string Path { get; }

    public DnsBenchmarkHistoryStore(string path) => Path = path;

    public IReadOnlyList<DnsHistoryRun> Load()
    {
        lock (_lock) return Read();
    }

    public DnsHistoryRun Save(DnsBenchmarkResult result, string? adapterName)
    {
        ArgumentNullException.ThrowIfNull(result);
        var entry = DnsHistoryRun.FromResult(result, adapterName);
        lock (_lock)
        {
            var runs = Read().ToList();
            var at = entry.At == default ? DateTimeOffset.Now : entry.At;
            var ids = runs.Select(existing => existing.Id).ToHashSet(StringComparer.Ordinal);
            var id = $"d{at.ToUnixTimeMilliseconds()}";
            for (var suffix = 1; ids.Contains(id); suffix++) id = $"d{at.ToUnixTimeMilliseconds()}-{suffix}";
            var saved = Sanitize(entry, id, at);
            runs.Add(saved);
            Write(runs);
            return saved;
        }
    }

    public int Clear()
    {
        lock (_lock)
        {
            var count = Read().Count;
            Write([]);
            return count;
        }
    }

    public static DnsHistoryComparison Compare(DnsHistoryRun baseline, DnsHistoryRun current)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(current);

        var baselineByKey = baseline.Candidates
            .Where(c => DnsBenchmarkPlanner.ShouldMeasure(c.Candidate) && c.Overall.MedianMs is { } m && double.IsFinite(m))
            .ToDictionary(c => c.Candidate.Key, StringComparer.Ordinal);

        var deltas = new List<DnsHistoryCandidateDelta>();
        foreach (var item in current.Candidates)
        {
            if (!DnsBenchmarkPlanner.ShouldMeasure(item.Candidate) || item.Overall.MedianMs is not { } currentMs || !double.IsFinite(currentMs))
                continue;
            if (!baselineByKey.TryGetValue(item.Candidate.Key, out var prior) || prior.Overall.MedianMs is not { } priorMs)
                continue;

            var delta = currentMs - priorMs;
            double? rateDelta = item.Overall.SuccessRate is { } cr && prior.Overall.SuccessRate is { } pr ? cr - pr : null;
            deltas.Add(new DnsHistoryCandidateDelta(
                item.Candidate.Key,
                item.Candidate.Name,
                item.Candidate.Provider,
                item.Candidate.Protocol,
                item.Candidate.Family,
                item.Candidate.Address,
                priorMs,
                currentMs,
                delta,
                prior.Overall.SuccessRate,
                item.Overall.SuccessRate,
                rateDelta));
        }

        if (deltas.Count == 0)
        {
            return new DnsHistoryComparison(
                false,
                "NoEquivalentCandidates",
                baseline.Mode == current.Mode,
                baseline.SamplesPerCandidate == current.SamplesPerCandidate,
                string.Equals(baseline.AdapterId, current.AdapterId, StringComparison.Ordinal),
                []);
        }

        return new DnsHistoryComparison(
            true,
            null,
            baseline.Mode == current.Mode,
            baseline.SamplesPerCandidate == current.SamplesPerCandidate,
            string.Equals(baseline.AdapterId, current.AdapterId, StringComparison.Ordinal),
            deltas.OrderBy(d => d.Protocol).ThenBy(d => d.Family).ThenBy(d => d.CurrentMedianMs).ToArray());
    }

    private IReadOnlyList<DnsHistoryRun> Read()
    {
        if (!File.Exists(Path)) return [];
        try
        {
            if (new FileInfo(Path).Length > MaxFileBytes)
                throw new JsonException("DNS benchmark history file exceeds size limit.");
            var file = JsonSerializer.Deserialize<HistoryFile>(File.ReadAllText(Path, Encoding.UTF8), NetworkHistoryStore.Json);
            if (file?.Runs is null) return [];
            return file.Runs
                .Where(run => run is not null && !string.IsNullOrWhiteSpace(run.Id))
                .Select(run => Sanitize(run, run.Id, run.At == default ? DateTimeOffset.MinValue : run.At))
                .OrderByDescending(run => run.At)
                .Take(MaxRuns)
                .ToArray();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            try
            {
                if (File.Exists(Path)) File.Move(Path, Path + ".bad", overwrite: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return [];
        }
    }

    private void Write(IEnumerable<DnsHistoryRun> runs)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var ordered = runs
            .Where(run => run is not null)
            .GroupBy(run => run.Id, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderByDescending(run => run.At)
            .Take(MaxRuns)
            .ToList();

        var payload = Serialize(ordered);
        while (payload.Length > MaxFileBytes && ordered.Count > 0)
        {
            ordered.RemoveAt(ordered.Count - 1);
            payload = Serialize(ordered);
        }

        var temp = $"{Path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(payload, 0, payload.Length);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, Path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static byte[] Serialize(IReadOnlyList<DnsHistoryRun> runs)
    {
        using var memory = new MemoryStream();
        JsonSerializer.Serialize(memory, new HistoryFile(1, runs.ToArray()), NetworkHistoryStore.Json);
        return memory.ToArray();
    }

    private static DnsHistoryRun Sanitize(DnsHistoryRun run, string id, DateTimeOffset at)
    {
        var candidates = (run.Candidates ?? [])
            .Take(DnsBenchmarkPlanner.MaxCandidates)
            .Select(SanitizeCandidateResult)
            .ToArray();

        return new DnsHistoryRun
        {
            Id = TextSanitizer.Clean(id, 64),
            At = at,
            AdapterId = string.IsNullOrWhiteSpace(run.AdapterId) ? null : TextSanitizer.Clean(run.AdapterId, 128),
            AdapterName = TextSanitizer.Clean(run.AdapterName, 200),
            Mode = Enum.IsDefined(run.Mode) ? run.Mode : DnsBenchmarkMode.Quick,
            State = Enum.IsDefined(run.State) ? run.State : DnsBenchmarkState.Completed,
            Elapsed = run.Elapsed < TimeSpan.Zero ? TimeSpan.Zero : run.Elapsed,
            Reason = string.IsNullOrWhiteSpace(run.Reason) ? null : TextSanitizer.Clean(run.Reason, 64),
            CatalogVersion = Math.Max(1, run.CatalogVersion),
            RequestedSamples = Math.Clamp(run.RequestedSamples, 10, 50),
            SamplesPerCandidate = Math.Clamp(run.SamplesPerCandidate, 10, 50),
            Concurrency = Math.Clamp(run.Concurrency, 1, DnsBenchmarkPlanner.MaxConcurrency),
            TimeoutMs = Math.Clamp(run.TimeoutMs, 500, 5000),
            DeadlineSeconds = Math.Clamp(run.DeadlineSeconds, 1, 180),
            PlannedQueries = Math.Max(0, run.PlannedQueries),
            Queries = run.Queries,
            Candidates = candidates,
            Ranking = DnsRanking.Build(candidates, Math.Clamp(run.SamplesPerCandidate, 10, 50)),
            Protocols = (run.Protocols ?? []).Where(Enum.IsDefined).Distinct().ToArray(),
            Families = (run.Families ?? []).Where(Enum.IsDefined).Distinct().ToArray(),
        };
    }

    private static DnsCandidateResult SanitizeCandidateResult(DnsCandidateResult item)
    {
        var candidate = item.Candidate with
        {
            Key = TextSanitizer.Clean(item.Candidate.Key, 300),
            Name = TextSanitizer.Clean(item.Candidate.Name, 160),
            Provider = item.Candidate.Provider is null ? null : TextSanitizer.Clean(item.Candidate.Provider, 100),
            Address = TextSanitizer.Clean(item.Candidate.Address, 64),
            DohUri = item.Candidate.DohUri is null ? null : TextSanitizer.Clean(item.Candidate.DohUri, 1024),
            DotHost = item.Candidate.DotHost is null ? null : TextSanitizer.Clean(item.Candidate.DotHost, 255),
        };
        return item with
        {
            Candidate = candidate,
            Attempts = [], // Strip raw attempts from compact history file; summary stats and diagnostics are kept.
        };
    }

    private sealed record HistoryFile(int V, DnsHistoryRun[] Runs);
}
