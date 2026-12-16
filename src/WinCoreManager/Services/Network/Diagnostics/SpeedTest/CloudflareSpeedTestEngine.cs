// Cloudflare speed-test protocol adapted from cloudflare/speedtest (MIT, commit 564a2c113a0e2c014dc6377c13375524c252c3ee).
// Original C# implementation; see distribution/Licencas/NOTICE-CloudflareSpeedtest.md.
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Diagnostics.SpeedTest;

internal sealed class CloudflareEndpoints
{
    public static readonly CloudflareEndpoints Default = new(new Uri("https://speed.cloudflare.com/"));

    public CloudflareEndpoints(Uri baseUri)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        var text = baseUri.AbsoluteUri;
        if (!text.EndsWith('/')) text += "/";
        BaseUri = new Uri(text);
    }

    public Uri BaseUri { get; }
    public Uri MetaUri => new(BaseUri, "meta");
    public Uri LatencyUri => new(BaseUri, "__down?bytes=0");
    public Uri DownloadUri(long bytes) => new(BaseUri, $"__down?bytes={bytes}");
    public Uri UploadUri(long bytes) => new(BaseUri, $"__up?bytes={bytes}");
}

internal sealed class CloudflareSpeedTestEngine
{
    private readonly HttpClient _client;
    private readonly CloudflareEndpoints _endpoints;
    private readonly SpeedTestRunOptions _options;

    internal CloudflareSpeedTestEngine(HttpClient? client = null, CloudflareEndpoints? endpoints = null,
        SpeedTestRunOptions? options = null)
    {
        _client = client ?? SpeedTestHttp.CreateClient();
        _endpoints = endpoints ?? CloudflareEndpoints.Default;
        _options = options ?? new SpeedTestRunOptions();
    }

    public async Task<SpeedTestResult> RunAsync(IProgress<SpeedTestProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var startedAt = DateTimeOffset.Now;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            progress?.Report(new SpeedTestProgress(SpeedTestProvider.Cloudflare, SpeedTestPhase.Preparing, 0.01,
                null, null, null, null));
            SpeedTestHttp.ValidateEndpoint(_endpoints.MetaUri);
            var metaUri = _endpoints.MetaUri;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            string? serverName = null;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, metaUri);
                request.Headers.UserAgent.ParseAdd("WinCoreManager-Diagnostics");
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                SpeedTestHttp.ValidateSuccess(response);
                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (mediaType is not null && !mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
                    throw new SpeedTestException(SpeedTestErrorKind.InvalidResponse, "MetaNotJson");
                var bytes = await SpeedTestHttp.ReadLimitedAsync(response, SpeedTestLimits.MaxMetaBytes, timeout.Token)
                    .ConfigureAwait(false);
                using var document = JsonDocument.Parse(bytes);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new SpeedTestException(SpeedTestErrorKind.InvalidResponse, "MetaShape");
                var colo = ReadString(document.RootElement, "colo");
                var city = ReadString(document.RootElement, "city");
                var parts = new[] { colo, city }.Where(part => !string.IsNullOrWhiteSpace(part)).ToArray();
                serverName = parts.Length > 0 ? $"Cloudflare ({string.Join(" · ", parts)})" : "Cloudflare";
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new SpeedTestException(SpeedTestErrorKind.Timeout);
            }
            catch (JsonException)
            {
                throw new SpeedTestException(SpeedTestErrorKind.InvalidResponse, "MetaJson");
            }
            catch (HttpRequestException error)
            {
                throw SpeedTestHttp.Classify(error);
            }

            var target = new SpeedTestTarget(
                SpeedTestProvider.Cloudflare,
                serverName,
                _endpoints.BaseUri.Host,
                _endpoints.LatencyUri,
                _endpoints.DownloadUri,
                _endpoints.UploadUri,
                RequireEmptyLatencyBody: false);
            return await SpeedTestRunner.MeasureAsync(target, _client, _options, progress, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return SpeedTestRunner.EarlyResult(SpeedTestProvider.Cloudflare, SpeedTestStatus.Cancelled,
                "UserCancelled", startedAt, stopwatch.Elapsed, _options);
        }
        catch (SpeedTestException error)
        {
            stopwatch.Stop();
            return SpeedTestRunner.EarlyResult(SpeedTestProvider.Cloudflare, SpeedTestStatus.Failed,
                Reason(error.Kind), startedAt, stopwatch.Elapsed, _options);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.speedtest.cloudflare", ex, "Cloudflare speed test failed");
            stopwatch.Stop();
            return SpeedTestRunner.EarlyResult(SpeedTestProvider.Cloudflare, SpeedTestStatus.Failed,
                "UnexpectedError", startedAt, stopwatch.Elapsed, _options);
        }
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? TextSanitizer.Clean(value.GetString(), 120)
            : null;

    private static string Reason(SpeedTestErrorKind kind) => kind switch
    {
        SpeedTestErrorKind.TlsFailure => "TlsFailure",
        SpeedTestErrorKind.HttpStatus => "HttpStatus",
        SpeedTestErrorKind.InvalidResponse => "InvalidResponse",
        SpeedTestErrorKind.SizeLimit => "SizeLimit",
        SpeedTestErrorKind.Timeout => "Timeout",
        SpeedTestErrorKind.EndpointNotAuthorized => "EndpointNotAuthorized",
        _ => "NetworkError",
    };
}
