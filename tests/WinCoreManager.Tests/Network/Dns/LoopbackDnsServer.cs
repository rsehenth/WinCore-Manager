using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Tests.Network.Dns;

// Independent loopback fixture. Transport coverage follows the dnsbench test architecture.
internal sealed class LoopbackDnsServer : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly DnsProtocol _protocol;
    private readonly UdpClient? _udp;
    private readonly TcpListener? _tcp;
    private readonly X509Certificate2? _certificate;
    private readonly Func<byte[], byte[]?> _reply;
    private readonly Task _server;
    private readonly string? _redirect;
    private readonly string _mediaType;
    private readonly bool _closeAfterReply;
    private readonly bool _fragment;
    private int _connections;
    private int _queries;

    public LoopbackDnsServer(DnsProtocol protocol, Func<byte[], byte[]?>? reply = null,
        X509Certificate2? certificate = null, bool closeAfterReply = false, string? redirect = null,
        string mediaType = "application/dns-message", bool fragment = false)
    {
        _protocol = protocol;
        _reply = reply ?? DnsPacketFixture.Reply;
        _certificate = certificate;
        _redirect = redirect;
        _mediaType = mediaType;
        _closeAfterReply = closeAfterReply;
        _fragment = fragment;
        if (protocol == DnsProtocol.Udp)
        {
            _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            Port = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
            _server = ServeUdpAsync();
        }
        else
        {
            _tcp = new TcpListener(IPAddress.Loopback, 0);
            _tcp.Start();
            Port = ((IPEndPoint)_tcp.LocalEndpoint).Port;
            _server = ServeTcpAsync();
        }
    }

    public int Port { get; }
    public int Connections => Volatile.Read(ref _connections);
    public int Queries => Volatile.Read(ref _queries);
    public string? Sni { get; private set; }

    public DnsCandidate Candidate(string name = "dns.test") =>
        new("loopback", "Loopback", null, DnsFiltering.Unknown, null,
            _protocol, AddressFamily.InterNetwork, "127.0.0.1", Port,
            _protocol == DnsProtocol.Doh ? $"https://{name}:{Port}/dns-query" : null,
            _protocol == DnsProtocol.Dot ? name : null, DnsCandidateSource.Custom);

    private async Task ServeUdpAsync()
    {
        var token = _stop.Token;
        while (!token.IsCancellationRequested)
        {
            var query = await _udp!.ReceiveAsync(token);
            Interlocked.Increment(ref _queries);
            if (_reply(query.Buffer) is { } response)
                await _udp.SendAsync(response, query.RemoteEndPoint, token);
        }
    }

    private async Task ServeTcpAsync()
    {
        var token = _stop.Token;
        while (!token.IsCancellationRequested)
        {
            using var client = await _tcp!.AcceptTcpClientAsync(token);
            Interlocked.Increment(ref _connections);
            try
            {
                if (_certificate is null)
                {
                    await ServeFramedAsync(client.GetStream(), token);
                    continue;
                }

                using var tls = new SslStream(client.GetStream());
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificateSelectionCallback = (_, host) =>
                    {
                        Sni = host;
                        return _certificate;
                    },
                    ApplicationProtocols = _protocol == DnsProtocol.Doh ? [SslApplicationProtocol.Http11] : null,
                }, token);

                if (_protocol == DnsProtocol.Doh)
                    await ServeHttpAsync(tls, token);
                else
                    await ServeFramedAsync(tls, token);
            }
            catch (Exception error) when (error is IOException or SocketException or System.Security.Authentication.AuthenticationException)
            {
                // Expected when a client rejects a certificate, closes a session, or cancels a query.
            }
        }
    }

    private async Task ServeFramedAsync(Stream stream, CancellationToken token)
    {
        var length = new byte[2];
        while (!token.IsCancellationRequested)
        {
            await stream.ReadExactlyAsync(length, token);
            var request = new byte[BinaryPrimitives.ReadUInt16BigEndian(length)];
            await stream.ReadExactlyAsync(request, token);
            Interlocked.Increment(ref _queries);
            if (_reply(request) is { } response)
            {
                BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)response.Length);
                if (_fragment)
                {
                    await stream.WriteAsync(length.AsMemory(0, 1), token);
                    await Task.Delay(5, token);
                    await stream.WriteAsync(length.AsMemory(1, 1), token);
                }
                else
                {
                    await stream.WriteAsync(length, token);
                }
                await stream.WriteAsync(response, token);
            }
            if (_closeAfterReply)
                return;
        }
    }

    private async Task ServeHttpAsync(Stream stream, CancellationToken token)
    {
        var buffer = new byte[1];
        while (!token.IsCancellationRequested)
        {
            var header = new StringBuilder();
            while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                await stream.ReadExactlyAsync(buffer, token);
                header.Append((char)buffer[0]);
            }

            string contentLength = header.ToString().Split("\r\n")
                .Single(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            var request = new byte[int.Parse(contentLength.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture)];
            await stream.ReadExactlyAsync(request, token);
            Interlocked.Increment(ref _queries);
            var response = _reply(request);
            if (response is null)
                continue;
            var status = _redirect is null ? "200 OK" : "307 Temporary Redirect";
            var location = _redirect is null ? "" : $"Location: {_redirect}\r\n";
            var connection = _closeAfterReply ? "close" : "keep-alive";
            var headers = $"HTTP/1.1 {status}\r\nContent-Type: {_mediaType}\r\nContent-Length: {response.Length}\r\n" +
                $"Connection: {connection}\r\n{location}\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), token);
            await stream.WriteAsync(response, token);
            if (_closeAfterReply)
                return;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _udp?.Dispose();
        _tcp?.Stop();
        try { await _server; }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) when (_stop.IsCancellationRequested) { }
        _stop.Dispose();
    }
}

internal static class DnsPacketFixture
{
    public static int QuestionEnd(byte[] request)
    {
        var offset = 12;
        while (request[offset] != 0)
            offset += request[offset] + 1;
        return offset + 5;
    }

    public static byte[] Reply(byte[] request)
    {
        var end = QuestionEnd(request);
        var labels = new List<string>();
        for (var offset = 12; request[offset] != 0; offset += request[offset] + 1)
            labels.Add(Encoding.ASCII.GetString(request, offset + 1, request[offset]));

        var response = request[..end];
        response[2] = 0x81;
        response[3] = 0xa0;
        response[11] = 0;
        var name = string.Join('.', labels);
        if (name == "dnssec-failed.org")
        {
            response[3] = 0x82;
            return response;
        }
        if (name.EndsWith(".invalid", StringComparison.Ordinal) || name.EndsWith(".test", StringComparison.Ordinal) ||
            name.EndsWith(".example.com", StringComparison.Ordinal))
        {
            response[3] = 0x83;
            return response;
        }

        response[7] = 1;
        if (name == "com")
            return [.. response, 0xc0, 12, 0, 2, 0, 1, 0, 0, 0, 30, 0, 5, 2, (byte)'n', (byte)'s', 0xc0, 12];
        return [.. response, 0xc0, 12, 0, 1, 0, 1, 0, 0, 0, 30, 0, 4, 203, 0, 113, 10];
    }
}

internal sealed class DnsTestCertificates : IDisposable
{
    public DnsTestCertificates()
    {
        using var issuerKey = RSA.Create(2048);
        var issuerRequest = new CertificateRequest("CN=WinCore DNS loopback fixture", issuerKey,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        issuerRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        issuerRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using var issuer = issuerRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(2));
        Root = X509CertificateLoader.LoadCertificate(issuer.RawData);
        using var leafKey = RSA.Create(2048);
        var leafRequest = new CertificateRequest("CN=dns.test", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("dns.test");
        leafRequest.CertificateExtensions.Add(san.Build());
        leafRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        leafRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, true));
        using var leaf = leafRequest.Create(issuer, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), [1, 2, 3]);
        using var withKey = leaf.CopyWithPrivateKey(leafKey);
        Server = X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12), null);
    }

    private X509Certificate2 Root { get; }
    public X509Certificate2 Server { get; }

    public X509ChainPolicy Trust() => new()
    {
        TrustMode = X509ChainTrustMode.CustomRootTrust,
        CustomTrustStore = { Root },
        RevocationMode = X509RevocationMode.NoCheck,
        DisableCertificateDownloads = true,
    };

    public void Dispose()
    {
        Root.Dispose();
        Server.Dispose();
    }
}
