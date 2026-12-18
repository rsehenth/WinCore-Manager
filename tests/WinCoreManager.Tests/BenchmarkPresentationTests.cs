using System.IO;
using WinCoreManager.Components;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>Apresentação do Benchmark. Nenhum teste de desempenho ou de estresse é executado aqui.</summary>
[Collection(DriverLocalizationCollection.Name)]
public sealed partial class BenchmarkPresentationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wincore-bench-ui", Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private BenchmarkHistory History() => new(Path.Combine(_dir, "benchmarks.json"));

    private static BenchmarkRun Disk(int day, string drive, int score) => new()
    {
        Kind = BenchmarkKind.Disk, Outcome = BenchmarkOutcome.Completed, At = new DateTimeOffset(2026, 1, day, 0, 0, 0, TimeSpan.Zero),
        Score = score, Disk = new DiskResult(drive, 1024, new Dictionary<string, DiskTestResult>(), score, 1, 0),
    };

    internal sealed class ControlledGpu : IGpuBenchmarkHost
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<GpuMeasurement> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public double? Fps => null;
        public string? Failure => null;
        public Task StartAsync(bool full, CancellationToken token) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public Task<GpuMeasurement> MeasureAsync(IProgress<BenchmarkProgress>? progress, CancellationToken token)
        {
            Entered.TrySetResult();
            return Result.Task.WaitAsync(token);
        }
    }

    private sealed class FailingSound : Services.Sounds.ISoundService
    {
        public bool PlayStartup() => false;
        public bool NotifyTaskCompleted() => false;
        public Task<IDisposable> SuspendForMeasurementAsync() => Task.FromException<IDisposable>(new IOException("fixture audio failure"));
        public void Dispose() { }
    }

    [Fact]
    public async Task An_audio_coordination_failure_does_not_block_the_benchmark()
    {
        var gpu = new ControlledGpu();
        var vm = new BenchmarkViewModel(History(), sounds: new FailingSound()) { GpuHost = gpu };
        var running = vm.Run(BenchmarkKind.Gpu);
        await gpu.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        gpu.Result.SetResult(new GpuMeasurement(143, 383, "Fixture GPU", 1));
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Benchmark_completion_sound_waits_until_measurement_finishes()
    {
        var sounds = new StableEtapa09eTests.CountingSounds();
        var gpu = new ControlledGpu();
        var vm = new BenchmarkViewModel(History(), sounds: sounds) { GpuHost = gpu };
        var running = vm.Run(BenchmarkKind.Gpu);
        await gpu.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, sounds.Completions);
        gpu.Result.SetResult(new GpuMeasurement(143, 383, "Fixture GPU", 1));
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, sounds.Completions);
    }

    [Fact]
    public Task Benchmark_waits_for_prior_audio_and_defers_other_task_sounds() => WpfTestThread.Run(async () =>
    {
        var playback = new StableEtapa09eTests.FakePlayback();
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        void Dispatch(Action action)
        {
            if (dispatcher.CheckAccess()) action();
            else dispatcher.BeginInvoke(action);
        }
        using var sounds = new Services.Sounds.SoundService(new TestSettings(), playback,
            new StableEtapa09eTests.FakeClips(), Dispatch);
        Assert.True(sounds.PlayStartup());
        var gpu = new ControlledGpu();
        var vm = new BenchmarkViewModel(History(), sounds: sounds) { GpuHost = gpu };
        var running = vm.Run(BenchmarkKind.Gpu);
        Assert.False(gpu.Entered.Task.IsCompleted);
        playback.Finish();
        await gpu.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(sounds.NotifyTaskCompleted());
        Assert.Equal(["bootstart.mp3"], playback.Played);
        gpu.Result.SetResult(new GpuMeasurement(143, 383, "Fixture GPU", 1));
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["bootstart.mp3", "success.mp3"], playback.Played);
        playback.Finish();
        Assert.Equal(3, playback.Played.Count);
    });

    [Fact]
    public async Task Export_plays_one_sound_only_after_the_file_is_written()
    {
        var history = History();
        history.Save(Disk(1, "C:", 1000));
        var sounds = new StableEtapa09eTests.CountingSounds();
        var vm = new BenchmarkViewModel(history, sounds: sounds);
        await vm.LoadCommand.ExecuteAsync(null);
        vm.PickSavePath = (_, _) => null;
        vm.ExportJsonCommand.Execute(null);
        Assert.Equal(0, sounds.Completions);
        vm.PickSavePath = (_, _) => Path.Combine(_dir, "missing", "report.json");
        vm.ExportJsonCommand.Execute(null);
        Assert.Equal(0, sounds.Completions);
        vm.PickSavePath = (_, _) => Path.Combine(_dir, "report.json");
        vm.ExportJsonCommand.Execute(null);
        Assert.True(File.Exists(Path.Combine(_dir, "report.json")));
        Assert.Equal(1, sounds.Completions);
        vm.IsBusy = true;
        vm.PickSavePath = (_, _) => Path.Combine(_dir, "during-run.csv");
        vm.ExportCsvCommand.Execute(null);
        Assert.True(File.Exists(Path.Combine(_dir, "during-run.csv")));
        Assert.Equal(1, sounds.Completions);
        vm.IsBusy = false;
        Assert.Equal(2, sounds.Completions);
    }

    [Fact]
    public async Task Comparison_ignores_runs_that_are_not_comparable()
    {
        var history = History();
        history.Save(Disk(1, "C:", 1000));
        history.Save(Disk(2, "D:", 4000));
        history.Save(Disk(3, "C:", 1100));
        var vm = new BenchmarkViewModel(history);
        await vm.LoadCommand.ExecuteAsync(null);

        var latest = vm.HistoryRows[0];
        Assert.StartsWith("+", latest.Delta);
        Assert.Contains("10", latest.Delta); // contra o C: anterior (1000), não contra o D:
        Assert.Equal("", vm.HistoryRows[1].Delta);
        vm.SelectedHistory = latest;
        Assert.Equal(1000.ToString("N0", Localization.LocalizationService.Current.Culture), Assert.Single(vm.HistoryDetail).Previous);
    }

    [Fact]
    public async Task Deleting_a_record_requires_confirmation()
    {
        var history = History();
        history.Save(Disk(1, "C:", 1000));
        var vm = new BenchmarkViewModel(history);
        await vm.LoadCommand.ExecuteAsync(null);
        var id = Assert.Single(vm.HistoryRows).Id;

        vm.DeleteRunCommand.Execute(id); // sem página para confirmar
        vm.Confirm = (_, _, _) => false;
        vm.DeleteRunCommand.Execute(id);
        Assert.Single(history.Load());

        vm.Confirm = (_, _, _) => true;
        vm.DeleteRunCommand.Execute(id);
        Assert.Empty(history.Load());
    }

    [Fact]
    public void Stress_conditions_shown_match_the_engine_guard()
    {
        TelemetrySample? sample = null;
        var vm = new BenchmarkViewModel(History()) { Telemetry = new FakeTelemetry(() => sample) };
        vm.RefreshReadiness();
        Assert.Equal(BenchmarkViewModel.L("Benchmark.Stress.Block.NoCpuTemp"), vm.StressBlock);
        Assert.Equal("—", Assert.Single(vm.StressReadiness).Value);

        sample = new TelemetrySample(DateTimeOffset.Now, 10, 3000, 50, null, null, null, null, null);
        vm.RefreshReadiness();
        Assert.Equal("", vm.StressBlock);
        Assert.Equal("Success", Assert.Single(vm.StressReadiness).Tone);
    }

    [Fact]
    public async Task Declining_the_stress_confirmation_keeps_the_last_summary()
    {
        var history = History();
        history.Save(new BenchmarkRun
        {
            Kind = BenchmarkKind.Stress, Outcome = BenchmarkOutcome.Completed, At = DateTimeOffset.Now,
            Stress = new StressResult(StressTarget.Cpu, StressIntensity.Moderate, 1, 60, StressStopReason.Completed, null, 0, 2,
                70, null, null, null, null, null, null, null, null, null, null, [], []),
        });
        var vm = new BenchmarkViewModel(history)
        {
            Telemetry = new FakeTelemetry(() => new TelemetrySample(DateTimeOffset.Now, 5, 3000, 45, null, null, null, null, null)),
            Confirm = (_, _, _) => false, // recusa: nenhuma carga é iniciada
        };
        await vm.LoadCommand.ExecuteAsync(null);
        var summary = vm.StressSummary.Count;
        await vm.StartStressCommand.ExecuteAsync(null);
        Assert.False(vm.StressRunning);
        Assert.Equal(summary, vm.StressSummary.Count);
        Assert.NotEmpty(vm.StressVerdict);
    }

    [Fact]
    public void Session_curves_keep_only_fresh_readings_of_the_running_part()
    {
        var vm = new BenchmarkViewModel(History());
        var now = DateTimeOffset.Now;
        vm.RecordSession("memory.copy", new TelemetrySample(now, 50, 4000, null, null, null, null, null, null));
        vm.RecordSession("cpu.multi.sha256", new TelemetrySample(now.AddMinutes(-5), 50, 4000, null, null, null, null, null, null));
        Assert.False(vm.HasCpuSession);
        vm.RecordSession("cpu.multi.sha256", new TelemetrySample(now, 90, 4100, null, null, null, null, null, null));
        Assert.True(vm.HasCpuSession);
        Assert.Equal(90, Assert.Single(vm.CpuSessionLoad));
        Assert.False(vm.HasGpuSession);
    }

    [Theory]
    [InlineData(500, 1)]
    [InlineData(600, 2)]
    [InlineData(2000, 4)]
    public void Tiles_reflow_with_the_available_width(double width, int columns) =>
        Assert.Equal(columns, TileGrid.Columns(width, 250, 4, 4));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1645, 2000)]
    [InlineData(78, 80)]
    public void Chart_scale_ends_on_a_round_number(double peak, double top) => Assert.Equal(top, LineChart.Ceiling(peak));
}
