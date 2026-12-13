using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.SelfUpdate;

internal sealed class PortableUpdateCoordinator(GitHubReleases releases, string? publisherPublicKey,
    string appDirectory, Func<string, bool>? isLegacySetup = null, PortableUpdateSession? session = null)
{
    private readonly Func<string, bool> _isLegacySetup = isLegacySetup ?? SetupInstallation.IsRegistered;
    private readonly PortableUpdateSession _session = session ?? new();

    public PortableUpdateCoordinator(GitHubReleases releases)
        : this(releases, ReleaseTrust.PublisherPublicKey, AppContext.BaseDirectory, SetupInstallation.IsRegistered) { }

    public async Task<string> PrepareAsync(UpdateOffer offer, IProgress<double>? progress, CancellationToken token,
        IProgress<UpdateState>? phase = null, IProgress<UpdateTransfer>? transfer = null, bool startup = false)
    {
        if (!releases.IsConfigured || publisherPublicKey is not { } publisherKey || !offer.HasSignature)
            throw new UpdateException(UpdateState.NotConfigured);
        try { return await _session.RunAsync(() => PrepareCoreAsync(offer, publisherKey, progress, token, phase, transfer, startup)).ConfigureAwait(false); }
        catch (UnauthorizedAccessException ex) when (_session.IsElevated)
        {
            throw new UpdateException(UpdateState.DesktopCannotWrite, ex);
        }
    }

    private async Task<string> PrepareCoreAsync(UpdateOffer offer, string publisherKey, IProgress<double>? progress,
        CancellationToken token, IProgress<UpdateState>? phase, IProgress<UpdateTransfer>? transfer, bool startup)
    {
        if (_isLegacySetup(appDirectory))
        {
            throw new UpdateException(UpdateState.LegacySetupMigrationRequired);
        }
        var root = PortableFileSystem.ResolveRoot(appDirectory);
        using var paths = new PortableFileSystem();
        paths.PinDirectory(root);
        PortableFileSystem.RequireDirectoryCreateAccess(root);
        if (_isLegacySetup(root))
        {
            throw new UpdateException(UpdateState.LegacySetupMigrationRequired);
        }
        var installed = PortablePackage.ReadSignedManifest(root, publisherKey).Files;
        if (startup && WasRolledBack(root, offer, publisherKey, token))
            throw new UpdateException(UpdateState.PreviouslyRolledBack);
        PortablePackage.VerifyFiles(root, installed, token);
        RecoveryDeclaration.VerifyInstalled(root, publisherKey);
        var helperSource = PortablePackage.PayloadPath(root, PortablePackage.Helper);
        var helperDigest = Convert.FromHexString(installed[PortablePackage.Helper]);
        VerifyHelper(helperSource, helperDigest);
        var baseWork = Path.Combine(root, PortablePackage.WorkDirectory);
        PortablePackage.CheckPath(baseWork);
        if (RequiresRecovery(root))
        {
            throw new UpdateException(UpdateState.Failed);
        }

        PruneFinalized(root);
        PortablePackage.RequireSpace(root, offer.Size + new FileInfo(helperSource).Length);
        var work = Path.Combine(baseWork, Guid.NewGuid().ToString("N"));
        PortablePackage.CheckPath(work);
        try
        {
            using var workPaths = new PortableFileSystem();
            workPaths.PinDirectory(work, create: true);
            var zip = Path.Combine(work, "release.zip");
            if (transfer is not null) phase?.Report(UpdateState.Downloading);
            await releases.DownloadAsync(offer, zip, progress, token, phase, transfer).ConfigureAwait(false);
            var signature = zip + ".sig";
            await releases.DownloadSignatureAsync(offer, signature, token).ConfigureAwait(false);
            var preview = Path.Combine(work, "preview");
            using (var input = File.OpenRead(zip))
            using (var proof = File.OpenRead(signature))
            {
                ReleaseTrust.Verify(input, proof, publisherKey);
                PortablePackage.Extract(zip, preview, token);
            }
            var incoming = PortablePackage.ReadSignedManifest(preview, publisherKey);
            PortablePackage.VerifyLayout(preview, offer.Version);
            var previousBytes = installed.Keys.Sum(name => new FileInfo(PortablePackage.PayloadPath(root, name)).Length);
            // F3: reserve room for every new or changed file the swap will install, not only the
            // largest one, so the destructive phase starts only when the peak actually fits.
            var swapBytes = PortableUpdateTransaction.EstimateSwapBytes(installed, incoming.Files, preview);
            PortablePackage.RequireSpace(root, checked(previousBytes + swapBytes + 2 * 1024 * 1024));
            Directory.Delete(preview, recursive: true);
            var runner = Path.Combine(work, PortablePackage.Helper);
            File.Copy(helperSource, runner);
            VerifyHelper(runner, helperDigest);

            token.ThrowIfCancellationRequested();
            return runner;
        }
        catch
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static bool WasRolledBack(string root, UpdateOffer offer, string publisherKey, CancellationToken token)
    {
        var directory = Path.Combine(root, PortablePackage.WorkDirectory);
        PortablePackage.CheckPath(directory);
        if (!Directory.Exists(directory)) return false;
        foreach (var job in Directory.EnumerateDirectories(directory))
        {
            token.ThrowIfCancellationRequested();
            if (!Guid.TryParseExact(Path.GetFileName(job), "N", out _) ||
                !PortableUpdateTransaction.HasMarker(job, PortableUpdateTransaction.RolledBackFile)) continue;
            var incoming = Path.Combine(job, PortableUpdateTransaction.IncomingDirectory);
            try
            {
                var manifest = PortablePackage.ReadSignedManifest(incoming, publisherKey);
                const string app = "WinCoreManager.dll";
                if (!manifest.Files.TryGetValue(app, out var digest)) continue;
                PortablePackage.VerifyFiles(incoming, new Dictionary<string, string> { [app] = digest }, token);
                if (offer.Version.Equals(PortablePackage.ReadBinaryVersion(PortablePackage.PayloadPath(incoming, app)))) return true;
            }
            catch (Exception ex) when (ex is UpdateException or IOException or UnauthorizedAccessException)
            {
                // Only an authenticated candidate version is evidence of a previous rollback.
            }
        }
        return false;
    }

    internal async Task<UpdateParentHandoff> LaunchAsync(string runner, UpdateVersion version, CancellationToken cancellationToken)
    {
        if (ReleaseTrust.PublisherPublicKey is not { } publisherKey ||
            !GitHubReleases.OfficialIdentityConfigured)
        {
            throw new UpdateException(UpdateState.NotConfigured);
        }

        using var token = _session.Open();
        using var pins = new PortableFileSystem();
        using var pinned = PortableUpdateSession.Run(token,
            () => PinVerifiedRunner(AppContext.BaseDirectory, runner, publisherKey, pins));
        var work = Path.GetDirectoryName(runner)!;
        using var main = Process.GetCurrentProcess();
        var start = new ProcessStartInfo(runner) { UseShellExecute = false, WorkingDirectory = work };
        start.ArgumentList.Add(version.ToString());
        start.ArgumentList.Add(main.Id.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(main.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
        var nonce = Guid.NewGuid();
        start.ArgumentList.Add(nonce.ToString("N"));
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (token is null)
            {
                if (Environment.IsPrivilegedProcess) throw new UpdateException(UpdateState.DesktopSessionUnavailable);
                using var standardHelper = Process.Start(start) ?? throw new UpdateException(UpdateState.HelperStartFailed);
                // The parent stays alive until the helper proves it opened the correct process.
                return await UpdateParentHandoff.ConnectAsync(nonce, standardHelper, cancellationToken).ConfigureAwait(false);
            }

            // The version, PID, ticks and nonce use only characters safe as unquoted arguments.
            using var helper = WindowsSessionCapabilities.LaunchStandardProcess(token, runner,
                string.Join(' ', start.ArgumentList), work);
            // Open the same-user pipe at the helper's privilege level. Its client PID is still this process.
            return await WindowsIdentity.RunImpersonatedAsync(token,
                () => UpdateParentHandoff.ConnectAsync(nonce, helper, cancellationToken)).ConfigureAwait(false);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode != 1223)
        {
            throw new UpdateException(UpdateState.HelperStartFailed, ex);
        }
    }

    internal static FileStream PinVerifiedRunner(string appDirectory, string runner, string publisherKey, PortableFileSystem pins)
    {
        var root = PortableFileSystem.ResolveRoot(appDirectory);
        if (SetupInstallation.IsRegistered(root))
        {
            throw new UpdateException(UpdateState.LegacySetupMigrationRequired);
        }
        var work = Path.GetDirectoryName(runner);
        if (work is null || !Guid.TryParseExact(Path.GetFileName(work), "N", out _) ||
            !string.Equals(Path.GetDirectoryName(work), Path.Combine(root, PortablePackage.WorkDirectory), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileName(runner), PortablePackage.Helper, StringComparison.Ordinal))
            throw new UpdateException(UpdateState.VerificationFailed);

        pins.PinDirectory(work);
        var installed = PortablePackage.ReadSignedManifest(root, publisherKey);
        var pinned = PortableFileSystem.OpenRead(PortablePackage.PayloadPath(work, PortablePackage.Helper));
        try
        {
            VerifyHelper(pinned, Convert.FromHexString(installed.Files[PortablePackage.Helper]));
            return pinned;
        }
        catch { pinned.Dispose(); throw; }
    }

    internal void Discard(string runner)
    {
        using var token = _session.Open();
        PortableUpdateSession.Run(token, () => { DiscardCore(runner); return true; });
    }

    private static void DiscardCore(string runner)
    {
        var work = Path.GetDirectoryName(runner)!;
        PortablePackage.CheckPath(work);
        if (Path.GetFileName(runner) == PortablePackage.Helper && Guid.TryParseExact(Path.GetFileName(work), "N", out _) &&
            !File.Exists(Path.Combine(work, PortableUpdateTransaction.PendingFile)))
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private static void VerifyHelper(string path, byte[] digest)
    {
        using var helper = PortableFileSystem.OpenRead(path);
        VerifyHelper(helper, digest);
    }

    private static void VerifyHelper(Stream helper, byte[] digest)
    {
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(helper), digest))
        {
            throw new UpdateException(UpdateState.VerificationFailed);
        }
    }

    public static bool RequiresRecovery(string root, bool includeRootAncestors = true)
        => FindPending(root, includeRootAncestors).Count > 0;

    public static IReadOnlyList<string> FindPending(string root, bool includeRootAncestors = true)
        => PortableUpdateTransaction.FindPending(root, includeRootAncestors ? null : root);

    internal static void PruneFinalized(string root)
    {
        var baseWork = Path.Combine(root, PortablePackage.WorkDirectory);
        PortablePackage.CheckPath(baseWork);
        if (!Directory.Exists(baseWork)) return;
        foreach (var work in Directory.EnumerateDirectories(baseWork))
        {
            if (!Guid.TryParseExact(Path.GetFileName(work), "N", out _)) continue;
            try { PruneJob(work); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or UpdateException) { }
        }
    }

    private static void PruneJob(string work)
    {
        if (PortableUpdateTransaction.HasMarker(work, PortableUpdateTransaction.PendingFile)) return;
        var complete = PortableUpdateTransaction.HasMarker(work, PortableUpdateTransaction.CompleteFile);
        var rolledBack = PortableUpdateTransaction.HasMarker(work, PortableUpdateTransaction.RolledBackFile);
        if (complete && rolledBack) return;
        var marker = complete ? PortableUpdateTransaction.CompleteFile
            : rolledBack ? PortableUpdateTransaction.RolledBackFile : null;
        // F4: a job without a final marker and without a backup directory never reached the
        // destructive phase (the backup is written and verified before the pending marker), so its
        // download and staging leftovers are reclaimable once the same validation passes. Jobs with
        // backup evidence but no marker are kept for manual inspection.
        var abandoned = marker is null && !Directory.Exists(Path.Combine(work, PortableUpdateTransaction.BackupDirectory));
        if (marker is null && !abandoned) return;

        var files = new List<string>();
        var manifests = new List<string>();
        var subdirectories = new List<string>();
        using (var pins = new WindowsStartupFileMove.DirectoryPins())
        {
            pins.Pin(work);
            foreach (var entry in new DirectoryInfo(work).EnumerateFileSystemInfos())
            {
                PortablePackage.CheckPath(entry.FullName);
                if (entry is DirectoryInfo directory)
                {
                    if (directory.Name is not (PortableUpdateTransaction.IncomingDirectory or PortableUpdateTransaction.BackupDirectory) || (abandoned && directory.Name == PortableUpdateTransaction.BackupDirectory)) return;
                    pins.Pin(directory.FullName);
                    subdirectories.Add(directory.FullName);
                    var manifest = Path.Combine(directory.FullName, PortablePackage.Manifest);
                    var expected = File.Exists(manifest) ? PortablePackage.ReadManifest(directory.FullName) : [];
                    if (File.Exists(manifest)) manifests.Add(manifest);
                    foreach (var payload in directory.EnumerateFileSystemInfos())
                    {
                        PortablePackage.CheckPath(payload.FullName);
                        if (payload is DirectoryInfo child)
                        {
                            if (child.Name is not ("en" or "en-US" or "es" or "es-ES" or "Licencas" or "SensorHost")) return;
                            pins.Pin(child.FullName);
                            subdirectories.Add(child.FullName);
                            foreach (var item in child.EnumerateFileSystemInfos())
                            {
                                if (item is not FileInfo || !expected.ContainsKey(child.Name + "/" + item.Name)) return;
                                PortablePackage.CheckPath(item.FullName);
                                files.Add(item.FullName);
                            }
                        }
                        else if (payload.Name != PortablePackage.Manifest)
                        {
                            if (payload.Name != PortablePackage.ManifestSignature && !expected.ContainsKey(payload.Name)) return;
                            files.Add(payload.FullName);
                        }
                    }
                }
                else if (entry.Name != marker)
                {
                    if (entry.Name is not (PortablePackage.Helper or "release.zip" or "release.zip.sig" or RecoveryAuthorization.FileName) &&
                        !IsTransientJobFile(entry.Name)) return;
                    files.Add(entry.FullName);
                }
            }

            foreach (var file in files) File.Delete(file);
            foreach (var manifest in manifests) File.Delete(manifest);
        }

        foreach (var directory in subdirectories.AsEnumerable().Reverse())
        {
            PortablePackage.CheckPath(directory);
            Directory.Delete(directory);
        }
        using (var pins = new WindowsStartupFileMove.DirectoryPins())
        {
            pins.Pin(work);
            if (marker is not null &&
                Directory.EnumerateFileSystemEntries(work).SingleOrDefault() == Path.Combine(work, marker))
            {
                File.Delete(Path.Combine(work, marker));
            }
        }
        PortablePackage.CheckPath(work);
        Directory.Delete(work);
    }

    private static bool IsTransientJobFile(string name)
    {
        if (name.StartsWith("swap-", StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal))
            return Guid.TryParseExact(name.AsSpan(5, name.Length - 9), "N", out _);
        foreach (var prefix in new[] { "preserved-previous-", "preserved-incoming-", "preserved-main-", "preserved-damaged-binary-" })
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".bin", StringComparison.Ordinal))
                return Guid.TryParseExact(name.AsSpan(prefix.Length, name.Length - prefix.Length - 4), "N", out _);
        }
        return false;
    }
}
