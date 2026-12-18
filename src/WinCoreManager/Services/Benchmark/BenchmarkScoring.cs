namespace WinCoreManager.Services.Benchmark;

/// <summary>
/// Normalização do WinCore Score. Port de stellarhub/engine/benchmark.py (<c>_geo</c>, <c>score_*</c>, <c>overall</c>),
/// StellarHub 3.0.0, GPL-3.0. 1000 pontos = valor de referência; o dobro do desempenho = o dobro dos pontos.
/// Os valores de referência vêm do conjunto ativo (<see cref="BenchmarkMethodology.Active"/>) e podem ser substituídos
/// sem mudar as fórmulas; as unidades são as das medições do próprio motor. As referências de CPU da WCS-1 são
/// provisórias: os kernels .NET (BLAKE2b gerenciado, zlib-ng) não são idênticos aos do CPython, então os pontos de CPU
/// não são comparáveis ao StellarHub Score. Documentação: docs/BENCHMARK.md e docs/BENCHMARK-CALIBRATION.md.
/// </summary>
public static class BenchmarkScoring
{
    public const string EngineVersion = "1.0.0";

    /// <summary>Metodologia em vigor: a do conjunto de referências ativo.</summary>
    public static string Methodology => BenchmarkMethodology.Active.Methodology;

    public static IReadOnlyDictionary<string, double> CpuSingleRef => BenchmarkMethodology.Active.CpuSingle;
    public static IReadOnlyDictionary<string, double> CpuMultiRef => BenchmarkMethodology.Active.CpuMulti;
    public static (double Copy, double Read, double Write, double Latency) MemoryRef => BenchmarkMethodology.Active.Memory;
    public static IReadOnlyDictionary<string, double> DiskRef => BenchmarkMethodology.Active.Disk;
    public static (double Fill, double Geometry) GpuRef => BenchmarkMethodology.Active.Gpu;

    public static readonly (double Single, double Multi) CpuWeights = (0.35, 0.65);
    public static readonly IReadOnlyDictionary<string, double> DiskWeights = new Dictionary<string, double>
    {
        ["seq_q8_read"] = .2, ["seq_q8_write"] = .15, ["rnd_q32_read"] = .15, ["rnd_q1_read"] = .3, ["rnd_q1_write"] = .2,
    };
    public static readonly IReadOnlyDictionary<string, double> OverallWeights = new Dictionary<string, double>
        { ["cpu"] = .30, ["gpu"] = .30, ["disk"] = .25, ["memory"] = .15 };

    public static readonly string[] Components = ["cpu", "gpu", "memory", "disk"];

    /// <summary>As referências de processador do conjunto ativo ainda não estão calibradas para os kernels .NET (ver docs/BENCHMARK.md).</summary>
    public static bool CpuReferencesProvisional => BenchmarkMethodology.Active.CpuProvisional;

    /// <summary>Uma pontuação da metodologia ativa que inclui o processador provisório é exibida e exportada como provisória.</summary>
    public static bool IsProvisional(BenchmarkRun run) =>
        CpuReferencesProvisional && run.Methodology == Methodology && run.Cpu?.Score is not null;

    /// <summary>
    /// Classificação de desempenho derivada apenas da pontuação frente à referência (1000 pontos = desktop intermediário,
    /// a mesma âncora da normalização): Básico &lt; 600; Intermediário 600–1499; Alto desempenho 1500–2999; Entusiasta ≥ 3000.
    /// Com a média geométrica, alcançar 1500 (ou 3000) pontos exige ~1,5× (ou ~3×) a referência em todos os componentes;
    /// os cortes são tão provisórios quanto a WCS-1 e serão revisados na calibração. A classificação não indica desempenho
    /// em jogos específicos nem identifica gargalos, e não substitui as informações de parcial e provisório.
    /// </summary>
    public static BenchmarkTier? Tier(int? score) => score switch
    {
        not > 0 => null,
        < 600 => BenchmarkTier.Basic,
        < 1500 => BenchmarkTier.Intermediate,
        < 3000 => BenchmarkTier.HighPerformance,
        _ => BenchmarkTier.Enthusiast,
    };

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

    public static int? CpuPart(IReadOnlyDictionary<string, double> rates, bool multi, BenchmarkReferenceSet? references = null)
    {
        var reference = multi ? (references ?? BenchmarkMethodology.Active).CpuMulti : (references ?? BenchmarkMethodology.Active).CpuSingle;
        return Points(Geo(reference.Select(r => ((double?)(rates.TryGetValue(r.Key, out var v) ? v / r.Value : 0), 1d))));
    }

    public static int? Cpu(int? single, int? multi)
    {
        var s = single is > 0 ? single : null;
        var m = multi is > 0 ? multi : null;
        if (s is null || m is null) return s ?? m;
        return Points(Math.Pow(s.Value / 1000d, CpuWeights.Single) * Math.Pow(m.Value / 1000d, CpuWeights.Multi));
    }

    public static int? Memory(double? copy, double? read, double? write, double? latency, BenchmarkReferenceSet? references = null)
    {
        var r = (references ?? BenchmarkMethodology.Active).Memory;
        var bandwidth = Geo([(copy / r.Copy, 1), (read / r.Read, 1), (write / r.Write, 1)]);
        if (bandwidth is null) return null;
        return latency is > 0
            ? Points(Math.Pow(bandwidth.Value, 0.8) * Math.Pow(r.Latency / latency.Value, 0.2))
            : Points(bandwidth);
    }

    public static int? Disk(IReadOnlyDictionary<string, DiskTestResult> tests, BenchmarkReferenceSet? references = null)
    {
        var diskRef = (references ?? BenchmarkMethodology.Active).Disk;
        return Points(Geo(DiskWeights.Select(entry =>
        {
            var split = entry.Key.LastIndexOf('_');
            var test = entry.Key[..split];
            var write = entry.Key[(split + 1)..] == "write";
            double? value = tests.TryGetValue(test, out var result) ? write ? result.Write : result.Read : null;
            return (value / diskRef[entry.Key], entry.Value);
        })));
    }

    public static int? Gpu(double? fill, double? geometry, BenchmarkReferenceSet? references = null)
    {
        var g = (references ?? BenchmarkMethodology.Active).Gpu;
        return Points(Geo([((fill ?? 0) / g.Fill, 1), ((geometry ?? 0) / g.Geometry, 1)]));
    }

    /// <summary>Componentes ausentes são ignorados e os pesos renormalizados; <paramref name="missing"/> os lista.</summary>
    public static int? Overall(IReadOnlyDictionary<string, int?> scores, out IReadOnlyList<string> missing)
    {
        missing = Components.Where(c => !scores.TryGetValue(c, out var v) || v is not > 0).ToArray();
        return Points(Geo(OverallWeights.Select(w => ((double?)((scores.TryGetValue(w.Key, out var v) ? v ?? 0 : 0) / 1000d), w.Value))));
    }
}
