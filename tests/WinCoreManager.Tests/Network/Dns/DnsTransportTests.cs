using System.Net;
using System.Net.Sockets;
using DnsClient;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Dns;
using Xunit;

namespace WinCoreManager.Tests.Network.Dns;

public sealed partial class DnsTransportTests
{
    private static readonly DnsProbe Probe = new("example.org", QueryType.A, DnsExpectation.Positive);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    [Theory]
    [InlineData(DnsProtocol.Udp)]
    [InlineData(DnsProtocol.Tcp)]
    [InlineData(DnsProtocol.Doh)]
    [InlineData(DnsProtocol.Dot)]
    public async Task Real_questions_stay_on_the_selected_transport_and_reuse_stream_sessions(DnsProtocol protocol)
    {
        using var certificates = protocol is DnsProtocol.Doh or DnsProtocol.Dot ? new DnsTestCertificates() : null;
        await using var server = new LoopbackDnsServer(protocol, certificate: certificates?.Server, fragment: true);
        var factory = certificates is null ? new DnsTransportFactory() : new DnsTransportFactory(certificates.Trust);
        using var transport = factory.Open(server.Candidate());

        var first = await transport.QueryAsync(Probe, Timeout, default);
        var second = await transport.QueryAsync(Probe, Timeout, default);

        Assert.Null(first.Error);
        Assert.Null(second.Error);
        Assert.True(first.Reply!.HasExpectedAnswer);
        Assert.True(second.Reply!.HasExpectedAnswer);
        Assert.True(first.Dispatched);
        Assert.Equal(2, server.Queries);
        Assert.Equal(protocol == DnsProtocol.Udp ? 0 : 1, server.Connections);
        Assert.Null(second.Connection);
        if (certificates is not null)
        {
            Assert.Equal("dns.test", server.Sni);
            Assert.NotNull(first.Connection!.HandshakeMs);
        }
    }

    [Theory]
    [InlineData(DnsProtocol.Doh)]
    [InlineData(DnsProtocol.Dot)]
    public async Task Session_drop_does_not_resend_the_probe_and_a_later_probe_can_reconnect(DnsProtocol protocol)
    {
        using var certificates = new DnsTestCertificates();
        await using var server = new LoopbackDnsServer(protocol, certificate: certificates.Server, closeAfterReply: true);
        using var transport = new DnsTransportFactory(certificates.Trust).Open(server.Candidate());
        Assert.NotNull((await transport.QueryAsync(Probe, Timeout, default)).Reply);

        var second = await transport.QueryAsync(Probe, Timeout, default);
        Assert.InRange(server.Queries, 1, 2);
        var third = await transport.QueryAsync(Probe, Timeout, default);
        Assert.NotNull(third.Reply);
        Assert.NotNull(third.Connection?.HandshakeMs);
        Assert.Equal(second.Reply is null ? 2 : 3, server.Queries);
        Assert.Equal(server.Queries, server.Connections);
    }

    [Theory]
    [InlineData(DnsProtocol.Doh, false)]
    [InlineData(DnsProtocol.Dot, false)]
    [InlineData(DnsProtocol.Doh, true)]
    [InlineData(DnsProtocol.Dot, true)]
    public async Task TLS_rejects_unknown_roots_and_name_mismatch(DnsProtocol protocol, bool trustRoot)
    {
        using var certificates = new DnsTestCertificates();
        await using var server = new LoopbackDnsServer(protocol, certificate: certificates.Server);
        var factory = trustRoot ? new DnsTransportFactory(certificates.Trust) : new DnsTransportFactory();
        using var transport = factory.Open(server.Candidate(trustRoot ? "different.test" : "dns.test"));

        var result = await transport.QueryAsync(Probe, Timeout, default);

        Assert.Equal(DnsAttemptStatus.TlsError, result.Error);
        Assert.False(result.Dispatched);
        Assert.Equal(0, server.Queries);
    }

    [Fact]
    public async Task DoH_rejects_redirect_without_following_it()
    {
        using var certificates = new DnsTestCertificates();
        await using var other = new LoopbackDnsServer(DnsProtocol.Doh, certificate: certificates.Server);
        await using var server = new LoopbackDnsServer(DnsProtocol.Doh, certificate: certificates.Server,
            redirect: other.Candidate().DohUri);
        using var transport = new DnsTransportFactory(certificates.Trust).Open(server.Candidate());

        Assert.Equal(DnsAttemptStatus.HttpError, (await transport.QueryAsync(Probe, Timeout, default)).Error);
        Assert.Equal(1, server.Queries);
        Assert.Equal(0, other.Connections);
    }

    [Theory]
    [InlineData("wrong-type", DnsAttemptStatus.HttpError)]
    [InlineData("over-max", DnsAttemptStatus.InvalidResponse)]
    public async Task DoH_rejects_unexpected_media_and_oversized_messages(string variant, DnsAttemptStatus error)
    {
        using var certificates = new DnsTestCertificates();
        await using var server = new LoopbackDnsServer(DnsProtocol.Doh, certificate: certificates.Server,
            reply: variant == "over-max" ? _ => new byte[65536] : null,
            mediaType: variant == "wrong-type" ? "application/json" : "application/dns-message");
        using var transport = new DnsTransportFactory(certificates.Trust).Open(server.Candidate());

        Assert.Equal(error, (await transport.QueryAsync(Probe, Timeout, default)).Error);
    }

    [Fact]
    public async Task UDP_truncation_is_visible_and_never_falls_back_to_TCP()
    {
        LoopbackDnsServer server;
        TcpListener tcp;
        for (var attempt = 0; ; attempt++)
        {
            server = new LoopbackDnsServer(DnsProtocol.Udp, request =>
            {
                var response = DnsPacketFixture.Reply(request);
                response[2] |= 2;
                return response;
            });
            tcp = new TcpListener(IPAddress.Loopback, server.Port);
            try
            {
                tcp.Start();
                break;
            }
            // A free UDP port can fall in a TCP range Windows reserves (Hyper-V, WinNAT) or be taken on TCP.
            catch (SocketException error)
            {
                await server.DisposeAsync();
                if (attempt >= 15 || error.SocketErrorCode is not (SocketError.AccessDenied or SocketError.AddressAlreadyInUse)) throw;
            }
        }
        await using var _ = server;
        try
        {
            using var transport = new DnsTransportFactory().Open(server.Candidate());
            var result = await transport.QueryAsync(Probe, Timeout, default);

            Assert.Equal(DnsAttemptStatus.Truncated, result.Error);
            Assert.False(tcp.Pending());
        }
        finally
        {
            tcp.Stop();
        }
    }

    [Fact]
    public async Task UDP_ignores_a_valid_reply_from_another_local_port()
    {
        using var expected = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var other = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)expected.Client.LocalEndPoint!).Port;
        var candidate = new DnsCandidate("local", "Local", null, DnsFiltering.Unknown, null, DnsProtocol.Udp,
            AddressFamily.InterNetwork, "127.0.0.1", port, null, null, DnsCandidateSource.Custom);
        using var transport = new DnsTransportFactory().Open(candidate);
        using var guard = new CancellationTokenSource(Timeout);
        var pending = transport.QueryAsync(Probe, TimeSpan.FromMilliseconds(500), guard.Token);
        var query = await expected.ReceiveAsync(guard.Token);
        await other.SendAsync(DnsPacketFixture.Reply(query.Buffer), query.RemoteEndPoint, guard.Token);

        var result = await pending;
        Assert.Equal(DnsAttemptStatus.Timeout, result.Error);
        Assert.True(result.Dispatched);
    }

    [Theory]
    [InlineData(DnsProtocol.Udp)]
    [InlineData(DnsProtocol.Tcp)]
    public async Task Socket_timeout_and_user_cancellation_have_separate_outcomes(DnsProtocol protocol)
    {
        await using var server = new LoopbackDnsServer(protocol, _ => null);
        using (var first = new DnsTransportFactory().Open(server.Candidate()))
        {
            var timeout = await first.QueryAsync(Probe, TimeSpan.FromMilliseconds(150), default);
            Assert.Equal(DnsAttemptStatus.Timeout, timeout.Error);
            Assert.False(timeout.Interrupted);
        }

        using var token = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        using var second = new DnsTransportFactory().Open(server.Candidate());
        var result = await second.QueryAsync(Probe, Timeout, token.Token);
        Assert.True(result.Interrupted);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData(DnsProtocol.Udp)]
    [InlineData(DnsProtocol.Tcp)]
    public async Task Negative_DNS_code_is_not_a_transport_failure(DnsProtocol protocol)
    {
        await using var server = new LoopbackDnsServer(protocol);
        using var transport = new DnsTransportFactory().Open(server.Candidate());
        var probe = new DnsProbe("unregistered.invalid", QueryType.A, DnsExpectation.NxDomain);
        var result = await transport.QueryAsync(probe, Timeout, default);

        Assert.Null(result.Error);
        Assert.Equal(3, result.Reply!.Code);
    }
}
