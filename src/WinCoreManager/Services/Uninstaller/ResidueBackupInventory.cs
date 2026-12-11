using System.IO;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Uninstaller;

internal enum ResidueBackupStore
{
    User = 0,
    Machine = 1,
}

internal enum ResidueBackupKind
{
    LegacyQuarantine = 0,
    Selective = 1,
}

/// <summary>Estado observável de um backup ou entrada de quarentena.</summary>
internal enum ResidueBackupState
{
    /// <summary>Backup íntegro e associado a uma remoção concluída; recuperação disponível.</summary>
    Available = 0,
    /// <summary>Item já devolvido ao local original.</summary>
    Recovered = 1,
    /// <summary>Operação concluída, sem mutação pendente.</summary>
    Completed = 2,
    /// <summary>Operação interrompida ou aguardando confirmação final.</summary>
    Pending = 3,
    /// <summary>Há mutação cujo resultado não pôde ser comprovado.</summary>
    Inconclusive = 4,
    /// <summary>Destino ocupado por instalação nova; restauração exigiria decisão explícita.</summary>
    Conflict = 5,
    /// <summary>Volume do armazenamento não está disponível.</summary>
    VolumeUnavailable = 6,
    /// <summary>Armazenamento de máquina não acessível com o token atual.</summary>
    AccessDenied = 7,
}

internal sealed record ResidueBackupEntry(
    string Id,
    string OperationId,
    ResidueBackupStore Store,
    ResidueBackupKind Kind,
    string Program,
    ResidueCategory Category,
    DateTimeOffset Timestamp,
    long SizeBytes,
    ResidueBackupState State,
    string Location,
    string? VolumeRoot,
    bool CanRecover,
    bool CanDiscard,
    string? Detail = null);

internal sealed record ResidueBackupVolume(
    string Root,
    bool Ready,
    long StoreBytes,
    long FreeBytes,
    long TotalBytes,
    int Items);

internal sealed class ResidueBackupReport
{
    public IReadOnlyList<ResidueBackupEntry> Entries { get; init; } = [];
    public IReadOnlyList<ResidueBackupVolume> Volumes { get; init; } = [];
    public bool UserStoreAccessible { get; init; }
    public string? UserStoreProblem { get; init; }
    public bool MachineStoreAccessible { get; init; }
    public string? MachineStoreProblem { get; init; }

    public int TotalItems => Entries.Count;
    public long TotalBytes => Entries.Sum(entry => entry.SizeBytes);
    public int AvailableCount => Entries.Count(entry => entry.State == ResidueBackupState.Available);
    public int RecoveredCount => Entries.Count(entry => entry.State == ResidueBackupState.Recovered);
    public int CompletedCount => Entries.Count(entry => entry.State == ResidueBackupState.Completed);
    public int PendingCount => Entries.Count(entry => entry.State == ResidueBackupState.Pending);
    public int InconclusiveCount => Entries.Count(entry => entry.State == ResidueBackupState.Inconclusive);
    public int UnavailableCount => Entries.Count(entry =>
        entry.State is ResidueBackupState.VolumeUnavailable or ResidueBackupState.AccessDenied);
    public int DiscardableCount => Entries.Count(entry => entry.CanDiscard);
}

internal sealed record ResidueBackupDiscardResult(int Discarded, int Skipped, int Failed, IReadOnlyList<string> Messages);

/// <summary>
/// Inventário único dos backups do armazenamento de usuário e de máquina. Somente leitura para
/// enumeração; o descarte é explícito, revalidado e recusa operações pendentes ou inconclusivas.
/// </summary>
internal sealed class ResidueBackupInventory(
    IResidueQuarantineService legacy,
    ISettingsService settings,
    ResiduePathRules rules)
{
    private const string MachineStoreUnexpected = "Uninstaller.Backup.MachineStoreUnavailable";
    private const string UserStoreUnexpected = "Uninstaller.Backup.UserStoreUnavailable";

    internal ResidueBackupReport Enumerate()
    {
        var entries = new List<ResidueBackupEntry>();
        AddLegacy(entries);
        var userAccessible = AddSelective(entries, machine: false, out var userProblem);
        var machineAccessible = AddSelective(entries, machine: true, out var machineProblem);

        var volumes = entries
            .Where(entry => entry.VolumeRoot is not null)
            .GroupBy(entry => entry.VolumeRoot!, StringComparer.OrdinalIgnoreCase)
            .Select(group => DescribeVolume(group.Key, group.Sum(entry => entry.SizeBytes), group.Count()))
            .OrderBy(volume => volume.Root, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new ResidueBackupReport
        {
            Entries = entries.OrderByDescending(entry => entry.Timestamp).ToArray(),
            Volumes = volumes,
            UserStoreAccessible = userAccessible,
            UserStoreProblem = userProblem,
            MachineStoreAccessible = machineAccessible,
            MachineStoreProblem = machineProblem,
        };
    }

    internal ResidueBackupDiscardResult Discard(IReadOnlyCollection<string> ids)
    {
        var discarded = 0;
        var skipped = 0;
        var failed = 0;
        var messages = new List<string>();
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            if (id.StartsWith("legacy:", StringComparison.Ordinal))
            {
                string? message = null;
                if (!Guid.TryParse(id[7..], out var entryId) || !legacy.TryDiscard(entryId, out message))
                {
                    failed++;
                    messages.Add(string.IsNullOrWhiteSpace(message) ? id : $"{id}: {message}");
                }
                else
                {
                    discarded++;
                }
                continue;
            }

            if (!id.StartsWith("selective:", StringComparison.Ordinal) ||
                !TryParseSelective(id[10..], out var machine, out var receiptId))
            {
                skipped++;
                continue;
            }

            var (deleted, error) = DiscardSelective(machine, receiptId);
            if (deleted)
            {
                discarded++;
            }
            else if (error is null)
            {
                skipped++;
            }
            else
            {
                failed++;
                messages.Add(error);
            }
        }

        return new ResidueBackupDiscardResult(discarded, skipped, failed, messages);
    }

    private void AddLegacy(List<ResidueBackupEntry> entries)
    {
        IReadOnlyList<QuarantineEntry> existing;
        try
        {
            existing = legacy.GetEntries();
        }
        catch (Exception)
        {
            return;
        }

        foreach (var entry in existing)
        {
            var root = VolumeRootOf(entry.QuarantinedPath);
            var size = entry.SizeBytes > 0 ? entry.SizeBytes : MeasureLegacy(entry);
            var (state, canRecover) = entry.State switch
            {
                QuarantineEntryState.Complete => (ResidueBackupState.Available, true),
                QuarantineEntryState.Restoring => (ResidueBackupState.Pending, false),
                _ => (ResidueBackupState.Pending, false),
            };
            var payloadPresent = File.Exists(entry.QuarantinedPath) || Directory.Exists(entry.QuarantinedPath) ||
                entry.RegistryBackupFile is { Length: > 0 } backup && File.Exists(backup);
            if (!payloadPresent && state == ResidueBackupState.Available)
            {
                state = ResidueBackupState.Inconclusive;
                canRecover = false;
            }

            if (!VolumeReady(root)) state = ResidueBackupState.VolumeUnavailable;
            entries.Add(new ResidueBackupEntry(
                $"legacy:{entry.Id:N}",
                entry.Id.ToString("N"),
                ResidueBackupStore.User,
                ResidueBackupKind.LegacyQuarantine,
                entry.ProgramName,
                entry.Category,
                entry.Timestamp,
                size,
                state,
                entry.OriginalPath,
                root,
                canRecover && state == ResidueBackupState.Available,
                CanDiscard: entry.State == QuarantineEntryState.Complete && state != ResidueBackupState.VolumeUnavailable));
        }
    }

    private bool AddSelective(List<ResidueBackupEntry> entries, bool machine, out string? problem)
    {
        problem = null;
        if (machine && !Environment.IsPrivilegedProcess)
        {
            problem = MachineStoreUnexpected;
            return false;
        }

        SelectiveResidueJournal journal;
        try
        {
            journal = CreateJournal(machine);
        }
        catch (Exception)
        {
            problem = machine ? MachineStoreUnexpected : UserStoreUnexpected;
            return false;
        }

        IReadOnlyList<SelectiveResidueReceipt> receipts;
        try
        {
            receipts = journal.TryGetReceipts(out var unreadable);
            if (machine && unreadable > 0) problem = "Uninstaller.Backup.SomeReceiptsUnreadable";
        }
        catch (Exception)
        {
            problem = machine ? MachineStoreUnexpected : UserStoreUnexpected;
            return false;
        }

        var sid = WindowsSessionCapabilities.CurrentUserSid();
        var topLevel = receipts.Where(receipt => receipt.TreeId is null).ToArray();
        var members = receipts.Where(receipt => receipt.TreeId is not null).ToArray();
        foreach (var receipt in topLevel)
        {
            // O armazenamento de usuário pertence à conta atual; não expor recibos de outro perfil.
            if (!machine && sid.Length > 0 && receipt.OwnerSid != sid) continue;
            var related = members.Where(member => member.TreeId == receipt.Id).ToArray();
            var payloadPath = journal.TryPayload(receipt);
            var size = MeasureSelective(journal, receipt, related, payloadPath);
            var root = VolumeRootOf(payloadPath)
                ?? VolumeRootOf(receipt.Category is ResidueCategory.RegistryKey or ResidueCategory.RegistryValue
                    ? SafeRoot(journal, receipt)
                    : receipt.Path);
            var state = DescribeSelectiveState(receipt, related);
            if (!VolumeReady(root)) state = ResidueBackupState.VolumeUnavailable;
            var payloadAvailable = payloadPath is not null && File.Exists(payloadPath) ||
                related.Any(member => journal.TryPayload(member) is { } path && File.Exists(path));
            var canRecover = state is ResidueBackupState.Available or ResidueBackupState.Pending &&
                (receipt.State == SelectiveResidueState.Restoring || payloadAvailable ||
                    receipt.DirectoryMetadata is not null || receipt.Transfer is not null ||
                    receipt.RegistryRenamed || receipt.VolumeStore is not null);
            var canDiscard = state is ResidueBackupState.Available or ResidueBackupState.Completed or ResidueBackupState.Recovered &&
                related.All(member => IsDiscardableState(member.State)) &&
                (machine ? Environment.IsPrivilegedProcess : receipt.OwnerSid == sid);
            entries.Add(new ResidueBackupEntry(
                $"selective:{(machine ? "machine" : "user")}:{receipt.Id:N}",
                receipt.OperationId.ToString("N"),
                machine ? ResidueBackupStore.Machine : ResidueBackupStore.User,
                ResidueBackupKind.Selective,
                receipt.Program,
                receipt.Category,
                receipt.Timestamp,
                size,
                state,
                receipt.Path,
                root,
                canRecover,
                canDiscard,
                receipt.Message));
        }

        return true;
    }

    private SelectiveResidueJournal CreateJournal(bool machine) => machine
        ? new SelectiveResidueJournal(Path.Combine(rules.MachineQuarantineDirectory, "Selective"), null, machine: true)
        : new SelectiveResidueJournal(
            Path.Combine(settings.DataDirectory, "Quarantine", "Selective"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WinCoreManager", "Quarantine", "Selective"));

    private (bool Deleted, string? Error) DiscardSelective(bool machine, Guid id)
    {
        if (machine && !Environment.IsPrivilegedProcess) return (false, MachineStoreUnexpected);
        try
        {
            var journal = CreateJournal(machine);
            using var lease = journal.Acquire(create: false);
            var receipts = journal.TryReadReceipts(out _);
            var receipt = receipts.SingleOrDefault(item => item.Id == id);
            if (receipt is null) return (false, null);
            if (receipt.TreeId is not null) return (false, null);
            var related = receipts.Where(item => item.TreeId == receipt.Id).ToArray();
            if (!IsDiscardableState(receipt.State) || !related.All(item => IsDiscardableState(item.State)))
                return (false, null);
            if (!machine && receipt.OwnerSid != WindowsSessionCapabilities.CurrentUserSid())
                return (false, null);

            // Revalidar cada caminho imediatamente antes de excluir; recusa mudanças de raiz ou volume ausente.
            foreach (var item in related.Append(receipt))
            {
                var payload = journal.TryPayload(item);
                if (payload is null && item.VolumeStore is not null)
                    return (false, "Uninstaller.Backup.DiscardBlocked");
                if (payload is not null && !VolumeReady(VolumeRootOf(payload)))
                    return (false, "Uninstaller.Backup.DiscardBlocked");
                if (payload is not null && !journal.TryDeletePayload(item, payload))
                    return (false, "Uninstaller.Backup.DiscardBlocked");
                if (!journal.TryDeleteReceipt(item))
                    return (false, "Uninstaller.Backup.DiscardBlocked");
            }

            return (true, null);
        }
        catch (Exception)
        {
            return (false, "Uninstaller.Backup.DiscardBlocked");
        }
    }

    private static bool IsDiscardableState(SelectiveResidueState state) => state is
        SelectiveResidueState.Removed or SelectiveResidueState.Restored or
        SelectiveResidueState.Blocked or SelectiveResidueState.Canceled;

    private static ResidueBackupState DescribeSelectiveState(SelectiveResidueReceipt receipt, IReadOnlyList<SelectiveResidueReceipt> related)
    {
        if (related.Any(item => item.State is SelectiveResidueState.Inconclusive or SelectiveResidueState.Failed))
            return ResidueBackupState.Inconclusive;
        return receipt.State switch
        {
            SelectiveResidueState.Restored => ResidueBackupState.Recovered,
            SelectiveResidueState.Removed => ResidueBackupState.Available,
            SelectiveResidueState.Selected or SelectiveResidueState.Checking or SelectiveResidueState.BackedUp or
                SelectiveResidueState.Restoring => ResidueBackupState.Pending,
            SelectiveResidueState.Inconclusive or SelectiveResidueState.Failed => ResidueBackupState.Inconclusive,
            SelectiveResidueState.Blocked or SelectiveResidueState.Canceled => ResidueBackupState.Completed,
            _ => ResidueBackupState.Pending,
        };
    }

    private static long MeasureLegacy(QuarantineEntry entry)
    {
        long size = 0;
        size += SafeFileLength(entry.QuarantinedPath);
        size += SafeFileLength(entry.RegistryBackupFile);
        return size;
    }

    private static long MeasureSelective(SelectiveResidueJournal journal, SelectiveResidueReceipt receipt,
        IReadOnlyList<SelectiveResidueReceipt> related, string? payload)
    {
        long size = payload is null ? 0 : SafeFileLength(payload);
        foreach (var member in related)
        {
            var memberPayload = journal.TryPayload(member);
            if (memberPayload is not null) size += SafeFileLength(memberPayload);
        }

        return size;
    }

    private static long SafeFileLength(string? path)
    {
        if (path is null) return 0;
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static string? VolumeRootOf(string? path)
    {
        if (path is null) return null;
        try
        {
            return Path.GetPathRoot(Path.GetFullPath(path));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool VolumeReady(string? root)
    {
        if (root is null) return false;
        try
        {
            var drive = new DriveInfo(root);
            return drive.IsReady;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static ResidueBackupVolume DescribeVolume(string root, long storeBytes, int items)
    {
        try
        {
            var drive = new DriveInfo(root);
            return new ResidueBackupVolume(root, drive.IsReady, storeBytes,
                drive.IsReady ? drive.AvailableFreeSpace : 0, drive.IsReady ? drive.TotalSize : 0, items);
        }
        catch (Exception)
        {
            return new ResidueBackupVolume(root, false, storeBytes, 0, 0, items);
        }
    }

    private static string? SafeRoot(SelectiveResidueJournal journal, SelectiveResidueReceipt receipt)
    {
        try
        {
            return journal.Root(receipt.AlternateVolume);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool TryParseSelective(string value, out bool machine, out Guid id)
    {
        machine = value.StartsWith("machine:", StringComparison.Ordinal);
        var text = machine ? value[8..] : value.StartsWith("user:", StringComparison.Ordinal) ? value[5..] : value;
        return Guid.TryParseExact(text, "N", out id);
    }
}
