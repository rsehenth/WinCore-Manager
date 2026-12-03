using System.IO;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace WinCoreManager.Services.Benchmark;

/// <summary>
/// Benchmark de processador. Port de <c>cpu()</c>/<c>_run_kernel()</c>/<c>_cpu_data()</c> de stellarhub/engine/benchmark.py
/// (StellarHub 3.0.0, GPL-3.0): SHA-256 e BLAKE2b sobre 1 MiB, compressão e descompressão zlib de 256 KiB de texto,
/// primeiro em uma thread e depois em uma thread por processador lógico (cada uma fixada no seu processador).
/// </summary>
public static class CpuBenchmark
{
    public const int Mb = 1 << 20;
    public static readonly string[] Kernels = ["sha256", "blake2b", "zlib_c", "zlib_d"];

    private static readonly string[] Words = ("orbit nebula comet planet stellar quasar pulsar galaxy photon gravity rocket cosmos signal " +
        "moon dust light vector matrix kernel thread cache memory engine drive score system window " +
        "the of and to in is it that for on with as at by from this be or an are").Split(' ');

    internal static byte[] HashBuffer { get; } = RandomBytes(42, Mb);
    internal static byte[] Text { get; } = MakeText();
    internal static byte[] Compressed { get; } = Compress(Text, CompressionLevel.Optimal);

    internal static byte[] RandomBytes(int seed, int length)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static byte[] MakeText()
    {
        var random = new Random(42);
        var builder = new StringBuilder(300 * 1024);
        while (builder.Length < 256 * 1024)
        {
            builder.Append(Words[random.Next(Words.Length)]);
            if (random.NextDouble() < .15) builder.Append(random.Next(1000));
            builder.Append(' ');
        }
        return Encoding.ASCII.GetBytes(builder.ToString(0, 256 * 1024));
    }

    internal static byte[] Compress(byte[] data, CompressionLevel level)
    {
        using var output = new MemoryStream(data.Length);
        using (var zlib = new ZLibStream(output, level, leaveOpen: true)) zlib.Write(data);
        return output.ToArray();
    }

    internal static int Decompress(byte[] compressed, byte[] target)
    {
        using var zlib = new ZLibStream(new MemoryStream(compressed, writable: false), CompressionMode.Decompress);
        var total = 0;
        int read;
        while (total < target.Length && (read = zlib.Read(target, total, target.Length - total)) > 0) total += read;
        return total;
    }

    /// <summary>Cria uma instância do kernel por thread (cada uma com seus próprios buffers). Retorna bytes processados.</summary>
    internal static Func<int> Kernel(string name)
    {
        switch (name)
        {
            case "sha256":
            {
                var digest = new byte[32];
                return () => { SHA256.HashData(HashBuffer, digest); return HashBuffer.Length; };
            }
            case "blake2b":
                return () => { Blake2b.Hash(HashBuffer); return HashBuffer.Length; };
            case "zlib_c":
                return () => { Compress(Text, CompressionLevel.Optimal); return Text.Length; };
            case "zlib_d":
            {
                var target = new byte[Text.Length];
                return () => Decompress(Compressed, target);
            }
            default: throw new ArgumentOutOfRangeException(nameof(name));
        }
    }

    /// <summary>
    /// Executa o kernel em <paramref name="processors"/>.Count threads durante <paramref name="duration"/>.
    /// Retorna (MB/s total, MB/s por thread). Lança OperationCanceledException ao cancelar, depois de encerrar as threads.
    /// </summary>
    internal static (double Total, double[] PerThread) RunKernel(string kernel, IReadOnlyList<LogicalProcessor?> processors,
        TimeSpan duration, Action<double, double, double[]>? report, CancellationToken token)
    {
        var count = processors.Count;
        var bytes = new long[count];
        var stop = 0;
        var failure = (Exception?)null;
        using var gate = new Barrier(count + 1);
        var threads = new Thread[count];
        for (var i = 0; i < count; i++)
        {
            var index = i;
            threads[i] = new Thread(() =>
            {
                try
                {
                    CpuTopology.PinCurrentThread(processors[index]);
                    var work = Kernel(kernel);
                    // aquecimento adaptativo: os kernels gerenciados (BLAKE2b) só chegam ao tier otimizado do JIT em
                    // camadas (com PGO e inlining) depois de milhares de chamadas — um número fixo pequeno mede o tier
                    // inicial e torna a nota dependente do histórico do processo. O kernel roda até a vazão estabilizar
                    // (dois trechos seguidos dentro de 5 % do melhor) com teto de 3 s; para os kernels nativos isso
                    // termina no primeiro par de trechos.
                    var warm = Stopwatch.StartNew();
                    var warmed = 0L;
                    do warmed += work(); while (warm.Elapsed.TotalMilliseconds < 300);
                    var best = 0d;
                    var stable = 0;
                    while (warm.Elapsed.TotalMilliseconds < 3000 && stable < 2)
                    {
                        var chunk = Stopwatch.StartNew();
                        var before = warmed;
                        do warmed += work(); while (chunk.Elapsed.TotalMilliseconds < 250);
                        var rate = (warmed - before) / (chunk.Elapsed.TotalSeconds * Mb);
                        stable = rate >= best * .95 ? stable + 1 : 0;
                        best = Math.Max(best, rate);
                    }
                    gate.SignalAndWait();
                    long total = 0;
                    while (Volatile.Read(ref stop) == 0)
                    {
                        total += work();
                        Volatile.Write(ref bytes[index], total);
                    }
                }
                catch (Exception e)
                {
                    failure ??= e;
                    Volatile.Write(ref stop, 1);
                    try { gate.RemoveParticipant(); } catch (InvalidOperationException) { }
                }
            }) { IsBackground = true, Name = "WinCore benchmark CPU" };
            threads[i].Start();
        }
        gate.SignalAndWait();
        var clock = Stopwatch.StartNew();
        var lastTime = 0d;
        long lastBytes = 0;
        try
        {
            while (true)
            {
                Thread.Sleep(200);
                var now = clock.Elapsed.TotalSeconds;
                var total = bytes.Sum();
                report?.Invoke((total - lastBytes) / (double)Mb / Math.Max(1e-6, now - lastTime), Math.Min(1, now / duration.TotalSeconds),
                    bytes.Select(b => b / (double)Mb / now).ToArray());
                lastTime = now;
                lastBytes = total;
                if (token.IsCancellationRequested || failure is not null || now >= duration.TotalSeconds) break;
            }
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            foreach (var thread in threads) thread.Join();
        }
        if (failure is not null) throw new InvalidOperationException(failure.Message, failure);
        token.ThrowIfCancellationRequested();
        var seconds = clock.Elapsed.TotalSeconds;
        var per = bytes.Select(b => b / (double)Mb / seconds).ToArray();
        return (per.Sum(), per);
    }

    public static CpuResult Run(IProgress<BenchmarkProgress>? progress, CancellationToken token, double scale = 1,
        IReadOnlyList<PhysicalCore>? topology = null)
    {
        CpuTopology.FullSpeed();
        scale = Math.Clamp(scale, 0.02, 3);
        var cores = topology ?? CpuTopology.Read();
        var processors = cores.SelectMany(c => c.Processors).ToArray();
        var started = Stopwatch.StartNew();
        var single = new Dictionary<string, double>();
        var multi = new Dictionary<string, double>();
        var perThread = new Dictionary<string, double[]>();
        var steps = Kernels.Length * 2;
        foreach (var phase in new[] { "single", "multi" })
        {
            var isMulti = phase == "multi";
            var duration = TimeSpan.FromSeconds((isMulti ? 2.0 : 1.25) * scale);
            IReadOnlyList<LogicalProcessor?> targets = isMulti ? processors.Select(p => (LogicalProcessor?)p).ToArray() : [null];
            for (var i = 0; i < Kernels.Length; i++)
            {
                var kernel = Kernels[i];
                var step = (isMulti ? Kernels.Length : 0) + i;
                var (total, per) = RunKernel(kernel, targets, duration, (rate, fraction, _) =>
                    progress?.Report(new((step + fraction) / steps, $"cpu.{phase}.{kernel}", rate, "MB/s")), token);
                (isMulti ? multi : single)[kernel] = Math.Round(total, 1);
                if (isMulti) perThread[kernel] = per;
                progress?.Report(new((step + 1d) / steps, $"cpu.{phase}.{kernel}", total, "MB/s", Math.Round(total, 1)));
            }
        }
        var scoreSingle = BenchmarkScoring.CpuPart(single, multi: false);
        var scoreMulti = BenchmarkScoring.CpuPart(multi, multi: true);
        // velocidade de cada processador lógico em relação a uma thread sozinha, média dos kernels
        var relative = Enumerable.Range(0, processors.Length).Select(i =>
            Kernels.Where(k => single[k] > 0).Sum(k => perThread[k][i] / single[k]) / Kernels.Length).ToArray();
        var position = processors.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i);
        var perCore = cores.Select(c => new CoreScaling(c.EfficiencyClass,
            Math.Round(c.Processors.Sum(p => relative[position[p]]), 3),
            c.Processors.Select(p => Math.Round(relative[position[p]], 3)).ToArray())).ToArray();
        var singleSum = single.Values.Sum();
        return new(single, multi, scoreSingle, scoreMulti, BenchmarkScoring.Cpu(scoreSingle, scoreMulti),
            processors.Length, cores.Count, cores.Select(c => c.EfficiencyClass).Distinct().Count() > 1,
            processors.Select(p => p.Group).Distinct().Count(), cores.Any(c => c.Processors.Count > 1),
            singleSum > 0 ? Math.Round(multi.Values.Sum() / singleSum, 2) : null, perCore,
            Math.Round(started.Elapsed.TotalSeconds, 1));
    }
}
