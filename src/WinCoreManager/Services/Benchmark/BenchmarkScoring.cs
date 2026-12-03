namespace WinCoreManager.Services.Benchmark;

/// <summary>
/// Normalização do WinCore Score. Port de stellarhub/engine/benchmark.py (<c>_geo</c>, <c>score_*</c>, <c>overall</c>),
/// StellarHub 3.0.0, GPL-3.0. 1000 pontos = valor de referência; o dobro do desempenho = o dobro dos pontos.
/// As referências estão documentadas em docs/BENCHMARK.md. As de CPU são provisórias: os kernels .NET (BLAKE2b gerenciado,
/// zlib-ng) não são idênticos aos do CPython, então os pontos de CPU não são comparáveis ao StellarHub Score.
/// </summary>
public static class BenchmarkScoring
{
    public const string EngineVersion = "1.0.0";
    public const string Methodology = "WCS-1";

    public static readonly IReadOnlyDictionary<string, double> CpuSingleRef = new Dictionary<string, double>
        { ["sha256"] = 1330, ["blake2b"] = 495, ["zlib_c"] = 11.2, ["zlib_d"] = 246 };          // MB/s, 1 thread
    public static readonly IReadOnlyDictionary<string, double> CpuMultiRef = new Dictionary<string, double>
        { ["sha256"] = 8300, ["blake2b"] = 1830, ["zlib_c"] = 59.5, ["zlib_d"] = 890 };         // MB/s, todas as threads
    public static readonly (double Copy, double Read, double Write, double Latency) MemoryRef = (24, 52, 31, 78); // GB/s, ns
    public static readonly IReadOnlyDictionary<string, double> DiskRef = new Dictionary<string, double>
    {
        ["seq_q8_read"] = 6000, ["seq_q8_write"] = 5000, ["rnd_q32_read"] = 300, ["rnd_q1_read"] = 42, ["rnd_q1_write"] = 75,
    };                                                                                          // MB/s
    public static readonly (double Fill, double Geometry) GpuRef = (143, 383);                   // cenas por segundo, 1920x1080

    public static readonly (double Single, double Multi) CpuWeights = (0.35, 0.65);
    public static readonly IReadOnlyDictionary<string, double> DiskWeights = new Dictionary<string, double>
    {
        ["seq_q8_read"] = .2, ["seq_q8_write"] = .15, ["rnd_q32_read"] = .15, ["rnd_q1_read"] = .3, ["rnd_q1_write"] = .2,
    };
    public static readonly IReadOnlyDictionary<string, double> OverallWeights = new Dictionary<string, double>
        { ["cpu"] = .30, ["gpu"] = .30, ["disk"] = .25, ["memory"] = .15 };

    public static readonly string[] Components = ["cpu", "gpu", "memory", "disk"];

    /// <summary>Referências de processador ainda não calibradas para os kernels .NET (ver docs/BENCHMARK.md).</summary>
    public static bool CpuReferencesProvisional => true;

    /// <summary>Uma pontuação WCS-1 que inclui o processador é provisória e assim é exibida e exportada.</summary>
    public static bool IsProvisional(BenchmarkRun run) =>
        CpuReferencesProvisional && run.Methodology == Methodology && run.Cpu?.Score is not null;

    /// <summary>Média geométrica ponderada de (razão, peso); razões ausentes ou &lt;= 0 são ignoradas.</summary>
    public static double? Geo(IEnumerable<(double? Ratio, double Weight)> pairs)
    {
        double num = 0, den = 0;
        foreach (var (ratio, weight) in pairs)
        {
            if (ratio is not { } r || !(r > 0) || !double.IsFinite(r) || !(weight > 0) || !double.IsFinite(weight)) continue;
            num += weight * Math.Log(r);
            den += weight;
        }
        if (den <= 0) return null;
        var result = Math.Exp(num / den);
        return double.IsFinite(result) && result > 0 ? result : null;
    }

    public static int? Points(double? ratio)
    {
        if (ratio is not { } x || !(x > 0) || !double.IsFinite(x)) return null;
        var scaled = Math.Round(x * 1000, MidpointRounding.AwayFromZero);
        return double.IsFinite(scaled) ? (int)Math.Min(scaled, int.MaxValue) : int.MaxValue;
    }

    public static int? CpuPart(IReadOnlyDictionary<string, double> rates, bool multi)
    {
        var reference = multi ? CpuMultiRef : CpuSingleRef;
        return Points(Geo(reference.Select(r => ((double?)(rates.TryGetValue(r.Key, out var v) ? v / r.Value : 0), 1d))));
    }

    public static int? Cpu(int? single, int? multi)
    {
        var s = single is > 0 ? single : null;
        var m = multi is > 0 ? multi : null;
        if (s is null || m is null) return s ?? m;
        return Points(Math.Pow(s.Value / 1000d, CpuWeights.Single) * Math.Pow(m.Value / 1000d, CpuWeights.Multi));
    }

    public static int? Memory(double? copy, double? read, double? write, double? latency)
    {
        var r = MemoryRef;
        var bandwidth = Geo([(copy / r.Copy, 1), (read / r.Read, 1), (write / r.Write, 1)]);
        if (bandwidth is null) return null;
        return latency is > 0
            ? Points(Math.Pow(bandwidth.Value, 0.8) * Math.Pow(r.Latency / latency.Value, 0.2))
            : Points(bandwidth);
    }

    public static int? Disk(IReadOnlyDictionary<string, DiskTestResult> tests) =>
        Points(Geo(DiskWeights.Select(entry =>
        {
            var split = entry.Key.LastIndexOf('_');
            var test = entry.Key[..split];
            var write = entry.Key[(split + 1)..] == "write";
            double? value = tests.TryGetValue(test, out var result) ? write ? result.Write : result.Read : null;
            return (value / DiskRef[entry.Key], entry.Value);
        })));

    public static int? Gpu(double? fill, double? geometry) =>
        Points(Geo([((fill ?? 0) / GpuRef.Fill, 1), ((geometry ?? 0) / GpuRef.Geometry, 1)]));

    /// <summary>Componentes ausentes são ignorados e os pesos renormalizados; <paramref name="missing"/> os lista.</summary>
    public static int? Overall(IReadOnlyDictionary<string, int?> scores, out IReadOnlyList<string> missing)
    {
        missing = Components.Where(c => !scores.TryGetValue(c, out var v) || v is not > 0).ToArray();
        return Points(Geo(OverallWeights.Select(w => ((double?)((scores.TryGetValue(w.Key, out var v) ? v ?? 0 : 0) / 1000d), w.Value))));
    }
}
