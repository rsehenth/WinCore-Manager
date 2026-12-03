using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Services.Benchmark;

namespace WinCoreManager.ViewModels;

public sealed partial class BenchmarkViewModel
{
    // ------------------------------------------------------------------ teste de estresse
    public IReadOnlyList<BenchmarkOption<StressTarget>> TargetOptions =>
    [
        new(StressTarget.Cpu, L("Benchmark.Stress.TargetCpu")), new(StressTarget.Gpu, L("Benchmark.Stress.TargetGpu")),
        new(StressTarget.Both, L("Benchmark.Stress.TargetBoth")),
    ];
    public IReadOnlyList<BenchmarkOption<StressIntensity>> IntensityOptions =>
        [new(StressIntensity.Moderate, L("Benchmark.Stress.Moderate")), new(StressIntensity.Full, L("Benchmark.Stress.Full"))];
    public IReadOnlyList<BenchmarkOption<int>> ProfileOptions =>
        [new(1, L("Benchmark.Stress.Short")), new(5, L("Benchmark.Stress.Standard")), new(15, L("Benchmark.Stress.Extended"))];

    [ObservableProperty] private int _stressTargetIndex;
    [ObservableProperty] private int _stressIntensityIndex;
    [ObservableProperty] private int _stressProfileIndex;
    [ObservableProperty] private bool _stressRunning;
    [ObservableProperty] private string _stressLimitsText = "";
    [ObservableProperty] private string _stressElapsed = "";
    [ObservableProperty] private string _stressRemaining = "";
    [ObservableProperty] private double _stressProgress;
    [ObservableProperty] private IReadOnlyList<BenchmarkValueRow> _stressLive = [];
    [ObservableProperty] private string _stressThrottle = "";
    [ObservableProperty] private IReadOnlyList<double?> _stressCpuTemp = [];
    [ObservableProperty] private IReadOnlyList<double?> _stressGpuTemp = [];
    [ObservableProperty] private IReadOnlyList<double?> _stressCpuClock = [];
    [ObservableProperty] private IReadOnlyList<double?> _stressGpuClock = [];
    [ObservableProperty] private IReadOnlyList<double?> _stressCpuLoad = [];
    [ObservableProperty] private IReadOnlyList<double?> _stressGpuLoad = [];
    [ObservableProperty] private string _stressVerdict = "";
    [ObservableProperty] private string _stressVerdictTone = "Neutral";
    [ObservableProperty] private IReadOnlyList<BenchmarkValueRow> _stressSummary = [];

    /// <summary>As listas de opções dependem do idioma; a seleção é preservada ao trocar.</summary>
    private void RefreshOptions()
    {
        var (target, intensity, profile, metric) = (StressTargetIndex, StressIntensityIndex, StressProfileIndex, HistoryMetricIndex);
        OnPropertyChanged(nameof(TargetOptions));
        OnPropertyChanged(nameof(IntensityOptions));
        OnPropertyChanged(nameof(ProfileOptions));
        OnPropertyChanged(nameof(HistoryMetrics));
        (StressTargetIndex, StressIntensityIndex, StressProfileIndex, HistoryMetricIndex) = (target, intensity, profile, metric);
    }

    private StressPlan Plan() => new(TargetOptions[Math.Clamp(StressTargetIndex, 0, 2)].Value,
        IntensityOptions[Math.Clamp(StressIntensityIndex, 0, 1)].Value, ProfileOptions[Math.Clamp(StressProfileIndex, 0, 2)].Value);

    partial void OnStressTargetIndexChanged(int value) => RenderStressLimits();
    partial void OnStressProfileIndexChanged(int value) => RenderStressLimits();
    partial void OnStressIntensityIndexChanged(int value) => RenderStressLimits();

    private void RenderStressLimits()
    {
        var plan = Plan();
        var parts = new List<string>();
        if (plan.UsesCpu) parts.Add(L("Benchmark.Stress.LimitCpu", N(Limits.CpuTemperature)));
        if (plan.UsesGpu) parts.Add(L("Benchmark.Stress.LimitGpu", N(Limits.GpuTemperature)));
        StressLimitsText = L("Benchmark.Stress.Limits", string.Join(", ", parts), (int)Limits.MaxDuration.TotalMinutes) + " " +
            (StressGuard.Requires(plan, Limits) ? L("Benchmark.Stress.NeedsSensors") : L("Benchmark.Stress.ShortNote"));
    }

    [RelayCommand]
    private async Task StartStressAsync()
    {
        if (StressRunning) { Cancel(); return; }
        if (!await _gate.WaitAsync(0)) { Message = L("Benchmark.Busy"); return; }
        var plan = Plan();
        Error = "";
        Message = "";
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        IsBusy = StressRunning = true;
        _runningKind = BenchmarkKind.Stress;
        RunningLabel = KindName(BenchmarkKind.Stress);
        PhaseText = L("Benchmark.Stress.ReadingSensors");
        Progress = 0;
        StressVerdict = "";
        StressSummary = [];
        using var hold = Telemetry?.Hold();
        SensorsNeededChanged?.Invoke(this, EventArgs.Empty);
        var save = false;
        var run = new BenchmarkRun { Kind = BenchmarkKind.Stress, At = _time.GetLocalNow(), Hardware = _hardware };
        try
        {
            if (Telemetry is null) throw new BenchmarkUnavailableException("Benchmark.Stress.Block.NoCpuTemp");
            // a sessão de sensores pode estar parada fora do Painel: espera a primeira leitura nova
            for (var i = 0; i < 20 && !Fresh(Telemetry.Latest); i++) await Task.Delay(400, cancel.Token);
            var blocked = StressGuard.CanStart(plan, Limits, Telemetry.Latest, _time.GetLocalNow());
            if (blocked is not null) throw new BenchmarkUnavailableException(blocked);
            var confirmed = Confirm?.Invoke(L("Benchmark.Stress.ConfirmTitle"), L("Benchmark.Stress.Confirm",
                TargetOptions[Math.Clamp(StressTargetIndex, 0, 2)].Name, IntensityOptions[Math.Clamp(StressIntensityIndex, 0, 1)].Name, plan.Minutes, StressLimitsText),
                "Benchmark.Stress.Start") ?? false;
            if (!confirmed) return;
            if (plan.UsesGpu) GpuStageVisible = true;
            PhaseText = L("Benchmark.Stress.Running");
            save = true;
            var runner = new StressRunner(Telemetry, Limits, _time);
            var progress = new Progress<StressTick>(tick => OnStressTick(plan, tick));
            var result = await runner.RunAsync(plan, plan.UsesGpu ? GpuHost : null, progress, cancel.Token, Topology());
            run = run with
            {
                Stress = result,
                Outcome = result.Reason switch
                {
                    StressStopReason.Completed => BenchmarkOutcome.Completed,
                    StressStopReason.Cancelled => BenchmarkOutcome.Cancelled,
                    StressStopReason.MaxTimeExceeded => BenchmarkOutcome.TimedOut,
                    _ => BenchmarkOutcome.Failed,
                },
                Seconds = result.Elapsed,
            };
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Message = L("Benchmark.Cancelled");
        }
        catch (BenchmarkUnavailableException e)
        {
            Error = L(e.Key, e.Arguments);
            save = false;
        }
        finally
        {
            _cancel = null;
            _runningKind = null;
            GpuStageVisible = false;
            IsBusy = StressRunning = false;
            PhaseText = "";
            _gate.Release();
            SensorsNeededChanged?.Invoke(this, EventArgs.Empty);
        }
        if (save && run.Stress is not null)
        {
            try
            {
                _history.Save(run);
                _runs = _history.Load();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = L("Benchmark.Error.History", e.Message); }
            Message = run.Stress.StoppedEarly && run.Stress.Reason != StressStopReason.Cancelled
                ? L("Benchmark.Stress.StoppedSafety") : L("Benchmark.Stress.Finished");
        }
        Render();
    }

    private bool Fresh(TelemetrySample? sample) => sample is not null && _time.GetLocalNow() - sample.At <= Limits.Stale;

    private void OnStressTick(StressPlan plan, StressTick tick)
    {
        if (!StressRunning) return;
        var total = plan.Duration.TotalSeconds;
        StressProgress = Progress = Math.Clamp(tick.Elapsed / total, 0, 1);
        StressElapsed = Duration(tick.Elapsed);
        StressRemaining = Duration(tick.Remaining);
        PhaseText = L("Benchmark.Stress.Clock", StressElapsed, StressRemaining);
        var s = tick.Sample is { } sample && Fresh(sample) ? sample : null;
        var rows = new List<BenchmarkValueRow>();
        if (plan.UsesCpu)
        {
            rows.Add(new(L("Benchmark.Stress.CpuTemp"), s?.CpuTemp is { } ct ? $"{N(ct)} °C" : L("Benchmark.Stress.NotReported"), "",
                (s?.CpuTemp ?? 0) / Limits.CpuTemperature));
            rows.Add(new(L("Benchmark.Stress.CpuLoad"), s?.CpuLoad is { } cl ? $"{N(cl)}%" : "—", "", (s?.CpuLoad ?? 0) / 100));
            rows.Add(new(L("Benchmark.Stress.CpuClock"), s?.CpuClock is { } cc ? $"{N(cc / 1000, 2)} GHz" : "—"));
            rows.Add(new(L("Benchmark.Stress.Rate"), tick.CpuRate is { } r ? $"{N(r)} MB/s" : "—"));
            rows.Add(new(L("Benchmark.Stress.Errors"), N(tick.Errors), tick.Errors > 0 ? L("Benchmark.Stress.ErrorsNote") : ""));
        }
        if (plan.UsesGpu)
        {
            rows.Add(new(L("Benchmark.Stress.GpuTemp"), s?.GpuTemp is { } gt ? $"{N(gt)} °C" : L("Benchmark.Stress.NotReported"), "",
                (s?.GpuTemp ?? 0) / Limits.GpuTemperature));
            rows.Add(new(L("Benchmark.Stress.GpuLoad"), s?.GpuLoad is { } gl ? $"{N(gl)}%" : "—", "", (s?.GpuLoad ?? 0) / 100));
            rows.Add(new(L("Benchmark.Stress.GpuClock"), s?.GpuClock is { } gc ? $"{N(gc)} MHz" : "—"));
            rows.Add(new(L("Benchmark.Stress.GpuPower"), s?.GpuPower is { } gp ? $"{N(gp)} W" : L("Benchmark.Stress.NotReported")));
            rows.Add(new(L("Benchmark.Stress.Fps"), tick.Fps is { } f ? $"{N(f)} fps" : "—"));
        }
        StressLive = rows;
        StressThrottle = ThrottleText(tick.Throttle);
        Series(tick.Series);
    }

    private void Series(IReadOnlyList<StressSample> series)
    {
        var tail = series.TakeLast(240).ToArray();
        StressCpuTemp = tail.Select(q => q.CpuTemp).ToArray();
        StressGpuTemp = tail.Select(q => q.GpuTemp).ToArray();
        StressCpuClock = tail.Select(q => q.CpuClock).ToArray();
        StressGpuClock = tail.Select(q => q.GpuClock).ToArray();
        StressCpuLoad = tail.Select(q => q.CpuLoad).ToArray();
        StressGpuLoad = tail.Select(q => q.GpuLoad).ToArray();
    }

    private static string ThrottleText(IReadOnlyList<ThrottleEvent> events) => events.Count == 0 ? L("Benchmark.Stress.NoThrottle")
        : string.Join(" ", events.Select(e => L("Benchmark.Stress.Throttle." + e.Why,
            L(e.Part == "gpu" ? "Benchmark.Component.Gpu" : "Benchmark.Component.Cpu"), e.Drop)));

    private static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds)));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    private void RenderStress()
    {
        RenderStressLimits();
        if (StressRunning) return;
        var last = _runs.FirstOrDefault(r => r.Stress is not null);
        if (last?.Stress is not { } s)
        {
            StressVerdict = L("Benchmark.Stress.Intro");
            StressVerdictTone = "Info";
            StressSummary = [];
            return;
        }
        (StressVerdict, StressVerdictTone) = Verdict(s);
        var rows = new List<BenchmarkValueRow>
        {
            new(L("Benchmark.Stress.When"), Date(last.At), $"{TargetOptions[(int)s.Target].Name} · {IntensityOptions[(int)s.Intensity].Name}"),
            new(L("Benchmark.Stress.Duration"), $"{Duration(s.Elapsed)} / {Duration(s.Minutes * 60)}"),
        };
        if (s.Target != StressTarget.Gpu)
        {
            rows.Add(new(L("Benchmark.Stress.CpuTempMax"), s.CpuTempMax is { } c ? $"{N(c)} °C" : L("Benchmark.Stress.NotReported")));
            rows.Add(new(L("Benchmark.Stress.CpuClockRange"), s.CpuClockStart is null ? "—" : $"{N(s.CpuClockStart / 1000, 2)} → {N(s.CpuClockEnd / 1000, 2)} GHz"));
            rows.Add(new(L("Benchmark.Stress.CpuPerf"), Percent(s.RateEnd, s.RateStart) is { Length: > 0 } p ? p : "—"));
            rows.Add(new(L("Benchmark.Stress.Errors"), N(s.Errors), L("Benchmark.Stress.ThreadsUsed", s.Threads)));
        }
        if (s.Target != StressTarget.Cpu)
        {
            rows.Add(new(L("Benchmark.Stress.GpuTempMax"), s.GpuTempMax is { } g ? $"{N(g)} °C" : L("Benchmark.Stress.NotReported")));
            rows.Add(new(L("Benchmark.Stress.GpuClockRange"), s.GpuClockStart is null ? "—" : $"{N(s.GpuClockStart)} → {N(s.GpuClockEnd)} MHz"));
            rows.Add(new(L("Benchmark.Stress.GpuPowerAvg"), s.GpuPowerAvg is { } w ? $"{N(w)} W" : L("Benchmark.Stress.NotReported")));
            rows.Add(new(L("Benchmark.Stress.GpuPerf"), Percent(s.FpsEnd, s.FpsStart) is { Length: > 0 } p ? p : "—"));
        }
        rows.Add(new(L("Benchmark.Stress.ThrottleLabel"), ThrottleText(s.Throttle)));
        StressSummary = rows;
        if (!StressRunning) Series(s.Series);
    }

    internal static (string Text, string Tone) Verdict(StressResult s) => s.Reason switch
    {
        StressStopReason.CpuTemperature => (L("Benchmark.Stress.Verdict.CpuHot", N(s.ReasonValue)), "Danger"),
        StressStopReason.GpuTemperature => (L("Benchmark.Stress.Verdict.GpuHot", N(s.ReasonValue)), "Danger"),
        StressStopReason.CalculationErrors => (L("Benchmark.Stress.Verdict.Errors", N(s.Errors)), "Danger"),
        StressStopReason.SensorLost => (L("Benchmark.Stress.Verdict.SensorLost"), "Warning"),
        StressStopReason.NoThermalReading => (L("Benchmark.Stress.Verdict.NoThermal"), "Warning"),
        StressStopReason.GpuFailure => (L("Benchmark.Stress.Verdict.GpuFailure"), "Danger"),
        StressStopReason.MaxTimeExceeded => (L("Benchmark.Stress.Verdict.MaxTime"), "Warning"),
        StressStopReason.Cancelled => (L("Benchmark.Stress.Verdict.Cancelled"), "Neutral"),
        _ when s.Throttle.Count > 0 => (L("Benchmark.Stress.Verdict.Throttled"), "Warning"),
        _ => (L("Benchmark.Stress.Verdict.Stable"), "Success"),
    };

    // ------------------------------------------------------------------ histórico
    public IReadOnlyList<BenchmarkOption<string>> HistoryMetrics =>
    [
        new("score", L("Benchmark.History.MetricScore")), new("cpu", L("Benchmark.Component.Cpu")), new("gpu", L("Benchmark.Component.Gpu")),
        new("memory", L("Benchmark.Component.Memory")), new("disk", L("Benchmark.Component.Disk")),
    ];

    [ObservableProperty] private int _historyMetricIndex;
    [ObservableProperty] private IReadOnlyList<double?> _historyTrend = [];
    [ObservableProperty] private string _historyTrendCaption = "";
    [ObservableProperty] private IReadOnlyList<BenchmarkHistoryRow> _historyRows = [];
    [ObservableProperty] private string _historyEmpty = "";
    [ObservableProperty] private string _historyCount = "";

    partial void OnHistoryMetricIndexChanged(int value) => RenderHistory();

    private void RenderHistory()
    {
        var metric = HistoryMetrics[Math.Clamp(HistoryMetricIndex, 0, 4)].Value;
        var points = _runs.Where(r => r.Methodology == BenchmarkScoring.Methodology &&
                (metric == "score" ? r.Kind == BenchmarkKind.Full && r.Score is not null : r.ComponentScore(metric) is not null))
            .Reverse().Select(r => (double?)(metric == "score" ? r.Score : r.ComponentScore(metric))).ToArray();
        HistoryTrend = points;
        HistoryTrendCaption = points.Length switch
        {
            0 => L("Benchmark.History.NoTrend"),
            1 => L("Benchmark.History.OneResult"),
            _ => L("Benchmark.History.Trend", points.Length, N(points.Min()), N(points.Max())),
        };
        HistoryEmpty = _runs.Count == 0 ? L("Benchmark.History.Empty") : "";
        HistoryCount = _runs.Count == 0 ? "" : L("Benchmark.History.Count", _runs.Count);
        HistoryRows = _runs.Select(r =>
        {
            var previous = _runs.FirstOrDefault(p => p.At < r.At && p.Kind == r.Kind && p.Score is not null && p.Methodology == r.Methodology);
            var (outcome, tone) = Outcome(r.Outcome);
            if (r.Stress is { } st) tone = Verdict(st).Tone; // estável, throttling ou parada por segurança
            return new BenchmarkHistoryRow(r.Id, Date(r.At), KindName(r.Kind), outcome, tone,
                Summary(r), r.Kind == BenchmarkKind.Network ? $"{N(r.Network?.Down, 1)} Mbps" : N(r.Score),
                r.Score is null || previous is null ? "" : Percent(r.Score, previous.Score));
        }).ToArray();
    }

    private static (string, string) Outcome(BenchmarkOutcome outcome) => outcome switch
    {
        BenchmarkOutcome.Completed => (L("Benchmark.Outcome.Completed"), "Success"),
        BenchmarkOutcome.Partial => (L("Benchmark.Outcome.Partial"), "Warning"),
        BenchmarkOutcome.Cancelled => (L("Benchmark.Outcome.Cancelled"), "Neutral"),
        BenchmarkOutcome.TimedOut => (L("Benchmark.Outcome.TimedOut"), "Warning"),
        _ => (L("Benchmark.Outcome.Failed"), "Danger"),
    };

    private string Summary(BenchmarkRun r)
    {
        var parts = new List<string>();
        if (r.Kind == BenchmarkKind.Full)
            parts.AddRange(BenchmarkScoring.Components.Where(c => r.ComponentScore(c) is not null)
                .Select(c => $"{ComponentName(c)} {N(r.ComponentScore(c))}"));
        if (r.Cpu is { } cpu && r.Kind == BenchmarkKind.Cpu) parts.Add(L("Benchmark.History.CpuSummary", N(cpu.ScoreSingle), N(cpu.ScoreMulti), cpu.Threads));
        if (r.Gpu is { } gpu && r.Kind == BenchmarkKind.Gpu) parts.Add($"{N(gpu.Fill, 1)} / {N(gpu.Geometry, 1)} fps · {gpu.Renderer}");
        if (r.Memory is { } m && r.Kind == BenchmarkKind.Memory) parts.Add($"{N(m.Read, 1)} GB/s · {N(m.Latency, 1)} ns");
        if (r.Disk is { } d && r.Kind == BenchmarkKind.Disk) parts.Add($"{d.Drive} · {N(d.Tests.GetValueOrDefault("seq_q8")?.Read, 0)} MB/s");
        if (r.Network is { } n) parts.Add($"{N(n.Latency, 1)} ms · ↑ {N(n.Up, 1)} Mbps");
        if (r.Stress is { } s) parts.Add($"{TargetOptions[(int)s.Target].Name} · {Duration(s.Elapsed)}");
        if (r.Partial) parts.Add(L("Benchmark.History.PartialNote", string.Join(", ", r.Missing.Select(ComponentName))));
        parts.Add(r.Provisional || BenchmarkScoring.IsProvisional(r)
            ? $"{r.Methodology} · {L("Benchmark.Provisional.Short")}" : r.Methodology);
        return string.Join(" · ", parts);
    }

    [RelayCommand]
    private void DeleteRun(string? id)
    {
        if (id is null || IsBusy) return;
        try
        {
            if (!_history.Delete(id)) { Error = L("Benchmark.History.DeleteFailed"); return; }
            _runs = _history.Load();
            Message = L("Benchmark.History.Deleted");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = L("Benchmark.Error.History", e.Message); }
        Render();
    }

    [RelayCommand]
    private void ClearHistory()
    {
        if (IsBusy || _runs.Count == 0) return;
        if (Confirm?.Invoke(L("Benchmark.History.ClearTitle"), L("Benchmark.History.ClearConfirm", _runs.Count), "Benchmark.History.Clear") != true)
            return;
        try
        {
            var removed = _history.Clear();
            _runs = _history.Load();
            Message = L("Benchmark.History.Cleared", removed);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = L("Benchmark.Error.History", e.Message); }
        Render();
    }

    [RelayCommand] private void ExportJson() => Export("json", BenchmarkHistory.ExportJson);
    [RelayCommand] private void ExportCsv() => Export("csv", BenchmarkHistory.ExportCsv);

    private void Export(string extension, Func<IEnumerable<BenchmarkRun>, string> render)
    {
        if (_runs.Count == 0) { Message = L("Benchmark.History.Empty"); return; }
        var path = PickSavePath?.Invoke($"wincore-benchmark-{DateTime.Now:yyyyMMdd-HHmm}.{extension}",
            extension == "json" ? L("Benchmark.History.FilterJson") : L("Benchmark.History.FilterCsv"));
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            File.WriteAllText(path, render(_runs), new System.Text.UTF8Encoding(extension == "csv"));
            Message = L("Benchmark.History.Exported", Path.GetFileName(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = L("Benchmark.Error.Export", e.Message); }
    }
}
