using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.SelfUpdate;

internal enum SetupHandoff { Elevated, Exited, TimedOut }

internal sealed class InstalledUpdate(string path, PortableFileSystem fileSystem, FileStream installer) : IDisposable
{
    private bool _launched;

    /// <summary>Elevated Setup creates this event (see WinCoreManager.iss) once it holds administrative rights.</summary>
    internal static string SignalName(Guid id) => $@"Local\WinCoreManager.UpdateSetup.{id:N}";

    internal static async Task<InstalledUpdate> PrepareAsync(GitHubReleases releases, UpdateOffer offer,
        string directory, string publisherKey, IProgress<double>? progress, IProgress<UpdateState> phase,
        CancellationToken token)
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
            await releases.DownloadAsync(offer, stage, progress, token, phase).ConfigureAwait(false);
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

    /// <summary>
    /// Starts Setup without elevation and keeps this instance open until Setup reports that it is elevated. A refused or
    /// failed UAC prompt ends Setup first, so the application stays open instead of closing for an update that never starts.
    /// </summary>
    internal async Task<bool> LaunchAsync(TimeSpan timeout, CancellationToken token)
    {
        var id = Guid.NewGuid();
        using var setup = Launch(id);
        var outcome = await WaitForElevationAsync(() => SignalExists(SignalName(id)), () => setup.HasExited,
            timeout, TimeSpan.FromMilliseconds(250), token).ConfigureAwait(false);
        // A timed-out Setup may still be waiting on UAC: keep its image instead of deleting a file in use.
        _launched = outcome != SetupHandoff.Exited;
        return outcome == SetupHandoff.Elevated;
    }

    internal static async Task<SetupHandoff> WaitForElevationAsync(Func<bool> elevated, Func<bool> exited, TimeSpan timeout,
        TimeSpan poll, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            if (elevated()) return SetupHandoff.Elevated;
            if (exited()) return elevated() ? SetupHandoff.Elevated : SetupHandoff.Exited;
            if (clock.Elapsed >= timeout) return SetupHandoff.TimedOut;
            await Task.Delay(poll, token).ConfigureAwait(false);
        }
    }

    internal static bool SignalExists(string name)
    {
        using var signal = OpenEventW(Synchronize, false, name);
        // Administrator Protection elevates into another account: the event then exists but denies this user.
        return !signal.IsInvalid || Marshal.GetLastWin32Error() == 5;
    }

    private Process Launch(Guid id)
    {
        var language = LocalizationService.Current.CultureName switch
        {
            LocalizationService.Portuguese => "ptbr",
            LocalizationService.Spanish => "es",
            _ => "en",
        };
        // The original, verified image and all its parent directories stay pinned until Setup reports elevation.
        // No "runas": Setup elevates itself, so it keeps the standard token that asked for the update and can
        // reopen the app with it (Inno's original-user credentials are lost when Setup starts elevated).
        using var process = Process.Start(new ProcessStartInfo(path)
        {
            UseShellExecute = true,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System),
            Arguments = LaunchArguments(language, id)
        });
        return process ?? throw new UpdateException(UpdateState.HelperStartFailed);
    }

    internal static string LaunchArguments(string language, Guid id) =>
        $"/SILENT /NORESTART /WINCOREUPDATE /WINCOREUPDATEID={id:N} /LANG={language}";

    private const uint Synchronize = 0x00100000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern Microsoft.Win32.SafeHandles.SafeWaitHandle OpenEventW(uint access, bool inherit, string name);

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
