using System.IO;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.Uninstaller;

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

    /// <summary>Writes the whole document beside the target, flushes it and swaps it in, so a power cut leaves the old or the new file.</summary>
    internal static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                System.Text.Json.JsonSerializer.Serialize(stream, value, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Opens a file for a copy, or creates one, and never goes through a link in its last part.</summary>
    internal static FileStream OpenNoFollow(string path, bool create)
    {
        if (create) File.Delete(path);
        var handle = CreateFileW(path, create ? 0x40000000u : 0x80000000u, create ? 0u : 1u, 0, create ? 1u : 3u, 0x00200000, 0); // FILE_FLAG_OPEN_REPARSE_POINT
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            if (error == 5) throw new UnauthorizedAccessException();
            throw new IOException(new System.ComponentModel.Win32Exception(error).Message, unchecked((int)0x80070000) | error);
        }
        if (!File.GetAttributes(handle).HasFlag(FileAttributes.ReparsePoint)) return new(handle, create ? FileAccess.Write : FileAccess.Read);
        handle.Dispose();
        throw new GamingBoostException("GamingBoost.Error.Link");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}

/// <summary>
/// Used while writing with administrator rights. Every folder from the drive down to the ones being written stays open without
/// sharing deletion: Windows then refuses to rename, delete or replace any of them, so a checked path keeps meaning the same folder.
/// </summary>
internal sealed class FolderGuard : IDisposable
{
    private readonly List<SafeFileHandle> _held = [];
    private readonly int _ancestors;

    internal FolderGuard(string directory)
    {
        // The real folder, with links and short names resolved once. Nothing is written through the original spelling.
        Root = ResidueFileGuard.ResolveLocalDirectory(directory) ?? throw new GamingBoostException("GamingBoost.Error.Link");
        try
        {
            var chain = new Stack<string>();
            for (var part = Root; Path.GetDirectoryName(part) is { } parent; part = parent) chain.Push(part);
            foreach (var part in chain) Hold(part);
        }
        catch { Dispose(); throw; }
        _ancestors = _held.Count;
    }

    internal string Root { get; }

    internal void Hold(string folder)
    {
        var handle = ResidueFileGuard.OpenForSecurity(folder, pin: true);
        _held.Add(handle);
        // Checked after the folder is held, so the answer cannot change any more.
        if (handle.IsInvalid || !ResidueFileGuard.IsPlainDirectory(folder)) throw new GamingBoostException("GamingBoost.Error.Link");
    }

    /// <summary>Lets go of the folders WinCore creates, so they can be removed. The game folder stays held.</summary>
    internal void ReleaseSubfolders()
    {
        foreach (var handle in _held.Skip(_ancestors)) handle.Dispose();
        _held.RemoveRange(_ancestors, _held.Count - _ancestors);
    }

    public void Dispose()
    {
        foreach (var handle in _held) handle.Dispose();
        _held.Clear();
    }
}
