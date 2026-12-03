using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WinCoreManager.Services.Benchmark;

/// <summary>
/// Benchmark de RAM. Port de <c>memory()</c>/<c>_par()</c>/<c>_chase_build()</c> de stellarhub/engine/benchmark.py
/// (StellarHub 3.0.0, GPL-3.0): cópia, leitura (comparação de buffers iguais, 2 bytes lidos por byte) e escrita
/// sobre buffers muito maiores que os caches, divididos entre threads; latência por percurso aleatório dependente
/// (cada leitura depende da anterior) em 64 MB, menos o mesmo percurso dentro do cache L1.
/// A memória é nativa e é sempre liberada em <c>finally</c> (conclusão, erro ou cancelamento).
/// </summary>
public static unsafe partial class MemoryBenchmark
{
    private const long Mb = 1 << 20;

    /// <summary>256 MB por buffer com folga de memória; 128 MB quando há pouca; recusa quando nem isso cabe com segurança.</summary>
    internal static long BufferSize(ulong available) => available switch
    {
        > 3UL * 1024 * Mb => 256 * Mb,
        > 1UL * 1024 * Mb => 128 * Mb,
        _ => 0,
    };

    public static MemoryResult Run(IProgress<BenchmarkProgress>? progress, CancellationToken token, double scale = 1,
        ulong? availableOverride = null)
    {
        CpuTopology.FullSpeed();
        scale = Math.Clamp(scale, 0.02, 3);
        var available = availableOverride ?? AvailablePhysical();
        var size = BufferSize(available);
        if (size == 0) throw new BenchmarkUnavailableException("Benchmark.Error.MemoryLow");
        var threads = Math.Clamp(Environment.ProcessorCount, 1, 8);
        var reps = Math.Max(2, (int)Math.Round(8 * scale));
        var clock = Stopwatch.StartNew();
        progress?.Report(new(0.02, "memory.prepare"));
        var results = new Dictionary<string, double>();
        byte* a = null, b = null;
        try
        {
            a = (byte*)NativeMemory.AlignedAlloc((nuint)size, 4096);
            b = (byte*)NativeMemory.AlignedAlloc((nuint)size, 4096);
            new Span<byte>(a, (int)size).Fill(0x5A); // confirma todas as páginas antes de medir
            new Span<byte>(b, (int)size).Fill(0x5A);
            var pa = (nint)a;
            var pb = (nint)b;
            (string Name, Action<long, int> Work, int Mult)[] tests =
            [
                ("copy", (o, n) => Buffer.MemoryCopy((byte*)pa + o, (byte*)pb + o, n, n), 1),
                ("read", (o, n) => Volatile.Write(ref _sink, new ReadOnlySpan<byte>((byte*)pa + o, n).SequenceEqual(new ReadOnlySpan<byte>((byte*)pb + o, n)) ? 1 : 0), 2),
                ("write", (o, n) => new Span<byte>((byte*)pb + o, n).Fill(0x5A), 1),
            ];
            for (var i = 0; i < tests.Length; i++)
            {
                var (name, work, mult) = tests[i];
                progress?.Report(new((i + .1) / 4, $"memory.{name}"));
                results[name] = Math.Round(Parallel(work, size, threads, reps, token) * mult, 2);
                progress?.Report(new((i + 1d) / 4, $"memory.{name}", Value: results[name], Unit: "GB/s"));
            }
        }
        finally
        {
            if (a is not null) NativeMemory.AlignedFree(a);
            if (b is not null) NativeMemory.AlignedFree(b);
        }

        progress?.Report(new(.78, "memory.latency"));
        double? latency = null;
        byte* big = null, small = null;
        try
        {
            var random = new Random(7);
            big = BuildChase(64 * Mb, random);
            small = BuildChase(16 * 1024, random);
            var rounds = Math.Max(4, (int)Math.Round(12 * scale));
            var diffs = new List<double>();
            for (var i = 0; i < rounds; i++)
            {
                token.ThrowIfCancellationRequested();
                var inCache = Chase(small, 200_000);
                diffs.Add(Chase(big, 1_000_000) - inCache);
                var current = diffs.Order().ElementAt(diffs.Count / 2);
                progress?.Report(new(.8 + .2 * (i + 1) / rounds, "memory.latency", Value: Math.Round(Math.Max(1, current), 1), Unit: "ns"));
            }
            latency = Math.Round(Math.Max(1, diffs.Order().ElementAt(diffs.Count / 2)), 1);
        }
        finally
        {
            if (big is not null) NativeMemory.AlignedFree(big);
            if (small is not null) NativeMemory.AlignedFree(small);
        }
        double? Get(string key) => results.TryGetValue(key, out var v) ? v : null;
        return new(Get("copy"), Get("read"), Get("write"), latency, (int)(size / Mb), threads,
            BenchmarkScoring.Memory(Get("copy"), Get("read"), Get("write"), latency), Math.Round(clock.Elapsed.TotalSeconds, 1));
    }

    /// <summary>Melhor GB/s em <paramref name="reps"/> passagens, reutilizando threads para não medir criação/join.</summary>
    private static double Parallel(Action<long, int> work, long size, int threads, int reps, CancellationToken token)
    {
        var best = 0d;
        var slice = (size / threads) & ~4095L;
        var stop = 0;
        var failure = (Exception?)null;
        using var startGate = new Barrier(threads + 1);
        using var doneGate = new Barrier(threads + 1);
        var workers = Enumerable.Range(0, threads).Select(i => new Thread(() =>
        {
            try
            {
                CpuTopology.FullSpeed();
                while (true)
                {
                    startGate.SignalAndWait();
                    if (Volatile.Read(ref stop) != 0) break;
                    work(i * slice, (int)slice);
                    doneGate.SignalAndWait();
                }
            }
            catch (Exception e)
            {
                Interlocked.CompareExchange(ref failure, e, null);
                Volatile.Write(ref stop, 1);
                try { startGate.RemoveParticipant(); } catch (InvalidOperationException) { }
                try { doneGate.RemoveParticipant(); } catch (InvalidOperationException) { }
            }
        }) { IsBackground = true, Name = "WinCore benchmark RAM" }).ToArray();
        foreach (var worker in workers) worker.Start();
        try
        {
            for (var r = 0; r < reps; r++)
            {
                token.ThrowIfCancellationRequested();
                var clock = Stopwatch.StartNew();
                startGate.SignalAndWait();
                doneGate.SignalAndWait();
                if (failure is not null) throw new InvalidOperationException(failure.Message, failure);
                best = Math.Max(best, slice * threads / Math.Max(clock.Elapsed.TotalSeconds, 1e-6) / 1e9);
            }
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            try { startGate.SignalAndWait(); } catch (Exception e) when (e is InvalidOperationException or BarrierPostPhaseException) { }
            foreach (var worker in workers) worker.Join();
        }
        return best;
    }

    /// <summary>Ciclo aleatório por todas as linhas de 64 bytes do buffer: cada passo depende da leitura anterior.</summary>
    internal static byte* BuildChase(long bytes, Random random)
    {
        var next = ChaseLinks((int)(bytes / 64), random);
        var buffer = (byte*)NativeMemory.AlignedAlloc((nuint)bytes, 64);
        for (var i = 0; i < next.Length; i++) *(long*)(buffer + (long)i * 64) = next[i];
        return buffer;
    }

    /// <summary>Para cada linha de 64 bytes, o deslocamento da próxima linha do ciclo aleatório único.</summary>
    internal static long[] ChaseLinks(int lines, Random random)
    {
        var order = new int[lines];
        for (var i = 0; i < lines; i++) order[i] = i;
        random.Shuffle(order);
        var next = new long[lines];
        for (var i = 0; i < lines; i++) next[order[i]] = (long)order[(i + 1) % lines] * 64;
        return next;
    }

    internal static double Chase(byte* buffer, int steps)
    {
        long p = 0;
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < steps; i++) p = *(long*)(buffer + p);
        var ns = clock.Elapsed.TotalNanoseconds / steps;
        Volatile.Write(ref _sink, p); // o JIT não pode eliminar o percurso
        return ns;
    }

    private static long _sink;

    internal static ulong AvailablePhysical()
    {
        var status = new MemoryStatusEx { Length = (uint)sizeof(MemoryStatusEx) };
        return GlobalMemoryStatusEx(ref status) ? status.AvailablePhysical : 0;
    }

    internal static ulong TotalPhysical()
    {
        var status = new MemoryStatusEx { Length = (uint)sizeof(MemoryStatusEx) };
        return GlobalMemoryStatusEx(ref status) ? status.TotalPhysical : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx status);
}

/// <summary>Teste impossível de executar com segurança nas condições atuais. A mensagem é uma chave de recurso.</summary>
public sealed class BenchmarkUnavailableException(string key, params object?[] arguments) : Exception(key)
{
    public string Key { get; } = key;
    public object?[] Arguments { get; } = arguments;
}
