using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace WinCoreManager.Services.SelfUpdate;

// S4: Recovery/WinCoreManager.Recover.exe stays outside the managed manifest across updates, so it carries its own
// publisher-signed declaration. A verifier that is already trusted (the app or helper, both pinned by the signed
// manifest, or the release verifier) rebuilds the only acceptable text from the file's actual digest, its own recovery
// contract and its own key, then checks the P-256 signature. The recoverer never vouches for itself.
internal static class RecoveryDeclaration
{
    public const string FileName = "WinCoreManager.Recover.declaration";
    public const string SignatureName = FileName + ".sig";
    // Journal, backup and receipt format the fixed recoverer must understand. A change needs a recovery migration;
    // until then a verifier with another contract refuses to start an update.
    internal const int Contract = 1;
    internal const int MaximumBytes = 1024;
    private const int MaximumExecutableBytes = 32 * 1024 * 1024;

    internal static string Expected(string executableDigest, string publisherKey, int contract = Contract) =>
        "wincore-recovery-declaration/1\n" +
        $"executable={PortablePackage.RecoveryDirectory}/{PortablePackage.RecoveryHelper}\n" +
        $"sha256={executableDigest.ToUpperInvariant()}\n" +
        $"recovery-contract={contract}\n" +
        $"publisher-key-sha256={Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(publisherKey)))}\n";

    internal static void VerifyInstalled(string root, string publisherKey)
    {
        var directory = Path.Combine(root, PortablePackage.RecoveryDirectory);
        var executable = Path.Combine(directory, PortablePackage.RecoveryHelper);
        var declaration = Path.Combine(directory, FileName);
        var signature = Path.Combine(directory, SignatureName);
        try
        {
            PortablePackage.VerifyExecutable(executable);
            PortablePackage.CheckPath(declaration);
            PortablePackage.CheckPath(signature);
            // Held without write sharing while hashing, so the bytes checked are the bytes on disk.
            using var image = PortableFileSystem.OpenRead(executable);
            using var text = PortableFileSystem.OpenRead(declaration);
            using var proof = PortableFileSystem.OpenRead(signature);
            Verify(text, proof, image, publisherKey);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or BadImageFormatException)
        {
            throw new UpdateException(UpdateState.VerificationFailed, ex);
        }
    }

    internal static bool IsTrusted(string root, string? publisherKey)
    {
        if (publisherKey is null) return false;
        try
        {
            VerifyInstalled(root, publisherKey);
            return true;
        }
        catch (Exception ex) when (ex is UpdateException or IOException or UnauthorizedAccessException) { return false; }
    }

    // Release verification: the same proof read from the authenticated ZIP before anything is extracted.
    internal static void VerifyArchive(ZipArchive archive, string publisherKey)
    {
        using var text = Read(archive, FileName, MaximumBytes);
        using var proof = Read(archive, SignatureName, ReleaseTrust.SignatureSize);
        using var image = Read(archive, PortablePackage.RecoveryHelper, MaximumExecutableBytes);
        Verify(text, proof, image, publisherKey);
    }

    internal static void Verify(Stream declaration, Stream signature, Stream executable, string publisherKey)
    {
        if (declaration.Length is <= 0 or > MaximumBytes || executable.Length is <= 0 or > MaximumExecutableBytes)
            throw new UpdateException(UpdateState.VerificationFailed);
        ReleaseTrust.Verify(declaration, signature, publisherKey);
        declaration.Position = 0;
        var actual = new byte[declaration.Length];
        declaration.ReadExactly(actual);
        var expected = Encoding.ASCII.GetBytes(Expected(Convert.ToHexString(SHA256.HashData(executable)), publisherKey));
        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            throw new UpdateException(UpdateState.VerificationFailed);
    }

    private static MemoryStream Read(ZipArchive archive, string name, long maximum)
    {
        var path = $"{PortablePackage.RecoveryDirectory}/{name}";
        var entry = archive.GetEntry("WinCoreManager/" + path) ?? archive.GetEntry(path);
        if (entry is null || entry.Length is <= 0 || entry.Length > maximum)
            throw new UpdateException(UpdateState.VerificationFailed);
        var copy = new MemoryStream((int)entry.Length);
        using (var input = entry.Open()) input.CopyTo(copy);
        if (copy.Length != entry.Length) throw new UpdateException(UpdateState.VerificationFailed);
        copy.Position = 0;
        return copy;
    }
}
