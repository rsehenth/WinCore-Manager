using System.IO;
using System.Globalization;
using WinCoreManager.Localization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinCoreManager.Services.Benchmark;

/// <summary>
/// Histórico local de execuções. Port de <c>history()</c>/<c>save_run()</c>/<c>delete_run()</c>/<c>clear_history()</c> de
/// stellarhub/engine/benchmark.py (StellarHub 3.0.0, GPL-3.0): um arquivo JSON na pasta de dados do WinCore (portátil
/// quando o WinCore é portátil), mais recente primeiro, no máximo <see cref="MaxRuns"/>, gravação atômica e arquivo
/// danificado preservado como .bad em vez de sobrescrito. Nada sai do computador.
/// </summary>
public sealed class BenchmarkHistory(string path)
{
    public const int MaxRuns = 300;
    public const long MaxFileBytes = 16L * 1024 * 1024;
    private readonly Lock _lock = new();

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        WriteIndented = false,
    };

    public string Path { get; } = path;

    public IReadOnlyList<BenchmarkRun> Load()
    {
        lock (_lock) return Read();
    }

    public BenchmarkRun Save(BenchmarkRun run)
    {
        lock (_lock)
        {
            var runs = Read().ToList();
            var at = run.At == default ? DateTimeOffset.Now : run.At;
            var ids = runs.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            var id = $"r{at.ToUnixTimeMilliseconds()}";
            for (var n = 1; ids.Contains(id); n++) id = $"r{at.ToUnixTimeMilliseconds()}-{n}";
            var saved = run with { Id = id, At = at };
            runs.Add(saved);
            Write(runs);
            return saved;
        }
    }

    public bool Delete(string id)
    {
        lock (_lock)
        {
            var runs = Read().ToList();
            var removed = runs.RemoveAll(r => r.Id == id);
            if (removed > 0) Write(runs);
            return removed > 0;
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

    private IReadOnlyList<BenchmarkRun> Read()
    {
        if (!File.Exists(Path)) return [];
        try
        {
            if (new FileInfo(Path).Length > MaxFileBytes) throw new JsonException("History file exceeds size limit.");
            var file = JsonSerializer.Deserialize<HistoryFile>(File.ReadAllText(Path, Encoding.UTF8), Json);
            return (file?.Runs ?? []).Where(r => r is not null && !string.IsNullOrEmpty(r.Id))
                .OrderByDescending(r => r.At).ToArray();
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException)
        {
            // um arquivo danificado é guardado à parte em vez de ser sobrescrito sem aviso
            try { File.Move(Path, Path + ".bad", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return [];
        }
    }

    private void Write(IEnumerable<BenchmarkRun> runs)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = $"{Path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        var file = new HistoryFile(1, runs.OrderByDescending(r => r.At).Take(MaxRuns).ToArray());
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, file, Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, Path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private sealed record HistoryFile(int V, BenchmarkRun[] Runs);

    public static string ExportJson(IEnumerable<BenchmarkRun> runs) =>
        JsonSerializer.Serialize(runs.Select(run => run with
        {
            Hardware = run.Hardware is { } hardware ? hardware with { RamConfiguration = null } : null,
            Disk = run.Disk is { } disk ? disk with { TargetFingerprint = null } : null,
        }), new JsonSerializerOptions(Json) { WriteIndented = true });

    /// <summary>CSV com uma linha por execução e as métricas principais (separador vírgula, cultura invariável).</summary>
    public static string ExportCsv(IEnumerable<BenchmarkRun> runs)
    {
        string[] header =
        [
            "id", "at", "kind", "outcome", "methodology", "engine", "seconds", "score", "provisional", "partial", "missing", "cpu", "gpu", "memory", "disk",
            "cpu_threads", "cpu_sha256_st", "cpu_sha256_mt", "gpu_fill_fps", "gpu_geo_fps", "gpu_renderer", "gpu_software",
            "mem_copy_gbs", "mem_read_gbs", "mem_write_gbs", "mem_latency_ns", "disk_drive", "disk_size_mb",
            "disk_seq_q8_read", "disk_seq_q8_write", "disk_seq_q1_read", "disk_seq_q1_write", "disk_rnd_q32_read", "disk_rnd_q32_write",
            "disk_rnd_q1_read", "disk_rnd_q1_write", "net_host", "net_latency_ms", "net_jitter_ms", "net_down_mbps", "net_up_mbps",
            "stress_target", "stress_elapsed", "stress_reason", "stress_errors", "stress_cpu_temp_max", "stress_gpu_temp_max",
            "hw_cpu", "hw_gpu", "hw_ram_bytes", "error",
        ];
        var builder = new StringBuilder().AppendLine(string.Join(',', header));
        foreach (var r in runs)
        {
            var d = r.Disk?.Tests;
            double? Disk(string key, bool write) => d is not null && d.TryGetValue(key, out var t) ? write ? t.Write : t.Read : null;
            object?[] row =
            [
                r.Id, r.At.ToString("O", CultureInfo.InvariantCulture), r.Kind, r.Outcome, r.Methodology, r.EngineVersion, r.Seconds,
                r.Score, r.Provisional || BenchmarkScoring.IsProvisional(r), r.Partial, string.Join(' ', r.Missing), r.Cpu?.Score, r.Gpu?.Score, r.Memory?.Score, r.Disk?.Score,
                r.Cpu?.Threads, Get(r.Cpu?.Single, "sha256"), Get(r.Cpu?.Multi, "sha256"), r.Gpu?.Fill, r.Gpu?.Geometry, r.Gpu?.Renderer,
                r.Gpu?.Software, r.Memory?.Copy, r.Memory?.Read, r.Memory?.Write, r.Memory?.Latency, r.Disk?.Drive,
                r.Disk is { } disk ? StorageSize.Megabytes((long)disk.SizeMb * StorageSize.Mebibyte) : null,
                Disk("seq_q8", false), Disk("seq_q8", true), Disk("seq_q1", false), Disk("seq_q1", true),
                Disk("rnd_q32", false), Disk("rnd_q32", true), Disk("rnd_q1", false), Disk("rnd_q1", true),
                r.Network?.Host, r.Network?.Latency, r.Network?.Jitter, r.Network?.Down, r.Network?.Up,
                r.Stress?.Target, r.Stress?.Elapsed, r.Stress?.Reason, r.Stress?.Errors, r.Stress?.CpuTempMax, r.Stress?.GpuTempMax,
                r.Hardware?.Cpu, r.Hardware?.Gpu, r.Hardware?.RamBytes, r.Error,
            ];
            builder.AppendLine(string.Join(',', row.Select(Cell)));
        }
        return builder.ToString();

        static double? Get(IReadOnlyDictionary<string, double>? values, string key) =>
            values is not null && values.TryGetValue(key, out var v) ? StorageSize.BinaryMegabytesToDecimal(v) : null;
    }

    internal static string Cell(object? value)
    {
        var text = value switch
        {
            null => "",
            bool b => b ? "true" : "false",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
        // aspas e fórmulas: o CSV pode ser aberto em planilhas (inclui prefixos com espaços, tab ou CR)
        var trimmed = text.TrimStart();
        if (text.Length > 0 && ("=+-@\t\r".Contains(text[0]) || (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]))) &&
            !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            text = "'" + text;
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }
}
