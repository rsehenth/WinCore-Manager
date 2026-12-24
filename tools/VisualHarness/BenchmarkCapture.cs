using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// --benchmark true [--overview-only] [--theme Dark|Light] [--language pt-BR|en-US] [--size 1280x820] [--scale 1] [--states false]
// Evidência visual das oito abas com dados FICTÍCIOS, gravados só na pasta isolada da captura.
// Nenhum benchmark, teste de estresse ou acesso à rede é executado: os estados "em andamento" são apenas propriedades.
internal static partial class Program
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static async Task CaptureBenchmark(MainWindow window, MainViewModel vm, string outDir, string tag, double scale)
    {
        var bench = vm.Benchmark ?? throw new InvalidOperationException("Benchmark não registrado");
        var data = App.Services.GetService(typeof(ISettingsService)) is ISettingsService settings ? settings.DataDirectory : "";
        if (!Path.GetFullPath(data).StartsWith(Path.GetFullPath(outDir), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A captura precisa de uma pasta de dados isolada: " + data);
        var historyPath = Path.Combine(data, "benchmarks.json");
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
        File.Delete(Path.Combine(outDir, $"{tag}-bindings.log"));
        using var bindings = new TextWriterTraceListener(Path.Combine(outDir, $"{tag}-bindings.log"));
        PresentationTraceSources.DataBindingSource.Listeners.Add(bindings);
        Trace.AutoFlush = true;
        File.Delete(historyPath);

        var type = typeof(BenchmarkViewModel);
        var cores = Enumerable.Range(0, 14).Select(i => new PhysicalCore((byte)(i < 6 ? 1 : 0), i < 6,
            i < 6 ? [new(0, (byte)(i * 2)), new(0, (byte)(i * 2 + 1))] : [new(0, (byte)(i + 6))])).ToArray();
        var hardware = new HardwareFingerprint("13th Gen Intel(R) Core(TM) i5-13600K", 14, 20, true, 32UL << 30,
            "NVIDIA GeForce RTX 4060", "Windows 11 Pro 25H2 (26200)") { RamConfiguration = "fixture DDR5" };
        var snapshot = new BenchmarkHardwareSnapshot(hardware, cores, hardware.Gpu, new(32UL << 30, "DDR5", 5600, "fixture DDR5"));
        bench.ReadHardwareSnapshot = () => snapshot;
        bench.ReadDriveSnapshot = () =>
        [
            new DiskTarget("C:", "Sistema", "NTFS", 1000L << 30, 412L << 30, true)
                { Inventory = new("Samsung SSD 990 PRO 1TB", "NVMe", "fixture-volume", "fixture-system-disk") },
            new DiskTarget("D:", "Dados", "NTFS", 2000L << 30, 1310L << 30, false),
        ];
        bench.Telemetry = new FixtureTelemetry(null);
        var page = vm.NavItems.Single(item => item.ViewModel is BenchmarkViewModel);
        var states = Args.GetValueOrDefault("states", "true") != "false";

        async Task Open()
        {
            vm.NavItems[0].IsSelected = true;
            await Settle(250);
            page.IsSelected = true;
            await Settle(700);
            if (bench.LoadCommand.ExecutionTask is { } load) await load;
        }

        async Task Tab(int index, string state, bool full = true)
        {
            bench.SelectedTab = index;
            await Settle(800);
            var name = $"{tag}-{state}-{index + 1}-{BenchmarkTabs[index]}";
            Shot((FrameworkElement)window.Content, Path.Combine(outDir, name + ".png"), scale);
            if (!full) return;
            var view = Descendant<BenchmarkPage>(window);
            var scroll = Descendants<ScrollViewer>(view).FirstOrDefault(s => s.IsVisible && s.ScrollableHeight > 4
                && s.Content is FrameworkElement);
            if (scroll is not null) Shot((FrameworkElement)scroll.Content, Path.Combine(outDir, name + "-inteira.png"), scale);
        }

        await Open();
        var history = new BenchmarkHistory(historyPath);
        if (Args.ContainsKey("overview-only"))
        {
            await Tab(0, "estimada", full: false);
            bench.SelectedDrive = bench.Drives[1];
            await Tab(0, "estimada-parcial", full: false);
            const string unknownGpu = "Unlisted graphics adapter";
            bench.ReadHardwareSnapshot = () => snapshot with
            {
                Fingerprint = hardware with { Gpu = unknownGpu, RamConfiguration = null }, MainGpu = unknownGpu, Memory = null,
            };
            await bench.LoadCommand.ExecuteAsync(null);
            await Tab(0, "indisponivel", full: false);

            bench.ReadHardwareSnapshot = () => snapshot;
            bench.SelectedDrive = bench.Drives[0];
            var run = FixtureRuns(hardware).Last();
            history.Save(run with { Kind = BenchmarkKind.Cpu, Score = run.Cpu?.Score, Gpu = null, Memory = null, Disk = null });
            history.Save(run with { Kind = BenchmarkKind.Gpu, Score = run.Gpu?.Score, Cpu = null, Memory = null, Disk = null, Provisional = false });
            history.Save(run with { Kind = BenchmarkKind.Memory, Score = run.Memory?.Score, Cpu = null, Gpu = null, Disk = null, Provisional = false });
            history.Save(run with { Kind = BenchmarkKind.Disk, Score = run.Disk?.Score, Cpu = null, Gpu = null, Memory = null, Provisional = false });
            await bench.LoadCommand.ExecuteAsync(null);
            await Tab(0, "composicao", full: false);
            history.Save(run);
            await bench.LoadCommand.ExecuteAsync(null);
            await Tab(0, "completo", full: false);
            return;
        }

        if (states)
        {
            for (var i = 0; i < 8; i++) await Tab(i, "vazio", full: false);
        }

        foreach (var run in FixtureRuns(hardware)) history.Save(run);
        await Open();
        for (var i = 0; i < 8; i++) await Tab(i, "dados");

        if (!states) return;

        // em andamento
        bench.IsBusy = true;
        bench.RunningLabel = BenchmarkViewModel.KindName(BenchmarkKind.Full);
        bench.PhaseText = BenchmarkViewModel.PhaseName("disk.rnd_q32.read");
        bench.RunningComponent = "disk";
        bench.Progress = 0.58;
        bench.LiveText = "312 MB/s";
        bench.LiveTelemetry = bench.TelemetryLine(FixtureSample(71, 54));
        await Tab(0, "andamento", full: false);
        await Tab(4, "andamento", full: false);
        bench.IsBusy = false;
        bench.RunningComponent = "";

        // falha e cancelamento
        bench.Error = BenchmarkViewModel.L("Benchmark.Gpu.NoWebGl");
        await Tab(2, "falha", full: false);
        bench.Error = "";
        bench.Message = BenchmarkViewModel.L("Benchmark.Cancelled");
        await Tab(0, "cancelado", full: false);
        bench.Message = "";

        // estresse bloqueado (sem temperatura confiável) e em andamento (leituras fictícias, nenhuma carga)
        bench.StressProfileIndex = 2;
        bench.Error = BenchmarkViewModel.L("Benchmark.Stress.Block.NoCpuTemp");
        await Tab(6, "bloqueado");
        bench.Error = "";
        bench.Telemetry = new FixtureTelemetry(FixtureSample(78, 66));
        bench.StressTargetIndex = 2;
        bench.IsBusy = bench.StressRunning = true;
        bench.RunningLabel = BenchmarkViewModel.KindName(BenchmarkKind.Stress);
        var series = FixtureSeries();
        bench.StressVerdict = "";
        bench.StressSummary = [];
        var tick = new StressTick(372, 528, FixtureSample(78, 66), 7420, 214, 0, [], series);
        type.GetMethod("OnStressTick", Hidden)!.Invoke(bench,
            [new StressPlan(StressTarget.Both, StressIntensity.Moderate, 15), tick]);
        await Tab(6, "andamento");
        bench.IsBusy = bench.StressRunning = false;
    }

    private static readonly string[] BenchmarkTabs =
        ["geral", "processador", "graficos", "memoria", "discos", "rede", "estresse", "historico"];

    private sealed class FixtureTelemetry(TelemetrySample? sample) : IBenchmarkTelemetry
    {
        public TelemetrySample? Latest => sample is null ? null : sample with { At = DateTimeOffset.Now };
        public IDisposable Hold() => new MemoryStream();
    }

    private static TelemetrySample FixtureSample(double cpu, double gpu) =>
        new(DateTimeOffset.Now, 97, 4210, cpu, 99, 2115, gpu, 168, 5UL << 30);

    private static StressSample[] FixtureSeries() => Enumerable.Range(0, 180).Select(i =>
    {
        var ramp = 1 - Math.Exp(-i / 28d);
        return new StressSample(i * 2, 96 + Math.Sin(i / 5d) * 2, 4600 - ramp * 420 + Math.Sin(i / 7d) * 35, 46 + ramp * 31 + Math.Sin(i / 9d),
            97 + Math.Sin(i / 6d) * 2, 2180 - ramp * 80 + Math.Sin(i / 8d) * 18, 42 + ramp * 24 + Math.Sin(i / 11d), 150 + ramp * 20);
    }).ToArray();

    private static IEnumerable<BenchmarkRun> FixtureRuns(HardwareFingerprint hardware)
    {
        var start = new DateTimeOffset(2026, 11, 2, 19, 12, 0, TimeSpan.Zero);

        CpuResult Cpu(double k) => new(
            new Dictionary<string, double> { ["sha256"] = 1620 * k, ["blake2b"] = 590 * k, ["zlib_c"] = 13.9 * k, ["zlib_d"] = 301 * k },
            new Dictionary<string, double> { ["sha256"] = 17650 * k, ["blake2b"] = 5900 * k, ["zlib_c"] = 168 * k, ["zlib_d"] = 2710 * k },
            (int)(1204 * k), (int)(2486 * k), (int)(1930 * k), 20, 14, true, 1, true, 10.9,
            Enumerable.Range(0, 14).Select(i => i < 6
                ? new CoreScaling(1, 1.52 - i * 0.012, [1.0, 0.52 - i * 0.004])
                : new CoreScaling(0, 0.91 - (i - 6) * 0.008, [0.91 - (i - 6) * 0.008])).ToArray(), 61);

        MemoryResult Memory(double k) => new(38.4 * k, 61.7 * k, 52.9 * k, 74.3 / k, 1024, 20, (int)(1332 * k), 24);

        DiskResult Disk(double k) => new("C:", 1024, new Dictionary<string, DiskTestResult>
        {
            ["seq_q8"] = new(6840 * k, 5980 * k, 6523, 5703, 1225, 1401),
            ["seq_q1"] = new(3910 * k, 4620 * k, 3729, 4406, 267, 226),
            ["rnd_q32"] = new(742 * k, 611 * k, 181152, 149170, 176, 214),
            ["rnd_q1"] = new(71.3 * k, 214 * k, 17407, 52246, 57.2, 18.9),
        }, (int)(1388 * k), 118, 5L << 30) { TargetFingerprint = "fixture-system-disk" };

        GpuResult Gpu(double k) => new(231 * k, 604 * k, (int)(1594 * k), hardware.Gpu, GpuBenchmark.Resolution,
            false, null, 34);

        var index = 0;
        BenchmarkRun Run(BenchmarkKind kind, BenchmarkOutcome outcome, double seconds) => new()
        {
            Kind = kind, Outcome = outcome, At = start.AddDays(index++ * 3), Seconds = seconds, Hardware = hardware,
        };

        BenchmarkRun Full(double k) => Run(BenchmarkKind.Full, BenchmarkOutcome.Completed, 241) with
        {
            Score = (int)(1582 * k), Cpu = Cpu(k), Memory = Memory(k), Disk = Disk(k), Gpu = Gpu(k), Provisional = true,
        };

        yield return Full(0.91);
        yield return Full(0.95);
        yield return Run(BenchmarkKind.Network, BenchmarkOutcome.Completed, 22) with
        {
            Network = new NetworkResult("speed.cloudflare.com", "GRU", 11.8, 1.4, 482.6, 241.9, 100_000_000, 50_000_000, 22),
        };
        yield return Run(BenchmarkKind.Cpu, BenchmarkOutcome.Cancelled, 18);
        yield return Run(BenchmarkKind.Full, BenchmarkOutcome.Partial, 190) with
        {
            Score = 1498, Partial = true, Missing = ["gpu"], Cpu = Cpu(0.97), Memory = Memory(0.98), Disk = Disk(0.96), Provisional = true,
        };
        yield return Run(BenchmarkKind.Disk, BenchmarkOutcome.Failed, 4) with { Error = "Benchmark.Error.DiskCreate" };
        yield return Full(1.02);
        yield return Run(BenchmarkKind.Stress, BenchmarkOutcome.Completed, 900) with
        {
            Stress = new StressResult(StressTarget.Both, StressIntensity.Moderate, 15, 900, StressStopReason.Completed, null, 0, 10,
                79, 67, 4600, 4180, 2180, 2100, 164, 7810, 7420, 221, 214, [new ThrottleEvent("cpu", "thermal", 9)], FixtureSeries()),
        };
        yield return Full(1.04);
    }
}
