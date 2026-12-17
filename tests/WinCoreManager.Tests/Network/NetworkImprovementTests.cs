using System.IO;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using WinCoreManager.Tests.Network.Diagnostics;
using Xunit;

namespace WinCoreManager.Tests.Network;

public sealed class NetworkImprovementTests
{
    private sealed class Fixture : IDisposable
    {
        public DirectoryInfo TempDir { get; } = Directory.CreateTempSubdirectory("wincore-network-111-");
        public NetworkViewModel Network { get; }

        public Fixture()
        {
            var provider = new FakeAdapterProvider
            {
                Items = [NetworkTestData.Adapter(id: "eth", name: "Ethernet", ipv4: "192.168.1.10")],
            };
            var adapters = new NetworkAdapterCatalogService(provider);
            var gate = new NetworkOperationGate();
            var sockets = new NetworkSocketGate(4);
            var watcher = new FakeNetworkChangeWatcher();
            var scanner = new NetworkScannerViewModel(adapters, NetworkTestData.Discovery(new FakeNeighborProvider()),
                new FakeNeighborProvider(), gate, new NetworkHistoryStore(Path.Combine(TempDir.FullName, "scans.json")));
            var catalog = new DnsCatalog();
            var engine = new DnsBenchmarkEngine(gate, sockets, new ClosedTransportFactory(), watcher);
            var dns = new DnsBenchmarkViewModel(catalog, new DnsBenchmarkPlanner(catalog, adapters), engine, adapters, gate,
                new DnsBenchmarkHistoryStore(Path.Combine(TempDir.FullName, "dns.json")),
                new DnsBenchmarkReportStore(TempDir.FullName));
            var clock = new FakeDiagnosticClock();
            var connectivity = new ConnectivityDiagnosticEngine(gate, new FakePingProbe(), new FakeTcpProbe(),
                new FakeExternalHttpsProbe(), new FakeDnsResolutionProbe(), watcher, sockets, clock);
            var monitor = new StabilityMonitorEngine(gate, new FakePingProbe(), watcher, sockets, clock);
            var traceroute = new TracerouteEngine(gate, new FakeTracerouteProbe(), new FakeTracerouteResolver(), clock);
            var diagnostics = new NetworkDiagnosticViewModel(adapters, new FakeAdapterDetailProvider(), connectivity,
                monitor, traceroute, new NetworkDiagnosticHistoryStore(Path.Combine(TempDir.FullName, "diagnostics.json")));
            Network = new NetworkViewModel(scanner, dns, diagnostics);
        }

        public void Dispose()
        {
            try { TempDir.Delete(recursive: true); }
            catch (IOException) { }
        }

        private sealed class ClosedTransportFactory : IDnsTransportFactory
        {
            public IDnsTransport Open(DnsCandidate candidate) =>
                throw new InvalidOperationException("No DNS transport should be opened.");
        }
    }

    [Fact]
    public void Benchmark_network_section_points_to_external_services_without_internal_status()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WinCoreManager.sln")))
            directory = directory.Parent;
        var xaml = File.ReadAllText(Path.Combine(directory!.FullName, "src", "WinCoreManager", "Views", "BenchmarkPage.xaml"));
        Assert.DoesNotContain("Benchmark.Network.SharedStatus", xaml);
        Assert.DoesNotContain("Benchmark.Tab.Network", xaml);
        Assert.DoesNotContain("IsNetworkTestAvailable", xaml);
        foreach (var culture in new[]
                 {
                     System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                     System.Globalization.CultureInfo.GetCultureInfo("en-US"),
                     System.Globalization.CultureInfo.GetCultureInfo("es-ES"),
                 })
        {
            Assert.Null(LocalizationService.Resources.GetString("Benchmark.Network.SharedStatus", culture));
            var text = LocalizationService.Resources.GetString("Benchmark.Network.UseExternal", culture);
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.DoesNotContain("autoriza", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("authoriz", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public Task Network_page_descriptions_and_default_arrow_cursor_work_across_all_three_tabs() => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        using var fixture = new Fixture();
        var page = new NetworkPage { DataContext = fixture.Network };
        var window = new Window
        {
            Content = page, Width = 1024, Height = 760,
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            var tabs = Assert.IsType<TabControl>(page.FindName("NetworkTabs"));
            Assert.Equal(Cursors.Hand, Assert.IsType<TabItem>(tabs.Items[0]).Cursor);

            var scannerScroll = Assert.IsType<ScrollViewer>(page.FindName("ScannerScroll"));
            Assert.Equal(Cursors.Arrow, scannerScroll.Cursor);
            var scannerDescription = Assert.IsType<TextBlock>(page.FindName("ScannerDescriptionText"));
            Assert.Equal(loc["Network.Scanner.Description"], scannerDescription.Text);
            Assert.Equal(Cursors.Arrow, EffectiveCursor(scannerDescription));
            Assert.Equal(Cursors.Hand, EffectiveCursor(Assert.IsType<Button>(page.FindName("StartScanButton"))));
            Assert.Equal(Cursors.Hand, EffectiveCursor(Assert.IsType<ComboBox>(page.FindName("AdapterSelector"))));
            Assert.Equal(Cursors.IBeam, EffectiveCursor(Assert.IsType<TextBox>(page.FindName("RangeBox"))));
            Assert.Equal(Cursors.Arrow, EffectiveCursor(Assert.IsType<DataGrid>(page.FindName("DeviceGrid"))));

            fixture.Network.SelectedTab = 1;
            window.UpdateLayout();
            var dnsScroll = Assert.IsType<ScrollViewer>(page.FindName("DnsScroll"));
            Assert.Equal(Cursors.Arrow, dnsScroll.Cursor);
            var dnsDescription = Assert.IsType<TextBlock>(page.FindName("DnsDescriptionText"));
            Assert.Equal(loc["Network.Dns.Simple.Description"], dnsDescription.Text);
            Assert.Equal(Cursors.Arrow, EffectiveCursor(dnsDescription));
            Assert.Equal(Cursors.Hand, EffectiveCursor(Assert.IsType<RadioButton>(page.FindName("ModeQuickRadio"))));
            Assert.Equal(Cursors.Hand, EffectiveCursor(Assert.IsType<CheckBox>(page.FindName("ProtocolUdpCheck"))));
            var expander = Assert.IsType<Expander>(page.FindName("DnsConfigExpander"));
            Assert.Equal(Cursors.Arrow, EffectiveCursor(expander));
            Assert.Equal(Cursors.Hand, EffectiveCursor(Assert.IsType<ToggleButton>(expander.Template.FindName("header", expander))));

            fixture.Network.SelectedTab = 2;
            window.UpdateLayout();
            var diagnosticsScroll = Assert.IsType<ScrollViewer>(page.FindName("DiagnosticsScrollViewer"));
            Assert.Equal(Cursors.Arrow, diagnosticsScroll.Cursor);
            var externalDescription = Descendants<TextBlock>(page)
                .Single(text => text.Text == loc["Network.Diagnostics.External.Description"]);
            Assert.Equal(Cursors.Arrow, EffectiveCursor(externalDescription));
            Assert.Equal(Cursors.Hand, EffectiveCursor(Assert.IsType<Button>(page.FindName("ExternalCloudflareButton"))));
            Assert.Equal(Cursors.Hand, EffectiveCursor(Assert.IsType<ComboBox>(page.FindName("DiagnosticsAdapterSelector"))));
            Assert.Equal(Cursors.IBeam, EffectiveCursor(Assert.IsType<TextBox>(page.FindName("TracerouteTargetBox"))));
            Assert.Null(page.FindName("DiagnosticsInternetTestPanel"));
            Assert.Null(page.FindName("InternetTestStartButton"));

            foreach (var language in new[] { LocalizationService.Portuguese, LocalizationService.English, LocalizationService.Spanish })
            {
                loc.Apply(language);
                window.UpdateLayout();
                Assert.Equal(loc["Network.Scanner.Description"], scannerDescription.Text);
                Assert.Equal(loc["Network.Dns.Simple.Description"], dnsDescription.Text);
                Assert.NotEqual("Network.Scanner.Description", scannerDescription.Text);
                Assert.NotEqual("Network.Dns.Simple.Description", dnsDescription.Text);
            }
            return Task.CompletedTask;
        }
        finally { window.Close(); }
    });

    private static Cursor? EffectiveCursor(DependencyObject element)
    {
        DependencyObject? current = element;
        while (current is not null)
        {
            if (current is FrameworkElement { Cursor: { } cursor }) return cursor;
            current = VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
