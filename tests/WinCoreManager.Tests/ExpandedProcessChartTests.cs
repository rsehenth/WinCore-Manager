using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Automation;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

public sealed class ExpandedProcessChartTests
{
    private sealed class NullSensors : ISensorScheduler
    {
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            yield break;
        }
    }

    [Fact]
    public void Metric_retains_real_sample_times_and_discards_previous_device_history()
    {
        var metric = new ProcessMetric("Disk", "WidgetDiskBrush", "drive");
        var now = DateTimeOffset.UtcNow;
        metric.SetDevice("disk/0");
        metric.Apply(20, now);
        metric.Apply(null, null);
        metric.Apply(70, now.AddSeconds(10));
        Assert.Equal(new double?[] { 20, null, 70 }, metric.Samples);
        Assert.Equal(now, metric.FirstSampleAt);
        Assert.Equal(now.AddSeconds(10), metric.LastSampleAt);
        metric.SetDevice(null);
        Assert.Equal(3, metric.Samples.Length);
        metric.SetDevice("disk/1");
        Assert.Empty(metric.Samples);
        Assert.Null(metric.Summary);
        metric.Apply(50, now.AddSeconds(11));
        Assert.Equal(new double?[] { 50 }, metric.Samples);
    }

    [Fact]
    public void Metric_shows_utc_sensor_times_as_local_wall_clock()
    {
        // GPU engine counters stamp readings with DateTimeOffset.UtcNow; the window formats the value with {0:G}.
        var metric = new ProcessMetric("Gpu", "WidgetGpuBrush", "gpu");
        var utc = new DateTimeOffset(2026, 12, 17, 19, 7, 5, TimeSpan.Zero);
        metric.Apply(40, utc);
        metric.Apply(60, utc.AddSeconds(2));
        Assert.Equal(utc, metric.FirstSampleAt);
        Assert.Equal(TimeZoneInfo.Local.GetUtcOffset(utc), metric.FirstSampleAt!.Value.Offset);
        Assert.Equal(TimeZoneInfo.Local.GetUtcOffset(utc), metric.LastSampleAt!.Value.Offset);
        Assert.Equal(utc.ToLocalTime().DateTime, metric.LastSampleAt.Value.AddSeconds(-2).DateTime);
    }

    [Fact]
    public Task Most_active_disk_history_follows_its_device() => WpfTestThread.Run(async () =>
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        try
        {
            var now = DateTimeOffset.UtcNow;
            Apply("disk/activity/0", "Disk 0", 20, now);
            Apply("disk/activity/1", "Disk 1", 80, now.AddSeconds(1));
            Assert.Equal(new double?[] { 80 }, monitor.Metrics[3].Samples);
            Assert.StartsWith("Disk 1 ·", monitor.Metrics[3].Context);

            void Apply(string id, string name, double value, DateTimeOffset at)
            {
                var reading = HardwareReading.Create(id, LocalizationService.Source("Sensors.DiskActive"), value, "test", at, "%");
                monitor.ApplySensor(new(at, [new SensorGroup(id, name, [reading])], []));
                monitor.Apply(new(at, at.ToUnixTimeMilliseconds(), [ProcessMonitorTests.Sample(10, 10)], true));
            }
        }
        finally { await monitor.CloseAsync(); }
    });

    [Fact]
    public Task Gpu_history_does_not_follow_a_different_adapter() => WpfTestThread.Run(async () =>
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        try
        {
            var now = DateTimeOffset.UtcNow;
            Apply("gpu/0", "GPU 0", 20, now);
            Apply("gpu/1", "GPU 1", 80, now.AddSeconds(1));
            Assert.Equal(new double?[] { 80 }, monitor.Metrics[2].Samples);
            Assert.Equal("GPU 1", monitor.Metrics[2].Context);

            void Apply(string id, string name, double value, DateTimeOffset at)
            {
                var reading = HardwareReading.Create(id, LocalizationService.Source("Message.GPUUtilization"), value, "test", at, "%");
                monitor.ApplySensor(new(at, [new SensorGroup(id, name, [reading])], []));
                monitor.Apply(new(at, at.ToUnixTimeMilliseconds(), [ProcessMonitorTests.Sample(10, 10)], true));
            }
        }
        finally { await monitor.CloseAsync(); }
    });

    [Fact]
    public Task Each_percent_card_opens_owned_window_and_closes_with_page() => WpfTestThread.Run(async () =>
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        var page = new ProcessMonitorPage { DataContext = monitor };
        var owner = new Window { Content = page, Width = 1200, Height = 800, ShowInTaskbar = false };
        owner.Show();
        try
        {
            owner.UpdateLayout();
            var buttons = Descendants(page).OfType<Button>().Where(button => button.DataContext is ProcessMetric).ToArray();
            Assert.Equal(5, buttons.Length);
            var cpuButton = Assert.Single(buttons, button => ReferenceEquals(button.DataContext, monitor.Metrics[0]));
            cpuButton.Focus();
            Assert.True(cpuButton.IsKeyboardFocused);
            var source = PresentationSource.FromVisual(owner)!;
            cpuButton.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = Keyboard.KeyDownEvent });
            cpuButton.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = Keyboard.KeyUpEvent });
            Assert.Single(owner.OwnedWindows.OfType<ProcessChartWindow>());
            foreach (var metric in monitor.Metrics.Take(4))
            {
                var button = Assert.Single(buttons, candidate => ReferenceEquals(candidate.DataContext, metric));
                Assert.True(button.IsVisible);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var chart = Assert.Single(owner.OwnedWindows.OfType<ProcessChartWindow>());
                Assert.Same(metric, chart.DataContext);
                Assert.Same(owner, chart.Owner);
            }
            Assert.Equal(Visibility.Collapsed, Assert.Single(buttons, button => ReferenceEquals(button.DataContext, monitor.Metrics[4])).Visibility);
            owner.Content = null;
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.Empty(owner.OwnedWindows.OfType<ProcessChartWindow>());
        }
        finally { owner.Close(); await monitor.CloseAsync(); }
    });

    [Fact]
    public void Device_change_starts_a_new_series_and_says_so_until_it_fills()
    {
        var metric = new ProcessMetric("Disk", "WidgetDiskBrush", "drive");
        var now = DateTimeOffset.UtcNow;
        metric.SetDevice("disk/0");
        metric.Apply(20, now);
        Assert.Null(metric.SeriesNote);
        metric.SetDevice("disk/1");
        Assert.Empty(metric.Samples);
        Assert.Equal(ProcessMonitorViewModel.L("ChartDeviceChanged"), metric.SeriesNote);
        Assert.DoesNotContain("ChartDeviceChanged", metric.SeriesNote);
        for (var i = 1; i < SampleHistory.Capacity; i++) metric.Apply(50, now.AddSeconds(i));
        Assert.NotNull(metric.SeriesNote);
        Assert.DoesNotContain(20d, metric.Samples.OfType<double>());
        metric.Apply(50, now.AddSeconds(SampleHistory.Capacity));
        Assert.Null(metric.SeriesNote);
    }

    [Fact]
    public Task Gpu_card_stays_visible_and_reports_unavailable_instead_of_zero() => WpfTestThread.Run(async () =>
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        try
        {
            var now = DateTimeOffset.UtcNow;
            var gpu = monitor.Metrics[2];
            Apply(now, null);
            Assert.True(gpu.Shown);
            Assert.False(gpu.Available);
            Assert.Equal(ProcessMonitorViewModel.L("Unavailable"), gpu.Value);
            Assert.DoesNotContain(0d, gpu.Samples.OfType<double>());
            Apply(now.AddSeconds(1), 30);
            Assert.Equal(ProcessMonitorViewModel.Percent(30), gpu.Value);
            Apply(now.AddSeconds(40), null);
            Assert.False(gpu.Available);
            Assert.Equal(ProcessMonitorViewModel.L("Metric.Stale"), gpu.Value);
            Assert.Equal(new double?[] { 30d, null }, gpu.Samples);

            void Apply(DateTimeOffset at, double? load)
            {
                var disk = HardwareReading.Create("disk/0", LocalizationService.Source("Sensors.DiskActive"), 5, "test", at, "%");
                var groups = new List<SensorGroup> { new("disk/0", "Disk 0", [disk]) };
                if (load is { } value)
                    groups.Add(new("gpu/0", "GPU 0", [HardwareReading.Create("gpu/0", LocalizationService.Source("Message.GPUUtilization"), value, "test", at, "%")]));
                monitor.ApplySensor(new(at, groups, []));
                monitor.Apply(new(at, at.ToUnixTimeMilliseconds(), [ProcessMonitorTests.Sample(10, 10)], true));
            }
        }
        finally { await monitor.CloseAsync(); }
    });

    [Fact]
    public Task Expand_buttons_name_their_chart_in_each_language() => WpfTestThread.Run(async () =>
    {
        var original = LocalizationService.Current.Culture.Name;
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        var page = new ProcessMonitorPage { DataContext = monitor };
        var owner = new Window { Content = page, Width = 1200, Height = 800, ShowInTaskbar = false };
        owner.Show();
        try
        {
            var expected = new Dictionary<string, string[]>
            {
                ["pt-BR"] = ["Ampliar gráfico de CPU", "Ampliar gráfico de memória RAM", "Ampliar gráfico de GPU", "Ampliar gráfico do disco mais ativo"],
                ["en-US"] = ["Expand CPU chart", "Expand RAM chart", "Expand GPU chart", "Expand busiest disk chart"],
                ["es-ES"] = ["Ampliar gráfico de CPU", "Ampliar gráfico de memoria RAM", "Ampliar gráfico de GPU", "Ampliar gráfico del disco más activo"],
            };
            foreach (var (language, names) in expected)
            {
                LocalizationService.Current.Apply(language);
                monitor.RefreshLanguage();
                owner.UpdateLayout();
                var buttons = Descendants(page).OfType<Button>().Where(button => button.DataContext is ProcessMetric).ToArray();
                for (var i = 0; i < 4; i++)
                {
                    var button = Assert.Single(buttons, candidate => ReferenceEquals(candidate.DataContext, monitor.Metrics[i]));
                    Assert.Equal(names[i], AutomationProperties.GetName(button));
                    Assert.Equal(LocalizationService.Current["ProcessMonitor.ExpandChart"], button.ToolTip);
                    Assert.True(button.Focusable);
                }
                Assert.Null(monitor.Metrics[4].ExpandName);
                Assert.DoesNotContain("ChartDeviceChanged", ProcessMonitorViewModel.L("ChartDeviceChanged"));
            }
        }
        finally
        {
            LocalizationService.Current.Apply(original);
            owner.Close();
            await monitor.CloseAsync();
        }
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    [Fact]
    public Task Window_updates_language_and_theme_resources() => WpfTestThread.Run(async () =>
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        var metric = monitor.Metrics[0];
        var owner = new Window { Width = 900, Height = 600, ShowInTaskbar = false };
        owner.Show();
        var chart = new ProcessChartWindow(metric, monitor) { Owner = owner };
        try
        {
            metric.Apply(25, DateTimeOffset.UtcNow);
            chart.Show();
            foreach (var language in new[] { "pt-BR", "en-US", "es-ES" })
            {
                LocalizationService.Current.Apply(language);
                monitor.RefreshLanguage();
                Assert.Equal(LocalizationService.Current["ProcessMonitor.Cpu"], chart.Title);
                Assert.NotNull(metric.Summary);
            }
            foreach (var theme in Enum.GetValues<AppTheme>())
            {
                ThemeResources.Install(Application.Current.Resources, theme);
                chart.UpdateLayout();
                Assert.Same(Application.Current.FindResource("WindowBgBrush"), chart.Background);
            }
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, highContrast: true);
            chart.Width = 560;
            chart.Height = 390;
            chart.UpdateLayout();
            Assert.Same(Application.Current.FindResource("WindowBgBrush"), chart.Background);
            metric.Apply(null, null);
            Assert.False(metric.Available);
            Assert.Null(metric.Samples[^1]);
            monitor.Paused = true;
            Assert.Equal(LocalizationService.Current["ProcessMonitor.State.Paused"], monitor.StateText);
        }
        finally
        {
            chart.Close(); owner.Close();
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            await monitor.CloseAsync();
        }
    });
}
