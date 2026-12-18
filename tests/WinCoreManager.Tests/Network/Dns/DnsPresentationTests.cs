using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests.Network.Dns
{
public sealed partial class DnsAllProvidersTests
{
    internal sealed class WpfDnsFixture : IDisposable
    {
        public DirectoryInfo TempDir { get; } = Directory.CreateTempSubdirectory("wincore-dns-ui-");
        public NetworkOperationGate Gate { get; } = new();
        public NetworkSocketGate SocketGate { get; } = new(4);
        public FakeNetworkChangeWatcher Watcher { get; } = new();
        public DnsBenchmarkHistoryStore History { get; }
        public DnsBenchmarkReportStore Reports { get; }
        public NetworkScannerViewModel Scanner { get; }
        public DnsBenchmarkViewModel Dns { get; }
        public NetworkViewModel Network { get; }

        public WpfDnsFixture(Func<DnsCandidate, DnsProbe, CancellationToken, Task<DnsExchange>>? responder = null)
        {
            History = new DnsBenchmarkHistoryStore(Path.Combine(TempDir.FullName, "dns-history.json"));
            Reports = new DnsBenchmarkReportStore(TempDir.FullName);

            var adapterProvider = new FakeAdapterProvider
            {
                Items =
                [
                    new AdapterInfo
                    {
                        Id = "eth0",
                        Name = "Ethernet",
                        Kind = NetworkAdapterKind.Ethernet,
                        OperationalStatus = OperationalStatus.Up,
                        Ipv4Addresses = [new(IPAddress.Parse("192.168.1.10"), 24)],
                        Gateways = [IPAddress.Parse("192.168.1.1")],
                        DnsServerAddresses = [IPAddress.Parse("192.0.2.53")],
                    },
                ],
            };
            var adapters = new NetworkAdapterCatalogService(adapterProvider);
            var neighbors = new FakeNeighborProvider();
            var discovery = NetworkTestData.Discovery(neighbors, new FakePingProbe(), gate: SocketGate, watcher: Watcher);
            Scanner = new NetworkScannerViewModel(adapters, discovery, neighbors, Gate,
                new NetworkHistoryStore(Path.Combine(TempDir.FullName, "scan-history.json")));

            var factory = new SimpleFactory(responder ?? ((_, _, _) =>
                Task.FromResult(new DnsExchange(new(0, true, null, true, [IPAddress.Parse("192.0.2.1")]), null, true, false, 11.2, null))));
            var engine = new DnsBenchmarkEngine(Gate, SocketGate, factory, Watcher);
            var catalog = new DnsCatalog();
            Dns = new DnsBenchmarkViewModel(catalog, new DnsBenchmarkPlanner(catalog, adapters), engine,
                adapters, Gate, History, Reports);
            Network = new NetworkViewModel(Scanner, Dns);
        }

        public void Dispose()
        {
            try
            {
                if (TempDir.Exists) TempDir.Delete(recursive: true);
            }
            catch (IOException) { }
        }

        private sealed class SimpleFactory(Func<DnsCandidate, DnsProbe, CancellationToken, Task<DnsExchange>> responder)
            : IDnsTransportFactory
        {
            public IDnsTransport Open(DnsCandidate candidate) => new Transport(candidate, responder);

            private sealed class Transport(DnsCandidate candidate,
                Func<DnsCandidate, DnsProbe, CancellationToken, Task<DnsExchange>> responder) : IDnsTransport
            {
                public Task<DnsExchange> QueryAsync(DnsProbe probe, TimeSpan timeout, CancellationToken cancellationToken) =>
                    responder(candidate, probe, cancellationToken);
                public void Dispose() { }
            }
        }
    }

    [Fact]
    public Task Dns_tab_renders_in_all_languages_and_themes_with_no_apply_dns_buttons_or_binding_errors() =>
        WpfTestThread.Run(async () =>
        {
            var loc = LocalizationService.Current;
            var previousLanguage = loc.CultureName;
            using var fixture = new WpfDnsFixture((candidate, probe, _) => Task.FromResult(new DnsExchange(
                probe.Expectation switch
                {
                    DnsExpectation.NxDomain => new DnsReply(3, false, null, false, []),
                    DnsExpectation.BadSignature => new DnsReply(2, false, 6, false, []),
                    _ => new DnsReply(0, true, null, true, [IPAddress.Parse("192.0.2.1")]),
                }, null, true, false, candidate.Provider == "Cloudflare" ? 11.2 : 17.0, null)));
            fixture.Dns.IncludeCurrent = false;
            fixture.Dns.UseTcp = false;
            fixture.Dns.UseDoh = false;
            fixture.Dns.UseDot = false;
            await fixture.Dns.StartBenchmarkCommand.ExecuteAsync(null);
            fixture.Network.SelectedTab = 1;

            var errors = new List<string>();
            var listener = new DnsBindingErrorListener(errors);
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

            var page = new NetworkPage { DataContext = fixture.Network };
            var window = new Window
            {
                ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Width = 960, Height = 700,
                Content = page,
            };

            try
            {
                window.Show();
                window.UpdateLayout();

                Assert.IsType<Button>(page.FindName("StartDnsButton"));
                Assert.IsType<Button>(page.FindName("SelectCandidatesButton"));
                Assert.IsType<ProgressBar>(page.FindName("DnsProgressBar"));
                Assert.IsType<ItemsControl>(page.FindName("DnsChartList"));
                var advanced = Assert.IsType<Expander>(page.FindName("DnsAdvancedExpander"));
                Assert.False(advanced.IsExpanded);
                var summary = Assert.IsType<Border>(page.FindName("DnsRecommendationsSection"));
                Assert.NotNull(page.FindName("DnsRecommendedServersList"));
                Assert.Equal(5, fixture.Dns.RecommendedServers.Count);
                Assert.Equal(7, fixture.Dns.TestedProviderCount);
                Assert.Equal(7, fixture.Dns.EligibleProviderCount);
                var copyButtons = DnsDescendants<Button>(summary).Where(button => button.CommandParameter is DnsRecommendedServerOption).ToArray();
                Assert.Equal(10, copyButtons.Length);
                Assert.All(copyButtons, button => Assert.True(button.Command!.CanExecute(button.CommandParameter)));

                // Ensure NO Apply DNS or Revert DNS buttons exist anywhere
                var buttonTexts = DnsDescendants<Button>(page)
                    .Select(b => b.Content?.ToString() ?? string.Empty)
                    .ToArray();
                Assert.DoesNotContain(buttonTexts, text =>
                    text.Contains("Aplicar DNS", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Apply DNS", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Reverter", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Revert", StringComparison.OrdinalIgnoreCase));

                foreach (var (language, theme, hc) in new[]
                         {
                             (LocalizationService.Portuguese, AppTheme.Dark, false),
                             (LocalizationService.English, AppTheme.Light, true),
                         })
                {
                    loc.Apply(language);
                    ThemeResources.Install(Application.Current.Resources, theme, highContrast: hc);
                    window.UpdateLayout();
                    var text = DnsDescendants<TextBlock>(summary).Select(block => block.Text).ToArray();
                    Assert.Contains(loc["Network.Dns.Recommended.Heading"], text);
                    Assert.Contains("1.1.1.1", text);
                    Assert.Contains("1.0.0.1", text);
                }
                fixture.Dns.RecommendedFamily = AddressFamily.InterNetworkV6;
                window.UpdateLayout();
                var ipv6Text = DnsDescendants<TextBlock>(summary).Select(block => block.Text).ToArray();
                Assert.Contains("2606:4700:4700::1111", ipv6Text);
                Assert.Contains("2606:4700:4700::1001", ipv6Text);
                fixture.Dns.RecommendedFamily = AddressFamily.InterNetwork;
                window.UpdateLayout();

                // Switch to Detailed Table sub-tab and verify DataGrid + Advanced Columns toggle
                advanced.IsExpanded = true;
                fixture.Dns.SelectedRankGroup = fixture.Dns.RankGroups.Single(option =>
                    option.Group.Family == AddressFamily.InterNetwork && option.Group.Filtering == DnsFiltering.Unfiltered);
                fixture.Dns.ResultSubTabIndex = 1;
                window.UpdateLayout();
                var grid = Assert.IsType<DataGrid>(page.FindName("DnsResultsGrid"));
                Assert.Equal(6, grid.Items.Count);
                Assert.Equal([1, 2, 3, 4, 5, 6], grid.Items.Cast<DnsCandidateRow>().Select(row => row.Rank!.Value).ToArray());
                fixture.Dns.ShowAllCandidates = true;
                Assert.All(fixture.Dns.Rows, row => Assert.Null(row.Rank));
                Assert.Equal(loc["Network.Dns.Tab.Table"], AutomationProperties.GetName(grid));
                fixture.Dns.ShowAdvancedColumns = true;
                window.UpdateLayout();
                Assert.Equal(Visibility.Visible, Assert.IsType<DataGridTextColumn>(page.FindName("ColP95")).Visibility);

                Assert.DoesNotContain(errors, err => err.Contains("BindingExpression path error", StringComparison.Ordinal));
            }
            finally
            {
                PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Off;
                window.Close();
                loc.Apply(previousLanguage);
                ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            }
        });

    [Fact]
    public Task Candidate_selection_and_history_dialogs_render_search_and_compare() =>
        WpfTestThread.Run(() =>
        {
            using var fixture = new WpfDnsFixture();
            var selectWindow = new DnsCandidateSelectionWindow(fixture.Dns, null)
            {
                ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            };
            try
            {
                selectWindow.Show();
                selectWindow.UpdateLayout();
                var grid = Assert.IsType<DataGrid>(selectWindow.FindName("CandidatesGrid"));
                Assert.Equal(112, grid.Items.Count);
                var search = Assert.IsType<SearchField>(selectWindow.FindName("CandidateSearch"));
                search.Query = "DNS4EU";
                selectWindow.UpdateLayout();
                Assert.Equal(8, grid.Items.Count);
                Assert.All(grid.Items.Cast<DnsCatalogCandidateItem>(), item => Assert.True(item.IsRegionalOptIn));
            }
            finally
            {
                selectWindow.Close();
            }

            var cand = new DnsCandidate("Udp|192.0.2.1|53|", "Sample", "Sample", DnsFiltering.Unfiltered,
                true, DnsProtocol.Udp, AddressFamily.InterNetwork, "192.0.2.1", 53, null, null, DnsCandidateSource.Custom);
            var attempts = Enumerable.Range(0, 10)
                .Select(_ => new DnsAttemptResult(DnsCategory.Cached, DnsAttemptStatus.Success, 0, true, false, 15.0)).ToArray();
            var stats = DnsRanking.Statistics(attempts);
            var plan = new DnsBenchmarkPlan(DnsBenchmarkMode.Custom, 1, null, [cand], 10, 10, 12,
                TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60), 17);
            var res = new DnsBenchmarkResult(plan, DnsBenchmarkState.Completed, TimeSpan.FromSeconds(1),
                [new(cand, DnsCandidateState.Measured, stats, new Dictionary<DnsCategory, DnsStatistics> { [DnsCategory.Cached] = stats },
                    DnsDiagnosis.Passed, DnsDiagnosis.Passed, DnsDiagnosis.Passed, DnsDiagnosis.Passed,
                    new(null, null, 0, null, null), new(17, 17, 17, 0, 0, 0, 0), attempts)],
                [], new(17, 17, 17, 0, 0, 0, 0), null);
            fixture.History.Save(res, "Ethernet");

            var historyWindow = new DnsHistoryWindow(fixture.History, fixture.Dns, null)
            {
                ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            };
            try
            {
                historyWindow.Show();
                historyWindow.UpdateLayout();
                var histGrid = Assert.IsType<DataGrid>(historyWindow.FindName("HistoryGrid"));
                Assert.Single(histGrid.Items);
            }
            finally
            {
                historyWindow.Close();
            }
            return Task.CompletedTask;
        });

    private static IEnumerable<T> DnsDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in DnsDescendants<T>(child)) yield return nested;
        }
    }

    private sealed class DnsBindingErrorListener(List<string> messages) : TraceListener
    {
        public override void Write(string? message)
        {
            if (!string.IsNullOrEmpty(message)) lock (messages) messages.Add(message);
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrEmpty(message)) lock (messages) messages.Add(message);
        }
    }
}
}

namespace WinCoreManager.Tests
{
public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task Tab_switching_keeps_dns_benchmark_running_and_shutdown_cancels_cleanly() =>
        WpfTestThread.Run(async () =>
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var fixture = new WinCoreManager.Tests.Network.Dns.DnsAllProvidersTests.WpfDnsFixture(async (_, _, token) =>
            {
                started.TrySetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                catch (OperationCanceledException) { return new(null, null, true, true, 1, null); }
                throw new InvalidOperationException();
            });
            fixture.Dns.SelectedMode = DnsBenchmarkMode.Custom;
            fixture.Dns.IncludeCurrent = false;
            fixture.Dns.TryAddCustomEndpoint("Loop", DnsProtocol.Udp, "192.0.2.20", null, null, null, false);

            var main = new ScreenFixture().CreateMain(network: fixture.Network);
            main.IsSidebarCollapsed = true;
            var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = 840, Height = 520 };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();

            Task? runTask = null;
            try
            {
                window.Show();
                var nav = Assert.Single(main.NavItems, item => ReferenceEquals(item.ViewModel, fixture.Network));
                nav.IsSelected = true;
                fixture.Network.SelectedTab = 1;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                runTask = fixture.Dns.StartBenchmarkCommand.ExecuteAsync(null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(fixture.Dns.IsRunning);

                // Switching tab back to Scanner must NOT cancel active DNS benchmark
                fixture.Network.SelectedTab = 0;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(fixture.Dns.IsRunning);

                ShutdownPlan? seen = null;
                window.ChooseCloseAction = plan => { seen = plan; return ShutdownPlan.CancelAndClose; };
                window.Close();

                Assert.NotNull(seen);
                var op = Assert.Single(seen!.Operations);
                Assert.Equal("network.dns", op.Id);
                Assert.Equal(ShutdownBehavior.Cancellable, op.Behavior);
                await runTask.WaitAsync(TimeSpan.FromSeconds(5));
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(fixture.Dns.IsRunning);
                Assert.Equal(DnsBenchmarkState.Cancelled, fixture.Dns.BenchmarkState);
            }
            finally
            {
                fixture.Dns.CancelCommand.Execute(null);
                if (runTask is not null) await runTask;
                if (window.IsVisible) window.Close();
            }
        });
}
}
