namespace WinCoreManager.Services.Benchmark;

internal sealed record BenchmarkComposition(int Score, IReadOnlyDictionary<string, BenchmarkRun> Components);

/// <summary>Selects measured results for the current machine. A composition is never a history record.</summary>
internal static class BenchmarkOverview
{
    private static readonly (BenchmarkKind Kind, string Component)[] Parts =
        [(BenchmarkKind.Cpu, "cpu"), (BenchmarkKind.Gpu, "gpu"), (BenchmarkKind.Memory, "memory"), (BenchmarkKind.Disk, "disk")];

    internal static BenchmarkRun? Complete(IEnumerable<BenchmarkRun> runs, HardwareFingerprint? hardware, DiskTarget? drive) =>
        CompatibleComplete(runs, hardware, drive).MaxBy(run => run.At);

    internal static IEnumerable<BenchmarkRun> CompatibleComplete(IEnumerable<BenchmarkRun> runs, HardwareFingerprint? hardware, DiskTarget? drive) =>
        runs.Where(run => run.Kind == BenchmarkKind.Full && IsCompleted(run, hardware) && run.Score is > 0 &&
            run.Missing is { Count: 0 } && Parts.All(part => HasComponent(run, part.Kind, hardware, drive)));

    internal static BenchmarkComposition? Compose(IReadOnlyList<BenchmarkRun> runs, HardwareFingerprint? hardware, DiskTarget? drive)
    {
        var candidates = runs.Where(run => IsCompleted(run, hardware)).ToLookup(run => run.Kind);
        var components = new Dictionary<string, BenchmarkRun>(StringComparer.Ordinal);
        foreach (var (kind, component) in Parts)
        {
            var run = candidates[kind].Where(run => HasComponent(run, kind, hardware, drive)).MaxBy(run => run.At);
            if (run is null) return null;
            components.Add(component, run);
        }
        var scores = components.ToDictionary(entry => entry.Key, entry => entry.Value.ComponentScore(entry.Key));
        return BenchmarkScoring.Overall(scores, out _) is { } score ? new(score, components) : null;
    }

    private static bool IsCompleted(BenchmarkRun run, HardwareFingerprint? current) =>
        run.Outcome == BenchmarkOutcome.Completed && !run.Partial && run.Methodology == BenchmarkScoring.Methodology &&
        run.EngineVersion == BenchmarkScoring.EngineVersion && run.Hardware is { } saved && current is { } hardware &&
        hardware.Cores > 0 && hardware.Threads >= hardware.Cores && hardware.RamBytes > 0 && !string.IsNullOrWhiteSpace(hardware.Cpu) &&
        string.Equals(saved.Cpu, hardware.Cpu, StringComparison.OrdinalIgnoreCase) && saved.Cores == hardware.Cores &&
        saved.Threads == hardware.Threads && saved.Hybrid == hardware.Hybrid && saved.RamBytes == hardware.RamBytes &&
        saved.RamConfiguration == hardware.RamConfiguration && AdapterKeys(saved.Gpu).SetEquals(AdapterKeys(hardware.Gpu));

    private static bool HasComponent(BenchmarkRun run, BenchmarkKind kind, HardwareFingerprint? hardware, DiskTarget? drive) => kind switch
    {
        BenchmarkKind.Cpu => run.Cpu is { Score: > 0 } cpu && cpu.Cores == hardware?.Cores && cpu.Threads == hardware.Threads && cpu.Hybrid == hardware.Hybrid,
        BenchmarkKind.Gpu => run.Gpu is { Score: > 0, Software: false, Resolution: GpuBenchmark.Resolution, Renderer.Length: > 0 } gpu &&
            !GpuBenchmark.IsSoftware(gpu.Renderer) && AdapterKeys(hardware?.Gpu).Contains(BenchmarkEstimator.GpuKey(gpu.Renderer)),
        BenchmarkKind.Memory => run.Memory?.Score is > 0,
        BenchmarkKind.Disk => run.Disk is { Score: > 0, TargetFingerprint.Length: > 0 } disk &&
            disk.TargetFingerprint == drive?.Inventory?.Fingerprint && DiskBenchmark.SizesMb.Contains(disk.SizeMb),
        _ => false,
    };

    private static HashSet<string> AdapterKeys(string? names) => (names ?? "").Split('·', StringSplitOptions.RemoveEmptyEntries)
        .Select(BenchmarkEstimator.GpuKey).Where(key => key.Length > 0).ToHashSet(StringComparer.Ordinal);
}
