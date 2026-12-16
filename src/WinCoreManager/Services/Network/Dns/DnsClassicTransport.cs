// Adapted from DnsClient.NET 1.8.0 DnsUdpMessageHandler.QueryAsync and
// DnsTcpMessageHandler.QueryAsync/QueryAsyncInternal. Copyright 2024 Michael Conrad.
// Apache-2.0. Changes: connected UDP, bounded raw validation, explicit TCP session disposal and no retry.
using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

internal sealed class DnsClassicTransport(IPEndPoint endpoint, DnsProtocol protocol) : DnsTransport(endpoint, protocol)
{
    private NetworkStream? _tcp;

    protected override async Task<byte[]> ExchangeAsync(byte[] request, DnsExchangeContext context)
    {
        if (Protocol == DnsProtocol.Udp)
            return await QueryUdpAsync(request, context).ConfigureAwait(false);

        if (_tcp is null)
        {
            var start = Stopwatch.GetTimestamp();
            _tcp = await ConnectAsync(context.Token).ConfigureAwait(false);
            context.Connection = new(Stopwatch.GetElapsedTime(start).TotalMilliseconds, null);
        }
        return await ExchangeFramedAsync(_tcp, request, context).ConfigureAwait(false);
    }

    private async Task<byte[]> QueryUdpAsync(byte[] request, DnsExchangeContext context)
    {
        using var socket = new Socket(Endpoint.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        await socket.ConnectAsync(Endpoint, context.Token).ConfigureAwait(false);
        var buffer = ArrayPool<byte>.Shared.Rent(DnsWireCodec.MaxMessageSize);
        try
        {
            context.Dispatched = true;
            await socket.SendAsync(request, SocketFlags.None, context.Token).ConfigureAwait(false);
            var length = await socket.ReceiveAsync(buffer.AsMemory(0, DnsWireCodec.MaxMessageSize),
                SocketFlags.None, context.Token).ConfigureAwait(false);
            return buffer.AsSpan(0, length).ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    protected override void Reset()
    {
        _tcp?.Dispose();
        _tcp = null;
    }
}
