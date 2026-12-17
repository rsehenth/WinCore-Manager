using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Components;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>1.1.1, Etapa 03F: barras de resultado do Benchmark.</summary>
public sealed partial class StartupPresentationTests
{
    [Theory]
    [InlineData(double.NaN, 0, 0)]
    [InlineData(double.NaN, .4, 0)]
    [InlineData(0, 0, 10)]
    [InlineData(.5, 0, 10)]
    [InlineData(1.8, 0, 10)]
    [InlineData(.5, .4, 16)]
    public Task ScoreBar03F_only_an_unavailable_measurement_takes_no_space(double fraction, double reference, double height) => WpfTestThread.Run(() =>
    {
        var bar = new ScoreBar { Fraction = fraction, Reference = reference };
        bar.Measure(new Size(300, double.PositiveInfinity));
        Assert.Equal(height, bar.DesiredSize.Height);
        return Task.CompletedTask;
    });

    [Fact]
    public void ScoreBar03F_fill_and_reference_share_one_linear_clamped_scale()
    {
        const double width = 402.5, span = 400, inset = ScoreBar.Inset;
        foreach (var f in new[] { 0, .01, .25, 1000 / BenchmarkViewModel.Scale, .5, .999, 1 })
            Assert.Equal(inset + span * f, ScoreBar.Position(width, f), 9);
        Assert.Equal(ScoreBar.Position(width, 1), ScoreBar.Position(width, 2.6));
        Assert.Equal(ScoreBar.Position(width, 0), ScoreBar.Position(width, -1));
    }

    [Theory]
    [InlineData(.25)]
    [InlineData(1000 / 2400d)]
    [InlineData(.75)]
    public Task ScoreBar03F_painted_fill_ends_at_the_measured_fraction(double fraction) => WpfTestThread.Run(() =>
    {
        var row = RenderScoreBar(fraction);
        var end = (int)ScoreBar.Position(400, fraction);
        Assert.Equal(FlatFill, row(end - 4, 5));
        Assert.Equal(FlatTrack, row(end + 4, 5));
        return Task.CompletedTask;
    });

    [Fact]
    public Task ScoreBar03F_zero_is_an_empty_capsule_and_unavailable_paints_nothing() => WpfTestThread.Run(() =>
    {
        var zero = RenderScoreBar(0);
        var unavailable = RenderScoreBar(double.NaN);
        for (var x = 12; x < 388; x++)
        {
            Assert.Equal(FlatTrack, zero(x, 5));
            Assert.Equal(default, unavailable(x, 5));
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task ScoreBar03F_only_a_result_above_the_scale_gets_the_overflow_sign() => WpfTestThread.Run(() =>
    {
        static bool Sign(Func<int, int, Color> pixel) =>
            Enumerable.Range(391, 6).Any(x => Enumerable.Range(3, 4).Any(y => pixel(x, y).R > 120));
        Assert.False(Sign(RenderScoreBar(1)));
        Assert.True(Sign(RenderScoreBar(2585 / 2400d)));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(AppTheme.Dark, false, true)]
    [InlineData(AppTheme.Light, false, true)]
    [InlineData(AppTheme.FullBlack, false, false)]
    [InlineData(AppTheme.FullWhite, false, false)]
    [InlineData(AppTheme.Dark, true, false)]
    public Task ScoreBar03F_only_light_and_dark_use_the_3d_art(AppTheme theme, bool highContrast, bool rich) => WpfTestThread.Run(() =>
    {
        var resources = Application.Current.Resources;
        ThemeResources.Install(resources, theme, highContrast);
        try
        {
            foreach (var key in new[] { "ScoreBarFrameImage", "ScoreBarGlassImage" })
            {
                var image = Application.Current.FindResource(key);
                if (rich) Assert.Equal(192, Assert.IsAssignableFrom<BitmapSource>(image).PixelWidth);
                else Assert.Null(Assert.IsType<DrawingImage>(image).Drawing);
            }
            foreach (var key in new[] { "Track", "Fill", "NeutralFill", "Rim", "Glow", "Overflow" })
            {
                var brush = Assert.IsAssignableFrom<Brush>(Application.Current.FindResource($"ScoreBar{key}Brush"));
                if (!rich) Assert.IsType<SolidColorBrush>(brush);
            }
        }
        finally { ThemeResources.Install(resources, AppTheme.Dark); }
        return Task.CompletedTask;
    });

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

    [Fact]
    public void ScoreBar03F_leaves_progress_bars_and_the_dns_chart_alone()
    {
        var views = Path.Combine(BenchmarkScoringTests.RepoRoot(), "src", "WinCoreManager", "Views");
        var page = File.ReadAllText(Path.Combine(views, "BenchmarkPage.xaml"));
        Assert.Equal(8, Regex.Count(page, "<c:ScoreBar "));
        Assert.DoesNotContain("MeterBar", page);
        Assert.Equal(["Progress", "StressProgress"],
            Regex.Matches(page, @"<ProgressBar Value=""\{Binding (\w+), Mode=OneWay\}""").Select(m => m.Groups[1].Value));
        var network = File.ReadAllText(Path.Combine(views, "NetworkPage.xaml"));
        Assert.Contains("<c:MeterBar Style=\"{StaticResource DnsMeter}\"", network);
        Assert.DoesNotContain("ScoreBar", network);
    }

    private static readonly Color FlatFill = Color.FromRgb(0x0A, 0x66, 0xCC);
    private static readonly Color FlatTrack = Color.FromRgb(0xEA, 0xEA, 0xEA);

    /// <summary>Desenha uma barra de 400x10 na skin Full White (cores chapadas) e devolve um leitor de pixels.</summary>
    private static Func<int, int, Color> RenderScoreBar(double fraction)
    {
        var resources = Application.Current.Resources;
        ThemeResources.Install(resources, AppTheme.FullWhite);
        try
        {
            var bar = new ScoreBar { Fraction = fraction };
            bar.Measure(new Size(400, 10));
            bar.Arrange(new Rect(0, 0, 400, 10));
            bar.UpdateLayout();
            var target = new RenderTargetBitmap(400, 10, 96, 96, PixelFormats.Pbgra32);
            target.Render(bar);
            var pixels = new byte[400 * 10 * 4];
            target.CopyPixels(pixels, 400 * 4, 0);
            return (x, y) =>
            {
                var i = (y * 400 + x) * 4;
                return Color.FromArgb(pixels[i + 3], pixels[i + 2], pixels[i + 1], pixels[i]);
            };
        }
        finally { ThemeResources.Install(resources, AppTheme.Dark); }
    }
}
