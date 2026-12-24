using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class MemoryOptimizationTests
{
    [Fact]
    public void OuiVendorDatabase_deduplicates_repeated_vendor_names_and_resolves_default_entries()
    {
        var parsed = OuiVendorDatabase.Parse(
        [
            "00:11:22\tContoso Corp",
            "00:33:44\tContoso Corp",
            "00:55:66\tFabrikam Ltd"
        ]);

        var first = parsed.Lookup([0x00, 0x11, 0x22, 0x01, 0x02, 0x03]);
        var second = parsed.Lookup([0x00, 0x33, 0x44, 0x01, 0x02, 0x03]);
        Assert.Equal("Contoso Corp", first);
        Assert.Same(first, second);
        Assert.Equal("Fabrikam Ltd", parsed.Lookup([0x00, 0x55, 0x66, 0xAA, 0xBB, 0xCC]));

        var embedded = OuiVendorDatabase.CreateDefault();
        Assert.True(embedded.Count > 10_000);
    }

    [Fact]
    public void Icons_resource_dictionary_bounds_bitmap_decode_width()
    {
        // Uri knows the pack scheme only after this class was used; without it the test depends on another one having started WPF.
        Assert.Equal("pack", System.IO.Packaging.PackUriHelper.UriSchemePack);
        var uri = new Uri("pack://application:,,,/WinCoreManager;component/Themes/Icons.xaml", UriKind.Absolute);
        var dictionary = new ResourceDictionary { Source = uri };
        var bitmaps = dictionary.Values.OfType<BitmapImage>().ToArray();
        Assert.NotEmpty(bitmaps);
        Assert.All(bitmaps, bitmap => Assert.InRange(bitmap.DecodePixelWidth, 1, 128));
    }

    [Fact]
    public void ProcessInventory_reuses_static_identity_across_frames_without_changing_readings()
    {
        var inventory = new WindowsProcessInventory();
        var first = inventory.Read(CancellationToken.None, includeWindows: false);
        var second = inventory.Read(CancellationToken.None, includeWindows: false);
        Assert.True(first.Complete);
        Assert.True(second.Complete);

        var self1 = Assert.Single(first.Samples, sample => sample.Id.Pid == Environment.ProcessId);
        var self2 = Assert.Single(second.Samples, sample => sample.Id.Pid == Environment.ProcessId);
        Assert.Equal(self1.Id, self2.Id);
        Assert.Equal(self1.Path, self2.Path);
        Assert.Equal(self1.Owner, self2.Owner);
        Assert.Equal(self1.Session, self2.Session);
        Assert.True(self2.PrivateWorkingSet is > 0);
        Assert.True(self2.WorkingSet >= self2.PrivateWorkingSet);
    }

    [Fact]
    public Task NetworkPage_detaches_callbacks_and_is_collectible_when_datacontext_changes_before_unload() =>
        WpfTestThread.Run(async () =>
        {
            var gate = new NetworkOperationGate();
            var adapterCatalog = new NetworkAdapterCatalogService(new SystemNetworkAdapterProvider());
            var socketGate = new NetworkSocketGate(4);
            var watcher = new SystemNetworkChangeWatcher();
            var neighbor = new NeighborTableService(new WindowsNeighborNativeApi());
            var discovery = new NetworkDiscoveryService(neighbor, new SystemHostPingProbe(), new SystemTcpProbe(),
                new LocalHostnameResolver(), OuiVendorDatabase.CreateEmpty(), socketGate, watcher);
            var tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wincore-memopt-" + Guid.NewGuid().ToString("N")[..8]);
            System.IO.Directory.CreateDirectory(tempRoot);
            try
            {
                var scanner = new NetworkScannerViewModel(adapterCatalog, discovery, neighbor, gate,
                    new NetworkHistoryStore(System.IO.Path.Combine(tempRoot, "scans.json")));
                var dnsCatalog = new DnsCatalog();
                var dns = new DnsBenchmarkViewModel(dnsCatalog, new DnsBenchmarkPlanner(dnsCatalog, adapterCatalog),
                    new DnsBenchmarkEngine(gate, socketGate, new DnsTransportFactory(), watcher),
                    adapterCatalog, gate,
                    new DnsBenchmarkHistoryStore(System.IO.Path.Combine(tempRoot, "dns.json")),
                    new DnsBenchmarkReportStore(tempRoot));
                var diag = new NetworkDiagnosticViewModel(adapterCatalog,
                    new SystemNetworkAdapterDetailProvider(),
                    new ConnectivityDiagnosticEngine(gate, new SystemHostPingProbe(), new SystemTcpProbe(),
                        new SystemExternalHttpsProbe(), new SystemDnsResolutionProbe(), watcher, socketGate, SystemDiagnosticClock.Instance),
                    new StabilityMonitorEngine(gate, new SystemHostPingProbe(), watcher, socketGate, SystemDiagnosticClock.Instance),
                    new TracerouteEngine(gate, new SystemTracerouteProbe(), new SystemTracerouteTargetResolver(), SystemDiagnosticClock.Instance),
                    new NetworkDiagnosticHistoryStore(System.IO.Path.Combine(tempRoot, "diag.json")),
                    gate);
                var networkVm = new NetworkViewModel(scanner, dns, diag);

                var references = new List<WeakReference>();
                for (var cycle = 0; cycle < 3; cycle++)
                {
                    references.Add(MountAndUnloadNetworkPage(networkVm));
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);

                    Assert.Null(scanner.PickSavePath);
                    Assert.Null(scanner.CopyText);
                    Assert.Null(scanner.Confirm);
                    Assert.Null(scanner.LaunchUri);
                    Assert.Null(dns.PickSavePath);
                    Assert.Null(dns.CopyText);
                    Assert.Null(dns.Confirm);
                    Assert.Null(dns.OpenCandidateSelector);
                    Assert.Null(dns.OpenHistory);
                    Assert.Null(dns.ShowAllProviders);
                    Assert.Null(diag.PickSavePath);
                    Assert.Null(diag.CopyText);
                    Assert.Null(diag.Confirm);
                    Assert.Null(diag.LaunchUri);
                    Assert.Null(diag.OpenHistory);
                }

                for (var pass = 0; pass < 4 && (references[0].IsAlive || references[1].IsAlive); pass++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                }

                // Earlier cycles must be collected (no unbounded retention across repeated navigations).
                // WPF can briefly hold one transient reference to the most recently closed DataGrid/TabControl window.
                Assert.False(references[0].IsAlive, "First NetworkPage remained rooted after subsequent navigations.");
                Assert.False(references[1].IsAlive, "Second NetworkPage remained rooted after subsequent navigations.");
            }
            finally
            {
                try { System.IO.Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        });

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference MountAndUnloadNetworkPage(NetworkViewModel networkVm)
    {
        var window = new Window { Width = 960, Height = 640, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        try
        {
            var page = new NetworkPage { DataContext = networkVm };
            window.Content = page;
            window.UpdateLayout();
            // Simulate MainWindow navigation: DataContext is replaced before Unloaded runs.
            page.DataContext = null;
            window.Content = new TextBlock { Text = "next" };
            window.UpdateLayout();
            return new WeakReference(page);
        }
        finally
        {
            window.Content = null;
            window.Close();
        }
    }
}
