using System.IO;
using System.Net;
using System.Net.Http;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Diagnostics;

internal static class DiagnosticOperations
{
    public const string Connectivity = "network.diagnostic.connectivity";
    public const string Monitor = "network.diagnostic.monitor";
    public const string Traceroute = "network.diagnostic.traceroute";
    public const string SpeedTest = "network.speedtest";
}

internal interface IDiagnosticClock
{
    DateTimeOffset UtcNow { get; }
    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken);
}

internal sealed class SystemDiagnosticClock : IDiagnosticClock
{
    public static readonly SystemDiagnosticClock Instance = new();

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        delay <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(delay, cancellationToken);
}

internal static class LatencyMetrics
{
    public static LatencySummary Summarize(IReadOnlyList<LatencySample> samples)
    {
        if (samples.Count == 0) return LatencySummary.Empty;
        var values = samples
            .Where(sample => sample.Succeeded)
            .Select(sample => sample.RttMs!.Value)
            .ToArray();
        var sent = samples.Count;
        var received = values.Length;
        double? loss = sent == 0 ? null : (double)(sent - received) * 100.0 / sent;
        if (received == 0)
            return new LatencySummary(sent, 0, loss, null, null, null, null, null);

        var ordered = values.OrderBy(value => value).ToArray();
        var median = ordered.Length % 2 == 1
            ? ordered[ordered.Length / 2]
            : (ordered[ordered.Length / 2 - 1] + ordered[ordered.Length / 2]) / 2.0;
        double? jitter = null;
        if (values.Length >= 2)
        {
            var sum = 0.0;
            for (var index = 1; index < values.Length; index++)
                sum += Math.Abs(values[index] - values[index - 1]);
            jitter = sum / (values.Length - 1);
        }
        return new LatencySummary(
            sent,
            received,
            loss,
            ordered[0],
            values.Average(),
            median,
            ordered[^1],
            jitter);
    }

    public static IReadOnlyList<Interruption> FindInterruptions(IReadOnlyList<(DateTimeOffset At, bool Succeeded)> ticks,
        int threshold)
    {
        if (ticks.Count == 0) return [];
        var limit = Math.Max(1, threshold);
        var result = new List<Interruption>();
        var runStart = -1;
        for (var index = 0; index <= ticks.Count; index++)
        {
            var failed = index < ticks.Count && !ticks[index].Succeeded;
            if (failed)
            {
                if (runStart < 0) runStart = index;
                continue;
            }
            if (runStart >= 0)
            {
                var count = index - runStart;
                if (count >= limit)
                {
                    result.Add(new Interruption(runStart, count, ticks[runStart].At, ticks[index - 1].At));
                }
                runStart = -1;
            }
        }
        return result;
    }
}

internal interface IExternalHttpsProbe
{
    Task<ExternalHttpsProbeResult> ProbeAsync(Uri uri, CancellationToken cancellationToken);
}

internal sealed record ExternalHttpsProbeResult(bool Succeeded, double? ElapsedMs, string? Reason);

internal interface IDnsResolutionProbe
{
    Task<DnsResolutionProbeResult> ResolveAsync(string host, CancellationToken cancellationToken);
}

internal sealed record DnsResolutionProbeResult(bool Succeeded, IReadOnlyList<IPAddress> Addresses, double? ElapsedMs, string? Reason);

internal sealed class SystemExternalHttpsProbe : IExternalHttpsProbe
{
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(4),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<ExternalHttpsProbeResult> ProbeAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (uri is not { IsAbsoluteUri: true } || uri.Scheme != Uri.UriSchemeHttps) return new(false, null, "InvalidEndpoint");
        var started = DateTimeOffset.UtcNow;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new(false, null, $"Http{(int)response.StatusCode}");
            if (response.Content.Headers.ContentLength is > 4096) return new(false, null, "ResponseTooLarge");
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var buffer = new byte[1024];
            var total = 0;
            while (true)
            {
                var read = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (read == 0) break;
                total += read;
                if (total > 4096) return new(false, null, "ResponseTooLarge");
            }
            var elapsed = (DateTimeOffset.UtcNow - started).TotalMilliseconds;
            return new(true, elapsed, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(false, null, "Timeout");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or System.Net.Sockets.SocketException)
        {
            return new(false, null, ex.InnerException is System.Security.Authentication.AuthenticationException
                ? "TlsFailure"
                : "NetworkError");
        }
    }
}

internal sealed class SystemDnsResolutionProbe : IDnsResolutionProbe
{
    public async Task<DnsResolutionProbeResult> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var addresses = await System.Net.Dns.GetHostAddressesAsync(host, timeout.Token).ConfigureAwait(false);
            var valid = addresses.Where(address => !IPAddress.IsLoopback(address)).ToArray();
            var elapsed = (DateTimeOffset.UtcNow - started).TotalMilliseconds;
            return valid.Length > 0
                ? new(true, valid, elapsed, null)
                : new(false, [], elapsed, "NoAddresses");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(false, [], null, "Timeout");
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException)
        {
            return new(false, [], null, "ResolutionFailed");
        }
    }
}
