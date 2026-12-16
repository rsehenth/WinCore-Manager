// Speed measurement methodology adapted from Cloudflare Speedtest (MIT, commit 564a2c113a0e2c014dc6377c13375524c252c3ee)
// and LibreSpeed CLI/speedtest (LGPL-3.0, commits 8ff85efeb8e290101ac9e6959ad09ba03e15b8fe and 172e15bf45c3fd00b20825c1f084c44701fd7aa0).
// Original C# implementation; see distribution/Licencas/NOTICE-CloudflareSpeedtest.md and NOTICE-LibreSpeed.md.
using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Authentication;
using System.Text.Json;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Diagnostics.SpeedTest;

internal enum SpeedTestErrorKind
{
    NetworkError,
    TlsFailure,
    HttpStatus,
    InvalidResponse,
    SizeLimit,
    Timeout,
    EndpointNotAuthorized,
    NoServerAvailable,
}

internal sealed class SpeedTestException(SpeedTestErrorKind kind, string? detail = null) : Exception(detail ?? kind.ToString())
{
    public SpeedTestErrorKind Kind { get; } = kind;
}

internal sealed class SpeedTestRunOptions
{
    public long MaxDownloadBytes { get; init; } = SpeedTestLimits.MaxDownloadBytes;
    public long MaxUploadBytes { get; init; } = SpeedTestLimits.MaxUploadBytes;
    public TimeSpan PhaseDuration { get; init; } = TimeSpan.FromSeconds(5);
    public int LatencyProbeCount { get; init; } = 8;
    public int LoadedLatencyThrottleMs { get; init; } = 400;
    public int MinSampleDurationMs { get; init; } = 10;
    public int RequestTimeoutMs { get; init; } = 15000;
    public long MaxDownloadRequestBytes { get; init; } = 8L * 1024 * 1024;
    public long MaxUploadRequestBytes { get; init; } = 4L * 1024 * 1024;
    public int MaxTotalDurationSeconds { get; init; } = SpeedTestLimits.MaxTotalDurationSeconds;
}

internal sealed record SpeedTestTarget(
    SpeedTestProvider Provider,
    string? ServerName,
    string? ServerEndpoint,
    Uri LatencyUri,
    Func<long, Uri> DownloadUri,
    Func<long, Uri> UploadUri,
    bool RequireEmptyLatencyBody,
    long DownloadAlignmentBytes = 1);

internal static class SpeedTestHttp
{
    public static HttpClient CreateClient(HttpMessageHandler? handler = null)
    {
        if (handler is not null)
            return new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        var sockets = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        return new HttpClient(sockets) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static void ValidateEndpoint(Uri? uri)
    {
        if (uri is not { IsAbsoluteUri: true } || string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
            throw new SpeedTestException(SpeedTestErrorKind.EndpointNotAuthorized);
        if (uri.Scheme == Uri.UriSchemeHttps) return;
        if (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback) return;
        throw new SpeedTestException(SpeedTestErrorKind.EndpointNotAuthorized);
    }

    public static SpeedTestException Classify(HttpRequestException error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is AuthenticationException) return new SpeedTestException(SpeedTestErrorKind.TlsFailure);
        }
        return new SpeedTestException(SpeedTestErrorKind.NetworkError);
    }

    public static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, int maxBytes,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
            throw new SpeedTestException(SpeedTestErrorKind.SizeLimit);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                if (memory.Length + read > maxBytes)
                    throw new SpeedTestException(SpeedTestErrorKind.SizeLimit);
                memory.Write(buffer, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
        return memory.ToArray();
    }

    public static void ValidateSuccess(HttpResponseMessage response)
    {
        if ((int)response.StatusCode != 200)
            throw new SpeedTestException(SpeedTestErrorKind.HttpStatus, ((int)response.StatusCode).ToString());
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null && mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
            throw new SpeedTestException(SpeedTestErrorKind.InvalidResponse, "HtmlResponse");
    }

    public static async Task<double> MeasureLatencyAsync(SpeedTestTarget target, HttpClient client,
        SpeedTestRunOptions options, CancellationToken cancellationToken)
    {
        ValidateEndpoint(target.LatencyUri);
        var started = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Math.Clamp(options.RequestTimeoutMs, 100, 60000));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, target.LatencyUri);
            request.Headers.UserAgent.ParseAdd("WinCoreManager-Diagnostics");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            ValidateSuccess(response);
            var body = await ReadLimitedAsync(response, 4096, timeout.Token).ConfigureAwait(false);
            if (target.RequireEmptyLatencyBody && body.Length > 0)
                throw new SpeedTestException(SpeedTestErrorKind.InvalidResponse, "NonEmptyLatencyBody");
            started.Stop();
            return started.Elapsed.TotalMilliseconds;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SpeedTestException(SpeedTestErrorKind.Timeout);
        }
        catch (HttpRequestException error)
        {
            throw Classify(error);
        }
        catch (IOException)
        {
            throw new SpeedTestException(SpeedTestErrorKind.NetworkError);
        }
    }

    public static double Percentile(IReadOnlyList<double> values, double percentile)
    {
        if (values.Count == 0) return double.NaN;
        var sorted = values.OrderBy(value => value).ToArray();
        if (sorted.Length == 1) return sorted[0];
        var position = Math.Clamp(percentile, 0, 1) * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        if (lower == upper) return sorted[lower];
        var weight = position - lower;
        return sorted[lower] * (1 - weight) + sorted[upper] * weight;
    }
}

internal sealed class RepeatingBinaryContent : HttpContent
{
    private readonly long _length;
    private readonly byte[] _buffer;
    private long _written;

    public RepeatingBinaryContent(long length)
    {
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
        _length = length;
        _buffer = new byte[64 * 1024];
        var state = 0x9E3779B97F4A7C15UL;
        for (var index = 0; index < _buffer.Length; index += 8)
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            BitConverter.TryWriteBytes(_buffer.AsSpan(index, 8), state);
        }
        Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        Headers.ContentLength = length;
        Headers.ContentEncoding.Add("identity");
    }

    public long BytesWritten => Interlocked.Read(ref _written);

    protected override bool TryComputeLength(out long length)
    {
        length = _length;
        return true;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context,
        CancellationToken cancellationToken)
    {
        var remaining = _length - Interlocked.Read(ref _written);
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = (int)Math.Min(_buffer.Length, remaining);
            await stream.WriteAsync(_buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            Interlocked.Add(ref _written, count);
            remaining -= count;
        }
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}

internal static class SpeedTestRunner
{
    public static SpeedTestResult EarlyResult(SpeedTestProvider provider, SpeedTestStatus status, string? reason,
        DateTimeOffset at, TimeSpan elapsed, SpeedTestRunOptions options, string? serverName = null,
        string? serverEndpoint = null) => new()
    {
        Provider = provider,
        Status = status,
        Reason = reason,
        At = at,
        ServerName = serverName,
        ServerEndpoint = serverEndpoint,
        Duration = elapsed,
        DataCapBytes = Math.Max(0, options.MaxDownloadBytes) + Math.Max(0, options.MaxUploadBytes),
    };

    public static async Task<SpeedTestResult> MeasureAsync(SpeedTestTarget target, HttpClient client,
        SpeedTestRunOptions options, IProgress<SpeedTestProgress>? progress, CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.Now;
        var total = Stopwatch.StartNew();
        var limitations = new List<string>();
        var maxDownload = Math.Max(0, options.MaxDownloadBytes);
        var maxUpload = Math.Max(0, options.MaxUploadBytes);
        var dataCap = maxDownload + maxUpload;
        long downloaded = 0;
        long uploaded = 0;
        var downloadLimited = false;
        var uploadLimited = false;
        double? idleLatency = null;
        double? jitter = null;
        double? downLoadedLatency = null;
        double? upLoadedLatency = null;
        double? downloadMbps = null;
        double? uploadMbps = null;
        var latencySamples = 0;

        void Report(SpeedTestPhase phase, double fraction) =>
            progress?.Report(new SpeedTestProgress(target.Provider, phase, Math.Clamp(fraction, 0, 1),
                downloadMbps, uploadMbps, idleLatency, null));

        SpeedTestResult Build(SpeedTestStatus status, string? reason)
        {
            total.Stop();
            double? bufferbloat = null;
            if (idleLatency is { } idle)
            {
                var loaded = new[] { downLoadedLatency, upLoadedLatency }
                    .Where(value => value is { } v && double.IsFinite(v))
                    .Select(value => value!.Value)
                    .ToArray();
                if (loaded.Length > 0)
                    bufferbloat = Math.Max(0, loaded.Max() - idle);
            }
            return new SpeedTestResult
            {
                Provider = target.Provider,
                Status = status,
                Reason = reason,
                At = startedAt,
                ServerName = target.ServerName,
                ServerEndpoint = target.ServerEndpoint,
                DownloadMbps = downloadMbps,
                UploadMbps = uploadMbps,
                IdleLatencyMs = idleLatency,
                DownloadLoadedLatencyMs = downLoadedLatency,
                UploadLoadedLatencyMs = upLoadedLatency,
                JitterMs = jitter,
                PacketLossPercent = null,
                BufferbloatMs = bufferbloat,
                Duration = total.Elapsed,
                DownloadedBytes = downloaded,
                UploadedBytes = uploaded,
                DataCapBytes = dataCap,
                LimitedByCap = downloadLimited || uploadLimited,
                LatencySamples = latencySamples,
                Limitations = limitations.Distinct(StringComparer.Ordinal).ToArray(),
            };
        }

        try
        {
            using var overall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            overall.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(options.MaxTotalDurationSeconds, 5, 180)));
            var token = overall.Token;

            Report(SpeedTestPhase.Preparing, 0.02);

            var latencyValues = new List<double>();
            var latencyTasks = new List<double?>();
            for (var index = 0; index < Math.Clamp(options.LatencyProbeCount, 1, 30); index++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var ms = await SpeedTestHttp.MeasureLatencyAsync(target, client, options, token)
                        .ConfigureAwait(false);
                    latencyValues.Add(ms);
                    latencyTasks.Add(ms);
                    latencySamples++;
                }
                catch (SpeedTestException error) when (error.Kind is SpeedTestErrorKind.Timeout or SpeedTestErrorKind.NetworkError)
                {
                    latencyTasks.Add(null);
                }
                Report(SpeedTestPhase.Latency, 0.05 + 0.15 * (index + 1) / Math.Max(1, options.LatencyProbeCount));
            }
            if (latencyValues.Count == 0)
                throw new SpeedTestException(SpeedTestErrorKind.NetworkError, "LatencyFailed");
            idleLatency = SpeedTestHttp.Percentile(latencyValues, 0.5);
            if (latencyValues.Count >= 2)
            {
                var delta = 0.0;
                var previous = latencyValues[0];
                for (var index = 1; index < latencyValues.Count; index++)
                {
                    delta += Math.Abs(latencyValues[index] - previous);
                    previous = latencyValues[index];
                }
                jitter = delta / (latencyValues.Count - 1);
            }

            if (maxDownload > 0)
            {
                var phase = Stopwatch.StartNew();
                using var phaseCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                var loadedTask = SampleLoadedLatencyAsync(target, client, options, phaseCts.Token);
                var samples = new List<double>();
                var allSamples = new List<double>();
                var round = 0;
                double? bytesPerMs = null;
                long[] sizes = [256 * 1024, 1024 * 1024, 4 * 1024 * 1024, 8 * 1024 * 1024];
                while (downloaded < maxDownload && phase.Elapsed < options.PhaseDuration)
                {
                    token.ThrowIfCancellationRequested();
                    var remainingCap = maxDownload - downloaded;
                    var alignment = Math.Max(1, target.DownloadAlignmentBytes);
                    var maxRequest = Math.Max(alignment, options.MaxDownloadRequestBytes);
                    var desired = FitToRequestTimeout(
                        Math.Max(alignment, Math.Min(sizes[Math.Min(round, sizes.Length - 1)], maxRequest)),
                        bytesPerMs, options, alignment);
                    var aligned = Math.Min(desired, remainingCap) / alignment * alignment;
                    if (aligned < alignment || aligned <= 0)
                    {
                        if (remainingCap < alignment) downloadLimited = true;
                        break;
                    }
                    round++;
                    var (bytes, elapsedMs, truncated) = await DownloadOnceAsync(target, client, aligned, options,
                            count => downloaded += count, token)
                        .ConfigureAwait(false);
                    if (downloaded >= maxDownload) downloadLimited = true;
                    if (truncated)
                    {
                        downloadLimited = true;
                        break;
                    }
                    if (elapsedMs > 0 && bytes > 0)
                    {
                        bytesPerMs = bytes / elapsedMs;
                        var mbps = bytes * 8.0 / (elapsedMs / 1000.0) / 1_000_000.0;
                        allSamples.Add(mbps);
                        if (elapsedMs >= options.MinSampleDurationMs) samples.Add(mbps);
                    }
                    double? current = samples.Count > 0 ? SpeedTestHttp.Percentile(samples, 0.9) : null;
                    downloadMbps = current;
                    Report(SpeedTestPhase.Download, 0.2 + 0.4 * Math.Clamp((double)downloaded / Math.Max(1, maxDownload), 0, 1));
                }
                phaseCts.Cancel();
                downLoadedLatency = await CollectLoadedLatencyAsync(loadedTask).ConfigureAwait(false);
                if (samples.Count > 0)
                    downloadMbps = SpeedTestHttp.Percentile(samples, 0.9);
                else if (allSamples.Count > 0)
                {
                    downloadMbps = SpeedTestHttp.Percentile(allSamples, 0.9);
                    limitations.Add("ShortSamples");
                }
                phase.Stop();
            }

            if (maxUpload > 0)
            {
                var phase = Stopwatch.StartNew();
                using var phaseCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                var loadedTask = SampleLoadedLatencyAsync(target, client, options, phaseCts.Token);
                var samples = new List<double>();
                var allSamples = new List<double>();
                var round = 0;
                double? bytesPerMs = null;
                long[] sizes = [128 * 1024, 512 * 1024, 2 * 1024 * 1024, 4 * 1024 * 1024];
                while (uploaded < maxUpload && phase.Elapsed < options.PhaseDuration)
                {
                    token.ThrowIfCancellationRequested();
                    var remainingCap = maxUpload - uploaded;
                    var desired = FitToRequestTimeout(
                        Math.Min(sizes[Math.Min(round, sizes.Length - 1)], options.MaxUploadRequestBytes),
                        bytesPerMs, options, 1);
                    var requestBytes = Math.Min(desired, remainingCap);
                    if (requestBytes <= 0)
                    {
                        uploadLimited = true;
                        break;
                    }
                    round++;
                    var (written, elapsedMs, completed) = await UploadOnceAsync(target, client, requestBytes, options,
                            count => uploaded += count, token)
                        .ConfigureAwait(false);
                    if (uploaded >= maxUpload) uploadLimited = true;
                    if (completed && elapsedMs > 0 && written > 0)
                    {
                        bytesPerMs = written / elapsedMs;
                        var mbps = written * 8.0 / (elapsedMs / 1000.0) / 1_000_000.0;
                        allSamples.Add(mbps);
                        if (elapsedMs >= options.MinSampleDurationMs) samples.Add(mbps);
                    }
                    double? current = samples.Count > 0 ? SpeedTestHttp.Percentile(samples, 0.9) : null;
                    uploadMbps = current;
                    Report(SpeedTestPhase.Upload, 0.6 + 0.35 * Math.Clamp((double)uploaded / Math.Max(1, maxUpload), 0, 1));
                }
                phaseCts.Cancel();
                upLoadedLatency = await CollectLoadedLatencyAsync(loadedTask).ConfigureAwait(false);
                if (samples.Count > 0)
                    uploadMbps = SpeedTestHttp.Percentile(samples, 0.9);
                else if (allSamples.Count > 0)
                {
                    uploadMbps = SpeedTestHttp.Percentile(allSamples, 0.9);
                    limitations.Add("ShortSamples");
                }
                phase.Stop();
            }

            token.ThrowIfCancellationRequested();
            Report(SpeedTestPhase.Completed, 1);
            return Build(SpeedTestStatus.Completed, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Build(SpeedTestStatus.Cancelled, "UserCancelled");
        }
        catch (OperationCanceledException)
        {
            return Build(SpeedTestStatus.Failed, "Timeout");
        }
        catch (SpeedTestException error)
        {
            return Build(SpeedTestStatus.Failed, ReasonText(error.Kind));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.speedtest", ex, "speed test failed");
            return Build(SpeedTestStatus.Failed, "UnexpectedError");
        }
    }

    // Caps a request at half the per-request timeout for the last measured rate, so the size ramp cannot
    // time out by construction on slow links (a timed-out request fails the whole test).
    internal static long FitToRequestTimeout(long desired, double? bytesPerMs, SpeedTestRunOptions options, long alignment)
    {
        alignment = Math.Max(1, alignment);
        if (bytesPerMs is not { } rate || !double.IsFinite(rate) || rate <= 0) return desired;
        var budget = rate * Math.Clamp(options.RequestTimeoutMs, 100, 60000) / 2.0;
        if (budget >= desired) return desired;
        return Math.Max(alignment, (long)budget / alignment * alignment);
    }

    private static string ReasonText(SpeedTestErrorKind kind) => kind switch
    {
        SpeedTestErrorKind.TlsFailure => "TlsFailure",
        SpeedTestErrorKind.HttpStatus => "HttpStatus",
        SpeedTestErrorKind.InvalidResponse => "InvalidResponse",
        SpeedTestErrorKind.SizeLimit => "SizeLimit",
        SpeedTestErrorKind.Timeout => "Timeout",
        SpeedTestErrorKind.EndpointNotAuthorized => "EndpointNotAuthorized",
        SpeedTestErrorKind.NoServerAvailable => "NoServerAvailable",
        _ => "NetworkError",
    };

    private static Task<double?> SampleLoadedLatencyAsync(SpeedTestTarget target, HttpClient client,
        SpeedTestRunOptions options, CancellationToken cancellationToken)
    {
        var values = new List<double>();
        var gate = new object();
        var task = Task.Run(async () =>
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(Math.Max(1, options.LoadedLatencyThrottleMs), cancellationToken).ConfigureAwait(false);
                    try
                    {
                        var ms = await SpeedTestHttp.MeasureLatencyAsync(target, client, options, cancellationToken)
                            .ConfigureAwait(false);
                        lock (gate) values.Add(ms);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (SpeedTestException)
                    {
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
        return CollectLoadedLatencyAsync(task, values, gate);
    }

    private static async Task<double?> CollectLoadedLatencyAsync(Task task, List<double> values, object gate)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        lock (gate)
            return values.Count == 0 ? null : SpeedTestHttp.Percentile(values, 0.5);
    }

    private static async Task<double?> CollectLoadedLatencyAsync(Task<double?> capture)
    {
        try { return await capture.ConfigureAwait(false); }
        catch (OperationCanceledException) { return null; }
    }

    private static async Task<(long Bytes, double ElapsedMs, bool Truncated)> DownloadOnceAsync(
        SpeedTestTarget target, HttpClient client, long requestedBytes, SpeedTestRunOptions options,
        Action<long> onBytes, CancellationToken cancellationToken)
    {
        var uri = target.DownloadUri(requestedBytes);
        SpeedTestHttp.ValidateEndpoint(uri);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Math.Clamp(options.RequestTimeoutMs, 100, 60000));
        var started = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("WinCoreManager-Diagnostics");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            SpeedTestHttp.ValidateSuccess(response);
            if (response.Content.Headers.ContentLength is { } length && length > requestedBytes)
                throw new SpeedTestException(SpeedTestErrorKind.SizeLimit);
            var maxRead = Math.Min(requestedBytes, options.MaxDownloadBytes);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
            long total = 0;
            var truncated = false;
            try
            {
                while (true)
                {
                    var read = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    if (total + read > maxRead)
                    {
                        onBytes(maxRead - total);
                        total = maxRead;
                        truncated = true;
                        break;
                    }
                    total += read;
                    onBytes(read);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
            started.Stop();
            if (total == 0) throw new SpeedTestException(SpeedTestErrorKind.InvalidResponse, "EmptyDownload");
            return (total, started.Elapsed.TotalMilliseconds, truncated);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new SpeedTestException(SpeedTestErrorKind.Timeout);
        }
        catch (HttpRequestException error)
        {
            throw SpeedTestHttp.Classify(error);
        }
        catch (IOException)
        {
            throw new SpeedTestException(SpeedTestErrorKind.NetworkError);
        }
    }

    private static async Task<(long Written, double ElapsedMs, bool Completed)> UploadOnceAsync(
        SpeedTestTarget target, HttpClient client, long requestedBytes, SpeedTestRunOptions options,
        Action<long> onBytes, CancellationToken cancellationToken)
    {
        var uri = target.UploadUri(requestedBytes);
        SpeedTestHttp.ValidateEndpoint(uri);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Math.Clamp(options.RequestTimeoutMs, 100, 60000));
        using var content = new RepeatingBinaryContent(requestedBytes);
        var started = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
            request.Headers.UserAgent.ParseAdd("WinCoreManager-Diagnostics");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            SpeedTestHttp.ValidateSuccess(response);
            _ = await SpeedTestHttp.ReadLimitedAsync(response, 4096, timeout.Token).ConfigureAwait(false);
            started.Stop();
            var written = content.BytesWritten;
            return (written, started.Elapsed.TotalMilliseconds, written == requestedBytes);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new SpeedTestException(SpeedTestErrorKind.Timeout);
        }
        catch (HttpRequestException error)
        {
            throw SpeedTestHttp.Classify(error);
        }
        catch (IOException)
        {
            throw new SpeedTestException(SpeedTestErrorKind.NetworkError);
        }
        finally
        {
            // Counted once, including bytes already sent when the request fails or is cancelled.
            onBytes(content.BytesWritten);
        }
    }
}
