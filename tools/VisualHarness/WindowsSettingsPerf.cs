using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.ViewModels;

namespace VisualHarness;

internal static partial class Program
{
    // Usage: VisualHarness --windows-settings --perf --out <folder>. Fake providers, so this is interface cost only.
    private static async Task MeasureWindowsSettingsAsync(MainViewModel main, string directory)
    {
        Directory.CreateDirectory(directory);
        var lines = new List<string>();
        async Task Time(string name, Action open)
        {
            var watch = Stopwatch.StartNew();
            open();
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            lines.Add($"{name}\t{watch.ElapsedMilliseconds} ms");
            await Settle(1500);
        }

        var module = main.WindowsSettings;
        await Time("open module", () => main.NavItems.Single(item => item.ViewModel == module).IsSelected = true);
        foreach (var section in Enum.GetValues<WindowsSettingsSection>().Skip(1))
            await Time($"open {section}", () => module.Section = section);
        foreach (var section in Enum.GetValues<WindowsSettingsSection>())
            await Time($"reopen {section}", () => module.Section = section);
        module.Section = WindowsSettingsSection.Overview;
        await Settle(5000);
        var process = Process.GetCurrentProcess();
        var before = process.TotalProcessorTime;
        await Task.Delay(20000);
        process.Refresh();
        lines.Add($"idle CPU over 20 s\t{(process.TotalProcessorTime - before).TotalMilliseconds:0} ms");
        File.WriteAllLines(Path.Combine(directory, "desempenho.txt"), lines);
    }
}