using System.IO;
using System.Text;
using System.Text.Json;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Diagnostics;

public sealed class NetworkDiagnosticHistoryStore
{
    public const int MaxRuns = 20;
    public const long MaxFileBytes = 8L * 1024 * 1024;
    private readonly Lock _lock = new();

    public string Path { get; }

    public NetworkDiagnosticHistoryStore(string path) => Path = path;

    public IReadOnlyList<NetworkDiagnosticSnapshot> Load()
    {
        lock (_lock) return Read();
    }

    public NetworkDiagnosticSnapshot Save(NetworkDiagnosticSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_lock)
        {
            var runs = Read().ToList();
            var at = snapshot.At == default ? DateTimeOffset.Now : snapshot.At;
            var ids = runs.Select(existing => existing.Id).ToHashSet(StringComparer.Ordinal);
            var id = $"g{at.ToUnixTimeMilliseconds()}";
            for (var suffix = 1; ids.Contains(id); suffix++) id = $"g{at.ToUnixTimeMilliseconds()}-{suffix}";
            var saved = Sanitize(snapshot, id, at);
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

    private IReadOnlyList<NetworkDiagnosticSnapshot> Read()
    {
        if (!File.Exists(Path)) return [];
        try
        {
            if (new FileInfo(Path).Length > MaxFileBytes)
                throw new JsonException("Diagnostic history file exceeds size limit.");
            var file = JsonSerializer.Deserialize<HistoryFile>(File.ReadAllText(Path, Encoding.UTF8),
                NetworkHistoryStore.Json);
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

    private void Write(IEnumerable<NetworkDiagnosticSnapshot> runs)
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

    private static byte[] Serialize(IReadOnlyList<NetworkDiagnosticSnapshot> runs)
    {
        using var memory = new MemoryStream();
        JsonSerializer.Serialize(memory, new HistoryFile(1, runs.ToArray()), NetworkHistoryStore.Json);
        return memory.ToArray();
    }

    private static NetworkDiagnosticSnapshot Sanitize(NetworkDiagnosticSnapshot run, string id, DateTimeOffset at)
    {
        var checks = (run.Checks ?? [])
            .Where(check => check is not null && Enum.IsDefined(check.Kind))
            .Take(16)
            .Select(check => check with
            {
                MessageKey = TextSanitizer.Clean(check.MessageKey, 120),
                Target = check.Target is null ? null : TextSanitizer.Clean(check.Target, 255),
                LatencyMs = Finite(check.LatencyMs),
                State = Enum.IsDefined(check.State) ? check.State : DiagnosticCheckState.Skipped,
                Evidence = Enum.IsDefined(check.Evidence) ? check.Evidence : DiagnosticCheckEvidence.None,
            })
            .ToArray();
        return new NetworkDiagnosticSnapshot
        {
            Id = TextSanitizer.Clean(id, 64),
            At = at,
            AdapterId = TextSanitizer.Clean(run.AdapterId, 128),
            AdapterName = TextSanitizer.Clean(run.AdapterName, 200),
            AdapterKind = TextSanitizer.Clean(run.AdapterKind, 32),
            AdapterAddress = TextSanitizer.Clean(run.AdapterAddress, 64),
            Checks = checks,
            Latency = SanitizeLatency(run.Latency),
            Interruptions = Math.Clamp(run.Interruptions, 0, 10000),
            ConnectivityElapsed = ClampDuration(run.ConnectivityElapsed, TimeSpan.FromMinutes(2)),
            ConnectivityState = Enum.IsDefined(run.ConnectivityState) ? run.ConnectivityState : DiagnosticRunState.Completed,
            ConnectivityReason = run.ConnectivityReason is null ? null : TextSanitizer.Clean(run.ConnectivityReason, 64),
            Monitor = SanitizeMonitor(run.Monitor),
            Traceroute = SanitizeTraceroute(run.Traceroute),
            SpeedTest = SanitizeSpeedTest(run.SpeedTest),
            Findings = (run.Findings ?? [])
                .Where(finding => finding is not null)
                .Take(32)
                .Select(finding => finding with
                {
                    Code = TextSanitizer.Clean(finding.Code, 80),
                    MessageKey = TextSanitizer.Clean(finding.MessageKey, 120),
                    Arguments = (finding.Arguments ?? []).Take(8).Select(argument => TextSanitizer.Clean(argument, 160)).ToArray(),
                    Severity = Enum.IsDefined(finding.Severity) ? finding.Severity : DiagnosticFindingSeverity.Info,
                })
                .ToArray(),
        };
    }

    private static LatencySummary SanitizeLatency(LatencySummary? summary)
    {
        if (summary is null) return LatencySummary.Empty;
        return new LatencySummary(
            Math.Clamp(summary.Sent, 0, 100000),
            Math.Clamp(summary.Received, 0, 100000),
            Finite(summary.LossPercent),
            Finite(summary.MinMs),
            Finite(summary.MeanMs),
            Finite(summary.MedianMs),
            Finite(summary.MaxMs),
            Finite(summary.JitterMs));
    }

    private static StabilityMonitorResult? SanitizeMonitor(StabilityMonitorResult? monitor)
    {
        if (monitor is null) return null;
        var samples = (monitor.Samples ?? [])
            .Where(sample => sample is not null)
            .TakeLast(400)
            .Select(sample => new StabilitySample(sample.At, Finite(sample.RttMs), sample.AnyTargetSucceeded))
            .ToArray();
        return new StabilityMonitorResult
        {
            Mode = Enum.IsDefined(monitor.Mode) ? monitor.Mode : MonitoringMode.Quick,
            Status = Enum.IsDefined(monitor.Status) ? monitor.Status : StabilityMonitorStatus.Failed,
            Reason = monitor.Reason is null ? null : TextSanitizer.Clean(monitor.Reason, 64),
            AdapterId = TextSanitizer.Clean(monitor.AdapterId, 128),
            AdapterName = TextSanitizer.Clean(monitor.AdapterName, 200),
            At = monitor.At,
            PlannedDuration = ClampDuration(monitor.PlannedDuration, TimeSpan.FromMinutes(5)),
            Elapsed = ClampDuration(monitor.Elapsed, TimeSpan.FromMinutes(5)),
            Targets = (monitor.Targets ?? []).Take(3).Select(target => TextSanitizer.Clean(target, 64)).ToArray(),
            PrimaryTarget = monitor.PrimaryTarget is null ? null : TextSanitizer.Clean(monitor.PrimaryTarget, 64),
            Samples = samples,
            Latency = SanitizeLatency(monitor.Latency),
            LossPercent = Finite(monitor.LossPercent),
            JitterMs = Finite(monitor.JitterMs),
            Interruptions = Math.Clamp(monitor.Interruptions, 0, 1000),
            InterruptionDetails = (monitor.InterruptionDetails ?? []).Take(100).ToArray(),
            FailedTicks = Math.Clamp(monitor.FailedTicks, 0, 100000),
            InterfaceAttributionLimited = monitor.InterfaceAttributionLimited,
        };
    }

    private static TracerouteResult? SanitizeTraceroute(TracerouteResult? result)
    {
        if (result is null) return null;
        var hops = (result.Hops ?? []).Where(hop => hop is not null).Take(64).Select(hop => new TracerouteHopResult
        {
            Hop = Math.Clamp(hop.Hop, 1, 64),
            Address = hop.Address is null ? null : TextSanitizer.Clean(hop.Address, 64),
            LatencyMs = Finite(hop.LatencyMs),
            Status = Enum.IsDefined(hop.Status) ? hop.Status : TracerouteHopStatus.Timeout,
            Probes = (hop.Probes ?? []).Take(10).Select(probe => probe is null ? new TracerouteProbeReply(TracerouteHopStatus.Error, null, null) : new TracerouteProbeReply(
                Enum.IsDefined(probe.Status) ? probe.Status : TracerouteHopStatus.Error,
                probe.Address is null ? null : TextSanitizer.Clean(probe.Address, 64),
                Finite(probe.LatencyMs))).ToArray(),
        }).ToArray();
        return new TracerouteResult
        {
            TargetText = TextSanitizer.Clean(result.TargetText, 253),
            ResolvedAddress = result.ResolvedAddress is null ? null : TextSanitizer.Clean(result.ResolvedAddress, 64),
            Status = Enum.IsDefined(result.Status) ? result.Status : TracerouteResultStatus.Failed,
            Reason = result.Reason is null ? null : TextSanitizer.Clean(result.Reason, 64),
            At = result.At,
            Hops = hops,
            Elapsed = ClampDuration(result.Elapsed, TimeSpan.FromMinutes(2)),
            InterfaceAttributionLimited = result.InterfaceAttributionLimited,
        };
    }

    private static SpeedTestResult? SanitizeSpeedTest(SpeedTestResult? result)
    {
        if (result is null) return null;
        return new SpeedTestResult
        {
            Provider = Enum.IsDefined(result.Provider) ? result.Provider : SpeedTestProvider.Cloudflare,
            Status = Enum.IsDefined(result.Status) ? result.Status : SpeedTestStatus.Failed,
            Reason = result.Reason is null ? null : TextSanitizer.Clean(result.Reason, 64),
            At = result.At,
            ServerName = result.ServerName is null ? null : TextSanitizer.Clean(result.ServerName, 200),
            ServerEndpoint = result.ServerEndpoint is null ? null : TextSanitizer.Clean(result.ServerEndpoint, 255),
            DownloadMbps = Finite(result.DownloadMbps),
            UploadMbps = Finite(result.UploadMbps),
            IdleLatencyMs = Finite(result.IdleLatencyMs),
            DownloadLoadedLatencyMs = Finite(result.DownloadLoadedLatencyMs),
            UploadLoadedLatencyMs = Finite(result.UploadLoadedLatencyMs),
            JitterMs = Finite(result.JitterMs),
            PacketLossPercent = Finite(result.PacketLossPercent),
            BufferbloatMs = Finite(result.BufferbloatMs),
            Duration = ClampDuration(result.Duration, TimeSpan.FromMinutes(3)),
            DownloadedBytes = Math.Clamp(result.DownloadedBytes, 0, SpeedTestLimits.DefaultDataCapBytes * 4),
            UploadedBytes = Math.Clamp(result.UploadedBytes, 0, SpeedTestLimits.DefaultDataCapBytes * 4),
            DataCapBytes = Math.Clamp(result.DataCapBytes, 0, SpeedTestLimits.DefaultDataCapBytes * 4),
            LimitedByCap = result.LimitedByCap,
            LatencySamples = Math.Clamp(result.LatencySamples, 0, 1000),
            Limitations = (result.Limitations ?? []).Take(16).Select(limitation => TextSanitizer.Clean(limitation, 80)).ToArray(),
        };
    }

    private static double? Finite(double? value) =>
        value is { } number && double.IsFinite(number) ? number : null;

    private static TimeSpan ClampDuration(TimeSpan value, TimeSpan max) =>
        value < TimeSpan.Zero ? TimeSpan.Zero : value > max ? max : value;

    private sealed record HistoryFile(int V, NetworkDiagnosticSnapshot[] Runs);
}
