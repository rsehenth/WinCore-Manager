using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>Cartão de desempenho em tempo real do Painel, somente com leituras fictícias.</summary>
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
    public Task Dashboard_performance_card_shows_only_the_live_gauges_and_never_reads_benchmark_data(string language, AppTheme theme, int width) =>
        WpfTestThread.Run(async () =>
        {
            var locale = LocalizationService.Current;
            var culture = locale.CultureName;
            var previous = ThemeResources.Current;
            locale.Apply(language);
            ThemeResources.Install(Application.Current.Resources, theme);
            var screens = new ScreenFixture();
            var reads = 0;
            var benchmark = new BenchmarkViewModel(new BenchmarkHistory(Path.Combine(screens.Settings.DataDirectory, "benchmarks.json")))
            {
                ReadHardwareSnapshot = () => { reads++; throw new InvalidOperationException("The Dashboard must not read benchmark data."); },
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
                var sensors = Assert.IsType<Button>(page.FindName("PerformanceSensors"));
                Assert.Equal(4, Descendants<TechGauge>(card).Count());
                Assert.True(sensors.IsVisible);
                Assert.Equal(sensors, Assert.Single(Descendants<Button>(card)));
                Assert.Equal(0, reads);
                Press(sensors);
                await Settle(window);
                Assert.Same(vm.Sensors, vm.CurrentViewModel);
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
