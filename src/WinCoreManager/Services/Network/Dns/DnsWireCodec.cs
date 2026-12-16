// Query framing and name interpretation adapted from DNS Hop DnsBenchmarkService v2.4.10.
// GPL-3.0. See distribution/Licencas/NOTICE-DNSHop.md.
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using DnsClient;

namespace WinCoreManager.Services.Network.Dns;

internal enum DnsExpectation { Positive, NxDomain, BadSignature, SignedControl }

internal sealed record DnsProbe(string Name, QueryType Type, DnsExpectation Expectation)
{
    public bool RequestDnssec => Expectation is DnsExpectation.BadSignature or DnsExpectation.SignedControl;
}

internal sealed record DnsReply(int Code, bool AuthenticatedData, int? ExtendedError,
    bool HasExpectedAnswer, IReadOnlyList<IPAddress> Addresses)
{
    public bool OnlySinkholeAddresses => Addresses.Count > 0 && Addresses.All(DnsDiagnostics.IsLikelySinkholeAddress);
}

internal sealed class DnsPacketException(bool truncated = false) : IOException
{
    public bool Truncated { get; } = truncated;
}

internal static class DnsWireCodec
{
    public const int HeaderSize = 12;
    public const int MaxMessageSize = ushort.MaxValue;
    private const int MaxRecords = 256;
    private const int MaxPointerHops = 16;
    private const int MaxAliases = 12;

    public static byte[] BuildQuestion(DnsProbe probe, bool doh)
    {
        var question = new DnsQuestion(probe.Name, probe.Type, QueryClass.IN);
        var domain = question.QueryName.Value.TrimEnd('.');
        using var buffer = new MemoryStream(280);
        Span<byte> header = stackalloc byte[HeaderSize];
        header.Clear();
        if (!doh)
            RandomNumberGenerator.Fill(header[..2]);
        header[2] = 1; // RD
        header[5] = 1;
        header[11] = 1; // EDNS (no client subnet)
        buffer.Write(header);
        foreach (var label in domain.Split('.'))
        {
            if (label.Length is < 1 or > 63)
                throw new ArgumentException("Invalid DNS probe label.", nameof(probe));
            buffer.WriteByte((byte)label.Length);
            buffer.Write(Encoding.ASCII.GetBytes(label));
        }
        buffer.WriteByte(0);
        Span<byte> fields = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(fields, (ushort)question.QuestionType);
        BinaryPrimitives.WriteUInt16BigEndian(fields[2..], (ushort)question.QuestionClass);
        buffer.Write(fields);
        buffer.Write([0, 0, 41, 4, 208, 0, 0, probe.RequestDnssec ? (byte)128 : (byte)0, 0, 0, 0]);
        return buffer.ToArray();
    }

    public static DnsReply ParseResponse(byte[] payload, byte[] request, DnsProbe probe)
    {
        if (payload.Length is < HeaderSize or > MaxMessageSize)
            throw new DnsPacketException();

        // Use DnsClient's header reader without handing untrusted compressed names to its record parser.
        var reader = new DnsDatagramReader(new ArraySegment<byte>(payload));
        var id = reader.ReadUInt16NetworkOrder();
        var flags = reader.ReadUInt16NetworkOrder();
        var questions = reader.ReadUInt16NetworkOrder();
        var answers = reader.ReadUInt16NetworkOrder();
        var authority = reader.ReadUInt16NetworkOrder();
        var additional = reader.ReadUInt16NetworkOrder();
        var header = new DnsResponseHeader(id, flags, questions, answers, additional, authority);
        if (id != BinaryPrimitives.ReadUInt16BigEndian(request) ||
            (flags & 0xf840) != 0x8000 || questions != 1 || answers + authority + additional > MaxRecords)
            throw new DnsPacketException();

        var names = new HashSet<int>();
        var offset = HeaderSize;
        var qname = ReadName(payload, ref offset, payload.Length, names);
        EnsureRange(offset, 4, payload.Length);
        if (!qname.Equals(probe.Name.TrimEnd('.'), StringComparison.OrdinalIgnoreCase) ||
            U16(payload, offset) != (ushort)probe.Type || U16(payload, offset + 2) != (ushort)QueryClass.IN)
            throw new DnsPacketException();

        if (header.ResultTruncated)
            throw new DnsPacketException(truncated: true);

        offset += 4;
        var records = new List<Answer>(answers);
        var code = (int)header.ResponseCode;
        int? extendedError = null;
        var hasOpt = false;
        for (var i = 0; i < answers + authority + additional; i++)
        {
            var name = ReadName(payload, ref offset, payload.Length, names);
            EnsureRange(offset, 10, payload.Length);
            var type = U16(payload, offset);
            var recordClass = U16(payload, offset + 2);
            var length = U16(payload, offset + 8);
            var data = offset + 10;
            var end = data + length;
            EnsureRange(data, length, payload.Length);
            string? target = null;
            IPAddress? address = null;

            switch (type)
            {
                case 1:
                case 28:
                    if (length != (type == 1 ? 4 : 16))
                        throw new DnsPacketException();
                    address = new IPAddress(payload.AsSpan(data, length));
                    break;
                case 2:  // NS
                case 5:  // CNAME
                case 12: // PTR
                case 39: // DNAME
                    target = ReadName(payload, ref data, end, names);
                    if (data != end)
                        throw new DnsPacketException();
                    break;
                case 6: // SOA
                    ReadName(payload, ref data, end, names);
                    ReadName(payload, ref data, end, names);
                    if (end - data != 20)
                        throw new DnsPacketException();
                    break;
                case 15: // MX
                case 33: // SRV
                    data += type == 15 ? 2 : 6;
                    ReadName(payload, ref data, end, names);
                    if (data != end)
                        throw new DnsPacketException();
                    break;
                case 16: // TXT
                    while (data < end)
                    {
                        var size = payload[data++];
                        EnsureRange(data, size, end);
                        data += size;
                    }
                    break;
                case 41: // OPT
                    if (hasOpt || name.Length != 0 || i < answers + authority || payload[offset + 5] != 0)
                        throw new DnsPacketException();
                    hasOpt = true;
                    code |= payload[offset + 4] << 4;
                    extendedError = ReadOptions(payload, data, end);
                    break;
                case 46: // RRSIG
                    data += 18;
                    ReadName(payload, ref data, end, names);
                    if (data >= end)
                        throw new DnsPacketException();
                    break;
                case 47: // NSEC
                    ReadName(payload, ref data, end, names);
                    ReadTypeBitmap(payload, data, end);
                    break;
            }

            if (i < answers && recordClass == (ushort)QueryClass.IN)
                records.Add(new(name, type, target, address));
            offset = end;
        }

        if (offset != payload.Length)
            throw new DnsPacketException();

        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { qname };
        var owner = qname;
        for (var hop = 0; ; hop++)
        {
            var aliases = records.Where(record => record.Type == 5 &&
                record.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (aliases.Length == 0)
                break;
            if (aliases.Length != 1 || hop == MaxAliases || aliases[0].Target is not { Length: > 0 } next ||
                !targets.Add(next))
                throw new DnsPacketException();
            owner = next;
        }
        var matched = records.Where(record => record.Type == (ushort)probe.Type &&
            record.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase) && (record.Type != 2 || record.Target is { Length: > 0 }))
            .ToArray();
        var addresses = matched.Select(record => record.Address).OfType<IPAddress>().ToArray();
        return new(code, header.IsAuthenticData, extendedError, matched.Length != 0, addresses);
    }

    private static string ReadName(byte[] payload, ref int offset, int limit, HashSet<int> starts)
    {
        var cursor = offset;
        var name = new StringBuilder();
        var expandedLength = 1;
        var hops = 0;
        while (true)
        {
            EnsureRange(cursor, 1, limit);
            var labelStart = cursor;
            var length = payload[cursor++];
            if (length == 0)
            {
                starts.Add(labelStart);
                if (hops == 0)
                    offset = cursor;
                return name.ToString();
            }
            if ((length & 0xc0) == 0xc0)
            {
                EnsureRange(cursor, 1, limit);
                var target = ((length & 0x3f) << 8) | payload[cursor++];
                if (++hops > MaxPointerHops || target < HeaderSize || target >= labelStart || !starts.Contains(target))
                    throw new DnsPacketException();
                starts.Add(labelStart);
                if (hops == 1)
                    offset = cursor;
                limit = labelStart;
                cursor = target;
                continue;
            }
            EnsureRange(cursor, length, limit);
            expandedLength += length + 1;
            if (length > 63 || expandedLength > 255)
                throw new DnsPacketException();
            starts.Add(labelStart);
            if (name.Length != 0)
                name.Append('.');
            foreach (var value in payload.AsSpan(cursor, length))
            {
                if (value is >= 33 and <= 126 && value is not ((byte)'.' or (byte)'\\'))
                    name.Append((char)value);
                else
                    name.Append('\\').Append(value.ToString("D3", System.Globalization.CultureInfo.InvariantCulture));
            }
            cursor += length;
        }
    }

    private static int? ReadOptions(byte[] payload, int offset, int end)
    {
        int? extended = null;
        while (offset < end)
        {
            EnsureRange(offset, 4, end);
            var type = U16(payload, offset);
            var length = U16(payload, offset + 2);
            offset += 4;
            EnsureRange(offset, length, end);
            if (type == 15)
            {
                if (length < 2)
                    throw new DnsPacketException();
                var code = U16(payload, offset);
                if (extended is null || code is >= 15 and <= 18)
                    extended = code;
            }
            offset += length;
        }
        return extended;
    }

    private static void ReadTypeBitmap(byte[] payload, int offset, int end)
    {
        var previousWindow = -1;
        while (offset < end)
        {
            EnsureRange(offset, 2, end);
            var window = payload[offset++];
            var length = payload[offset++];
            if (window <= previousWindow || length is < 1 or > 32)
                throw new DnsPacketException();
            EnsureRange(offset, length, end);
            offset += length;
            previousWindow = window;
        }
    }

    private static ushort U16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));

    private static void EnsureRange(int offset, int count, int end)
    {
        if (offset < 0 || count < 0 || offset > end - count)
            throw new DnsPacketException();
    }

    private sealed record Answer(string Owner, ushort Type, string? Target, IPAddress? Address);
}
