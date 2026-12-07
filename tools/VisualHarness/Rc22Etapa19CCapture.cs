using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureEtapa19CAsync(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        using var log = new TextWriterTraceListener(Path.Combine(directory, "bindings.log"));
        var bindings = PresentationTraceSources.DataBindingSource;
        bindings.Switch.Level = SourceLevels.Warning;
        bindings.Listeners.Add(log);
        try
        {
            var monitor = vm.ProcessMonitor;
            var initialStarts = 0;
            monitor.InitialLoad.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(SettingsLoadProgress.Running) && monitor.InitialLoad.Running) initialStarts++;
            };
            var start = Stopwatch.GetTimestamp();
            Navigate(monitor);
            if (!monitor.InitialLoad.Running) throw new InvalidOperationException("The first inventory did not start its loader.");
            var page = Find<ProcessMonitorPage>(window, _ => true);
            window.UpdateLayout();
            page ??= Find<ProcessMonitorPage>(window, _ => true);
            if (page is null) throw new InvalidOperationException("Monitor template was not loaded.");
            Capture("01-process-loader");
            await Until(() => monitor.IsLive && monitor.CurrentRows.Any());
            var initialMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            await Until(() => monitor.Metrics[4].Available || !monitor.Metrics[4].Value.Equals(ProcessMonitorViewModel.L("Metric.Waiting")));
            using (var gpuWait = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            {
                try { while (!monitor.HasProcessGpu) await Task.Delay(100, gpuWait.Token); }
                catch (OperationCanceledException) when (gpuWait.IsCancellationRequested) { }
            }
            var networkAtOverview = monitor.Metrics[4].Value;
            Capture("02-process-overview");
            var overview = Find<ScrollViewer>(page, viewer => viewer.Content is StackPanel panel &&
                panel.Children.OfType<ItemsControl>().Count() == 2)!;
            overview.ScrollToVerticalOffset(overview.ScrollableHeight > 280 ? 240 : 0);
            await Settle(100);
            Capture("02b-process-network");
            overview.ScrollToBottom();
            await Settle(120);
            Capture("03-process-highlights");
            monitor.Tab = 1;
            var memoryOrder = monitor.Rows.Cast<ProcessRow>().Select(row => row.Ram).ToArray();
            if (memoryOrder.Length < 2 || !memoryOrder.SequenceEqual(memoryOrder.OrderDescending()))
                throw new InvalidOperationException("Working set is not sorted descending.");
            await Settle(120);
            await monitor.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(20));
            Capture("04-process-memory-sort");
            var table = Find<DataGrid>(window, item => item.Name == "Table")!;
            if (!table.Focusable || table.Columns.All(column => column.SortDirection is null))
                throw new InvalidOperationException("Process table lost focus or its sort direction.");

            var processGpu = monitor.HasProcessGpu;
            var network = networkAtOverview;
            var vram = monitor.Metrics[2].Context;
            Navigate(vm.Settings);
            await Settle(180);
            Capture("05-settings-real-token");
            var settings = Find<SettingsPage>(window, _ => true)!;
            var execution = Find<WrapPanel>(settings, item => item.Name == "ExecutionModeSettings")!;
            execution.DataContext = new CaptureExecutionMode(!vm.Settings.IsAdministrator);
            await Settle(100);
            Capture("06-settings-alternate-token-fixture");
            execution.ClearValue(FrameworkElement.DataContextProperty);
            var widget = Find<Border>(settings, item => item.Name == "MonitoringWidgetSettings")!;
            widget.BringIntoView();
            await Settle(100);
            Capture("07-settings-widget");

            Navigate(monitor);
            monitor.Tab = 2;
            await Until(() => monitor.IsLive);
            if (initialStarts != 1) throw new InvalidOperationException("The initial loader repeated in the same session.");
            Capture("08-process-recommendations");

            var privacy = vm.Privacy!;
            Navigate(privacy);
            await privacy.RefreshCommand.ExecutionTask!;
            privacy.Presentation.SelectedTab = 3;
            await Until(() => Find<ToggleButton>(window, item => item.Name == "DetailsToggle") is not null);
            var detail = Find<ToggleButton>(window, item => item.DataContext is PrivacyServiceRow row &&
                row.TechnicalName == "DiagTrack" && item.Name == "DetailsToggle")!;
            var rowScope = System.Windows.Media.VisualTreeHelper.GetParent(detail);
            while (rowScope is not Border && rowScope is not null) rowScope = System.Windows.Media.VisualTreeHelper.GetParent(rowScope);
            ((Border)rowScope!).BringIntoView();
            await Settle(100);
            Capture("09-services-collapsed-delayed");
            if (!detail.Focusable) throw new InvalidOperationException("Service details are not keyboard focusable.");
            detail.Focus();
            detail.IsChecked = true;
            await Settle(120);
            var guidance = Find<StackPanel>(window, panel => panel.Name == "ServiceGuidance")!;
            guidance.BringIntoView(new Rect(0, 0, guidance.ActualWidth, Math.Min(90, guidance.ActualHeight)));
            await Settle(100);
            Capture("10-services-expanded");
            Shot(guidance, Path.Combine(directory, "10b-service-guidance-full.png"), scale);

            vm.AboutNavItem.IsSelected = true;
            await Settle(140);
            Capture("11-about");
            var about = Find<AboutPage>(window, _ => true)!;
            var scroll = Find<ScrollViewer>(about, item => item.Content is FrameworkElement)!;
            var content = (FrameworkElement)scroll.Content;
            Shot(content, Path.Combine(directory, "12-about-full.png"), scale);

            using var process = Process.GetCurrentProcess();
            await File.WriteAllTextAsync(Path.Combine(directory, "observations.json"), JsonSerializer.Serialize(new
            {
                initialStarts, initialMs, actualAdministrator = vm.Settings.IsAdministrator, processGpu, network, vram,
                process.WorkingSet64, process.PrivateMemorySize64, process.HandleCount, Threads = process.Threads.Count,
                process.TotalProcessorTime
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            bindings.Listeners.Remove(log);
            log.Flush();
        }

        void Navigate(ViewModelBase target) => vm.NavItems.Single(item => item.ViewModel == target).IsSelected = true;
        void Capture(string name) => Shot(window, Path.Combine(directory, name + ".png"), scale);

        static async Task Until(Func<bool> predicate)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (!predicate()) await Task.Delay(25, timeout.Token);
        }
    }

    private sealed record CaptureExecutionMode(bool IsAdministrator)
    {
        public bool CanRestartAsAdministrator => !IsAdministrator;
        public ICommand? RestartAsAdministratorCommand => null;
    }
}
