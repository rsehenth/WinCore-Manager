using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Xml.Linq;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests.Network.Diagnostics;

public sealed class Etapa07BRegressionTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Views = "clr-namespace:WinCoreManager.Views";

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WinCoreManager.sln")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "WinCoreManager");
    }

    [Fact]
    public void Result_tables_enable_resize_autofit_tooltips_and_horizontal_scroll()
    {
        var root = SourceRoot();
        var network = XDocument.Load(Path.Combine(root, "Views", "NetworkPage.xaml"));
        var networkGrids = network.Descendants().Where(element => element.Name.LocalName == "DataGrid").ToArray();
        Assert.NotEmpty(networkGrids);
        foreach (var grid in networkGrids)
        {
            Assert.Equal("True", (string?)grid.Attribute(Views + "TableColumnUsability.Enable"));
            Assert.Equal("True", (string?)grid.Attribute("CanUserResizeColumns"));
            Assert.Equal("Auto", (string?)grid.Attribute("ScrollViewer.HorizontalScrollBarVisibility"));
            Assert.Equal("True", (string?)grid.Attribute("EnableRowVirtualization"));
        }

        var hardware = XDocument.Load(Path.Combine(root, "Views", "HardwarePage.xaml"));
        var driverGrid = hardware.Descendants().Single(element =>
            element.Name.LocalName == "DataGrid" && (string?)element.Attribute(X + "Name") == "DriverInfoGrid");
        Assert.Equal("True", (string?)driverGrid.Attribute(Views + "TableColumnUsability.Enable"));
        Assert.Equal("True", (string?)driverGrid.Attribute("CanUserResizeColumns"));
        Assert.Equal("Auto", (string?)driverGrid.Attribute("ScrollViewer.HorizontalScrollBarVisibility"));
        Assert.Equal("True", (string?)driverGrid.Attribute("EnableRowVirtualization"));

        foreach (var key in new[] { "MonoCell", "TrimmedCell" })
        {
            var style = network.Descendants().Single(element => (string?)element.Attribute(X + "Key") == key);
            Assert.Contains(style.Descendants(), setter => (string?)setter.Attribute("Property") == "ToolTip");
        }
        var driverCell = hardware.Descendants().Single(element => (string?)element.Attribute(X + "Key") == "DriverCell");
        Assert.Contains(driverCell.Descendants(), setter => (string?)setter.Attribute("Property") == "ToolTip");
    }

    [Fact]
    public Task Auto_fit_resizes_a_user_resizable_column() => WpfTestThread.Run(() =>
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            ItemsSource = new[] { new Row("A value long enough to require a wider column than the initial width") },
        };
        var column = new DataGridTextColumn
        {
            Header = "Value",
            Binding = new Binding(nameof(Row.Value)),
            Width = 60,
            MinWidth = 40,
        };
        grid.Columns.Add(column);
        TableColumnUsability.SetEnable(grid, true);
        var window = new Window
        {
            Content = grid, Width = 700, Height = 200,
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.True(grid.CanUserResizeColumns);
            Assert.False(grid.CanUserResizeRows);
            var before = column.ActualWidth;
            TableColumnUsability.AutoFit(grid, column);
            window.UpdateLayout();
            Assert.True(column.ActualWidth > before || column.Width.Value > 60,
                $"before={before}, after={column.ActualWidth}, width={column.Width}");
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public void Scanner_tooltips_expose_full_text_and_truncated_columns_bind_it()
    {
        var longHost = new string('h', 80);
        var longVendor = new string('v', 80);
        var row = new NetworkHostRow(new HostResult
        {
            Address = IPAddress.Parse("192.168.1.50"),
            State = DiscoveryState.Detected,
            Method = DiscoveryMethod.Arp,
            Hostname = longHost,
            MacAddress = "00:11:22:33:44:55",
            Vendor = longVendor,
            LatencyMs = 12,
        });
        Assert.Equal(longHost, row.HostnameText);
        Assert.Equal(row.VendorText, row.VendorTooltip);
        Assert.Contains(row.StateText, row.StateTooltip);
        Assert.Contains(row.EvidenceTooltip, row.StateTooltip);

        var local = new NetworkHostRow(new HostResult
        {
            Address = IPAddress.Parse("192.168.1.51"),
            State = DiscoveryState.Detected,
            Method = DiscoveryMethod.NeighborTable,
            MacAddress = "02:11:22:33:44:55",
            IsLocallyAdministered = true,
        });
        Assert.Contains(local.VendorText, local.VendorTooltip);
        Assert.Contains(LocalizationService.Current["Network.Mac.LocallyAdministeredHint"], local.VendorTooltip);
    }

    [Fact]
    public Task Device_manager_button_reuses_safe_native_tools_and_reports_failures() => WpfTestThread.Run(async () =>
    {
        var tools = new RecordingWindowsTools();
        var drivers = new DriverInformationViewModel(_ => Task.FromResult(new DriverInformationResult([], false)));
        var vm = new HardwareViewModel(new HardwareTestInventory(), new HardwareTestScheduler())
        {
            Drivers = drivers,
            WindowsTools = tools,
        };
        var page = new HardwarePage { DataContext = vm };
        var window = new Window
        {
            Content = page, Width = 1000, Height = 800,
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
        };
        try
        {
            window.Show();
            await vm.ShowDriversViewCommand.ExecuteAsync(null);
            window.UpdateLayout();
            var button = Assert.IsType<Button>(page.FindName("DriverDeviceManagerButton"));
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal([WindowsTool.DeviceManager], tools.Calls);

            tools.Result = new WindowsActionResult(false, "blocked");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal([WindowsTool.DeviceManager, WindowsTool.DeviceManager], tools.Calls);
            Assert.Equal("blocked", drivers.Status);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Native_device_manager_launch_keeps_absolute_paths_with_spaces_and_reports_denial()
    {
        var spaced = Path.Combine(Path.GetTempPath(), "WinCore Device Manager", "devmgmt.msc");
        var standard = WindowsTools.NativeStart(spaced, elevated: false);
        Assert.True(standard.UseShellExecute);
        Assert.Equal(spaced, standard.FileName);
        var elevated = WindowsTools.NativeStart(spaced, elevated: true);
        Assert.False(elevated.UseShellExecute);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "mmc.exe"), elevated.FileName);
        Assert.Equal([spaced], elevated.ArgumentList);
        Assert.Equal(WindowsToolLaunchMode.Shell, WindowsTools.Plan(WindowsTool.DeviceManager, spaced, null, false)?.Mode);
        Assert.Equal(WindowsToolLaunchMode.Direct, WindowsTools.Plan(WindowsTool.DeviceManager, spaced, null, true)?.Mode);

        var denied = new WindowsTools(elevated: false, start: _ => throw new Win32Exception(740));
        var result = denied.Open(WindowsTool.DeviceManager);
        Assert.False(result.Success);
        Assert.Equal(LocalizationService.Source("Message.OpeningTheWindowsToolWasCanceledOrPermission"), result.Message);
    }

    [Fact]
    public void Legacy_network_records_above_the_byte_cap_are_not_the_shared_last_measurement()
    {
        var legacy = new BenchmarkRun
        {
            Id = "legacy", At = DateTimeOffset.Now, Kind = BenchmarkKind.Network, Outcome = BenchmarkOutcome.Completed,
            Network = new NetworkResult("speed.cloudflare.com", null, 11, 1, 100, 100, 214_000_000, 214_000_000, 20),
        };
        var compatible = new BenchmarkRun
        {
            Id = "current", At = DateTimeOffset.Now, Kind = BenchmarkKind.Network, Outcome = BenchmarkOutcome.Completed,
            Network = new NetworkResult("speed.cloudflare.com", null, 11, 1, 100, 100,
                NetworkBenchmark.DefaultCapBytes, NetworkBenchmark.DefaultCapBytes, 20),
        };
        Assert.False(InternetTestResults.IsCompatibleNetworkRun(legacy));
        Assert.True(InternetTestResults.IsCompatibleNetworkRun(compatible));
        Assert.Equal("current", InternetTestResults.LatestCompatible([legacy, compatible])?.Id);
        Assert.Equal(400_000_000, InternetTestResults.TotalDefaultCapBytes);
    }

    [Fact]
    public async Task Shared_internet_test_uses_existing_engine_saves_history_and_respects_gate()
    {
        using var fixture = new DiagnosticsFixture();
        await using var server = new LoopbackSpeedServer();
        var factoryCalls = 0;
        var confirmations = 0;
        var vm = fixture.CreateViewModel(() =>
        {
            Interlocked.Increment(ref factoryCalls);
            return new NetworkBenchmark(server.Endpoint, capBytes: 1_000_000, connectTimeout: TimeSpan.FromSeconds(2));
        });
        vm.Confirm = (_, _) => { confirmations++; return true; };

        using (fixture.Gate.TryAcquire("scanner"))
        {
            await vm.StartInternetTestCommand.ExecuteAsync(null);
            Assert.Equal(0, factoryCalls);
            Assert.Equal(0, confirmations);
            Assert.Equal(LocalizationService.Current["Network.Diagnostics.Status.Busy"], vm.InternetTestStatusText);
        }
        Assert.False(fixture.Gate.IsBusy);

        var runTask = vm.StartInternetTestCommand.ExecuteAsync(null);
        while (!vm.IsInternetTestRunning && !runTask.IsCompleted) await Task.Delay(10);
        Assert.True(vm.IsInternetTestRunning);
        Assert.True(fixture.Gate.IsBusy);
        Assert.Null(fixture.Gate.TryAcquire("other"));
        await runTask.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(1, factoryCalls);
        Assert.Equal(1, confirmations);
        Assert.False(fixture.Gate.IsBusy);
        Assert.Equal(100, vm.InternetTestProgress);
        Assert.Equal(LocalizationService.Current["Network.Diagnostics.Status.Completed"], vm.InternetTestStatusText);
        Assert.True(vm.HasInternetTestResult);
        Assert.Contains("Mbps", vm.InternetTestDownloadText);
        Assert.Contains("Mbps", vm.InternetTestUploadText);
        Assert.Contains("ms", vm.InternetTestLatencyText);
        Assert.Contains("TST", vm.InternetTestServerText);
        Assert.Contains("MB", vm.InternetTestDataText);
        Assert.NotEmpty(vm.InternetTestMeasuredAtText);

        var run = Assert.Single(fixture.BenchmarkHistory.Load(), item => item.Kind == BenchmarkKind.Network);
        Assert.True(InternetTestResults.IsCompatibleNetworkRun(run));
        Assert.True(run.Network!.DownBytes + run.Network.UpBytes <= InternetTestResults.TotalDefaultCapBytes);

        var second = fixture.CreateViewModel();
        Assert.True(second.HasInternetTestResult);
        Assert.Equal(vm.InternetTestDownloadText, second.InternetTestDownloadText);
        Assert.Equal(vm.InternetTestUploadText, second.InternetTestUploadText);

        var benchmark = new BenchmarkViewModel(fixture.BenchmarkHistory)
        {
            ReadHardwareSnapshot = () => new BenchmarkHardwareSnapshot(
                new HardwareFingerprint("Fixture CPU", 4, 8, false, 8UL << 30, "Fixture GPU", "Windows"), [], null, null),
            ReadDriveSnapshot = () => [],
        };
        await benchmark.LoadCommand.ExecuteAsync(null);
        Assert.Equal(3, benchmark.NetworkTiles.Count);
        Assert.Contains(benchmark.NetworkRows, row =>
            row.Name == LocalizationService.Current["Benchmark.Network.Data"] && row.Value.Contains("MB"));
    }

    [Fact]
    public async Task Shared_internet_test_can_be_cancelled_and_releases_the_gate()
    {
        using var fixture = new DiagnosticsFixture();
        await using var server = new LoopbackSpeedServer(holdProbe: true);
        var vm = fixture.CreateViewModel(() =>
            new NetworkBenchmark(server.Endpoint, capBytes: 256 * 1024, connectTimeout: TimeSpan.FromSeconds(2)));
        vm.Confirm = (_, _) => true;
        var runTask = vm.StartInternetTestCommand.ExecuteAsync(null);
        await server.RequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(vm.IsInternetTestRunning);
        vm.CancelCommand.Execute(null);
        await runTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(LocalizationService.Current["Network.Diagnostics.Status.Cancelled"], vm.InternetTestStatusText);
        Assert.False(fixture.Gate.IsBusy);
        Assert.Empty(fixture.BenchmarkHistory.Load());
    }

    [Fact]
    public async Task Internet_test_trigger_remains_conditioned_on_owner_authorization()
    {
        using var fixture = new DiagnosticsFixture();
        var factoryCalls = 0;
        var confirmations = 0;
        var vm = fixture.CreateViewModel(() =>
        {
            factoryCalls++;
            throw new InvalidOperationException("Must not create a network client without authorization.");
        }, authorized: false);
        vm.Confirm = (_, _) => { confirmations++; return true; };

        Assert.False(vm.CanStartInternetTest);
        Assert.True(vm.ShowInternetTestAuthorizationNotice);
        await vm.StartInternetTestCommand.ExecuteAsync(null);
        Assert.Equal(0, factoryCalls);
        Assert.Equal(0, confirmations);
        Assert.False(vm.IsRunning);
        Assert.Empty(fixture.BenchmarkHistory.Load());
    }

    private sealed record Row(string Value);

    private sealed class RecordingWindowsTools : IWindowsTools
    {
        public List<WindowsTool> Calls { get; } = [];
        public WindowsActionResult Result { get; set; } = new(true, "ok");
        public bool IsAvailable(WindowsTool tool) => true;
        public WindowsActionResult Open(WindowsTool tool, string? driveRoot = null)
        {
            Calls.Add(tool);
            return Result;
        }
    }

    private sealed class DiagnosticsFixture : IDisposable
    {
        public DirectoryInfo TempDir { get; } = Directory.CreateTempSubdirectory("wincore-07b-");
        public NetworkOperationGate Gate { get; } = new();
        public NetworkDiagnosticHistoryStore History { get; }
        public BenchmarkHistory BenchmarkHistory { get; }
        public FakeAdapterProvider AdapterProvider { get; } = new()
        {
            Items = [NetworkTestData.Adapter(id: "eth", ipv4: "192.168.1.10")],
        };

        public DiagnosticsFixture()
        {
            History = new NetworkDiagnosticHistoryStore(Path.Combine(TempDir.FullName, "diagnostics.json"));
            BenchmarkHistory = new BenchmarkHistory(Path.Combine(TempDir.FullName, "benchmarks.json"));
        }

        public NetworkDiagnosticViewModel CreateViewModel(Func<NetworkBenchmark>? networkFactory = null,
            bool? authorized = null)
        {
            var adapters = new NetworkAdapterCatalogService(AdapterProvider);
            var clock = new FakeDiagnosticClock();
            var watcher = new FakeNetworkChangeWatcher();
            var sockets = new NetworkSocketGate(4);
            var connectivity = new ConnectivityDiagnosticEngine(Gate, new FakePingProbe(), new FakeTcpProbe(),
                new FakeExternalHttpsProbe(), new FakeDnsResolutionProbe(), watcher, sockets, clock);
            var monitor = new StabilityMonitorEngine(Gate, new FakePingProbe(), watcher, sockets, clock);
            var traceroute = new TracerouteEngine(Gate, new FakeTracerouteProbe(), new FakeTracerouteResolver(), clock);
            var vm = new NetworkDiagnosticViewModel(adapters, new FakeAdapterDetailProvider(), connectivity, monitor,
                traceroute, History, BenchmarkHistory, Gate, networkFactory, () => authorized ?? true)
            {
                NetworkTestDurationScale = 0.05,
            };
            return vm;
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

    private sealed class LoopbackSpeedServer : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _serve;
        private readonly bool _holdProbe;
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource RequestStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public LoopbackSpeedServer(bool holdProbe = false)
        {
            _holdProbe = holdProbe;
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Endpoint = new Uri($"http://127.0.0.1:{port}/");
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            _serve = Task.Run(ServeAsync);
        }

        public Uri Endpoint { get; }

        private async Task ServeAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync().WaitAsync(_stop.Token); }
                catch { break; }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var path = context.Request.Url!.AbsolutePath;
                        context.Response.StatusCode = 200;
                        if (path == "/__down")
                        {
                            if (context.Request.Url.Query.Contains("bytes=0", StringComparison.Ordinal))
                            {
                                RequestStarted.TrySetResult();
                                if (_holdProbe) await _release.Task.WaitAsync(TimeSpan.FromSeconds(10));
                                context.Response.Headers["cf-meta-colo"] = "TST";
                            }
                            else
                            {
                                await context.Response.OutputStream.WriteAsync(new byte[64 * 1024]);
                            }
                        }
                        else if (path == "/__up")
                        {
                            await context.Request.InputStream.CopyToAsync(Stream.Null);
                        }
                        context.Response.Close();
                    }
                    catch
                    {
                        try { context.Response.Abort(); } catch { }
                    }
                });
            }
        }

        public async ValueTask DisposeAsync()
        {
            _release.TrySetResult();
            _stop.Cancel();
            _listener.Stop();
            try { await _serve; } catch { }
            _listener.Close();
        }
    }
}
