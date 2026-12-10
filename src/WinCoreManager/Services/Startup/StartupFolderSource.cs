using WinCoreManager.Localization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace WinCoreManager.Services.Startup;

internal sealed class StartupFolderSource(
    string personal, string common, IStartupRegistry registry, IStartupShortcutReader shortcuts,
    IStartupProductReader products, StartupPolicy policy, StartupBackupStore backups,
    IStartupApprovalStore? approvalStore = null,
    Functional.FunctionalStateStore? userApprovalBackups = null,
    Functional.FunctionalStateStore? commonApprovalBackups = null) : IStartupSource
{
    private sealed record FolderApprovalJournal(int Version, string Id, string FileName, string Digest,
        string OriginalToken, string? EnabledToken, string? DisabledToken);

    private static readonly HashSet<string> StartupExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".lnk", ".exe", ".bat", ".cmd", ".vbs", ".js", ".ps1", ".url", ".wsf", ".com", ".msi", ".scr", ".pif", ".hta" };

    public string Label => LocalizationService.Source("Message.StartupFolders");
    internal string PersonalFolder => personal;
    internal string CommonFolder => common;
    internal bool SupportsApprovalChanges => approvalStore is not null;

    public void Read(List<StartupEntry> entries, List<string> warnings, CancellationToken token)
    {
        ReadPersonal(entries, warnings, token);
        ReadCommon(entries, warnings, token);
    }

    internal void ReadCommon(List<StartupEntry> entries, List<string> warnings, CancellationToken token) =>
        ReadFolder(common, StartupSource.CommonFolder, entries, warnings, [], token);

    internal void ReadPersonal(List<StartupEntry> entries, List<string> warnings, CancellationToken token)
    {
        IReadOnlyList<StartupBackup> stored = [];
        var warningsBefore = warnings.Count;
        try { stored = backups.Read(warnings, token); }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        { warnings.Add(LocalizationService.Source("Message.StartupBackupsCouldNotReadAllEntries")); }
        var backupAvailable = warnings.Count == warningsBefore;

        ReadFolder(personal, StartupSource.UserFolder, entries, warnings, stored, token, backupAvailable);
        foreach (var backup in stored)
        {
            token.ThrowIfCancellationRequested();
            var snapshot = backup.Snapshot;
            try
            {
                if (!IsPersonalShortcut(snapshot.Original))
                {
                    warnings.Add(LocalizationService.Source("Message.ABackupIsLinkedToAnotherStartupFolder"));
                    continue;
                }

                var approval = ApprovalFor(snapshot.Original);
                var conflict = Occupied(snapshot.Original)
                    || stored.Count(item => SamePath(item.Snapshot.Original, snapshot.Original)) != 1;
                var entry = Inspect(snapshot.Original, backup.FilePath, StartupSource.UserFolder, approval, stored: true);
                if (!backupAvailable || conflict || entry.Fingerprint != $"{snapshot.Digest}/{snapshot.Approval}"
                    || approval.Status != StartupStatus.Enabled)
                {
                    entry = entry with
                    {
                        Id = conflict ? $"{entry.Id}:{snapshot.Id:N}" : entry.Id,
                        Protection = !backupAvailable ? LocalizationService.Source("Message.CouldNotReadAllBackups")
                            : conflict ? LocalizationService.Source("Message.TheBackupConflictsWithAnotherShortcutOrBackup")
                            : LocalizationService.Source("Message.TheBackupOrWindowsStateChangedAfterStartup"),
                    };
                }
                entries.Add(entry);
            }
            catch (Exception ex) when (StartupErrors.Expected(ex))
            { warnings.Add(LocalizationService.Source("Message.CouldNotReadAStartupBackup")); }
        }
    }

    private void ReadFolder(string folder, StartupSource source, List<StartupEntry> entries,
        List<string> warnings, IReadOnlyList<StartupBackup> stored, CancellationToken token, bool backupAvailable = true)
    {
        if (string.IsNullOrWhiteSpace(folder)) return;
        try
        {
            try { _ = File.GetAttributes(folder); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return; }
            if (!StartupPaths.IsSafeDirectory(folder))
            {
                warnings.Add(LocalizationService.Source("Message.0CouldNotVerifyThePath", source.Label()));
                return;
            }

            var userApproval = StartupApproval.Read(registry, RegistryHive.CurrentUser, "StartupFolder");
            var machineApproval = StartupApproval.Read(registry, RegistryHive.LocalMachine, "StartupFolder");
            if (userApproval is null || machineApproval is null) warnings.Add(LocalizationService.Source("Message.0PartialStatus", source.Label()));
            foreach (var path in Directory.EnumerateFiles(folder))
            {
                token.ThrowIfCancellationRequested();
                if (!StartupExtensions.Contains(Path.GetExtension(path))) continue;
                try
                {
                    var approval = StartupApproval.For(Path.GetFileName(path), userApproval, machineApproval);
                    var entry = Inspect(path, path, source, approval, stored: false);
                    if (!backupAvailable)
                        entry = entry with { Protection = LocalizationService.Source("Message.CouldNotReadAllBackups") };
                    else if (stored.Any(item => SamePath(item.Snapshot.Original, path)))
                        entry = entry with { Protection = LocalizationService.Source("Message.ThisShortcutAlreadyHasABackup") };
                    entries.Add(entry);
                }
                catch (Exception ex) when (StartupErrors.Expected(ex))
                {
                    warnings.Add(LocalizationService.Source("Message.0AFileCouldNotBeRead", source.Label()));
                    entries.Add(Unreadable(path, source));
                }
            }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { warnings.Add(LocalizationService.Source("Message.0IncompleteScan", source.Label())); }
    }

    private StartupEntry Inspect(string original, string content, StartupSource source, StartupApproval approval, bool stored)
    {
        var name = Path.GetFileNameWithoutExtension(original);
        var extension = Path.GetExtension(original);
        var isShortcut = extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase);
        string? digest = null;
        StartupTarget target;
        if (isShortcut && StartupPaths.IsSafeFile(content))
        {
            using var stream = File.Open(content, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is > 0 and <= 4 * 1024 * 1024)
            {
                target = shortcuts.Read(content);
                digest = Convert.ToHexString(SHA256.HashData(stream));
            }
            else target = StartupTarget.Unresolved(LocalizationService.Source("Message.TheShortcutIsEmptyOrExceedsTheAllowed"));
        }
        else if (!isShortcut && extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            target = StartupPaths.Executable(original, null, expand: false);
        }
        else
        {
            target = StartupTarget.Unresolved(isShortcut ? LocalizationService.Source("Message.TheShortcutIsUnavailableOrItsPathCould")
                : LocalizationService.Source("Message.TheAssociatedFileHasNoDirectExecutable"));
        }

        var product = products.Read(target.Path);
        var id = Id(original, source);
        var fileName = Path.GetFileName(original);
        var machineScoped = source == StartupSource.CommonFolder;
        var requiresElevation = false;
        var disabledByWinCore = false;
        string? protection;

        if (approvalStore is null)
        {
            protection = source != StartupSource.UserFolder ? LocalizationService.Source("Message.StartupEntriesForAllUsersAreReadOnly")
                : !IsPersonalShortcut(original) || digest is null ? LocalizationService.Source("Message.OnlyVerifiablePersonalShortcutsCanBeChanged")
                : approval.Status != StartupStatus.Enabled ? LocalizationService.Source("Message.WindowsManagesThisSettingOutsideTheApp")
                : !backups.CanStore(personal, common) ? LocalizationService.Source("Message.ASafeBackupLocationIsUnavailableForThis")
                : policy.PersonalShortcutProtection(target, product, name);
        }
        else if (stored)
        {
            protection = !IsPersonalShortcut(original) || digest is null ? LocalizationService.Source("Message.OnlyVerifiablePersonalShortcutsCanBeChanged")
                : approval.Status != StartupStatus.Enabled ? LocalizationService.Source("Message.WindowsManagesThisSettingOutsideTheApp")
                : !backups.CanStore(personal, common) ? LocalizationService.Source("Message.ASafeBackupLocationIsUnavailableForThis")
                : policy.PersonalShortcutProtection(target, product, name);
        }
        else
        {
            var validShortcut = machineScoped ? IsCommonShortcut(original) : IsPersonalShortcut(original);
            if (!validShortcut || digest is null)
            {
                protection = LocalizationService.Source(machineScoped
                    ? "Startup.CommonShortcutUnverifiable"
                    : "Message.OnlyVerifiablePersonalShortcutsCanBeChanged");
            }
            else if (policy.PersonalShortcutProtection(target, product, name) is { } policyProtection)
            {
                protection = policyProtection;
            }
            else if (approval.Status == StartupStatus.Unknown ||
                !StartupApproval.TryResolveTarget(approval.Token, machineScoped, out var targetHive, out _))
            {
                protection = LocalizationService.Source("Startup.ApprovalStateUnsupported");
            }
            else if (!approvalStore.CanModify(targetHive, "StartupFolder", out requiresElevation))
            {
                protection = LocalizationService.Source("Startup.ElevationUnavailable");
            }
            else
            {
                protection = null;
                var journal = ReadJournalOrNull(ApprovalStoreFor(targetHive), id);
                if (journal is { Version: 1 } && journal.Id == id
                    && journal.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase)
                    && journal.DisabledToken == approval.Token)
                {
                    disabledByWinCore = true;
                }
            }
        }

        var status = stored ? StartupStatus.Disabled : approval.Status;
        return new(id, name, product?.Publisher, source, status, original,
            target.Path ?? (!isShortcut && StartupPaths.IsSafeFile(original) ? original : null),
            target.Arguments, target.Problem, policy.Recognized(name, product), protection,
            digest is null ? null : $"{digest}/{approval.Token}", stored || disabledByWinCore)
        {
            IconLauncher = target.Path is null ? target.RawTargetPath : null,
            IconLocation = target.IconLocation,
            RequiresElevation = requiresElevation,
        };
    }

    internal StartupChangeResult SetApprovalEnabled(StartupEntry expected, bool enabled, CancellationToken token)
    {
        if (approvalStore is null || expected.Source is not (StartupSource.UserFolder or StartupSource.CommonFolder)
            || !expected.CanChange || expected.Fingerprint is null || Id(expected.Location, expected.Source) != expected.Id)
            return new(StartupChangeStatus.Protected, LocalizationService.Source("Message.ThisEntryIsProtectedAgainstChanges"));
        if (enabled == (expected.Status == StartupStatus.Enabled))
            return new(StartupChangeStatus.Unchanged, LocalizationService.Source("Message.NoChangeNeeded"));

        var machineScoped = expected.Source == StartupSource.CommonFolder;
        var validShortcut = machineScoped ? IsCommonShortcut(expected.Location) : IsPersonalShortcut(expected.Location);
        if (!validShortcut || !StartupPaths.IsSafeFile(expected.FilePath))
            return Conflict();

        var initialParts = expected.Fingerprint.Split('/', 2);
        if (initialParts.Length != 2 || !StartupApproval.TryResolveTarget(initialParts[1], machineScoped, out var targetHive, out _))
            return Conflict();
        var journalStore = ApprovalStoreFor(targetHive);
        if (journalStore is null)
            return new(StartupChangeStatus.Failed, LocalizationService.Source("Message.ASafeBackupLocationIsUnavailableForThis"));

        using var held = journalStore.Lock();
        using var targetDirectories = new WindowsStartupFileMove.DirectoryPins();
        targetDirectories.Pin(Path.GetDirectoryName(expected.FilePath!)!);
        using var executable = WindowsStartupFileMove.OpenVerifiedFileForRead(expected.FilePath!);

        var current = FindEntry(expected.Source, expected.Id, token);
        if (current is null || !current.CanChange || current.Fingerprint != expected.Fingerprint
            || current.Status != expected.Status || current.Stored != expected.Stored
            || !string.Equals(current.FilePath, expected.FilePath, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(current.Arguments, expected.Arguments, StringComparison.Ordinal))
            return Conflict();

        var parts = current.Fingerprint!.Split('/', 2);
        if (parts.Length != 2) return Conflict();
        var digest = parts[0];
        var currentToken = parts[1];
        if (!StartupApproval.TryResolveTarget(currentToken, machineScoped, out var liveHive, out var beforeBytes) || liveHive != targetHive)
            return Conflict();

        var fileName = Path.GetFileName(current.Location);
        var key = JournalKey(current.Id);
        var journal = ReadJournalOrNull(journalStore, current.Id);
        var createdJournal = false;
        var restoreOriginal = false;
        byte[]? afterBytes;
        string expectedNextToken;

        if (enabled)
        {
            if (current.Status != StartupStatus.Disabled) return Conflict();
            if (journal is { Version: 1, DisabledToken: { } dis } && journal.Id == current.Id && dis == currentToken)
            {
                if (!StartupApproval.TryGetHiveBytes(journal.OriginalToken, targetHive, out afterBytes)
                    || !StartupApproval.IsEnabledPart(afterBytes)) return Conflict();
                expectedNextToken = journal.OriginalToken;
                restoreOriginal = true;
            }
            else
            {
                afterBytes = StartupApproval.EnabledBytes;
                expectedNextToken = StartupApproval.WithHiveBytes(currentToken, targetHive, afterBytes);
                if (journal is null || journal.OriginalToken != currentToken || journal.EnabledToken != expectedNextToken)
                {
                    journalStore.Save(key, new FolderApprovalJournal(1, current.Id, fileName, digest, currentToken, expectedNextToken, null), replace: true);
                    createdJournal = true;
                }
            }
        }
        else
        {
            if (current.Status != StartupStatus.Enabled) return Conflict();
            if (journal is { Version: 1, EnabledToken: { } active } && journal.Id == current.Id && active == currentToken)
            {
                if (!StartupApproval.TryGetHiveBytes(journal.OriginalToken, targetHive, out afterBytes)
                    || !StartupApproval.IsDisabledPart(afterBytes)) return Conflict();
                expectedNextToken = journal.OriginalToken;
                restoreOriginal = true;
            }
            else
            {
                afterBytes = StartupApproval.CreateDisabledBytes();
                expectedNextToken = StartupApproval.WithHiveBytes(currentToken, targetHive, afterBytes);
                journalStore.Save(key, new FolderApprovalJournal(1, current.Id, fileName, digest, currentToken, null, expectedNextToken), replace: true);
                createdJournal = true;
            }
        }

        bool changed;
        try { changed = approvalStore.CompareExchange(targetHive, "StartupFolder", fileName, beforeBytes, afterBytes, token); }
        catch (StartupRunCommitException) { return Unconfirmed(); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (createdJournal) TryDeleteJournal(journalStore, key);
            throw;
        }
        if (!changed)
        {
            if (createdJournal) TryDeleteJournal(journalStore, key);
            return Conflict();
        }

        try
        {
            var confirmed = FindEntry(expected.Source, expected.Id, CancellationToken.None);
            if (confirmed?.Status == (enabled ? StartupStatus.Enabled : StartupStatus.Disabled)
                && confirmed.Fingerprint == $"{digest}/{expectedNextToken}")
            {
                if (restoreOriginal) TryDeleteJournal(journalStore, key);
                return new(StartupChangeStatus.Applied, LocalizationService.Source(enabled
                    ? "Startup.ApprovalEnabled"
                    : restoreOriginal ? "Startup.ApprovalRestored" : "Startup.ApprovalDisabled"));
            }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { }
        return Unconfirmed();
    }

    internal bool HasLegacyFileBackup(StartupEntry entry, CancellationToken token) =>
        entry.Source == StartupSource.UserFolder && entry.Stored &&
        backups.Read([], token).Any(item => SamePath(item.Snapshot.Original, entry.Location));

    private StartupEntry? FindEntry(StartupSource source, string id, CancellationToken token)
    {
        List<StartupEntry> entries = [];
        if (source == StartupSource.CommonFolder) ReadCommon(entries, [], token);
        else ReadPersonal(entries, [], token);
        return entries.SingleOrDefault(entry => entry.Id == id);
    }

    private Functional.FunctionalStateStore? ApprovalStoreFor(RegistryHive hive) =>
        hive == RegistryHive.LocalMachine ? commonApprovalBackups : userApprovalBackups;

    private static string JournalKey(string id) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToUpperInvariant())));

    private static FolderApprovalJournal? ReadJournalOrNull(Functional.FunctionalStateStore? store, string id)
    {
        if (store is null) return null;
        try { return store.Read<FolderApprovalJournal>(JournalKey(id)); }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException) { return null; }
    }

    private static void TryDeleteJournal(Functional.FunctionalStateStore store, string key)
    {
        try { store.Delete(key); }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { }
    }

    internal bool IsCommonShortcut(string? path) =>
        StartupPaths.TryLocalPath(path, out var normalized) && path == normalized
        && SamePath(Path.GetDirectoryName(normalized), common)
        && !SamePath(personal, common) && !StartupPaths.IsWithin(common, personal)
        && Path.GetExtension(normalized).Equals(".lnk", StringComparison.OrdinalIgnoreCase);

    private static StartupChangeResult Conflict() =>
        new(StartupChangeStatus.Conflict, LocalizationService.Source("Message.TheEntryChangedIsInUseOrIs"));

    private static StartupChangeResult Unconfirmed() =>
        new(StartupChangeStatus.Unconfirmed, LocalizationService.Source("Message.TheValueWasWrittenButItsFinalState"));

    internal StartupApproval ApprovalFor(string path) => StartupApproval.For(Path.GetFileName(path),
        StartupApproval.Read(registry, RegistryHive.CurrentUser, "StartupFolder"),
        StartupApproval.Read(registry, RegistryHive.LocalMachine, "StartupFolder"));

    internal bool IsPersonalShortcut(string? path) =>
        StartupPaths.TryLocalPath(path, out var normalized) && path == normalized
        && SamePath(Path.GetDirectoryName(normalized), personal)
        && !SamePath(personal, common) && !StartupPaths.IsWithin(personal, common)
        && Path.GetExtension(normalized).Equals(".lnk", StringComparison.OrdinalIgnoreCase);

    internal static string Id(string path, StartupSource source) => $"{source}:{path.ToUpperInvariant()}";

    internal static bool Occupied(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException) { return false; }
    }

    private static bool SamePath(string? first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static StartupEntry Unreadable(string path, StartupSource source) =>
        new(Id(path, source), Path.GetFileNameWithoutExtension(path), null, source, StartupStatus.Unknown, path,
            null, null, LocalizationService.Source("Message.CouldNotReadTheFile"), Protection: LocalizationService.Source("Message.ThisEntryCannotBeChanged"));
}

public static class StartupSourceLabels
{
    public static string Label(this StartupSource source) => source switch
    {
        StartupSource.UserRun => LocalizationService.Source("Message.UserRegistry"),
        StartupSource.MachineRun64 => LocalizationService.Source("Message.ComputerRegistry"),
        StartupSource.MachineRun32 => LocalizationService.Source("Message.ComputerRegistry32Bit"),
        StartupSource.UserFolder => LocalizationService.Source("Message.PersonalStartupFolder"),
        StartupSource.CommonFolder => LocalizationService.Source("Message.SharedStartupFolder"),
        StartupSource.StoreTask => LocalizationService.Source("Startup.StoreTask"),
        StartupSource.ScheduledTask => LocalizationService.Source("Message.ScheduledTask"),
        _ => LocalizationService.Source("Message.UnknownSource"),
    };
}
