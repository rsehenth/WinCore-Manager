using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class StableEtapa03ProcessMonitorTests
{
    private const string RightChevron = "\uE76C";
    private const string DownChevron = "\uE70D";

    private sealed class InactiveSensors : ISensorScheduler
    {
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            yield break;
        }
    }

    private static ProcessMonitorViewModel CreateMonitor() =>
        new(new SensorPanelViewModel(new InactiveSensors()), new FakeHistoryService());

    private static SensorSnapshot MemorySnapshot(DateTimeOffset at, ulong total, ulong available, uint load = 50) =>
        new(at, [], []) { Memory = new(new MemorySample(total, available, load), at) };

    private static void ApplyReading(ProcessMonitorViewModel monitor, DateTimeOffset at, ulong total, ulong available,
        uint load = 50, params ProcessSample[] samples)
    {
        monitor.ApplySensor(MemorySnapshot(at, total, available, load));
        monitor.Apply(new(at, at.ToUnixTimeMilliseconds(), samples.Length == 0 ? [ProcessMonitorTests.Sample(10, 10)] : samples, true));
    }

    private static string ExpectedRam(ulong total, ulong available) =>
        LocalizationService.Current.Format("ProcessMonitor.TotalRamUsage", ProcessMonitorViewModel.Bytes(total - available));

    [Fact]
    public async Task Total_ram_usage_uses_physical_memory_and_not_the_sum_of_working_sets()
    {
        await WpfTestThread.Run(async () =>
        {
            var monitor = CreateMonitor();
            try
            {
                var now = DateTimeOffset.UtcNow;
                var first = ProcessMonitorTests.Sample(10, 100) with { WorkingSet = 3UL << 30 };
                var second = ProcessMonitorTests.Sample(11, 101) with { WorkingSet = 2UL << 30 };
                ApplyReading(monitor, now, 16UL << 30, 4UL << 30, 75, first, second);

                Assert.Equal(ExpectedRam(16UL << 30, 4UL << 30), monitor.TotalRamUsageText);
                Assert.StartsWith("Uso total de RAM: ", monitor.TotalRamUsageText);
                Assert.Contains(ProcessMonitorViewModel.Bytes(12UL << 30), monitor.TotalRamUsageText);
                Assert.DoesNotContain(ProcessMonitorViewModel.Bytes(5UL << 30), monitor.TotalRamUsageText);
            }
            finally { await monitor.CloseAsync(); }
        });
    }

    [Fact]
    public async Task Total_ram_usage_updates_from_existing_collection_and_notifies_changes()
    {
        await WpfTestThread.Run(async () =>
        {
            var monitor = CreateMonitor();
            try
            {
                var changed = new List<string?>();
                monitor.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
                var now = DateTimeOffset.UtcNow;
                ApplyReading(monitor, now, 16UL << 30, 6UL << 30);
                var first = monitor.TotalRamUsageText;
                ApplyReading(monitor, now.AddSeconds(1), 16UL << 30, 2UL << 30);

                Assert.NotEqual(first, monitor.TotalRamUsageText);
                Assert.Equal(ExpectedRam(16UL << 30, 2UL << 30), monitor.TotalRamUsageText);
                Assert.Contains(nameof(ProcessMonitorViewModel.TotalRamUsageText), changed);
            }
            finally { await monitor.CloseAsync(); }
        });
    }

    [Theory]
    [InlineData("pt-BR", 1UL << 30, 500_000_000UL, "MiB", ",")]
    [InlineData("en-US", 8UL << 30, 3_000_000_000UL, "GiB", ".")]
    [InlineData("es-ES", 8UL << 30, 3_000_000_000UL, "GiB", ",")]
    public async Task Total_ram_usage_formats_megabytes_and_gigabytes_in_the_active_language(
        string language, ulong total, ulong available, string unit, string decimalSeparator)
    {
        await WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply(language);
            var monitor = CreateMonitor();
            try
            {
                ApplyReading(monitor, DateTimeOffset.UtcNow, total, available);
                var expected = ExpectedRam(total, available);
                Assert.Equal(expected, monitor.TotalRamUsageText);
                Assert.Contains(unit, monitor.TotalRamUsageText);
                Assert.Contains(decimalSeparator, monitor.TotalRamUsageText);
                Assert.StartsWith(language == "en-US" ? "Total RAM usage: " : "Uso total de RAM: ", monitor.TotalRamUsageText);
            }
            finally { await monitor.CloseAsync(); }
        });
    }

    [Fact]
    public async Task Disk_card_waits_in_the_current_language_before_the_first_sensor_reading()
    {
        await WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply("pt-BR");
            var monitor = CreateMonitor();
            try
            {
                LocalizationService.Current.Apply("en-US");
                var at = DateTimeOffset.UtcNow;
                monitor.Apply(new(at, at.ToUnixTimeMilliseconds(), [ProcessMonitorTests.Sample(10, 10)], true));
                Assert.Equal(ProcessMonitorViewModel.L("Metric.Waiting"), monitor.Metrics[3].Value);
            }
            finally { await monitor.CloseAsync(); }
        });
    }

    [Fact]
    public async Task Total_ram_usage_refreshes_label_and_number_when_language_changes()
    {
        await WpfTestThread.Run(async () =>
        {
            var monitor = CreateMonitor();
            try
            {
                ApplyReading(monitor, DateTimeOffset.UtcNow, 8UL << 30, 4UL << 30);
                var changed = new List<string?>();
                monitor.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
                LocalizationService.Current.Apply("en-US");
                monitor.RefreshLanguage();
                Assert.Equal("Total RAM usage: " + ProcessMonitorViewModel.Bytes(4UL << 30), monitor.TotalRamUsageText);
                Assert.Contains(nameof(ProcessMonitorViewModel.TotalRamUsageText), changed);
                LocalizationService.Current.Apply("es-ES");
                monitor.RefreshLanguage();
                Assert.StartsWith("Uso total de RAM: ", monitor.TotalRamUsageText);
            }
            finally { await monitor.CloseAsync(); }
        });
    }

    [Fact]
    public async Task Total_ram_usage_reports_unavailable_instead_of_zero_when_there_is_no_fresh_reading()
    {
        await WpfTestThread.Run(async () =>
        {
            var monitor = CreateMonitor();
            try
            {
                var unavailable = LocalizationService.Current.Format("ProcessMonitor.TotalRamUsage",
                    ProcessMonitorViewModel.L("Unavailable"));
                Assert.Equal(unavailable, monitor.TotalRamUsageText);
                Assert.DoesNotContain(" 0 ", monitor.TotalRamUsageText);
                Assert.DoesNotContain("0 GiB", monitor.TotalRamUsageText);
                Assert.DoesNotContain("0 B", monitor.TotalRamUsageText);

                var now = DateTimeOffset.UtcNow;
                monitor.ApplySensor(new(now, [], [])
                {
                    Memory = new(new MemorySample(16UL << 30, 8UL << 30, 50), now.AddSeconds(-20))
                });
                monitor.Apply(new(now, 1, [ProcessMonitorTests.Sample(10, 10)], true));
                Assert.Equal(unavailable, monitor.TotalRamUsageText);

                ApplyReading(monitor, now, 16UL << 30, 8UL << 30);
                Assert.Equal(ExpectedRam(16UL << 30, 8UL << 30), monitor.TotalRamUsageText);
                monitor.Apply(new(now.AddSeconds(10), 2, [ProcessMonitorTests.Sample(10, 10)], true));
                Assert.Equal(unavailable, monitor.TotalRamUsageText);
            }
            finally { await monitor.CloseAsync(); }
        });
    }

    [Fact]
    public async Task Total_ram_usage_does_not_depend_on_process_filters_search_or_layout()
    {
        await WpfTestThread.Run(async () =>
        {
            var monitor = CreateMonitor();
            try
            {
                var now = DateTimeOffset.UtcNow;
                ApplyReading(monitor, now, 32UL << 30, 8UL << 30, 75,
                    ProcessMonitorTests.Sample(10, 100) with { Responding = true },
                    ProcessMonitorTests.Sample(11, 101) with { Responding = null });
                var expected = monitor.TotalRamUsageText;
                for (var filter = 0; filter < monitor.Filters.Length; filter++)
                {
                    monitor.Filter = filter;
                    Assert.Equal(expected, monitor.TotalRamUsageText);
                }
                monitor.Search = "no-process-matches";
                Assert.Equal(expected, monitor.TotalRamUsageText);
                monitor.Layout = 1;
                Assert.Equal(expected, monitor.TotalRamUsageText);
                monitor.Layout = 2;
                Assert.Equal(expected, monitor.TotalRamUsageText);
                monitor.Filter = 0;
                monitor.Search = "";
                monitor.Layout = 0;
                Assert.Equal(expected, monitor.TotalRamUsageText);
            }
            finally { await monitor.CloseAsync(); }
        });
    }

    [Fact]
    public async Task Total_ram_usage_freezes_while_paused_and_resumes_with_the_next_reading()
    {
        await WpfTestThread.Run(async () =>
        {
            var monitor = CreateMonitor();
            try
            {
                var now = DateTimeOffset.UtcNow;
                ApplyReading(monitor, now, 16UL << 30, 8UL << 30);
                var before = monitor.TotalRamUsageText;
                monitor.Paused = true;
                monitor.Apply(new(now.AddSeconds(2), 2, [ProcessMonitorTests.Sample(10, 10)], true));
                Assert.Equal(before, monitor.TotalRamUsageText);

                monitor.Paused = false;
                ApplyReading(monitor, now.AddSeconds(3), 16UL << 30, 2UL << 30);
                Assert.Equal(ExpectedRam(16UL << 30, 2UL << 30), monitor.TotalRamUsageText);
                Assert.NotEqual(before, monitor.TotalRamUsageText);
            }
            finally { await monitor.CloseAsync(); }
        });
    }

    [Fact]
    public async Task Processes_toolbar_shows_ram_usage_beside_columns_and_wraps_without_losing_controls()
    {
        await WpfTestThread.Run(async () =>
        {
            var monitor = CreateMonitor();
            var page = new ProcessMonitorPage { DataContext = monitor };
            var window = new Window { Content = page, Width = 1000, Height = 640, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                monitor.Tab = 1;
                ApplyReading(monitor, DateTimeOffset.UtcNow, 16UL << 30, 6UL << 30);
                window.UpdateLayout();

                var total = Assert.IsType<TextBlock>(page.FindName("TotalRamUsage"));
                var columns = Assert.IsType<Button>(page.FindName("ColumnsButton"));
                var toolbar = Assert.IsType<WrapPanel>(page.FindName("Toolbar"));
                Assert.True(total.IsVisible);
                Assert.True(columns.IsVisible);
                Assert.Equal(monitor.TotalRamUsageText, total.Text);
                Assert.Equal(monitor.TotalRamUsageText, AutomationProperties.GetName(total));

                var totalPoint = total.TranslatePoint(new Point(0, 0), page);
                var columnsPoint = columns.TranslatePoint(new Point(0, 0), page);
                Assert.True(totalPoint.X >= columnsPoint.X + columns.ActualWidth - 1,
                    $"RAM indicator was not placed to the right of Columns: total={totalPoint.X}, columnsEnd={columnsPoint.X + columns.ActualWidth}");
                Assert.True(totalPoint.Y < columnsPoint.Y + columns.ActualHeight &&
                            columnsPoint.Y < totalPoint.Y + total.ActualHeight, "RAM indicator should share the toolbar line at normal width.");

                window.Width = 560;
                window.UpdateLayout();
                var pageWidth = page.ActualWidth;
                Assert.True(pageWidth > 0);
                foreach (var child in toolbar.Children.OfType<FrameworkElement>())
                {
                    Assert.True(child.IsVisible, $"{child.GetType().Name} should remain visible at reduced width.");
                    var point = child.TranslatePoint(new Point(0, 0), page);
                    Assert.True(point.X >= -0.5 && point.X + child.ActualWidth <= pageWidth + 0.5,
                        $"{child.GetType().Name} left={point.X} right={point.X + child.ActualWidth} page={pageWidth}");
                }
                var ramRect = Bounds(total, page);
                foreach (var other in toolbar.Children.OfType<FrameworkElement>().Where(child => child != total))
                {
                    var otherRect = Bounds(other, page);
                    var intersection = Rect.Intersect(ramRect, otherRect);
                    Assert.True(intersection.IsEmpty || intersection.Width < 1 || intersection.Height < 1,
                        $"RAM indicator overlaps {other.GetType().Name}: {ramRect} / {otherRect}");
                }
                Assert.True(total.ActualWidth > 0 && total.ActualHeight > 0);
            }
            finally
            {
                window.Close();
                await monitor.CloseAsync();
            }
        });
    }

    [Fact]
    public async Task Process_details_expander_syncs_the_left_chevron_and_preserves_content_and_selection()
    {
        await WpfTestThread.Run(async () =>
        {
            var monitor = CreateMonitor();
            var page = new ProcessMonitorPage { DataContext = monitor };
            var window = new Window { Content = page, Width = 1000, Height = 640, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                monitor.Tab = 1;
                var first = ProcessMonitorTests.Sample(10, 100) with { Cpu = 20 };
                var second = ProcessMonitorTests.Sample(11, 101) with { Cpu = 5 };
                monitor.Apply(new(DateTimeOffset.UtcNow, 1, [first, second], true));
                window.UpdateLayout();

                var details = Assert.IsType<Expander>(page.FindName("DetailsPanel"));
                details.ApplyTemplate();
                var toggle = Assert.IsType<ToggleButton>(details.Template.FindName("header", details));
                toggle.ApplyTemplate();
                var chevron = Assert.IsType<TextBlock>(toggle.Template.FindName("chevron", toggle));
                var body = Assert.IsType<ContentPresenter>(details.Template.FindName("body", details));
                var title = Descendants<ContentPresenter>(toggle).First();
                Assert.True(toggle.Focusable && toggle.IsTabStop);
                Assert.NotNull(toggle.FocusVisualStyle);
                FocusManager.SetFocusedElement(window, toggle);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(toggle, FocusManager.GetFocusedElement(window));
                Assert.Equal(LocalizationService.Current["ProcessMonitor.Details"], AutomationProperties.GetName(toggle));
                var togglePeer = new ToggleButtonAutomationPeer(toggle);
                var togglePattern = Assert.IsAssignableFrom<IToggleProvider>(togglePeer.GetPattern(PatternInterface.Toggle));
                Assert.Single(Descendants<TextBlock>(toggle), text => text.Text is RightChevron or DownChevron);

                details.IsExpanded = false;
                window.UpdateLayout();
                Assert.Equal(RightChevron, chevron.Text);
                Assert.Equal(Visibility.Collapsed, body.Visibility);
                var chevronPoint = chevron.TranslatePoint(new Point(0, 0), toggle);
                var titlePoint = title.TranslatePoint(new Point(0, 0), toggle);
                Assert.True(chevronPoint.X < titlePoint.X, "Chevron must sit to the left of the details title.");

                details.IsExpanded = true;
                window.UpdateLayout();
                Assert.Equal(DownChevron, chevron.Text);
                Assert.Equal(Visibility.Visible, body.Visibility);
                Assert.Contains(Descendants<TextBlock>(details), text => text.IsVisible &&
                    text.Text == LocalizationService.Current["ProcessMonitor.Details.Resources"]);

                monitor.Selected = monitor.CurrentRows.Single(row => row.Sample.Id == first.Id);
                window.UpdateLayout();
                Assert.True(details.IsExpanded);
                Assert.Equal(DownChevron, chevron.Text);
                Assert.Contains(Descendants<TextBlock>(details), text => text.IsVisible &&
                    text.Text == LocalizationService.Current["ProcessMonitor.Details.Essentials"]);

                monitor.Selected = monitor.CurrentRows.Single(row => row.Sample.Id == second.Id);
                window.UpdateLayout();
                Assert.True(details.IsExpanded);
                Assert.Equal(DownChevron, chevron.Text);
                Assert.Contains(Descendants<TextBlock>(details), text => text.IsVisible &&
                    text.Text == LocalizationService.Current["ProcessMonitor.Details.Essentials"]);

                togglePattern.Toggle();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                Assert.False(details.IsExpanded);
                Assert.Equal(RightChevron, chevron.Text);
                Assert.Equal(ToggleState.Off, togglePattern.ToggleState);
                monitor.Selected = monitor.CurrentRows.Single(row => row.Sample.Id == first.Id);
                window.UpdateLayout();
                Assert.False(details.IsExpanded);
                Assert.Equal(RightChevron, chevron.Text);
                Assert.Same(toggle, FocusManager.GetFocusedElement(window));

                togglePattern.Toggle();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                Assert.True(details.IsExpanded);
                Assert.Equal(DownChevron, chevron.Text);
                Assert.Equal(ToggleState.On, togglePattern.ToggleState);

                foreach (var (language, expected) in new[]
                {
                    ("pt-BR", "Detalhes do processo"),
                    ("en-US", "Process details"),
                    ("es-ES", "Detalles del proceso"),
                })
                {
                    LocalizationService.Current.Apply(language);
                    monitor.RefreshLanguage();
                    window.UpdateLayout();
                    Assert.Equal(expected, AutomationProperties.GetName(toggle));
                    Assert.Equal(expected, details.Header);
                }
            }
            finally
            {
                window.Close();
                await monitor.CloseAsync();
            }
        });
    }

    private static Rect Bounds(FrameworkElement element, UIElement ancestor)
    {
        var point = element.TranslatePoint(new Point(0, 0), ancestor);
        return new Rect(point, element.RenderSize);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
