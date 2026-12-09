using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using MonitorSample = WinCoreManager.Services.ProcessMonitor.ProcessSample;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureRc22ProcessMonitorAsync(MainWindow window, MainViewModel vm, string directory, string tag, double scale)
    {
        var model = vm.ProcessMonitor;
        model.Paused = true;
        Navigate(model);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var count = Args.ContainsKey("rc22-process-profile") ? int.Parse(Args.GetValueOrDefault("count", "1000")) : 80;
        var samples = FixtureProcessRows(count);
        var stage5 = Args.ContainsKey("post-rc22-etapa5");
        if (stage5)
        {
            // Keep WPF live presentation states on a controlled frame without polling real targets.
            model.SetActive(false);
            model.Paused = false;
            samples = [.. samples, new(new(50998, 0), 0, "System", null, null, 1,
                null, null, null, null, null, null, null, ProcessProtection.Restricted),
                new(new(50999, 0), 50998, "Memory Compression", null, null, 2,
                    null, 12UL << 30, null, null, null, null, null, ProcessProtection.Restricted)
                { IsMemoryCompression = true, Cpu = 95 }];
        }
        var now = DateTimeOffset.UtcNow;
        if (Args.ContainsKey("rc22-process-profile"))
        {
            await ProfileProcessMonitorAsync(window, vm, directory, tag, count);
            return;
        }

        // WPF binding diagnostics for the whole capture: a write to a read-only property or a missing path shows up here.
        using var bindingLog = new System.Diagnostics.TextWriterTraceListener(Path.Combine(directory, tag + "-binding.log"));
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Add(bindingLog);
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Switch.Level = System.Diagnostics.SourceLevels.Warning;
        for (var i = 16; i >= 0; i--)
        {
            var at = now.AddSeconds(-i);
            // Two missing readings in the middle of the CPU series: the chart must show a gap, not an interpolated line.
            var cpu = new SensorGroup("cpu/system", "CPU",
                i is 8 or 9 ? [] : [Read("cpu/system", "Message.TotalUtilization", 32 + i % 7 * 3, "%", at)]);
            var gpu = new SensorGroup("gpu/fixture", "Fixture GPU",
                [Read("gpu/fixture", "Message.GPUUtilization", 20 + i % 6 * 4, "%", at),
                 Read("gpu/fixture", "Message.ReportedVRAMUsage", 2300d * 1024 * 1024, "B", at)]);
            var disk = new SensorGroup("disk/fixture", "Fixture disk",
                [Read("disk/fixture", "Sensors.DiskActive", 10 + i % 5 * 10, "%", at)]);
            model.ApplySensor(new(at, [cpu, gpu, disk], [])
            {
                Memory = new(new(32UL << 30, 3UL << 30, 91), at),
                ProcessGpu = new(at, new Dictionary<int, double> { [samples[0].Id.Pid] = 42 },
                    new Dictionary<int, ProcessGpuMemory> { [samples[0].Id.Pid] = new(224UL << 20, 32UL << 20) }),
            });
            model.Apply(new(at, i, samples, true));
        }
        await Capture("01-overview");
        var overview = Find<ScrollViewer>(window, viewer => viewer.Content is StackPanel panel &&
            panel.Children.OfType<ItemsControl>().Count() == 2);
        overview?.ScrollToBottom();
        await Capture("02-highlights");
        if (stage5)
        {
            VerifyCompressionIsHidden();
            model.Tab = 2;
            await Capture("03-recommendations");
            VerifyCompressionIsHidden();
            model.Tab = 1;
            model.Search = "Fixture";
            model.Selected = model.CurrentRows.First(row => row.Sample.Id == samples[0].Id);
            model.MayAct = model.MayClose = true;
            model.ActionHint = "";
            await Capture("04-eligible");
            model.Search = "Fixture Security";
            model.Selected = model.CurrentRows.First(row => row.Sample.Protection == ProcessProtection.Protected);
            await Capture("05-protected");
            await Dialog("06-confirm-process", "Terminate", ProcessMonitorViewModel.ConfirmationText(
                new(ProcessAction.Terminate, samples[0].Id, [samples[0]])));
            await Dialog("07-confirm-tree", "Tree", ProcessMonitorViewModel.ConfirmationText(
                new(ProcessAction.Tree, samples[0].Id, [samples[1], samples[0]])));
            model.Search = "Memory Compression";
            await Capture("08-memory-compression-search");
            VerifyCompressionIsHidden();
            bindingLog.Flush();
            System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingLog);
            return;
        }
        model.Tab = 1;
        await model.WaitForIconsAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await Capture("03-list");
        model.Search = "Fixture Studio";
        await Capture("04-search");
        model.Search = "";
        model.Filter = 4;
        await Capture("05-protected-filter");
        model.Filter = 0;
        model.Rows.SortDescriptions.Add(new(nameof(ProcessRow.Cpu), System.ComponentModel.ListSortDirection.Descending));
        await Capture("06-sorted");
        model.Layout = 1;
        await Capture("07-app-groups");
        model.ExpandedNodes.Add(samples[0].Id);
        model.Layout = 2;
        await Capture("08-tree");
        model.Layout = 0;
        var details = Find<Expander>(window, element => element.Name == "DetailsPanel")!;
        details.IsExpanded = true;
        model.Selected = model.CurrentRows.First(row => row.Sample.Id == samples[0].Id);
        await Capture("09-details");
        model.Selected = model.CurrentRows.First(row => row.Sample.Protection == ProcessProtection.Protected);
        await Capture("10-protected");
        model.Selected = model.CurrentRows.First(row => row.Sample.Path is null && row.Sample.Protection == ProcessProtection.Candidate);
        await Capture("11-unknown");
        model.ActionStatus = ProcessMonitorViewModel.L("Outcome.Blocked");
        model.ActionGlyph = "\uE72E";
        await Capture("12-blocked");
        model.Selected = model.CurrentRows.First(row => row.Sample.Id == samples[0].Id);
        model.ActionStatus = ProcessMonitorViewModel.L("Outcome.Partial");
        model.ActionGlyph = "\uE7BA";
        model.ActionDetail = ProcessMonitorViewModel.L("Results.Header") + "\n" +
            $"Fixture Studio.exe (PID {samples[1].Id.Pid}) — {ProcessMonitorViewModel.L("Outcome.Terminated")}\n" +
            $"Fixture Studio.exe (PID {samples[0].Id.Pid}) — {ProcessMonitorViewModel.L("Outcome.Skipped")}";
        await Capture("12b-partial-results");
        var advanced = Find<Expander>(window, element => element != details && element.Header is string text &&
            text == LocalizationService.Current["ProcessMonitor.Details.Advanced"]);
        if (advanced is not null) advanced.IsExpanded = true;
        await Capture("12c-details-advanced");
        if (advanced is not null) advanced.IsExpanded = false;
        model.ActionDetail = "";
        model.ActionStatus = "";
        model.ActionGlyph = "";
        model.Tab = 2;
        await Capture("13-recommendations");
        await vm.History.Storage.AddRangeAsync([
            FixtureAction("Fixture Studio.exe (PID 50000)", "Tree", "Partial", HistoryStatus.Interrupted),
            FixtureAction("Fixture Studio.exe (PID 50001)", "Tree", "Terminated", HistoryStatus.Success),
            FixtureAction("Fixture Studio.exe (PID 50000)", "Tree", "AccessDenied", HistoryStatus.Failure)]);
        model.Tab = 3;
        await Settle(100);
        await Capture("14-history-partial");
        model.Tab = 1;
        await Dialog("15-confirm-process", "Terminate", ProcessMonitorViewModel.ConfirmationText(
            new(ProcessAction.Terminate, samples[0].Id, [samples[0]])));
        await Dialog("16-confirm-tree", "Tree", ProcessMonitorViewModel.ConfirmationText(
            new(ProcessAction.Tree, samples[0].Id, [samples[1], samples[0]])));
        model.ApplySensor(new(now.AddMinutes(1), [], []));
        model.Apply(new(now.AddMinutes(1), 1000, samples.Select(p => p with { Cpu = null, Gpu = null }).ToArray(), true));
        model.Tab = 0;
        model.MonitorState = 3;
        await Capture("17-unavailable");
        model.MonitorState = 2;
        await Capture("18-updating");
        model.MonitorState = 1;
        await Capture("19-paused");
        // The live pill is forced here: a real live session would replace the fixture rows with this machine's processes.
        model.MonitorState = 0;
        await Capture("20-live-state-forced");
        bindingLog.Flush();
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingLog);
        File.WriteAllText(Path.Combine(directory, tag + "-fixture.txt"),
            "Synthetic samples and SQLite action results. The capture does not send process actions.");

        void VerifyCompressionIsHidden()
        {
            if (model.CurrentRows.Any(row => row.Sample.IsMemoryCompression) ||
                model.Highlights.Concat(model.Recommendations).Any(card => card.Row?.Sample.IsMemoryCompression == true) ||
                !model.Metrics[1].Available)
                throw new InvalidOperationException("Memory Compression escaped process presentation filtering or RAM is unavailable.");
        }

        HistoryRecord FixtureAction(string target, string action, string result, HistoryStatus status) => new()
        {
            Type = HistoryType.ProcessMonitor, Target = target, Status = status,
            Details = LocalizationService.Source("ProcessMonitor.Action." + action),
            Message = LocalizationService.Source("ProcessMonitor.Outcome." + result)
        };

        async Task Dialog(string file, string action, string targets)
        {
            var key = "ProcessMonitor.Action." + action;
            var dialog = LocalizedDialog.CreateConfirmation(window, LocalizationService.Current[key], targets, key);
            dialog.ShowActivated = false;
            dialog.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Shot((FrameworkElement)VisualTreeHelper.GetChild(dialog, 0), Path.Combine(directory, $"{tag}-{file}.png"), scale);
            }
            finally { dialog.Close(); }
        }

        async Task Capture(string label)
        {
            await Settle(100);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Shot((FrameworkElement)VisualTreeHelper.GetChild(window, 0), Path.Combine(directory, $"{tag}-{label}.png"), scale);
        }

        void Navigate(ViewModelBase target) => vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, target)).IsSelected = true;
    }

    private static HardwareReading Read(string id, string key, double value, string unit, DateTimeOffset at) =>
        HardwareReading.Create(id, LocalizationService.Source(key), value, "fixture", at, unit);

    private static MonitorSample[] FixtureProcessRows(int count)
    {
        var created = DateTimeOffset.UtcNow.AddHours(-1).ToFileTime();
        return Enumerable.Range(0, count).Select(i =>
            new MonitorSample(new(50000 + i, created + i), i is > 0 and < 4 ? 50000 : 0,
                i < 4 ? "Fixture Studio.exe" : i == 4 ? "Fixture Security.exe" : $"Utility {i:D4}.exe",
                i < 4 && !Args.ContainsKey("rc22-process-profile")
                    ? Path.Combine(AppContext.BaseDirectory, "WinCoreManager.exe")
                    : i < 4 ? @"C:\Fixture\Studio.exe" : null, 1, 10 + i % 3, 44, (ulong)(90 + i % 200) << 20,
                (ulong)(120 + i % 70) << 20, null, null, null, i == 9 ? false : i < 4 ? true : null,
                i == 4 ? ProcessProtection.Protected : ProcessProtection.Candidate)
            {
                Cpu = i == 0 ? 26.5 : i % 5, ReadRate = 2048 * i, WriteRate = 1024 * i,
                Gpu = i == 0 ? 12 : null, Owner = "fixture"
            }).ToArray();
    }

    private static T? Find<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
        if (root is T element && predicate(element)) return element;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Find(VisualTreeHelper.GetChild(root, i), predicate) is { } child) return child;
        return null;
    }

    private static int CountRows(DependencyObject root)
    {
        if (root is DataGridRow) return 1;
        var count = 0;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) count += CountRows(VisualTreeHelper.GetChild(root, i));
        return count;
    }
}
