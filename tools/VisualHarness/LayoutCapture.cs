using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.ViewModels;

namespace VisualHarness;

// Every page of the side menu, over fictitious data, in the window sizes that matter to the layout.
// Usage: VisualHarness --layout --language pt-BR --theme Light --out <folder> [--sizes 860x640,1280x820,2560x1400] [--only maintenance,network]
//        [--collapsed] [--high-contrast] [--scale 1.25] [--perf]
internal static partial class Program
{
    private static void ConfigureLayoutCapture(IServiceCollection services)
    {
        ConfigureEtapa06EDesign(services);
        ConfigureFixMyPcPage(services);
        ConfigureNebula(services);
        ConfigureReadmeCapture(services);
        ConfigureGamingBoost(services);
        ConfigureWindowsSettingsFixtures(services);
    }

    private static async Task CaptureLayoutAsync(MainWindow window, MainViewModel model, string output, double scale)
    {
        Directory.CreateDirectory(output);
        var root = (FrameworkElement)window.Content;
        var only = Args.TryGetValue("only", out var list) ? list.Split(',').ToHashSet() : null;
        var sizes = Args.GetValueOrDefault("sizes", "860x640,1280x820,2560x1400").Split(',')
            .Select(size => size.Split('x').Select(part => double.Parse(part, CultureInfo.InvariantCulture)).ToArray()).ToArray();
        var games = Directory.CreateTempSubdirectory("WinCoreLayoutCapture-").FullName;
        model.IsSidebarCollapsed = Args.ContainsKey("collapsed");
        model.Dashboard.SystemVolume = () => (999_200_000_000, 618_400_000_000, "C:");
        model.Settings.Preferences!.Settings.DiagnosticsIntroShown = true;
        PrepareReadmeBenchmark(model.Benchmark!);
        await model.Updates.RefreshCommand.ExecuteAsync(null);

        void Go(ViewModelBase page)
        {
            if (page == model.About) model.AboutNavItem.IsSelected = true;
            else model.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
        }

        var pages = new List<(string Name, ViewModelBase Page, Func<Task> Open)>();
        void Add(string name, ViewModelBase page, Func<Task>? open = null) => pages.Add((name, page, open ?? (() => Task.CompletedTask)));
        Func<Task> Do(Action action) => () => { action(); return Task.CompletedTask; };

        Add("dashboard", model.Dashboard, Do(() => model.Sensors.SetActive(true)));
        var fix = model.FixMyPcPage!;
        foreach (var tab in Enum.GetValues<FixTab>()) Add("diagnosis-" + tab.ToString().ToLowerInvariant(), fix, Do(() => fix.SelectedTab = (int)tab));
        Add("my-computer", model.Hardware);
        Add("updates", model.Updates);
        Add("maintenance", model.Maintenance);
        Add("uninstaller", model.Uninstallers);
        Add("startup", model.Startup);
        Add("cleanup", model.Cleanup);
        foreach (var section in Enum.GetValues<WindowsSettingsSection>())
            Add("windows-" + section.ToString().ToLowerInvariant(), model.WindowsSettings, Do(() => model.WindowsSettings.Section = section));
        Add("sensors", model.Sensors, Do(() => model.Sensors.SetActive(true)));
        for (var tab = 0; tab < 4; tab++) { var index = tab; Add("processes-" + tab, model.ProcessMonitor, Do(() => model.ProcessMonitor.Tab = index)); }
        for (var tab = 0; tab < 7; tab++) { var index = tab; Add("benchmark-" + tab, model.Benchmark!, () => SelectLayoutTab(window, index)); }
        for (var tab = 0; tab < 6; tab++) { var index = tab; Add("gaming-" + tab, model.GamingBoost!, Do(() => model.GamingBoost!.SelectedTab = index)); }
        for (var tab = 0; tab < 3; tab++) { var index = tab; Add("network-" + tab, model.Network!, Do(() => model.Network!.SelectedTab = index)); }
        for (var tab = 0; tab < 4; tab++) { var index = tab; Add("apps-" + tab, model.Essentials, Do(() => model.Essentials.AppHub!.SelectedTab = index)); }
        foreach (var tab in Enum.GetValues<ToolsTab>()) Add("tools-" + tab.ToString().ToLowerInvariant(), model.Tools!, Do(() => model.Tools!.SelectedTab = (int)tab));
        Add("history", model.History);
        Add("settings", model.Settings);
        Add("about", model.About);

        async Task ResizeAsync(double width, double height)
        {
            // Windows may still be finishing the previous size, so the first request is not always the one that stays.
            for (var attempt = 0; attempt < 8 && (Math.Abs(root.ActualWidth - width) > 1 || Math.Abs(root.ActualHeight - height) > 1); attempt++)
            {
                window.Width += width - root.ActualWidth;
                window.Height += height - root.ActualHeight;
                await Settle(150);
            }
        }

        try
        {
            _gamingBoostSteam = FixtureSteam(Path.Combine(games, "steam"), 12);
            var measures = new List<string> { "size\tpage\tcontent-left\tcontent-right\tpage-width\twidest-text" };
            foreach (var size in sizes)
            {
                await ResizeAsync(size[0], size[1]);
                ViewModelBase? shown = null;
                foreach (var (name, page, open) in pages.Where(page => only is null || only.Any(part => page.Name.StartsWith(part, StringComparison.Ordinal))))
                {
                    await ResizeAsync(size[0], size[1]);
                    if (!ReferenceEquals(shown, page))
                    {
                        Go(page);
                        await Settle(500);
                        await FillLayoutPageAsync(model, page);
                        shown = page;
                    }
                    await open();
                    await Settle(700);
                    foreach (var scroll in Descendants<ScrollViewer>(window).Where(view => view.IsVisible)) scroll.ScrollToTop();
                    await Settle(150);
                    var tag = $"{root.ActualWidth:0}x{root.ActualHeight:0}";
                    Shot(root, Path.Combine(output, $"{tag}-{name}.png"), scale);
                    measures.Add($"{tag}\t{name}\t{MeasureLayout(window)}");
                }
            }
            File.WriteAllLines(Path.Combine(output, "medidas.tsv"), measures);
            if (Args.ContainsKey("perf")) await MeasureLayoutCostAsync(window, output, pages, Go, ResizeAsync);
        }
        finally { Directory.Delete(games, recursive: true); }
    }

    private static readonly HashSet<ViewModelBase> LayoutFilled = [];

    /// <summary>Puts the fictitious result in the pages that open empty. Each one runs once.</summary>
    private static async Task FillLayoutPageAsync(MainViewModel model, ViewModelBase page)
    {
        if (!LayoutFilled.Add(page)) return;
        if (page == model.FixMyPcPage)
        {
            FixBench.Facts = Showcase();
            FixBench.Hardware = (_, _, _) => Task.FromResult(FixBench.Facts!.Hardware!);
            await model.FixMyPcPage.AnalyzeCommand.ExecuteAsync(null);
        }
        else if (page == model.Cleanup && model.Cleanup.RefreshCommand.ExecutionTask is { } scan) await scan;
        else if (page == model.Benchmark && model.Benchmark.LoadCommand.ExecutionTask is { } load) await load;
        else if (page == model.Hardware && model.Hardware.RefreshCommand.ExecutionTask is { } read) await read;
        else if (page == model.Essentials) await model.Essentials.AppHub!.RefreshCommand.ExecuteAsync(null);
        else if (page == model.GamingBoost) await model.GamingBoost.RefreshCommand.ExecuteAsync(null);
        else if (page == model.ProcessMonitor)
            await CaptureReadmeProcesses(model, async (_, _, prepare) => { if (prepare is not null) await prepare(); }, _ => true, _ => { });
        else if (page == model.Network)
        {
            FillSimulatedScan(model.Network.Scanner);
            var dns = model.Network.DnsBenchmark!;
            dns.SelectedMode = DnsBenchmarkMode.Quick;
            await dns.StartBenchmarkCommand.ExecuteAsync(null);
            dns.ResultSubTabIndex = 0;
            model.Network.Diagnostics!.LoadHistoryRun(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, LocalizationService.Current.Culture));
        }
    }

    private static Task SelectLayoutTab(Window window, int index)
    {
        var tabs = Descendants<TabControl>(window).First(tabs => tabs.IsVisible);
        if (index < tabs.Items.Count) tabs.SelectedIndex = index;
        return Task.CompletedTask;
    }

    /// <summary>Where the words of the page start and end, from the right edge of the menu, and the widest line of text.</summary>
    private static string MeasureLayout(Window window)
    {
        var host = Descendants<ContentControl>(window).First(control => ReferenceEquals(control.Content, ((MainViewModel)window.DataContext).CurrentViewModel));
        var texts = Descendants<TextBlock>(host).Where(text => text.IsVisible && text.ActualWidth > 0 && !string.IsNullOrWhiteSpace(text.Text))
            .Select(text => (Left: text.TranslatePoint(default, host).X, Width: text.DesiredSize.Width - text.Margin.Left - text.Margin.Right)).ToArray();
        return texts.Length == 0 ? "-\t-\t-\t-" : string.Create(CultureInfo.InvariantCulture,
            $"{texts.Min(text => text.Left):0}\t{texts.Max(text => text.Left + text.Width):0}\t{host.ActualWidth:0}\t{texts.Max(text => text.Width):0}");
    }

    /// <summary>Interface cost only: opening each page again and laying it out for another window width.</summary>
    private static async Task MeasureLayoutCostAsync(MainWindow window, string output, List<(string Name, ViewModelBase Page, Func<Task> Open)> pages,
        Action<ViewModelBase> go, Func<double, double, Task> resize)
    {
        var lines = new List<string> { "page\topen-median-ms\tresize-median-ms\tresize-max-ms" };
        await resize(1280, 820);
        foreach (var group in pages.GroupBy(page => page.Page).Where(group => group.Key is not DashboardViewModel))
        {
            var (opens, resizes) = (new List<double>(), new List<double>());
            for (var pass = 0; pass < 7; pass++)
            {
                go(pages[0].Page);
                await Settle(200);
                var clock = Stopwatch.StartNew();
                go(group.Key);
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                opens.Add(clock.Elapsed.TotalMilliseconds);
                await Settle(200);
            }
            foreach (var width in new[] { 900d, 1000, 1160, 1300, 1500, 1700, 1900, 2100, 2300, 2500, 1280 })
            {
                var clock = Stopwatch.StartNew();
                window.Width = width;
                window.UpdateLayout();
                await Dispatcher.Yield(DispatcherPriority.Loaded);
                resizes.Add(clock.Elapsed.TotalMilliseconds);
                await Settle(60);
            }
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{group.First().Name.Split('-')[0]}\t{opens.Order().ElementAt(3):0.0}\t{resizes.Order().ElementAt(5):0.0}\t{resizes.Max():0.0}"));
        }
        go(pages[0].Page);
        await Settle(4000);
        var process = Process.GetCurrentProcess();
        var before = process.TotalProcessorTime;
        await Task.Delay(15000);
        process.Refresh();
        lines.Add($"idle CPU over 15 s\t{(process.TotalProcessorTime - before).TotalMilliseconds:0}");
        File.WriteAllLines(Path.Combine(output, "desempenho.tsv"), lines);
    }
}
