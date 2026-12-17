using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>1.1.1, Etapa 03D: gauges, cores térmicas e animações decorativas com suspensão.</summary>
public sealed partial class StartupPresentationTests
{
    private sealed class MotionWindow : Window
    {
        public void RaiseDeactivated() => OnDeactivated(EventArgs.Empty);
        public void RaiseActivated() => OnActivated(EventArgs.Empty);
    }

    /// <summary>Janela mostrada com o ambiente de animação sob controle do teste.</summary>
    private sealed class MotionScope : IDisposable
    {
        private readonly Func<bool> _system = Motion.SystemAllows;
        private readonly Func<Window, bool> _active = Motion.IsWindowActive;
        public bool Active = true;
        public MotionWindow Window { get; }

        public MotionScope(FrameworkElement content, bool systemAllows = true, AppTheme theme = AppTheme.Dark, bool highContrast = false)
        {
            ThemeResources.Install(Application.Current.Resources, theme, highContrast);
            Motion.SystemAllows = () => systemAllows;
            Motion.IsWindowActive = _ => Active;
            Window = new MotionWindow { Width = 700, Height = 500, ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Content = content };
            Window.Show();
            Window.UpdateLayout();
        }

        public void Deactivate() { Active = false; Window.RaiseDeactivated(); }
        public void Activate() { Active = true; Window.RaiseActivated(); }

        public async Task SettleAsync()
        {
            Window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        public void Dispose()
        {
            Window.Close();
            Motion.SystemAllows = _system;
            Motion.IsWindowActive = _active;
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
    }

    // ---- faixas térmicas ----

    [Theory]
    [InlineData(-5, ThermalBand.Cold)]
    [InlineData(39, ThermalBand.Cold)]
    [InlineData(39.4, ThermalBand.Cold)]
    [InlineData(39.5, ThermalBand.Cold)]
    [InlineData(39.99, ThermalBand.Cold)]
    [InlineData(40, ThermalBand.Normal)]
    [InlineData(70, ThermalBand.Normal)]
    [InlineData(70.01, ThermalBand.Warm)]
    [InlineData(70.4, ThermalBand.Warm)]
    [InlineData(70.5, ThermalBand.Warm)]
    [InlineData(71, ThermalBand.Warm)]
    [InlineData(84, ThermalBand.Warm)]
    [InlineData(84.01, ThermalBand.Hot)]
    [InlineData(84.4, ThermalBand.Hot)]
    [InlineData(84.5, ThermalBand.Hot)]
    [InlineData(85, ThermalBand.Hot)]
    [InlineData(110, ThermalBand.Hot)]
    public void Visual03D_thermal_band_uses_the_unrounded_reading(double celsius, ThermalBand expected) =>
        Assert.Equal(expected, ThermalDisplay.From(Temp(celsius)).Band);

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Visual03D_nonfinite_temperature_has_no_band_even_if_marked_available(double celsius)
    {
        var invalid = Temp(40) with { Value = celsius };
        var display = ThermalDisplay.From(invalid);
        Assert.Equal("— °C", display.Text);
        Assert.Null(display.Band);
    }

    [Theory]
    [InlineData(39.9)]
    [InlineData(70.1)]
    [InlineData(84.1)]
    public void Visual03D_displays_the_fraction_if_rounding_would_change_its_band(double celsius)
    {
        var display = ThermalDisplay.From(Temp(celsius));
        Assert.Equal(string.Create(LocalizationService.Current.Culture, $"{celsius} °C"), display.Text);
    }

    private static HardwareReading Temp(double? celsius, ReadingState absent = ReadingState.NoReading) =>
        HardwareReading.Create("cpu/temperature/test", "CPU", celsius, "test", DateTimeOffset.Now, "°C", absent);

    [Fact]
    public Task Visual03D_thermal_display_keeps_the_real_value_and_never_invents_one() => WpfTestThread.Run(() =>
    {
        var culture = LocalizationService.Current.Culture;
        var real = ThermalDisplay.From(Temp(58.2));
        Assert.Equal("58 °C", real.Text);
        Assert.Equal("Temperatura normal", PresentationText.Translate(real.Detail, culture));

        var restricted = ThermalDisplay.From(Temp(null, ReadingState.Restricted));
        Assert.Equal("— °C", restricted.Text);
        Assert.Null(restricted.Band);
        Assert.Contains("Acesso restrito", PresentationText.Translate(restricted.Detail, culture));

        var absent = ThermalDisplay.From(null);
        Assert.Equal("— °C", absent.Text);
        Assert.Null(absent.Band);
        Assert.Equal("Temperatura indisponível", PresentationText.Translate(absent.Detail, culture));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("pt-BR", "baixa", "normal", "elevada", "alta")]
    [InlineData("en-US", "low", "normal", "elevated", "high")]
    [InlineData("es-ES", "baja", "normal", "elevada", "alta")]
    public Task Visual03D_band_is_named_in_words_in_every_language(string language, string cold, string normal, string warm, string hot) => WpfTestThread.Run(() =>
    {
        LocalizationService.Current.Apply(language);
        var culture = LocalizationService.Current.Culture;
        foreach (var (celsius, word) in new[] { (30d, cold), (55d, normal), (78d, warm), (92d, hot) })
            Assert.Contains(word, PresentationText.Translate(ThermalDisplay.From(Temp(celsius)).Detail, culture), StringComparison.OrdinalIgnoreCase);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Visual03D_gauge_accessible_name_carries_temperature_and_band() => WpfTestThread.Run(() =>
    {
        var thermal = ThermalDisplay.From(Temp(91));
        var gauge = new DashboardGauge("GPU", "Icon.Gpu", 96, "96%", thermal.Detail, thermal.Text, thermal.Band);
        Assert.Equal("GPU: 96%, 91 °C, Temperatura alta", gauge.ToString());
        Assert.Equal("RAM: 42%", new DashboardGauge("RAM", "Icon.Ram", 42, "42%", "").ToString());
        return Task.CompletedTask;
    });

    // ---- temas ----

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public Task Visual03D_thermal_text_colors_have_AA_contrast(AppTheme theme) => WpfTestThread.Run(() =>
    {
        var resources = new ResourceDictionary();
        ThemeResources.Install(resources, theme);
        var background = ((SolidColorBrush)resources["InsetBgBrush"]).Color;
        foreach (var band in Enum.GetValues<ThermalBand>())
        {
            var color = ((SolidColorBrush)resources[$"Thermal{band}TextBrush"]).Color;
            var ratio = Contrast(color, background);
            Assert.True(ratio >= 4.5, $"{theme}/{band}: {ratio:0.00}:1");
        }
        return Task.CompletedTask;

        static double Contrast(Color a, Color b)
        {
            static double Channel(byte value) { var c = value / 255d; return c <= .03928 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
            static double Luminance(Color c) => .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
            var (x, y) = (Luminance(a), Luminance(b));
            return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
        }
    });

    [Fact]
    public Task Visual03D_high_contrast_uses_system_text_color_and_disables_rich_visuals() => WpfTestThread.Run(() =>
    {
        var resources = new ResourceDictionary();
        ThemeResources.Install(resources, AppTheme.Dark, highContrast: true);
        Assert.False((bool)resources["RichVisuals"]);
        foreach (var band in Enum.GetValues<ThermalBand>())
            Assert.Equal(SystemColors.WindowTextColor, ((SolidColorBrush)resources[$"Thermal{band}TextBrush"]).Color);
        ThemeResources.Install(resources, AppTheme.Light);
        Assert.True((bool)resources["RichVisuals"]);
        return Task.CompletedTask;
    });

    // ---- Painel ----

    private sealed class GaugePageModel : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public int PerformancePage => 0;
        public System.Collections.ObjectModel.ObservableCollection<DashboardGauge> Gauges { get; } = [];
    }

    private static DashboardGauge ThermalGauge(string label, string icon, double percent, double celsius)
    {
        var thermal = ThermalDisplay.From(Temp(celsius));
        return new(label, icon, percent, $"{percent:0}%", thermal.Detail, thermal.Text, thermal.Band);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public Task Visual03D_temperature_colors_only_the_temperature_text(AppTheme theme) => WpfTestThread.Run(async () =>
    {
        var model = new GaugePageModel();
        model.Gauges.Add(ThermalGauge("CPU", "Icon.Cpu", 40, 39));
        model.Gauges.Add(new("RAM", "Icon.Ram", 42, "42%", ""));
        model.Gauges.Add(ThermalGauge("GPU", "Icon.Gpu", 40, 39));
        model.Gauges.Add(new("C:", "Icon.Disk", 38, "38%", ""));
        var page = new DashboardPage { DataContext = model };
        using var scope = new MotionScope(page, systemAllows: false, theme: theme);
        await scope.SettleAsync();

        var gauges = Descendants<TechGauge>(page).Where(g => g.DataContext is DashboardGauge).ToArray();
        Assert.Equal(4, gauges.Length);
        Color Of(string key) => ((SolidColorBrush)page.FindResource(key)).Color;
        string[] fixedKeys = ["GaugeCpuBrush", "GaugeRamBrush", "GaugeGpuBrush", "GaugeDiskBrush"];
        for (var i = 0; i < 4; i++) Assert.Equal(Of(fixedKeys[i]), ((SolidColorBrush)gauges[i].Stroke!).Color);
        Assert.Equal(Visibility.Collapsed, gauges[1].CapsuleElement.Visibility);
        Assert.Equal(Visibility.Collapsed, gauges[3].CapsuleElement.Visibility);

        foreach (var (celsius, band) in new[] { (39d, "Cold"), (40, "Normal"), (70, "Normal"), (71, "Warm"), (84, "Warm"), (85, "Hot") })
        {
            model.Gauges[0] = ThermalGauge("CPU", "Icon.Cpu", 40, celsius);
            await scope.SettleAsync();
            var cpu = Descendants<TechGauge>(page).First(g => g.DataContext is DashboardGauge { Label: "CPU" });
            Assert.Equal($"{celsius} °C", cpu.CapsuleText);
            Assert.Equal(Of($"Thermal{band}TextBrush"), ((SolidColorBrush)cpu.CapsuleForeground!).Color);
            Assert.Equal(Of("GaugeCpuBrush"), ((SolidColorBrush)cpu.Stroke!).Color);
        }
    });

    [Fact]
    public Task Visual03D_a_new_reading_reuses_the_same_gauge_so_it_can_interpolate() => WpfTestThread.Run(async () =>
    {
        var model = new GaugePageModel();
        model.Gauges.Add(ThermalGauge("CPU", "Icon.Cpu", 10, 45));
        var page = new DashboardPage { DataContext = model };
        using var scope = new MotionScope(page);
        await scope.SettleAsync();
        var before = Descendants<TechGauge>(page).Single(g => g.DataContext is DashboardGauge);
        model.Gauges[0] = ThermalGauge("CPU", "Icon.Cpu", 90, 75);
        await scope.SettleAsync();
        var after = Descendants<TechGauge>(page).Single(g => g.DataContext is DashboardGauge);
        Assert.Same(before, after);
        Assert.True(after.IsAnimating);
    });

    // ---- regra de movimento ----

    private static TechGauge Gauge() => new() { Width = 136, Height = 136, Value = 10 };

    [Fact]
    public Task Visual03D_gauge_animates_only_while_motion_is_allowed() => WpfTestThread.Run(async () =>
    {
        var gauge = Gauge();
        using var scope = new MotionScope(gauge);
        await scope.SettleAsync();
        Assert.False(gauge.IsAnimating);
        Assert.Equal(.10, gauge.ShownFraction, 3);

        gauge.Value = 80;
        Assert.True(gauge.IsAnimating);

        scope.Deactivate();
        Assert.False(gauge.IsAnimating);
        Assert.Equal(.80, gauge.ShownFraction, 3);

        gauge.Value = 30; // chega enquanto a janela está inativa
        Assert.False(gauge.IsAnimating);
        scope.Activate();
        Assert.False(gauge.IsAnimating); // nada acumulado para reproduzir
        Assert.Equal(.30, gauge.ShownFraction, 3);
    });

    [Fact]
    public Task Visual03D_retargeted_gauge_releases_its_clock_at_the_end() => WpfTestThread.Run(async () =>
    {
        var gauge = Gauge();
        using var scope = new MotionScope(gauge);
        await scope.SettleAsync();
        gauge.Value = 80;
        await Task.Delay(180);
        gauge.Value = 55;
        Assert.True(gauge.IsAnimating);
        await Task.Delay(950);
        Assert.False(gauge.IsAnimating);
        Assert.False(gauge.HasAnimatedProperties);
        Assert.Equal(.55, gauge.ShownFraction, 3);
    });

    [Fact]
    public Task Visual03D_gauge_snaps_while_a_benchmark_runs() => WpfTestThread.Run(async () =>
    {
        var gauge = Gauge();
        using var scope = new MotionScope(gauge);
        await scope.SettleAsync();
        Motion.SetSuspended(scope.Window, true);
        gauge.Value = 90;
        Assert.False(gauge.IsAnimating);
        Assert.Equal(.90, gauge.ShownFraction, 3);
        Motion.SetSuspended(scope.Window, false);
        gauge.Value = 20;
        Assert.True(gauge.IsAnimating);
    });

    [Fact]
    public Task Visual03D_main_window_suspends_decorations_for_the_entire_gpu_measurement() => WpfTestThread.Run(async () =>
    {
        var system = Motion.SystemAllows;
        var active = Motion.IsWindowActive;
        var screens = new ScreenFixture();
        var gpu = new BenchmarkPresentationTests.ControlledGpu();
        var benchmark = new BenchmarkViewModel(new BenchmarkHistory(Path.Combine(screens.Settings.DataDirectory, "benchmarks.json")),
            adapters: () => []) { GpuHost = gpu };
        var viewModel = screens.CreateMain(benchmark: benchmark);
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        Motion.SystemAllows = () => true;
        Motion.IsWindowActive = _ => true;
        var window = SidebarWindow(viewModel);
        try
        {
            viewModel.NavItems.Single(item => ReferenceEquals(item.ViewModel, viewModel.Dashboard)).IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var banner = Assert.Single(Descendants<BannerFx>(window));
            Assert.Equal(MotionLoopState.Running, banner.LoopState);

            var run = benchmark.Run(BenchmarkKind.Gpu);
            try
            {
                await gpu.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(benchmark.GpuStageVisible);
                Assert.True(Motion.GetSuspended(banner));
                Assert.Equal(MotionLoopState.Paused, banner.LoopState);
            }
            finally
            {
                gpu.Result.TrySetResult(new GpuMeasurement(143, 383, "Fixture GPU", 1));
                await run.WaitAsync(TimeSpan.FromSeconds(5));
            }
            Assert.False(benchmark.GpuStageVisible);
            Assert.False(Motion.GetSuspended(banner));
            Assert.Equal(MotionLoopState.Running, banner.LoopState);
        }
        finally
        {
            window.Close();
            Motion.SystemAllows = system;
            Motion.IsWindowActive = active;
        }
    });

    [Fact]
    public Task Visual03D_gauge_snaps_when_hidden_minimized_or_animations_are_off() => WpfTestThread.Run(async () =>
    {
        var gauge = Gauge();
        using (var scope = new MotionScope(gauge))
        {
            await scope.SettleAsync();
            gauge.Visibility = Visibility.Hidden;
            gauge.Value = 50;
            Assert.False(gauge.IsAnimating);
            gauge.Visibility = Visibility.Visible;
            await scope.SettleAsync();
            Assert.Equal(.50, gauge.ShownFraction, 3);

            scope.Window.WindowState = WindowState.Minimized;
            await scope.SettleAsync();
            gauge.Value = 60;
            Assert.False(gauge.IsAnimating);
            scope.Window.WindowState = WindowState.Normal;
            scope.Window.Content = null;
            await scope.SettleAsync();
        }

        var off = Gauge();
        using var disabled = new MotionScope(off, systemAllows: false);
        await disabled.SettleAsync();
        off.Value = 70;
        Assert.False(off.IsAnimating);
    });

    [Fact]
    public Task Visual03D_gauge_without_reading_stays_neutral() => WpfTestThread.Run(async () =>
    {
        var gauge = Gauge();
        using var scope = new MotionScope(gauge);
        await scope.SettleAsync();
        gauge.Value = double.NaN;
        Assert.False(gauge.IsAnimating);
        Assert.Equal(0, gauge.ShownFraction);
    });

    // ---- efeitos em loop ----

    public static TheoryData<string> LoopingEffects => new() { "banner", "logo", "spinner", "status-glyph" };

    private static (FrameworkElement Element, Func<MotionLoopState> State) Effect(string kind)
    {
        switch (kind)
        {
            case "banner": { var e = new BannerFx { Height = 104 }; return (e, () => e.LoopState); }
            case "logo": { var e = new AnimatedLogo { Width = 108, Height = 108 }; return (e, () => e.LoopState); }
            case "status-glyph": { var e = new UpdateStatusGlyph { IsRunning = true }; return (e, () => e.LoopState); }
            default: { var e = new UpdatesSpinner { Width = 48, Height = 48, Activity = UpdatesIconActivity.Working }; return (e, () => e.LoopState); }
        }
    }

    [Theory]
    [MemberData(nameof(LoopingEffects))]
    public Task Visual03D_loops_pause_resume_and_leave_no_clock_behind(string kind) => WpfTestThread.Run(async () =>
    {
        var (element, state) = Effect(kind);
        var host = new Grid();
        host.Children.Add(element);
        using var scope = new MotionScope(host);
        await scope.SettleAsync();
        Assert.Equal(MotionLoopState.Running, state());

        scope.Deactivate();
        Assert.Equal(MotionLoopState.Paused, state());
        scope.Activate();
        Assert.Equal(MotionLoopState.Running, state());

        Motion.SetSuspended(scope.Window, true);
        Assert.Equal(MotionLoopState.Paused, state());
        Motion.SetSuspended(scope.Window, false);
        Assert.Equal(MotionLoopState.Running, state());

        scope.Window.WindowState = WindowState.Minimized;
        await scope.SettleAsync();
        Assert.Equal(MotionLoopState.Paused, state());
        scope.Window.WindowState = WindowState.Normal;
        await scope.SettleAsync();
        Assert.Equal(MotionLoopState.Running, state());

        element.Visibility = Visibility.Hidden;
        Assert.Equal(MotionLoopState.Paused, state());
        element.Visibility = Visibility.Visible;
        Assert.Equal(MotionLoopState.Running, state());

        host.Children.Clear();
        await scope.SettleAsync();
        Assert.Equal(MotionLoopState.Stopped, state());
    });

    [Theory]
    [MemberData(nameof(LoopingEffects))]
    public Task Visual03D_loops_never_start_with_animations_off_or_in_high_contrast(string kind) => WpfTestThread.Run(async () =>
    {
        foreach (var (system, contrast) in new[] { (false, false), (true, true) })
        {
            var (element, state) = Effect(kind);
            using var scope = new MotionScope(element, systemAllows: system, highContrast: contrast);
            await scope.SettleAsync();
            Assert.Equal(MotionLoopState.Stopped, state());
            // A árvore visual continua percorrível sem filhos nulos.
            Assert.DoesNotContain(null, Descendants<DependencyObject>(scope.Window).ToArray());
        }
    });

    [Theory]
    [InlineData(AppTheme.FullBlack)]
    [InlineData(AppTheme.FullWhite)]
    public Task Visual03D_switching_to_a_flat_skin_stops_running_effects_and_progress_animation(AppTheme theme) =>
        WpfTestThread.Run(async () =>
        {
            var loader = new WinCoreLoader();
            var marquee = new WinCoreMarquee { IsIndeterminate = true, Height = 10 };
            var host = new StackPanel { Children = { loader, marquee } };
            var gauge = Gauge();
            host.Children.Add(gauge);
            var effects = new[] { "banner", "logo", "spinner", "status-glyph" }.Select(Effect).ToArray();
            foreach (var (element, _) in effects) host.Children.Add(element);
            using var scope = new MotionScope(host);
            await scope.SettleAsync();
            Assert.All(effects, effect => Assert.Equal(MotionLoopState.Running, effect.State()));

            ThemeResources.Install(Application.Current.Resources, theme);
            await scope.SettleAsync();
            Assert.All(effects, effect => Assert.Equal(MotionLoopState.Stopped, effect.State()));
            Assert.False(loader.IsAnimating);
            Assert.False(marquee.IsAnimating);
            gauge.Value = 80;
            Assert.False(gauge.IsAnimating);

            ThemeResources.Install(Application.Current.Resources, AppTheme.Light);
            await scope.SettleAsync();
            Assert.All(effects, effect => Assert.Equal(MotionLoopState.Running, effect.State()));
        });

    [Fact]
    public Task Visual03D_switching_to_high_contrast_stops_a_running_loop() => WpfTestThread.Run(async () =>
    {
        var banner = new BannerFx { Height = 104 };
        using var scope = new MotionScope(banner);
        await scope.SettleAsync();
        Assert.Equal(MotionLoopState.Running, banner.LoopState);
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, highContrast: true);
        await scope.SettleAsync();
        Assert.Equal(MotionLoopState.Stopped, banner.LoopState);
        // A árvore visual continua percorrível sem filhos nulos.
        Assert.DoesNotContain(null, Descendants<DependencyObject>(scope.Window).ToArray());
    });

    // Relógio rodando não basta: a camada precisa aparecer na tela.
    [Fact]
    public Task Visual03D_banner_layers_are_visible_while_running() => WpfTestThread.Run(async () =>
    {
        var banner = new BannerFx { Height = 104 };
        using var scope = new MotionScope(banner);
        await scope.SettleAsync();
        Assert.Equal(MotionLoopState.Running, banner.LoopState);
        var canvas = Assert.Single(Descendants<Canvas>(banner));
        for (DependencyObject? node = canvas; node != banner; node = VisualTreeHelper.GetParent(node))
            if (node is UIElement element) Assert.Equal(1d, element.Opacity);
    });

    [Fact]
    public Task Visual03D_idle_updates_icon_does_not_animate() => WpfTestThread.Run(async () =>
    {
        var spinner = new UpdatesSpinner { Width = 48, Height = 48 };
        using var scope = new MotionScope(spinner);
        await scope.SettleAsync();
        Assert.Equal(MotionLoopState.Stopped, spinner.LoopState);
        spinner.Activity = UpdatesIconActivity.Checking;
        Assert.Equal(MotionLoopState.Running, spinner.LoopState);
        spinner.Activity = UpdatesIconActivity.Completed;
        Assert.Equal(MotionLoopState.Stopped, spinner.LoopState);
        spinner.Activity = UpdatesIconActivity.Working;
        spinner.Activity = UpdatesIconActivity.Stopped;
        Assert.Equal(MotionLoopState.Stopped, spinner.LoopState);
    });

    // ---- navegação e retenção ----

    [Fact]
    public Task Visual03D_repeated_navigation_does_not_accumulate_motion_subscriptions() => WpfTestThread.Run(async () =>
    {
        var system = Motion.SystemAllows;
        var active = Motion.IsWindowActive;
        Motion.SystemAllows = () => true;
        Motion.IsWindowActive = _ => true;
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        var vm = new ScreenFixture().CreateMain();
        var window = SidebarWindow(vm);
        try
        {
            async Task Visit(object page)
            {
                vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
                window.UpdateLayout();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
            await Visit(vm.Updates);
            await Visit(vm.Dashboard);
            var baseline = MotionGate.AttachedCount;
            Assert.True(baseline > 0);
            for (var i = 0; i < 12; i++)
            {
                await Visit(vm.Updates);
                await Visit(vm.Tweaks);
                await Visit(vm.Dashboard);
            }
            Assert.Equal(baseline, MotionGate.AttachedCount);
        }
        finally
        {
            window.Close();
            Motion.SystemAllows = system;
            Motion.IsWindowActive = active;
        }
    });

    [Fact]
    public Task Visual03D_removed_effects_are_collectable() => WpfTestThread.Run(async () =>
    {
        var host = new Grid();
        using var scope = new MotionScope(host);
        var references = await Churn(host, scope);
        for (var i = 0; i < 4 && references.Any(r => r.IsAlive); i++)
        {
            await Dispatcher.Yield(DispatcherPriority.SystemIdle);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        }
        Assert.Equal(0, references.Count(r => r.IsAlive));

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static async Task<List<WeakReference>> Churn(Grid host, MotionScope scope)
        {
            var references = new List<WeakReference>();
            for (var i = 0; i < 8; i++)
            {
                FrameworkElement[] batch = [Gauge(), new BannerFx { Height = 104 }, new AnimatedLogo { Width = 108, Height = 108 },
                    new UpdatesSpinner { Width = 48, Height = 48, Activity = UpdatesIconActivity.Working },
                    new UpdateStatusGlyph { IsRunning = true }];
                foreach (var element in batch) { host.Children.Add(element); references.Add(new WeakReference(element)); }
                await scope.SettleAsync();
                ((TechGauge)batch[0]).Value = 80;
                host.Children.Clear();
                await scope.SettleAsync();
            }
            return references;
        }
    });

    // ---- estado real de Atualizações ----

    private sealed class IconWinGet : IWinGetService
    {
        public bool Available = true;
        public Func<Task<ProcessRunResult>> Upgrade = () => Task.FromResult(new ProcessRunResult { ExitCode = 0 });
        public TaskCompletionSource? ScanGate;
        public string? ExecutablePath => null;
        public WinGetAvailability? LastDetection => new() { IsInstalled = Available };
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) => Task.FromResult(LastDetection!);
        public async Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default)
        {
            if (ScanGate is { } gate) await gate.Task.WaitAsync(cancellationToken);
            return new() { Packages = [new WinGetPackage { Name = "Um", Id = "Test.One", InstalledVersion = "1.0", AvailableVersion = "2.0" }] };
        }
        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken) => Upgrade();
    }

    [Fact]
    public Task Visual03D_updates_icon_follows_a_scan() => WpfTestThread.Run(async () =>
    {
        var winget = new IconWinGet { ScanGate = new() };
        var vm = new UpdatesViewModel(winget, new FakeHistoryService());
        Assert.Equal(UpdatesIconActivity.Idle, vm.IconActivity);
        var scan = vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(UpdatesIconActivity.Checking, vm.IconActivity);
        winget.ScanGate.SetResult();
        await scan;
        Assert.Equal(UpdatesIconActivity.Completed, vm.IconActivity);

        winget.Available = false;
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(UpdatesIconActivity.Stopped, vm.IconActivity);

        winget.Available = true;
        winget.ScanGate = new();
        scan = vm.RefreshCommand.ExecuteAsync(null);
        vm.CancelUpdateCommand.Execute(null);
        Assert.Equal(UpdatesIconActivity.Stopped, vm.IconActivity);
        await scan;
        Assert.Equal(UpdatesIconActivity.Stopped, vm.IconActivity);
    });

    [Theory]
    [InlineData(0, UpdatesIconActivity.Completed)]
    [InlineData(unchecked((int)0x8A150006), UpdatesIconActivity.Stopped)]
    public Task Visual03D_updates_icon_follows_the_batch_outcome(int exitCode, UpdatesIconActivity expected) => WpfTestThread.Run(async () =>
    {
        var run = new TaskCompletionSource<ProcessRunResult>();
        var winget = new IconWinGet { Upgrade = () => run.Task };
        var vm = new UpdatesViewModel(winget, new FakeHistoryService());
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        var batch = vm.UpdateSelectedCommand.ExecuteAsync(null);
        for (var i = 0; i < 100 && !vm.IsUpdating; i++) await Task.Delay(10);
        Assert.Equal(UpdatesIconActivity.Working, vm.IconActivity);
        run.SetResult(new ProcessRunResult { ExitCode = exitCode });
        await batch;
        Assert.Equal(expected, vm.IconActivity);
    });

    // ---- pontuação, Splash e sidebar ----

    [Fact]
    public void Visual03D_score_summaries_say_whether_they_are_estimated()
    {
        var summary = new BenchmarkGaugeSummary(true, "1.180", .59, "", "", "", "", "");
        Assert.False(summary.Estimated);
        Assert.True((summary with { Estimated = true }).Estimated);
        Assert.Equal(1000 / BenchmarkViewModel.Scale, summary.Reference);
    }

    [Theory]
    [InlineData(AppTheme.Dark, false)]
    [InlineData(AppTheme.Light, false)]
    [InlineData(AppTheme.Dark, true)]
    public Task Visual03D_splash_shows_the_layered_logo_and_the_original_in_high_contrast(AppTheme theme, bool contrast) => WpfTestThread.Run(async () =>
    {
        var splash = new SplashWindow(theme, "t", "1.1.0", "s", contrast) { ShowActivated = false, ShowInTaskbar = false };
        try
        {
            splash.Show();
            splash.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var logo = Assert.Single(Descendants<AnimatedLogo>(splash));
            Assert.Equal(!contrast, logo.ShowsLayers);
            Assert.Equal(TimeSpan.FromSeconds(60), splash.UpdateDecisionTimeout);
        }
        finally { splash.Close(); }
    });

    [Fact]
    public Task Visual03D_sidebar_logo_has_no_frame() => WpfTestThread.Run(async () =>
    {
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        var window = SidebarWindow(new ScreenFixture().CreateMain());
        try
        {
            window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var logo = Assert.IsType<Image>(window.FindName("SidebarLogo"));
            Assert.Equal(46, logo.ActualWidth, 1);
            Assert.Equal(46, logo.ActualHeight, 1);
            Assert.IsNotType<Border>(VisualTreeHelper.GetParent(logo));
        }
        finally { window.Close(); }
    });
}
