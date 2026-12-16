using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network;

public sealed class NetworkHistoryStore
{
    public const int MaxRuns = 20;
    public const long MaxFileBytes = 8L * 1024 * 1024;
    private readonly Lock _lock = new();

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        WriteIndented = false,
    };

    public string Path { get; }

    public NetworkHistoryStore(string path) => Path = path;

    public IReadOnlyList<NetworkScanRun> Load()
    {
        lock (_lock) return Read();
    }

    public NetworkScanRun? FindPreviousEquivalent(AdapterInfo adapter, string rangeText)
    {
        lock (_lock)
        {
            var runs = Read();
            var adapterName = TextSanitizer.Clean(adapter.Name, 200);
            return runs.FirstOrDefault(run =>
                string.Equals(run.RangeText, rangeText, StringComparison.OrdinalIgnoreCase) &&
                (!string.IsNullOrEmpty(adapter.Id) && !string.IsNullOrEmpty(run.AdapterId)
                    ? string.Equals(run.AdapterId, adapter.Id, StringComparison.Ordinal)
                    : string.Equals(run.AdapterName, adapterName, StringComparison.OrdinalIgnoreCase)));
        }
    }

    public NetworkScanRun Save(NetworkScanRun run)
    {
        lock (_lock)
        {
            var runs = Read().ToList();
            var at = run.At == default ? DateTimeOffset.Now : run.At;
            var ids = runs.Select(existing => existing.Id).ToHashSet(StringComparer.Ordinal);
            var id = $"n{at.ToUnixTimeMilliseconds()}";
            for (var suffix = 1; ids.Contains(id); suffix++) id = $"n{at.ToUnixTimeMilliseconds()}-{suffix}";
            var saved = Sanitize(run, id, at);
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

    private IReadOnlyList<NetworkScanRun> Read()
    {
        if (!File.Exists(Path)) return [];
        try
        {
            if (new FileInfo(Path).Length > MaxFileBytes)
                throw new JsonException("Network history file exceeds size limit.");
            var file = JsonSerializer.Deserialize<HistoryFile>(File.ReadAllText(Path, Encoding.UTF8), Json);
            if (file?.Runs is null) return [];
            return file.Runs
                .Where(run => run is not null && !string.IsNullOrWhiteSpace(run.Id))
                .Select((run, index) => Sanitize(run, run.Id, run.At == default ? DateTimeOffset.MinValue : run.At))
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

    private void Write(IEnumerable<NetworkScanRun> runs)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var ordered = runs
            .Where(run => run is not null)
            .GroupBy(run => run.Id, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderByDescending(run => run.At)
            .Take(MaxRuns)
            .ToList();

        byte[] payload = Serialize(ordered);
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

    private static byte[] Serialize(IReadOnlyList<NetworkScanRun> runs)
    {
        using var memory = new MemoryStream();
        JsonSerializer.Serialize(memory, new HistoryFile(1, runs.ToArray()), Json);
        return memory.ToArray();
    }

    private static NetworkScanRun Sanitize(NetworkScanRun run, string id, DateTimeOffset at) => new()
    {
        Id = TextSanitizer.Clean(id, 64),
        At = at,
        AdapterId = TextSanitizer.Clean(run.AdapterId, 128),
        AdapterName = TextSanitizer.Clean(run.AdapterName, 200),
        AdapterKind = TextSanitizer.Clean(run.AdapterKind, 32),
        AdapterAddress = TextSanitizer.Clean(run.AdapterAddress, 64),
        RangeText = TextSanitizer.Clean(run.RangeText, 128),
        Outcome = run.Outcome,
        TotalEvaluated = Math.Clamp(run.TotalEvaluated, 0, NetworkScanOptions.MaxHosts),
        DetectedCount = Math.Clamp(run.DetectedCount, 0, NetworkScanOptions.MaxHosts),
        InconclusiveCount = Math.Clamp(run.InconclusiveCount, 0, NetworkScanOptions.MaxHosts),
        NoResponseCount = Math.Clamp(run.NoResponseCount, 0, NetworkScanOptions.MaxHosts),
        Devices = (run.Devices ?? []).Take(NetworkScanOptions.MaxHosts).Select(device => new NetworkScanDevice
        {
            Address = TextSanitizer.Clean(device.Address, 64),
            Hostname = TextSanitizer.Clean(device.Hostname, 255),
            MacAddress = TextSanitizer.Clean(device.MacAddress, 32),
            IsLocallyAdministered = device.IsLocallyAdministered,
            Vendor = TextSanitizer.Clean(device.Vendor, 160),
            State = device.State,
            Method = device.Method,
            EvidenceType = device.EvidenceType,
            EvidenceFreshness = device.EvidenceFreshness,
            IsGateway = device.IsGateway,
            IsSelf = device.IsSelf,
            LatencyMs = device.LatencyMs is { } latency && double.IsFinite(latency) ? latency : null,
        }).ToArray(),
    };

    private sealed record HistoryFile(int V, NetworkScanRun[] Runs);
}

internal static class TextSanitizer
{
    public static string Clean(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var builder = new StringBuilder(Math.Min(value.Length, maxLength));
        foreach (var character in value)
        {
            if (char.IsControl(character)) continue;
            if (builder.Length >= maxLength) break;
            builder.Append(character);
        }
        return builder.ToString().Trim();
    }
}
