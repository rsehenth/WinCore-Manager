using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Benchmark;

public sealed record DiskTarget(string Letter, string Label, string FileSystem, long Total, long Free, bool System)
{
    public string Root => Letter + "\\";
    internal BenchmarkStorageProfile? Inventory { get; init; }
}

/// <summary>
/// Benchmark de armazenamento no estilo SEQ1M Q8 / SEQ1M Q1 / RND4K Q32 / RND4K Q1. Port de <c>disk()</c>/<c>_qd_run()</c>/
/// <c>_drain()</c> de stellarhub/engine/benchmark.py (StellarHub 3.0.0, GPL-3.0): E/S sem buffer e write-through
/// (FILE_FLAG_NO_BUFFERING | FILE_FLAG_WRITE_THROUGH, buffers alinhados a página) com fila real por I/O completion port.
///
/// Salvaguardas do WinCore (além do original): o arquivo é criado com CREATE_NEW e nome único (nunca abre nem trunca um
/// arquivo existente); o caminho final do handle é conferido contra o esperado (junctions e links simbólicos não desviam a
/// gravação); a pasta e seus ancestrais não podem ser pontos de nova análise; o setor lógico precisa dividir 4096; cada
/// teste de escrita grava no máximo o tamanho do arquivo; o arquivo de manutenção usa FILE_FLAG_DELETE_ON_CLOSE, então o
/// Windows o apaga mesmo se o processo for encerrado. Nunca se abre um volume ou disco físico.
/// </summary>
public static unsafe partial class DiskBenchmark
{
    public const string FolderName = "WinCoreBenchmark";
    public const string FilePrefix = "WinCoreBench-";
    public static readonly int[] SizesMb = [64, 256, 1024, 4096];
    private const int Mb = StorageSize.Mebibyte;

    internal static readonly (string Key, int Block, int Depth, bool Random)[] Tests =
    [
        ("seq_q8", Mb, 8, false),
        ("seq_q1", Mb, 1, false),
        ("rnd_q32", 4096, 32, true),
        ("rnd_q1", 4096, 1, true),
    ];

    public static IReadOnlyList<DiskTarget> Drives()
    {
        var system = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").ToUpperInvariant();
        var drives = new List<DiskTarget>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                var letter = drive.Name[..2].ToUpperInvariant();
                drives.Add(new(letter, drive.VolumeLabel, drive.DriveFormat, drive.TotalSize, drive.AvailableFreeSpace, letter == system));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return drives.OrderBy(d => !d.System).ThenBy(d => d.Letter, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Espaço livre exigido: o arquivo mais 1 GiB ou 5% do volume, o que for maior.</summary>
    internal static long RequiredFree(long sizeBytes, long totalBytes) => sizeBytes + Math.Max(1L << 30, totalBytes / 20);

    /// <summary>Pasta própria do teste: dentro de %TEMP% quando ele fica nesse volume; senão na raiz do volume.</summary>
    internal static string FolderFor(string letter, string? temp)
    {
        letter = letter.ToUpperInvariant()[..2];
        return !string.IsNullOrEmpty(temp) && temp.Length >= 2 && string.Equals(temp[..2], letter, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Path.GetFullPath(temp), FolderName)
            : letter + "\\" + FolderName;
    }

    public static DiskResult Run(DiskTarget target, int sizeMb, IProgress<BenchmarkProgress>? progress, CancellationToken token,
        double scale = 1)
    {
        if (!SizesMb.Contains(sizeMb)) throw new ArgumentOutOfRangeException(nameof(sizeMb));
        var drive = new DriveInfo(target.Root);
        if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
            throw new BenchmarkUnavailableException("Benchmark.Error.DriveUnavailable", target.Letter);
        var size = (long)sizeMb * Mb;
        var required = RequiredFree(size, drive.TotalSize);
        if (drive.AvailableFreeSpace < required)
            throw new BenchmarkUnavailableException("Benchmark.Error.DriveSpace", target.Letter, Math.Round(StorageSize.Gigabytes(required), 2));
        return RunIn(target.Root, FolderFor(target.Letter, Path.GetTempPath()), size, progress, token, scale);
    }

    /// <summary>Núcleo do teste numa pasta controlada. Também usado pelos testes automatizados com tamanhos pequenos.</summary>
    internal static DiskResult RunIn(string root, string folder, long size, IProgress<BenchmarkProgress>? progress,
        CancellationToken token, double scale)
    {
        CpuTopology.FullSpeed();
        scale = Math.Clamp(scale, 0.01, 3);
        if (size < Mb || size % Mb != 0) throw new ArgumentOutOfRangeException(nameof(size));
        var sector = SectorSize(root);
        if (sector == 0 || 4096 % sector != 0)
            throw new BenchmarkUnavailableException("Benchmark.Error.DiskAlignment", root[..2], sector);

        EnsureFolder(root, folder);
        var path = Path.Combine(folder, $"{FilePrefix}{Environment.ProcessId}-{Guid.NewGuid():N}.tmp");
        var keeper = IntPtr.Zero;
        var verified = false;
        var source = (byte*)null;
        var clock = Stopwatch.StartNew();
        var duration = 3.0 * scale;
        var steps = 1 + Tests.Length * 2;
        var results = new Dictionary<string, DiskTestResult>();
        long written = 0;
        try
        {
            Sweep(folder);
            source = (byte*)VirtualAlloc(IntPtr.Zero, Mb, MemCommitReserve, PageReadWrite);
            if (source is null) throw new OutOfMemoryException();
            CpuBenchmark.RandomBytes(9, Mb).CopyTo(new Span<byte>(source, Mb));
            // CREATE_NEW: nunca reaproveita nem trunca arquivo existente. DELETE_ON_CLOSE: o Windows apaga ao fechar,
            // inclusive se o processo morrer no meio do teste.
            keeper = CreateFileW(path, GenericReadWrite, ShareAll, IntPtr.Zero, CreateNew,
                NoBuffering | WriteThrough | DeleteOnClose | AttributeTemporary, IntPtr.Zero);
            if (keeper == InvalidHandle)
                throw new BenchmarkUnavailableException("Benchmark.Error.DiskCreate", root[..2]);
            VerifyFinalPath(keeper, path);
            verified = true;

            var chunks = size / Mb;
            var fill = new NativeOverlapped();
            for (long i = 0; i < chunks; i++)
            {
                token.ThrowIfCancellationRequested();
                var offset = i * Mb;
                fill.OffsetLow = (int)(offset & 0xFFFFFFFF);
                fill.OffsetHigh = (int)(offset >> 32);
                if (!WriteFile(keeper, source, Mb, out var bytesWritten, &fill) || bytesWritten != Mb)
                    throw new IOException(Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError()));
                written += bytesWritten;
                if (i % 16 == 0) progress?.Report(new((double)i / chunks / steps, "disk.prepare"));
            }

            var step = 1;
            foreach (var (key, block, depth, random) in Tests)
            {
                double? read = null, write = null, readLat = null, writeLat = null;
                int? readIops = null, writeIops = null;
                foreach (var isWrite in new[] { false, true })
                {
                    var current = step;
                    var phase = $"disk.{key}.{(isWrite ? "write" : "read")}";
                    var run = QueueRun(keeper, path, size, block, depth, random, isWrite, duration, isWrite ? size : long.MaxValue, source,
                        (rate, fraction) => progress?.Report(new((current + fraction) / steps, phase, rate, "MB/s")), token);
                    written += run.Written;
                    var mbs = Math.Round(run.MbPerSecond, run.MbPerSecond < 10 ? 2 : 1); // discos lentos em 4K Q1 não viram 0,0
                    if (isWrite) { write = mbs; writeIops = random ? (int)Math.Round(run.Iops) : null; writeLat = depth == 1 ? run.LatencyUs : null; }
                    else { read = mbs; readIops = random ? (int)Math.Round(run.Iops) : null; readLat = depth == 1 ? run.LatencyUs : null; }
                    progress?.Report(new((current + 1d) / steps, phase, Value: mbs, Unit: "MB/s"));
                    step++;
                }
                results[key] = new(read, write, readIops, writeIops, readLat is { } r ? Math.Round(r, 1) : null,
                    writeLat is { } w ? Math.Round(w, 1) : null);
            }
        }
        finally
        {
            if (keeper != IntPtr.Zero && keeper != InvalidHandle) CloseHandle(keeper);
            if (source is not null) VirtualFree((IntPtr)source, 0, MemRelease);
            if (verified) RemoveOwnFile(folder, path);
            TryRemoveEmptyFolder(folder); // só a pasta própria, e só vazia (inclui sobra de uma execução interrompida)
        }
        return new(root[..2].ToUpperInvariant(), (int)(size / Mb), results, BenchmarkScoring.Disk(results),
            Math.Round(clock.Elapsed.TotalSeconds, 1), written);
    }

    internal readonly record struct QueueResult(double MbPerSecond, double Iops, double? LatencyUs, long Written);

    /// <summary>Mantém <paramref name="depth"/> pedidos sem buffer em andamento até o tempo ou o orçamento de escrita acabar.</summary>
    private static QueueResult QueueRun(IntPtr keeper, string path, long size, int block, int depth, bool random, bool write, double seconds,
        long writeBudget, byte* source, Action<double, double> report, CancellationToken token)
    {
        // ReOpenFile reabre o mesmo objeto de arquivo do handle keeper (sem TOCTOU por caminho) com FILE_FLAG_OVERLAPPED.
        var handle = ReOpenFile(keeper, GenericReadWrite, ShareAll, NoBuffering | WriteThrough | Overlapped);
        if (handle == InvalidHandle) throw new IOException(Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError()));
        var port = IntPtr.Zero;
        byte* buffers = null;
        NativeOverlapped* overlapped = null;
        OverlappedEntry* entries = null;
        var inflight = 0;
        try
        {
            VerifyFinalPath(handle, path);
            port = CreateIoCompletionPort(handle, IntPtr.Zero, 1, 1);
            if (port == IntPtr.Zero) throw new IOException(Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError()));
            buffers = (byte*)VirtualAlloc(IntPtr.Zero, (nuint)(block * depth), MemCommitReserve, PageReadWrite);
            if (buffers is null) throw new OutOfMemoryException();
            for (var i = 0; i < depth; i++) Buffer.MemoryCopy(source, buffers + (long)i * block, block, Math.Min(block, Mb));
            overlapped = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)(depth * sizeof(NativeOverlapped)));
            entries = (OverlappedEntry*)NativeMemory.AllocZeroed((nuint)(depth * sizeof(OverlappedEntry)));
            var blocks = size / block;
            var rng = new Random(1234 + depth);
            long sequence = 0, done = 0, submitted = 0;
            var started = new long[depth];
            double latencySum = 0;
            var clock = Stopwatch.StartNew();
            var lastTime = 0d;
            long lastDone = 0;

            void Submit(int i)
            {
                var offset = (random ? rng.NextInt64(blocks) : sequence++ % blocks) * block;
                var o = overlapped + i;
                *o = default;
                o->OffsetLow = (int)(offset & 0xFFFFFFFF);
                o->OffsetHigh = (int)(offset >> 32);
                started[i] = Stopwatch.GetTimestamp();
                var ok = write
                    ? WriteFile(handle, buffers + (long)i * block, (uint)block, IntPtr.Zero, o)
                    : ReadFile(handle, buffers + (long)i * block, (uint)block, IntPtr.Zero, o);
                if (!ok && Marshal.GetLastPInvokeError() is var error && error != ErrorIoPending)
                    throw new IOException(Marshal.GetPInvokeErrorMessage(error));
                inflight++;
                submitted += block;
            }

            for (var i = 0; i < depth && (!write || submitted < writeBudget); i++) Submit(i);
            var stallSince = Stopwatch.GetTimestamp();
            while (inflight > 0)
            {
                if (!GetQueuedCompletionStatusEx(port, entries, (uint)depth, out var removed, 500, false))
                {
                    var waitError = Marshal.GetLastPInvokeError();
                    if (waitError != ErrorWaitTimeout)
                        throw new IOException(Marshal.GetPInvokeErrorMessage(waitError));
                    token.ThrowIfCancellationRequested();
                    if (Stopwatch.GetElapsedTime(stallSince).TotalMilliseconds >= 5000)
                        throw new BenchmarkUnavailableException("Benchmark.Error.DiskTimeout");
                    continue;
                }
                stallSince = Stopwatch.GetTimestamp();
                // Contabiliza todas as conclusões já retiradas da IOCP antes de qualquer erro ou novo envio,
                // evitando dessincronização de inflight que travaria Drain() e vazaria buffers nativos.
                inflight -= (int)removed;
                var now = clock.Elapsed.TotalSeconds;
                var stopping = now >= seconds || token.IsCancellationRequested;
                var failedStatus = 0;
                var shortIo = false;
                for (var j = 0; j < removed; j++)
                {
                    if (entries[j].Internal != 0) { failedStatus = (int)entries[j].Internal; continue; }
                    if (entries[j].Bytes != (uint)block) { shortIo = true; continue; }
                    var i = (int)(entries[j].Overlapped - overlapped);
                    latencySum += Stopwatch.GetElapsedTime(started[i]).TotalSeconds;
                    done++;
                }
                if (failedStatus != 0)
                    throw new IOException(Marshal.GetPInvokeErrorMessage(RtlNtStatusToDosError(failedStatus)));
                if (shortIo)
                    throw new IOException("Short disk I/O transfer.");
                if (!stopping)
                {
                    for (var j = 0; j < removed; j++)
                    {
                        if (write && submitted >= writeBudget) break;
                        var i = (int)(entries[j].Overlapped - overlapped);
                        Submit(i);
                    }
                }
                if (now - lastTime >= .2)
                {
                    report((done - lastDone) * (double)block / 1e6 / (now - lastTime), Math.Min(1, now / seconds));
                    lastTime = now;
                    lastDone = done;
                }
            }
            var elapsed = Math.Max(clock.Elapsed.TotalSeconds, 1e-6);
            token.ThrowIfCancellationRequested();
            return new(done * (double)block / 1e6 / elapsed, done / elapsed, done > 0 ? latencySum / done * 1e6 : null,
                write ? done * block : 0);
        }
        finally
        {
            // Depois de um erro ainda pode haver pedidos em andamento: o disco escreveria em buffers e OVERLAPPED liberados.
            // São cancelados e suas conclusões coletadas; se não voltarem, a memória fica alocada de propósito.
            var safe = inflight == 0 || Drain(handle, port, entries, Math.Max(depth, 1), inflight);
            if (safe)
            {
                if (buffers is not null) VirtualFree((IntPtr)buffers, 0, MemRelease);
                if (overlapped is not null) NativeMemory.Free(overlapped);
                if (entries is not null) NativeMemory.Free(entries);
            }
            if (port != IntPtr.Zero) CloseHandle(port);
            CloseHandle(handle);
        }
    }

    private static bool Drain(IntPtr handle, IntPtr port, OverlappedEntry* entries, int capacity, int inflight)
    {
        if (port == IntPtr.Zero || entries is null) return false;
        CancelIoEx(handle, IntPtr.Zero);
        var deadline = Stopwatch.StartNew();
        while (inflight > 0 && deadline.ElapsedMilliseconds < 10_000)
            if (GetQueuedCompletionStatusEx(port, entries, (uint)capacity, out var removed, 500, false))
                inflight -= (int)removed;
        return inflight <= 0;
    }

    /// <summary>Cria a pasta própria se preciso. Recusa quando ela ou um ancestral é junction/link simbólico.</summary>
    internal static bool EnsureFolder(string root, string folder)
    {
        var full = Path.GetFullPath(folder);
        if (!full.StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileName(full.TrimEnd('\\')), FolderName, StringComparison.OrdinalIgnoreCase))
            throw new BenchmarkUnavailableException("Benchmark.Error.DiskPath");
        RejectReparsePoints(full);
        if (Directory.Exists(full)) return false;
        Directory.CreateDirectory(full);
        RejectReparsePoints(full);
        return true;
    }

    private static void RejectReparsePoints(string full)
    {
        for (var current = new DirectoryInfo(full); current is not null; current = current.Parent)
        {
            if (current.Parent is null) break; // a raiz do volume
            if (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new BenchmarkUnavailableException("Benchmark.Error.DiskPath");
        }
    }

    private static void VerifyFinalPath(IntPtr handle, string expected)
    {
        var buffer = new char[1024];
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        var actual = length is > 0 and < 1024 ? new string(buffer, 0, (int)length) : "";
        if (actual.StartsWith(@"\\?\", StringComparison.Ordinal)) actual = actual[4..];
        if (!string.Equals(actual, Path.Combine(LongPath(Path.GetDirectoryName(expected)!), Path.GetFileName(expected)),
                StringComparison.OrdinalIgnoreCase))
            throw new BenchmarkUnavailableException("Benchmark.Error.DiskPath");
    }

    // %TEMP% pode vir com nomes curtos 8.3; o caminho final do handle sempre vem com os nomes longos.
    private static string LongPath(string folder)
    {
        var buffer = new char[1024];
        var length = GetLongPathNameW(Path.GetFullPath(folder), buffer, (uint)buffer.Length);
        return length is > 0 and < 1024 ? new string(buffer, 0, (int)length) : Path.GetFullPath(folder);
    }

    /// <summary>Remove apenas arquivos do próprio WinCore deixados por um processo que já não existe.</summary>
    internal static void Sweep(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles(FilePrefix + "*.tmp"))
        {
            if (file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var parts = file.Name[FilePrefix.Length..].Split('-');
            if (parts.Length != 2 || !parts[1].EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParseExact(parts[1][..^4], "N", out _) ||
                !int.TryParse(parts[0], out var pid) || ProcessAlive(pid)) continue;
            try { file.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool ProcessAlive(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return !process.HasExited; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; }
    }

    private static void RemoveOwnFile(string folder, string path)
    {
        for (var i = 0; i < 10 && File.Exists(path); i++)
        {
            try
            {
                RejectReparsePoints(Path.GetFullPath(folder));
                if (!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) File.Delete(path);
                return;
            }
            catch (BenchmarkUnavailableException) { return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(200); }
        }
    }

    private static void TryRemoveEmptyFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal static uint SectorSize(string root) =>
        GetDiskFreeSpaceW(root, out _, out var bytesPerSector, out _, out _) ? bytesPerSector : 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct OverlappedEntry
    {
        public nuint CompletionKey;
        public NativeOverlapped* Overlapped;
        public nuint Internal;
        public uint Bytes;
    }

    private const uint GenericReadWrite = 0x80000000 | 0x40000000;
    private const uint ShareAll = 7;
    private const uint CreateNew = 1;
    private const uint NoBuffering = 0x20000000, WriteThrough = 0x80000000, Overlapped = 0x40000000, DeleteOnClose = 0x04000000;
    private const uint AttributeTemporary = 0x100;
    private const uint MemCommitReserve = 0x3000, PageReadWrite = 0x04, MemRelease = 0x8000;
    private const int ErrorIoPending = 997, ErrorWaitTimeout = 258;
    private static readonly IntPtr InvalidHandle = new(-1);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr ReOpenFile(IntPtr originalFile, uint desiredAccess, uint shareMode, uint flagsAndAttributes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteFile(IntPtr handle, byte* buffer, uint count, out uint written, NativeOverlapped* overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteFile(IntPtr handle, byte* buffer, uint count, IntPtr written, NativeOverlapped* overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadFile(IntPtr handle, byte* buffer, uint count, IntPtr read, NativeOverlapped* overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr CreateIoCompletionPort(IntPtr file, IntPtr existing, nuint key, uint threads);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetQueuedCompletionStatusEx(IntPtr port, OverlappedEntry* entries, uint count, out uint removed,
        uint milliseconds, [MarshalAs(UnmanagedType.Bool)] bool alertable);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CancelIoEx(IntPtr handle, IntPtr overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr VirtualAlloc(IntPtr address, nuint size, uint type, uint protect);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool VirtualFree(IntPtr address, nuint size, uint type);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetFinalPathNameByHandleW(IntPtr handle, [Out] char[] buffer, uint length, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetLongPathNameW(string shortPath, [Out] char[] buffer, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceW(string root, out uint sectorsPerCluster, out uint bytesPerSector,
        out uint freeClusters, out uint totalClusters);

    [LibraryImport("ntdll.dll")]
    private static partial int RtlNtStatusToDosError(int status);
}
