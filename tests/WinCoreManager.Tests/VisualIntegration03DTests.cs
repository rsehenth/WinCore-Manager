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

/// <summary>1.1.1, Etapa 03D: faixas térmicas, contraste AA, acessibilidade, suspensão durante GPU e não vazamento de Motion.</summary>
public sealed partial class StartupPresentationTests
{
    private sealed class MotionWindow : Window
    {
    }

    /// <summary>Janela mostrada com o ambiente de animação sob controle do teste.</summary>
    private sealed class MotionScope : IDisposable
    {
        private readonly Func<bool> _system = Motion.SystemAllows;
        private readonly Func<Window, bool> _active = Motion.IsWindowActive;
        public MotionWindow Window { get; }

        public MotionScope(FrameworkElement content, bool systemAllows = true, AppTheme theme = AppTheme.Dark, bool highContrast = false)
        {
            ThemeResources.Install(Application.Current.Resources, theme, highContrast);
            Motion.SystemAllows = () => systemAllows;
            Motion.IsWindowActive = _ => true;
            Window = new MotionWindow { Width = 700, Height = 500, ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Content = content };
            Window.Show();
            Window.UpdateLayout();
        }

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
    [InlineData(39.99, ThermalBand.Cold)]
    [InlineData(40, ThermalBand.Normal)]
    [InlineData(70, ThermalBand.Normal)]
    [InlineData(70.01, ThermalBand.Warm)]
    [InlineData(84, ThermalBand.Warm)]
    [InlineData(84.01, ThermalBand.Hot)]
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

    // ---- temas e acessibilidade ----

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

    // ---- isolamento de GPU e retenção de memória ----

    private static TechGauge Gauge() => new() { Width = 136, Height = 136, Value = 10 };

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

    // WPF keeps asking for frames while a clock is merely paused, even with the window minimized.
    [Fact]
    public Task Visual03D_paused_motion_holds_its_frame_without_an_active_clock() => WpfTestThread.Run(async () =>
    {
        var spin = new RotateTransform(7);
        var loop = new MotionLoop();
        void Run() => loop.Run(() => [(spin, RotateTransform.AngleProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0, 3600, TimeSpan.FromSeconds(100)))]);
        using var scope = new MotionScope(new Border { Width = 20, Height = 20, RenderTransform = spin });
        Run();
        await WaitUntilAsync(() => spin.Angle > 8);
        loop.Pause();
        var held = spin.Angle;
        await WaitUntilAsync(() => !loop.Ticking);
        Assert.False(loop.Ticking);
        Assert.Equal(held, spin.Angle);
        await Task.Delay(300);
        Run();
        Assert.InRange(spin.Angle, held - .5, held + 5); // resumes from the held frame instead of restarting or jumping
        await WaitUntilAsync(() => spin.Angle > held + 1);
        Assert.True(spin.Angle > held + 1);
        loop.Pause();
        loop.Stop();
        Assert.Equal(7, spin.Angle);
        Assert.False(loop.Ticking);
    });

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
            for (var i = 0; i < 6; i++)
            {
                await Visit(vm.Updates);
                await Visit(vm.WindowsSettings);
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
            for (var i = 0; i < 4; i++)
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
        public bool IgnoreCancellation;
        public Func<Task<ProcessRunResult>> Upgrade = () => Task.FromResult(new ProcessRunResult { ExitCode = 0 });
        public TaskCompletionSource? ScanGate;
        public string? ExecutablePath => null;
        public WinGetAvailability? LastDetection => new() { IsInstalled = Available };
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) => Task.FromResult(LastDetection!);
        public async Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default)
        {
            if (ScanGate is { } gate)
            {
                if (IgnoreCancellation) await gate.Task;
                else await gate.Task.WaitAsync(cancellationToken);
            }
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
        winget.IgnoreCancellation = true;
        winget.ScanGate = new();
        scan = vm.RefreshCommand.ExecuteAsync(null);
        vm.CancelUpdateCommand.Execute(null);
        Assert.Equal(UpdatesIconActivity.Checking, vm.IconActivity);
        winget.ScanGate.SetResult();
        await scan;
        Assert.Equal(UpdatesIconActivity.Stopped, vm.IconActivity);
    });

    [Fact]
    public Task Visual03D_sidebar_updates_icon_tracks_shared_activity_while_away_and_motion_suspension() => WpfTestThread.Run(async () =>
    {
        var system = Motion.SystemAllows;
        var active = Motion.IsWindowActive;
        Motion.SystemAllows = () => true;
        Motion.IsWindowActive = _ => true;
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        var winget = new IconWinGet { IgnoreCancellation = true };
        var vm = new ScreenFixture().CreateMain(winget);
        await vm.Updates.LoadCommand.ExecuteAsync(null);
        var window = SidebarWindow(vm);
        try
        {
            var panel = Assert.IsType<Border>(window.FindName("SidebarPanel"));
            var updates = vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Updates));
            var dashboard = vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Dashboard));
            await WaitUntilAsync(() =>
            {
                window.UpdateLayout();
                return Descendants<RadioButton>(panel).Any(button => ReferenceEquals(button.DataContext, updates));
            });
            var button = Descendants<RadioButton>(panel).Single(candidate => ReferenceEquals(candidate.DataContext, updates));
            var spinner = Assert.Single(Descendants<UpdatesSpinner>(button));
            Assert.Equal(24, spinner.ActualWidth);
            Assert.Equal(24, spinner.ActualHeight);
            Assert.Equal(UpdatesIconActivity.Completed, spinner.Activity);
            Assert.Equal(MotionLoopState.Stopped, spinner.LoopState);
            Assert.False(spinner.ActivityMarkerVisible);

            updates.IsSelected = true;
            await WaitUntilAsync(() => ReferenceEquals(vm.CurrentViewModel, vm.Updates));
            Assert.Equal(MotionLoopState.Stopped, spinner.LoopState);

            winget.ScanGate = new();
            var scan = vm.Updates.RefreshCommand.ExecuteAsync(null);
            await WaitUntilAsync(() => spinner.Activity == UpdatesIconActivity.Checking);
            Assert.Equal(MotionLoopState.Running, spinner.LoopState);
            Assert.False(spinner.ActivityMarkerVisible);
            Assert.Equal(LocalizationService.Current["UpdateOperation.Progress.QueryingSources"], button.ToolTip);
            Assert.Equal(LocalizationService.Current["UpdateOperation.Progress.QueryingSources"],
                System.Windows.Automation.AutomationProperties.GetHelpText(button));

            dashboard.IsSelected = true;
            await WaitUntilAsync(() => ReferenceEquals(vm.CurrentViewModel, vm.Dashboard));
            Assert.Equal(UpdatesIconActivity.Checking, spinner.Activity);
            Assert.Equal(MotionLoopState.Running, spinner.LoopState);
            Assert.DoesNotContain(Descendants<UpdatesPage>(window), page => page.IsVisible);

            vm.IsSidebarCollapsed = true;
            await SettleSidebarAsync(window, MainWindow.CollapsedSidebarWidth);
            Assert.Equal(24, spinner.ActualWidth);
            Assert.Equal(24, spinner.ActualHeight);
            Assert.Equal(LocalizationService.Current["UpdateOperation.Progress.QueryingSources"], button.ToolTip);

            var surface = (FrameworkElement)window.Content;
            Motion.SetSuspended(surface, true);
            await WaitUntilAsync(() => spinner.LoopState == MotionLoopState.Paused);
            Assert.Equal(MotionLoopState.Paused, spinner.LoopState);
            Assert.True(spinner.ActivityMarkerVisible);
            Motion.SetSuspended(surface, false);
            await WaitUntilAsync(() => spinner.LoopState == MotionLoopState.Running);
            Assert.Equal(MotionLoopState.Running, spinner.LoopState);
            Assert.False(spinner.ActivityMarkerVisible);

            vm.Updates.CancelUpdateCommand.Execute(null);
            Assert.Equal(UpdatesIconActivity.Checking, spinner.Activity);
            Assert.Equal(MotionLoopState.Running, spinner.LoopState);
            winget.ScanGate.SetResult();
            await scan.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => spinner.Activity == UpdatesIconActivity.Stopped);
            Assert.Equal(MotionLoopState.Stopped, spinner.LoopState);
            Assert.False(spinner.ActivityMarkerVisible);
            Assert.Equal(button.Content, button.ToolTip);

            var run = new TaskCompletionSource<ProcessRunResult>();
            winget.Upgrade = () => run.Task;
            vm.Updates.AllSelected = true;
            var batch = vm.Updates.UpdateSelectedCommand.ExecuteAsync(null);
            await WaitUntilAsync(() => spinner.Activity == UpdatesIconActivity.Working);
            Assert.Equal(UpdatesIconActivity.Working, spinner.Activity);
            Assert.Equal(MotionLoopState.Running, spinner.LoopState);
            Assert.Equal(LocalizationService.Current["Message.Updating"], button.ToolTip);
            Assert.Same(vm.Dashboard, vm.CurrentViewModel);
            run.SetResult(new ProcessRunResult { ExitCode = 0 });
            await batch.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => spinner.Activity == UpdatesIconActivity.Completed);
            Assert.Equal(MotionLoopState.Stopped, spinner.LoopState);
            Assert.False(spinner.ActivityMarkerVisible);
            Assert.Equal(button.Content, button.ToolTip);

            ThemeResources.Install(Application.Current.Resources, AppTheme.FullWhite);
            winget.ScanGate = new();
            scan = vm.Updates.RefreshCommand.ExecuteAsync(null);
            await WaitUntilAsync(() => spinner.Activity == UpdatesIconActivity.Checking);
            Assert.Equal(MotionLoopState.Stopped, spinner.LoopState);
            Assert.True(spinner.ActivityMarkerVisible);
            Assert.Equal(LocalizationService.Current["UpdateOperation.Progress.QueryingSources"], button.ToolTip);
            winget.ScanGate.SetResult();
            await scan.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => spinner.Activity == UpdatesIconActivity.Completed);
            Assert.Equal(MotionLoopState.Stopped, spinner.LoopState);
            Assert.False(spinner.ActivityMarkerVisible);
        }
        finally
        {
            window.Close();
            Motion.SystemAllows = system;
            Motion.IsWindowActive = active;
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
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
}
