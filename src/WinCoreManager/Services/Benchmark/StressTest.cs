using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace WinCoreManager.Services.Benchmark;

/// <summary>
/// Limites do teste de estresse. Não copiam os 100 °C fixos do StellarHub: 95 °C para a CPU fica abaixo do TjMax de
/// 100–105 °C das CPUs de desktop atuais (Ryzen 7000 chega a 95 °C por projeto e para no limite); 85 °C para a GPU fica
/// abaixo do ponto de throttling térmico das placas atuais. Ver docs/BENCHMARK.md.
/// </summary>
public sealed record StressLimits
{
    public double CpuTemperature { get; init; } = 95;
    public double GpuTemperature { get; init; } = 85;
    /// <summary>Uma leitura mais velha que isso conta como perda de comunicação com os sensores.</summary>
    public TimeSpan Stale { get; init; } = TimeSpan.FromSeconds(8);
    /// <summary>Tempo para a primeira leitura térmica aparecer antes de um teste que a exige ser interrompido.</summary>
    public TimeSpan FirstReadingGrace { get; init; } = TimeSpan.FromSeconds(12);
    /// <summary>Teto absoluto imposto pelo motor, independente da interface.</summary>
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromMinutes(20);
    /// <summary>Perfis sem monitoramento térmico confiável só podem durar até isso.</summary>
    public TimeSpan UnmonitoredMax { get; init; } = TimeSpan.FromMinutes(1);
    /// <summary>Temperatura acima de (limite - margem) antes de começar impede o início.</summary>
    public double StartMargin { get; init; } = 10;

    public static StressLimits Default { get; } = new();
}

public sealed record StressPlan(StressTarget Target, StressIntensity Intensity, int Minutes)
{
    public TimeSpan Duration => TimeSpan.FromMinutes(Minutes);
    public bool UsesCpu => Target != StressTarget.Gpu;
    public bool UsesGpu => Target != StressTarget.Cpu;
}

/// <summary>
/// Decisão de parada. Mantida aqui, no motor, e avaliada por uma thread própria a cada 500 ms: vale com a janela oculta,
/// minimizada ou travada. Sem leitura térmica confiável, testes de intensidade completa ou mais longos que
/// <see cref="StressLimits.UnmonitoredMax"/> não começam e são interrompidos.
/// </summary>
public sealed class StressGuard(StressPlan plan, StressLimits limits)
{
    private bool _hadCpu, _hadGpu;

    public bool RequiresThermal => Requires(plan, limits);

    /// <summary>
    /// Todo modo de estresse exige leitura térmica confiável dos componentes selecionados.
    /// Mesmo a intensidade moderada não garante limite térmico/energético sem sensores (GPU moderada ainda satura iGPUs
    /// e telas de alta taxa; CPU moderada em SMT ocupa 100% dos núcleos físicos).
    /// </summary>
    public static bool Requires(StressPlan plan, StressLimits limits) => true;

    private static bool ValidTemp(double? value) => value is { } t && double.IsFinite(t) && t is > 0 and <= 125;

    /// <summary>Verificação antes de iniciar. Retorna a chave de recurso do motivo, ou null quando pode começar.</summary>
    public static string? CanStart(StressPlan plan, StressLimits limits, TelemetrySample? sample, DateTimeOffset now)
    {
        if (plan.Duration <= TimeSpan.Zero || plan.Duration > limits.MaxDuration) return "Benchmark.Stress.Block.TooLong";
        var fresh = sample is not null && now - sample.At <= limits.Stale;
        var thermalRequired = Requires(plan, limits);
        if (plan.UsesCpu && thermalRequired && (!fresh || !ValidTemp(sample!.CpuTemp))) return "Benchmark.Stress.Block.NoCpuTemp";
        if (plan.UsesGpu && thermalRequired && (!fresh || !ValidTemp(sample!.GpuTemp))) return "Benchmark.Stress.Block.NoGpuTemp";
        if (fresh && plan.UsesCpu && ValidTemp(sample!.CpuTemp) && sample.CpuTemp >= limits.CpuTemperature - limits.StartMargin) return "Benchmark.Stress.Block.CpuHot";
        if (fresh && plan.UsesGpu && ValidTemp(sample!.GpuTemp) && sample.GpuTemp >= limits.GpuTemperature - limits.StartMargin) return "Benchmark.Stress.Block.GpuHot";
        return null;
    }

    public (StressStopReason Reason, double? Value) Check(TimeSpan elapsed, DateTimeOffset now, TelemetrySample? sample,
        long errors, string? gpuFailure, bool cancelled)
    {
        if (cancelled) return (StressStopReason.Cancelled, null);
        if (gpuFailure is not null) return (StressStopReason.GpuFailure, null);
        if (errors > 0) return (StressStopReason.CalculationErrors, errors);
        if (elapsed >= limits.MaxDuration || elapsed >= plan.Duration + TimeSpan.FromSeconds(5))
            return (StressStopReason.MaxTimeExceeded, null);

        var fresh = sample is not null && now - sample.At <= limits.Stale;
        if (fresh)
        {
            if (plan.UsesCpu && ValidTemp(sample!.CpuTemp) && sample.CpuTemp is { } c)
            {
                _hadCpu = true;
                if (c >= limits.CpuTemperature) return (StressStopReason.CpuTemperature, c);
            }
            if (plan.UsesGpu && ValidTemp(sample!.GpuTemp) && sample.GpuTemp is { } g)
            {
                _hadGpu = true;
                if (g >= limits.GpuTemperature) return (StressStopReason.GpuTemperature, g);
            }
        }
        // perda de comunicação: um sensor que respondia deixou de responder (ou a leitura envelheceu ou ficou inválida)
        var cpuMissing = plan.UsesCpu && (!fresh || !ValidTemp(sample!.CpuTemp));
        var gpuMissing = plan.UsesGpu && (!fresh || !ValidTemp(sample!.GpuTemp));
        if ((cpuMissing && _hadCpu) || (gpuMissing && _hadGpu)) return (StressStopReason.SensorLost, null);
        if (RequiresThermal && (cpuMissing || gpuMissing) && elapsed >= limits.FirstReadingGrace)
            return (StressStopReason.NoThermalReading, null);
        if (elapsed >= plan.Duration) return (StressStopReason.Completed, null);
        return (StressStopReason.None, null);
    }

    /// <summary>
    /// Throttling: um clock que cai 10% ou mais abaixo do nível do início do teste enquanto está sob carga. Port de
    /// <c>throttleCheck()</c> de stellarhub/ui/js/modules/benchmark.js, com o limiar térmico derivado dos limites do WinCore.
    /// </summary>
    public static IReadOnlyList<ThrottleEvent> Throttle(IReadOnlyList<StressSample> samples, StressTarget target, StressLimits limits)
    {
        var events = new List<ThrottleEvent>();
        foreach (var part in new[] { "cpu", "gpu" })
        {
            if (part == "cpu" ? target == StressTarget.Gpu : target == StressTarget.Cpu) continue;
            var loaded = samples.Where(q => (part == "cpu" ? q.CpuClock : q.GpuClock) is not null &&
                ((part == "cpu" ? q.CpuLoad : q.GpuLoad) ?? 100) > 60).ToArray();
            if (loaded.Length < 16) continue;
            double Clock(StressSample q) => (part == "cpu" ? q.CpuClock : q.GpuClock)!.Value;
            var head = loaded.Take(Math.Max(8, Math.Min(40, loaded.Length / 4))).Select(Clock).Order().ToArray();
            var baseline = head[(int)(head.Length * .75)];
            var tail = loaded.TakeLast(8).Select(Clock).Order().ToArray();
            var now = tail[tail.Length / 2];
            if (baseline <= 0) continue;
            var drop = (baseline - now) / baseline * 100;
            if (drop < 10) continue;
            var temp = loaded.TakeLast(8).Max(q => (part == "cpu" ? q.CpuTemp : q.GpuTemp) ?? -1);
            var hot = part == "cpu" ? limits.CpuTemperature - 5 : limits.GpuTemperature - 2;
            var why = temp >= hot ? "thermal" : "clock";
            if (part == "gpu" && why == "clock")
            {
                var power = loaded.Select(q => q.GpuPower).Where(p => p is not null).Select(p => p!.Value).ToArray();
                var recent = loaded.TakeLast(8).Select(q => q.GpuPower).Where(p => p is not null).Select(p => p!.Value).ToArray();
                if (power.Length > 0 && recent.Length > 0 && recent.Min() >= power.Max() * .9) why = "power";
            }
            events.Add(new(part, why, (int)Math.Round(drop)));
        }
        return events;
    }
}

/// <summary>Carga de GPU controlada pela interface (WebGL2 no WebView2). Falhas são informadas, nunca escondidas.</summary>
public interface IGpuStressLoad
{
    Task StartAsync(bool full, CancellationToken token);
    double? Fps { get; }
    string? Failure { get; }
    Task StopAsync();
}

public sealed record StressTick(double Elapsed, double Remaining, TelemetrySample? Sample, double? CpuRate, double? Fps,
    long Errors, IReadOnlyList<ThrottleEvent> Throttle, IReadOnlyList<StressSample> Series);

/// <summary>
/// Teste de estresse. A carga de CPU é um port de <c>stress_cpu()</c> de stellarhub/engine/benchmark.py (StellarHub 3.0.0,
/// GPL-3.0): cada processador lógico calcula SHA-256 de 1 MiB e confere contra o valor conhecido, e a cada 8 voltas faz
/// um ciclo de compressão/descompressão conferido byte a byte. Um resultado errado é um erro de cálculo e interrompe o teste.
/// As threads são de segundo plano: nenhuma sobrevive ao processo.
/// </summary>
public sealed class StressRunner(IBenchmarkTelemetry telemetry, StressLimits? limits = null, TimeProvider? time = null)
{
    private readonly StressLimits _limits = limits ?? StressLimits.Default;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Ponto de falha injetável só para testes automatizados: força erros de cálculo.</summary>
    internal Func<bool>? CorruptForTest { get; init; }

    public async Task<StressResult> RunAsync(StressPlan plan, IGpuStressLoad? gpu, IProgress<StressTick>? progress,
        CancellationToken token, IReadOnlyList<PhysicalCore>? topology = null)
    {
        var start = StressGuard.CanStart(plan, _limits, telemetry.Latest, _time.GetLocalNow());
        if (start is not null) throw new BenchmarkUnavailableException(start);
        if (plan.UsesGpu && gpu is null) throw new BenchmarkUnavailableException("Benchmark.Stress.Block.NoGpuHost");

        using var hold = telemetry.Hold();
        var guard = new StressGuard(plan, _limits);
        var processors = (topology ?? CpuTopology.Read()).SelectMany(c => c.Processors).ToArray();
        if (plan.Intensity == StressIntensity.Moderate) processors = processors.Where((_, i) => i % 2 == 0).ToArray();
        var threads = plan.UsesCpu ? processors.Length : 0;
        var counts = new long[threads];
        long errors = 0;
        var stop = 0;
        var workers = new Thread[threads];
        var data = CpuBenchmark.RandomBytes(5, CpuBenchmark.Mb);
        var expected = SHA256.HashData(data);
        var text = CpuBenchmark.Text.AsSpan(0, 128 * 1024).ToArray();
        for (var i = 0; i < threads; i++)
        {
            var index = i;
            workers[i] = new Thread(() =>
            {
                try
                {
                    CpuTopology.PinCurrentThread(processors[index]);
                    Span<byte> digest = stackalloc byte[32];
                    var target = new byte[text.Length];
                    long n = 0;
                    while (Volatile.Read(ref stop) == 0)
                    {
                        SHA256.HashData(data, digest);
                        if (!digest.SequenceEqual(expected) || CorruptForTest?.Invoke() == true) Interlocked.Increment(ref errors);
                        if (n % 8 == 0)
                        {
                            var length = CpuBenchmark.Decompress(CpuBenchmark.Compress(text, CompressionLevel.Fastest), target);
                            if (length != text.Length || !target.AsSpan().SequenceEqual(text)) Interlocked.Increment(ref errors);
                        }
                        Volatile.Write(ref counts[index], ++n);
                    }
                }
                catch
                {
                    Interlocked.Increment(ref errors);
                    Volatile.Write(ref stop, 1);
                }
            }) { IsBackground = true, Name = "WinCore stress CPU" };
        }

        string? gpuFailure = null;
        var series = new List<StressSample>();
        var rates = new List<double>();
        var fps = new List<double>();
        var throttle = (IReadOnlyList<ThrottleEvent>)[];
        var reason = StressStopReason.None;
        double? reasonValue = null;
        var clock = Stopwatch.StartNew();
        try
        {
            // Inicia GPU antes dos workers de CPU para evitar carga de CPU sem guarda durante inicialização do WebView2.
            if (gpu is not null && plan.UsesGpu) await gpu.StartAsync(plan.Intensity == StressIntensity.Full, token).ConfigureAwait(false);
            foreach (var worker in workers) worker.Start();
            long lastCount = 0;
            var lastTime = 0d;
            // laço de proteção numa thread do pool: não depende do despachante da interface
            await Task.Run(async () =>
            {
                while (true)
                {
                    try { await Task.Delay(500, token).ConfigureAwait(false); } catch (OperationCanceledException) { }
                    var now = clock.Elapsed.TotalSeconds;
                    var sample = telemetry.Latest;
                    var at = _time.GetLocalNow();
                    if (sample is not null && at - sample.At <= _limits.Stale)
                        series.Add(new(Math.Round(now, 1), sample.CpuLoad, sample.CpuClock, sample.CpuTemp, sample.GpuLoad,
                            sample.GpuClock, sample.GpuTemp, sample.GpuPower));
                    var total = counts.Sum();
                    double? rate = threads > 0 ? (total - lastCount) * (double)CpuBenchmark.Mb / 1e6 / Math.Max(1e-6, now - lastTime) : null;
                    if (rate is { } r) rates.Add(r);
                    lastCount = total;
                    lastTime = now;
                    if (gpu?.Fps is { } f && f > 0) fps.Add(f);
                    gpuFailure ??= gpu?.Failure;
                    throttle = StressGuard.Throttle(series, plan.Target, _limits);
                    (reason, reasonValue) = guard.Check(clock.Elapsed, at, sample, Interlocked.Read(ref errors), gpuFailure,
                        token.IsCancellationRequested);
                    progress?.Report(new(now, Math.Max(0, plan.Duration.TotalSeconds - now), sample, rate, gpu?.Fps,
                        Interlocked.Read(ref errors), throttle, series.ToArray()));
                    if (reason != StressStopReason.None) break;
                }
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            reason = StressStopReason.Cancelled;
        }
        catch (BenchmarkUnavailableException)
        {
            throw;
        }
        catch (Exception e) when (plan.UsesGpu && e is not OutOfMemoryException)
        {
            gpuFailure = e.Message;
            reason = StressStopReason.GpuFailure;
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            foreach (var worker in workers.Where(w => w.IsAlive)) worker.Join();
            if (gpu is not null)
            {
                try { await gpu.StopAsync().ConfigureAwait(false); }
                catch (Exception e) when (e is OperationCanceledException or InvalidOperationException) { }
            }
        }

        double? Avg(IEnumerable<double?> values) => values.Where(v => v is not null).Select(v => v!.Value).DefaultIfEmpty(double.NaN).Average() is var a && double.IsFinite(a) ? Math.Round(a, 1) : null;
        double? Max(Func<StressSample, double?> pick) => series.Select(pick).Where(v => v is not null).Select(v => v!.Value).DefaultIfEmpty(double.NaN).Max() is var m && double.IsFinite(m) ? m : null;
        var last = series.Count > 0 ? series[^1].T : 0;
        var startWindow = series.Where(q => q.T <= Math.Max(20, last * .2)).ToArray();
        var endWindow = series.Where(q => q.T >= last * .8).ToArray();
        int Sixth(int n) => Math.Max(1, n / 6);
        return new(plan.Target, plan.Intensity, plan.Minutes, Math.Round(clock.Elapsed.TotalSeconds, 1), reason, reasonValue,
            Interlocked.Read(ref errors), threads,
            plan.UsesCpu ? Max(q => q.CpuTemp) : null, plan.UsesGpu ? Max(q => q.GpuTemp) : null,
            plan.UsesCpu ? Avg(startWindow.Select(q => q.CpuClock)) : null, plan.UsesCpu ? Avg(endWindow.Select(q => q.CpuClock)) : null,
            plan.UsesGpu ? Avg(startWindow.Select(q => q.GpuClock)) : null, plan.UsesGpu ? Avg(endWindow.Select(q => q.GpuClock)) : null,
            plan.UsesGpu ? Avg(series.Select(q => q.GpuPower)) : null,
            rates.Count > 0 ? Avg(rates.Take(Sixth(rates.Count)).Select(v => (double?)v)) : null,
            rates.Count > 0 ? Avg(rates.TakeLast(Sixth(rates.Count)).Select(v => (double?)v)) : null,
            fps.Count > 0 ? Avg(fps.Take(Sixth(fps.Count)).Select(v => (double?)v)) : null,
            fps.Count > 0 ? Avg(fps.TakeLast(Sixth(fps.Count)).Select(v => (double?)v)) : null,
            throttle, Thin(series, 600));
    }

    internal static IReadOnlyList<StressSample> Thin(IReadOnlyList<StressSample> series, int max)
    {
        if (series.Count <= max) return series.ToArray();
        var step = (double)series.Count / max;
        return Enumerable.Range(0, max).Select(i => series[(int)(i * step)]).Append(series[^1]).ToArray();
    }
}
