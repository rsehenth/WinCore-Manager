using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.Models;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using MonitorSample = WinCoreManager.Services.ProcessMonitor.ProcessSample;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureStableEtapa03Etapa04Async(MainWindow window, MainViewModel vm, string directory, string tag, double scale)
    {
        var monitor = vm.ProcessMonitor;
        monitor.Paused = true;
        Navigate(monitor);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        monitor.SetActive(false);
        monitor.Paused = false;
        var samples = FixtureProcessRows(80);
        var now = DateTimeOffset.UtcNow;
        for (var i = 4; i >= 0; i--)
        {
            var at = now.AddSeconds(-i);
            monitor.ApplySensor(new(at, [], [])
            {
                Memory = new(new(32UL << 30, 3UL << 30, 91), at),
                ProcessGpu = new(at, new Dictionary<int, double> { [samples[0].Id.Pid] = 42 },
                    new Dictionary<int, ProcessGpuMemory> { [samples[0].Id.Pid] = new(224UL << 20, 32UL << 20) }),
            });
            monitor.Apply(new(at, i, samples, true));
        }
        monitor.Tab = 1;
        await Settle(150);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        var details = Find<Expander>(window, element => element.Name == "DetailsPanel");
        if (details is null) throw new InvalidOperationException("DetailsPanel was not found.");
        var first = monitor.CurrentRows.First(row => row.Sample.Id == samples[0].Id);
        monitor.Selected = first;
        details.IsExpanded = false;
        await Settle(150);
        Shot((FrameworkElement)VisualTreeHelper.GetChild(window, 0), Path.Combine(directory, $"{tag}-processos-ram-recolhido.png"), scale);
        details.IsExpanded = true;
        await Settle(150);
        Shot((FrameworkElement)VisualTreeHelper.GetChild(window, 0), Path.Combine(directory, $"{tag}-processos-ram-expandido.png"), scale);

        var app = vm.Essentials;
        var hub = app.AppHub ?? throw new InvalidOperationException("AppHub is not available.");
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, app)).IsSelected = true;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (app.OpenAppCenterCommand.ExecutionTask is { } opening) await opening;
        app.AppInstallationHistory = [];
        hub.SelectedTab = 3;
        await Settle(250);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        Shot((FrameworkElement)VisualTreeHelper.GetChild(window, 0), Path.Combine(directory, $"{tag}-historico-vazio.png"), scale);
        app.AppInstallationHistory =
        [
            History("Rufus", "Rufus.Rufus", HistoryStatus.Success, "Installed", "4.16", null),
            History("VLC media player", "VideoLAN.VLC", HistoryStatus.Success, "Installed", "3.0.24", null),
            History("HandBrake", "HandBrake.HandBrake", HistoryStatus.Failure, "Failed", "", 1),
        ];
        await Settle(150);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        Shot((FrameworkElement)VisualTreeHelper.GetChild(window, 0), Path.Combine(directory, $"{tag}-historico-preenchido.png"), scale);

        void Navigate(ViewModelBase target) => vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, target)).IsSelected = true;

        HistoryRecord History(string name, string target, HistoryStatus status, string message, string version, int? exitCode) => new()
        {
            Type = HistoryType.AppInstall,
            Target = target,
            Details = name,
            Status = status,
            Message = message,
            VersionTo = version,
            ExitCode = exitCode,
            Timestamp = new DateTimeOffset(2026, 12, 14, 10, 30, 0, TimeSpan.FromHours(-3)),
        };
    }
}
