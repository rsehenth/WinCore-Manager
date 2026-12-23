using System.IO;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>Read-only identity checks shared by the catalog, detection and the file transaction.</summary>
internal static class GameFiles
{
    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(value =>
    {
        var crc = (uint)value;
        for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        return crc;
    }).ToArray();

    // CRC-32 only names known PhysX builds, as upstream does. Ownership and integrity always use SHA-256.
    internal static uint Crc32(string path)
    {
        using var stream = OpenShared(path);
        var buffer = new byte[1 << 16];
        var crc = 0xFFFFFFFFu;
        int read;
        while ((read = stream.Read(buffer)) > 0)
            for (var i = 0; i < read; i++) crc = CrcTable[(crc ^ buffer[i]) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    /// <summary>Upper-case SHA-256, or null when the file does not exist. Any other failure throws.</summary>
    internal static string? Sha256(string path)
    {
        try
        {
            using var stream = OpenShared(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    /// <summary>Every supported game is a 32-bit program; a remaster that reuses the name is 64-bit. Null when the file cannot be parsed.</summary>
    internal static bool? IsX86(string executable)
    {
        try
        {
            using var reader = new PEReader(OpenShared(executable));
            return reader.PEHeaders.CoffHeader.Machine == Machine.I386;
        }
        catch (BadImageFormatException) { return null; }
    }

    internal static bool Contains(string path, ReadOnlySpan<byte> marker)
    {
        using var stream = OpenShared(path);
        // Loaders are at most a few MB; anything larger is not one of them.
        if (stream.Length > 16 * 1024 * 1024) return false;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes.AsSpan().IndexOf(marker) >= 0;
    }

    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}
