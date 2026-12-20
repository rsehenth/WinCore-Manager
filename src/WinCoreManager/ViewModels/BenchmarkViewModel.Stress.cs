using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Notifications;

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
    [ObservableProperty] private bool _stressShowsCpu = true;
    [ObservableProperty] private bool _stressShowsGpu;
    [ObservableProperty] private bool _stressHasSeries;
    [ObservableProperty] private string _stressLimitsText = "";
    [ObservableProperty] private string _stressElapsed = "";
    [ObservableProperty] private string _stressRemaining = "";
    [ObservableProperty] private double _stressProgress;
    [ObservableProperty] private IReadOnlyList<BenchmarkTile> _stressLive = [];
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
        RefreshReadiness();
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
        StressHasSeries = false;
        StressLive = [];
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
            Activity.Wait();
            var confirmed = Confirm?.Invoke(L("Benchmark.Stress.ConfirmTitle"), L("Benchmark.Stress.Confirm",
                TargetOptions[Math.Clamp(StressTargetIndex, 0, 2)].Name, IntensityOptions[Math.Clamp(StressIntensityIndex, 0, 1)].Name, plan.Minutes, StressLimitsText),
                "Benchmark.Stress.Start") ?? false;
            if (!confirmed)
            {
                _activity.MarkIncomplete();
                return;
            }
            Activity.Begin();
            using var soundHold = await SuspendSoundsAsync();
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
            // Only a run that reaches its notification holds the release; every other exit frees it with IsBusy.
            _holdBenchmarkRelease = true;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            _activity.RequestCancel();
            Message = L("Benchmark.Cancelled");
        }
        catch (BenchmarkUnavailableException e)
        {
            _activity.MarkIncomplete();
            Error = L(e.Key, e.Arguments);
            save = false;
        }
        finally
        {
            if (run.Stress?.Reason != StressStopReason.Completed) _activity.MarkIncomplete();
            _cancel = null;
            _runningKind = null;
            GpuStageVisible = false;
            IsBusy = StressRunning = false;
            PhaseText = "";
            _gate.Release();
            SensorsNeededChanged?.Invoke(this, EventArgs.Empty);
            if (!save) RenderStress(); // nada rodou: volta a mostrar o último teste
        }
        var playedSound = false;
        var historySaved = false;
        if (save && run.Stress is not null)
        {
            try
            {
                _history.Save(run);
                _runs = _history.Load();
                historySaved = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = L("Benchmark.Error.History", e.Message); }
            Message = run.Stress.StoppedEarly && run.Stress.Reason != StressStopReason.Cancelled
                ? L("Benchmark.Stress.StoppedSafety") : L("Benchmark.Stress.Finished");
            if (run.Stress.Reason == StressStopReason.Completed) playedSound = _sounds?.NotifyTaskCompleted() == true;
        }
        Render();
        try
        {
            if (save && run.Stress is not null)
                Notifications?.Publish(ModuleNotificationFactory.ForStressTest(run, run.Stress, playedSound, historySaved));
        }
        finally
        {
            _holdBenchmarkRelease = false;
            Notifications?.SetBenchmarkMeasuring(false);
        }
    }

    private bool Fresh(TelemetrySample? sample) => sample is not null && _time.GetLocalNow() - sample.At <= Limits.Stale;

    private void OnStressTick(StressPlan plan, StressTick tick)
    {
        if (!StressRunning) return;
        var total = plan.Duration.TotalSeconds;
        (StressShowsCpu, StressShowsGpu) = (plan.UsesCpu, plan.UsesGpu);
        StressProgress = Progress = Math.Clamp(tick.Elapsed / total, 0, 1);
        StressElapsed = Duration(tick.Elapsed);
        StressRemaining = Duration(tick.Remaining);
        PhaseText = L("Benchmark.Stress.Clock", StressElapsed, StressRemaining);
        var s = tick.Sample is { } sample && Fresh(sample) ? sample : null;
        var rows = new List<BenchmarkTile>();
        // sem leitura, o indicador mostra "—" e o motivo; nunca zero
        BenchmarkTile Reading(string label, double? value, string unit, double full = 0, int decimals = 0) =>
            new(label, N(value, decimals), value is null ? "" : unit, value is null ? L("Benchmark.Stress.NotReported") : "",
                full > 0 ? (value ?? 0) / full : 0);
        if (plan.UsesCpu)
        {
            rows.Add(Reading(L("Benchmark.Stress.CpuTemp"), s?.CpuTemp, "°C", Limits.CpuTemperature));
            rows.Add(Reading(L("Benchmark.Stress.CpuLoad"), s?.CpuLoad, "%", 100));
            rows.Add(Reading(L("Benchmark.Stress.CpuClock"), s?.CpuClock / 1000, "GHz", decimals: 2));
            rows.Add(Reading(L("Benchmark.Stress.Rate"), tick.CpuRate, "MB/s"));
            rows.Add(new(L("Benchmark.Stress.Errors"), N(tick.Errors), "", tick.Errors > 0 ? L("Benchmark.Stress.ErrorsNote") : "",
                Tone: tick.Errors > 0 ? "Danger" : "Neutral"));
        }
        if (plan.UsesGpu)
        {
            rows.Add(Reading(L("Benchmark.Stress.GpuTemp"), s?.GpuTemp, "°C", Limits.GpuTemperature));
            rows.Add(Reading(L("Benchmark.Stress.GpuLoad"), s?.GpuLoad, "%", 100));
            rows.Add(Reading(L("Benchmark.Stress.GpuClock"), s?.GpuClock, "MHz"));
            rows.Add(Reading(L("Benchmark.Stress.GpuPower"), s?.GpuPower, "W"));
            rows.Add(Reading(L("Benchmark.Stress.Fps"), tick.Fps, "fps"));
        }
        StressLive = rows;
        StressThrottle = ThrottleText(tick.Throttle);
        Series(tick.Series);
    }

    private void Series(IReadOnlyList<StressSample> series)
    {
        var tail = series.TakeLast(240).ToArray();
        StressHasSeries = tail.Length > 1;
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
            StressHasSeries = false;
            return;
        }
        (StressShowsCpu, StressShowsGpu) = (s.Target != StressTarget.Gpu, s.Target != StressTarget.Cpu);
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

    [ObservableProperty] private BenchmarkHistoryRow? _selectedHistory;
    [ObservableProperty] private string _historyDetailTitle = "";
    [ObservableProperty] private string _historyDetailNote = "";
    [ObservableProperty] private IReadOnlyList<BenchmarkCompareRow> _historyDetail = [];

    partial void OnSelectedHistoryChanged(BenchmarkHistoryRow? value) => RenderHistoryDetail();

    private static string ComparisonKey(BenchmarkKind kind) => kind switch
    {
        BenchmarkKind.Full => "score", BenchmarkKind.Cpu => "cpu", BenchmarkKind.Gpu => "gpu",
        BenchmarkKind.Memory => "memory", BenchmarkKind.Disk => "disk", BenchmarkKind.Network => "network", _ => "",
    };

    private void RenderHistoryDetail()
    {
        var run = _runs.FirstOrDefault(r => r.Id == SelectedHistory?.Id);
        HistoryDetail = [];
        HistoryDetailTitle = run is null ? "" : $"{KindName(run.Kind)}, {Date(run.At)}";
        if (run is null) { HistoryDetailNote = L("Benchmark.History.SelectHint"); return; }
        static bool Measured(BenchmarkRun r) => r.Outcome is BenchmarkOutcome.Completed or BenchmarkOutcome.Partial;
        var key = ComparisonKey(run.Kind);
        var previous = key.Length == 0 || !Measured(run) ? null
            : _runs.FirstOrDefault(r => r.At < run.At && r.Kind == run.Kind && Measured(r) && Compatible(run, r, key));
        if (previous is null)
        {
            HistoryDetailNote = run.Stress is { } stress ? Verdict(stress).Text : L("Benchmark.Compare.None");
            return;
        }
        HistoryDetailNote = L("Benchmark.History.ComparedWith", Date(previous.At));
        var rows = new List<BenchmarkCompareRow>();
        void Row(string name, double? now, double? before, int decimals = 0)
        {
            if (now is null && before is null) return;
            rows.Add(new(name, N(now, decimals), N(before, decimals), Percent(now, before), Tone(now, before)));
        }
        switch (run.Kind)
        {
            case BenchmarkKind.Full:
                Row(L("Benchmark.ScoreName"), run.Score, previous.Score);
                foreach (var c in BenchmarkScoring.Components) Row(ComponentName(c), run.ComponentScore(c), previous.ComponentScore(c));
                break;
            case BenchmarkKind.Cpu:
                Row(L("Benchmark.History.MetricComponent"), run.Score, previous.Score);
                Row(L("Benchmark.Cpu.ScoreSingle"), run.Cpu?.ScoreSingle, previous.Cpu?.ScoreSingle);
                Row(L("Benchmark.Cpu.ScoreMulti"), run.Cpu?.ScoreMulti, previous.Cpu?.ScoreMulti);
                break;
            case BenchmarkKind.Gpu:
                Row(L("Benchmark.History.MetricComponent"), run.Score, previous.Score);
                Row(L("Benchmark.Gpu.Fill") + " (fps)", run.Gpu?.Fill, previous.Gpu?.Fill, 1);
                Row(L("Benchmark.Gpu.Geometry") + " (fps)", run.Gpu?.Geometry, previous.Gpu?.Geometry, 1);
                break;
            case BenchmarkKind.Memory:
                Row(L("Benchmark.History.MetricComponent"), run.Score, previous.Score);
                Row(L("Benchmark.Memory.Read") + " (GB/s)", run.Memory?.Read, previous.Memory?.Read, 1);
                Row(L("Benchmark.Memory.Write") + " (GB/s)", run.Memory?.Write, previous.Memory?.Write, 1);
                Row(L("Benchmark.Memory.Copy") + " (GB/s)", run.Memory?.Copy, previous.Memory?.Copy, 1);
                break;
            case BenchmarkKind.Disk:
                Row(L("Benchmark.History.MetricComponent"), run.Score, previous.Score);
                break;
            case BenchmarkKind.Network:
                Row(L("Benchmark.Network.Down") + " (Mbps)", run.Network?.Down, previous.Network?.Down, 1);
                Row(L("Benchmark.Network.Up") + " (Mbps)", run.Network?.Up, previous.Network?.Up, 1);
                break;
        }
        HistoryDetail = rows;
    }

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
        var selected = SelectedHistory?.Id;
        HistoryRows = _runs.Select(r =>
        {
            var key = ComparisonKey(r.Kind);
            var previous = key.Length == 0 ? null : _runs.FirstOrDefault(p => p.At < r.At && p.Kind == r.Kind && p.Score is not null
                && Compatible(r, p, key));
            var (outcome, tone) = Outcome(r.Outcome);
            if (r.Stress is { } st) tone = Verdict(st).Tone; // estável, throttling ou parada por segurança
            return new BenchmarkHistoryRow(r.Id, Date(r.At), KindName(r.Kind), outcome, tone,
                Summary(r), r.Kind == BenchmarkKind.Network ? $"{N(r.Network?.Down, 1)} Mbps" : N(r.Score),
                r.Score is null || previous is null ? "" : Percent(r.Score, previous.Score));
        }).ToArray();
        SelectedHistory = HistoryRows.FirstOrDefault(x => x.Id == selected) ?? HistoryRows.FirstOrDefault();
        RenderHistoryDetail();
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
        if (_runs.FirstOrDefault(r => r.Id == id) is not { } run) return;
        if (Confirm?.Invoke(L("Benchmark.History.DeleteTitle"), L("Benchmark.History.DeleteConfirm", KindName(run.Kind), Date(run.At)),
                "Benchmark.History.Delete") != true)
            return;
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
            if (IsBusy) _deferredExportSounds++;
            else _sounds?.NotifyTaskCompleted();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = L("Benchmark.Error.Export", e.Message); }
    }

    private int _deferredExportSounds;
    private bool _holdBenchmarkRelease;

    partial void OnIsBusyChanged(bool value)
    {
        _activity.Sync(value);
        if (value || !_holdBenchmarkRelease)
            Notifications?.SetBenchmarkMeasuring(value);
        if (value) return;
        var pending = _deferredExportSounds;
        _deferredExportSounds = 0;
        for (var i = 0; i < pending; i++) _sounds?.NotifyTaskCompleted();
    }
}
