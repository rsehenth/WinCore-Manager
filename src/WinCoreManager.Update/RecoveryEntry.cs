using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using WinCoreManager.Services.SelfUpdate;

internal static class RecoveryEntry
{
    private enum Result
    {
        HashesVerified = 0,
        InvalidInvocation = 2,
        ManualRequired = 3,
        Busy = 4,
        AccessDenied = 5,
        InsufficientSpace = 6,
        Recovered = 7,
        SignedPackageVerified = 8,
    }

    internal static int Run(string[] args, Action<string> ensureAppClosed, Action<string, bool> notify)
    {
        var quiet = args is ["--quiet"];
        var language = ReadLanguage();
        var result = Result.InvalidInvocation;
        string? name = null;
        try
        {
            if (Environment.IsPrivilegedProcess) return Finish(Result.AccessDenied, quiet, null, notify, language);
            if (args.Length != 0 && !quiet) return (int)result;

            var entry = new DirectoryInfo(AppContext.BaseDirectory);
            if (entry.Name != PortablePackage.RecoveryDirectory || entry.Parent is not { } installation)
                return Finish(result, quiet, null, notify, language);

            var root = PortableFileSystem.ResolveRoot(installation.FullName);
            var recovery = Path.Combine(root, PortablePackage.RecoveryDirectory);
            using var paths = new PortableFileSystem();
            paths.PinDirectory(recovery);
            var helper = Path.Combine(recovery, PortablePackage.RecoveryHelper);
            using var ownFile = PortableFileSystem.OpenRead(helper);
            var logName = $"recovery-{Guid.NewGuid():N}.log";
            using var log = paths.CreateNew(Path.Combine(recovery, logName));
            name = logName;
            Record(log, "Started");
            string? error = null;
            try
            {
                result = Recover(root, paths, ensureAppClosed);
            }
            catch (Exception ex) when (IsRecoveryFailure(ex))
            {
                result = Classify(ex);
                error = ex is UpdateException update
                    ? update.State.ToString()
                    : $"{ex.GetType().Name} 0x{ex.HResult:X8}";
            }
            Record(log, result.ToString(), error);
        }
        catch (Exception ex) when (IsRecoveryFailure(ex))
        {
            result = Classify(ex);
            name = null;
        }
        return Finish(result, quiet, name, notify, language);
    }

    private static Result Recover(string root, PortableFileSystem paths, Action<string> ensureAppClosed)
    {
        using var lease = PortableUpdateLease.TryAcquire(root);
        if (lease is null) return Result.Busy;

        var work = Path.Combine(root, PortablePackage.WorkDirectory);
        PortablePackage.CheckPath(work);
        if (Directory.Exists(work)) paths.PinDirectory(work);
        var pending = PortableUpdateTransaction.FindPending(root);
        if (pending.Count > 1) return Result.ManualRequired;

        var publisherKey = ReadRecoveryKey();
        if (pending.Count == 1)
        {
            if (publisherKey is null) return Result.ManualRequired;
            ensureAppClosed(root);
            var transaction = new PortableUpdateTransaction(root, pending[0]);
            transaction.RollbackAuthenticated(publisherKey);
            return Result.Recovered;
        }

        var signature = PortablePackage.PayloadPath(root, PortablePackage.ManifestSignature);
        var signed = Exists(signature);
        if (signed && publisherKey is null) return Result.ManualRequired;
        var manifest = signed
            ? PortablePackage.ReadSignedManifest(root, publisherKey!).Files
            : PortablePackage.ReadManifest(root);
        PortablePackage.VerifyFiles(root, manifest);
        PortablePackage.VerifyAvailableSignatures(root);
        return signed ? Result.SignedPackageVerified : Result.HashesVerified;
    }

    private static bool Exists(string path)
    {
        try { return File.GetAttributes(path) != 0; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static string? ReadRecoveryKey()
    {
        // This build-only resource is for disposable fixtures. The updater never reads it.
        using var key = typeof(RecoveryEntry).Assembly.GetManifestResourceStream("WinCoreManager.Recovery.TestPublicKey");
        if (key is null) return ReleaseTrust.PublisherPublicKey;
        if (ReleaseTrust.PublisherPublicKey is not null || key.Length is <= 0 or > 256)
            throw new UpdateException(UpdateState.VerificationFailed);
        using var reader = new StreamReader(key, Encoding.UTF8);
        return reader.ReadToEnd().Trim();
    }

    private static void Record(FileStream log, string state, string? error = null)
    {
        var line = string.Create(CultureInfo.InvariantCulture, $"{DateTimeOffset.UtcNow:O} {state} {error}\r\n");
        log.Write(Encoding.UTF8.GetBytes(line));
        log.Flush(flushToDisk: true);
    }

    internal static bool IsRecoveryFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidOperationException or UpdateException or Win32Exception or BadImageFormatException or InvalidDataException
        or System.Security.SecurityException;

    private static Result Classify(Exception ex) => ex switch
    {
        UnauthorizedAccessException or System.Security.SecurityException or Win32Exception { NativeErrorCode: 5 } => Result.AccessDenied,
        UpdateException { State: UpdateState.InsufficientSpace } => Result.InsufficientSpace,
        IOException io when (io.HResult & 0xffff) is 39 or 112 => Result.InsufficientSpace,
        IOException io when (io.HResult & 0xffff) is 32 or 33 => Result.Busy,
        UpdateException { State: UpdateState.Failed } => Result.Busy,
        _ => Result.ManualRequired,
    };

    private static int Finish(Result result, bool quiet, string? log, Action<string, bool> notify, string language)
    {
        var success = result is Result.HashesVerified or Result.Recovered or Result.SignedPackageVerified;
        if (!quiet)
        {
            var (pt, en, es) = result switch
            {
                Result.HashesVerified => ("Sem atualização pendente. Os hashes locais conferem. A origem do pacote não foi autenticada.",
                    "No update is pending. Local hashes match. The package origin was not authenticated.",
                    "No hay ninguna actualización pendiente. Los hashes locales coinciden. No se autenticó el origen del paquete."),
                Result.SignedPackageVerified => ("Sem atualização pendente. Assinatura do manifesto e hashes verificados.",
                    "No update is pending. The manifest signature and hashes were verified.",
                    "No hay ninguna actualización pendiente. Se verificaron la firma del manifiesto y los hashes."),
                Result.Recovered => ("Pacote anterior restaurado e verificado. Pode abrir o WinCore Manager.",
                    "The previous package was restored and verified. You can open WinCore Manager.",
                    "Se restauró y verificó el paquete anterior. Puede abrir WinCore Manager."),
                Result.Busy => ("Feche o WinCore Manager e aguarde o atualizador ou libere os arquivos em uso. Tente novamente.",
                    "Close WinCore Manager and wait for the updater or release any locked files. Try again.",
                    "Cierre WinCore Manager y espere al actualizador o libere los archivos bloqueados. Inténtelo de nuevo."),
                Result.AccessDenied => ("Acesso negado. Use uma conta padrão com acesso de gravação à sua cópia portátil.",
                    "Access denied. Use a standard account with write access to your portable copy.",
                    "Acceso denegado. Use una cuenta estándar con acceso de escritura a su copia portátil."),
                Result.InsufficientSpace => ("Espaço insuficiente. Libere espaço fora da pasta portátil e tente novamente.",
                    "Insufficient disk space. Free space outside the portable folder and try again.",
                    "Espacio en disco insuficiente. Libere espacio fuera de la carpeta portátil e inténtelo de nuevo."),
                Result.InvalidInvocation => ("Abra WinCoreManager.Recover.exe na pasta Recovery da cópia portátil.",
                    "Open WinCoreManager.Recover.exe from the portable copy's Recovery folder.",
                    "Abra WinCoreManager.Recover.exe desde la carpeta Recovery de la copia portátil."),
                _ => ("O estado não permite recuperação automática segura.",
                    "The installation state cannot be recovered automatically with confidence.",
                    "El estado de la instalación no permite una recuperación automática segura."),
            };
            if (!success)
            {
                pt += "\nPreserve a pasta original. Consulte RECUPERACAO-RECOVERY.md para usar uma cópia íntegra em outra pasta.";
                en += "\nKeep the original folder. See RECUPERACAO-RECOVERY.md to use a verified copy in a new folder.";
                es += "\nConserve la carpeta original. Consulte RECUPERACAO-RECOVERY.md para usar una copia íntegra en otra carpeta.";
            }
            var path = log is null ? "" : $"\n\nLog: {PortablePackage.RecoveryDirectory}\\{log}";
            var message = language == "en" ? en : language == "es" ? es : pt;
            if (language != "en") message += "\n\n" + en;
            notify($"{message}{path}", !success);
        }
        return success ? 0 : (int)result;
    }

    private static string ReadLanguage()
    {
        try
        {
            var entry = new DirectoryInfo(AppContext.BaseDirectory);
            if (entry.Name != PortablePackage.RecoveryDirectory || entry.Parent is not { } installation)
            {
                return "pt";
            }

            var settings = Path.Combine(installation.FullName, "settings.json");
            if (!File.Exists(settings) || new FileInfo(settings).Length > 64 * 1024)
            {
                return "pt";
            }

            using var document = JsonDocument.Parse(File.ReadAllText(settings));
            var name = document.RootElement.TryGetProperty("Language", out var language) &&
                language.ValueKind == JsonValueKind.String ? language.GetString()?.Trim() : null;
            if (name is not null && (name.Equals("es", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("es-", StringComparison.OrdinalIgnoreCase))) return "es";
            if (name is not null && (name.Equals("en", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("en-", StringComparison.OrdinalIgnoreCase))) return "en";
            return "pt";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or System.Security.SecurityException)
        {
            return "pt";
        }
    }
}
