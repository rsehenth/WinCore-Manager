using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.Network.Diagnostics.SpeedTest;

namespace WinCoreManager.Tests.Network.Diagnostics;

// Etapa 06C audit regressions: request sizing vs. timeout, byte accounting on interrupted transfers,
// mid-body network errors and the HTTPS connectivity endpoint.
public class SpeedTestAuditTests
{
    private static readonly Uri Base = new("https://speed.example.test/");

    private static SpeedTestRunOptions Options(long download, long upload) => new()
    {
        MaxDownloadBytes = download,
        MaxUploadBytes = upload,
        PhaseDuration = TimeSpan.FromSeconds(2),
        LatencyProbeCount = 2,
        LoadedLatencyThrottleMs = 50,
        MinSampleDurationMs = 0,
        RequestTimeoutMs = 3000,
        MaxDownloadRequestBytes = 128 * 1024,
        MaxUploadRequestBytes = 64 * 1024,
        MaxTotalDurationSeconds = 20,
    };

    [Fact]
    public void Request_size_is_capped_to_half_the_timeout_at_the_measured_rate()
    {
        var options = new SpeedTestRunOptions { RequestTimeoutMs = 15000 };
        // 1 byte/ms over 7.5 s = 7500 bytes.
        Assert.Equal(7500, SpeedTestRunner.FitToRequestTimeout(4 * 1024 * 1024, 1.0, options, 1));
        // Never below one alignment unit (LibreSpeed ckSize is whole MiB).
        Assert.Equal(1024 * 1024, SpeedTestRunner.FitToRequestTimeout(4 * 1024 * 1024, 1.0, options, 1024 * 1024));
        // Fast links and the first request keep the planned size.
        Assert.Equal(8 * 1024 * 1024, SpeedTestRunner.FitToRequestTimeout(8 * 1024 * 1024, 125_000, options, 1));
        Assert.Equal(256 * 1024, SpeedTestRunner.FitToRequestTimeout(256 * 1024, null, options, 1));
        Assert.Equal(256 * 1024, SpeedTestRunner.FitToRequestTimeout(256 * 1024, double.NaN, options, 1));
    }

    [Fact]
    public async Task Slow_link_ramp_does_not_time_out_the_whole_test()
    {
        // ~1-1.6 KB/ms: 256 KiB and 1 MiB fit the 2 s phase, a 4 MiB request (2.6-4 s) would exceed the 1.5 s timeout.
        using var server = new LoopbackHttpServer(request =>
        {
            if (request.Path == "/meta") return LoopbackResponse.Json("{\"colo\":\"GRU\"}");
            if (request.Path == "/__down")
            {
                var bytes = request.QueryInt("bytes");
                if (bytes <= 0) return LoopbackResponse.Ok("application/octet-stream", []);
                return new LoopbackResponse(200, "application/octet-stream", new byte[bytes],
                    ChunkSize: 16 * 1024, DelayPerChunkMs: 10);
            }
            return LoopbackResponse.Text(404, "missing");
        });
        var options = new SpeedTestRunOptions
        {
            MaxDownloadBytes = 16 * 1024 * 1024,
            MaxUploadBytes = 0,
            PhaseDuration = TimeSpan.FromSeconds(2),
            LatencyProbeCount = 1,
            LoadedLatencyThrottleMs = 200,
            MinSampleDurationMs = 0,
            RequestTimeoutMs = 1500,
            MaxDownloadRequestBytes = 4 * 1024 * 1024,
            MaxTotalDurationSeconds = 20,
        };
        var engine = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(),
            new CloudflareEndpoints(server.BaseUri), options);

        var result = await engine.RunAsync().WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(SpeedTestStatus.Completed, result.Status);
        Assert.NotNull(result.DownloadMbps);
        Assert.DoesNotContain(server.Requests, request => request.Path == "/__down" &&
                                                         request.QueryInt("bytes") >= 4 * 1024 * 1024);
    }

    [Fact]
    public async Task Interrupted_download_counts_received_bytes_and_reports_network_error()
    {
        const int delivered = 100_000;
        using var handler = new ThrowingHttpMessageHandler((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/meta") return Task.FromResult(Json("{\"colo\":\"GRU\"}"));
            if (path == "/__down" && request.RequestUri.Query == "?bytes=0") return Task.FromResult(Empty());
            if (path == "/__down") return Task.FromResult(Binary(new FailingStream(delivered)));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        var engine = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(handler),
            new CloudflareEndpoints(Base), Options(512 * 1024, 0));

        var result = await engine.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(SpeedTestStatus.Failed, result.Status);
        Assert.Equal("NetworkError", result.Reason);
        Assert.Equal(delivered, result.DownloadedBytes);
        Assert.Null(result.DownloadMbps);
    }

    [Fact]
    public async Task Failed_upload_counts_bytes_already_sent()
    {
        using var handler = new ThrowingHttpMessageHandler(async (request, token) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/meta") return Json("{\"colo\":\"GRU\"}");
            if (path == "/__down") return Empty();
            if (path == "/__up")
            {
                await request.Content!.CopyToAsync(Stream.Null, token).ConfigureAwait(false);
                throw new HttpRequestException("connection reset");
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var options = Options(0, 256 * 1024);
        var engine = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(handler),
            new CloudflareEndpoints(Base), options);

        var result = await engine.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(SpeedTestStatus.Failed, result.Status);
        Assert.Equal("NetworkError", result.Reason);
        Assert.Equal(options.MaxUploadRequestBytes, result.UploadedBytes);
        Assert.Null(result.UploadMbps);
    }

    [Fact]
    public void Default_https_check_avoids_endpoint_without_valid_certificate()
    {
        var options = new ConnectivityDiagnosticOptions();
        Assert.Equal(Uri.UriSchemeHttps, options.HttpsUri.Scheme);
        Assert.DoesNotContain("msftconnecttest", options.HttpsUri.Host, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("msftncsi", options.HttpsUri.Host, StringComparison.OrdinalIgnoreCase);
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Empty() => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent([]),
    };

    private static HttpResponseMessage Binary(Stream stream)
    {
        var content = new StreamContent(stream);
        content.Headers.ContentType = new("application/octet-stream");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    // Yields zeros up to a limit, then fails like a reset connection.
    private sealed class FailingStream(int limit) : Stream
    {
        private int _position;

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= limit) throw new IOException("connection reset");
            var read = Math.Min(count, limit - _position);
            Array.Clear(buffer, offset, read);
            _position += read;
            return read;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
