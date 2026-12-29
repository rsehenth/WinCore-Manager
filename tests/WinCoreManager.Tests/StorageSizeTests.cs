using System.Globalization;
using System.Text.Json;
using WinCoreManager.Localization;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Tests;

public sealed class StorageSizeTests
{
    [Theory]
    [InlineData("pt-BR", 1_536L, "1,54 KB")]
    [InlineData("en-US", 1_048_576L, "1.05 MB")]
    [InlineData("pt-BR", 1_000_000_000L, "1 GB")]
    [InlineData("en-US", 999_990_000L, "999.99 MB")]
    public void Size_uses_decimal_thresholds_and_culture(string language, long bytes, string expected)
    {
        Assert.Equal(expected, StorageSize.Format(bytes, CultureInfo.GetCultureInfo(language)));
        Assert.Equal(1, StorageSize.Megabytes(1_000_000));
        Assert.Equal(1, StorageSize.Gigabytes(1_000_000_000));
    }

    [Theory]
    [InlineData(1_023L, "1023 B")]
    [InlineData(134_217_728L, "128 MiB")]
    [InlineData(34_359_738_368L, "32 GiB")]
    public void Memory_is_binary_while_the_same_bytes_on_a_disk_stay_decimal(long bytes, string expected)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal(expected, StorageSize.FormatMemory(bytes, culture));
        Assert.Equal(expected, HardwareReading.Create("ram", "", (ulong)bytes, "", default, "B").Render(culture));
        Assert.Equal(StorageSize.Format(bytes, culture), HardwareReading.Create("disk/0", "", (ulong)bytes, "", default, "B").Render(culture));
    }

    [Theory]
    [InlineData("pt-BR", 0L, 90_177_536L, "0 / 90 MB")]
    [InlineData("en-US", 3_200_000L, 6_600_000L, "3.2 / 6.6 MB")]
    [InlineData("pt-BR", 1_200L, 2_400L, "1,2 / 2,4 KB")]
    [InlineData("pt-BR", 15L, 20L, "15 / 20 B")]
    public void Progress_pair_keeps_one_unit_and_never_overstates_the_downloaded_value(
        string language, long downloaded, long total, string expected)
    {
        Assert.Equal(expected, StorageSize.FormatPair(downloaded, total, CultureInfo.GetCultureInfo(language)));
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
