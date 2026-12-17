using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using WinCoreManager;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureExpandedChartsAsync(MainWindow owner, MainViewModel vm, string directory, double scale)
    {
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.ProcessMonitor)).IsSelected = true;
        var quick = Args.ContainsKey("quick-chart-check");
        await Settle(quick ? 15000 : 10000);
        var model = vm.ProcessMonitor;
        var process = Process.GetCurrentProcess();
        using var log = new StreamWriter(Path.Combine(directory, "measurements.txt"));
        async Task Measure(string label)
        {
            process.Refresh();
            var cpu = process.TotalProcessorTime;
            var start = Stopwatch.GetTimestamp();
            var memoryStart = process.WorkingSet64;
            await Task.Delay(15000);
            process.Refresh();
            await log.WriteLineAsync($"{label}: seconds={Stopwatch.GetElapsedTime(start).TotalSeconds:F2}; cpu_seconds={(process.TotalProcessorTime - cpu).TotalSeconds:F3}; working_set_start={memoryStart}; working_set_end={process.WorkingSet64}");
            await log.FlushAsync();
        }
        if (!quick) await Measure("closed");
        for (var i = 0; i < 4; i++)
        {
            var chart = new ProcessChartWindow(model.Metrics[i], model) { Owner = owner };
            chart.Show();
            await Settle(1500);
            Shot((FrameworkElement)VisualTreeHelper.GetChild(chart, 0), Path.Combine(directory, $"chart-{i}.png"), scale);
            if (i == 0)
            {
                if (!quick)
                {
                    var before = model.Metrics[i].History.Revision;
                    await Measure("open");
                    await log.WriteLineAsync($"owner_active={owner.IsActive}; revisions_before={before}; revisions_after={model.Metrics[i].History.Revision}");
                }
                Directory.CreateDirectory(Path.Combine(directory, "frames"));
                for (var frame = 0; frame < 16; frame++)
                {
                    await Task.Delay(500);
                    Shot((FrameworkElement)VisualTreeHelper.GetChild(chart, 0), Path.Combine(directory, "frames", $"{frame:D3}.png"), scale);
                }
            }
            chart.Close();
        }
    }
}
