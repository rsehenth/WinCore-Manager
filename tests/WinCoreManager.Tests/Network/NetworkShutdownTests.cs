using System.IO;
using System.Windows;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task Network_scan_is_cancelled_on_close_and_navigation_page_renders() => WpfTestThread.Run(async () =>
    {
        var providers = new FakeAdapterProvider { Items = [NetworkTestData.Adapter()] };
        var neighbors = new FakeNeighborProvider();
        var ping = new FakePingProbe
        {
            Handler = async (address, _, token) =>
            {
                if (address.ToString() == "192.168.1.1") return new PingProbeResult(true, 1);
                await Task.Delay(Timeout.Infinite, token);
                return new PingProbeResult(false, null);
            },
        };
        var scanner = new NetworkScannerViewModel(new NetworkAdapterCatalogService(providers),
            NetworkTestData.Discovery(neighbors, ping), neighbors, new NetworkOperationGate(), NetworkTestData.Store());
        scanner.RangeText = "192.168.1.1-192.168.1.3";
        var network = new NetworkViewModel(scanner);
        var main = new ScreenFixture().CreateMain(network: network);
        var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = 840, Height = 520 };
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        Task? scan = null;
        try
        {
            window.Show();
            var nav = Assert.Single(main.NavItems, item => ReferenceEquals(item.ViewModel, network));
            Assert.Equal(LocalizationService.Current["Navigation.NetworkInternet"], nav.Title);
            nav.IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Single(FindNetworkPages(window));

            scan = scanner.StartScanCommand.ExecuteAsync(null);
            while (!(scanner.IsScanning && scanner.Rows.Count >= 1)) await Task.Delay(15);
            ShutdownPlan? seen = null;
            window.ChooseCloseAction = plan => { seen = plan; return ShutdownPlan.CancelAndClose; };
            window.Close();

            Assert.NotNull(seen);
            var operation = Assert.Single(seen!.Operations);
            Assert.Equal("network.scan", operation.Id);
            Assert.Equal(LocalizationService.Current["Navigation.NetworkInternet"], operation.Module);
            Assert.Equal(ShutdownBehavior.Cancellable, operation.Behavior);
            Assert.True(operation.IsActive());
            await scan.WaitAsync(TimeSpan.FromSeconds(5));
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(scanner.IsScanning);
            Assert.Equal(ScanOutcome.Cancelled, scanner.LastOutcome);
        }
        finally
        {
            scanner.CancelCommand.Execute(null);
            if (scan is not null) await scan;
            if (window.IsVisible) window.Close();
        }
    });

    [Fact]
    public Task Network_sidebar_item_sits_directly_above_app_center_and_preserves_other_order() => WpfTestThread.Run(async () =>
    {
        var providers = new FakeAdapterProvider { Items = [NetworkTestData.Adapter()] };
        var neighbors = new FakeNeighborProvider();
        var ping = new FakePingProbe();
        var scanner = new NetworkScannerViewModel(new NetworkAdapterCatalogService(providers),
            NetworkTestData.Discovery(neighbors, ping), neighbors, new NetworkOperationGate(), NetworkTestData.Store());
        var network = new NetworkViewModel(scanner);
        var settings = new TestSettings();
        var benchmark = new BenchmarkViewModel(new Services.Benchmark.BenchmarkHistory(
            Path.Combine(settings.DataDirectory, "benchmarks.json")));
        var main = new ScreenFixture().CreateMain(benchmark: benchmark, network: network);
        var expected = new ViewModelBase[]
        {
            main.Dashboard, main.Hardware, main.Updates, main.Maintenance, main.Uninstallers, main.Startup,
            main.Cleanup, main.WindowsSettings, main.Sensors, main.ProcessMonitor, benchmark, network,
            main.Essentials, main.History, main.Settings,
        };
        Assert.Equal(expected, main.NavItems.Select(item => item.ViewModel));
        Assert.Equal(expected.Length, main.NavItems.Count);
        Assert.Equal(LocalizationService.Current["Navigation.NetworkInternet"],
            main.NavItems[Array.IndexOf(expected, network)].Title);

        main.NavItems[Array.IndexOf(expected, network)].IsSelected = true;
        Assert.Same(network, main.CurrentViewModel);
        main.NavItems[Array.IndexOf(expected, main.Essentials)].IsSelected = true;
        Assert.Same(main.Essentials, main.CurrentViewModel);
        await Task.CompletedTask;
    });

    private static IEnumerable<NetworkPage> FindNetworkPages(DependencyObject root)
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, index);
            if (child is NetworkPage page) yield return page;
            foreach (var nested in FindNetworkPages(child)) yield return nested;
        }
    }
}
