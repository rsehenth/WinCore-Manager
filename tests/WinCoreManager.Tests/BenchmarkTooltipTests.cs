using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class BenchmarkPresentationTests
{
    private const string Cpu = "cpu", Gpu = "gpu", TooltipMemory = "memory", TooltipDisk = "disk";
    private static readonly string[] Components = [Cpu, Gpu, TooltipMemory, TooltipDisk];

    private static readonly HardwareFingerprint TooltipHardware =
        new("CPU fixture", 6, 12, false, 16UL << 30, "GPU fixture", "Windows fixture") { RamConfiguration = "DDR5 fixture" };

    private static readonly BenchmarkStorageProfile TooltipStorage = new("Fixture SSD 1TB", "NVMe", "volume-fixture", "target-fixture");

    private static readonly DiskTarget TooltipDrive = new("C:", "Fixture", "NTFS", 1L << 40, 500L << 30, true) { Inventory = TooltipStorage };

    /// <summary>Um benchmark completo fictício: é o caso em que os quatro ícones aparecem.</summary>
    private BenchmarkViewModel CreateFullRun()
    {
        var history = new BenchmarkHistory(Path.Combine(_dir, "benchmarks.json"));
        history.Save(new BenchmarkRun
        {
            Hardware = TooltipHardware, Outcome = BenchmarkOutcome.Completed, Kind = BenchmarkKind.Full, Score = 1724,
            At = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
            Cpu = new CpuResult(new Dictionary<string, double>(), new Dictionary<string, double>(), 1200, 1200, 1200, 12, 6, false, 1, true, null, [], 1),
            Gpu = new GpuResult(143, 383, 1200, TooltipHardware.Gpu, GpuBenchmark.Resolution, false, null, 1),
            Memory = new MemoryResult(24, 52, 31, 78, 1024, 12, 1200, 1),
            Disk = new DiskResult("C:", 1024, new Dictionary<string, DiskTestResult>(), 1200, 1, 0) { TargetFingerprint = TooltipStorage.Fingerprint },
            Missing = [],
        });
        return new BenchmarkViewModel(history)
        {
            ReadHardwareSnapshot = () => new(TooltipHardware, [], TooltipHardware.Gpu, new(16UL << 30, "DDR5", 5600, "DDR5 fixture")),
            ReadDriveSnapshot = () => [TooltipDrive],
        };
    }

    private static List<Button> InfoIcons(FrameworkElement page) =>
        Visuals<Button>(page).Where(button => button.Name == "ReferenceInfo" && button.IsVisible).ToList();

    private static BenchmarkComponentRow RowOf(Button icon) => (BenchmarkComponentRow)icon.DataContext;

    private static async Task<Window> RenderTooltipPage(BenchmarkViewModel vm, FrameworkElement page, int width, int height)
    {
        var window = new Window
        {
            Content = page, Width = width, Height = height, Opacity = 0, ShowActivated = false, ShowInTaskbar = false,
        };
        window.Show();
        await vm.LoadCommand.ExecutionTask!;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        return window;
    }

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, 860, 520)]
    public Task Four_info_icons_are_reachable_by_mouse_and_keyboard(string culture, AppTheme theme, int width, int height) =>
        WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply(culture);
            ThemeResources.Install(Application.Current.Resources, theme);
            var vm = CreateFullRun();
            var page = new BenchmarkPage { DataContext = vm };
            var window = await RenderTooltipPage(vm, page, width, height);
            try
            {
                var icons = InfoIcons(page);
                Assert.Equal(4, icons.Count);
                Assert.Equal(Components, icons.Select(icon => RowOf(icon).Id)); // ordem visual = ordem do Tab
                Assert.Equal(4, icons.Select(icon => RowOf(icon).ReferenceTip).Distinct().Count());

                foreach (var icon in icons)
                {
                    var row = RowOf(icon);
                    Assert.True(icon.IsHitTestVisible && icon.IsEnabled && icon.Focusable);
                    Assert.True(KeyboardNavigation.GetIsTabStop(icon));
                    Assert.True(icon.ActualWidth >= 24 && icon.ActualHeight >= 24, $"{row.Id}: {icon.ActualWidth}x{icon.ActualHeight}");
                    Assert.Equal(Cursors.Hand, CursorOver(icon));

                    // O centro do ícone é realmente o ícone: nada cobre o alvo (com o ícone à vista, também na janela mínima).
                    icon.BringIntoView();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    var centre = icon.TranslatePoint(new Point(icon.ActualWidth / 2, icon.ActualHeight / 2), page);
                    var hit = VisualTreeHelper.HitTest(page, centre);
                    Assert.NotNull(hit);
                    var inside = false;
                    for (DependencyObject? node = hit!.VisualHit; node is not null; node = VisualTreeHelper.GetParent(node))
                        if (ReferenceEquals(node, icon)) { inside = true; break; }
                    Assert.True(inside, $"{row.Id}: o clique no ícone atinge {hit.VisualHit.GetType().Name}");

                    var tip = Assert.IsType<ToolTip>(icon.ToolTip);
                    Assert.Equal(PlacementMode.Bottom, tip.Placement);
                    Assert.Equal(row.ReferenceName, AutomationProperties.GetName(icon));
                    Assert.Equal(row.ReferenceTip, AutomationProperties.GetHelpText(icon));
                    Assert.True(AutomationProperties.GetName(icon).Length < row.ReferenceTip.Length);

                    // Clique, Enter e Espaço passam pelo mesmo caminho: o texto abre sem depender do hover.
                    icon.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.True(tip.IsOpen, $"{row.Id}: o clique não abriu o tooltip");
                    Assert.Equal(row.ReferenceTip, Assert.IsType<TextBlock>(tip.Content).Text);
                    Assert.True(tip.ActualHeight > 0, $"{row.Id}: o tooltip abriu sem altura");
                    icon.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.False(tip.IsOpen, $"{row.Id}: o segundo clique não fechou o tooltip");
                }
            }
            finally
            {
                window.Close();
                ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            }
        });

    [Fact]
    public Task Opening_another_tip_and_changing_language_close_the_current_tip() => WpfTestThread.Run(async () =>
    {
        var vm = CreateFullRun();
        var page = new BenchmarkPage { DataContext = vm };
        var window = await RenderTooltipPage(vm, page, 1280, 820);
        try
        {
            var icons = InfoIcons(page);
            var first = (ToolTip)icons[0].ToolTip;
            var second = (ToolTip)icons[1].ToolTip;
            icons[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(first.IsOpen);
            icons[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.False(first.IsOpen);
            Assert.True(second.IsOpen);
            LocalizationService.Current.Apply("en-US");
            Assert.False(second.IsOpen);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Provisional_cpu_tooltip_says_the_reference_is_provisional() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var vm = CreateFullRun();
        var page = new BenchmarkPage { DataContext = vm };
        var window = await RenderTooltipPage(vm, page, 1280, 820);
        try
        {
            var provisional = LocalizationService.Current["Benchmark.Tip.Provisional"];
            Assert.Contains(provisional, RowOf(InfoIcons(page).Single(icon => RowOf(icon).Id == Cpu)).ReferenceTip);
            Assert.DoesNotContain(provisional, RowOf(InfoIcons(page).Single(icon => RowOf(icon).Id == Gpu)).ReferenceTip);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Tooltip_content_follows_language_and_theme_without_stale_text() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var vm = CreateFullRun();
        var page = new BenchmarkPage { DataContext = vm };
        var window = await RenderTooltipPage(vm, page, 1280, 820);
        try
        {
            var icon = InfoIcons(page).Single(item => RowOf(item).Id == TooltipMemory);

            async Task<string> Open(Button button)
            {
                var tip = (ToolTip)button.ToolTip;
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var text = Assert.IsType<TextBlock>(tip.Content).Text;
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                return text;
            }

            var portuguese = await Open(icon);
            Assert.Contains("referência", portuguese);

            // Tema não recria a lista: o mesmo ícone, o mesmo tooltip e o mesmo texto.
            ThemeResources.Install(Application.Current.Resources, AppTheme.Light);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Assert.Same(icon, InfoIcons(page).Single(item => RowOf(item).Id == TooltipMemory));
            Assert.Equal(portuguese, await Open(icon));

            // Idioma novo: o texto acompanha, sem ficar preso ao valor anterior.
            LocalizationService.Current.Apply("en-US");
            await vm.LoadCommand.ExecuteAsync(null);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var english = await Open(InfoIcons(page).Single(item => RowOf(item).Id == TooltipMemory));
            Assert.Contains("reference", english);
            Assert.DoesNotContain("referência", english);
        }
        finally
        {
            LocalizationService.Current.Apply("pt-BR");
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            window.Close();
        }
    });

    [Fact]
    public void Score_formulas_and_references_are_unchanged()
    {
        Assert.Equal("WCS-1", BenchmarkScoring.Methodology);
        Assert.True(BenchmarkScoring.CpuReferencesProvisional);
        Assert.Equal((0.35, 0.65), BenchmarkScoring.CpuWeights);
        Assert.Equal((24d, 52d, 31d, 78d), BenchmarkScoring.MemoryRef);
        Assert.Equal((143d, 383d), BenchmarkScoring.GpuRef);
        Assert.Equal(6000d, BenchmarkScoring.DiskRef["seq_q8_read"]);
        Assert.Equal(5000d, BenchmarkScoring.DiskRef["seq_q8_write"]);
        Assert.Equal(300d, BenchmarkScoring.DiskRef["rnd_q32_read"]);
        Assert.Equal(42d, BenchmarkScoring.DiskRef["rnd_q1_read"]);
        Assert.Equal(75d, BenchmarkScoring.DiskRef["rnd_q1_write"]);
        Assert.Equal(0.30, BenchmarkScoring.OverallWeights["cpu"]);
        Assert.Equal(0.30, BenchmarkScoring.OverallWeights["gpu"]);
        Assert.Equal(0.25, BenchmarkScoring.OverallWeights["disk"]);
        Assert.Equal(0.15, BenchmarkScoring.OverallWeights["memory"]);
    }
}
