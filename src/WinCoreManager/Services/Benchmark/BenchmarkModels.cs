using System.Text.Json.Serialization;

namespace WinCoreManager.Services.Benchmark;

// Port do modelo de resultados de stellarhub/engine/benchmark.py (StellarHub 3.0.0, GPL-3.0).
// Todos os valores são medições reais; null significa "não medido", nunca uma estimativa.

public enum BenchmarkKind { Full, Cpu, Gpu, Memory, Disk, Network, Stress }

/// <summary>
/// Classificação de desempenho derivada da pontuação frente à referência (ver BenchmarkScoring.Tier). É uma faixa da
/// pontuação — não indica desempenho em jogos específicos nem identifica gargalos, e não substitui as marcações de
/// pontuação parcial e provisória.
/// </summary>
public enum BenchmarkTier { Basic, Intermediate, HighPerformance, Enthusiast }

public enum BenchmarkOutcome { Completed, Partial, Cancelled, Failed, TimedOut }

public sealed record BenchmarkProgress(double Fraction, string Phase, double? Rate = null, string? Unit = null,
    double? Value = null, string? Detail = null);

public sealed record CpuResult(
    IReadOnlyDictionary<string, double> Single,
    IReadOnlyDictionary<string, double> Multi,
    int? ScoreSingle, int? ScoreMulti, int? Score,
    int Threads, int Cores, bool Hybrid, int Groups, bool Smt,
    double? Scaling, IReadOnlyList<CoreScaling> PerCore, double Seconds);

public sealed record CoreScaling(int EfficiencyClass, double Relative, IReadOnlyList<double> Threads);

public sealed record MemoryResult(double? Copy, double? Read, double? Write, double? Latency, int SizeMb, int Threads,
    int? Score, double Seconds);

public sealed record DiskTestResult(double? Read, double? Write, int? ReadIops, int? WriteIops,
    double? ReadLatencyUs, double? WriteLatencyUs);

public sealed record DiskResult(string Drive, int SizeMb, IReadOnlyDictionary<string, DiskTestResult> Tests, int? Score,
    double Seconds, long BytesWritten)
{
    public string? TargetFingerprint { get; init; }
}

public sealed record GpuResult(double? Fill, double? Geometry, int? Score, string Renderer, string Resolution,
    bool Software, string? AdapterWarning, double Seconds);

public sealed record NetworkResult(string Host, string? Colo, double? Latency, double? Jitter, double? Down,
    double? Up, long DownBytes, long UpBytes, double Seconds);

public enum StressTarget { Cpu, Gpu, Both }

public enum StressIntensity { Moderate, Full }

public enum StressStopReason
{
    None, Completed, Cancelled, CpuTemperature, GpuTemperature, SensorLost, NoThermalReading,
    CalculationErrors, GpuFailure, MaxTimeExceeded,
}

public sealed record ThrottleEvent(string Part, string Why, int Drop);

public sealed record StressSample(double T, double? CpuLoad, double? CpuClock, double? CpuTemp, double? GpuLoad,
    double? GpuClock, double? GpuTemp, double? GpuPower);

public sealed record StressResult(StressTarget Target, StressIntensity Intensity, int Minutes, double Elapsed,
    StressStopReason Reason, double? ReasonValue, long Errors, int Threads,
    double? CpuTempMax, double? GpuTempMax, double? CpuClockStart, double? CpuClockEnd,
    double? GpuClockStart, double? GpuClockEnd, double? GpuPowerAvg,
    double? RateStart, double? RateEnd, double? FpsStart, double? FpsEnd,
    IReadOnlyList<ThrottleEvent> Throttle, IReadOnlyList<StressSample> Series)
{
    [JsonIgnore] public bool StoppedEarly => Reason is not (StressStopReason.Completed or StressStopReason.None);
}

public sealed record HardwareFingerprint(string Cpu, int Cores, int Threads, bool Hybrid, ulong RamBytes, string Gpu,
    string Os)
{
    public string? RamConfiguration { get; init; }
}

/// <summary>Um registro do histórico. Exatamente um bloco de resultado (ou vários, no caso Full) é preenchido.</summary>
public sealed record BenchmarkRun
{
    public string Id { get; init; } = "";
    public DateTimeOffset At { get; init; }
    public BenchmarkKind Kind { get; init; }
    public BenchmarkOutcome Outcome { get; init; }
    public string EngineVersion { get; init; } = BenchmarkScoring.EngineVersion;
    public string Methodology { get; init; } = BenchmarkScoring.Methodology;
    public double Seconds { get; init; }
    public HardwareFingerprint? Hardware { get; init; }
    public int? Score { get; init; }
    public bool Partial { get; init; }
    /// <summary>Pontuação calculada com referências ainda não calibradas (processador na WCS-1).</summary>
    public bool Provisional { get; init; }
    public IReadOnlyList<string> Missing { get; init; } = [];
    public string? Error { get; init; }
    public CpuResult? Cpu { get; init; }
    public GpuResult? Gpu { get; init; }
    public MemoryResult? Memory { get; init; }
    public DiskResult? Disk { get; init; }
    public NetworkResult? Network { get; init; }
    public StressResult? Stress { get; init; }

    public int? ComponentScore(string component) => component switch
    {
        "cpu" => Cpu?.Score,
        "gpu" => Gpu?.Score,
        "memory" => Memory?.Score,
        "disk" => Disk?.Score,
        _ => null,
    };
}
