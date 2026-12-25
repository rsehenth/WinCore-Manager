using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureRc22WidgetAsync(MainWindow window, MainViewModel vm, string directory, string tag, double scale)
    {
        var sensors = (WidgetCaptureSensors)App.Services.GetRequiredService<ISensorScheduler>();

        void Capture(Window target, string label) =>
            Shot((FrameworkElement)VisualTreeHelper.GetChild(target, 0), Path.Combine(directory, $"{tag}-{label}.png"), scale);

        // Synthetic composition: the translucent WPF surfaces drawn over a plain colour. It is not a desktop observation.
        void CaptureOver(Window target, string label, Color backdrop) =>
            Shot((FrameworkElement)VisualTreeHelper.GetChild(target, 0), Path.Combine(directory, $"{tag}-{label}.png"), scale, new SolidColorBrush(backdrop));

        async Task CaptureDialog(string label, Func<ShutdownPlan>? collect = null)
        {
            var dialog = new ShutdownDialog(window, collect ?? window.CollectShutdownPlan, () => true) { ShowActivated = false };
            dialog.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Capture(dialog, label);
            }
            finally { dialog.Close(); }
        }

        void Look(Func<WinCoreManager.Models.WidgetLook, WinCoreManager.Models.WidgetLook> change)
        {
            vm.Settings.WidgetDraft = change(vm.Settings.WidgetDraft);
            vm.Settings.ApplyWidgetLookCommand.Execute(null);
        }

        async Task Navigate(ViewModelBase page)
        {
            vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }

        try
        {
            if (vm.Settings.Advanced?.CheckCommand.ExecutionTask is { } sensorCheck)
                await sensorCheck.WaitAsync(TimeSpan.FromSeconds(10));
            Capture(window, "01-main");
            await CaptureDialog("02-close");
            await Navigate(vm.Settings);
            Capture(window, "03-settings");
            // The customization panel previews a draft; nothing is applied here.
            var panel = Descendant<SettingsPage>(window).MonitoringWidgetSettings;
            foreach (var layout in Enum.GetValues<WinCoreManager.Models.WidgetLayout>())
            {
                vm.Settings.WidgetDraft = vm.Settings.WidgetDraft with { Layout = layout };
                await Settle(200);
                panel.BringIntoView();
                await Settle(300);
                Capture(window, $"03-widget-panel-{layout.ToString().ToLowerInvariant()}");
            }
            vm.Settings.DiscardWidgetLookCommand.Execute(null);
            vm.Settings.ToggleWidgetCommand.Execute(null);
            var widget = Application.Current.Windows.OfType<MonitoringWidget>().Single();
            await Settle(1500);
            Capture(widget, "04-widget-sampled");
            Look(look => look with { Opacity = 55 });
            await Settle(250);
            CaptureOver(widget, "07-widget-55-on-white", Colors.White);
            CaptureOver(widget, "08-widget-55-on-dark", Color.FromRgb(0x10, 0x10, 0x10));
            Look(look => look with { Opacity = 100 });
            await Settle(250);
            Capture(widget, "09-widget-100");
            Look(look => look with { Opacity = 90 });
            foreach (var layout in new[] { WinCoreManager.Models.WidgetLayout.Compact, WinCoreManager.Models.WidgetLayout.Orbit })
            {
                Look(look => look with { Layout = layout });
                await Settle(400);
                Capture(widget, $"13-widget-{layout.ToString().ToLowerInvariant()}");
                Look(look => look with { Size = 130, Color = WinCoreManager.Models.WidgetColor.Teal, Items = look.Items & ~WinCoreManager.Models.WidgetItems.Volume });
                await Settle(400);
                Capture(widget, $"14-widget-{layout.ToString().ToLowerInvariant()}-130-teal");
                vm.Settings.ResetWidgetAppearanceCommand.Execute(null);
            }
            sensors.Mode = CaptureMode.NoTemperature;
            await Settle(400);
            Capture(widget, "10-widget-no-temperature");
            sensors.Mode = CaptureMode.NoGpu;
            await Settle(400);
            Capture(widget, "11-widget-no-gpu");
            sensors.Mode = CaptureMode.LongValues;
            await Settle(400);
            Capture(widget, "12-widget-long-values");
            Look(look => look with { Opacity = 60 });
            sensors.Mode = CaptureMode.Empty;
            await Settle(250);
            Capture(widget, "05-widget-unavailable");
            vm.Settings.ToggleWidgetCommand.Execute(null);

            // The shutdown and S1 tests exercise real coordinator transitions with held tasks.
            // A fixed plan keeps this screenshot independent of the host's package-change state.
            var loc = LocalizationService.Current;
            var concurrent = new ShutdownPlan([
                new("updates.queue", "Message.Updates", loc.Format("Shutdown.OpUpdateItem", "Atlas Notes"),
                    ShutdownBehavior.CancelRequest, () => true),
                new("maintenance.tool", "Message.Maintenance", loc.Format("Shutdown.OpTool", "SFC /verifyonly"),
                    ShutdownBehavior.CancelRequest, () => true)
            ], "Fixture Player");
            await CaptureDialog("06-close-concurrent", () => concurrent);
            File.WriteAllText(Path.Combine(directory, $"{tag}-fixture.txt"),
                $"Synthetic sensor snapshots and shutdown plan. {loc.CultureName}. Window {window.Width}x{window.Height} DIP.{Environment.NewLine}" +
                $"Concurrent operations: {string.Join(", ", concurrent.Operations.Select(op => op.Id))}");
        }
        finally
        {
            vm.Settings.CloseWidget();
        }
    }

    private enum CaptureMode { Full, NoTemperature, NoGpu, LongValues, Empty }

    private sealed class WidgetCaptureSensors : ISensorScheduler
    {
        internal CaptureMode Mode { get; set; }

        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
        {
            int[] representativeLoads = [20, 40, 31, 80, 65, 62, 34, 28, 54, 42, 16, 18, 29];
            for (var index = 0; ; index++)
            {
                var now = DateTimeOffset.Now;
                var load = representativeLoads[index % representativeLoads.Length];
                var longNames = Mode == CaptureMode.LongValues;
                var cpu = new SensorGroup("cpu/system", "CPU",
                    [Reading("cpu/system", "Message.TotalUtilization", load, "%", "fixture", now)]);
                HardwareReading[] gpuReadings = Mode == CaptureMode.NoTemperature
                    ? [Reading("gpu/fixture", "Message.GPUUtilization", load / 2, "%", "fixture", now)]
                    : new[]
                    {
                        Reading("gpu/fixture", "Message.GPUUtilization", load / 2, "%", "fixture", now),
                        Reading("gpu/fixture", "Message.GPUTemperature", 49 + load % 5, "°C", "fixture", now)
                    };
                var gpu = new SensorGroup("gpu/fixture", longNames ? "NVIDIA GeForce RTX 5090 Laptop GPU with Max-Q Design" : "Example GPU 12 GB", gpuReadings);
                var thermal = new SensorGroup("cpu/temperature/fixture", longNames ? "CPU · AMD Ryzen Threadripper PRO 7995WX 96-Cores Processor" : "CPU · Example CPU 12-core",
                    [Reading("cpu/temperature/fixture", "CPU Package", 52 + load % 10, "°C", CpuTemperatureSensors.Source, now)]);
                SensorGroup[] groups = Mode switch
                {
                    CaptureMode.Empty => [],
                    CaptureMode.NoTemperature => new[] { cpu, gpu },
                    CaptureMode.NoGpu => [cpu, thermal],
                    _ => new[] { cpu, gpu, thermal }
                };
                yield return Mode == CaptureMode.Empty ? new(now, [], []) : new(now, groups, [])
                {
                    Memory = longNames ? new(new(512UL << 30, 498UL << 30, 97), now) : new(new(32UL << 30, 18UL << 30, 44), now),
                    WindowsVolume = longNames ? new("E:\\", 18000L << 30, 17900L << 30, now) : new("C:\\", 1000L << 30, 362L << 30, now)
                };
                await Task.Delay(80, token);
            }
        }

        private static HardwareReading Reading(string id, string key, double number, string unit, string source, DateTimeOffset now) =>
            HardwareReading.Create(id, key == "CPU Package" ? key : LocalizationService.Source(key), number, source, now, unit);
    }
}
