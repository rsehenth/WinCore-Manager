// LibreSpeed server-list and measurement protocol adapted from librespeed/speedtest-cli and librespeed/speedtest
// (LGPL-3.0, commits 8ff85efeb8e290101ac9e6959ad09ba03e15b8fe and 172e15bf45c3fd00b20825c1f084c44701fd7aa0).
// Original C# implementation; see distribution/Licencas/NOTICE-LibreSpeed.md.
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Diagnostics.SpeedTest;

internal sealed class LibreSpeedEndpoints
{
    public static readonly LibreSpeedEndpoints Default =
        new(new Uri("https://librespeed.org/backend-servers/servers.php"));

    public LibreSpeedEndpoints(Uri serverListUri)
    {
        ArgumentNullException.ThrowIfNull(serverListUri);
        ServerListUri = serverListUri;
    }

    public Uri ServerListUri { get; }
    public int MaxCandidateServers { get; init; } = 6;
}

internal sealed class LibreSpeedEngine
{
    private readonly HttpClient _client;
    private readonly LibreSpeedEndpoints _endpoints;
    private readonly SpeedTestRunOptions _options;

    internal LibreSpeedEngine(HttpClient? client = null, LibreSpeedEndpoints? endpoints = null,
        SpeedTestRunOptions? options = null)
    {
        _client = client ?? SpeedTestHttp.CreateClient();
        _endpoints = endpoints ?? LibreSpeedEndpoints.Default;
        _options = options ?? new SpeedTestRunOptions();
    }

    public async Task<SpeedTestResult> RunAsync(IProgress<SpeedTestProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var startedAt = DateTimeOffset.Now;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            progress?.Report(new SpeedTestProgress(SpeedTestProvider.LibreSpeed, SpeedTestPhase.Preparing, 0.01,
                null, null, null, null));
            var candidates = await LoadServersAsync(cancellationToken).ConfigureAwait(false);
            if (candidates.Count == 0)
                throw new SpeedTestException(SpeedTestErrorKind.NoServerAvailable);
            var selected = await SelectServerAsync(candidates, cancellationToken).ConfigureAwait(false);
            if (selected is null)
                throw new SpeedTestException(SpeedTestErrorKind.NoServerAvailable);

            var entry = selected.Value.Entry;
            var serverName = string.IsNullOrWhiteSpace(entry.SponsorName)
                ? entry.Name
                : $"{entry.Name} · {entry.SponsorName}";
            var target = new SpeedTestTarget(
                SpeedTestProvider.LibreSpeed,
                serverName,
                entry.BaseUri.ToString(),
                entry.PingUri,
                size => WithQuery(entry.DownloadUri, $"ckSize={Math.Max(1, (int)(size / (1024 * 1024)))}"),
                _ => entry.UploadUri,
                RequireEmptyLatencyBody: true,
                DownloadAlignmentBytes: 1024 * 1024);
            return await SpeedTestRunner.MeasureAsync(target, _client, _options, progress, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return SpeedTestRunner.EarlyResult(SpeedTestProvider.LibreSpeed, SpeedTestStatus.Cancelled,
                "UserCancelled", startedAt, stopwatch.Elapsed, _options);
        }
        catch (SpeedTestException error)
        {
            stopwatch.Stop();
            return SpeedTestRunner.EarlyResult(SpeedTestProvider.LibreSpeed, SpeedTestStatus.Failed,
                Reason(error.Kind), startedAt, stopwatch.Elapsed, _options);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.speedtest.librespeed", ex, "LibreSpeed speed test failed");
            stopwatch.Stop();
            return SpeedTestRunner.EarlyResult(SpeedTestProvider.LibreSpeed, SpeedTestStatus.Failed,
                "UnexpectedError", startedAt, stopwatch.Elapsed, _options);
        }
    }

    private async Task<IReadOnlyList<LibreServer>> LoadServersAsync(CancellationToken cancellationToken)
    {
        SpeedTestHttp.ValidateEndpoint(_endpoints.ServerListUri);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _endpoints.ServerListUri);
            request.Headers.UserAgent.ParseAdd("WinCoreManager-Diagnostics");
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            SpeedTestHttp.ValidateSuccess(response);
            var bytes = await SpeedTestHttp.ReadLimitedAsync(response, SpeedTestLimits.MaxServerListBytes, timeout.Token)
                .ConfigureAwait(false);
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new SpeedTestException(SpeedTestErrorKind.InvalidResponse, "ServerListShape");
            var result = new List<LibreServer>();
            foreach (var item in document.RootElement.EnumerateArray().Take(64))
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var name = ReadString(item, "name", 160);
                var server = ReadString(item, "server", 1024);
                var dl = ReadString(item, "dlURL", 256);
                var ul = ReadString(item, "ulURL", 256);
                var ping = ReadString(item, "pingURL", 256);
                var sponsor = ReadString(item, "sponsorName", 160);
                if (name is null || server is null || dl is null || ul is null || ping is null) continue;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dl) ||
                    string.IsNullOrWhiteSpace(ul) || string.IsNullOrWhiteSpace(ping)) continue;
                if (!TryBuildServer(server, dl, ul, ping, out var built)) continue;
                result.Add(new LibreServer(name, sponsor, built.BaseUri, built.Download, built.Upload, built.Ping));
            }
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SpeedTestException(SpeedTestErrorKind.Timeout);
        }
        catch (JsonException)
        {
            throw new SpeedTestException(SpeedTestErrorKind.InvalidResponse, "ServerListJson");
        }
        catch (HttpRequestException error)
        {
            throw SpeedTestHttp.Classify(error);
        }
    }

    private async Task<(LibreServer Entry, double LatencyMs)?> SelectServerAsync(IReadOnlyList<LibreServer> candidates,
        CancellationToken cancellationToken)
    {
        var probeList = candidates.Take(Math.Max(1, _endpoints.MaxCandidateServers)).ToArray();
        using var semaphore = new SemaphoreSlim(3, 3);
        var tasks = probeList.Select(async server =>
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                using var request = new HttpRequestMessage(HttpMethod.Get, server.PingUri);
                request.Headers.UserAgent.ParseAdd("WinCoreManager-Diagnostics");
                var watch = Stopwatch.StartNew();
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                SpeedTestHttp.ValidateSuccess(response);
                var body = await SpeedTestHttp.ReadLimitedAsync(response, SpeedTestLimits.MaxSmallResponseBytes, timeout.Token)
                    .ConfigureAwait(false);
                if (body.Length > 0) throw new SpeedTestException(SpeedTestErrorKind.InvalidResponse);
                watch.Stop();
                return (Server: server, Latency: watch.Elapsed.TotalMilliseconds);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is OperationCanceledException or SpeedTestException or HttpRequestException)
            {
                return (Server: server, Latency: double.NaN);
            }
            finally
            {
                semaphore.Release();
            }
        }).ToArray();

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        var best = results.Where(result => double.IsFinite(result.Latency))
            .OrderBy(result => result.Latency)
            .FirstOrDefault();
        return best.Server is null ? null : (best.Server, best.Latency);
    }

    private static bool TryBuildServer(string serverText, string dl, string ul, string ping,
        out (Uri BaseUri, Uri Download, Uri Upload, Uri Ping) built)
    {
        built = default;
        var raw = serverText.Trim();
        if (raw.StartsWith("//", StringComparison.Ordinal)) raw = "https:" + raw;
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var baseUri) || string.IsNullOrWhiteSpace(baseUri.Host) ||
            !string.IsNullOrEmpty(baseUri.UserInfo))
            return false;
        if (baseUri.Scheme != Uri.UriSchemeHttps && !(baseUri.Scheme == Uri.UriSchemeHttp && baseUri.IsLoopback))
            return false;
        var normalizedText = baseUri.AbsoluteUri.EndsWith('/') ? baseUri.AbsoluteUri : baseUri.AbsoluteUri + "/";
        baseUri = new Uri(normalizedText);
        if (!TryCombine(baseUri, dl, out var download) || !TryCombine(baseUri, ul, out var upload) ||
            !TryCombine(baseUri, ping, out var pingUri))
            return false;
        built = (baseUri, download, upload, pingUri);
        return true;
    }

    private static bool TryCombine(Uri baseUri, string relative, out Uri result)
    {
        result = null!;
        var path = relative.Trim();
        if (path.Length is 0 or > 256 || path.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)) ||
            path.Contains("://", StringComparison.Ordinal))
            return false;
        if (path.TrimStart('/').Split('/').Any(segment => segment == "..")) return false;
        if (!Uri.TryCreate(baseUri, path.TrimStart('/'), out var combined)) return false;
        if (combined.Scheme != baseUri.Scheme ||
            !string.Equals(combined.Authority, baseUri.Authority, StringComparison.OrdinalIgnoreCase))
            return false;
        try { SpeedTestHttp.ValidateEndpoint(combined); }
        catch (SpeedTestException) { return false; }
        result = combined;
        return true;
    }

    private static Uri WithQuery(Uri uri, string query)
    {
        var builder = new UriBuilder(uri);
        builder.Query = string.IsNullOrEmpty(builder.Query)
            ? query
            : builder.Query.TrimStart('?') + "&" + query;
        return builder.Uri;
    }

    private static string? ReadString(JsonElement element, string name, int maxLength) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? TextSanitizer.Clean(value.GetString(), maxLength)
            : null;

    private static string Reason(SpeedTestErrorKind kind) => kind switch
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

    private sealed record LibreServer(string Name, string? SponsorName, Uri BaseUri, Uri DownloadUri,
        Uri UploadUri, Uri PingUri);
}
