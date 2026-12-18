// Adapted from DNS Hop v2.4.10 DnsBenchmarkService QueryDohAsync,
// EstablishDotConnectionAsync and QueryDotOnStreamAsync (center2055 and contributors).
// GPL-3.0. See distribution/licenses/NOTICE-DNSHop.md.
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

internal sealed class DnsEncryptedTransport(IPEndPoint endpoint, DnsCandidate candidate,
    Func<X509ChainPolicy>? testTrust) : DnsTransport(endpoint, candidate.Protocol)
{
    private static readonly HttpRequestOptionsKey<DnsExchangeContext> ExchangeKey = new("DnsExchange");
    private const string MediaType = "application/dns-message";
    private HttpClient? _http;
    private SslStream? _tls;

    protected override async Task<byte[]> ExchangeAsync(byte[] request, DnsExchangeContext context)
    {
        if (Protocol == DnsProtocol.Doh)
            return await QueryDohAsync(request, context).ConfigureAwait(false);

        _tls ??= await EstablishTlsAsync(candidate.DotHost!, false, context, context.Token).ConfigureAwait(false);
        return await ExchangeFramedAsync(_tls, request, context).ConfigureAwait(false);
    }

    private async Task<byte[]> QueryDohAsync(byte[] payload, DnsExchangeContext context)
    {
        _http ??= CreateHttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, candidate.DohUri)
        {
            Content = new SingleSendContent(payload, context),
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        request.Options.Set(ExchangeKey, context);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(MediaType);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(MediaType));

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.Token)
            .ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException("DNS over HTTPS returned an unexpected status.", null, response.StatusCode);
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, MediaType, StringComparison.OrdinalIgnoreCase) ||
            response.Content.Headers.ContentEncoding.Count != 0)
            throw new HttpRequestException(HttpRequestError.InvalidResponse, "Unexpected DNS over HTTPS content.");
        if (response.Content.Headers.ContentLength is < DnsWireCodec.HeaderSize or > DnsWireCodec.MaxMessageSize)
            throw new DnsPacketException();

        using var stream = await response.Content.ReadAsStreamAsync(context.Token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var block = new byte[4096];
        while (true)
        {
            var length = await stream.ReadAsync(block, context.Token).ConfigureAwait(false);
            if (length == 0)
                break;
            if (buffer.Length + length > DnsWireCodec.MaxMessageSize)
                throw new DnsPacketException();
            buffer.Write(block, 0, length);
        }
        return buffer.ToArray();
    }

    private HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            MaxConnectionsPerServer = 1,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            MaxResponseHeadersLength = 16,
            MaxResponseDrainSize = 0,
            ConnectCallback = async (connection, token) =>
            {
                if (!connection.InitialRequestMessage.Options.TryGetValue(ExchangeKey, out var context))
                    throw new InvalidOperationException("Missing DNS exchange context.");
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, context.Token);
                return await EstablishTlsAsync(connection.DnsEndPoint.Host, true, context, linked.Token)
                    .ConfigureAwait(false);
            },
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private async Task<SslStream> EstablishTlsAsync(string targetHost, bool http, DnsExchangeContext context,
        CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        var network = await ConnectAsync(cancellationToken).ConfigureAwait(false);
        var connected = Stopwatch.GetTimestamp();
        var tls = new SslStream(network);
        try
        {
            var options = new SslClientAuthenticationOptions
            {
                TargetHost = targetHost,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.Online,
                CertificateChainPolicy = testTrust?.Invoke(),
                ApplicationProtocols = http ? [SslApplicationProtocol.Http2, SslApplicationProtocol.Http11] : null,
            };
            await tls.AuthenticateAsClientAsync(options, cancellationToken).ConfigureAwait(false);
            context.Connection = new(Stopwatch.GetElapsedTime(start, connected).TotalMilliseconds,
                Stopwatch.GetElapsedTime(connected).TotalMilliseconds);
            return tls;
        }
        catch
        {
            await tls.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    protected override void Reset()
    {
        _http?.Dispose();
        _http = null;
        _tls?.Dispose();
        _tls = null;
    }

    private sealed class SingleSendContent(byte[] payload, DnsExchangeContext context) : HttpContent
    {
        private int _sent;

        protected override bool TryComputeLength(out long length)
        {
            length = payload.Length;
            return true;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? transportContext) =>
            SerializeToStreamAsync(stream, transportContext, context.Token);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? transportContext,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            context.Token.ThrowIfCancellationRequested();
            if (Interlocked.Exchange(ref _sent, 1) != 0)
                throw new IOException("A DNS benchmark query cannot be sent twice.");
            context.Dispatched = true;
            return stream.WriteAsync(payload, cancellationToken).AsTask();
        }
    }
}
