namespace WinCoreManager.Services.Benchmark;

/// <summary>Compatibility rule for network runs recorded by the retired built-in speed test.</summary>
internal static class InternetTestResults
{
    /// <summary>Per-direction byte cap the retired engine enforced; legacy records above it are not comparable.</summary>
    public const long DefaultCapBytes = 200L * 1000 * 1000;
    public const long TotalDefaultCapBytes = DefaultCapBytes * 2;

    public static bool IsCompatibleNetworkRun(BenchmarkRun run) =>
        run.Outcome == BenchmarkOutcome.Completed && run.Network is { } result &&
        run.Methodology == BenchmarkScoring.Methodology &&
        result.DownBytes >= 0 && result.UpBytes >= 0 &&
        result.DownBytes <= DefaultCapBytes &&
        result.UpBytes <= DefaultCapBytes;

    public static BenchmarkRun? LatestCompatible(IEnumerable<BenchmarkRun> runs) =>
        runs.FirstOrDefault(IsCompatibleNetworkRun);
}
