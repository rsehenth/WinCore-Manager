using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using WinCoreManager.Localization;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.Network;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

// Testes do módulo Benchmark. Nenhum teste aqui executa benchmark intensivo nem estresse real: as durações são reduzidas
// (frações de segundo), os discos usam arquivos de 1 MB numa pasta temporária própria e a telemetria é simulada.

public sealed partial class BenchmarkScoringTests
{
    [Fact]
    public void Reference_values_score_1000_and_twice_as_fast_scores_2000()
    {
        Assert.Equal(1000, BenchmarkScoring.CpuPart(BenchmarkScoring.CpuSingleRef, multi: false));
        Assert.Equal(2000, BenchmarkScoring.CpuPart(BenchmarkScoring.CpuMultiRef.ToDictionary(r => r.Key, r => r.Value * 2), multi: true));
        Assert.Equal(1000, BenchmarkScoring.Gpu(BenchmarkScoring.GpuRef.Fill, BenchmarkScoring.GpuRef.Geometry));
        var m = BenchmarkScoring.MemoryRef;
        Assert.Equal(1000, BenchmarkScoring.Memory(m.Copy, m.Read, m.Write, m.Latency));
        // latência menor que a referência melhora a nota (peso 0,2)
        Assert.True(BenchmarkScoring.Memory(m.Copy, m.Read, m.Write, m.Latency / 2) > 1000);
        var disk = new Dictionary<string, DiskTestResult>
        {
            ["seq_q8"] = new(6000, 5000, null, null, null, null),
            ["rnd_q32"] = new(300, null, null, null, null, null),
            ["rnd_q1"] = new(42, 75, null, null, null, null),
        };
        Assert.Equal(1000, BenchmarkScoring.Disk(disk));
    }

    [Fact]
    public void Weighted_geometric_mean_skips_missing_and_invalid_values()
    {
        Assert.Null(BenchmarkScoring.Geo([]));
        Assert.Null(BenchmarkScoring.Geo([(null, 1), (0, 1), (-1, 1), (double.NaN, 1)]));
        Assert.Equal(2, BenchmarkScoring.Geo([(2, 1), (null, 5)])!.Value, 6);
        Assert.Equal(Math.Sqrt(8), BenchmarkScoring.Geo([(2, 1), (4, 1)])!.Value, 6);
        Assert.Equal(1000, BenchmarkScoring.Cpu(1000, 1000));
        Assert.Equal(800, BenchmarkScoring.Cpu(800, null));
        Assert.Null(BenchmarkScoring.Geo([(2, -1), (4, 0)]));
        Assert.Null(BenchmarkScoring.Points(double.PositiveInfinity));
        Assert.Null(BenchmarkScoring.Points(double.NaN));
        Assert.Equal(int.MaxValue, BenchmarkScoring.Points(1e30));
        Assert.Equal(1000, BenchmarkScoring.Cpu(0, 1000));
        Assert.Equal(1000, BenchmarkScoring.Cpu(-5, 1000));
        Assert.Null(BenchmarkScoring.Cpu(0, -1));
    }

    [Fact]
    public void Overall_score_is_partial_and_lists_missing_components_without_estimating_them()
    {
        var all = BenchmarkScoring.Overall(new Dictionary<string, int?> { ["cpu"] = 1000, ["gpu"] = 1000, ["disk"] = 1000, ["memory"] = 1000 },
            out var none);
        Assert.Equal(1000, all);
        Assert.Empty(none);
        var partial = BenchmarkScoring.Overall(new Dictionary<string, int?> { ["cpu"] = 2000, ["gpu"] = null, ["disk"] = 2000, ["memory"] = 2000 },
            out var missing);
        Assert.Equal(2000, partial); // pesos renormalizados, nada estimado para a GPU
        Assert.Equal(["gpu"], missing);
        Assert.Null(BenchmarkScoring.Overall(new Dictionary<string, int?>(), out var everything));
        Assert.Equal(4, everything.Count);
    }

    [Fact]
    public void Weights_follow_the_documented_methodology()
    {
        Assert.Equal(1.0, BenchmarkScoring.OverallWeights.Values.Sum(), 6);
        Assert.Equal(.30, BenchmarkScoring.OverallWeights["cpu"]);
        Assert.Equal(.30, BenchmarkScoring.OverallWeights["gpu"]);
        Assert.Equal(.25, BenchmarkScoring.OverallWeights["disk"]);
        Assert.Equal(.15, BenchmarkScoring.OverallWeights["memory"]);
        Assert.Equal("WCS-1", BenchmarkScoring.Methodology);
        var doc = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "BENCHMARK.md"));
        Assert.Contains(BenchmarkScoring.Methodology, doc);
        foreach (var value in BenchmarkScoring.CpuSingleRef.Values.Concat(BenchmarkScoring.DiskRef.Values))
            Assert.Contains(value.ToString(CultureInfo.InvariantCulture), doc);
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WinCoreManager.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException();
    }
}

public sealed partial class BenchmarkScoringTests
{
    [Fact]
    public void Blake2b_matches_rfc7693_vectors()
    {
        Assert.Equal("ba80a53f981c4d0d6a2797b69f12f6e94c212f14685ac4b74b12bb6fdbffa2d17d87c5392aab792dc252d5de4533cc9518d38aa8dbf1925ab92386edd4009923",
            Convert.ToHexStringLower(Blake2b.Hash("abc"u8)));
        Assert.Equal("786a02f742015903c6c6fd852552d272912f4740e15847618a86e217f71f5419d25e1031afee585313896444934eb04b903a685b1448b755d56f701afe9be2ce",
            Convert.ToHexStringLower(Blake2b.Hash([])));
        // mais de um bloco e tamanho não múltiplo de 128
        Assert.Equal(64, Blake2b.Hash(new byte[1000]).Length);
        Assert.NotEqual(Blake2b.Hash(new byte[128]), Blake2b.Hash(new byte[129]));
    }

    [Fact]
    public void Topology_parser_reads_hybrid_smt_cores_across_processor_groups()
    {
        var buffer = new List<byte>();
        Core(buffer, efficiency: 1, smt: true, (0, 0b11));          // P-core com SMT, grupo 0
        Core(buffer, efficiency: 0, smt: false, (0, 1UL << 2));      // E-core, grupo 0
        Core(buffer, efficiency: 0, smt: false, (1, 1UL << 63));     // grupo 1, processador 63
        var other = new byte[24];
        BinaryPrimitives.WriteInt32LittleEndian(other, 2); // relação de cache: ignorada
        BinaryPrimitives.WriteInt32LittleEndian(other.AsSpan(4), 24);
        buffer.AddRange(other);

        var cores = CpuTopology.Parse(buffer.ToArray());

        Assert.Equal(3, cores.Count);
        Assert.Equal([new LogicalProcessor(0, 0), new LogicalProcessor(0, 1)], cores[0].Processors);
        Assert.True(cores[0].Smt);
        Assert.Equal(1, cores[0].EfficiencyClass);
        Assert.Equal(new LogicalProcessor(1, 63), cores[2].Processors.Single());
        Assert.Empty(CpuTopology.Parse(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 })); // tamanho 0 não entra em laço
    }

    private static void Core(List<byte> buffer, byte efficiency, bool smt, params (ushort Group, ulong Mask)[] groups)
    {
        var size = 32 + 16 * Math.Max(1, groups.Length);
        size = Math.Max(size, 48);
        var entry = new byte[size];
        BinaryPrimitives.WriteInt32LittleEndian(entry, 0);
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(4), size);
        entry[8] = (byte)(smt ? 1 : 0);
        entry[9] = efficiency;
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(30), (ushort)groups.Length);
        for (var i = 0; i < groups.Length; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(32 + i * 16), groups[i].Mask);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(40 + i * 16), groups[i].Group);
        }
        buffer.AddRange(entry);
    }

    [Fact]
    public void Real_topology_covers_every_logical_processor()
    {
        var cores = CpuTopology.Read();
        Assert.Equal(Environment.ProcessorCount, cores.Sum(c => c.Processors.Count));
    }

    [Fact]
    public void Kernels_produce_correct_data_and_round_trip()
    {
        var target = new byte[CpuBenchmark.Text.Length];
        Assert.Equal(CpuBenchmark.Text.Length, CpuBenchmark.Decompress(CpuBenchmark.Compressed, target));
        Assert.Equal(CpuBenchmark.Text, target);
        foreach (var kernel in CpuBenchmark.Kernels) Assert.True(CpuBenchmark.Kernel(kernel)() > 0);
    }

    [Fact]
    public void Short_cpu_run_reports_real_units_and_per_core_scaling()
    {
        var topology = new[] { new PhysicalCore(0, false, [new LogicalProcessor(0, 0)]), new PhysicalCore(0, false, [new LogicalProcessor(0, 1)]) };
        var phases = new List<BenchmarkProgress>();
        var result = CpuBenchmark.Run(new Sync<BenchmarkProgress>(phases.Add), CancellationToken.None, scale: 0.02, topology);
        Assert.Equal(CpuBenchmark.Kernels.Order(), result.Single.Keys.Order());
        Assert.All(result.Multi.Values, v => Assert.True(v > 0));
        Assert.Equal(2, result.Threads);
        Assert.Equal(2, result.PerCore.Count);
        Assert.NotNull(result.Score);
        Assert.Contains(phases, p => p.Phase == "cpu.multi.zlib_d" && p.Unit == "MB/s");
    }

    [Fact]
    public void Cancelled_kernel_stops_all_threads_and_throws()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var clock = Stopwatch.StartNew();
        Assert.Throws<OperationCanceledException>(() => CpuBenchmark.RunKernel("sha256",
            [null, null], TimeSpan.FromSeconds(30), null, cancel.Token));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
    }
}

public sealed partial class BenchmarkScoringTests
{
    [Fact]
    public void Buffer_size_adapts_to_free_memory_and_refuses_when_unsafe()
    {
        Assert.Equal(256L << 20, MemoryBenchmark.BufferSize(8UL << 30));
        Assert.Equal(128L << 20, MemoryBenchmark.BufferSize(2UL << 30));
        Assert.Equal(0, MemoryBenchmark.BufferSize(512UL << 20));
        var e = Assert.Throws<BenchmarkUnavailableException>(() => MemoryBenchmark.Run(null, CancellationToken.None, 0.02, availableOverride: 512UL << 20));
        Assert.Equal("Benchmark.Error.MemoryLow", e.Key);
    }

    [Fact]
    public void Pointer_chase_visits_every_line_in_one_cycle()
    {
        const int lines = 256;
        var next = MemoryBenchmark.ChaseLinks(lines, new Random(1));
        var seen = new HashSet<long>();
        long p = 0;
        for (var i = 0; i < lines; i++) { Assert.True(seen.Add(p)); p = next[p / 64]; }
        Assert.Equal(0, p);
    }
}

/// <summary>
/// Real unbuffered, write-through I/O at queue depth 32 on the local drive, so they run only on demand:
/// set WINCORE_REAL_DISK_IO=1, preferably in the homologation VM. The 2026-12-11 bugchecks (0x3B) were not caused by
/// these tests: they recurred with them skipped and came from NtRenameKey (see ResidueRegistryMutation.MoveRegistryLeaf).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class RealDiskIoFactAttribute : FactAttribute
{
    public RealDiskIoFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WINCORE_REAL_DISK_IO") != "1")
            Skip = "Real disk benchmark I/O is opt-in (set WINCORE_REAL_DISK_IO=1): it stresses the real drive.";
    }
}

public sealed class BenchmarkDiskTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "wincore-bench-tests", Guid.NewGuid().ToString("N"));
    private string Folder => Path.Combine(_base, DiskBenchmark.FolderName);
    private string Root => Path.GetPathRoot(_base)!;

    public BenchmarkDiskTests() => Directory.CreateDirectory(_base);

    public void Dispose()
    {
        foreach (var dir in new DirectoryInfo(_base).EnumerateDirectories())
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) dir.Delete(); // remove só o link, nunca o destino
        Directory.Delete(_base, recursive: true);
    }

    [RealDiskIoFact]
    public void Tiny_run_measures_all_four_tests_and_leaves_nothing_behind()
    {
        var result = DiskBenchmark.RunIn(Root, Folder, 1 << 20, null, CancellationToken.None, scale: 0.02);
        Assert.Equal(["rnd_q1", "rnd_q32", "seq_q1", "seq_q8"], result.Tests.Keys.Order().ToArray());
        Assert.All(result.Tests, t => Assert.True(t.Value.Read > 0 && t.Value.Write > 0, $"{t.Key}: {t.Value}"));
        Assert.NotNull(result.Tests["rnd_q32"].ReadIops);
        Assert.NotNull(result.Tests["rnd_q1"].ReadLatencyUs);
        // escrita limitada: preparação (1 MB) + no máximo exatamente 1 MB por teste de escrita (5 MB total)
        Assert.InRange(result.BytesWritten, 1 << 20, 5 * (1 << 20));
        Assert.False(Directory.Exists(Folder)); // a pasta criada pelo teste foi removida
    }

    [RealDiskIoFact]
    public void Cancellation_removes_the_temporary_file_and_folder()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => DiskBenchmark.RunIn(Root, Folder, 1 << 20, null, cancel.Token, 1));
        Assert.False(Directory.Exists(Folder));
    }

    [RealDiskIoFact]
    public void Existing_user_files_in_the_folder_are_never_touched()
    {
        Directory.CreateDirectory(Folder);
        var user = Path.Combine(Folder, "notes.txt");
        File.WriteAllText(user, "keep");
        var mine = Path.Combine(Folder, $"{DiskBenchmark.FilePrefix}{Environment.ProcessId}-{Guid.NewGuid():N}.tmp");
        File.WriteAllText(mine, "in use");
        var stale = Path.Combine(Folder, $"{DiskBenchmark.FilePrefix}999999-{Guid.NewGuid():N}.tmp");
        File.WriteAllText(stale, "left by a crash");
        var nonGuid = Path.Combine(Folder, $"{DiskBenchmark.FilePrefix}999999-not-a-guid.tmp");
        File.WriteAllText(nonGuid, "keep non-guid");

        DiskBenchmark.RunIn(Root, Folder, 1 << 20, null, CancellationToken.None, scale: 0.01);

        Assert.Equal("keep", File.ReadAllText(user));
        Assert.True(File.Exists(mine));      // processo vivo: preservado
        Assert.False(File.Exists(stale));    // processo inexistente + GUID válido: varrido
        Assert.True(File.Exists(nonGuid));   // formato não-GUID: preservado
        Assert.True(Directory.Exists(Folder)); // pasta que já existia não é removida
    }

    [Fact]
    public void Junction_in_place_of_the_test_folder_is_refused()
    {
        var target = Path.Combine(_base, "elsewhere");
        Directory.CreateDirectory(target);
        // junction: não exige privilégio de link simbólico
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Folder}\" \"{target}\"")
               { CreateNoWindow = true, UseShellExecute = false })!) mklink.WaitForExit();
        Assert.True(new DirectoryInfo(Folder).Attributes.HasFlag(FileAttributes.ReparsePoint));
        var e = Assert.Throws<BenchmarkUnavailableException>(() => DiskBenchmark.RunIn(Root, Folder, 1 << 20, null, CancellationToken.None, 0.01));
        Assert.Equal("Benchmark.Error.DiskPath", e.Key);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
    }

    [Fact]
    public void Folder_must_be_the_product_folder_on_the_selected_volume()
    {
        Assert.Throws<BenchmarkUnavailableException>(() => DiskBenchmark.EnsureFolder(Root, Path.Combine(_base, "Other")));
        Assert.Throws<BenchmarkUnavailableException>(() => DiskBenchmark.EnsureFolder("Z:\\", Folder));
        Assert.Equal(@"E:\" + DiskBenchmark.FolderName, DiskBenchmark.FolderFor("e:", @"C:\Users\x\AppData\Local\Temp"));
        Assert.Equal(Path.Combine(@"C:\Temp", DiskBenchmark.FolderName), DiskBenchmark.FolderFor("C:", @"C:\Temp"));
        Assert.Equal((5L << 30) + (1L << 30), DiskBenchmark.RequiredFree(5L << 30, 10L << 30));
        Assert.Equal((1L << 30) + (50L << 30), DiskBenchmark.RequiredFree(1L << 30, 1000L << 30));
    }

    [Fact]
    public void Public_entry_validates_size_and_free_space()
    {
        var target = new DiskTarget(Root[..2], "", "", 0, 0, false);
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskBenchmark.Run(target, 3, null, CancellationToken.None));
        var drive = new DriveInfo(Root);
        if (drive.AvailableFreeSpace < DiskBenchmark.RequiredFree(4096L << 20, drive.TotalSize))
        {
            var e = Assert.Throws<BenchmarkUnavailableException>(() => DiskBenchmark.Run(target, 4096, null, CancellationToken.None));
            Assert.Equal("Benchmark.Error.DriveSpace", e.Key);
        }
        Assert.True(4096 % DiskBenchmark.SectorSize(Root) == 0);
    }
}

public sealed partial class BenchmarkScoringTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wincore-bench-history", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "benchmarks.json");

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static BenchmarkRun Run(DateTimeOffset at, int? score = 900) => new()
    {
        Kind = BenchmarkKind.Full, At = at, Outcome = BenchmarkOutcome.Completed, Score = score, Seconds = 70,
        Hardware = new("CPU", 8, 16, false, 32UL << 30, "GPU", "Windows"),
        Cpu = new(new Dictionary<string, double> { ["sha256"] = 1200 }, new Dictionary<string, double> { ["sha256"] = 9000 }, 900, 1100, 1030,
            16, 8, false, 1, true, 7.5, [new CoreScaling(0, 1.6, [0.9, 0.7])], 15),
        Disk = new("C:", 1024, new Dictionary<string, DiskTestResult> { ["seq_q8"] = new(3000, 2000, null, null, null, null) }, 700, 30, 5L << 30),
        Stress = new(StressTarget.Cpu, StressIntensity.Full, 5, 300, StressStopReason.Completed, null, 0, 16, 80, null, 4500, 4300, null, null,
            null, 10, 9, null, null, [new ThrottleEvent("cpu", "thermal", 12)], [new StressSample(1, 100, 4500, 70, null, null, null, null)]),
    };

    [Fact]
    public void Runs_round_trip_newest_first_and_can_be_deleted_and_cleared()
    {
        var history = new BenchmarkHistory(FilePath);
        var older = history.Save(Run(DateTimeOffset.Now.AddDays(-1), 800));
        var newer = history.Save(Run(DateTimeOffset.Now));
        var same = history.Save(Run(newer.At));
        Assert.NotEqual(newer.Id, same.Id);
        var loaded = new BenchmarkHistory(FilePath).Load();
        Assert.Equal(3, loaded.Count);
        Assert.Equal(older.Id, loaded[^1].Id);
        Assert.Equal(1030, loaded[0].Cpu!.Score);
        Assert.Equal(StressStopReason.Completed, loaded[0].Stress!.Reason);
        Assert.Equal(BenchmarkScoring.Methodology, loaded[0].Methodology);
        Assert.True(history.Delete(older.Id));
        Assert.False(history.Delete(older.Id));
        Assert.Equal(2, history.Clear());
        Assert.Empty(history.Load());
    }

    [Fact]
    public void Damaged_file_is_kept_aside_and_history_is_capped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");
        var history = new BenchmarkHistory(FilePath);
        Assert.Empty(history.Load());
        Assert.True(File.Exists(FilePath + ".bad"));
        for (var i = 0; i < BenchmarkHistory.MaxRuns + 5; i++) history.Save(Run(DateTimeOffset.Now.AddMinutes(-i)));
        Assert.Equal(BenchmarkHistory.MaxRuns, history.Load().Count);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void Exports_are_valid_and_csv_is_safe_for_spreadsheets()
    {
        var runs = new[] { Run(DateTimeOffset.Now) with { Id = "r1", Error = "=cmd|' /C calc'!A0, \"x\"" } };
        var json = BenchmarkHistory.ExportJson(runs);
        Assert.Contains("\"score\": 900", json);
        var csv = BenchmarkHistory.ExportCsv(runs).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, csv.Length);
        Assert.StartsWith("id,at,kind", csv[0]);
        Assert.Contains("\"'=cmd|' /C calc'!A0, \"\"x\"\"\"", csv[1]);
        Assert.Contains(",provisional,", csv[0]);
        Assert.True(BenchmarkScoring.IsProvisional(runs[0]));
        Assert.False(BenchmarkScoring.IsProvisional(runs[0] with { Cpu = null }));
        Assert.Equal("-12.5", BenchmarkHistory.Cell(-12.5));
        Assert.Equal("1234.5", BenchmarkHistory.Cell(1234.5));
        // injeção de fórmulas com espaços, tab ou CR à esquerda
        Assert.StartsWith("'", BenchmarkHistory.Cell(" =1+1"));
        Assert.StartsWith("'", BenchmarkHistory.Cell("\t=cmd|' /C calc'!A0"));
        Assert.StartsWith("\"'", BenchmarkHistory.Cell("\r+1+1"));
    }
}

public sealed partial class BenchmarkScoringTests
{
    [Fact]
    public async Task Unreachable_endpoint_fails_quickly_with_a_clear_reason()
    {
        var network = new NetworkBenchmark(new Uri("http://127.0.0.1:9/"), connectTimeout: TimeSpan.FromMilliseconds(250));
        var clock = Stopwatch.StartNew();
        var e = await Assert.ThrowsAsync<BenchmarkUnavailableException>(() => network.RunAsync(null, CancellationToken.None, 0.1));
        Assert.Equal("Benchmark.Error.NetworkUnreachable", e.Key);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Cancellation_is_honoured()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new NetworkBenchmark(new Uri("http://127.0.0.1:9/")).RunAsync(null, cancel.Token));
    }

    [Fact]
    public void Latency_uses_median_without_the_cold_first_sample_and_reports_jitter()
    {
        var (latency, jitter) = NetworkBenchmark.Summarize([90, 10, 12, 11, 13, 10]);
        Assert.Equal(11, latency);
        Assert.Equal(Math.Round((2 + 1 + 2 + 3) / 4d, 1), jitter);
        Assert.Equal("GRU", NetworkBenchmark.RayColo("8f1c2a3b4c5d6e7f-GRU"));
        Assert.Null(NetworkBenchmark.RayColo("abc"));
        Assert.Equal(200_000_000, NetworkBenchmark.DefaultCapBytes);
    }

    [Fact]
    public async Task Redirects_are_rejected_and_transfer_cap_is_strictly_enforced()
    {
        static int FreePort()
        {
            using var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            return ((IPEndPoint)l.LocalEndpoint).Port;
        }

        // 1) Redirecionamento HTTP (302) deve ser rejeitado (AllowAutoRedirect = false)
        var redirectPort = FreePort();
        using (var server = new HttpListener())
        {
            server.Prefixes.Add($"http://127.0.0.1:{redirectPort}/");
            server.Start();
            var loop = Task.Run(async () =>
            {
                try
                {
                    var ctx = await server.GetContextAsync();
                    ctx.Response.StatusCode = 302;
                    ctx.Response.RedirectLocation = "http://127.0.0.1:9/evil";
                    ctx.Response.Close();
                }
                catch (HttpListenerException) { }
            });
            var net = new NetworkBenchmark(new Uri($"http://127.0.0.1:{redirectPort}/"), capBytes: 128 * 1024, connectTimeout: TimeSpan.FromSeconds(2));
            var err = await Assert.ThrowsAsync<BenchmarkUnavailableException>(() => net.RunAsync(null, CancellationToken.None, 0.05));
            Assert.Equal("Benchmark.Error.NetworkUnreachable", err.Key);
            server.Stop();
            await loop;
        }

        // 2) Teto de bytes por direção é respeitado mesmo com 4 conexões concorrentes
        var capPort = FreePort();
        const long cap = 256 * 1024;
        var payload = new byte[64 * 1024];
        using (var server = new HttpListener())
        {
            server.Prefixes.Add($"http://127.0.0.1:{capPort}/");
            server.Start();
            using var stop = new CancellationTokenSource();
            var serve = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    HttpListenerContext ctx;
                    try { ctx = await server.GetContextAsync(); }
                    catch { break; }
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            if (ctx.Request.Url!.AbsolutePath == "/__up")
                            {
                                await ctx.Request.InputStream.CopyToAsync(Stream.Null);
                                ctx.Response.StatusCode = 200;
                            }
                            else if (ctx.Request.Url.Query.Contains("bytes=0", StringComparison.Ordinal))
                            {
                                ctx.Response.Headers["cf-meta-colo"] = "TST";
                                ctx.Response.StatusCode = 200;
                            }
                            else
                            {
                                ctx.Response.StatusCode = 200;
                                await ctx.Response.OutputStream.WriteAsync(payload);
                            }
                            ctx.Response.Close();
                        }
                        catch { try { ctx.Response.Abort(); } catch { } }
                    });
                }
            });
            var net = new NetworkBenchmark(new Uri($"http://127.0.0.1:{capPort}/"), capBytes: cap, connectTimeout: TimeSpan.FromSeconds(3));
            var result = await net.RunAsync(null, CancellationToken.None, 0.1);
            stop.Cancel();
            server.Stop();
            await serve;
            Assert.Equal("TST", result.Colo);
            Assert.InRange(result.DownBytes, 1, cap);
            Assert.InRange(result.UpBytes, 1, cap);
            Assert.InRange(result.DownBytes + result.UpBytes, 1, cap * 2);
        }
    }
}

internal sealed class FakeTelemetry(Func<TelemetrySample?> read) : IBenchmarkTelemetry
{
    public int Holds;
    public TelemetrySample? Latest => read();
    public IDisposable Hold() { Interlocked.Increment(ref Holds); return new Release(() => Interlocked.Decrement(ref Holds)); }
    private sealed class Release(Action a) : IDisposable { public void Dispose() => a(); }
}

internal sealed class Sync<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) { lock (this) report(value); }
}

public sealed partial class BenchmarkScoringTests
{
    private static TelemetrySample Sample(double? cpu = 60, double? gpu = 60, DateTimeOffset? at = null) =>
        new(at ?? DateTimeOffset.Now, 100, 4000, cpu, 99, 2000, gpu, 150, null);

    private static readonly IReadOnlyList<PhysicalCore> OneCore = [new(0, false, [new LogicalProcessor(0, 0)])];

    [Fact]
    public void Sustained_tests_require_thermal_readings_and_a_cool_start()
    {
        var limits = StressLimits.Default;
        var now = DateTimeOffset.Now;
        var longCpu = new StressPlan(StressTarget.Cpu, StressIntensity.Full, 5);
        Assert.Equal("Benchmark.Stress.Block.NoCpuTemp", StressGuard.CanStart(longCpu, limits, null, now));
        Assert.Equal("Benchmark.Stress.Block.NoCpuTemp", StressGuard.CanStart(longCpu, limits, Sample(cpu: null), now));
        Assert.Equal("Benchmark.Stress.Block.NoCpuTemp", StressGuard.CanStart(longCpu, limits, Sample(at: now.AddMinutes(-1)), now));
        Assert.Equal("Benchmark.Stress.Block.NoGpuTemp", StressGuard.CanStart(new(StressTarget.Both, StressIntensity.Full, 5), limits, Sample(gpu: null), now));
        Assert.Equal("Benchmark.Stress.Block.CpuHot", StressGuard.CanStart(longCpu, limits, Sample(cpu: 90), now));
        Assert.Equal("Benchmark.Stress.Block.TooLong", StressGuard.CanStart(new(StressTarget.Cpu, StressIntensity.Full, 60), limits, Sample(), now));
        Assert.Equal("Benchmark.Stress.Block.TooLong", StressGuard.CanStart(new(StressTarget.Cpu, StressIntensity.Moderate, 0), limits, Sample(), now));
        Assert.Null(StressGuard.CanStart(longCpu, limits, Sample(), now));
        // nenhum modo de estresse começa sem leitura térmica confiável (inclusive 1 min moderado)
        Assert.Equal("Benchmark.Stress.Block.NoCpuTemp", StressGuard.CanStart(new(StressTarget.Cpu, StressIntensity.Moderate, 1), limits, null, now));
        Assert.Equal("Benchmark.Stress.Block.NoCpuTemp", StressGuard.CanStart(new(StressTarget.Cpu, StressIntensity.Full, 1), limits, null, now));
        Assert.Equal("Benchmark.Stress.Block.NoGpuTemp",
            StressGuard.CanStart(new(StressTarget.Gpu, StressIntensity.Full, 1), limits, Sample(gpu: null), now));
        Assert.Equal("Benchmark.Stress.Block.NoGpuTemp",
            StressGuard.CanStart(new(StressTarget.Gpu, StressIntensity.Moderate, 1), limits, Sample(gpu: null), now));
        // temperaturas impossíveis ou NaN nunca passam como leitura térmica válida
        Assert.Equal("Benchmark.Stress.Block.NoGpuTemp",
            StressGuard.CanStart(new(StressTarget.Gpu, StressIntensity.Moderate, 1), limits, Sample(gpu: double.NaN), now));
        Assert.Equal("Benchmark.Stress.Block.NoGpuTemp",
            StressGuard.CanStart(new(StressTarget.Gpu, StressIntensity.Moderate, 1), limits, Sample(gpu: 0), now));
        Assert.Equal("Benchmark.Stress.Block.NoCpuTemp",
            StressGuard.CanStart(new(StressTarget.Cpu, StressIntensity.Moderate, 1), limits, Sample(cpu: -5), now));
    }

    [Fact]
    public void Guard_stops_on_heat_errors_gpu_failure_sensor_loss_and_time()
    {
        var limits = StressLimits.Default;
        var now = DateTimeOffset.Now;
        var plan = new StressPlan(StressTarget.Both, StressIntensity.Full, 5);
        StressGuard Guard() => new(plan, limits);
        var t = TimeSpan.FromSeconds(30);
        Assert.Equal(StressStopReason.None, Guard().Check(t, now, Sample(), 0, null, false).Reason);
        Assert.Equal((StressStopReason.CpuTemperature, (double?)95), Guard().Check(t, now, Sample(cpu: 95), 0, null, false));
        Assert.Equal(StressStopReason.GpuTemperature, Guard().Check(t, now, Sample(gpu: 86), 0, null, false).Reason);
        Assert.Equal(StressStopReason.CalculationErrors, Guard().Check(t, now, Sample(), 1, null, false).Reason);
        Assert.Equal(StressStopReason.GpuFailure, Guard().Check(t, now, Sample(), 0, "contextlost", false).Reason);
        Assert.Equal(StressStopReason.Cancelled, Guard().Check(t, now, Sample(), 0, null, true).Reason);
        Assert.Equal(StressStopReason.Completed, Guard().Check(TimeSpan.FromMinutes(5), now, Sample(), 0, null, false).Reason);
        Assert.Equal(StressStopReason.MaxTimeExceeded, Guard().Check(TimeSpan.FromMinutes(21), now, Sample(), 0, null, false).Reason);

        var lost = Guard();
        Assert.Equal(StressStopReason.None, lost.Check(t, now, Sample(), 0, null, false).Reason);
        Assert.Equal(StressStopReason.SensorLost, lost.Check(t, now.AddSeconds(30), Sample(at: now), 0, null, false).Reason); // leitura envelhecida
        var vanished = Guard();
        vanished.Check(t, now, Sample(), 0, null, false);
        Assert.Equal(StressStopReason.SensorLost, vanished.Check(t, now, Sample(gpu: null), 0, null, false).Reason);
        Assert.Equal(StressStopReason.None, Guard().Check(TimeSpan.FromSeconds(5), now, null, 0, null, false).Reason); // período de graça
        Assert.Equal(StressStopReason.NoThermalReading, Guard().Check(TimeSpan.FromSeconds(13), now, null, 0, null, false).Reason);
        // todos os modos exigem leitura térmica confiável e rejeitam NaN/<=0 em tempo de execução
        var fullShort = new StressGuard(new(StressTarget.Cpu, StressIntensity.Full, 1), limits);
        Assert.True(fullShort.RequiresThermal);
        Assert.Equal(StressStopReason.NoThermalReading, fullShort.Check(TimeSpan.FromSeconds(13), now, null, 0, null, false).Reason);
        var modShort = new StressGuard(new(StressTarget.Cpu, StressIntensity.Moderate, 1), limits);
        Assert.True(modShort.RequiresThermal);
        Assert.Equal(StressStopReason.NoThermalReading, modShort.Check(TimeSpan.FromSeconds(13), now, Sample(cpu: double.NaN), 0, null, false).Reason);
        Assert.Equal(StressStopReason.NoThermalReading, modShort.Check(TimeSpan.FromSeconds(13), now, Sample(cpu: 0), 0, null, false).Reason);
    }

    [Fact]
    public void Throttling_is_detected_from_a_clock_drop_under_load()
    {
        var steady = Enumerable.Range(0, 40).Select(i => new StressSample(i, 100, 4800, 80, null, null, null, null)).ToArray();
        Assert.Empty(StressGuard.Throttle(steady, StressTarget.Cpu, StressLimits.Default));
        var dropping = steady.Take(30).Concat(Enumerable.Range(30, 10).Select(i => new StressSample(i, 100, 3800, 93, null, null, null, null))).ToArray();
        var e = Assert.Single(StressGuard.Throttle(dropping, StressTarget.Cpu, StressLimits.Default));
        Assert.Equal(("cpu", "thermal", 21), (e.Part, e.Why, e.Drop));
        Assert.Empty(StressGuard.Throttle(dropping, StressTarget.Gpu, StressLimits.Default));
        Assert.Empty(StressGuard.Throttle(dropping.Take(10).ToArray(), StressTarget.Cpu, StressLimits.Default)); // poucas amostras
    }

    [Fact]
    public async Task Calculation_errors_stop_the_cpu_load_immediately()
    {
        var telemetry = new FakeTelemetry(() => Sample());
        var runner = new StressRunner(telemetry) { CorruptForTest = () => true };
        var clock = Stopwatch.StartNew();
        var result = await runner.RunAsync(new(StressTarget.Cpu, StressIntensity.Full, 1), null, null, CancellationToken.None, OneCore);
        Assert.Equal(StressStopReason.CalculationErrors, result.Reason);
        Assert.True(result.Errors > 0);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
        Assert.Equal(0, telemetry.Holds); // monitoramento devolvido
    }

    [Fact]
    public async Task Overheating_and_sensor_loss_stop_the_test_inside_the_engine()
    {
        var temperature = 70d;
        var hot = await new StressRunner(new FakeTelemetry(() => Sample(cpu: temperature)))
            .RunAsync(new(StressTarget.Cpu, StressIntensity.Moderate, 1), null, new Sync<StressTick>(_ => temperature = 99), CancellationToken.None, OneCore);
        Assert.Equal(StressStopReason.CpuTemperature, hot.Reason);
        Assert.Equal(99, hot.ReasonValue);

        var alive = true;
        var lost = await new StressRunner(new FakeTelemetry(() => alive ? Sample() : null), StressLimits.Default with { Stale = TimeSpan.FromMilliseconds(300) })
            .RunAsync(new(StressTarget.Cpu, StressIntensity.Moderate, 1), null, new Sync<StressTick>(_ => alive = false), CancellationToken.None, OneCore);
        Assert.Equal(StressStopReason.SensorLost, lost.Reason);
    }

    [Fact]
    public async Task Cancelled_stress_returns_a_summary_and_gpu_load_is_released()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        var gpu = new FakeGpu();
        var result = await new StressRunner(new FakeTelemetry(() => Sample()))
            .RunAsync(new(StressTarget.Both, StressIntensity.Moderate, 1), gpu, null, cancel.Token, OneCore);
        Assert.Equal(StressStopReason.Cancelled, result.Reason);
        Assert.True(gpu.Started && gpu.Stopped);
        Assert.Equal(1, result.Threads);

        var failing = new FakeGpu { Failure = "contextlost" };
        var failed = await new StressRunner(new FakeTelemetry(() => Sample()))
            .RunAsync(new(StressTarget.Gpu, StressIntensity.Moderate, 1), failing, null, CancellationToken.None, OneCore);
        Assert.Equal(StressStopReason.GpuFailure, failed.Reason);
        Assert.True(failing.Stopped);
    }

    [Fact]
    public async Task Gpu_modes_refuse_to_start_without_a_graphics_host()
    {
        var e = await Assert.ThrowsAsync<BenchmarkUnavailableException>(() => new StressRunner(new FakeTelemetry(() => Sample()))
            .RunAsync(new(StressTarget.Gpu, StressIntensity.Moderate, 1), null, null, CancellationToken.None, OneCore));
        Assert.Equal("Benchmark.Stress.Block.NoGpuHost", e.Key);
    }

    private sealed class FakeGpu : IGpuBenchmarkHost
    {
        public bool Started, Stopped;
        public double? Fps => 120;
        public string? Failure { get; set; }
        public Task StartAsync(bool full, CancellationToken token) { Started = true; return Task.CompletedTask; }
        public Task StopAsync() { Stopped = true; return Task.CompletedTask; }
        public Task<GpuMeasurement> MeasureAsync(IProgress<BenchmarkProgress>? progress, CancellationToken token) =>
            Task.FromResult(new GpuMeasurement(143, 383, "ANGLE (NVIDIA, NVIDIA GeForce RTX 4060 (0x00002882) Direct3D11 vs_5_0 ps_5_0, D3D11)", 20));
    }
}

public sealed partial class BenchmarkScoringTests
{
    [Fact]
    public void Renderer_names_are_cleaned_and_software_rendering_never_gets_a_gpu_score()
    {
        Assert.Equal("NVIDIA GeForce RTX 4060",
            GpuBenchmark.CleanRenderer("ANGLE (NVIDIA, NVIDIA GeForce RTX 4060 (0x00002882) Direct3D11 vs_5_0 ps_5_0, D3D11)"));
        Assert.True(GpuBenchmark.IsSoftware("ANGLE (Google, Vulkan 1.3.0 (SwiftShader Device (Subzero)), SwiftShader driver)"));
        Assert.True(GpuBenchmark.IsSoftware("Microsoft Basic Render Driver"));
        var software = GpuBenchmark.Evaluate(new(500, 900, "ANGLE (Google, Vulkan 1.3.0 (SwiftShader Device (Subzero)), SwiftShader driver)", 20), []);
        Assert.True(software.Software);
        Assert.Null(software.Score);
        Assert.Equal("Benchmark.Gpu.Software", software.AdapterWarning);
        var real = GpuBenchmark.Evaluate(new(143, 383, "ANGLE (NVIDIA, NVIDIA GeForce RTX 4060 (0x00002882) Direct3D11 vs_5_0 ps_5_0, D3D11)", 20),
            [("NVIDIA GeForce RTX 4060", 8UL << 30)]);
        Assert.Equal(1000, real.Score);
        Assert.Null(real.AdapterWarning);
        Assert.Equal(GpuBenchmark.Resolution, real.Resolution);
    }

    [Fact]
    public void Hybrid_laptops_flag_the_integrated_adapter()
    {
        IReadOnlyList<(string, ulong)> adapters = [("Intel(R) UHD Graphics", 128UL << 20), ("NVIDIA GeForce RTX 4060 Laptop GPU", 8UL << 30)];
        Assert.Equal("Benchmark.Gpu.AdapterNotMain", GpuBenchmark.AdapterWarning("Intel(R) UHD Graphics", adapters));
        Assert.Null(GpuBenchmark.AdapterWarning("NVIDIA GeForce RTX 4060 Laptop GPU", adapters));
        Assert.Equal("Benchmark.Gpu.AdapterUnknown", GpuBenchmark.AdapterWarning("Radeon RX 7600", adapters));
        Assert.Null(GpuBenchmark.AdapterWarning("Anything", []));
    }

    [Fact]
    public void Telemetry_comes_from_existing_sensor_groups_and_ignores_untrusted_or_fan_readings()
    {
        var at = DateTimeOffset.Now;
        HardwareReading R(string id, string label, object? value, string unit, string source = "test") => HardwareReading.Create(id, label, value, source, at, unit);
        var groups = new List<SensorGroup>
        {
            new("cpu/system", "CPU", [R("cpu", "load", 87.5, "%"), R("cpu", "clock", 4200d, "MHz")]),
            new("cpu/temperature", "CPU", [R("cpu/temperature", "CPU Package", 72d, "°C", CpuTemperatureSensors.Source)]),
            new("gpu/nvml/0", "GPU", [
                R("gpu/0", LocalizationService.Source("Message.GPUTemperature"), 65d, "°C"),
                R("gpu/0", LocalizationService.Source("Message.Fan0TargetSpeed", 1), 100d, "%"),
                R("gpu/0", LocalizationService.Source("Message.GPUUtilization"), 97d, "%"),
                R("gpu/0", LocalizationService.Source("Message.MemoryClock"), 9000d, "MHz"),
                R("gpu/0", LocalizationService.Source("Message.GPUCoreClock"), 2500d, "MHz"),
                R("gpu/0", LocalizationService.Source("Message.ReportedPower"), 140d, "W"),
                R("gpu/0", LocalizationService.Source("Message.ReportedVRAMUsage"), 3UL << 30, "B")]),
        };
        var s = BenchmarkTelemetry.FromGroups(at, groups);
        Assert.Equal((87.5, 4200d, 72d), (s.CpuLoad!.Value, s.CpuClock!.Value, s.CpuTemp!.Value));
        Assert.Equal((97d, 2500d, 65d, 140d, (double)(3UL << 30)), (s.GpuLoad!.Value, s.GpuClock!.Value, s.GpuTemp!.Value, s.GpuPower!.Value, s.GpuMemoryUsed!.Value));

        var untrusted = BenchmarkTelemetry.FromGroups(at, [new("cpu/temperature", "CPU", [R("cpu/temperature", "ACPI", 40d, "°C", "acpi")])]);
        Assert.Null(untrusted.CpuTemp);

        // temperaturas impossíveis (0 °C, negativas, >125 °C, NaN) são descartadas e a maior válida prevalece
        var invalidGpu = BenchmarkTelemetry.FromGroups(at, [new("gpu/nvml/0", "GPU", [
            R("gpu/0", "TempZero", 0d, "°C"),
            R("gpu/0", "TempNaN", double.NaN, "°C"),
            R("gpu/0", "TempHigh", 250d, "°C"),
        ])]);
        Assert.Null(invalidGpu.GpuTemp);
        var multiTemp = BenchmarkTelemetry.FromGroups(at, [new("gpu/nvml/0", "GPU", [
            R("gpu/0", "GPU Core", 62d, "°C"),
            R("gpu/0", "GPU Hot Spot", 78d, "°C"),
        ])]);
        Assert.Equal(78d, multiTemp.GpuTemp);
    }
}

// textos comparados na cultura atual: fora da execução paralela, como os demais testes que trocam o idioma
[Collection(DriverLocalizationCollection.Name)]
public sealed class BenchmarkViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wincore-bench-vm", Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private BenchmarkViewModel Create() => new(new BenchmarkHistory(Path.Combine(_dir, "benchmarks.json")))
    {
        DurationScale = 0.02,
        Telemetry = new FakeTelemetry(() => null),
    };

    [Fact]
    public async Task Network_benchmark_respects_shared_gate_and_releases_it_after_failure()
    {
        var gate = new NetworkOperationGate();
        var vm = new BenchmarkViewModel(new BenchmarkHistory(Path.Combine(_dir, "benchmarks.json")))
        {
            NetworkOperations = gate,
            NetworkTestAuthorized = true,
            Confirm = (_, _, _) => true,
        };
        vm.NetworkFactory = () => throw new ApplicationException("boom");
        using (gate.TryAcquire("scanner"))
        {
            await vm.Run(BenchmarkKind.Network);
            Assert.Equal(BenchmarkViewModel.L("Network.Error.Busy"), vm.Message);
            Assert.Empty(vm.Runs);
            await vm.Run(BenchmarkKind.Gpu);
            Assert.Equal(BenchmarkViewModel.L("Benchmark.Gpu.HostUnavailable"), vm.Error);
        }

        await Assert.ThrowsAsync<ApplicationException>(() => vm.Run(BenchmarkKind.Network));
        using var lease = gate.TryAcquire("dns");
        Assert.NotNull(lease);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Network_benchmark_needs_provider_authorization_and_an_explicit_yes(bool authorized, bool hasConfirm)
    {
        var started = 0;
        var asked = 0;
        var vm = new BenchmarkViewModel(new BenchmarkHistory(Path.Combine(_dir, "benchmarks.json")))
        {
            NetworkTestAuthorized = authorized,
            Confirm = hasConfirm ? (_, _, _) => { asked++; return true; } : null,
        };
        vm.NetworkFactory = () => { started++; throw new ApplicationException("The engine must stay unreachable."); };

        await vm.Run(BenchmarkKind.Network);
        vm.RunNetworkCommand.Execute(null);

        Assert.Equal(0, started);
        Assert.Equal(0, asked);
        Assert.Empty(vm.Runs);
        Assert.False(vm.IsBusy);
        Assert.Equal(authorized, vm.IsNetworkTestAvailable);
    }

    [Fact]
    public void Default_build_keeps_the_built_in_speed_test_unavailable_and_points_to_external_services()
    {
        var vm = Create();
        Assert.False(vm.IsNetworkTestAvailable);
        Assert.Equal(BenchmarkViewModel.L("Benchmark.Network.UseExternal"), vm.NetworkEmpty);
    }

    [Fact]
    public async Task Only_one_test_runs_at_a_time()
    {
        var vm = Create();
        vm.Timeout = _ => TimeSpan.FromSeconds(60);
        vm.DurationScale = 1;
        var first = vm.Run(BenchmarkKind.Cpu);
        await Task.Delay(100);
        Assert.True(vm.IsBusy);
        await vm.Run(BenchmarkKind.Memory);
        Assert.Equal(BenchmarkViewModel.L("Benchmark.Busy"), vm.Message);
        vm.CancelCommand.Execute(null);
        await first;
        Assert.False(vm.IsBusy);
        Assert.Equal(BenchmarkOutcome.Cancelled, Assert.Single(vm.Runs).Outcome);
    }

    [Fact]
    public async Task Timeout_is_recorded_as_such_without_a_score()
    {
        var vm = Create();
        vm.DurationScale = 1;
        vm.Timeout = _ => TimeSpan.FromMilliseconds(300);
        await vm.Run(BenchmarkKind.Cpu);
        var run = Assert.Single(vm.Runs);
        Assert.Equal(BenchmarkOutcome.TimedOut, run.Outcome);
        Assert.Null(run.Score);
        Assert.Equal(BenchmarkViewModel.L("Benchmark.Error.Timeout"), vm.Error);
    }

    [Fact]
    public async Task Gpu_test_without_the_page_fails_clearly_and_is_not_recorded()
    {
        var vm = Create();
        await vm.Run(BenchmarkKind.Gpu);
        Assert.Equal(BenchmarkViewModel.L("Benchmark.Gpu.HostUnavailable"), vm.Error);
        Assert.Empty(vm.Runs);
        Assert.False(vm.HasScore);
        Assert.Equal("—", vm.ScoreText);
    }

    [Fact]
    public async Task Unexpected_exception_still_releases_gate_and_clears_busy_state()
    {
        var vm = new BenchmarkViewModel(new BenchmarkHistory(Path.Combine(_dir, "benchmarks.json")))
        {
            DurationScale = 0.02,
            Telemetry = new FakeTelemetry(() => null),
            NetworkTestAuthorized = true,
            Confirm = (_, _, _) => true,
        };
        vm.NetworkFactory = () => throw new ApplicationException("boom");
        await Assert.ThrowsAsync<ApplicationException>(() => vm.Run(BenchmarkKind.Network));
        Assert.False(vm.IsBusy);
        // o semáforo foi liberado: uma nova execução funciona normalmente
        await vm.Run(BenchmarkKind.Gpu);
        Assert.Equal(BenchmarkViewModel.L("Benchmark.Gpu.HostUnavailable"), vm.Error);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Full_run_without_gpu_or_disk_is_saved_as_partial_and_named_so()
    {
        var vm = Create();
        vm.SelectedDrive = null;
        vm.ConfirmFull = () => true;
        await vm.Run(BenchmarkKind.Full);
        var run = Assert.Single(vm.Runs);
        Assert.Equal(BenchmarkOutcome.Partial, run.Outcome);
        Assert.True(run.Partial);
        Assert.Equal(["gpu", "disk"], run.Missing.Order().Reverse().ToArray());
        Assert.NotNull(run.Score);
        Assert.NotNull(run.Cpu);
        Assert.NotNull(run.Memory);
        Assert.Null(run.Gpu);
        Assert.False(vm.HasScore);
        Assert.True(run.Provisional); // gravado como provisório no histórico
        Assert.Empty(vm.ProvisionalNote);
        Assert.Contains(BenchmarkViewModel.L("Benchmark.Provisional.Short"), Assert.Single(vm.HistoryRows).Summary);
        Assert.Contains(vm.Components, c => c.Id == "cpu" && c.Detail.StartsWith(BenchmarkViewModel.L("Benchmark.Provisional.Short")));
        Assert.Equal(BenchmarkViewModel.L("Benchmark.Overview.UnavailableTitle"), vm.ScoreTitle);
        Assert.Contains(vm.Components, c => c.Id == "gpu" && c.Score == "—");
        Assert.Single(vm.HistoryRows);
    }

    [Fact]
    public void Empty_state_shows_no_fictitious_scores()
    {
        var vm = Create();
        Assert.False(vm.HasScore);
        Assert.Equal(0, vm.ScoreFraction);
        Assert.All(vm.Components, c => Assert.Equal("—", c.Score));
        Assert.NotEmpty(vm.CpuEmpty);
        Assert.NotEmpty(vm.HistoryEmpty);
        Assert.Empty(vm.HistoryRows);
        Assert.Equal("", vm.ProvisionalNote);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Every_phase_and_dynamic_text_is_translated(string language)
    {
        var previous = LocalizationService.Current.CultureName;
        LocalizationService.Current.Apply(language);
        try
        {
            string[] phases =
            [
                "cpu.single.sha256", "cpu.multi.zlib_c", "memory.prepare", "memory.copy", "memory.read", "memory.write", "memory.latency",
                "disk.prepare", "disk.seq_q8.read", "disk.rnd_q1.write", "gpu.nebula", "gpu.asteroids",
                "network.connect", "network.latency", "network.down", "network.up",
            ];
            foreach (var phase in phases) Assert.DoesNotContain("Benchmark.", BenchmarkViewModel.PhaseName(phase));
            foreach (var kind in Enum.GetValues<BenchmarkKind>()) Assert.DoesNotContain("Benchmark.", BenchmarkViewModel.KindName(kind));
            foreach (var reason in Enum.GetValues<StressStopReason>())
            {
                var result = new StressResult(StressTarget.Cpu, StressIntensity.Full, 1, 10, reason, 90, 1, 1, null, null, null, null, null,
                    null, null, null, null, null, null, [], []);
                Assert.DoesNotContain("Benchmark.", BenchmarkViewModel.Verdict(result).Text);
            }
            var vm = Create();
            Assert.DoesNotContain("Benchmark.", vm.StressLimitsText);
            Assert.All(vm.TargetOptions.Concat<object>(vm.IntensityOptions).Concat(vm.ProfileOptions).Concat(vm.HistoryMetrics),
                o => Assert.DoesNotContain("Benchmark.", o.ToString()));
        }
        finally { LocalizationService.Current.Apply(previous); }
    }
}
