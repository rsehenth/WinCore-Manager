using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Services.Benchmark;

namespace WinCoreManager.ViewModels;

/// <summary>Indicador: rótulo, valor medido, unidade, nota e barra opcional (com a marca da referência WCS-1).</summary>
public sealed record BenchmarkTile(string Label, string Value, string Unit = "", string Note = "", double Fraction = double.NaN,
    double Reference = 0, string Tone = "Neutral");
public sealed record BenchmarkKernelRow(string Name, string Single, string Multi, string Scaling, double Fraction);
public sealed record BenchmarkCore(string Name, string Value, string Threads, double Fraction);
public sealed record BenchmarkCompareRow(string Name, string Current, string Previous, string Delta, string Tone);

/// <summary>Um medidor do carrossel do Painel: ou a estimativa ou uma medição, nunca as duas.</summary>
public sealed record BenchmarkGaugeSummary(bool HasScore, string Score, double Fraction, string Title, string Method,
    string Rating, string Detail, string Note, string Hint = "")
{
    public double Reference => 1000 / BenchmarkViewModel.Scale;
    public bool Estimated { get; init; }
}

// Somente apresentação: nada aqui mede, pontua ou decide quando um teste pode rodar.
public sealed partial class BenchmarkViewModel
{
    /// <summary>Posição da referência (1000 pontos) no anel e nas barras de pontuação.</summary>
    public double ReferenceMark => 1000 / Scale;
    [ObservableProperty] private bool _scoreIsEstimated;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanStartMeasurement), nameof(ShowInitialLoading), nameof(ShowRefreshing))]
    private bool _isLoading;

    private bool _loadFailed;
    /// <summary>First visit: hardware and history are not read yet, so the page shows a loader instead of placeholder scores.</summary>
    public bool ShowInitialLoading => !IsLoaded && !_loadFailed;
    public bool ShowRefreshing => IsLoading && !ShowInitialLoading;

    /// <summary>Quanto a pontuação representa da referência (1000 pontos = 100%). A classificação por faixa é só a do total.</summary>
    internal static string OfReference(int? score) => score is > 0 ? L("Benchmark.Reference.Share", N(score.Value / 10d)) : "";

    /// <summary>Texto do ícone de informação ao lado da porcentagem: referência, significado, pontuação e limites.</summary>
    internal static string ReferenceTip(string component, int? score, BenchmarkRun? run)
    {
        if (score is not > 0) return "";
        var share = N(score / 10d);
        var meaning = score switch
        {
            > 1000 => L("Benchmark.Tip.Above", share, N(score / 1000d, 2)),
            1000 => L("Benchmark.Tip.Equal", share),
            _ => L("Benchmark.Tip.Below", share),
        };
        var memory = BenchmarkScoring.MemoryRef;
        var disk = BenchmarkScoring.DiskRef;
        var gpu = BenchmarkScoring.GpuRef;
        var reference = component switch
        {
            "cpu" => L("Benchmark.Tip.Reference.cpu", N(BenchmarkScoring.CpuWeights.Single * 100), N(BenchmarkScoring.CpuWeights.Multi * 100)),
            "gpu" => L("Benchmark.Tip.Reference.gpu", N(gpu.Fill), N(gpu.Geometry)),
            "memory" => L("Benchmark.Tip.Reference.memory", N(memory.Copy), N(memory.Read), N(memory.Write), N(memory.Latency)),
            _ => L("Benchmark.Tip.Reference.disk", N(disk["seq_q8_read"]), N(disk["seq_q8_write"]), N(disk["rnd_q32_read"]),
                N(disk["rnd_q1_read"]), N(disk["rnd_q1_write"])),
        };
        var limit = L("Benchmark.Tip.Limit." + component);
        if (component == "cpu" && run is not null && BenchmarkScoring.IsProvisional(run))
            limit += " " + L("Benchmark.Tip.Provisional");
        return string.Join(Environment.NewLine + Environment.NewLine,
            L("Benchmark.Tip.Title", ComponentName(component)), meaning, L("Benchmark.Tip.ReferenceMeaning"),
            reference, L("Benchmark.Tip.Score", N(score)), limit);
    }

    /// <summary>Nome acessível curto do ícone de informação; o texto completo fica em AutomationProperties.HelpText.</summary>
    internal static string ReferenceName(string component) => L("Benchmark.Tip.Name." + component);

    // ------------------------------------------------------------------ comparação entre testes compatíveis
    /// <summary>
    /// Duas medições só são comparadas com a mesma metodologia no mesmo hardware; disco exige a mesma unidade e o mesmo
    /// tamanho, gráficos o mesmo renderizador e resolução, e o completo os mesmos componentes.
    /// </summary>
    internal static bool Compatible(BenchmarkRun a, BenchmarkRun b, string component)
    {
        if (a.Methodology != b.Methodology) return false;
        var cpu = a.Hardware?.Cpu == b.Hardware?.Cpu && a.Cpu?.Threads == b.Cpu?.Threads;
        var memory = a.Hardware?.RamBytes == b.Hardware?.RamBytes;
        var disk = a.Disk?.Drive == b.Disk?.Drive && a.Disk?.SizeMb == b.Disk?.SizeMb;
        var gpu = a.Gpu?.Renderer == b.Gpu?.Renderer && a.Gpu?.Resolution == b.Gpu?.Resolution;
        return component switch
        {
            "cpu" => cpu,
            "gpu" => gpu,
            "memory" => memory,
            "disk" => disk,
            "network" => a.Network?.Host == b.Network?.Host,
            _ => cpu && memory && disk && gpu && a.Missing.SequenceEqual(b.Missing),
        };
    }

    private BenchmarkRun? Previous(BenchmarkRun run, string component) => _runs.FirstOrDefault(r => r.At < run.At
        && r.Kind != BenchmarkKind.Stress && (component == "score"
            ? r.Kind == BenchmarkKind.Full && r.Score is not null
            : r.ComponentScore(component) is not null) && Compatible(run, r, component));

    private string Comparison(BenchmarkRun? run, string component)
    {
        if (run?.ComponentScore(component) is not { } now) return "";
        if (Previous(run, component) is not { } before) return L("Benchmark.Compare.None");
        var then = before.ComponentScore(component);
        return L("Benchmark.Overview.Compared", Date(before.At), N(then), Percent(now, then));
    }

    [ObservableProperty] private string _cpuComparison = "";
    [ObservableProperty] private string _gpuComparison = "";
    [ObservableProperty] private string _memoryComparison = "";
    [ObservableProperty] private string _diskComparison = "";

    // ------------------------------------------------------------------ telemetria da sessão (não vai para o histórico)
    private readonly List<TelemetrySample> _cpuSession = [], _gpuSession = [];
    [ObservableProperty] private IReadOnlyList<double?> _cpuSessionLoad = [];
    [ObservableProperty] private IReadOnlyList<double?> _cpuSessionClock = [];
    [ObservableProperty] private IReadOnlyList<double?> _gpuSessionLoad = [];
    [ObservableProperty] private IReadOnlyList<double?> _gpuSessionTemp = [];
    [ObservableProperty] private bool _hasCpuSession;
    [ObservableProperty] private bool _hasGpuSession;

    private void ResetSession(BenchmarkKind kind)
    {
        if (kind is BenchmarkKind.Cpu or BenchmarkKind.Full) _cpuSession.Clear();
        if (kind is BenchmarkKind.Gpu or BenchmarkKind.Full) _gpuSession.Clear();
        PublishSession();
    }

    internal void RecordSession(string phase, TelemetrySample? sample)
    {
        var list = phase.StartsWith("cpu.", StringComparison.Ordinal) ? _cpuSession
            : phase.StartsWith("gpu.", StringComparison.Ordinal) ? _gpuSession : null;
        if (list is null || sample is null || !Fresh(sample) || list.Count >= 600) return;
        if (list.Count > 0 && sample.At - list[^1].At < TimeSpan.FromMilliseconds(500)) return;
        list.Add(sample);
        PublishSession();
    }

    private void PublishSession()
    {
        CpuSessionLoad = _cpuSession.Select(s => s.CpuLoad).ToArray();
        CpuSessionClock = _cpuSession.Select(s => s.CpuClock).ToArray();
        GpuSessionLoad = _gpuSession.Select(s => s.GpuLoad).ToArray();
        GpuSessionTemp = _gpuSession.Select(s => s.GpuTemp).ToArray();
        HasCpuSession = CpuSessionLoad.Any(v => v is not null) || CpuSessionClock.Any(v => v is not null);
        HasGpuSession = GpuSessionLoad.Any(v => v is not null) || GpuSessionTemp.Any(v => v is not null);
    }

    // ------------------------------------------------------------------ condições do teste de estresse
    [ObservableProperty] private IReadOnlyList<BenchmarkTile> _stressReadiness = [];
    [ObservableProperty] private string _stressBlock = "";
    public double CpuTemperatureLimit => Limits.CpuTemperature;
    public double GpuTemperatureLimit => Limits.GpuTemperature;

    /// <summary>Espelha <see cref="StressGuard.CanStart"/> para a tela; a decisão continua sendo tomada ao iniciar.</summary>
    internal void RefreshReadiness()
    {
        var plan = Plan();
        var sample = Telemetry?.Latest;
        var fresh = Fresh(sample);
        var required = StressGuard.Requires(plan, Limits);

        BenchmarkTile Sensor(string label, double? temperature, double limit) => temperature is > 0 and <= 125
            ? new(label, N(temperature), "°C", L("Benchmark.Stress.SensorOk", N(limit)), temperature.Value / limit, 0, "Success")
            : new(label, "—", "", L(required ? "Benchmark.Stress.SensorMissingRequired" : "Benchmark.Stress.SensorMissing"), 0, 0, "Warning");

        var tiles = new List<BenchmarkTile>();
        if (plan.UsesCpu) tiles.Add(Sensor(L("Benchmark.Stress.CpuTemp"), fresh ? sample!.CpuTemp : null, Limits.CpuTemperature));
        if (plan.UsesGpu) tiles.Add(Sensor(L("Benchmark.Stress.GpuTemp"), fresh ? sample!.GpuTemp : null, Limits.GpuTemperature));
        if (!tiles.SequenceEqual(StressReadiness)) StressReadiness = tiles;
        var blocked = StressGuard.CanStart(plan, Limits, sample, _time.GetLocalNow());
        StressBlock = blocked is null ? "" : L(blocked);
    }
}
