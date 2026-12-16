using System.Globalization;
using System.Net;
using System.Text;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;

namespace WinCoreManager.Tests;

public class NetworkHistoryExportTests
{
    private static NetworkScanDevice Device(string address, DiscoveryState state = DiscoveryState.Detected,
        string? mac = null, bool laa = false, string? hostname = null, string? vendor = null) => new()
    {
        Address = address,
        Hostname = hostname,
        MacAddress = mac,
        IsLocallyAdministered = laa,
        Vendor = vendor,
        State = state,
        Method = DiscoveryMethod.Icmp,
        EvidenceType = DiscoveryEvidenceType.IcmpEcho,
        EvidenceFreshness = DiscoveryEvidenceFreshness.CurrentOperation,
        LatencyMs = 1.5,
    };

    [Fact]
    public void Clearing_a_locked_history_reports_an_io_error_that_the_window_must_handle()
    {
        // Contract handled by NetworkHistoryWindow/DnsHistoryWindow.OnClearClick (Network.History.ClearFailed).
        var root = Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new NetworkHistoryStore(Path.Combine(root, "network-scans.json"));
            store.Save(new NetworkScanRun { AdapterName = "Ethernet", RangeText = "192.168.1.1-192.168.1.2" });
            using (new FileStream(store.Path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var error = Record.Exception(() => store.Clear());
                Assert.True(error is IOException or UnauthorizedAccessException, error?.GetType().FullName);
            }
            Assert.Single(store.Load());
            Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static NetworkScanRun Run(string adapterId = "eth", string range = "192.168.1.1-192.168.1.254",
        DateTimeOffset? at = null, params NetworkScanDevice[] devices) => new()
    {
        At = at ?? DateTimeOffset.Now,
        AdapterId = adapterId,
        AdapterName = "Ethernet",
        AdapterKind = "Ethernet",
        AdapterAddress = "192.168.1.10",
        RangeText = range,
        Outcome = ScanOutcome.Completed,
        TotalEvaluated = devices.Length + 1,
        DetectedCount = devices.Count(device => device.State == DiscoveryState.Detected),
        InconclusiveCount = devices.Count(device => device.State == DiscoveryState.Inconclusive),
        NoResponseCount = 1,
        Devices = devices,
    };

    [Fact]
    public void History_store_saves_loads_retains_newest_and_finds_equivalent_scan()
    {
        var store = NetworkTestData.Store();
        var baseAt = DateTimeOffset.Now;
        for (var index = 0; index < 25; index++)
        {
            store.Save(Run(at: baseAt.AddMinutes(index),
                devices: [Device($"192.168.1.{index + 1}", hostname: $"host-{index}")]));
        }

        var runs = store.Load();
        Assert.Equal(NetworkHistoryStore.MaxRuns, runs.Count);
        Assert.Equal(baseAt.AddMinutes(24), runs[0].At);
        Assert.Equal(runs.Count, runs.Select(run => run.Id).Distinct().Count());

        var latest = runs[0];
        var found = store.FindPreviousEquivalent(NetworkTestData.Adapter(id: latest.AdapterId), latest.RangeText);
        Assert.NotNull(found);
        Assert.Equal(latest.Id, found!.Id);
        Assert.Null(store.FindPreviousEquivalent(NetworkTestData.Adapter(id: latest.AdapterId), "10.0.0.1-10.0.0.5"));
        Assert.Null(store.FindPreviousEquivalent(NetworkTestData.Adapter(id: "other"), latest.RangeText));
    }

    [Fact]
    public void History_store_sanitizes_control_characters_and_caps_device_counts()
    {
        var store = NetworkTestData.Store();
        var devices = Enumerable.Range(0, 4200)
            .Select(index => Device($"10.0.{index / 256}.{index % 256}", hostname: "host\u0001\n\r", vendor: "vendor\u0007"))
            .ToArray();
        var dirty = new NetworkScanRun
        {
            At = DateTimeOffset.Now,
            AdapterId = "eth",
            AdapterName = "Adapter\u0000\nName",
            AdapterKind = "Ethernet",
            AdapterAddress = "192.168.1.10",
            RangeText = "range\u0001",
            Outcome = ScanOutcome.Completed,
            TotalEvaluated = 50000,
            Devices = devices,
        };

        var saved = store.Save(dirty);
        var loaded = store.Load().Single();

        Assert.Equal("AdapterName", loaded.AdapterName);
        Assert.Equal("range", loaded.RangeText);
        Assert.Equal(NetworkScanOptions.MaxHosts, loaded.TotalEvaluated);
        Assert.Equal(NetworkScanOptions.MaxHosts, loaded.Devices.Count);
        Assert.All(loaded.Devices, device =>
        {
            Assert.DoesNotContain('\n', device.Hostname!);
            Assert.DoesNotContain('\r', device.Hostname!);
            Assert.DoesNotContain('\u0007', device.Vendor!);
        });
        Assert.Equal(saved.Id, loaded.Id);
    }

    [Fact]
    public void History_store_clear_removes_all_runs()
    {
        var store = NetworkTestData.Store();
        store.Save(Run(devices: [Device("192.168.1.2")]));
        store.Save(Run(devices: [Device("192.168.1.3")]));

        Assert.Equal(2, store.Clear());
        Assert.Empty(store.Load());
        Assert.Equal(0, store.Clear());
    }

    [Fact]
    public void History_store_recovers_corrupt_and_oversized_files_as_bad_without_blocking_save()
    {
        var corrupt = NetworkTestData.Store();
        Directory.CreateDirectory(Path.GetDirectoryName(corrupt.Path)!);
        File.WriteAllText(corrupt.Path, "{ not valid json");
        Assert.Empty(corrupt.Load());
        Assert.True(File.Exists(corrupt.Path + ".bad"));
        Assert.False(File.Exists(corrupt.Path));
        corrupt.Save(Run(devices: [Device("192.168.1.2")]));
        Assert.Single(corrupt.Load());

        var oversized = NetworkTestData.Store();
        Directory.CreateDirectory(Path.GetDirectoryName(oversized.Path)!);
        File.WriteAllText(oversized.Path, new string('x', (int)NetworkHistoryStore.MaxFileBytes + 10));
        Assert.Empty(oversized.Load());
        Assert.True(File.Exists(oversized.Path + ".bad"));
    }

    [Fact]
    public void History_store_enforces_eight_megabyte_limit_on_write()
    {
        var store = NetworkTestData.Store();
        var longHostname = new string('h', 255);
        var longVendor = new string('v', 160);
        for (var runIndex = 0; runIndex < 5; runIndex++)
        {
            var devices = Enumerable.Range(0, 4096)
                .Select(index => Device($"10.0.{index / 256}.{index % 256}", hostname: longHostname, vendor: longVendor))
                .ToArray();
            store.Save(Run(at: DateTimeOffset.Now.AddMinutes(runIndex), devices: devices));
        }

        Assert.True(new FileInfo(store.Path).Length <= NetworkHistoryStore.MaxFileBytes);
        var loaded = store.Load();
        Assert.NotEmpty(loaded);
        Assert.True(loaded.Count < 5);
    }

    [Fact]
    public void Comparison_reports_new_not_observed_and_ip_changed_with_reliable_mac_only()
    {
        var previous = Run(devices:
        [
            Device("192.168.1.10", mac: "00:11:22:33:44:55"),
            Device("192.168.1.20", mac: "00:11:22:33:44:66"),
            Device("192.168.1.30", mac: "02:11:22:33:44:77", laa: true),
            Device("192.168.1.40", mac: "00:11:22:33:44:88"),
        ]);
        var current = Run(devices:
        [
            Device("192.168.1.10", mac: "00:11:22:33:44:55"),
            Device("192.168.1.25", mac: "00:11:22:33:44:66"),
            Device("192.168.1.35", mac: "02:11:22:33:44:77", laa: true),
            Device("192.168.1.50"),
            Device("192.168.1.60", state: DiscoveryState.NoResponse),
        ]);

        var comparison = ScanComparisonService.Compare(previous, current);

        Assert.Contains("192.168.1.35", comparison.NewAddresses);
        Assert.Contains("192.168.1.50", comparison.NewAddresses);
        Assert.DoesNotContain("192.168.1.25", comparison.NewAddresses);
        Assert.Contains("192.168.1.30", comparison.NotObservedAddresses);
        Assert.Contains("192.168.1.40", comparison.NotObservedAddresses);
        Assert.Equal(["00:11:22:33:44:66"], comparison.IpChanges.Select(change => change.MacAddress));
        Assert.Equal("192.168.1.20", comparison.IpChanges[0].PreviousAddress);
        Assert.Equal("192.168.1.25", comparison.IpChanges[0].CurrentAddress);
        Assert.Empty(ScanComparisonService.Compare(null, current).NewAddresses);
    }

    [Fact]
    public void Csv_cells_neutralize_formulas_and_follow_rfc4180()
    {
        Assert.Equal("'=1+1", NetworkReportExporter.CsvCell("=1+1"));
        Assert.Equal("'@SUM(A1)", NetworkReportExporter.CsvCell("@SUM(A1)"));
        Assert.Equal("'  +cmd", NetworkReportExporter.CsvCell("  +cmd"));
        Assert.Equal("'-2+3", NetworkReportExporter.CsvCell("-2+3"));
        Assert.Equal("'\t=cmd", NetworkReportExporter.CsvCell("\t=cmd"));
        Assert.Equal("\"a,b\"", NetworkReportExporter.CsvCell("a,b"));
        Assert.Equal("\"a\"\"b\"", NetworkReportExporter.CsvCell("a\"b"));
        Assert.Equal("192.168.1.10", NetworkReportExporter.CsvCell("192.168.1.10"));
    }

    [Fact]
    public async Task Csv_and_txt_exports_are_localized_use_invariant_numbers_and_utf8_bom()
    {
        var host = new HostResult
        {
            Address = IPAddress.Parse("192.168.1.20"),
            Hostname = "=HYPERLINK(\"http://evil\")",
            MacAddress = "00:11:22:33:44:55",
            Vendor = "Fixture\tVendor",
            LatencyMs = 12.5,
            State = DiscoveryState.Detected,
            Method = DiscoveryMethod.Icmp,
            EvidenceType = DiscoveryEvidenceType.IcmpEcho,
            EvidenceFreshness = DiscoveryEvidenceFreshness.CurrentOperation,
            Services = [new ServiceProbeResult(80, ServicePortState.Open)],
            IsGateway = true,
        };
        var run = Run(devices: [NetworkScanDevice.FromHost(host)]);
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        var en = CultureInfo.GetCultureInfo("en-US");
        using var root = new TempDirectory();
        var csvPath = Path.Combine(root.Path, "report.csv");
        var txtPath = Path.Combine(root.Path, "report.txt");

        await NetworkReportExporter.WriteCsvAsync(csvPath, [host], pt);
        await NetworkReportExporter.WriteTxtAsync(txtPath, run, [host], en, DateTimeOffset.Now);

        var csvBytes = File.ReadAllBytes(csvPath);
        var txtBytes = File.ReadAllBytes(txtPath);
        Assert.Equal(0xEF, csvBytes[0]);
        Assert.Equal(0xBB, csvBytes[1]);
        Assert.Equal(0xBF, csvBytes[2]);
        Assert.Equal(0xEF, txtBytes[0]);
        Assert.Equal(0xBB, txtBytes[1]);
        Assert.Equal(0xBF, txtBytes[2]);

        var csv = Encoding.UTF8.GetString(csvBytes, 3, csvBytes.Length - 3);
        Assert.Contains(NetworkReportExporter.Text(pt, "Network.Column.State"), csv);
        Assert.Contains("\"'=HYPERLINK(\"\"http://evil\"\")\"", csv);
        Assert.Contains("12.5", csv);
        Assert.DoesNotContain("12,5", csv);
        Assert.Contains("80: " + NetworkReportExporter.Text(pt, "Network.Port.Open"), csv);

        var txt = Encoding.UTF8.GetString(txtBytes, 3, txtBytes.Length - 3);
        Assert.Contains(NetworkReportExporter.Text(en, "Network.Export.ReportTitle"), txt);
        Assert.Contains(NetworkReportExporter.Text(en, "Network.Export.Privacy"), txt);
        Assert.Contains(NetworkReportExporter.Text(en, "Network.State.Detected"), txt);
        Assert.Contains("192.168.1.20", txt);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
