using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>
/// State of a selective receipt derived from the journal and from current evidence. History (recovery list),
/// Backups and the recovery itself use this single projection, so the three surfaces agree (E11-M01/B01).
/// </summary>
internal sealed record SelectiveAssessment(ResidueBackupState State, bool CanRecover, bool CanDiscard, string? Detail = null,
    object[]? DetailArgs = null)
{
    internal string? DetailText => Detail is null ? null : LocalizationService.Source(Detail, DetailArgs ?? []);

    internal static readonly SelectiveAssessment Unresolved = new(ResidueBackupState.Inconclusive, false, false,
        "Uninstaller.Backup.Detail.Unverifiable");
}

internal sealed partial class SelectiveResidueExecution
{
    private enum MemberEvidence { Removed, Preserved, Restored, Conflict, Missing }

    internal SelectiveAssessment Assess(SelectiveResidueReceipt receipt, IReadOnlyList<SelectiveResidueReceipt>? members = null) =>
        Assess(journal, registry, receipt, members ?? (receipt.Tree
            ? journal.GetReceipts().Where(member => member.TreeId == receipt.Id).ToArray()
            : []));

    internal static SelectiveAssessment Assess(SelectiveResidueJournal journal, ResidueRegistryMutation registry,
        SelectiveResidueReceipt receipt, IReadOnlyList<SelectiveResidueReceipt> members)
    {
        // A started discard bars recovery of a partial group; only a new discard attempt resolves it.
        if (receipt.State == SelectiveResidueState.Discarding || members.Any(m => m.State == SelectiveResidueState.Discarding))
            return new(ResidueBackupState.Inconclusive, false, false, "Uninstaller.Backup.DiscardIncomplete");
        try
        {
            if (receipt.Tree) return AssessTree(journal, receipt, members);
            var registryItem = receipt.Category is Models.ResidueCategory.RegistryKey or Models.ResidueCategory.RegistryValue;
            if (receipt.RegistryRenamed && !registryItem) return SelectiveAssessment.Unresolved;
            return receipt.Category switch
            {
                Models.ResidueCategory.RegistryKey or Models.ResidueCategory.RegistryValue => receipt.RegistryRenamed
                    ? AssessRenamed(journal, registry, receipt) : AssessTransacted(journal, registry, receipt),
                _ => AssessEntry(journal, receipt),
            };
        }
        catch (Exception ex) when (Expected(ex))
        {
            return SelectiveAssessment.Unresolved;
        }
    }

    private static SelectiveAssessment AssessRenamed(SelectiveResidueJournal journal, ResidueRegistryMutation registry,
        SelectiveResidueReceipt receipt)
    {
        if (receipt.State == SelectiveResidueState.Restored) return new(ResidueBackupState.Recovered, false, true);
        if (receipt.State is SelectiveResidueState.Blocked or SelectiveResidueState.Canceled)
            return new(ResidueBackupState.NotChanged, false, true);
        if (ReadRegistryBackup(journal, receipt) is not { } backup)
            return new(ResidueBackupState.Inconclusive, false, false, "Uninstaller.Backup.Detail.BackupInvalid");
        var restoring = receipt.State == SelectiveResidueState.Restoring || receipt.RegistryMove == SelectiveRegistryMove.Original;
        if (InterruptedCopy(receipt, backup, registry, restoring) is { } interrupted) return interrupted;
        return registry.Observe(receipt, backup) switch
        {
            SelectiveRegistryObservation.Parked => new(ResidueBackupState.Available, true, false,
                receipt.State == SelectiveResidueState.Removed ? null : "Uninstaller.Backup.Detail.Reconciled"),
            SelectiveRegistryObservation.Conflict => new(ResidueBackupState.Conflict, false, false, "Uninstaller.Backup.Detail.Conflict"),
            // The journal records the restore and the original holds exactly the backup: the recovery completed.
            SelectiveRegistryObservation.OriginalPresent when restoring =>
                new(ResidueBackupState.Recovered, true, true, "Uninstaller.Backup.Detail.Reconciled"),
            // No rename was confirmed: the operation stopped before moving the key, which is still in place.
            SelectiveRegistryObservation.OriginalPresent when receipt.RegistryMove == SelectiveRegistryMove.None &&
                receipt.State is SelectiveResidueState.Failed or SelectiveResidueState.BackedUp or
                    SelectiveResidueState.Checking or SelectiveResidueState.Selected =>
                new(ResidueBackupState.NotChanged, false, true, "Uninstaller.Backup.Detail.OriginalPreserved"),
            // A confirmed or unrecorded move followed by an identical original cannot be told apart from a recreation.
            SelectiveRegistryObservation.OriginalPresent => new(ResidueBackupState.Inconclusive, false, false,
                "Uninstaller.Backup.Detail.OriginalPresentUnproven"),
            // Recovery of a transacted removal stopped before the key was rebuilt under its quarantine name.
            SelectiveRegistryObservation.Missing when restoring && receipt.RegistryGuardStamp is not null &&
                receipt.RegistryMove == SelectiveRegistryMove.None => new(ResidueBackupState.Pending, true, false),
            SelectiveRegistryObservation.ParkedChanged => new(ResidueBackupState.Inconclusive, false, false,
                "Uninstaller.Backup.Detail.ParkedChanged"),
            SelectiveRegistryObservation.OriginalChanged => new(ResidueBackupState.Inconclusive, false, false,
                "Uninstaller.Backup.Detail.OriginalChanged"),
            SelectiveRegistryObservation.Missing => new(ResidueBackupState.Inconclusive, false, false,
                "Uninstaller.Backup.Detail.Missing"),
            _ => SelectiveAssessment.Unresolved,
        };
    }

    /// <summary>
    /// States a no-KTM move leaves when interrupted between creating the copy and deleting the source (E15A-M01).
    /// The quarantine name is reserved for this receipt, the journal says which direction was running, and a copy
    /// that holds nothing beyond the backup can be removed without losing data. Anything else stays as observed.
    /// </summary>
    internal static SelectiveAssessment? InterruptedCopy(SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup,
        ResidueRegistryMutation registry, bool restoring)
    {
        if (receipt.Category != Models.ResidueCategory.RegistryKey || registry.ObserveLeaves(receipt, backup) is not { } leaves)
            return null;
        var (parked, original) = leaves;
        var copy = parked is SelectiveLeafEvidence.Same or SelectiveLeafEvidence.Contained;
        // Removal stopped before deleting the original: nothing was removed; discarding drops the incomplete copy.
        if (!restoring && receipt.RegistryMove == SelectiveRegistryMove.None && copy && original != SelectiveLeafEvidence.Absent &&
            receipt.State is SelectiveResidueState.Selected or SelectiveResidueState.Checking or
                SelectiveResidueState.BackedUp or SelectiveResidueState.Failed)
            return new(ResidueBackupState.NotChanged, false, true, "Uninstaller.Backup.Detail.InterruptedCopy");
        // Recovery stopped before deleting the parked key: recovering again replaces the incomplete copy at the original name.
        if (restoring && parked == SelectiveLeafEvidence.Same &&
            original is SelectiveLeafEvidence.Same or SelectiveLeafEvidence.Contained)
            return new(ResidueBackupState.Available, true, false, "Uninstaller.Backup.Detail.InterruptedRestore");
        // No-KTM recovery of a transacted removal stopped while rebuilding the key under its quarantine name: recovering
        // again finishes that key, which keeps the parent's guard stamp, and moves it.
        if (restoring && receipt is { RegistryMove: SelectiveRegistryMove.None, RegistryGuardStamp: not null } &&
            parked == SelectiveLeafEvidence.Contained && original == SelectiveLeafEvidence.Absent)
            return new(ResidueBackupState.Pending, true, false, "Uninstaller.Backup.Detail.InterruptedRestore");
        return null;
    }

    private static SelectiveAssessment AssessTransacted(SelectiveResidueJournal journal, ResidueRegistryMutation registry,
        SelectiveResidueReceipt receipt)
    {
        switch (receipt.State)
        {
            case SelectiveResidueState.Removed:
                return new(ResidueBackupState.Available, receipt.RegistryGuardStamp is not null, true);
            case SelectiveResidueState.Restored:
                return new(ResidueBackupState.Recovered, false, true);
            case SelectiveResidueState.Blocked or SelectiveResidueState.Canceled:
                return new(ResidueBackupState.NotChanged, false, true);
        }
        if (receipt.Integrity is null) return new(ResidueBackupState.NotChanged, false, true);
        if (ReadRegistryBackup(journal, receipt) is not { } backup)
            return new(ResidueBackupState.Inconclusive, false, false, "Uninstaller.Backup.Detail.BackupInvalid");
        var target = registry.InspectTarget(receipt, backup);
        if (receipt.State == SelectiveResidueState.Restoring)
            return target switch
            {
                true => new(ResidueBackupState.Recovered, true, true, "Uninstaller.Backup.Detail.Reconciled"),
                null => new(ResidueBackupState.Pending, receipt.RegistryGuardStamp is not null, false),
                false => new(ResidueBackupState.Conflict, false, false, "Uninstaller.Backup.Detail.Conflict"),
            };
        return target switch
        {
            // The transaction never committed: the value or key is still exactly as backed up.
            true => new(ResidueBackupState.NotChanged, false, true, "Uninstaller.Backup.Detail.OriginalPreserved"),
            // Committed without a confirmed receipt: preserved, recovery needs the parent stamp it never recorded.
            null => new(ResidueBackupState.Inconclusive, false, false, "Uninstaller.Backup.Detail.RemovedUnconfirmed"),
            false => new(ResidueBackupState.Inconclusive, false, false, "Uninstaller.Backup.Detail.OriginalChanged"),
        };
    }

    private static SelectiveAssessment AssessEntry(SelectiveResidueJournal journal, SelectiveResidueReceipt receipt)
    {
        var directory = receipt.Category == Models.ResidueCategory.Folder;
        switch (receipt.State)
        {
            case SelectiveResidueState.Restored:
                return new(ResidueBackupState.Recovered, false, true);
            case SelectiveResidueState.Blocked or SelectiveResidueState.Canceled:
                return new(ResidueBackupState.NotChanged, false, true);
            case SelectiveResidueState.Inconclusive:
                return new(ResidueBackupState.Inconclusive, false, false);
        }
        if (receipt.Integrity is null || receipt.ParentIdentity is null && !directory)
            return receipt.State is SelectiveResidueState.Selected or SelectiveResidueState.Checking or SelectiveResidueState.Failed
                ? new(ResidueBackupState.NotChanged, false, true) : SelectiveAssessment.Unresolved;
        // Cross-volume transfers carry their own checkpoints; their recovery resumes from the recorded phase.
        if (receipt.Transfer is not null || receipt.VolumeStore is not null)
            return receipt.State == SelectiveResidueState.Removed
                ? new(ResidueBackupState.Available, true, true)
                : new(ResidueBackupState.Pending, receipt.State is SelectiveResidueState.BackedUp or
                    SelectiveResidueState.Restoring or SelectiveResidueState.Failed, false);
        return Evidence(journal, receipt, directory) switch
        {
            // The payload is verified by the recovery itself; until then an interrupted move stays pending.
            MemberEvidence.Removed => receipt.State == SelectiveResidueState.Removed
                ? new(ResidueBackupState.Available, true, true)
                : new(ResidueBackupState.Pending, true, false, "Uninstaller.Backup.Detail.Interrupted"),
            MemberEvidence.Restored => new(ResidueBackupState.Recovered, true, true, "Uninstaller.Backup.Detail.Reconciled"),
            MemberEvidence.Preserved => new(ResidueBackupState.NotChanged, false,
                receipt.State is not (SelectiveResidueState.Removed or SelectiveResidueState.Restoring),
                "Uninstaller.Backup.Detail.OriginalPreserved"),
            MemberEvidence.Conflict => new(ResidueBackupState.Conflict, false, false, "Uninstaller.Backup.Detail.Conflict"),
            _ => new(ResidueBackupState.Inconclusive, false, false, "Uninstaller.Backup.Detail.Missing"),
        };
    }

    private static SelectiveAssessment AssessTree(SelectiveResidueJournal journal, SelectiveResidueReceipt receipt,
        IReadOnlyList<SelectiveResidueReceipt> members)
    {
        if (receipt.State == SelectiveResidueState.Restored) return new(ResidueBackupState.Recovered, false, true);
        if (members.Count == 0)
            return receipt.State is SelectiveResidueState.Canceled or SelectiveResidueState.Failed or SelectiveResidueState.Blocked
                ? new(ResidueBackupState.NotChanged, false, true) : SelectiveAssessment.Unresolved;
        int removed = 0, preserved = 0, restored = 0, uncertain = 0;
        foreach (var member in members)
        {
            switch (member.State)
            {
                case SelectiveResidueState.Removed: removed++; continue;
                case SelectiveResidueState.Restored: restored++; continue;
                case SelectiveResidueState.Selected or SelectiveResidueState.Checking or SelectiveResidueState.Canceled or
                    SelectiveResidueState.Blocked:
                    preserved++; continue;
            }
            switch (Evidence(journal, member, member.Category == Models.ResidueCategory.Folder))
            {
                case MemberEvidence.Removed: removed++; break;
                case MemberEvidence.Preserved: preserved++; break;
                case MemberEvidence.Restored: restored++; break;
                default: uncertain++; break;
            }
        }
        const string detail = "Uninstaller.Backup.Detail.Partial";
        object[] counts = [removed, preserved, uncertain, restored];
        // Discard needs every member settled by the executor: a stale intermediate state may hide a moved item.
        var settled = members.All(m => m.State is SelectiveResidueState.Removed or SelectiveResidueState.Restored or
            SelectiveResidueState.Canceled or SelectiveResidueState.Blocked);
        if (removed + uncertain == 0)
            return restored > 0
                ? new(ResidueBackupState.Recovered, receipt.State == SelectiveResidueState.Restoring, settled, detail, counts)
                : new(ResidueBackupState.NotChanged, false, settled, detail, counts);
        if (receipt.State == SelectiveResidueState.Restoring || restored > 0)
            return new(ResidueBackupState.Partial, true, false, detail, counts);
        if (preserved + uncertain == 0)
            return new(ResidueBackupState.Available, true, settled, receipt.State == SelectiveResidueState.Removed ? null : detail, counts);
        return new(ResidueBackupState.Partial, true, settled && uncertain == 0, detail, counts);
    }

    // Same-volume file or empty directory: where the item is now, compared with the receipt's identities.
    private static MemberEvidence Evidence(SelectiveResidueJournal journal, SelectiveResidueReceipt receipt, bool directory)
    {
        var payload = journal.TryPayload(receipt);
        var parked = payload is not null && (File.Exists(payload) || Directory.Exists(payload));
        var original = File.Exists(receipt.Path) || Directory.Exists(receipt.Path);
        // After a confirmed removal, whatever occupies the original path is a newcomer.
        if (original && receipt.State == SelectiveResidueState.Removed) return MemberEvidence.Conflict;
        if (directory)
        {
            // An empty directory is deleted, not moved: its payload is metadata or, in the older route, a backup copy.
            if (!original) return receipt.DirectoryMetadata is not null || parked ? MemberEvidence.Removed : MemberEvidence.Missing;
            var current = ResidueFileGuard.ReadRecoveryIdentity(receipt.Path, directory: true);
            if (receipt.State == SelectiveResidueState.Restoring)
                return (receipt.RestoredIdentity is { } restored ? current == restored : !parked)
                    ? MemberEvidence.Restored : MemberEvidence.Conflict;
            return receipt.OriginalIdentity is null || current == receipt.OriginalIdentity
                ? MemberEvidence.Preserved : MemberEvidence.Conflict;
        }
        if (!original) return parked ? MemberEvidence.Removed : MemberEvidence.Missing;
        if (receipt.State == SelectiveResidueState.Restoring && !parked) return MemberEvidence.Restored;
        if (!parked && receipt.OriginalIdentity is not null &&
            ResidueFileGuard.ReadRecoveryIdentity(receipt.Path, directory: false) == receipt.OriginalIdentity)
            return MemberEvidence.Preserved;
        return parked ? MemberEvidence.Conflict : MemberEvidence.Missing;
    }

    internal static SelectiveRegistryBackup? ReadRegistryBackup(SelectiveResidueJournal journal, SelectiveResidueReceipt receipt)
    {
        if (receipt.Integrity is null) return null;
        try
        {
            using var stream = SelectiveResidueJournal.OpenPlain(journal.Payload(receipt.Id));
            if (stream.Length > 2 * 1024 * 1024 || Convert.ToHexString(SHA256.HashData(stream)) != receipt.Integrity)
                return null;
            stream.Position = 0;
            return JsonSerializer.Deserialize<SelectiveRegistryBackup>(stream);
        }
        catch (Exception ex) when (Expected(ex))
        {
            return null;
        }
    }
}
