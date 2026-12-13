using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WinCoreManager.Services.SelfUpdate;

internal enum DistributionKind { Portable, Installed }

internal static partial class DistributionManifest
{
    internal const int MaxBytes = 2048;

    internal static string AssetName(UpdateVersion version, DistributionKind kind) =>
        $"WinCoreManager-{version}-win-x64-" + (kind == DistributionKind.Installed ? "setup.exe" : "portable.zip");

    internal static string FileName(UpdateVersion version) => $"WinCoreManager-{version}-win-x64-distribution.txt";

    internal static void Verify(Stream manifest, Stream? signature, string? publisherKey, UpdateVersion version,
        string? expectedCommit, string setupDigest, string? portableDigest = null, string? sourceDigest = null)
    {
        if (manifest.Length is <= 0 or > MaxBytes) throw new UpdateException(UpdateState.VerificationFailed);
        if (signature is not null)
        {
            ReleaseTrust.Verify(manifest, signature, publisherKey);
            manifest.Position = 0;
        }

        var bytes = new byte[(int)manifest.Length];
        manifest.ReadExactly(bytes);
        var lines = Encoding.ASCII.GetString(bytes).Split('\n');
        if (lines is not ["wincore-distribution/1", var declared, var commit, var setup, var portable, var source, ""] ||
            declared != $"version={version}" || !CommitPattern().IsMatch(commit) ||
            (signature is not null && expectedCommit is null && commit.EndsWith("-dirty", StringComparison.Ordinal)) ||
            (expectedCommit is not null && commit != $"commit={expectedCommit}") ||
            !MatchesAsset(setup, AssetName(version, DistributionKind.Installed), setupDigest) ||
            !MatchesAsset(portable, AssetName(version, DistributionKind.Portable), portableDigest) ||
            !MatchesAsset(source, $"WinCoreManager-{version}-source.zip", sourceDigest))
            throw new UpdateException(UpdateState.VerificationFailed);
    }

    internal static string Digest(Stream stream)
    {
        stream.Position = 0;
        var digest = Convert.ToHexStringLower(SHA256.HashData(stream));
        stream.Position = 0;
        return digest;
    }

    private static bool MatchesAsset(string line, string name, string? digest) =>
        line.Length == 66 + name.Length && line[64..] == "  " + name && HashPattern().IsMatch(line[..64]) &&
        (digest is null || line[..64].Equals(digest, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\Acommit=[0-9a-f]{40}(?:-dirty)?\z")]
    private static partial Regex CommitPattern();

    [GeneratedRegex(@"\A[0-9a-f]{64}\z")]
    private static partial Regex HashPattern();
}
