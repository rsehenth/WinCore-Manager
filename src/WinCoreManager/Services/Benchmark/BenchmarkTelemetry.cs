using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Services.Benchmark;

/// <summary>Leitura consolidada dos sensores do WinCore. null = o sensor não informou, nunca um valor estimado.</summary>
public sealed record TelemetrySample(DateTimeOffset At, double? CpuLoad, double? CpuClock, double? CpuTemp,
    double? GpuLoad, double? GpuClock, double? GpuTemp, double? GpuPower, double? GpuMemoryUsed)
{
    public double? MemoryLoad { get; init; }
    public double? MemoryAvailable { get; init; }

    public static TelemetrySample Empty(DateTimeOffset at) => new(at, null, null, null, null, null, null, null, null);
}

/// <summary>Fonte de telemetria usada pelos testes. <see cref="Hold"/> mantém o monitoramento ligado enquanto um teste roda.</summary>
public interface IBenchmarkTelemetry
{
    TelemetrySample? Latest { get; }
    IDisposable Hold();
}

public static class BenchmarkTelemetry
{
    /// <summary>
    /// Extrai CPU e GPU dos grupos produzidos pelo SensorScheduler (os mesmos do Painel e de Sensores). A temperatura da CPU só
    /// conta quando vem das fontes confiáveis já usadas pelo Painel (LibreHardwareMonitor elevado ou SensorHost).
    /// </summary>
    public static TelemetrySample FromGroups(DateTimeOffset at, IReadOnlyList<SensorGroup> groups)
    {
        var cpu = groups.FirstOrDefault(g => g.Id == "cpu/system");
        var memory = groups.FirstOrDefault(g => g.Id == "ram");
        var cpuTemp = groups.Where(g => g.Id.StartsWith("cpu/temperature", StringComparison.Ordinal))
            .SelectMany(g => g.Readings)
            .Where(r => r.State == ReadingState.Available && r.Unit == "°C" &&
                r.Source is CpuTemperatureSensors.Source or HostTemperatures.Source)
            .Select(Number)
            .Where(t => t is > 0 and <= 125)
            .Max();
        var graphics = groups.Where(g => g.Id != "cpu/system" && g.Id != "ram" && !g.Id.StartsWith("cpu/", StringComparison.Ordinal)
            && !g.Id.StartsWith("disk/", StringComparison.Ordinal) && !g.Id.StartsWith("board/", StringComparison.Ordinal)).ToArray();
        // várias leituras por GPU (NVML e contadores do Windows) chegam em grupos distintos com o mesmo adaptador
        var gpuReadings = graphics.SelectMany(g => g.Readings).Where(r => r.State == ReadingState.Available).ToArray();
        var gpuTemp = gpuReadings.Where(r => r.Unit == "°C").Select(Number).Where(t => t is > 0 and <= 125).Max();
        var coreClock = LocalizationService.Source("Message.GPUCoreClock");
        // só utilização: o NVML também publica a velocidade dos ventiladores em %
        string[] loadLabels = [LocalizationService.Source("Message.GPUUtilization"), LocalizationService.Source("Sensors.GpuUsage")];
        return new(at,
            Number(cpu?.Readings.FirstOrDefault(r => r.Unit == "%")),
            Number(cpu?.Readings.FirstOrDefault(r => r.Unit == "MHz")),
            cpuTemp,
            gpuReadings.Where(r => r.Percentage is { } p && double.IsFinite(p) && loadLabels.Contains(r.Label)).Select(r => r.Percentage).Max(),
            Number(gpuReadings.FirstOrDefault(r => r.Unit == "MHz" && r.Label == coreClock)),
            gpuTemp,
            Number(gpuReadings.FirstOrDefault(r => r.Unit == "W")),
            gpuReadings.FirstOrDefault(r => r.Unit == "B")?.Value is ulong used ? used : null)
        {
            MemoryLoad = Number(memory?.Readings.FirstOrDefault(r => r.Unit == "%")),
            MemoryAvailable = Number(memory?.Readings.FirstOrDefault(r => r.Unit == "B")),
        };
    }

    private static double? Number(HardwareReading? reading)
    {
        if (reading is not { State: ReadingState.Available } r) return null;
        double? value = r.Value switch { double d => d, float f => f, uint u => u, int i => i, ulong l => l, long l => l, _ => null };
        return value is { } v && double.IsFinite(v) ? v : null;
    }
}
