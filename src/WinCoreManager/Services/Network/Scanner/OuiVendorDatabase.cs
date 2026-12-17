using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Scanner;

/// <summary>
/// Base OUI local e substituível. Aceita prefixos MA-L (24 bits), MA-M (28 bits) e MA-S (36 bits)
/// no formato TSV "prefixo&lt;TAB&gt;fabricante". A versão distribuída inclui a base pública do IEEE.
/// </summary>
internal sealed class OuiVendorDatabase
{
    private readonly Lazy<OuiVendorDatabase>? _lazy;
    private readonly Dictionary<ulong, string> _maS; // 36 bits
    private readonly Dictionary<ulong, string> _maM; // 28 bits
    private readonly Dictionary<ulong, string> _maL; // 24 bits

    private OuiVendorDatabase()
    {
        _maS = new();
        _maM = new();
        _maL = new();
    }

    private OuiVendorDatabase(Lazy<OuiVendorDatabase> lazy)
    {
        _lazy = lazy;
        _maS = [];
        _maM = [];
        _maL = [];
    }

    internal bool IsLoaded => _lazy is null || _lazy.IsValueCreated;
    public int Count => _lazy is not null ? _lazy.Value.Count : _maL.Count + _maM.Count + _maS.Count;

    public static OuiVendorDatabase CreateEmpty() => new();

    private static readonly Lazy<OuiVendorDatabase> Embedded = new(() =>
    {
        using var resource = typeof(OuiVendorDatabase).Assembly
            .GetManifestResourceStream("WinCoreManager.Network.ieee-oui.tsv.br")
            ?? throw new InvalidDataException("Embedded IEEE registry missing.");
        using var compressed = new BrotliStream(resource, CompressionMode.Decompress);
        return Parse(compressed);
    });

    // Defer decompressing and indexing the 52k-entry IEEE OUI registry until the first actual lookup.
    public static OuiVendorDatabase CreateDefault() => new(Embedded);

    public static OuiVendorDatabase Parse(TextReader reader)
    {
        var database = new OuiVendorDatabase();
        var pool = new Dictionary<string, string>(StringComparer.Ordinal);
        string? line;
        while ((line = reader.ReadLine()) is not null) database.AddLine(line, pool);
        database.Trim();
        return database;
    }

    public static OuiVendorDatabase Parse(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return Parse(reader);
    }

    public static OuiVendorDatabase Parse(IEnumerable<string> lines)
    {
        var database = new OuiVendorDatabase();
        var pool = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines) database.AddLine(line, pool);
        database.Trim();
        return database;
    }

    private void Trim()
    {
        _maL.TrimExcess();
        _maM.TrimExcess();
        _maS.TrimExcess();
    }

    private void AddLine(string line, Dictionary<string, string> pool)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var trimmed = line.Trim();
        if (trimmed.StartsWith('#')) return;
        var columns = trimmed.Split('\t');
        if (columns.Length < 2) return;
        var prefix = NormalizePrefix(columns[0]);
        if (prefix is not { } parsed) return;
        var vendor = columns.Length >= 3 && !string.IsNullOrWhiteSpace(columns[2]) ? columns[2].Trim() : columns[1].Trim();
        vendor = Sanitize(vendor);
        if (vendor.Length == 0) return;
        if (pool.TryGetValue(vendor, out var existing)) vendor = existing;
        else pool.Add(vendor, vendor);

        switch (parsed.Bits)
        {
            case 24:
                _maL[parsed.Value] = vendor;
                break;
            case 28:
                _maM[parsed.Value] = vendor;
                break;
            case 36:
                _maS[parsed.Value] = vendor;
                break;
        }
    }

    private static (int Bits, ulong Value)? NormalizePrefix(string text)
    {
        var value = text.Trim();
        var slash = value.IndexOf('/');
        if (slash >= 0) value = value[..slash];
        var builder = new StringBuilder(9);
        foreach (var character in value)
        {
            if (character is ':' or '-' or '.') continue;
            if (!Uri.IsHexDigit(character)) return null;
            builder.Append(char.ToUpperInvariant(character));
        }
        var bits = builder.Length * 4;
        if (bits is not (24 or 28 or 36)) return null;
        if (!ulong.TryParse(builder.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
            return null;
        return (bits, parsed);
    }

    public string? Lookup(ReadOnlySpan<byte> mac)
    {
        if (_lazy is not null) return _lazy.Value.Lookup(mac);
        if (mac.Length != 6 || (mac[0] & 3) != 0) return null;

        ulong value = 0;
        for (var index = 0; index < 6; index++) value = (value << 8) | mac[index];
        if (_maS.TryGetValue(value >> 12, out var maS)) return maS;
        if (_maM.TryGetValue(value >> 20, out var maM)) return maM;
        if (_maL.TryGetValue(value >> 24, out var maL)) return maL;
        return null;
    }

    private static string Sanitize(string value)
    {
        var builder = new StringBuilder(Math.Min(value.Length, 160));
        foreach (var character in value)
        {
            if (char.IsControl(character)) continue;
            if (builder.Length >= 160) break;
            builder.Append(character);
        }
        return builder.ToString().Trim();
    }
}
