using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.ViewModels;
using System.Globalization;

namespace WinCoreManager.Tests;

public sealed class PostRc24Etapa2dTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(999, "999 B")]
    [InlineData(1000, "1 KB")]
    [InlineData(1024, "1.02 KB")]
    [InlineData(1000000, "1 MB")]
    [InlineData(1000000000, "1 GB")]
    [InlineData(1000000000000, "1 TB")]
    [InlineData(1000000000000000, "1 PB")]
    [InlineData(1000000000000000000, "1000 PB")]
    [InlineData(1073741824, "1.07 GB")]
    public void Process_monitor_formats_bytes_using_decimal_units(long bytes, string expected)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal(expected, ProcessMonitorViewModel.Bytes(bytes, culture: culture));
        var expectedRate = bytes >= 1_000_000_000_000_000L
            ? (bytes / 1_000_000_000_000L).ToString(culture) + " TB/s" : expected + "/s";
        Assert.Equal(expectedRate, ProcessMonitorViewModel.Bytes(bytes, true, culture));
    }

    [Fact]
    public void Process_monitor_uses_portuguese_decimal_separator_and_handles_unavailable()
    {
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        Assert.Equal("1,07 GB", ProcessMonitorViewModel.Bytes(1_073_741_824, culture: culture));
        Assert.Equal("1,02 KB/s", ProcessMonitorViewModel.Bytes(1024, true, culture));
        Assert.Equal(ProcessMonitorViewModel.L("Unavailable"), ProcessMonitorViewModel.Bytes(null));
        Assert.Equal(ProcessMonitorViewModel.L("Unavailable"), ProcessMonitorViewModel.Bytes(double.NaN));
    }

    [Fact]
    public void Winget_binary_input_remains_binary_before_decimal_display()
    {
        var progress = new WinGetDownloadProgress();
        Assert.True(progress.Observe("1 MiB / 2 MiB", 0));
        var sample = progress.Read(0)!.Value;
        Assert.Equal(1_048_576, sample.Downloaded);
        Assert.Equal(2_097_152, sample.Total);
        Assert.Equal("1.05 MB", StorageSize.Format((decimal)sample.Downloaded, System.Globalization.CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("1,0 / 2,1 MB", UpdatesViewModel.FormatDownloadAmount(sample.Downloaded, sample.Total));
        Assert.Equal("1.0 of 2.1 MB", PresentationText.Translate(
            UpdatesViewModel.FormatDownloadAmount(sample.Downloaded, sample.Total), CultureInfo.GetCultureInfo("en-US")));
    }

    [Fact]
    public void Cpu_binary_rate_is_converted_to_decimal_without_mutating_the_source()
    {
        const double binaryRate = 100;
        Assert.Equal(104.8576, StorageSize.BinaryMegabytesToDecimal(binaryRate), 8);
        Assert.Equal(100, binaryRate);
    }

    [Fact]
    public void Cpu_csv_is_decimal_while_json_retains_the_internal_value()
    {
        var rates = new Dictionary<string, double> { ["sha256"] = 100 };
        var run = new BenchmarkRun { Cpu = new CpuResult(rates, rates, null, null, null, 1, 1, false, 1, false, null, [], 1) };
        var lines = BenchmarkHistory.ExportCsv([run]).Split(Environment.NewLine);
        var column = Array.IndexOf(lines[0].Split(','), "cpu_sha256_st");
        Assert.Equal("104.8576", lines[1].Split(',')[column]);
        Assert.Contains("\"sha256\": 100", BenchmarkHistory.ExportJson([run]));
        Assert.Equal(100, rates["sha256"]);
    }

    [Theory]
    [InlineData("1,2 GB/s", "1.2 GB/s")]
    [InlineData("1,2 TB/s", "1.2 TB/s")]
    public void Transfer_rate_is_localized(string source, string expected) =>
        Assert.Equal(expected, PresentationText.Translate(source, CultureInfo.GetCultureInfo("en-US")));

    [Fact]
    public void Very_large_values_keep_the_approved_units_and_legacy_binary_input()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("1,000 / 2,000 PB", StorageSize.FormatPair(1_000_000_000_000_000_000m, 2_000_000_000_000_000_000m, en));
        Assert.Equal("1152.92 PB", StorageSize.ConvertLegacyHistory("1 EiB", en));
        Assert.Equal("1000 TB/s", StorageSize.FormatRate(1_000_000_000_000_000m, en));
    }
}
