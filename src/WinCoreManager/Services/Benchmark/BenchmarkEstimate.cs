using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace WinCoreManager.Services.Benchmark;

internal sealed record BenchmarkEstimate(int? Score, BenchmarkTier? Tier, IReadOnlyList<string> Available, string? Gpu)
{
    internal bool FullCoverage => Available.Count == 4;
}

/// <summary>Índice de hardware v1. Referências e limites em docs/BENCHMARK-ESTIMATIVA.md.</summary>
internal static partial class BenchmarkEstimator
{
    private const double CpuReference = 149.03; // Ryzen 5 5600
    private const double GpuReference = 2140.76; // GeForce RTX 3060
    private const double MemoryReference = 3200; // DDR4-3200, por barramento de 64 bits
    private const double DiskReference = 3500; // Samsung 970 EVO Plus, leitura sequencial

    private sealed record BlenderDevice(string Key, int? Cores, double Median, int Count);
    private sealed record Catalog(IReadOnlyDictionary<string, BlenderDevice> Cpu, IReadOnlyDictionary<string, BlenderDevice> Gpu);
    private static readonly Lazy<Catalog> Devices = new(ReadCatalog);

    internal static BenchmarkEstimate Estimate(HardwareFingerprint? hardware, string? mainGpu,
        BenchmarkMemoryProfile? memory, BenchmarkStorageProfile? storage)
    {
        double? cpu = null;
        if (hardware is { Cores: > 0 } h && h.Threads >= h.Cores && h.Threads <= 2L * h.Cores &&
            Devices.Value.Cpu.TryGetValue(CpuKey(h.Cpu), out var cpuDevice) &&
            (cpuDevice.Cores is null || h.Cores == cpuDevice.Cores) &&
            (ReportedCores(h.Cpu) is not { } reported || h.Cores == reported))
            cpu = cpuDevice.Median / CpuReference;

        double? gpu = mainGpu is not null && Devices.Value.Gpu.TryGetValue(GpuKey(mainGpu), out var gpuDevice)
            ? gpuDevice.Median / GpuReference : null;
        // Installed capacity verifies the module inventory. It doesn't stand in for bandwidth.
        double? ram = memory is { InstalledBytes: > 0, Type: "DDR4" or "DDR5", Speed: >= 1600 and <= 12000 }
            ? memory.Speed.Value / MemoryReference : null;
        var disk = SequentialRead(storage) / DiskReference;
        (string Id, double? Ratio, double Weight)[] inputs =
            [("cpu", cpu, .35), ("gpu", gpu, .35), ("memory", ram, .15), ("disk", disk, .15)];
        var available = inputs.Where(input => input.Ratio is not null).Select(input => input.Id).ToArray();
        int? score = cpu is null || gpu is null ? null : (int)Math.Round(1000 * Math.Exp(
            inputs.Sum(input => Math.Log(input.Ratio ?? 1) * input.Weight) /
            inputs.Where(input => input.Ratio is not null).Sum(input => input.Weight)), MidpointRounding.AwayFromZero);
        var tier = score switch
        {
            null => (BenchmarkTier?)null,
            < 650 => BenchmarkTier.Basic,
            < 1400 => BenchmarkTier.Intermediate,
            < 2300 => BenchmarkTier.HighPerformance,
            _ => BenchmarkTier.Enthusiast,
        };
        return new(score, tier, available, gpu is not null ? mainGpu : null);
    }

    internal static int? SequentialRead(BenchmarkStorageProfile? storage)
    {
        if (storage?.Model is not { } model) return null;
        var name = model.ToUpperInvariant();
        return storage.Technology switch
        {
            "NVMe" when Samsung990Pro().IsMatch(name) => 7450,
            "NVMe" when Samsung970EvoPlus().IsMatch(name) => 3500,
            "NVMe" when Sn850X().IsMatch(name) => 7300,
            "NVMe" when Sn850X8Tb().IsMatch(name) => 7200,
            "SSD SATA" when Samsung870Evo().IsMatch(name) => 560,
            "HDD" when Barracuda().IsMatch(name) => 220,
            _ => null,
        };
    }

    private static Catalog ReadCatalog()
    {
        using var source = typeof(BenchmarkEstimator).Assembly.GetManifestResourceStream("WinCoreManager.Benchmark.blender-4.5.0-windows.tsv")!;
        using var reader = new StreamReader(source);
        var cpus = new List<BlenderDevice>();
        var gpus = new List<BlenderDevice>();
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#')) continue;
            var parts = line.Split('\t');
            var name = parts[1];
            var median = double.Parse(parts[2], CultureInfo.InvariantCulture);
            var count = int.Parse(parts[3], CultureInfo.InvariantCulture);
            if (parts[0] == "cpu") cpus.Add(new(CpuKey(name), ReportedCores(name), median, count));
            else gpus.Add(new(GpuKey(name), null, median, count));
        }
        static Dictionary<string, BlenderDevice> Index(List<BlenderDevice> devices) => devices.GroupBy(device => device.Key)
            .ToDictionary(group => group.Key, group => group.MaxBy(device => device.Count)!);
        return new(Index(cpus), Index(gpus));
    }

    private static int? ReportedCores(string name) => int.TryParse(CoreCount().Match(name).Groups[1].Value, out var count) ? count : null;
    private static string CpuKey(string name) => CpuDecorations().Replace(GpuKey(name), "").Trim();
    internal static string GpuKey(string name) => Spaces().Replace(Trademark().Replace(name, ""), " ").Trim().ToUpperInvariant();

    [GeneratedRegex(@"\((?:R|TM)\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Trademark();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
    [GeneratedRegex(@"\s(\d+)[ -]CORE\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreCount();
    [GeneratedRegex(@"^\d+(?:ST|ND|RD|TH) GEN\s+|\s+(?:CPU\s+)?@.*$|\s+(?:\d+[ -]CORE(?: PROCESSOR)?|PROCESSOR|(?:WITH|W/) (?:AMD )?RADEON(?: \d+M?)? GRAPHICS)$")]
    private static partial Regex CpuDecorations();
    [GeneratedRegex(@"^SAMSUNG (?:SSD )?990 PRO(?: WITH HEATSINK)?(?: [124] ?TB)?$")]
    private static partial Regex Samsung990Pro();
    [GeneratedRegex(@"^SAMSUNG (?:SSD )?970 EVO PLUS(?: (?:[12] ?TB|250 ?GB|500 ?GB))?$")]
    private static partial Regex Samsung970EvoPlus();
    [GeneratedRegex(@"^(?:WD_BLACK|WD BLACK) SN850X (?:[124]000 ?GB|[124] ?TB)$|^WDS[124]00T2X[0H]E(?:-[A-Z0-9]+)?$")]
    private static partial Regex Sn850X();
    [GeneratedRegex(@"^(?:WD_BLACK|WD BLACK) SN850X (?:8000 ?GB|8 ?TB)$|^WDS800T2X[0H]E(?:-[A-Z0-9]+)?$")]
    private static partial Regex Sn850X8Tb();
    [GeneratedRegex(@"^SAMSUNG (?:SSD )?870 EVO(?: (?:[124] ?TB|250 ?GB|500 ?GB))?$")]
    private static partial Regex Samsung870Evo();
    [GeneratedRegex(@"^ST2000DM008(?:-[A-Z0-9]+)?$")]
    private static partial Regex Barracuda();
}
