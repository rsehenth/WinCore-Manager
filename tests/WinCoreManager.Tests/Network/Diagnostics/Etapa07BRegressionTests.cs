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
    public async Task Legacy_network_records_above_the_byte_cap_are_not_the_shared_last_measurement()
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
                InternetTestResults.DefaultCapBytes, InternetTestResults.DefaultCapBytes, 20),
        };
        Assert.False(InternetTestResults.IsCompatibleNetworkRun(legacy));
        Assert.True(InternetTestResults.IsCompatibleNetworkRun(compatible));
        Assert.Equal("current", InternetTestResults.LatestCompatible([legacy, compatible])?.Id);
        Assert.Equal(400_000_000, InternetTestResults.TotalDefaultCapBytes);

        // Records from the retired built-in speed test stay readable, listed and exportable.
        var dir = Directory.CreateTempSubdirectory("wincore-legacy-network-");
        try
        {
            var history = new BenchmarkHistory(Path.Combine(dir.FullName, "benchmarks.json"));
            history.Save(legacy);
            history.Save(compatible);
            var vm = new BenchmarkViewModel(history);
            await vm.LoadCommand.ExecuteAsync(null);
            Assert.Equal(2, vm.HistoryRows.Count(row => row.Kind == BenchmarkViewModel.KindName(BenchmarkKind.Network)));
            Assert.All(vm.HistoryRows, row => Assert.EndsWith("Mbps", row.Score));
            var export = Path.Combine(dir.FullName, "export.csv");
            vm.PickSavePath = (_, _) => export;
            vm.ExportCsvCommand.Execute(null);
            Assert.Equal(2, File.ReadAllLines(export).Count(line => line.Contains("speed.cloudflare.com")));
        }
        finally { dir.Delete(recursive: true); }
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
}
