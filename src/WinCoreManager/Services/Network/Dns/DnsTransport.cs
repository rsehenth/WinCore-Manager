using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

internal interface IDnsTransportFactory
{
    IDnsTransport Open(DnsCandidate candidate);
}

internal interface IDnsTransport : IDisposable
{
    Task<DnsExchange> QueryAsync(DnsProbe probe, TimeSpan timeout, CancellationToken cancellationToken);
}

internal sealed record DnsExchange(DnsReply? Reply, DnsAttemptStatus? Error, bool Dispatched,
    bool Interrupted, double ElapsedMs, DnsConnection? Connection);

internal sealed record DnsConnection(double ConnectMs, double? HandshakeMs);

internal sealed class DnsExchangeContext(CancellationToken token)
{
    public CancellationToken Token { get; } = token;
    public bool Dispatched { get; set; }
    public DnsConnection? Connection { get; set; }
}

internal sealed class DnsTransportFactory : IDnsTransportFactory
{
    private readonly Func<X509ChainPolicy>? _testTrust;

    public DnsTransportFactory() { }

    // Internal test seam. Hostname validation remains enabled with custom roots.
    internal DnsTransportFactory(Func<X509ChainPolicy> testTrust) => _testTrust = testTrust;

    public IDnsTransport Open(DnsCandidate candidate)
    {
        var endpoint = new IPEndPoint(IPAddress.Parse(candidate.Address), candidate.Port);
        return candidate.Protocol switch
        {
            DnsProtocol.Udp or DnsProtocol.Tcp => new DnsClassicTransport(endpoint, candidate.Protocol),
            _ => new DnsEncryptedTransport(endpoint, candidate, _testTrust),
        };
    }
}

internal abstract class DnsTransport(IPEndPoint endpoint, DnsProtocol protocol) : IDnsTransport
{
    protected IPEndPoint Endpoint { get; } = endpoint;
    protected DnsProtocol Protocol { get; } = protocol;

    public async Task<DnsExchange> QueryAsync(DnsProbe probe, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var context = new DnsExchangeContext(deadline.Token);
        var start = Stopwatch.GetTimestamp();
        DnsReply? reply = null;
        DnsAttemptStatus? error = null;
        var interrupted = false;
        try
        {
            var request = DnsWireCodec.BuildQuestion(probe, Protocol == DnsProtocol.Doh);
            var response = await ExchangeAsync(request, context).ConfigureAwait(false);
            context.Token.ThrowIfCancellationRequested();
            reply = DnsWireCodec.ParseResponse(response, request, probe);
        }
        catch (Exception exception) when (exception is IOException or SocketException or AuthenticationException or
            HttpRequestException or OperationCanceledException or TimeoutException)
        {
            interrupted = cancellationToken.IsCancellationRequested;
            error = interrupted ? null : ClassifyError(exception, deadline.IsCancellationRequested);
            Reset();
        }

        return new(reply, error, context.Dispatched, interrupted, Stopwatch.GetElapsedTime(start).TotalMilliseconds,
            context.Connection);
    }

    private static DnsAttemptStatus ClassifyError(Exception error, bool timedOut)
    {
        if (timedOut || error is TimeoutException)
            return DnsAttemptStatus.Timeout;
        if (error is AuthenticationException || error.InnerException is AuthenticationException)
            return DnsAttemptStatus.TlsError;
        if (error is DnsPacketException packet)
            return packet.Truncated ? DnsAttemptStatus.Truncated : DnsAttemptStatus.InvalidResponse;
        if (error is HttpRequestException http)
        {
            if (http.HttpRequestError == HttpRequestError.SecureConnectionError)
                return DnsAttemptStatus.TlsError;
            if (http.StatusCode.HasValue || http.HttpRequestError == HttpRequestError.InvalidResponse)
                return DnsAttemptStatus.HttpError;
            if (http.InnerException is SocketException socket)
                return ClassifyError(socket, false);
        }
        if (error is SocketException
            { SocketErrorCode: SocketError.NetworkDown or SocketError.NetworkUnreachable or
                SocketError.AddressFamilyNotSupported or SocketError.AddressNotAvailable })
            return DnsAttemptStatus.LocalNetworkUnavailable;
        return DnsAttemptStatus.TransportError;
    }

    protected abstract Task<byte[]> ExchangeAsync(byte[] request, DnsExchangeContext context);

    protected abstract void Reset();

    public void Dispose() => Reset();

    protected static async Task<byte[]> ExchangeFramedAsync(Stream stream, byte[] request, DnsExchangeContext context)
    {
        var frame = new byte[request.Length + 2];
        BinaryPrimitives.WriteUInt16BigEndian(frame, (ushort)request.Length);
        request.CopyTo(frame, 2);
        context.Token.ThrowIfCancellationRequested();
        context.Dispatched = true;
        await stream.WriteAsync(frame, context.Token).ConfigureAwait(false);
        await stream.ReadExactlyAsync(frame.AsMemory(0, 2), context.Token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadUInt16BigEndian(frame);
        if (length < DnsWireCodec.HeaderSize)
            throw new DnsPacketException();
        var response = new byte[length];
        await stream.ReadExactlyAsync(response, context.Token).ConfigureAwait(false);
        return response;
    }

    protected async Task<NetworkStream> ConnectAsync(CancellationToken cancellationToken)
    {
        var socket = new Socket(Endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(Endpoint, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
