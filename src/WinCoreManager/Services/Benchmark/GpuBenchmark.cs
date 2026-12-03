using System.Text.RegularExpressions;

namespace WinCoreManager.Services.Benchmark;

/// <summary>Resultado bruto das duas cenas WebGL2, como o host gráfico mediu.</summary>
public sealed record GpuMeasurement(double? Fill, double? Geometry, string RawRenderer, double Seconds);

/// <summary>Carga e medição gráficas. Implementado pela interface (WebView2); o motor só interpreta o resultado.</summary>
public interface IGpuBenchmarkHost : IGpuStressLoad
{
    Task<GpuMeasurement> MeasureAsync(IProgress<BenchmarkProgress>? progress, CancellationToken token);
}

/// <summary>
/// Interpretação do teste gráfico. As cenas e a medição (cenas concluídas por segundo via fences, 1920×1080 fixo em
/// framebuffer próprio, aquecimento descartado) são as de <c>glBench()</c> de stellarhub/ui/js/modules/benchmark.js
/// (StellarHub 3.0.0, GPL-3.0), executadas no mesmo motor (WebView2/ANGLE). Renderização por software nunca recebe
/// pontuação de GPU, e um adaptador diferente do principal é sinalizado.
/// </summary>
public static partial class GpuBenchmark
{
    public const string Resolution = "1920 × 1080";

    [GeneratedRegex(@"swiftshader|llvmpipe|basic render|microsoft basic|warp", RegexOptions.IgnoreCase)]
    private static partial Regex SoftwarePattern();

    [GeneratedRegex(@"^ANGLE \((?:[^,]+,\s*)?([^,(]+?)(?:\s*\(0x[0-9a-f]+\))?\s*(?:Direct3D|D3D|vs_|OpenGL|Vulkan).*$", RegexOptions.IgnoreCase)]
    private static partial Regex AnglePattern();

    public static bool IsSoftware(string renderer) => SoftwarePattern().IsMatch(renderer);

    /// <summary>"ANGLE (NVIDIA, NVIDIA GeForce RTX 4060 (0x00002882) Direct3D11 vs_5_0 ps_5_0, D3D11)" → "NVIDIA GeForce RTX 4060".</summary>
    public static string CleanRenderer(string raw)
    {
        var match = AnglePattern().Match(raw.Trim());
        return match.Success ? match.Groups[1].Value.Trim() : raw.Trim();
    }

    /// <summary>
    /// Aviso quando o renderizador não é o adaptador com mais memória dedicada (ex.: notebook híbrido usando a integrada).
    /// <paramref name="adapters"/> são (nome, memória dedicada) dos adaptadores de hardware do DXGI.
    /// </summary>
    public static string? AdapterWarning(string renderer, IReadOnlyList<(string Name, ulong Dedicated)> adapters)
    {
        var hardware = adapters.Where(a => !string.IsNullOrWhiteSpace(a.Name) && !IsSoftware(a.Name)).ToArray();
        if (hardware.Length == 0) return null;
        var used = hardware.FirstOrDefault(a => Matches(renderer, a.Name));
        if (used.Name is null) return "Benchmark.Gpu.AdapterUnknown";
        var main = hardware.MaxBy(a => a.Dedicated);
        return hardware.Length > 1 && main.Dedicated > used.Dedicated && !Matches(renderer, main.Name)
            ? "Benchmark.Gpu.AdapterNotMain" : null;
    }

    private static bool Matches(string renderer, string adapter)
    {
        static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"\(r\)|\(tm\)|[^a-z0-9]+", " ").Trim();
        var r = Norm(renderer);
        var a = Norm(adapter);
        return r.Length > 0 && a.Length > 0 && (r.Contains(a, StringComparison.Ordinal) || a.Contains(r, StringComparison.Ordinal));
    }

    public static GpuResult Evaluate(GpuMeasurement measurement, IReadOnlyList<(string Name, ulong Dedicated)> adapters)
    {
        var renderer = CleanRenderer(measurement.RawRenderer);
        var software = IsSoftware(measurement.RawRenderer);
        return new(measurement.Fill is { } f ? Math.Round(f, 1) : null, measurement.Geometry is { } g ? Math.Round(g, 1) : null,
            software ? null : BenchmarkScoring.Gpu(measurement.Fill, measurement.Geometry), renderer, Resolution, software,
            software ? "Benchmark.Gpu.Software" : AdapterWarning(renderer, adapters), Math.Round(measurement.Seconds, 1));
    }
}
