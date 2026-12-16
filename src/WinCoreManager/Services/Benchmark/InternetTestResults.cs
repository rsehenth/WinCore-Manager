namespace WinCoreManager.Services.Benchmark;

internal static class InternetTestResults
{
    public const long TotalDefaultCapBytes = NetworkBenchmark.DefaultCapBytes * 2;

    public static bool IsCompatibleNetworkRun(BenchmarkRun run) =>
        run.Outcome == BenchmarkOutcome.Completed && run.Network is { } result &&
        run.Methodology == BenchmarkScoring.Methodology &&
        result.DownBytes >= 0 && result.UpBytes >= 0 &&
        result.DownBytes <= NetworkBenchmark.DefaultCapBytes &&
        result.UpBytes <= NetworkBenchmark.DefaultCapBytes;

    public static BenchmarkRun? LatestCompatible(IEnumerable<BenchmarkRun> runs) =>
        runs.FirstOrDefault(IsCompatibleNetworkRun);
}
