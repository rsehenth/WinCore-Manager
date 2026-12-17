using System.Diagnostics;
using System.IO;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.SelfUpdate;

internal sealed class InstalledUpdate(string path, PortableFileSystem fileSystem, FileStream installer) : IDisposable
{
    private bool _launched;

    // Tests observe the elevation request and answer it; production always uses ShellExecute.
    internal static Func<ProcessStartInfo, Process?> StartProcess { get; set; } = Process.Start;

    internal static async Task<InstalledUpdate> PrepareAsync(GitHubReleases releases, UpdateOffer offer,
        string directory, string publisherKey, IProgress<double>? progress, IProgress<UpdateState> phase,
        CancellationToken token, IProgress<UpdateTransfer>? transfer = null)
    {
        if (offer.Distribution != DistributionKind.Installed || !offer.HasSignature)
            throw new UpdateException(UpdateState.VerificationFailed);

        var proofs = await releases.DownloadDistributionProofAsync(offer, token).ConfigureAwait(false);
        using var metadata = new MemoryStream(proofs.Manifest, writable: false);
        using var metadataSignature = new MemoryStream(proofs.ManifestSignature, writable: false);
        DistributionManifest.Verify(metadata, metadataSignature, publisherKey, offer.Version, null, offer.Digest);

        var files = new PortableFileSystem();
        string? stage = null;
        FileStream? pinned = null;
        try
        {
            files.PinDirectory(directory, create: true);
            foreach (var old in Directory.EnumerateFiles(directory, "*.exe"))
            {
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(old), "N", out _) &&
                    File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1))
                    TryDelete(old);
            }

            stage = Path.Combine(directory, $"{Guid.NewGuid():N}.exe");
            await releases.DownloadAsync(offer, stage, progress, token, phase, transfer).ConfigureAwait(false);
            pinned = PortableFileSystem.OpenRead(stage);
            using var signature = new MemoryStream(proofs.AssetSignature, writable: false);
            ReleaseTrust.Verify(pinned, signature, publisherKey);
            if (!DistributionManifest.Digest(pinned).Equals(offer.Digest, StringComparison.OrdinalIgnoreCase) ||
                pinned.ReadByte() != 'M' || pinned.ReadByte() != 'Z')
                throw new UpdateException(UpdateState.VerificationFailed);
            token.ThrowIfCancellationRequested();
            return new InstalledUpdate(stage, files, pinned);
        }
        catch
        {
            pinned?.Dispose();
            if (stage is not null) TryDelete(stage);
            files.Dispose();
            throw;
        }
    }

    internal void Launch()
    {
        var language = LocalizationService.Current.CultureName switch
        {
            LocalizationService.Portuguese => "ptbr",
            LocalizationService.Spanish => "es",
            _ => "en",
        };
        // The original, verified image and all its parent directories stay pinned through ShellExecute.
        using var process = StartProcess(new ProcessStartInfo(path)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System),
            Arguments = $"/WINCOREUPDATE /NORESTART /LANG={language}"
        });
        if (process is null) throw new UpdateException(UpdateState.HelperStartFailed);
        _launched = true;
    }

    public void Dispose()
    {
        installer.Dispose();
        if (!_launched) TryDelete(path);
        fileSystem.Dispose();
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
