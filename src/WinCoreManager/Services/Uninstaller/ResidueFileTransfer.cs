using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>Verified transfer for ordinary NTFS files. The original descriptor stays in the private journal.</summary>
internal static class ResidueFileTransfer
{
    private const FileAttributes Supported = FileAttributes.Normal | FileAttributes.Archive |
        FileAttributes.Hidden | FileAttributes.NotContentIndexed;
    private const AccessControlSections Security = AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access;

    internal sealed record Metadata(FileAttributes Attributes, DateTime CreationUtc, DateTime LastWriteUtc,
        DateTime LastAccessUtc, byte[] Descriptor);

    internal static Metadata CaptureMetadata(string path, bool ordinaryOnly = true)
    {
        var info = new FileInfo(path);
        if (ordinaryOnly && (info.Attributes & ~Supported) != 0)
            throw new IOException(LocalizationService.Source("Uninstaller.Selective.TransferAttributes"));
        return new(info.Attributes, info.CreationTimeUtc, info.LastWriteTimeUtc, info.LastAccessTimeUtc,
            info.GetAccessControl(Security).GetSecurityDescriptorBinaryForm());
    }

    internal static bool MatchesMetadata(string path, Metadata expected) =>
        MatchesMetadata(CaptureMetadata(path, ordinaryOnly: false), expected);

    internal static bool MatchesMetadata(Metadata actual, Metadata expected, bool includeDescriptor = true) =>
        actual.Attributes == expected.Attributes && actual.CreationUtc == expected.CreationUtc &&
        actual.LastWriteUtc == expected.LastWriteUtc && (!includeDescriptor || actual.Descriptor.SequenceEqual(expected.Descriptor));

    internal static void ApplyMetadata(string path, Metadata metadata, bool descriptorOnly = false)
    {
        var info = new FileInfo(path);
        if (!info.GetAccessControl(Security).GetSecurityDescriptorBinaryForm().SequenceEqual(metadata.Descriptor))
        {
            var descriptor = new FileSecurity();
            descriptor.SetSecurityDescriptorBinaryForm(metadata.Descriptor, Security);
            info.SetAccessControl(descriptor);
        }
        if (!descriptorOnly)
        {
            info.Attributes = metadata.Attributes;
            info.CreationTimeUtc = metadata.CreationUtc;
            info.LastWriteTimeUtc = metadata.LastWriteUtc;
            info.LastAccessTimeUtc = metadata.LastAccessUtc;
        }
        if (!MatchesMetadata(path, metadata))
            throw new IOException(LocalizationService.Source("Uninstaller.Selective.TransferAttributes"));
    }

    private static FileStream CreateStagingFile(string path, byte[]? descriptor)
    {
        if (descriptor is null) return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        var security = new FileSecurity();
        security.SetSecurityDescriptorBinaryForm(descriptor, Security);
        return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.Read,
            bufferSize: 4096, FileOptions.None, security);
    }

    internal static string Digest(string source, CancellationToken token, string? newFile = null,
        Action? afterWrite = null, byte[]? stagingDescriptor = null)
    {
        // CreateNew on the primary stream establishes ownership of the staging name.
        FileStream? primary = null;
        var completed = false;
        try
        {
            primary = newFile is null ? null : CreateStagingFile(newFile, stagingDescriptor);
            using var manifest = new MemoryStream();
            using var writer = new BinaryWriter(manifest, Encoding.UTF8);
            var streams = ResidueRecoveryIntegrity.ListStreams(source).OrderBy(entry => entry.Name, StringComparer.Ordinal).ToArray();
            if (streams.Length == 0 || streams[0].Name != "::$DATA") throw new IOException();
            long total = 0;
            var buffer = new byte[128 * 1024];
            foreach (var (name, length) in streams)
            {
                token.ThrowIfCancellationRequested();
                if (length < 0 || length > ResidueRecoveryIntegrity.MaximumBytes - total) throw new IOException();
                total += length;
                var suffix = name == "::$DATA" ? "" : name;
                using var input = File.Open(source + suffix, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var alternate = newFile is not null && suffix.Length != 0
                    ? File.Open(newFile + suffix, FileMode.CreateNew, FileAccess.Write, FileShare.None) : null;
                var output = suffix.Length == 0 ? primary : alternate;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long remaining = length;
                while (remaining > 0)
                {
                    token.ThrowIfCancellationRequested();
                    var chunk = buffer.AsSpan(0, (int)Math.Min(buffer.Length, remaining));
                    input.ReadExactly(chunk);
                    hash.AppendData(chunk);
                    output?.Write(chunk);
                    if (output is not null) afterWrite?.Invoke();
                    remaining -= chunk.Length;
                }
                if (input.ReadByte() != -1) throw new IOException();
                output?.Flush(flushToDisk: true);
                writer.Write(name);
                writer.Write(length);
                writer.Write(hash.GetHashAndReset());
            }
            completed = true;
            return Convert.ToHexString(SHA256.HashData(manifest.GetBuffer().AsSpan(0, (int)manifest.Length)));
        }
        finally
        {
            primary?.Dispose();
            // Delete only the staging file that this call created.
            if (!completed && newFile is not null && primary is not null)
            {
                try { File.Delete(newFile); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
