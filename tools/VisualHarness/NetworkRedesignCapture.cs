using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// Uso: VisualHarness --network-redesign --out <pasta> [--size 1160x760] [--variants] [--no-metrics]
// Capturas e medições das três abas de Rede e Internet, somente com dados simulados.
internal static partial class Program
{
    private static async Task CaptureNetworkRedesignAsync(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        Directory.CreateDirectory(directory);
        var loc = LocalizationService.Current;
        var network = vm.Network!;
        var scanner = network.Scanner;
        var dns = network.DnsBenchmark!;
        var diagnostics = network.Diagnostics!;
        var root = (FrameworkElement)window.Content;
        var metrics = new SortedDictionary<string, object>(StringComparer.Ordinal);

        loc.Apply(Args.GetValueOrDefault("language") == "en-US" ? LocalizationService.English : LocalizationService.Portuguese);
        ApplyTheme("Dark");

        async Task<double> TimeAsync(Action action)
        {
            var clock = Stopwatch.StartNew();
            action();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            return Math.Round(clock.Elapsed.TotalMilliseconds, 1);
        }
        void Go(object page) => vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
        static double Median(List<double> values) => values.Order().ElementAt(values.Count / 2);

        await Settle(800);
        var home = vm.NavItems[0].ViewModel;
        metrics["open.first_ms"] = await TimeAsync(() => Go(network));
        await Settle(600);
        var repeats = new List<double>();
        for (var i = 0; i < 12; i++)
        {
            Go(home);
            await Settle(120);
            repeats.Add(await TimeAsync(() => Go(network)));
            await Settle(120);
        }
        metrics["open.again_median_ms"] = Median(repeats);
        await Settle(400);
        var page = Descendant<NetworkPage>(window);

        string[] tabs = ["scanner", "dns", "diagnostics"];
        for (var tab = 1; tab < 3; tab++)
        {
            var index = tab;
            metrics[$"tab.{tabs[tab]}.first_ms"] = await TimeAsync(() => network.SelectedTab = index);
            await Settle(250);
        }
        for (var tab = 0; tab < 3; tab++)
        {
            var times = new List<double>();
            for (var i = 0; i < 9; i++)
            {
                network.SelectedTab = (tab + 1) % 3;
                await Settle(60);
                var index = tab;
                times.Add(await TimeAsync(() => network.SelectedTab = index));
            }
            metrics[$"tab.{tabs[tab]}.again_median_ms"] = Median(times);
            await Settle(200);
            metrics[$"tab.{tabs[tab]}.visuals_initial"] = CountVisuals(page);
        }

        async Task ShotAsync(string name)
        {
            await Settle(350);
            Shot(root, Path.Combine(directory, name + ".png"), scale);
        }

        network.SelectedTab = 0;
        await ShotAsync("scanner-inicial");
        network.SelectedTab = 1;
        await ShotAsync("dns-inicial");
        network.SelectedTab = 2;
        diagnostics.SelectedAdapter = diagnostics.Adapters.First(choice => choice.Adapter.Id == "sim-eth");
        await ShotAsync("diagnostico-inicial");

        // Resultados
        network.SelectedTab = 0;
        FillSimulatedScan(scanner);
        await ShotAsync("scanner");
        metrics["tab.scanner.visuals_results"] = CountVisuals(page);

        network.SelectedTab = 1;
        _dnsTransportFixture!.Mode = SimulationMode.CompletedMixed;
        dns.SelectedMode = DnsBenchmarkMode.Quick;
        await dns.StartBenchmarkCommand.ExecuteAsync(null);
        dns.ResultSubTabIndex = 0;
        ((Expander)page.FindName("DnsConfigExpander")).IsExpanded = false;
        await ShotAsync("dns");
        metrics["tab.dns.visuals_results"] = CountVisuals(page);

        network.SelectedTab = 2;
        diagnostics.LoadHistoryRun(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, loc.Culture));
        await Settle(150);
        ((ScrollViewer)page.FindName("DiagnosticsScrollViewer")).ScrollToTop();
        await ShotAsync("diagnostico");
        metrics["tab.diagnostics.visuals_results"] = CountVisuals(page);

        if (!Args.ContainsKey("no-metrics"))
        {
            // Lista grande: 254 endereços simulados, filtro "Todos".
            network.SelectedTab = 0;
            await Settle(250);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var rows = (System.Collections.IList)typeof(NetworkScannerViewModel).GetField("_allRows", flags)!.GetValue(scanner)!;
            rows.Clear();
            FillSimulatedScan(scanner, sparse: true);
            var all = scanner.FilterOptions.ToList().FindIndex(option => option.Filter == NetworkFilter.All);
            metrics["list254.show_all_ms"] = await TimeAsync(() => scanner.FilterIndex = all);
            await Settle(300);
            var grid = (DataGrid)page.FindName("DeviceGrid");
            metrics["list254.items"] = grid.Items.Count;
            metrics["list254.realized_rows"] = VisualChildren<DataGridRow>(grid).Count();

            // Atualizações sem mudança: o mesmo conteúdo reaplicado 50 vezes, como nos flushes de progresso.
            var resets = 0;
            void CountReset(object? sender, NotifyCollectionChangedEventArgs e) => resets++;
            scanner.Rows.CollectionChanged += CountReset;
            var apply = typeof(NetworkScannerViewModel).GetMethod("ApplyView", flags)!;
            metrics["list254.refresh50_ms"] = await TimeAsync(() =>
            {
                for (var i = 0; i < 50; i++)
                {
                    apply.Invoke(scanner, null);
                    window.UpdateLayout();
                }
            });
            scanner.Rows.CollectionChanged -= CountReset;
            metrics["list254.refresh50_resets"] = resets;
            scanner.FilterIndex = (int)NetworkFilter.Relevant;
        }

        if (Args.ContainsKey("variants"))
        {
            async Task VariantAsync(string prefix)
            {
                for (var tab = 0; tab < 3; tab++)
                {
                    network.SelectedTab = tab;
                    await ShotAsync($"{prefix}-{tabs[tab]}");
                }
            }
            foreach (var (name, theme, contrast, language) in new[]
                     {
                         ("claro-pt", AppTheme.Light, false, LocalizationService.Portuguese),
                         ("fullwhite-en", AppTheme.FullWhite, false, LocalizationService.English),
                         ("fullblack-es", AppTheme.FullBlack, false, LocalizationService.Spanish),
                         ("altocontraste-pt", AppTheme.Dark, true, LocalizationService.Portuguese),
                     })
            {
                loc.Apply(language);
                ThemeResources.Install(Application.Current.Resources, theme, highContrast: contrast);
                await VariantAsync(name);
            }
            loc.Apply(LocalizationService.Portuguese);
            ApplyTheme("Dark");

            // Aparência durante a execução: só o estado exibido é simulado, nenhuma operação é iniciada.
            scanner.IsScanning = true;
            scanner.Progress = 42;
            dns.IsRunning = true;
            dns.ProgressPercent = 55;
            dns.StatusTone = "Info";
            diagnostics.IsRunning = true;
            diagnostics.IsConnectivityRunning = true;
            diagnostics.ConnectivityProgress = 60;
            await VariantAsync("executando");
            scanner.IsScanning = false;
            dns.IsRunning = false;
            diagnostics.IsConnectivityRunning = false;
            diagnostics.IsRunning = false;
        }

        File.WriteAllText(Path.Combine(directory, "metrics.json"),
            JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static int CountVisuals(DependencyObject node)
    {
        var total = 1;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            total += CountVisuals(VisualTreeHelper.GetChild(node, i));
        return total;
    }
}
