using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Diagnostics;

namespace WinCoreManager.Tests.Network.Diagnostics;

internal sealed class FakeDiagnosticClock : IDiagnosticClock
{
    public DateTimeOffset UtcNow { get; private set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    public int Delays { get; private set; }

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (delay > TimeSpan.Zero) UtcNow += delay;
        Delays++;
        return Task.CompletedTask;
    }

    public void Advance(TimeSpan amount) => UtcNow += amount;
}

internal sealed class FakeAdapterDetailProvider : INetworkAdapterDetailProvider
{
    public Func<AdapterInfo, AdapterDetailInfo> Handler { get; set; } = adapter =>
        new AdapterDetailInfo { Adapter = adapter };
    public int Calls { get; private set; }

    public Task<AdapterDetailInfo> ReadAsync(AdapterInfo adapter, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls++;
        return Task.FromResult(Handler(adapter));
    }
}

internal sealed class FakeExternalHttpsProbe : IExternalHttpsProbe
{
    public Func<Uri, CancellationToken, Task<ExternalHttpsProbeResult>> Handler { get; set; } =
        (_, _) => Task.FromResult(new ExternalHttpsProbeResult(false, 5, "NetworkError"));
    public int Calls { get; private set; }

    public Task<ExternalHttpsProbeResult> ProbeAsync(Uri uri, CancellationToken cancellationToken)
    {
        Calls++;
        return Handler(uri, cancellationToken);
    }
}

internal sealed class FakeDnsResolutionProbe : IDnsResolutionProbe
{
    public Func<string, CancellationToken, Task<DnsResolutionProbeResult>> Handler { get; set; } =
        (_, _) => Task.FromResult(new DnsResolutionProbeResult(false, [], 3, "ResolutionFailed"));
    public int Calls { get; private set; }

    public Task<DnsResolutionProbeResult> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        Calls++;
        return Handler(host, cancellationToken);
    }
}

internal sealed class FakeTracerouteProbe : ITracerouteProbe
{
    public Func<IPAddress, int, int, CancellationToken, Task<TracerouteProbeReply>> Handler { get; set; } =
        (_, _, _, _) => Task.FromResult(new TracerouteProbeReply(TracerouteHopStatus.Timeout, null, null));
    public int Calls { get; private set; }

    public Task<TracerouteProbeReply> ProbeAsync(IPAddress destination, int ttl, int timeoutMs,
        CancellationToken cancellationToken)
    {
        Calls++;
        return Handler(destination, ttl, timeoutMs, cancellationToken);
    }
}

internal sealed class FakeTracerouteResolver : ITracerouteTargetResolver
{
    public IPAddress? Result { get; set; } = IPAddress.Parse("203.0.113.10");
    public int Calls { get; private set; }

    public Task<IPAddress?> ResolveAsync(string target, CancellationToken cancellationToken)
    {
        Calls++;
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Result);
    }
}

internal sealed class ThrowingHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        handler(request, cancellationToken);

    public static ThrowingHttpMessageHandler TlsFailure() =>
        new((_, _) => throw new HttpRequestException("TLS failed", new AuthenticationException("Certificate rejected")));
}

internal sealed record LoopbackRequest(
    string Method,
    string Path,
    string Query,
    IReadOnlyDictionary<string, string> Headers,
    long ContentLength,
    long BodyBytes)
{
    public int QueryInt(string name, int fallback = 0)
    {
        foreach (var part in Query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split('=', 2);
            if (string.Equals(Uri.UnescapeDataString(pieces[0]), name, StringComparison.OrdinalIgnoreCase) &&
                pieces.Length == 2 && int.TryParse(pieces[1], out var value))
                return value;
        }
        return fallback;
    }
}

internal sealed record LoopbackResponse(
    int Status,
    string ContentType,
    byte[] Body,
    int ChunkSize = 0,
    int DelayPerChunkMs = 0)
{
    public static LoopbackResponse Ok(string contentType = "application/octet-stream", byte[]? body = null) =>
        new(200, contentType, body ?? []);

    public static LoopbackResponse Json(string json) =>
        new(200, "application/json", Encoding.UTF8.GetBytes(json));

    public static LoopbackResponse Text(int status, string text, string contentType = "text/plain") =>
        new(status, contentType, Encoding.UTF8.GetBytes(text));
}

internal sealed class LoopbackHttpServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<LoopbackRequest, Task<LoopbackResponse>> _handler;
    private readonly Task _acceptLoop;

    public LoopbackHttpServer(Func<LoopbackRequest, LoopbackResponse> handler)
        : this(request => Task.FromResult(handler(request)))
    {
    }

    public LoopbackHttpServer(Func<LoopbackRequest, Task<LoopbackResponse>> handler)
    {
        _handler = handler;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        BaseUri = new Uri($"http://127.0.0.1:{Port}/");
        _acceptLoop = AcceptLoopAsync();
    }

    public int Port { get; }
    public Uri BaseUri { get; }
    public ConcurrentQueue<LoopbackRequest> Requests { get; } = new();

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var headerBytes = new List<byte>();
                var buffer = new byte[4096];
                var headerEnd = -1;
                while (headerEnd < 0)
                {
                    var read = await stream.ReadAsync(buffer, _cts.Token).ConfigureAwait(false);
                    if (read <= 0) return;
                    for (var index = 0; index < read; index++)
                        headerBytes.Add(buffer[index]);
                    headerEnd = FindHeaderEnd(headerBytes);
                    if (headerBytes.Count > 64 * 1024) return;
                }
                var headerText = Encoding.ASCII.GetString(headerBytes.GetRange(0, headerEnd).ToArray());
                var lines = headerText.Split("\r\n");
                var requestLine = lines[0].Split(' ');
                if (requestLine.Length < 2) return;
                var method = requestLine[0];
                var target = requestLine[1];
                var queryIndex = target.IndexOf('?');
                var path = queryIndex >= 0 ? target[..queryIndex] : target;
                var query = queryIndex >= 0 ? target[(queryIndex + 1)..] : string.Empty;
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in lines.Skip(1))
                {
                    var separator = line.IndexOf(':');
                    if (separator <= 0) continue;
                    headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
                }
                var contentLength = headers.TryGetValue("Content-Length", out var lengthText) &&
                                    long.TryParse(lengthText, out var parsedLength) ? parsedLength : 0;
                var leftover = Math.Max(0, headerBytes.Count - (headerEnd + 4));
                long bodyRead = Math.Min(contentLength, leftover);
                var remaining = contentLength - bodyRead;
                while (remaining > 0)
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)),
                        _cts.Token).ConfigureAwait(false);
                    if (read <= 0) break;
                    remaining -= read;
                    bodyRead += read;
                }
                var request = new LoopbackRequest(method, path, query, headers, contentLength, bodyRead);
                Requests.Enqueue(request);
                var response = await _handler(request).ConfigureAwait(false);
                var responseHeader = $"HTTP/1.1 {response.Status} {Reason(response.Status)}\r\n" +
                                     $"Content-Type: {response.ContentType}\r\n" +
                                     $"Content-Length: {response.Body.Length}\r\n" +
                                     "Connection: close\r\n\r\n";
                var responseHeaderBytes = Encoding.ASCII.GetBytes(responseHeader);
                await stream.WriteAsync(responseHeaderBytes, _cts.Token).ConfigureAwait(false);
                var chunk = response.ChunkSize > 0 ? response.ChunkSize : response.Body.Length;
                var offset = 0;
                while (offset < response.Body.Length)
                {
                    var count = Math.Min(chunk <= 0 ? response.Body.Length : chunk, response.Body.Length - offset);
                    await stream.WriteAsync(response.Body.AsMemory(offset, count), _cts.Token).ConfigureAwait(false);
                    offset += count;
                    if (response.DelayPerChunkMs > 0 && offset < response.Body.Length)
                        await Task.Delay(response.DelayPerChunkMs, _cts.Token).ConfigureAwait(false);
                }
                await stream.FlushAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (SocketException)
            {
            }
        }
    }

    private static int FindHeaderEnd(List<byte> bytes)
    {
        for (var index = 3; index < bytes.Count; index++)
        {
            if (bytes[index - 3] == '\r' && bytes[index - 2] == '\n' &&
                bytes[index - 1] == '\r' && bytes[index] == '\n')
                return index - 3;
        }
        return -1;
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK",
        404 => "Not Found",
        500 => "Internal Server Error",
        _ => "Status",
    };

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        try { _acceptLoop.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { }
        _cts.Dispose();
    }
}
