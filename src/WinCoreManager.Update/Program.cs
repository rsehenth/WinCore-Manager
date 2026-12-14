using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Resources;
using System.Text.Json;
using WinCoreManager.Services.SelfUpdate;

internal static partial class Program
{
    private static int Main(string[] args)
    {
        var executable = Path.GetFileName(Environment.ProcessPath);
        if (string.Equals(executable, PortablePackage.RecoveryHelper, StringComparison.OrdinalIgnoreCase))
            return RecoveryEntry.Run(args, EnsureNoApplicationProcess, Notify);
        if (string.Equals(executable, PortablePackage.Helper, StringComparison.OrdinalIgnoreCase) &&
            args.Length > 0 && args[0] == "--migrate-portable")
            return MigratePortable(args);
        if (!string.Equals(executable, PortablePackage.Helper, StringComparison.OrdinalIgnoreCase) ||
            Environment.IsPrivilegedProcess || !GitHubReleases.OfficialIdentityConfigured ||
            ReleaseTrust.PublisherPublicKey is not { } publisherKey ||
            args.Length is not (3 or 4) ||
            !UpdateVersion.TryParse(args[0], out var version) ||
            !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid <= 0 ||
            !long.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var started) || started <= 0)
            return 2;
        var nonce = Guid.Empty;
        if (args.Length == 4 && (!Guid.TryParseExact(args[3], "N", out nonce) || nonce == Guid.Empty)) return 2;

        var work = new DirectoryInfo(AppContext.BaseDirectory);
        if (!Guid.TryParseExact(work.Name, "N", out _) ||
            work.Parent is not { Name: PortablePackage.WorkDirectory, Parent: { } installation })
            return 2;
        var root = installation.FullName;
        string? job = null;
        UpdateVersion? previous = null;
        var notifyFailure = nonce == Guid.Empty;
        try
        {
            root = PortableFileSystem.ResolveRoot(root);
            if (SetupInstallation.IsRegistered(root))
                throw new UpdateException(UpdateState.LegacySetupMigrationRequired);
            job = Path.Combine(root, PortablePackage.WorkDirectory, work.Name);
            using var paths = new PortableFileSystem();
            paths.PinDirectory(job);
            using (var parent = UpdateParentHandoff.OpenVerifiedParent(root, pid, started, requireRunning: nonce != Guid.Empty))
            {
                if (nonce != Guid.Empty)
                    UpdateParentHandoff.AwaitAuthorizationAsync(nonce, (uint)pid).GetAwaiter().GetResult();
                notifyFailure = true;
                UpdateParentHandoff.WaitForExit(parent);
            }
            var transaction = new PortableUpdateTransaction(root, job);
            using (var lease = PortableUpdateLease.TryAcquire(root) ?? throw new UpdateException(UpdateState.Failed))
            {
                EnsureNoApplicationProcess(root);
                if (PortableUpdateTransaction.FindPending(root).Count != 0)
                    throw new UpdateException(UpdateState.Failed);
                var restartablePrevious = PortablePackage.ReadSignedManifest(root, publisherKey);
                PortablePackage.VerifyFiles(root, restartablePrevious.Files);
                var from = PortablePackage.ReadBinaryVersion(PortablePackage.PayloadPath(root, "WinCoreManager.dll"))
                    ?? throw new UpdateException(UpdateState.VerificationFailed);
                previous = from;
                if (version.CompareTo(from) <= 0)
                {
                    throw new UpdateException(UpdateState.VerificationFailed);
                }

                RecoveryDeclaration.VerifyInstalled(root, publisherKey);
                var zip = Path.Combine(job, "release.zip");
                var signature = zip + ".sig";
                PortablePackage.CheckPath(zip);
                PortablePackage.CheckPath(signature);
                using (var input = PortableFileSystem.OpenRead(zip))
                using (var proof = PortableFileSystem.OpenRead(signature))
                {
                    ReleaseTrust.Verify(input, proof, publisherKey);
                    // Keep the verified archive open without write/delete sharing through extraction.
                    PortablePackage.Extract(zip, transaction.Staging, CancellationToken.None);
                }

                PortablePackage.VerifyLayout(transaction.Staging, version);
                var culture = UpdateCulture(root);
                var resources = new ResourceManager("WinCoreManager.Localization.Strings", typeof(Program).Assembly);
                using var status = new UpdateStatusWindow(string.Format(culture,
                    resources.GetString("Updater.HelperInstalling", culture)!, version));
                transaction.Apply(publisherKey: publisherKey);
                // F2: the lease and the pending journal stay in place until the new interface proves it opened.
                transaction.FinishVerifiedUpdate(commit =>
                {
                    status.Report(resources.GetString("Updater.HelperReopening", culture)!);
                    VerifyStartup(root, version);
                    status.Dispose();
                    UpdateReadiness.LaunchAndConfirm(root, work.Name, version, from, commit);
                }, publisherKey);
            }
            return 0;
        }
        catch (Exception ex) when (RecoveryEntry.IsRecoveryFailure(ex) || ex is OperationCanceledException)
        {
            if (previous is { } verified && job is not null) ReopenPrevious(root, job, verified, publisherKey);
            if (notifyFailure) NotifyFailure(root, ex);
            return 3;
        }
    }

    private static int MigratePortable(string[] args)
    {
        if (args.Length != 3 || Environment.IsPrivilegedProcess || ReleaseTrust.PublisherPublicKey is not { } key)
            return 2;
        try
        {
            PortableSecurityMigration.Create(args[1], AppContext.BaseDirectory, args[2], key, EnsureNoApplicationProcess);
            return 0;
        }
        catch (Exception ex) when (RecoveryEntry.IsRecoveryFailure(ex) || ex is ArgumentException)
        {
            NotifyFailure(AppContext.BaseDirectory, ex);
            return 3;
        }
    }

    // Reopens only a copy back on (or never moved from) the verified previous package, after the lease was released.
    private static void ReopenPrevious(string root, string job, UpdateVersion previous, string publisherKey)
    {
        try
        {
            if (PortableUpdateTransaction.HasMarker(job, PortableUpdateTransaction.PendingFile) ||
                PortableUpdateTransaction.HasMarker(job, PortableUpdateTransaction.CompleteFile))
                return;
            using var paths = new PortableFileSystem();
            paths.PinDirectory(root);
            var executable = PortablePackage.PayloadPath(root, PortablePackage.Executable);
            var library = PortablePackage.PayloadPath(root, "WinCoreManager.dll");
            using var pinExecutable = PortableFileSystem.OpenRead(executable);
            using var pinLibrary = PortableFileSystem.OpenRead(library);
            var manifest = PortablePackage.ReadSignedManifest(root, publisherKey);
            PortablePackage.VerifyFiles(root, manifest.Files);
            if (PortablePackage.ReadBinaryVersion(library) != previous) return;
            var start = new ProcessStartInfo(executable)
            {
                WorkingDirectory = root,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(UpdateReadiness.ResumePreviousOption);
            using var reopened = Process.Start(start);
        }
        catch (Exception ex) when (RecoveryEntry.IsRecoveryFailure(ex)) { }
    }

    private static void EnsureNoApplicationProcess(string root)
    {
        foreach (var process in Process.GetProcessesByName("WinCoreManager"))
        {
            using (process)
            {
                if (UpdateParentHandoff.IsRunningApplication(process.Id, root))
                {
                    throw new UpdateException(UpdateState.Failed);
                }
            }
        }
    }

    private static void VerifyStartup(string root, UpdateVersion version)
    {
        var start = new ProcessStartInfo(PortablePackage.PayloadPath(root, PortablePackage.Executable))
        {
            WorkingDirectory = root,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("--verify-wincore-package");
        start.ArgumentList.Add(version.ToString());
        start.ArgumentList.Add(PortableUpdateTransaction.DataContract.ToString(CultureInfo.InvariantCulture));
        using var probe = Process.Start(start) ?? throw new UpdateException(UpdateState.Failed);
        if (!probe.WaitForExit(20_000))
        {
            probe.Kill();
            probe.WaitForExit();
            throw new UpdateException(UpdateState.Failed);
        }
        if (probe.ExitCode != 0)
        {
            throw new UpdateException(UpdateState.Failed);
        }
    }

    private static void NotifyFailure(string root, Exception error)
    {
        var rolledBack = false;
        var pending = true;
        var recoveryTrusted = false;
        try
        {
            var currentJob = Path.Combine(root, PortablePackage.WorkDirectory, new DirectoryInfo(AppContext.BaseDirectory).Name);
            rolledBack = PortableUpdateTransaction.HasMarker(currentJob, PortableUpdateTransaction.RolledBackFile);
            pending = PortableUpdateTransaction.HasMarker(currentJob, PortableUpdateTransaction.PendingFile);
            recoveryTrusted = RecoveryDeclaration.IsTrusted(root, ReleaseTrust.PublisherPublicKey);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or UpdateException or InvalidOperationException) { }

        var culture = UpdateCulture(root);
        var resources = new ResourceManager("WinCoreManager.Localization.Strings", typeof(Program).Assembly);
        string message;
        if (rolledBack && resources.GetString("Updater.HelperRolledBack", culture) is { } restored)
        {
            message = restored;
        }
        else
        {
            var key = error switch
            {
                UnauthorizedAccessException or Win32Exception { NativeErrorCode: 5 } => "Message.Updater.DesktopCannotWrite",
                IOException io when (io.HResult & 0xffff) is 32 or 33 => "Message.Updater.FilesInUse",
                _ => "Updater.HelperFailure",
            };
            message = resources.GetString(key, culture)!;
            // S4: point to the local recoverer only when an authenticated verifier accepted it.
            if (pending)
                message += "\n" + (recoveryTrusted
                    ? string.Format(culture, resources.GetString("Updater.HelperRecovery", culture)!,
                        Path.Combine(PortablePackage.RecoveryDirectory, PortablePackage.RecoveryHelper))
                    : resources.GetString("Updater.RecoveryUntrusted", culture));
        }
        Notify(message, warning: true);
    }

    private static CultureInfo UpdateCulture(string root)
    {
        string? language = null;
        try
        {
            language = ReadLanguage(Path.Combine(root, "settings.json"), out var portable);
            if (!portable)
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                language = ReadLanguage(Path.Combine(local, "WinCoreManager", "settings.json"), out _);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or UpdateException or InvalidOperationException) { }
        return ResolveCulture(language);
    }

    private static CultureInfo ResolveCulture(string? language)
    {
        var name = language?.Trim();
        if (IsLanguage(name, "es"))
        {
            return CultureInfo.GetCultureInfo("es-ES");
        }

        if (IsLanguage(name, "en"))
        {
            return CultureInfo.GetCultureInfo("en-US");
        }

        return CultureInfo.GetCultureInfo("pt-BR");
    }

    private static bool IsLanguage(string? name, string code) =>
        name is not null && (name.Equals(code, StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith(code + "-", StringComparison.OrdinalIgnoreCase));

    private static string? ReadLanguage(string settings, out bool portable)
    {
        portable = false;
        PortablePackage.CheckPath(settings);
        if (!File.Exists(settings) || new FileInfo(settings).Length > 64 * 1024)
        {
            return null;
        }

        using var document = JsonDocument.Parse(File.ReadAllText(settings));
        portable = !document.RootElement.TryGetProperty("PortableMode", out var mode) || mode.ValueKind == JsonValueKind.True;
        return document.RootElement.TryGetProperty("Language", out var language) && language.ValueKind == JsonValueKind.String
            ? language.GetString()
            : null;
    }

    private static void Notify(string message, bool warning)
        => MessageBoxW(IntPtr.Zero, message, "WinCore Manager", warning ? 0x30u : 0x40u);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(IntPtr hwnd, string text, string caption, uint type);
}
