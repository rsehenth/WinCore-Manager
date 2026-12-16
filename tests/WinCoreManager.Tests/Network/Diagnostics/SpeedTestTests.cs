using System.Net;
using System.Net.Http;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.Network.Diagnostics.SpeedTest;

namespace WinCoreManager.Tests.Network.Diagnostics;

public class SpeedTestTests
{
    private static SpeedTestRunOptions SmallOptions(long downloadCap = 512 * 1024, long uploadCap = 128 * 1024) => new()
    {
        MaxDownloadBytes = downloadCap,
        MaxUploadBytes = uploadCap,
        PhaseDuration = TimeSpan.FromSeconds(2),
        LatencyProbeCount = 2,
        LoadedLatencyThrottleMs = 1,
        MinSampleDurationMs = 0,
        RequestTimeoutMs = 3000,
        MaxDownloadRequestBytes = 128 * 1024,
        MaxUploadRequestBytes = 64 * 1024,
        MaxTotalDurationSeconds = 20,
    };

    private static LoopbackHttpServer CreateCloudflareServer()
    {
        return new LoopbackHttpServer(async request =>
        {
            if (request.Path == "/meta")
                return LoopbackResponse.Json("{\"colo\":\"GRU\",\"city\":\"São Paulo\"}");
            if (request.Path == "/__down")
            {
                var bytes = request.QueryInt("bytes");
                if (bytes <= 0) return LoopbackResponse.Ok("application/octet-stream", []);
                return new LoopbackResponse(200, "application/octet-stream", new byte[bytes],
                    ChunkSize: 16 * 1024, DelayPerChunkMs: 2);
            }
            if (request.Path == "/__up")
            {
                await Task.Delay(15).ConfigureAwait(false);
                return LoopbackResponse.Ok("application/octet-stream", []);
            }
            return LoopbackResponse.Text(404, "missing");
        });
    }

    [Fact]
    public async Task Cloudflare_loopback_measures_download_upload_latency_loaded_latency_and_cap()
    {
        using var server = CreateCloudflareServer();
        var options = SmallOptions();
        var engine = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(),
            new CloudflareEndpoints(server.BaseUri), options);
        var progress = new List<SpeedTestProgress>();

        var result = await engine.RunAsync(new InlineProgress<SpeedTestProgress>(progress.Add))
            .WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(SpeedTestStatus.Completed, result.Status);
        Assert.Equal(SpeedTestProvider.Cloudflare, result.Provider);
        Assert.Contains("GRU", result.ServerName);
        Assert.Equal("127.0.0.1", result.ServerEndpoint);
        Assert.NotNull(result.IdleLatencyMs);
        Assert.True(result.IdleLatencyMs > 0);
        Assert.NotNull(result.DownloadMbps);
        Assert.True(result.DownloadMbps > 0);
        Assert.NotNull(result.UploadMbps);
        Assert.True(result.UploadMbps > 0);
        Assert.NotNull(result.DownloadLoadedLatencyMs);
        Assert.NotNull(result.UploadLoadedLatencyMs);
        Assert.NotNull(result.JitterMs);
        Assert.Null(result.PacketLossPercent);
        Assert.NotNull(result.BufferbloatMs);
        Assert.Equal(2, result.LatencySamples);
        Assert.InRange(result.DownloadedBytes, 1, options.MaxDownloadBytes);
        Assert.InRange(result.UploadedBytes, 1, options.MaxUploadBytes);
        Assert.True(result.LimitedByCap);
        Assert.Equal(options.MaxDownloadBytes + options.MaxUploadBytes, result.DataCapBytes);
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.Contains(progress, item => item.Phase == SpeedTestPhase.Latency);
        Assert.Contains(progress, item => item.Phase == SpeedTestPhase.Download);
        Assert.Contains(progress, item => item.Phase == SpeedTestPhase.Upload);
        Assert.Contains(progress, item => item.Phase == SpeedTestPhase.Completed);
        Assert.Contains(server.Requests, request => request.Method == "GET" && request.Path == "/__down" &&
                                                   request.QueryInt("bytes") > 0);
        Assert.Contains(server.Requests, request => request.Method == "POST" && request.Path == "/__up" &&
                                                   request.BodyBytes > 0);
    }

    [Fact]
    public async Task LibreSpeed_loopback_selects_server_and_measures_with_megabyte_chunks()
    {
        LoopbackHttpServer? server = null;
        server = new LoopbackHttpServer(async request =>
        {
            if (request.Path == "/servers.php")
            {
                var baseUrl = server!.BaseUri.ToString();
                return LoopbackResponse.Json(
                    "[{\"name\":\"Loopback\",\"server\":\"" + baseUrl + "\",\"dlURL\":\"garbage.php\"," +
                    "\"ulURL\":\"empty.php\",\"pingURL\":\"empty.php\",\"sponsorName\":\"Fixture\"}]");
            }
            if (request.Path == "/garbage.php")
            {
                var megabytes = Math.Max(1, request.QueryInt("ckSize", 1));
                return new LoopbackResponse(200, "application/octet-stream", new byte[1024 * 1024 * megabytes],
                    ChunkSize: 64 * 1024, DelayPerChunkMs: 1);
            }
            if (request.Path == "/empty.php" && request.Method == "POST")
            {
                await Task.Delay(10).ConfigureAwait(false);
                return LoopbackResponse.Ok("text/plain", []);
            }
            if (request.Path == "/empty.php") return LoopbackResponse.Ok("text/plain", []);
            return LoopbackResponse.Text(404, "missing");
        });
        using (server)
        {
            var options = SmallOptions(downloadCap: 1024 * 1024, uploadCap: 64 * 1024);
            options = new SpeedTestRunOptions
            {
                MaxDownloadBytes = options.MaxDownloadBytes,
                MaxUploadBytes = options.MaxUploadBytes,
                PhaseDuration = options.PhaseDuration,
                LatencyProbeCount = options.LatencyProbeCount,
                LoadedLatencyThrottleMs = options.LoadedLatencyThrottleMs,
                MinSampleDurationMs = 0,
                RequestTimeoutMs = options.RequestTimeoutMs,
                MaxDownloadRequestBytes = 1024 * 1024,
                MaxUploadRequestBytes = 64 * 1024,
                MaxTotalDurationSeconds = 20,
            };
            var endpoints = new LibreSpeedEndpoints(new Uri(server.BaseUri, "servers.php")) { MaxCandidateServers = 2 };
            var engine = new LibreSpeedEngine(SpeedTestHttp.CreateClient(), endpoints, options);

            var result = await engine.RunAsync().WaitAsync(TimeSpan.FromSeconds(15));

            Assert.Equal(SpeedTestStatus.Completed, result.Status);
            Assert.Equal(SpeedTestProvider.LibreSpeed, result.Provider);
            Assert.Equal("Loopback · Fixture", result.ServerName);
            Assert.NotNull(result.DownloadMbps);
            Assert.True(result.DownloadMbps > 0);
            Assert.NotNull(result.UploadMbps);
            Assert.True(result.UploadMbps > 0);
            Assert.NotNull(result.IdleLatencyMs);
            Assert.InRange(result.DownloadedBytes, 1, options.MaxDownloadBytes);
            Assert.InRange(result.UploadedBytes, 1, options.MaxUploadBytes);
            Assert.True(result.LimitedByCap);
            Assert.Null(result.PacketLossPercent);
            Assert.Contains(server.Requests, request => request.Path == "/garbage.php" && request.QueryInt("ckSize") >= 1);
            Assert.Contains(server.Requests, request => request.Path == "/empty.php" && request.Method == "POST" &&
                                                       request.BodyBytes > 0);
        }
    }

    [Fact]
    public async Task Speed_test_cancellation_returns_partial_result_without_inventing_upload()
    {
        using var server = CreateCloudflareServer();
        using var cts = new CancellationTokenSource();
        var engine = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(),
            new CloudflareEndpoints(server.BaseUri), SmallOptions());
        var progress = new InlineProgress<SpeedTestProgress>(update =>
        {
            if (update.Phase == SpeedTestPhase.Download) cts.Cancel();
        });

        var result = await engine.RunAsync(progress, cts.Token).WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(SpeedTestStatus.Cancelled, result.Status);
        Assert.Equal("UserCancelled", result.Reason);
        Assert.True(result.IsPartial);
        Assert.NotNull(result.IdleLatencyMs);
        Assert.NotNull(result.DownloadMbps);
        Assert.Null(result.UploadMbps);
    }

    [Fact]
    public async Task Speed_test_enforces_phase_duration_limit()
    {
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
            if (request.Path == "/__up") return LoopbackResponse.Ok("application/octet-stream", []);
            return LoopbackResponse.Text(404, "missing");
        });
        var options = new SpeedTestRunOptions
        {
            MaxDownloadBytes = 1024 * 1024,
            MaxUploadBytes = 0,
            PhaseDuration = TimeSpan.FromMilliseconds(5),
            LatencyProbeCount = 1,
            LoadedLatencyThrottleMs = 1,
            MinSampleDurationMs = 0,
            RequestTimeoutMs = 3000,
            MaxDownloadRequestBytes = 64 * 1024,
            MaxUploadRequestBytes = 64 * 1024,
            MaxTotalDurationSeconds = 20,
        };
        var engine = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(),
            new CloudflareEndpoints(server.BaseUri), options);

        var result = await engine.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(SpeedTestStatus.Completed, result.Status);
        Assert.False(result.LimitedByCap);
        Assert.Equal(64 * 1024, result.DownloadedBytes);
        Assert.Equal(0, result.UploadedBytes);
        Assert.Null(result.UploadMbps);
        Assert.NotNull(result.DownloadMbps);
        Assert.Equal(1, server.Requests.Count(request => request.Path == "/__down" && request.QueryInt("bytes") > 0));
    }

    [Fact]
    public async Task Speed_test_rejects_invalid_http_responses_and_tls_failures()
    {
        using (var server = new LoopbackHttpServer(request =>
                   request.Path == "/meta"
                       ? LoopbackResponse.Text(500, "upstream error")
                       : LoopbackResponse.Ok()))
        {
            var engine = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(),
                new CloudflareEndpoints(server.BaseUri), SmallOptions());
            var result = await engine.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(SpeedTestStatus.Failed, result.Status);
            Assert.Equal("HttpStatus", result.Reason);
            Assert.Null(result.DownloadMbps);
            Assert.Null(result.UploadMbps);
        }

        using (var server = new LoopbackHttpServer(request =>
                   request.Path == "/meta"
                       ? new LoopbackResponse(200, "application/json", System.Text.Encoding.UTF8.GetBytes("{bad"))
                       : LoopbackResponse.Ok()))
        {
            var engine = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(),
                new CloudflareEndpoints(server.BaseUri), SmallOptions());
            var result = await engine.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(SpeedTestStatus.Failed, result.Status);
            Assert.Equal("InvalidResponse", result.Reason);
        }

        using (var server = new LoopbackHttpServer(request =>
               {
                   if (request.Path == "/meta") return LoopbackResponse.Json("{\"colo\":\"GRU\"}");
                   if (request.Path == "/__down")
                   {
                       var bytes = request.QueryInt("bytes");
                       return bytes <= 0
                           ? LoopbackResponse.Ok("application/octet-stream", [])
                           : LoopbackResponse.Text(200, "<html>not a speed test</html>", "text/html");
                   }
                   return LoopbackResponse.Ok();
               }))
        {
            var engine = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(),
                new CloudflareEndpoints(server.BaseUri), SmallOptions());
            var result = await engine.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(SpeedTestStatus.Failed, result.Status);
            Assert.Equal("InvalidResponse", result.Reason);
            Assert.Null(result.DownloadMbps);
        }

        var tlsEngine = new CloudflareSpeedTestEngine(
            SpeedTestHttp.CreateClient(ThrowingHttpMessageHandler.TlsFailure()),
            new CloudflareEndpoints(new Uri("https://speed.cloudflare.com/")), SmallOptions());
        var tlsResult = await tlsEngine.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SpeedTestStatus.Failed, tlsResult.Status);
        Assert.Equal("TlsFailure", tlsResult.Reason);
        Assert.Null(tlsResult.DownloadMbps);
        Assert.Null(tlsResult.IdleLatencyMs);
        Assert.Null(tlsResult.PacketLossPercent);

        var unauthorized = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(),
            new CloudflareEndpoints(new Uri("http://example.com/")), SmallOptions());
        var unauthorizedResult = await unauthorized.RunAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SpeedTestStatus.Failed, unauthorizedResult.Status);
        Assert.Equal("EndpointNotAuthorized", unauthorizedResult.Reason);
    }

    [Fact]
    public async Task Speed_test_service_enforces_mutual_exclusion_gate()
    {
        using var server = CreateCloudflareServer();
        var gate = new NetworkOperationGate();
        var cloudflare = new CloudflareSpeedTestEngine(SpeedTestHttp.CreateClient(),
            new CloudflareEndpoints(server.BaseUri), SmallOptions());
        var libre = new LibreSpeedEngine(SpeedTestHttp.CreateClient(),
            new LibreSpeedEndpoints(new Uri(server.BaseUri, "servers.php")), SmallOptions());
        var service = new NetworkSpeedTestService(gate, cloudflare, libre);
        using (var lease = gate.TryAcquire("benchmark"))
        {
            Assert.NotNull(lease);
            var busy = await service.RunAsync(SpeedTestProvider.Cloudflare, null);
            Assert.Equal(SpeedTestStatus.Busy, busy.Status);
            Assert.Equal("NetworkOperationBusy", busy.Reason);
            Assert.Empty(server.Requests);
        }
        var libreAfterRelease = await service.RunAsync(SpeedTestProvider.LibreSpeed, null,
            new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token);
        Assert.NotEqual(SpeedTestStatus.Busy, libreAfterRelease.Status);
    }

    private sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
