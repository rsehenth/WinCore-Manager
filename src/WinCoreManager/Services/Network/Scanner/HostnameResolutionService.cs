using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WinCoreManager.Services.Network.Scanner;

internal interface ILocalHostnameResolver
{
    Task<string?> ResolveAsync(IPAddress address, CancellationToken cancellationToken);
    Task<string?> ResolveAsync(IPAddress address, IPAddress? source, int interfaceIndex, CancellationToken cancellationToken) =>
        ResolveAsync(address, cancellationToken);
}

internal sealed class LocalHostnameResolver : ILocalHostnameResolver
{
    private readonly string _hostsPath;
    private readonly TimeSpan _timeout;
    private readonly object _hostsLock = new();
    private IReadOnlyDictionary<string, string>? _hosts;
    private DateTime _hostsWriteTime;

    public LocalHostnameResolver(string? hostsPath = null, TimeSpan? timeout = null)
    {
        _hostsPath = hostsPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "drivers", "etc", "hosts");
        _timeout = timeout ?? TimeSpan.FromMilliseconds(250);
    }

    public Task<string?> ResolveAsync(IPAddress address, CancellationToken cancellationToken) =>
        ResolveAsync(address, null, 0, cancellationToken);

    public async Task<string?> ResolveAsync(IPAddress address, IPAddress? source, int interfaceIndex,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (TryHostsFile(address) is { } fromHosts) return fromHosts;

        // Use only sources that cannot recurse to a configured or public DNS server.
        var reverse = ReverseLookupName(address);
        if (reverse is null || source is null || interfaceIndex <= 0) return null;
        if (TryCachedPtr(reverse) is { } cached) return cached;
        var mdns = ResolveMdnsAsync(address, source, interfaceIndex, reverse, cancellationToken);
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return await mdns.ConfigureAwait(false);

        var netbios = ResolveNetBiosAsync(address, source, cancellationToken);
        await Task.WhenAll(mdns, netbios).ConfigureAwait(false);
        return await mdns.ConfigureAwait(false) ?? await netbios.ConfigureAwait(false);
    }

    private static string? TryCachedPtr(string reverse)
    {
        const ushort ptr = 12;
        const uint noWireQuery = 0x10;
        nint records = 0;
        try
        {
            if (DnsQuery(reverse, ptr, noWireQuery, nint.Zero, out records, nint.Zero) != 0)
                return null;

            var record = records;
            for (var index = 0; index < 32 && record != 0; index++)
            {
                var header = Marshal.PtrToStructure<DnsPtrRecord>(record);
                if (header.Type == ptr && header.DataLength >= nint.Size && header.Target != 0 &&
                    string.Equals(Marshal.PtrToStringUni(header.Name)?.TrimEnd('.'), reverse, StringComparison.OrdinalIgnoreCase) &&
                    CleanHostname(Marshal.PtrToStringUni(header.Target)) is { } name)
                    return name;
                record = header.Next;
            }
            return null;
        }
        finally
        {
            if (records != 0) DnsRecordListFree(records, 1);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DnsPtrRecord
    {
        public nint Next;
        public nint Name;
        public ushort Type;
        public ushort DataLength;
        public uint Flags;
        public uint Ttl;
        public uint Reserved;
        public nint Target;
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsQuery_W", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int DnsQuery(string name, ushort type, uint options, nint extra, out nint records, nint reserved);

    [DllImport("dnsapi.dll", ExactSpelling = true)]
    private static extern void DnsRecordListFree(nint records, int freeType);

    private string? TryHostsFile(IPAddress address)
    {
        try
        {
            if (!File.Exists(_hostsPath)) return null;
            var writeTime = File.GetLastWriteTimeUtc(_hostsPath);
            lock (_hostsLock)
            {
                if (_hosts is null || writeTime != _hostsWriteTime)
                {
                    _hosts = ParseHosts(File.ReadLines(_hostsPath));
                    _hostsWriteTime = writeTime;
                }
            }
            return _hosts.TryGetValue(address.ToString(), out var hostname) ? CleanHostname(hostname) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    internal static IReadOnlyDictionary<string, string> ParseHosts(IEnumerable<string> lines)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in lines)
        {
            var line = raw;
            var comment = line.IndexOf('#');
            if (comment >= 0) line = line[..comment];
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !IPAddress.TryParse(parts[0], out var address)) continue;
            var key = address.ToString();
            if (!map.ContainsKey(key) && CleanHostname(parts[1]) is { } hostname)
                map[key] = hostname;
        }
        return map;
    }

    private async Task<string?> ResolveNetBiosAsync(IPAddress address, IPAddress source, CancellationToken cancellationToken)
    {
        var id = (ushort)RandomNumberGenerator.GetInt32(ushort.MaxValue + 1);
        var query = BuildNetBiosNodeStatusQuery(id);
        try
        {
            using var client = new UdpClient(new IPEndPoint(source, 0));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            // A connected socket drops datagrams from any host other than the queried one.
            client.Connect(new IPEndPoint(address, 137));
            await client.SendAsync(query, timeout.Token).ConfigureAwait(false);
            var response = await client.ReceiveAsync(timeout.Token).ConfigureAwait(false);
            return ParseNetBiosResponse(response.Buffer, id);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    private async Task<string?> ResolveMdnsAsync(IPAddress address, IPAddress source, int interfaceIndex, string reverse, CancellationToken cancellationToken)
    {
        try
        {
            var ipv6 = address.AddressFamily == AddressFamily.InterNetworkV6;
            var query = BuildMdnsPtrQuery(reverse);
            using var client = new UdpClient(new IPEndPoint(source, 0));
            if (ipv6)
                client.Client.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.MulticastInterface, interfaceIndex);
            else
                client.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, source.GetAddressBytes());
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            var destination = ipv6 ? new IPAddress(IPAddress.Parse("ff02::fb").GetAddressBytes(), interfaceIndex)
                : IPAddress.Parse("224.0.0.251");
            var endpoint = new IPEndPoint(destination, 5353);
            await client.SendAsync(query, endpoint, timeout.Token).ConfigureAwait(false);
            while (true)
            {
                var response = await client.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                // Only the owner of the address may name it; other responders are ignored until the timeout.
                if (response.RemoteEndPoint.Port == 5353 && response.RemoteEndPoint.Address.Equals(address) &&
                    ParseMdnsPtrResponse(response.Buffer, reverse) is { } hostname)
                    return hostname;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException or ArgumentException)
        {
            return null;
        }
    }

    // Route lookup only: connecting a UDP socket sends no packet.
    internal static IPAddress? LocalSourceFor(IPAddress target)
    {
        try
        {
            using var probe = new Socket(target.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect(target, 5353);
            return probe.LocalEndPoint is IPEndPoint { Address: var local } && !local.Equals(IPAddress.Any) && !local.Equals(IPAddress.IPv6Any) ? local : null;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    internal static string? ReverseLookupName(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return $"{bytes[3]}.{bytes[2]}.{bytes[1]}.{bytes[0]}.in-addr.arpa";
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            var builder = new StringBuilder(32 * 2 + 9);
            for (var index = bytes.Length - 1; index >= 0; index--)
            {
                builder.Append(bytes[index].ToString("x2")[1]);
                builder.Append('.');
                builder.Append(bytes[index].ToString("x2")[0]);
                builder.Append('.');
            }
            builder.Append("ip6.arpa");
            return builder.ToString();
        }
        return null;
    }

    internal static byte[] BuildNetBiosNodeStatusQuery(ushort transactionId)
    {
        var packet = new byte[50];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), transactionId);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4, 2), 1);
        packet[12] = 0x20;
        packet[13] = (byte)'C';
        packet[14] = (byte)'K';
        for (var index = 0; index < 30; index++) packet[15 + index] = (byte)'A';
        packet[45] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(46, 2), 0x0021);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(48, 2), 0x0001);
        return packet;
    }

    internal static string? ParseNetBiosResponse(ReadOnlySpan<byte> message, ushort? expectedTransactionId = null)
    {
        if (message.Length < 12) return null;
        if (expectedTransactionId is { } id && BinaryPrimitives.ReadUInt16BigEndian(message) != id) return null;
        var flags = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(2, 2));
        if ((flags & 0x8000) == 0) return null;
        var answerCount = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(6, 2));
        if (answerCount == 0) return null;
        var offset = 12;
        var questionCount = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(4, 2));
        for (var index = 0; index < questionCount; index++)
        {
            if (!TrySkipName(message, ref offset) || offset + 4 > message.Length) return null;
            offset += 4;
        }
        for (var index = 0; index < answerCount; index++)
        {
            if (!TrySkipName(message, ref offset) || offset + 10 > message.Length) return null;
            var type = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(offset, 2));
            var dataLength = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(offset + 8, 2));
            offset += 10;
            if (dataLength > message.Length - offset) return null;
            if (type == 0x0021 && dataLength >= 1)
            {
                var names = message[offset];
                var cursor = offset + 1;
                string? candidate = null;
                for (var nameIndex = 0; nameIndex < names && cursor + 18 <= offset + dataLength; nameIndex++)
                {
                    var nameBytes = message.Slice(cursor, 15);
                    var suffix = message[cursor + 15];
                    var nameFlags = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(cursor + 16, 2));
                    cursor += 18;
                    if (suffix != 0x00) continue;
                    var name = CleanHostname(Encoding.ASCII.GetString(nameBytes).TrimEnd('\0', ' '));
                    if (name is null) continue;
                    if ((nameFlags & 0x8000) == 0) return name;
                    candidate ??= name;
                }
                if (candidate is not null) return candidate;
            }
            offset += dataLength;
        }
        return null;
    }

    private static bool TrySkipName(ReadOnlySpan<byte> message, ref int offset)
    {
        var cursor = offset;
        var hops = 0;
        while (cursor < message.Length)
        {
            var length = message[cursor];
            if (length == 0)
            {
                offset = cursor + 1;
                return true;
            }
            if ((length & 0xC0) == 0xC0)
            {
                if (cursor + 1 >= message.Length) return false;
                var pointer = ((length & 0x3F) << 8) | message[cursor + 1];
                if (pointer >= message.Length || ++hops > 16) return false;
                offset = cursor + 2;
                return true;
            }
            if ((length & 0xC0) != 0 || length > 63 || cursor + 1 + length > message.Length) return false;
            cursor += 1 + length;
        }
        return false;
    }

    internal static byte[] BuildMdnsPtrQuery(string reversedName)
    {
        var builder = new List<byte>();
        builder.AddRange([0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0]);
        foreach (var label in reversedName.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length is 0 or > 63) return [];
            builder.Add((byte)bytes.Length);
            builder.AddRange(bytes);
        }
        builder.Add(0);
        builder.AddRange([0, 12, 0x80, 0x01]); // PTR, IN with QU bit (unicast response)
        return builder.ToArray();
    }

    internal static string? ParseMdnsPtrResponse(ReadOnlySpan<byte> message, string expectedName)
    {
        if (message.Length < 12) return null;
        var flags = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(2, 2));
        if ((flags & 0x8000) == 0) return null;
        var questionCount = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(4, 2));
        var answerCount = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(6, 2));
        var additionalCount = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(10, 2));
        var offset = 12;
        for (var index = 0; index < questionCount; index++)
        {
            if (!TrySkipName(message, ref offset) || offset + 4 > message.Length) return null;
            offset += 4;
        }
        var total = answerCount + additionalCount;
        for (var index = 0; index < total; index++)
        {
            if (!TryReadName(message, offset, out var name, out var next)) return null;
            offset = next;
            if (offset + 10 > message.Length) return null;
            var type = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(offset, 2));
            var dataLength = BinaryPrimitives.ReadUInt16BigEndian(message.Slice(offset + 8, 2));
            offset += 10;
            if (dataLength > message.Length - offset) return null;
            if (type == 12 && string.Equals(name, expectedName, StringComparison.OrdinalIgnoreCase))
            {
                if (TryReadName(message, offset, out var target, out _))
                {
                    var cleaned = CleanHostname(target.TrimEnd('.'));
                    if (cleaned is not null) return cleaned;
                }
            }
            offset += dataLength;
        }
        return null;
    }

    internal static bool TryReadName(ReadOnlySpan<byte> message, int offset, out string name, out int nextOffset)
    {
        name = string.Empty;
        nextOffset = offset;
        var labels = new List<string>();
        var cursor = offset;
        var postPointer = -1;
        var hops = 0;
        while (true)
        {
            if (cursor >= message.Length) return false;
            var length = message[cursor];
            if (length == 0)
            {
                cursor++;
                break;
            }
            if ((length & 0xC0) == 0xC0)
            {
                if (cursor + 1 >= message.Length) return false;
                var pointer = ((length & 0x3F) << 8) | message[cursor + 1];
                if (pointer >= message.Length || ++hops > 16) return false;
                if (postPointer < 0) postPointer = cursor + 2;
                cursor = pointer;
                continue;
            }
            if ((length & 0xC0) != 0 || length > 63 || cursor + 1 + length > message.Length) return false;
            labels.Add(Encoding.ASCII.GetString(message.Slice(cursor + 1, length)));
            cursor += 1 + length;
            if (labels.Count > 128) return false;
        }
        nextOffset = postPointer >= 0 ? postPointer : cursor;
        name = string.Join('.', labels);
        return true;
    }

    internal static string? CleanHostname(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var builder = new StringBuilder(Math.Min(value.Length, 255));
        foreach (var character in value)
        {
            if (char.IsControl(character)) continue;
            if (builder.Length >= 255) break;
            builder.Append(character);
        }
        var cleaned = builder.ToString().Trim().TrimEnd('.');
        return cleaned.Length == 0 ? null : cleaned;
    }
}
