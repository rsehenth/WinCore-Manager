using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Scanner;

namespace WinCoreManager.Tests;

public class NetworkHostnameWebEtaTests
{
    [Fact]
    public async Task Local_hostname_resolver_reads_hosts_file_and_never_queries_external_dns()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCoreManagerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var hostsPath = Path.Combine(root, "hosts");
        await File.WriteAllTextAsync(hostsPath, "192.168.1.20 printer.local printer\n# comment\nfe80::1 gateway\n");
        var resolver = new LocalHostnameResolver(hostsPath, TimeSpan.FromMilliseconds(50));

        var ipv4 = await resolver.ResolveAsync(IPAddress.Parse("192.168.1.20"), CancellationToken.None);
        var ipv6 = await resolver.ResolveAsync(IPAddress.Parse("2001:db8::5"), CancellationToken.None);

        Assert.Equal("printer.local", ipv4);
        Assert.Null(ipv6);
    }

    [Fact]
    public void Hosts_file_parser_ignores_comments_and_invalid_lines()
    {
        var map = LocalHostnameResolver.ParseHosts(
        [
            "192.168.1.10 host-a alias",
            "not-ip host-b",
            "#192.168.1.11 host-c",
            "192.168.1.12",
        ]);
        Assert.Equal("host-a", map["192.168.1.10"]);
        Assert.False(map.ContainsKey("192.168.1.11"));
        Assert.Single(map);
    }

    [Fact]
    public void Netbios_query_and_response_parser_extract_workstation_name()
    {
        var query = LocalHostnameResolver.BuildNetBiosNodeStatusQuery(0x4E42);
        Assert.Equal(50, query.Length);
        Assert.Equal(0x4E, query[0]);
        Assert.Equal(0x42, query[1]);
        Assert.Equal(0x20, query[12]);
        Assert.Equal((byte)'C', query[13]);
        Assert.Equal((byte)'K', query[14]);
        Assert.Equal(0x00, query[45]);
        Assert.Equal(0x00, query[46]);
        Assert.Equal(0x21, query[47]);

        var response = BuildNetBiosResponse("WORKSTATION");
        Assert.Equal("WORKSTATION", LocalHostnameResolver.ParseNetBiosResponse(response));

        var malformed = response.Take(20).ToArray();
        Assert.Null(LocalHostnameResolver.ParseNetBiosResponse(malformed));
    }

    [Fact]
    public void Netbios_reply_with_another_transaction_id_is_rejected_and_mdns_uses_the_route_to_the_target()
    {
        var response = BuildNetBiosResponse("WORKSTATION");
        Assert.Equal("WORKSTATION", LocalHostnameResolver.ParseNetBiosResponse(response, 0x4E42));
        Assert.Null(LocalHostnameResolver.ParseNetBiosResponse(response, 0x1234));

        Assert.Equal(IPAddress.Loopback, LocalHostnameResolver.LocalSourceFor(IPAddress.Loopback));
    }

    [Fact]
    public void Mdns_query_and_ptr_response_parser_extract_hostname_and_reject_pointer_loops()
    {
        var reverse = LocalHostnameResolver.ReverseLookupName(IPAddress.Parse("192.168.1.20"));
        Assert.Equal("20.1.168.192.in-addr.arpa", reverse);
        var query = LocalHostnameResolver.BuildMdnsPtrQuery(reverse!);
        Assert.NotEmpty(query);
        Assert.Equal(0x00, query[2]);
        Assert.Equal(0x00, query[3]);
        Assert.Equal(12, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(query.Length - 4, 2)));
        Assert.Equal(0x8001, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(query.Length - 2, 2)));

        var response = BuildMdnsPtrResponse(reverse!, "printer.local");
        Assert.Equal("printer.local", LocalHostnameResolver.ParseMdnsPtrResponse(response, reverse!));
        Assert.Null(LocalHostnameResolver.ParseMdnsPtrResponse(response, "other.in-addr.arpa"));

        byte[] malicious = [0x12, 0x34, 0x81, 0x80, 0, 0, 0, 0, 0, 0, 0, 0, 0xC0, 0x0C, 0, 12, 0, 1];
        Assert.False(LocalHostnameResolver.TryReadName(malicious, 12, out _, out _));
        Assert.Null(LocalHostnameResolver.ParseMdnsPtrResponse(malicious, reverse!));
    }

    [Fact]
    public void Web_launcher_allows_only_http_https_to_detected_ip_and_expected_port()
    {
        var address = IPAddress.Parse("192.168.1.50");
        Assert.True(NetworkWebLauncher.TryCreateUri(address, 80, false, out var http));
        Assert.Equal("http://192.168.1.50/", http!.AbsoluteUri);
        Assert.True(NetworkWebLauncher.TryCreateUri(address, 443, true, out var https));
        Assert.Equal("https://192.168.1.50/", https!.AbsoluteUri);
        Assert.True(NetworkWebLauncher.IsAllowedUri(http, address));
        Assert.False(NetworkWebLauncher.IsAllowedUri(http, IPAddress.Parse("192.168.1.51")));

        Assert.False(NetworkWebLauncher.TryCreateUri(address, 22, false, out _));
        Assert.False(NetworkWebLauncher.TryCreateUri(address, 8080, false, out _));
        Assert.False(NetworkWebLauncher.TryCreateUri(address, 443, false, out _));
        Assert.False(NetworkWebLauncher.TryCreateUri(address, 80, true, out _));
        Assert.False(NetworkWebLauncher.TryCreateUri(IPAddress.Loopback, 80, false, out _));
        Assert.False(NetworkWebLauncher.TryCreateUri(IPAddress.Parse("224.0.0.1"), 80, false, out _));
        Assert.False(NetworkWebLauncher.TryCreateUri(IPAddress.Any, 80, false, out _));

        var host = new HostResult { Address = address, WebPort = 80, WebUsesHttps = false };
        Assert.True(NetworkWebLauncher.TryCreateUri(host, out _));
        Assert.False(NetworkWebLauncher.TryCreateUri(new HostResult { Address = address }, out _));
        Assert.False(NetworkWebLauncher.IsAllowedUri(new Uri("ftp://192.168.1.50/"), address));
    }

    [Fact]
    public void Operation_eta_uses_real_completed_work_and_hides_when_unavailable()
    {
        var eta = new OperationEta();
        eta.Observe(TimeSpan.FromSeconds(0), new NetworkEtaWork(0, 100));
        Assert.Equal(NetworkEtaState.Calculating, eta.At(TimeSpan.FromSeconds(1)).State);

        eta.Observe(TimeSpan.FromSeconds(1), new NetworkEtaWork(10, 100));
        eta.Observe(TimeSpan.FromSeconds(2), new NetworkEtaWork(20, 100));
        var available = eta.At(TimeSpan.FromSeconds(2));
        Assert.Equal(NetworkEtaState.Available, available.State);
        Assert.Equal(TimeSpan.FromSeconds(8), available.Remaining);

        eta.Observe(TimeSpan.FromSeconds(3), new NetworkEtaWork(100, 100));
        Assert.Equal(NetworkEtaState.Unavailable, eta.At(TimeSpan.FromSeconds(3)).State);

        var stale = new OperationEta();
        stale.Observe(TimeSpan.FromSeconds(0), new NetworkEtaWork(0, 100));
        stale.Observe(TimeSpan.FromSeconds(1), new NetworkEtaWork(10, 100));
        stale.Observe(TimeSpan.FromSeconds(2), new NetworkEtaWork(20, 100));
        Assert.Equal(NetworkEtaState.Available, stale.At(TimeSpan.FromSeconds(2)).State);
        Assert.Equal(NetworkEtaState.Unavailable, stale.At(TimeSpan.FromSeconds(6)).State);

        var invalid = new OperationEta();
        invalid.Observe(TimeSpan.FromSeconds(6), new NetworkEtaWork(10, 0));
        Assert.Equal(NetworkEtaState.Unavailable, invalid.At(TimeSpan.FromSeconds(6)).State);
    }

    private static byte[] BuildNetBiosResponse(string workstation)
    {
        var packet = new List<byte> { 0x4E, 0x42, 0x84, 0x00, 0, 1, 0, 1, 0, 0, 0, 0 };
        packet.Add(0x20);
        packet.Add((byte)'C');
        packet.Add((byte)'K');
        for (var index = 0; index < 30; index++) packet.Add((byte)'A');
        packet.Add(0);
        packet.AddRange([0x00, 0x21, 0x00, 0x01]);
        packet.AddRange([0xC0, 0x0C, 0x00, 0x21, 0x00, 0x01, 0, 0, 0, 0, 0, 19, 1]);
        var name = Encoding.ASCII.GetBytes(workstation.PadRight(15, ' ')[..15]);
        packet.AddRange(name);
        packet.AddRange([0x00, 0x00, 0x00]);
        return packet.ToArray();
    }

    private static byte[] BuildMdnsPtrResponse(string owner, string target)
    {
        var packet = new List<byte> { 0, 0, 0x84, 0x00, 0, 0, 0, 1, 0, 0, 0, 0 };
        AddName(packet, owner);
        packet.AddRange([0, 12, 0, 1, 0, 0, 0, 60]);
        var targetName = EncodeName(target);
        packet.AddRange([(byte)(targetName.Length >> 8), (byte)targetName.Length]);
        packet.AddRange(targetName);
        return packet.ToArray();
    }

    private static byte[] EncodeName(string name)
    {
        var list = new List<byte>();
        AddName(list, name);
        return list.ToArray();
    }

    private static void AddName(List<byte> packet, string name)
    {
        foreach (var label in name.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            packet.Add((byte)bytes.Length);
            packet.AddRange(bytes);
        }
        packet.Add(0);
    }
}
