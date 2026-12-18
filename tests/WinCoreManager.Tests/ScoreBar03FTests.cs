using System.IO;
using WinCoreManager.Components;
using WinCoreManager.Models;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>1.1.1, Etapa 03F: escala linear e bindings de barras de resultado do Benchmark.</summary>
public sealed partial class StartupPresentationTests
{
    [Fact]
    public void ScoreBar03F_fill_and_reference_share_one_linear_clamped_scale()
    {
        const double width = 402.5, span = 400, inset = ScoreBar.Inset;
        foreach (var f in new[] { 0, .01, .25, 1000 / BenchmarkViewModel.Scale, .5, .999, 1 })
            Assert.Equal(inset + span * f, ScoreBar.Position(width, f), 9);
        Assert.Equal(ScoreBar.Position(width, 1), ScoreBar.Position(width, 2.6));
        Assert.Equal(ScoreBar.Position(width, 0), ScoreBar.Position(width, -1));
    }

    [Fact]
    public async Task ScoreBar03F_bindings_keep_scale_reference_overflow_and_absence()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wincore-scorebar", Guid.NewGuid().ToString("N"));
        try
        {
            var history = new BenchmarkHistory(Path.Combine(dir, "benchmarks.json"));
            var hardware = new HardwareFingerprint("CPU fixture", 2, 2, false, 16UL << 30, "GPU fixture", "Windows fixture");
            var run = new BenchmarkRun { Hardware = hardware, Outcome = BenchmarkOutcome.Completed, At = DateTimeOffset.Now };
            history.Save(run with
            {
                Kind = BenchmarkKind.Cpu, Score = 2000,
                Cpu = new CpuResult(new Dictionary<string, double>(), new Dictionary<string, double>(), null, 2585, 2007, 12, 6, false, 1, true, null,
                    [new CoreScaling(0, 1.5, [1.5]), new CoreScaling(0, .75, [.75])], 1),
            });
            history.Save(run with
            {
                Kind = BenchmarkKind.Disk, Score = 1200,
                Disk = new DiskResult("C:", 1024, new Dictionary<string, DiskTestResult>
                    { ["seq_q8"] = new(4000, 0, 1, 1, 1, 1), ["seq_q1"] = new(1000, null, 1, 1, 1, 1) }, 1200, 1, 0),
            });
            var vm = new BenchmarkViewModel(history) { ReadDriveSnapshot = () => [], ReadHardwareSnapshot = () => new(hardware, [], hardware.Gpu, null) };
            await vm.LoadCommand.ExecuteAsync(null);

            Assert.Equal(double.NaN, vm.CpuScores[0].Fraction);
            Assert.Equal(2585 / 2400d, vm.CpuScores[1].Fraction);
            Assert.Equal(1000 / 2400d, vm.CpuScores[1].Reference);
            Assert.Equal(2007 / 2400d, vm.CpuScores[2].Fraction);
            Assert.Equal([1, .5], vm.CpuUniformCores.Select(core => core.Fraction));
            Assert.All(vm.CpuKernels, kernel => Assert.Equal(double.NaN, kernel.Fraction));
            Assert.Contains(vm.DiskRows, row => row is { ReadFraction: 1, WriteFraction: 0 });
            Assert.Contains(vm.DiskRows, row => row.ReadFraction == .25 && double.IsNaN(row.WriteFraction));
            Assert.Contains(vm.DiskRows, row => double.IsNaN(row.ReadFraction) && double.IsNaN(row.WriteFraction));
            Assert.All(vm.NetworkTiles, tile => Assert.Equal(double.NaN, tile.Fraction));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
