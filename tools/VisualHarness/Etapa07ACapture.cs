using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureEtapa07AAsync(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        var loc = LocalizationService.Current;
        loc.Apply(LocalizationService.Portuguese);
        ApplyTheme("Dark");
        var network = vm.Network!;
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, network)).IsSelected = true;
        var root = (FrameworkElement)window.Content;
        var compact = window.Width < 1000;
        var variant = compact ? "compacta" : "maximizada";
        if (!compact)
            window.WindowState = WindowState.Maximized;
        else
            vm.IsSidebarCollapsed = true;
        await Settle(400);
        var page = Descendant<NetworkPage>(window);

        T Find<T>(string name) where T : FrameworkElement => (T)page.FindName(name);
        async Task SaveAsync(string name)
        {
            await Settle(300);
            Shot(root, Path.Combine(directory, $"{variant}-{name}.png"), scale);
        }
        async Task ScrollAsync(string scrollName, string targetName)
        {
            var scroll = Find<ScrollViewer>(scrollName);
            var target = Find<FrameworkElement>(targetName);
            scroll.ScrollToVerticalOffset(target.TransformToAncestor((Visual)scroll.Content).Transform(new Point()).Y);
            await Settle(250);
        }

        network.SelectedTab = 0;
        FillSimulatedScan(network.Scanner, sparse: true);
        await SaveAsync("scanner");
        var scannerGrid = Find<DataGrid>("DeviceGrid");
        if (scannerGrid.Items.Count != 6 || scannerGrid.ActualWidth < 420 || scannerGrid.ActualHeight < 145)
            throw new InvalidOperationException("Scanner results did not use the available area.");
        if (compact)
        {
            await ScrollAsync("ScannerScroll", "DeviceGrid");
            await SaveAsync("scanner-tabela");
        }

        network.SelectedTab = 1;
        var dns = network.DnsBenchmark!;
        _dnsTransportFixture!.EnableIpv6 = true;
        await dns.StartBenchmarkCommand.ExecuteAsync(null);
        if (dns.WindowsChoices.Count(choice => choice.CanCopy) != 2)
            throw new InvalidOperationException("Both address families must produce an official pair in the fixture.");
        await SaveAsync("dns");
        var copy = Find<FrameworkElement>("DnsRecommendationsSection");
        var buttons = VisualChildren<Button>(copy).Where(button => button.CommandParameter is DnsRecommendedServerOption).ToArray();
        if (buttons.Length != 10 || buttons.Any(button => button.Command?.CanExecute(button.CommandParameter) != true))
            throw new InvalidOperationException("Manual DNS copy buttons are not bound.");
        Find<Expander>("DnsAdvancedExpander").IsExpanded = true;
        dns.ResultSubTabIndex = 1;
        dns.ShowAllCandidates = true;
        await Settle(350);
        await ScrollAsync("DnsScroll", "DnsResultsGrid");
        await SaveAsync("dns-tabela");
        var dnsGrid = Find<DataGrid>("DnsResultsGrid");
        if (dnsGrid.ActualWidth < 420 || dnsGrid.ActualHeight < 180 || dnsGrid.Items.Count < 30)
            throw new InvalidOperationException("DNS table unexpectedly collapsed or clipped.");

        network.SelectedTab = 2;
        network.Diagnostics!.LoadHistoryRun(Stage05ESnapshot.Build(Stage05ESimulatedData.Ethernet(), false, loc.Culture));
        await SaveAsync("conexao");
        await ScrollAsync("DiagnosticsScrollViewer", "DiagnosticsTracerouteSection");
        await SaveAsync("traceroute");
    }

    private static IEnumerable<T> VisualChildren<T>(DependencyObject node) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
        {
            var child = VisualTreeHelper.GetChild(node, index);
            if (child is T match)
                yield return match;
            foreach (var descendant in VisualChildren<T>(child))
                yield return descendant;
        }
    }
}
