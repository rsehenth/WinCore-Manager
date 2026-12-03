using System.Net.Http;
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace WinCoreManager.Services.Benchmark;

/// <summary>
/// Teste de internet, só quando o usuário pede. Port de <c>network()</c>/<c>_transfer()</c> de stellarhub/engine/benchmark.py
/// (StellarHub 3.0.0, GPL-3.0): latência pelo tempo de abertura de conexões TCP (12 amostras, mediana e variação),
/// download e upload paralelos em speed.cloudflare.com com rampa de 1 s descartada.
/// Nada sobre o PC é enviado: o upload é composto apenas de zeros e o User-Agent é genérico.
/// O volume transferido tem teto por direção (<see cref="DefaultCapBytes"/>).
/// </summary>
public sealed class NetworkBenchmark(Uri? endpoint = null, long capBytes = NetworkBenchmark.DefaultCapBytes,
    TimeSpan? connectTimeout = null)
{
    public static readonly Uri DefaultEndpoint = new("https://speed.cloudflare.com/");
    public const long DefaultCapBytes = 200L * 1000 * 1000;
    private const int Connections = 4;

    public Uri Endpoint { get; } = endpoint ?? DefaultEndpoint;
    public long CapBytes { get; } = capBytes;
    private readonly TimeSpan _connectTimeout = connectTimeout ?? TimeSpan.FromSeconds(10);

    public async Task<NetworkResult> RunAsync(IProgress<BenchmarkProgress>? progress, CancellationToken token, double scale = 1)
    {
        scale = Math.Clamp(scale, 0.05, 3);
        var clock = Stopwatch.StartNew();
        using var handler = new SocketsHttpHandler
        {
            MaxConnectionsPerServer = Connections, ConnectTimeout = _connectTimeout, UseProxy = true,
            AutomaticDecompression = DecompressionMethods.None, UseCookies = false, AllowAutoRedirect = false,
        };
        using var client = new HttpClient(handler) { BaseAddress = Endpoint, Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WinCoreManager-Benchmark");
        progress?.Report(new(0.01, "network.connect", Detail: Endpoint.Host));

        string? colo;
        try
        {
            using var probe = new CancellationTokenSource(_connectTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, probe.Token);
            using var response = await client.GetAsync("__down?bytes=0", linked.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            colo = Header(response, "cf-meta-colo") ?? Header(response, "colo") ?? RayColo(Header(response, "cf-ray"));
        }
        catch (Exception e) when (e is HttpRequestException or SocketException or OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new BenchmarkUnavailableException("Benchmark.Error.NetworkUnreachable", Endpoint.Host);
        }

        var latencies = await LatencyAsync(progress, token).ConfigureAwait(false);
        if (latencies.Count == 0) throw new BenchmarkUnavailableException("Benchmark.Error.NetworkUnreachable", Endpoint.Host);
        var (latency, jitter) = Summarize(latencies);

        var seconds = 7.0 * scale;
        var (down, downBytes) = await TransferAsync(client, upload: false, seconds,
            (rate, f) => progress?.Report(new((1 + f) / 3, "network.down", rate, "Mbps")), token).ConfigureAwait(false);
        progress?.Report(new(2 / 3d, "network.down", Value: down, Unit: "Mbps"));
        var (up, upBytes) = await TransferAsync(client, upload: true, seconds,
            (rate, f) => progress?.Report(new((2 + f) / 3, "network.up", rate, "Mbps")), token).ConfigureAwait(false);
        progress?.Report(new(1, "network.up", Value: up, Unit: "Mbps"));
        return new(Endpoint.Host, colo, latency, jitter, Math.Round(down, 1), Math.Round(up, 1), downBytes, upBytes,
            Math.Round(clock.Elapsed.TotalSeconds, 1));
    }

    /// <summary>Mediana (sem a primeira amostra, que paga caches frios) e variação média entre amostras consecutivas.</summary>
    internal static (double Latency, double Jitter) Summarize(IReadOnlyList<double> samples)
    {
        var list = samples.Count > 4 ? samples.Skip(1).ToArray() : samples.ToArray();
        var sorted = list.Order().ToArray();
        var jitter = list.Zip(list.Skip(1), (a, b) => Math.Abs(a - b)).DefaultIfEmpty(0).Sum() / Math.Max(1, list.Length - 1);
        return (Math.Round(sorted[sorted.Length / 2], 1), Math.Round(jitter, 1));
    }

    private async Task<List<double>> LatencyAsync(IProgress<BenchmarkProgress>? progress, CancellationToken token)
    {
        IPAddress[] addresses;
        try
        {
            using var dnsTimeout = new CancellationTokenSource(_connectTimeout);
            using var dnsLinked = CancellationTokenSource.CreateLinkedTokenSource(token, dnsTimeout.Token);
            addresses = await Dns.GetHostAddressesAsync(Endpoint.Host, dnsLinked.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException && !token.IsCancellationRequested)
        {
            return [];
        }
        var address = addresses.FirstOrDefault();
        var samples = new List<double>();
        if (address is null) return samples;
        var port = Endpoint.Port;
        for (var i = 0; i < 12; i++)
        {
            token.ThrowIfCancellationRequested();
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
            var started = Stopwatch.GetTimestamp();
            try
            {
                await socket.ConnectAsync(address, port, linked.Token).ConfigureAwait(false);
                samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException && !token.IsCancellationRequested) { }
            progress?.Report(new((i + 1) / 12d / 3, "network.latency", Value: samples.Count > 0 ? Math.Round(samples[^1], 1) : null, Unit: "ms"));
            await Task.Delay(50, token).ConfigureAwait(false);
        }
        return samples;
    }

    /// <summary>Transferências paralelas por <paramref name="seconds"/> ou até o teto. Retorna (Mbit/s, bytes).</summary>
    private async Task<(double Mbps, long Bytes)> TransferAsync(HttpClient client, bool upload, double seconds,
        Action<double, double> report, CancellationToken token)
    {
        long moved = 0;
        long reserved = 0;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);

        long Reserve(long wanted)
        {
            while (true)
            {
                var current = Volatile.Read(ref reserved);
                var remaining = CapBytes - current;
                if (remaining <= 0) return 0;
                var take = Math.Min(wanted, remaining);
                if (Interlocked.CompareExchange(ref reserved, current + take, current) == current) return take;
            }
        }

        var workers = Enumerable.Range(0, Connections).Select(_ => Task.Run(async () =>
        {
            var buffer = new byte[64 * 1024];
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    if (upload)
                    {
                        var budget = Reserve(8_000_000);
                        if (budget <= 0) break;
                        using var content = new CountingContent(budget, n =>
                        {
                            if (Interlocked.Add(ref moved, n) >= CapBytes) stop.Cancel();
                        });
                        using var response = await client.PostAsync("__up", content, stop.Token).ConfigureAwait(false);
                        response.EnsureSuccessStatusCode();
                    }
                    else
                    {
                        var budget = Reserve(25_000_000);
                        if (budget <= 0) break;
                        using var response = await client.GetAsync($"__down?bytes={budget}", HttpCompletionOption.ResponseHeadersRead,
                            stop.Token).ConfigureAwait(false);
                        response.EnsureSuccessStatusCode();
                        await using var stream = await response.Content.ReadAsStreamAsync(stop.Token).ConfigureAwait(false);
                        long chunkRemaining = budget;
                        int read;
                        while (chunkRemaining > 0 && (read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, chunkRemaining)), stop.Token).ConfigureAwait(false)) > 0)
                        {
                            chunkRemaining -= read;
                            if (Interlocked.Add(ref moved, read) >= CapBytes) { stop.Cancel(); break; }
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            // uma conexão derrubada encerra só aquele fluxo; sem nenhum byte, o teste falha abaixo
            catch (Exception e) when (e is HttpRequestException or IOException or SocketException) { }
        })).ToArray();

        var clock = Stopwatch.StartNew();
        double? baseTime = null;
        long baseBytes = 0, lastBytes = 0;
        var lastTime = 0d;
        try
        {
            while (true)
            {
                await Task.Delay(200, token).ConfigureAwait(false);
                var now = clock.Elapsed.TotalSeconds;
                var total = Interlocked.Read(ref moved);
                if (baseTime is null && now >= 1.0) { baseTime = now; baseBytes = total; }
                report((total - lastBytes) * 8 / 1e6 / Math.Max(1e-6, now - lastTime), Math.Min(1, now / seconds));
                lastTime = now;
                lastBytes = total;
                if (now >= seconds || total >= CapBytes || workers.All(w => w.IsCompleted)) break;
            }
        }
        finally
        {
            stop.Cancel();
            await Task.WhenAny(Task.WhenAll(workers), Task.Delay(3000, CancellationToken.None)).ConfigureAwait(false);
        }
        token.ThrowIfCancellationRequested();
        var end = clock.Elapsed.TotalSeconds;
        var endBytes = Interlocked.Read(ref moved);
        if (baseTime is null || end - baseTime < 0.5) { baseTime = 0; baseBytes = 0; }
        if (endBytes - baseBytes <= 0)
            throw new BenchmarkUnavailableException("Benchmark.Error.NetworkUnreachable", Endpoint.Host);
        return ((endBytes - baseBytes) * 8 / 1e6 / (end - baseTime.Value), endBytes);
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    /// <summary>cf-ray termina com o código do datacenter (ex.: "8f1c2a3b4c5d6e7f-GRU").</summary>
    internal static string? RayColo(string? ray) => ray?.LastIndexOf('-') is int i and >= 0 && i < ray.Length - 1 ? ray[(i + 1)..] : null;

    /// <summary>Corpo de upload: zeros, contados à medida que saem.</summary>
    private sealed class CountingContent : HttpContent
    {
        private readonly long length;
        private readonly Action<int> sent;

        public CountingContent(long length, Action<int> sent)
        {
            this.length = length;
            this.sent = sent;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken token)
        {
            var chunk = new byte[64 * 1024];
            for (long done = 0; done < length;)
            {
                var n = (int)Math.Min(chunk.Length, length - done);
                await stream.WriteAsync(chunk.AsMemory(0, n), token).ConfigureAwait(false);
                done += n;
                sent(n);
            }
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override bool TryComputeLength(out long size)
        {
            size = length;
            return true;
        }
    }
}
