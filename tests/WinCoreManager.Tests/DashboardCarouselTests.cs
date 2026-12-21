using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>Carrossel de desempenho do Painel, somente com hardware e histórico fictícios.</summary>
public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task Administrator_cpu_gauge_marks_usage_and_temperature_pending_separately_and_never_indefinitely() =>
        WpfTestThread.Run(() =>
        {
            var vm = new ScreenFixture().CreateMain();
            var dashboard = vm.Dashboard;
            var sensors = dashboard.Sensors!;
            DashboardGauge Cpu() => dashboard.Gauges[0];
            static SensorGroup Usage(double? value) => new("cpu/system", "CPU",
                [HardwareReading.Create("cpu/system", "Total", value, "fixture", DateTimeOffset.Now, "%")]);
            static SensorGroup Temperature(double? value, ReadingState absent = ReadingState.NoReading) => new("cpu/temperature", "CPU",
                [HardwareReading.Create("cpu/temperature", "CPU Package", value, "fixture", DateTimeOffset.Now, "°C", absent)]);

            // Standard mode keeps its behaviour.
            dashboard.Administrator = false;
            sensors.IsWarmingUp = true;
            sensors.Groups = [Usage(null)];
            Assert.False(Cpu().ValuePending || Cpu().TemperaturePending);

            dashboard.Administrator = true;
            sensors.Groups = [];
            Assert.True(Cpu().ValuePending && Cpu().TemperaturePending);
            sensors.Groups = [Usage(12), Temperature(null)];
            Assert.False(Cpu().ValuePending);
            Assert.False(double.IsNaN(Cpu().Percent));
            Assert.True(Cpu().TemperaturePending);
            Assert.Empty(Cpu().Temperature);
            // A definite failure is shown as unavailable instead of loading.
            sensors.Groups = [Usage(14), Temperature(null, ReadingState.Restricted)];
            Assert.False(Cpu().TemperaturePending);
            Assert.Equal("— °C", Cpu().Temperature);

            // The warm-up is bounded: once it ends, missing readings show as unavailable.
            var second = new ScreenFixture().CreateMain().Dashboard;
            second.Administrator = true;
            second.Sensors!.IsWarmingUp = true;
            second.Sensors.Groups = [Usage(null), Temperature(null)];
            Assert.True(second.Gauges[0].ValuePending && second.Gauges[0].TemperaturePending);
            second.Sensors.IsWarmingUp = false;
            Assert.False(second.Gauges[0].ValuePending || second.Gauges[0].TemperaturePending);
            Assert.True(double.IsNaN(second.Gauges[0].Percent));
            // RAM, GPU and disk never take the CPU loading state.
            Assert.All(second.Gauges.Skip(1), gauge => Assert.False(gauge.ValuePending || gauge.TemperaturePending));
            return Task.CompletedTask;
        });

    [Fact]
    public Task Sensor_warmup_ends_after_its_snapshot_limit_and_on_pause() => WpfTestThread.Run(async () =>
    {
        var sensors = new SensorPanelViewModel(new SteppedScheduler());
        sensors.SetActive(true);
        Assert.True(sensors.IsWarmingUp);
        for (var attempt = 0; attempt < 200 && sensors.IsWarmingUp; attempt++) await Task.Delay(10);
        Assert.False(sensors.IsWarmingUp);
        sensors.SetActive(false);
        sensors.SetActive(true);
        Assert.True(sensors.IsWarmingUp);
        sensors.SetActive(false);
        Assert.False(sensors.IsWarmingUp);
        await sensors.CloseAsync();
    });

    private sealed class SteppedScheduler : ISensorScheduler
    {
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            for (var index = 0; index < SensorPanelViewModel.WarmupSnapshotLimit; index++)
            {
                await Task.Yield();
                yield return new(DateTimeOffset.Now, [], []);
            }
            await Task.Delay(Timeout.Infinite, token);
        }
    }

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, 840)]
    [InlineData("en-US", AppTheme.Light, 1280)]
    public Task Dashboard_carousel_is_manual_keeps_its_size_and_never_runs_a_benchmark(string language, AppTheme theme, int width) =>
        WpfTestThread.Run(async () =>
        {
            var locale = LocalizationService.Current;
            var culture = locale.CultureName;
            var previous = ThemeResources.Current;
            locale.Apply(language);
            ThemeResources.Install(Application.Current.Resources, theme);
            var screens = new ScreenFixture();
            var history = new BenchmarkHistory(Path.Combine(screens.Settings.DataDirectory, "benchmarks.json"));
            var hardware = new HardwareFingerprint("AMD Ryzen 5 5600 6-Core Processor", 6, 12, false, 16UL << 30,
                "NVIDIA GeForce RTX 3060", "Windows fixture") { RamConfiguration = "DDR4 fixture" };
            var storage = new BenchmarkStorageProfile("Samsung SSD 970 EVO Plus 1TB", "NVMe", "volume-fixture", "target-fixture");
            var reads = 0;
            var benchmark = new BenchmarkViewModel(history)
            {
                ReadHardwareSnapshot = () =>
                {
                    reads++;
                    return new(hardware, [], hardware.Gpu, new(16UL << 30, "DDR4", 3200, "DDR4 fixture"));
                },
                ReadDriveSnapshot = () => [new DiskTarget("C:", "Fixture", "NTFS", 1L << 40, 500L << 30, true) { Inventory = storage }],
            };
            var vm = screens.CreateMain(benchmark: benchmark);
            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            window.Width = Math.Min(window.Width, width);
            if (width == 840) window.Height = window.MinHeight;
            try
            {
                window.Show();
                vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Dashboard)).IsSelected = true;
                await Settle(window);
                var page = Assert.Single(Descendants<DashboardPage>(window));
                var card = Assert.IsType<Border>(page.FindName("PerformanceCard"));
                var next = Assert.IsType<Button>(page.FindName("PerformanceNext"));
                var back = Assert.IsType<Button>(page.FindName("PerformancePrevious"));
                var sensors = Assert.IsType<Button>(page.FindName("PerformanceSensors"));
                var open = Assert.IsType<Button>(page.FindName("PerformanceBenchmark"));
                var size = card.RenderSize;

                Assert.Equal(0, vm.Dashboard.PerformancePage);
                Assert.Equal("1/3", vm.Dashboard.PerformancePageText);
                Assert.Equal(0, reads); // a leitura do Benchmark só acontece ao sair da primeira visualização
                Assert.True(sensors.IsVisible);
                Assert.False(open.IsVisible);
                foreach (var button in new[] { back, next })
                {
                    Assert.True(button.Focusable && KeyboardNavigation.GetIsTabStop(button));
                    Assert.Equal(Cursors.Hand, button.Cursor);
                    Assert.NotEmpty(AutomationProperties.GetName(button));
                }

                Press(next);
                await Settle(window);
                await benchmark.LoadCommand.ExecutionTask!;
                await Settle(window);
                Assert.Equal("2/3", vm.Dashboard.PerformancePageText);
                Assert.Equal(size, card.RenderSize);
                Assert.False(sensors.IsVisible);
                Assert.True(open.IsVisible);
                Assert.Contains(Descendants<TextBlock>(card), text => text.IsVisible && text.Text == locale["Benchmark.Overview.EstimatedMethod"]);

                Press(next);
                await Settle(window);
                Assert.Equal("3/3", vm.Dashboard.PerformancePageText);
                Assert.Equal(size, card.RenderSize);
                Assert.Contains(Descendants<TextBlock>(card), text => text.IsVisible && text.Text == locale["Dashboard.Carousel.NoMeasurement"]);
                Assert.DoesNotContain(Descendants<TextBlock>(card), text => text.IsVisible && text.Text == locale["Benchmark.Overview.EstimatedMethod"]);

                // Um benchmark concluído passa pelo histórico e por Render(); aqui, resultado fictício pelo mesmo caminho.
                var parts = new BenchmarkRun
                {
                    Hardware = hardware, Outcome = BenchmarkOutcome.Completed, Kind = BenchmarkKind.Full, Score = 1724,
                    At = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
                    Cpu = new CpuResult(new Dictionary<string, double>(), new Dictionary<string, double>(), 1200, 1200, 1200, 12, 6, false, 1, true, null, [], 1),
                    Gpu = new GpuResult(143, 383, 1200, hardware.Gpu, GpuBenchmark.Resolution, false, null, 1),
                    Memory = new MemoryResult(24, 52, 31, 78, 1024, 12, 1200, 1),
                    Disk = new DiskResult("C:", 1024, new Dictionary<string, DiskTestResult>(), 1200, 1, 0) { TargetFingerprint = storage.Fingerprint },
                    Missing = [],
                };
                history.Save(parts);
                await benchmark.LoadCommand.ExecuteAsync(null);
                await Settle(window);
                Assert.Equal(size, card.RenderSize);
                Assert.Contains(Descendants<TextBlock>(card), text => text.IsVisible && text.Text == 1724.ToString("N0", locale.Culture));

                Press(next);
                await Settle(window);
                Assert.Equal(0, vm.Dashboard.PerformancePage);
                Press(back);
                await Settle(window);
                Assert.Equal(2, vm.Dashboard.PerformancePage);
                Assert.Equal(2, reads); // uma ao navegar, outra pedida pelo teste: alternar não relê
                Assert.False(benchmark.IsBusy);
                Assert.Single(benchmark.Runs);

                Press(open);
                await Settle(window);
                Assert.Same(benchmark, vm.CurrentViewModel);
            }
            finally
            {
                window.Close();
                locale.Apply(culture);
                ThemeResources.Install(Application.Current.Resources, previous);
            }
        });

    private static void Press(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();

    private static async Task Settle(Window window)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); // Invoke do UIA é assíncrono
        window.UpdateLayout();
    }
}
