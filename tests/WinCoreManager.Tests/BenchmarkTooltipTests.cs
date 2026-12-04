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

/// <summary>
/// Ícones de informação do Benchmark: alvo de mouse, foco de teclado, tooltip e o mesmo texto em PT-BR e EN-US.
/// Nada aqui executa um benchmark: o histórico é uma fixture gravada na pasta temporária do teste.
/// </summary>
[Collection(DriverLocalizationCollection.Name)]
public sealed class BenchmarkTooltipTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wincore-bench-tip", Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private const string Cpu = "cpu", Gpu = "gpu", Memory = "memory", Disk = "disk";
    private static readonly string[] Components = [Cpu, Gpu, Memory, Disk];

    private static readonly HardwareFingerprint Hardware =
        new("CPU fixture", 6, 12, false, 16UL << 30, "GPU fixture", "Windows fixture") { RamConfiguration = "DDR5 fixture" };

    private static readonly BenchmarkStorageProfile Storage = new("Fixture SSD 1TB", "NVMe", "volume-fixture", "target-fixture");

    private static readonly DiskTarget Drive = new("C:", "Fixture", "NTFS", 1L << 40, 500L << 30, true) { Inventory = Storage };

    /// <summary>Um benchmark completo fictício: é o caso em que os quatro ícones aparecem.</summary>
    private BenchmarkViewModel Create()
    {
        var history = new BenchmarkHistory(Path.Combine(_dir, "benchmarks.json"));
        history.Save(new BenchmarkRun
        {
            Hardware = Hardware, Outcome = BenchmarkOutcome.Completed, Kind = BenchmarkKind.Full, Score = 1724,
            At = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
            Cpu = new CpuResult(new Dictionary<string, double>(), new Dictionary<string, double>(), 1200, 1200, 1200, 12, 6, false, 1, true, null, [], 1),
            Gpu = new GpuResult(143, 383, 1200, Hardware.Gpu, GpuBenchmark.Resolution, false, null, 1),
            Memory = new MemoryResult(24, 52, 31, 78, 1024, 12, 1200, 1),
            Disk = new DiskResult("C:", 1024, new Dictionary<string, DiskTestResult>(), 1200, 1, 0) { TargetFingerprint = Storage.Fingerprint },
            Missing = [],
        });
        return new BenchmarkViewModel(history)
        {
            ReadHardwareSnapshot = () => new(Hardware, [], Hardware.Gpu, new(16UL << 30, "DDR5", 5600, "DDR5 fixture")),
            ReadDriveSnapshot = () => [Drive],
        };
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Visuals<T>(child)) yield return nested;
        }
    }

    private static Cursor? CursorOver(UIElement element)
    {
        var args = (QueryCursorEventArgs)Activator.CreateInstance(typeof(QueryCursorEventArgs),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
            null, [Mouse.PrimaryDevice, 0], null)!;
        args.RoutedEvent = Mouse.QueryCursorEvent;
        element.RaiseEvent(args);
        return args.Cursor;
    }

    private static List<Button> InfoIcons(FrameworkElement page) =>
        Visuals<Button>(page).Where(button => button.Name == "ReferenceInfo" && button.IsVisible).ToList();

    private static BenchmarkComponentRow RowOf(Button icon) => (BenchmarkComponentRow)icon.DataContext;

    private static async Task<Window> Render(BenchmarkViewModel vm, FrameworkElement page, int width, int height)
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
    [InlineData("pt-BR", AppTheme.Dark, 1280, 820)]
    [InlineData("pt-BR", AppTheme.Light, 860, 520)]
    [InlineData("en-US", AppTheme.Dark, 860, 520)]
    [InlineData("en-US", AppTheme.Light, 1280, 820)]
    public Task Four_info_icons_are_reachable_by_mouse_and_keyboard(string culture, AppTheme theme, int width, int height) =>
        WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply(culture);
            ThemeResources.Install(Application.Current.Resources, theme);
            var vm = Create();
            var page = new BenchmarkPage { DataContext = vm };
            var window = await Render(vm, page, width, height);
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

    [Theory]
    [InlineData("pt-BR", "1.000")]
    [InlineData("en-US", "1,000")]
    public Task Each_tooltip_explains_component_reference_percentage_and_limits(string culture, string reference) =>
        WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply(culture);
            var vm = Create();
            var page = new BenchmarkPage { DataContext = vm };
            var window = await Render(vm, page, 1280, 820);
            try
            {
                foreach (var icon in InfoIcons(page))
                {
                    var row = RowOf(icon);
                    var tip = row.ReferenceTip;
                    Assert.StartsWith(row.Name, tip);                                                   // qual componente
                    Assert.Contains(reference, tip);                                                     // o que são os 1.000 pontos
                    Assert.Contains(BenchmarkViewModel.L("Benchmark.Tip.ReferenceMeaning"), tip);
                    Assert.Contains(BenchmarkViewModel.L("Benchmark.Tip.Score", row.Score), tip);         // percentual e escala
                    Assert.Contains(BenchmarkViewModel.L("Benchmark.Tip.Limit." + row.Id), tip);          // limitação
                    Assert.Contains("120%", tip);                                                        // acima da referência
                    Assert.DoesNotContain("calibrad", tip);                                              // nada de calibração inventada
                }
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public Task Exactly_one_thousand_is_equivalent_to_the_reference(string culture) => WpfTestThread.Run(() =>
    {
        LocalizationService.Current.Apply(culture);
        Assert.Contains(BenchmarkViewModel.L("Benchmark.Tip.Equal", BenchmarkViewModel.N(100)),
            BenchmarkViewModel.ReferenceTip(Memory, 1000, null));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Opening_another_tip_and_changing_language_close_the_current_tip() => WpfTestThread.Run(async () =>
    {
        var vm = Create();
        var page = new BenchmarkPage { DataContext = vm };
        var window = await Render(vm, page, 1280, 820);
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
    public Task Below_the_reference_does_not_claim_proportional_speed() => WpfTestThread.Run(() =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var below = BenchmarkViewModel.ReferenceTip(Memory, 800, null);
        Assert.Contains("80%", below);
        Assert.Contains(BenchmarkViewModel.L("Benchmark.Tip.Below", BenchmarkViewModel.N(80)), below);
        Assert.DoesNotContain("vezes", below);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Provisional_cpu_tooltip_says_the_reference_is_provisional() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var vm = Create();
        var page = new BenchmarkPage { DataContext = vm };
        var window = await Render(vm, page, 1280, 820);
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
        var vm = Create();
        var page = new BenchmarkPage { DataContext = vm };
        var window = await Render(vm, page, 1280, 820);
        try
        {
            var icon = InfoIcons(page).Single(item => RowOf(item).Id == Memory);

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
            Assert.Same(icon, InfoIcons(page).Single(item => RowOf(item).Id == Memory));
            Assert.Equal(portuguese, await Open(icon));

            // Idioma novo: o texto acompanha, sem ficar preso ao valor anterior.
            LocalizationService.Current.Apply("en-US");
            await vm.LoadCommand.ExecuteAsync(null);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var english = await Open(InfoIcons(page).Single(item => RowOf(item).Id == Memory));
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
    public Task Overview_has_no_provisional_band_and_keeps_the_explanation_in_the_guide() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var vm = Create();
        var page = new BenchmarkPage { DataContext = vm };
        var window = await Render(vm, page, 1280, 820);
        try
        {
            var note = LocalizationService.Current["Benchmark.Provisional.Note"];
            Assert.Contains("calibração", note);
            // A faixa amarela da visão geral não existe mais...
            Assert.DoesNotContain(Visuals<TextBlock>(page), text => text.IsVisible && text.Text == note);
            // ...mas a condição continua calculada (o Painel usa o mesmo texto) e a explicação continua na janela.
            Assert.Equal(note, vm.ProvisionalNote);
            var guide = new BenchmarkGuideDialog(null, new NoLinks()) { Opacity = 0, ShowActivated = false };
            try
            {
                guide.Show();
                Assert.Contains(Visuals<TextBlock>((FrameworkElement)guide.Content),
                    text => text.Text == LocalizationService.Current["Benchmark.Guide.Provisional.Title"]);
                Assert.Contains(Visuals<TextBlock>((FrameworkElement)guide.Content),
                    text => text.Text == LocalizationService.Current["Benchmark.Guide.Provisional.Body"]);
            }
            finally { guide.Close(); }
        }
        finally { window.Close(); }
    });

    /// <summary>A janela de metodologia só é aberta: nenhum link precisa funcionar neste teste.</summary>
    private sealed class NoLinks : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }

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
