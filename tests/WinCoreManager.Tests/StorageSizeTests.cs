using System.Globalization;
using System.Text.Json;
using WinCoreManager.Localization;
using WinCoreManager.Services.Benchmark;

namespace WinCoreManager.Tests;

public sealed class StorageSizeTests
{
    [Theory]
    [InlineData("pt-BR", 1_536L, "1,54 KB")]
    [InlineData("en-US", 1_536L, "1.54 KB")]
    [InlineData("pt-BR", 1_048_576L, "1,05 MB")]
    [InlineData("en-US", 1_048_576L, "1.05 MB")]
    [InlineData("pt-BR", 1_000_000_000L, "1 GB")]
    [InlineData("en-US", 999_999_999L, "1 GB")]
    [InlineData("en-US", 999_990_000L, "999.99 MB")]
    public void Size_uses_decimal_thresholds_and_culture(string language, long bytes, string expected)
    {
        Assert.Equal(expected, StorageSize.Format(bytes, CultureInfo.GetCultureInfo(language)));
        Assert.Equal(1, StorageSize.Megabytes(1_000_000));
        Assert.Equal(1, StorageSize.Gigabytes(1_000_000_000));
    }

    [Theory]
    [InlineData("pt-BR", "1,61 GB")]
    [InlineData("en-US", "1.61 GB")]
    public void History_converts_the_explicit_binary_quantity_only_on_display(string language, string expected)
    {
        const string source = @"1,5 GiB (D:\evidence\1 GiB.txt)";
        Assert.Equal(expected + @" (D:\evidence\1 GiB.txt)",
            StorageSize.ConvertLegacyHistory(source, CultureInfo.GetCultureInfo(language)));
    }

    [Fact]
    public void Benchmark_csv_uses_decimal_megabytes_and_json_preserves_the_technical_contract()
    {
        var run = new BenchmarkRun
        {
            Kind = BenchmarkKind.Disk, Outcome = BenchmarkOutcome.Completed, Score = 817,
            Disk = new("D:", 1024, new Dictionary<string, DiskTestResult>(), 817, 12, 1L << 30),
        };
        var csv = BenchmarkHistory.ExportCsv([run]).Split(Environment.NewLine);
        var headers = csv[0].Split(',');
        var values = csv[1].Split(',');
        Assert.Equal("1073.741824", values[Array.IndexOf(headers, "disk_size_mb")]);
        Assert.Equal("817", values[Array.IndexOf(headers, "disk")]);
        using var json = JsonDocument.Parse(BenchmarkHistory.ExportJson([run]));
        var disk = json.RootElement[0].GetProperty("disk");
        Assert.Equal(1024, disk.GetProperty("sizeMb").GetInt32());
        Assert.Equal(1L << 30, disk.GetProperty("bytesWritten").GetInt64());
        Assert.Equal(2L << 30, DiskBenchmark.RequiredFree(1L << 30, 10L << 30));
    }
}
