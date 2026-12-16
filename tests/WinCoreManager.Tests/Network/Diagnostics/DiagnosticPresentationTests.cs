using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests.Network.Diagnostics;

public sealed class DiagnosticPresentationTests
{
    private sealed class Fixture : IDisposable
    {
        public DirectoryInfo TempDir { get; } = Directory.CreateTempSubdirectory("wincore-diagnostics-ui-");
        public NetworkDiagnosticHistoryStore History { get; }
        public NetworkViewModel Network { get; }
        public NetworkDiagnosticViewModel Diagnostics { get; }

        public Fixture()
        {
            var providers = new FakeAdapterProvider
            {
                Items = [NetworkTestData.Adapter(id: "eth", name: "Ethernet", ipv4: "192.168.1.10")],
            };
            var adapters = new NetworkAdapterCatalogService(providers);
            var details = new FakeAdapterDetailProvider
            {
                Handler = adapter => new AdapterDetailInfo
                {
                    Adapter = adapter,
                    Manufacturer = "Fixture Corp",
                    DhcpEnabled = true,
                    ReceiveLinkSpeedBps = 1_000_000_000,
                    TransmitLinkSpeedBps = 1_000_000_000,
                    IncomingErrors = 0,
                    OutgoingErrors = 0,
                    IncomingDiscards = 0,
                    OutgoingDiscards = 0,
                },
            };
            var gate = new NetworkOperationGate();
            var sockets = new NetworkSocketGate(4);
            var watcher = new FakeNetworkChangeWatcher();
            var clock = new FakeDiagnosticClock();
            var connectivity = new ConnectivityDiagnosticEngine(gate, new FakePingProbe(), new FakeTcpProbe(),
                new FakeExternalHttpsProbe(), new FakeDnsResolutionProbe(), watcher, sockets, clock);
            var monitor = new StabilityMonitorEngine(gate, new FakePingProbe(), watcher, sockets, clock);
            var traceroute = new TracerouteEngine(gate, new FakeTracerouteProbe(), new FakeTracerouteResolver(), clock);
            History = new NetworkDiagnosticHistoryStore(Path.Combine(TempDir.FullName, "diagnostics.json"));
            Diagnostics = new NetworkDiagnosticViewModel(adapters, details, connectivity, monitor, traceroute, History);
            var scanner = new NetworkScannerViewModel(adapters, NetworkTestData.Discovery(new FakeNeighborProvider()),
                new FakeNeighborProvider(), gate, new NetworkHistoryStore(Path.Combine(TempDir.FullName, "scans.json")));
            Network = new NetworkViewModel(scanner, null, Diagnostics);
        }

        public void Dispose()
        {
            try
            {
                if (TempDir.Exists) TempDir.Delete(recursive: true);
            }
            catch (IOException) { }
        }
    }

    private static NetworkDiagnosticSnapshot Snapshot()
    {
        var now = DateTimeOffset.Now;
        return new NetworkDiagnosticSnapshot
        {
            At = now,
            AdapterId = "eth",
            AdapterName = "Ethernet",
            AdapterAddress = "192.168.1.10",
            Checks =
            [
                new DiagnosticCheck(DiagnosticCheckKind.Adapter, DiagnosticCheckState.Passed,
                    "Network.Diagnostics.Check.AdapterUp", "Ethernet"),
                new DiagnosticCheck(DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Passed,
                    "Network.Diagnostics.Check.Ipv4Reachable", "1.1.1.1", 12.4),
                new DiagnosticCheck(DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Passed,
                    "Network.Diagnostics.Check.HttpsReachable", "probe.invalid", 20.1),
            ],
            Latency = new LatencySummary(4, 4, 0, 10, 12, 12, 15, 1.2),
            Monitor = new StabilityMonitorResult
            {
                Mode = MonitoringMode.Quick,
                Status = StabilityMonitorStatus.Completed,
                PlannedDuration = TimeSpan.FromSeconds(30),
                Elapsed = TimeSpan.FromSeconds(30),
                Targets = ["1.1.1.1"],
                PrimaryTarget = "1.1.1.1",
                Samples = [new(now.AddSeconds(-2), 10, true), new(now.AddSeconds(-1), 12, true)],
                Latency = new LatencySummary(2, 2, 0, 10, 11, 11, 12, 2),
                LossPercent = 0,
                JitterMs = 2,
            },
            Traceroute = new TracerouteResult
            {
                TargetText = "1.1.1.1",
                ResolvedAddress = "1.1.1.1",
                Status = TracerouteResultStatus.DestinationReached,
                Hops =
                [
                    new TracerouteHopResult
                    {
                        Hop = 1, Address = "192.168.1.1", LatencyMs = 1.2, Status = TracerouteHopStatus.TtlExpired,
                        Probes = [new(TracerouteHopStatus.TtlExpired, "192.168.1.1", 1.2)],
                    },
                    new TracerouteHopResult
                    {
                        Hop = 2, Address = "1.1.1.1", LatencyMs = 12, Status = TracerouteHopStatus.Reply,
                        Probes = [new(TracerouteHopStatus.Reply, "1.1.1.1", 12)],
                    },
                ],
            },
            Findings =
            [
                new DiagnosticFinding("HighLatency", DiagnosticFindingSeverity.Warning,
                    "Network.Diagnostics.Finding.HighLatency", ["120.0"]),
                new DiagnosticFinding("IcmpBlockedHttpsWorks", DiagnosticFindingSeverity.Info,
                    "Network.Diagnostics.Finding.IcmpBlockedHttpsWorks", []),
            ],
        };
    }

    [Fact]
    public Task Diagnostics_tab_and_history_dialog_render_in_all_languages_and_themes_without_binding_errors() =>
        WpfTestThread.Run(() =>
        {
            var loc = LocalizationService.Current;
            var previousLanguage = loc.CultureName;
            using var fixture = new Fixture();
            fixture.Diagnostics.LoadHistoryRun(Snapshot());
            fixture.History.Save(Snapshot());
            fixture.Network.SelectedTab = 2;

            var errors = new List<string>();
            var listener = new BindingErrorListener(errors);
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            var page = new NetworkPage { DataContext = fixture.Network };
            var window = new Window
            {
                ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Width = 1100, Height = 820,
                Content = page,
            };
            try
            {
                window.Show();
                window.UpdateLayout();

                Assert.IsType<ComboBox>(page.FindName("DiagnosticsAdapterSelector"));
                Assert.IsType<Button>(page.FindName("ConnectivityStartButton"));
                Assert.IsType<Button>(page.FindName("MonitorStartButton"));
                Assert.IsType<LineChart>(page.FindName("DiagnosticsLatencyChart"));
                Assert.IsType<DataGrid>(page.FindName("DiagnosticsTracerouteGrid"));
                Assert.Null(page.FindName("DiagnosticsSpeedSection"));
                Assert.Null(page.FindName("SpeedTestStartButton"));
                Assert.Null(page.FindName("SpeedTestCancelButton"));
                Assert.Null(page.FindName("ProviderCloudflareRadio"));
                Assert.Null(page.FindName("ProviderLibreSpeedRadio"));
                Assert.Null(page.FindName("SpeedStatusText"));
                Assert.Null(page.FindName("SpeedProgressBar"));
                Assert.IsType<Border>(page.FindName("DiagnosticsExternalSpeedSection"));
                Assert.IsType<Button>(page.FindName("ExternalCloudflareButton"));
                Assert.IsType<Button>(page.FindName("ExternalLibreSpeedButton"));
                Assert.IsType<Button>(page.FindName("ExternalFastButton"));
                Assert.IsType<Button>(page.FindName("ExternalSpeedtestButton"));
                Assert.Null(page.FindName("DiagnosticsSummarySection"));
                Assert.Null(page.FindName("DiagnosticsFindingsList"));
                Assert.Null(page.FindName("DiagnosticsInternetTestPanel"));
                Assert.Null(page.FindName("InternetTestStartButton"));
                Assert.DoesNotContain(Descendants<TextBlock>(page), text =>
                    text.Text == loc["Network.Diagnostics.InternetTest.AuthorizationPending"]);
                Assert.DoesNotContain(Descendants<TextBlock>(page), text =>
                    text.Text == loc["Network.Diagnostics.InternetTest.SharedNote"]);
                Assert.IsType<Button>(page.FindName("SaveDiagnosticsHistoryButton"));
                var grid = Assert.IsType<DataGrid>(page.FindName("DiagnosticsTracerouteGrid"));
                Assert.Equal(2, grid.Items.Count);
                var buttons = Descendants<Button>(page).Select(button => button.Content?.ToString() ?? string.Empty).ToArray();
                Assert.DoesNotContain(buttons, text =>
                    text.Contains("Aplicar DNS", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Apply DNS", StringComparison.OrdinalIgnoreCase));

                foreach (var language in new[] { LocalizationService.Portuguese, LocalizationService.English, LocalizationService.Spanish })
                {
                    loc.Apply(language);
                    foreach (var (theme, highContrast) in new[]
                             {
                                 (AppTheme.Light, false), (AppTheme.Dark, false), (AppTheme.Light, true),
                             })
                    {
                        ThemeResources.Install(Application.Current.Resources, theme, highContrast: highContrast);
                        window.UpdateLayout();
                        Assert.Contains(loc["Network.Diagnostics.Section.Adapter"],
                            Descendants<TextBlock>(page).Select(text => text.Text));
                        var externalTexts = Descendants<TextBlock>(page).Select(text => text.Text).ToArray();
                        Assert.Contains(loc["Network.Diagnostics.Section.SpeedTest"], externalTexts);
                        Assert.Contains(loc["Network.Diagnostics.External.Description"], externalTexts);
                        Assert.Contains(loc["Network.Diagnostics.External.Privacy"], externalTexts);
                        var externalButtons = Descendants<Button>(page)
                            .Where(button => button.Name is "ExternalCloudflareButton" or "ExternalLibreSpeedButton" or
                                "ExternalFastButton" or "ExternalSpeedtestButton")
                            .Select(button => button.Content?.ToString() ?? string.Empty)
                            .ToArray();
                        Assert.Equal(4, externalButtons.Length);
                        Assert.Contains(loc["Network.Diagnostics.External.Cloudflare"], externalButtons);
                        Assert.Contains(loc["Network.Diagnostics.External.LibreSpeed"], externalButtons);
                        Assert.Contains(loc["Network.Diagnostics.External.Fast"], externalButtons);
                        Assert.Contains(loc["Network.Diagnostics.External.Speedtest"], externalButtons);
                    }
                }

                var historyWindow = new NetworkDiagnosticHistoryWindow(fixture.History, fixture.Diagnostics, null)
                {
                    ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
                };
                try
                {
                    historyWindow.Show();
                    historyWindow.UpdateLayout();
                    var historyGrid = Assert.IsType<DataGrid>(historyWindow.FindName("HistoryGrid"));
                    Assert.Single(historyGrid.Items);
                    Assert.Equal(loc["Network.Diagnostics.History.Title"],
                        AutomationProperties.GetName(historyGrid));
                }
                finally
                {
                    historyWindow.Close();
                }

                Assert.DoesNotContain(errors, error =>
                    error.Contains("BindingExpression path error", StringComparison.Ordinal));
            }
            finally
            {
                PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Off;
                window.Close();
                loc.Apply(previousLanguage);
                ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            }
            return Task.CompletedTask;
        });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private sealed class BindingErrorListener(List<string> messages) : TraceListener
    {
        public override void Write(string? message)
        {
            if (!string.IsNullOrEmpty(message)) messages.Add(message);
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrEmpty(message)) messages.Add(message);
        }
    }
}
