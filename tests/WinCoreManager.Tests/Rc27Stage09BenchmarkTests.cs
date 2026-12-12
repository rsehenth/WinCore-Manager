using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using WinCoreManager.Helpers;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

/// <summary>
/// Etapa 09 — medição reproduzível. Grava JSON quando WINCORE_STAGE09_METRICS aponta para um arquivo.
/// </summary>
public sealed class Rc27Stage09BenchmarkTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("rc27-stage09-bench");

    [Fact]
    public void RecordsSmallMediumAndLargeScenarios()
    {
        var metrics = new List<object>
        {
            MeasureBulkPopulation(),
        };

        foreach (var (name, folders, files) in new[]
                 {
                     ("small", 1, 5),
                     ("medium", 20, 20),
                     ("large", 120, 40),
                 })
        {
            metrics.Add(MeasureFileScan(name, folders, files, repetitions: 10));
        }

        var json = JsonSerializer.Serialize(new
        {
            capturedAt = DateTimeOffset.UtcNow,
            commit = Environment.GetEnvironmentVariable("WINCORE_STAGE09_COMMIT") ?? "working-tree",
            runtime = Environment.Version.ToString(),
            metrics,
        }, new JsonSerializerOptions { WriteIndented = true });

        var destination = Environment.GetEnvironmentVariable("WINCORE_STAGE09_METRICS");
        if (!string.IsNullOrWhiteSpace(destination))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            File.WriteAllText(destination, json);
        }

        Assert.Contains("file-scan-", json);
    }

    public void Dispose() => _env.Dispose();

    private object MeasureBulkPopulation()
    {
        const int count = 20_000;
        var before = new List<double>();
        var after = new List<double>();
        for (var repetition = 0; repetition < 5; repetition++)
        {
            var source = Enumerable.Range(0, count).ToArray();
            var oldCollection = new ObservableCollection<int>();
            var watch = Stopwatch.StartNew();
            foreach (var item in source) oldCollection.Add(item);
            watch.Stop();
            before.Add(watch.Elapsed.TotalMilliseconds);

            var newCollection = new BulkObservableCollection<int>();
            watch.Restart();
            newCollection.AddRange(source);
            watch.Stop();
            after.Add(watch.Elapsed.TotalMilliseconds);
            Assert.Equal(count, newCollection.Count);
        }

        return new
        {
            scenario = "ui-population",
            items = count,
            before = new { medianMs = Median(before), p95Ms = P95(before) },
            after = new { medianMs = Median(after), p95Ms = P95(after) },
        };
    }

    private object MeasureFileScan(string scenario, int folders, int files, int repetitions)
    {
        var name = "Benchmark " + scenario;
        var install = Directory.CreateDirectory(Path.Combine(_env.ProgramFiles, name)).FullName;
        File.WriteAllText(Path.Combine(install, name + ".exe"), "synthetic");
        for (var folder = 0; folder < folders; folder++)
        {
            var directory = Directory.CreateDirectory(Path.Combine(install, "sub" + folder)).FullName;
            for (var file = 0; file < files; file++)
                File.WriteAllText(Path.Combine(directory, "file" + file + ".dat"), "synthetic");
        }

        var target = new PostUninstallTarget(new InstalledProgram
        {
            Name = name,
            Publisher = "Benchmark Studio",
            RegistryPath = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + name,
            InstallLocation = install,
            Kind = ProgramKind.Executable,
        }, install);

        var durations = new List<double>(repetitions);
        var probes = new List<long>(repetitions);
        var candidates = new List<int>(repetitions);
        long allocated = 0;
        for (var repetition = 0; repetition < repetitions; repetition++)
        {
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var watch = Stopwatch.StartNew();
            var result = new ResidueFileInvestigator(_env.Rules, []).Scan(target, [], null, default);
            watch.Stop();
            allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            durations.Add(watch.Elapsed.TotalMilliseconds);
            probes.Add(result.Coverage.Sum(source => (long)source.Probes));
            candidates.Add(result.Candidates.Count);
        }

        return new
        {
            scenario = "file-scan-" + scenario,
            files = folders * files + 1,
            repetitions,
            duration = new { medianMs = Median(durations), p95Ms = P95(durations) },
            probes = new { median = Median(probes), minimum = probes.Min() },
            candidates = candidates.Max(),
            allocatedBytes = allocated,
        };
    }

    private static double Median(List<double> values)
    {
        var ordered = values.OrderBy(value => value).ToArray();
        return ordered.Length == 0 ? 0 : ordered[ordered.Length / 2];
    }

    private static double Median(List<long> values)
    {
        var ordered = values.OrderBy(value => value).ToArray();
        return ordered.Length == 0 ? 0 : ordered[ordered.Length / 2];
    }

    private static double P95(List<double> values)
    {
        var ordered = values.OrderBy(value => value).ToArray();
        if (ordered.Length == 0) return 0;
        var index = (int)Math.Ceiling(0.95 * ordered.Length) - 1;
        return ordered[Math.Clamp(index, 0, ordered.Length - 1)];
    }
}
