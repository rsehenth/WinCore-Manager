using System.IO;
using System.Text.Json;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>A tree stopped after at least one member left with a verified backup (E11-M01).</summary>
internal sealed class SelectiveTreePartialException(string message, bool canceled, Exception cause) : IOException(message, cause)
{
    internal bool Canceled { get; } = canceled;
}

internal sealed partial class SelectiveResidueExecution
{
    private sealed record TreeMember(ResidueItem Item, SelectiveResidueReceipt Receipt, EmptyResidueDirectory? Metadata);

    private void RemoveTree(SelectiveResidueJournal store, ReviewedResidueSelection choice, ResidueItem current, PostUninstallReview review,
        SelectiveResidueReceipt operation, Action<SelectiveResidueReceipt> checkpoint, CancellationToken token)
    {
        var available = review.Items.Where(item => !item.IsRegistry &&
                ResiduePathRules.IsSameOrUnder(item.Location, current.Location))
            .ToDictionary(item => item.Location, StringComparer.OrdinalIgnoreCase);
        var members = new List<TreeMember>();
        Plan(current, Path.GetDirectoryName(current.Location)!);
        foreach (var member in members) store.Save(member.Receipt, first: true);
        checkpoint(operation with { Tree = true, State = SelectiveResidueState.BackedUp });

        // Files and child directories go first. The kernel arbitrates directory emptiness at deletion.
        try
        {
            foreach (var member in members.AsEnumerable().Reverse())
            {
                var selection = choice with { Item = member.Item };
                void Save(SelectiveResidueReceipt next) => store.Save(next);
                if (member.Metadata is { } metadata)
                    RemoveDirectoryMetadata(store, selection, member.Item, member.Receipt, metadata, Save, token);
                else
                    MoveFile(store, selection, member.Item, member.Receipt, Save, token);
                var committed = store.Read(member.Receipt.Id);
                store.Save(committed with { State = SelectiveResidueState.Removed });
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException || Expected(ex))
        {
            var canceled = ex is OperationCanceledException;
            var (removed, preserved, uncertain) = SettleTree(store, members, canceled ? Canceled : "Uninstaller.Selective.TreeStopped");
            if (removed + uncertain == 0) throw;
            throw new SelectiveTreePartialException(LocalizationService.Source("Uninstaller.Selective.TreePartial",
                removed, preserved, uncertain, canceled ? LocalizationService.Source(Canceled) : ex.Message), canceled, ex);
        }

        void Plan(ResidueItem item, string parent)
        {
            token.ThrowIfCancellationRequested();
            if (members.Count >= ResidueQuarantineService.MaxTreeEntries ||
                item.Policy is not { CanSelect: true } decision ||
                decision.RequiresAdditionalConsent && choice.Item.Policy?.RequiresAdditionalConsent != true ||
                item.Investigation is not { ParentIdentity: { } parentIdentity } evidence ||
                UnsupportedReason(item, choice.Target) is not null || IsMachine(item, choice.Target) != store.Machine)
                throw FolderChanged();

            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(parent);
            if (ResidueFileGuard.ReadRecoveryIdentity(parent, directory: true) != parentIdentity)
                throw FolderChanged();
            var directory = item.Category == ResidueCategory.Folder;
            using var programData = PinProgramData(store, parent);
            EnsureMachinePath(store, operation, parent, item.Location, requireProtectedPath: true, programData);
            var identity = ResidueFileGuard.ReadRecoveryIdentity(item.Location, directory);
            var receipt = NewReceipt(choice with { Item = item }, operation.OperationId, operation.OwnerSid) with
            {
                TreeId = operation.Id, OriginalIdentity = identity, ParentIdentity = parentIdentity,
            };
            if (!directory)
            {
                using var file = ResidueFileGuard.OpenCleanupFile(item.Location, deleting: false);
                if (ResidueFileGuard.ReadCleanupIdentity(file, item.Location) != evidence.FileIdentity)
                    throw FolderChanged();
                members.Add(new(item, receipt, null));
                return;
            }

            pins.Pin(item.Location);
            using var handle = ResidueFileGuard.OpenCleanupFile(item.Location, deleting: false);
            var metadata = EmptyResidueDirectory.Capture(item.Location, requireEmpty: false);
            if (metadata.Fingerprint() != evidence.EmptyDirectoryFingerprint ||
                ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, item.Location) != evidence.DirectoryIdentity)
                throw FolderChanged();
            var children = Directory.EnumerateFileSystemEntries(item.Location).Take(evidence.Children.Count + 1)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (children.Count != evidence.Children.Count || !children.SetEquals(evidence.Children))
                throw FolderChanged();
            members.Add(new(item, receipt, metadata));
            foreach (var child in evidence.Children)
            {
                if (!available.TryGetValue(child, out var eligible) || eligible.IsRegistry ||
                    !PathsEqual(Path.GetDirectoryName(eligible.Location), item.Location))
                    throw FolderChanged();
                Plan(eligible, item.Location);
            }
        }
    }

    // Members the stop left untouched are marked as preserved; a member whose result cannot be read from the
    // filesystem keeps its backup checkpoint for recovery and reconciliation.
    private (int Removed, int Preserved, int Uncertain) SettleTree(SelectiveResidueJournal store, IEnumerable<TreeMember> members, string reason)
    {
        int removed = 0, preserved = 0, uncertain = 0;
        foreach (var member in members)
        {
            try
            {
                var current = store.Read(member.Receipt.Id);
                if (current.State == SelectiveResidueState.Removed)
                {
                    removed++;
                }
                else if (current.State is SelectiveResidueState.Selected or SelectiveResidueState.Checking ||
                    current.State == SelectiveResidueState.BackedUp && OriginalStillPresent(current, member.Metadata is not null) &&
                    (member.Metadata is not null || store.TryPayload(current) is not { } payload || IsAbsent(payload)))
                {
                    store.Save(current with { State = SelectiveResidueState.Canceled, Message = LocalizationService.Source(reason) });
                    preserved++;
                }
                else
                {
                    uncertain++;
                }
            }
            catch (Exception ex) when (Expected(ex))
            {
                uncertain++;
            }
        }
        return (removed, preserved, uncertain);
    }

    private void RemoveDirectoryMetadata(SelectiveResidueJournal store, ReviewedResidueSelection choice, ResidueItem item, SelectiveResidueReceipt receipt,
        EmptyResidueDirectory metadata, Action<SelectiveResidueReceipt> checkpoint, CancellationToken token,
        ProgramDataResiduePath? inheritedProgramData = null)
    {
        var path = receipt.Path;
        var parent = Path.GetDirectoryName(path)!;
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(parent);
        using var ownedProgramData = inheritedProgramData is null ? PinProgramData(store, parent) : null;
        var programData = inheritedProgramData ?? ownedProgramData;
        EnsureMachinePath(store, receipt, parent, path, requireProtectedPath: true, programData);
        ResidueFileGuard.VerifyCanRestoreFileIn(parent, restoreDirectory: true);
        if (FileProtection(path, receipt.MachineScope) is not null ||
            !rules.IsInsideApprovedScope(path, choice.Target.Location) ||
            ResidueFileGuard.ReadRecoveryIdentity(parent, directory: true) != receipt.ParentIdentity)
            throw FolderChanged();

        using (var directory = ResidueFileGuard.OpenForMove(path, ResidueCategory.Folder, denyWrites: true,
            readSecurity: programData is not null))
        {
            VerifyEmpty();
            var bytes = JsonSerializer.SerializeToUtf8Bytes(metadata);
            store.SavePayload(receipt.Id, bytes);
            var digest = Digest(bytes);
            using var verified = ReadPayload(store, receipt, digest, maxLength: 64 * 1024);
            checkpoint(receipt with { State = SelectiveResidueState.BackedUp, Integrity = digest, DirectoryMetadata = metadata });
            AfterBackupForTest?.Invoke();
            EnsureCurrent(choice, item, token);
            EnsureMachinePath(store, receipt, parent, path, requireProtectedPath: true, programData, directory.Handle);
            VerifyEmpty();
            BeforeEmptyDirectoryDeleteForTest?.Invoke();
            ResidueFileGuard.DeleteEmptyDirectory(directory);
        }
        AfterFileMoveForTest?.Invoke();
        if (!IsAbsent(path)) throw new IOException(LocalizationService.Source(Unverified));

        void VerifyEmpty()
        {
            var actual = EmptyResidueDirectory.Capture(path);
            // Moving the approved children changes LastWrite. Keep the investigated value for recovery.
            if (receipt.TreeId is not null) actual = actual with { LastWrite = metadata.LastWrite };
            if (ResidueFileGuard.ReadRecoveryIdentity(path, directory: true) != receipt.OriginalIdentity ||
                actual.Fingerprint() != metadata.Fingerprint())
                throw FolderChanged();
        }
    }

    private QuarantineRestoreResult RestoreDirectoryMetadata(SelectiveResidueJournal store, SelectiveResidueReceipt receipt, CancellationToken token)
    {
        var path = receipt.Path;
        if (FileProtection(path, receipt.MachineScope) is { } protection)
            throw new IOException(LocalizationService.Source(protection));
        var parent = Path.GetDirectoryName(path)!;
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(parent);
        using var programData = PinProgramData(store, parent);
        EnsureMachinePath(store, receipt, parent, null, requireProtectedPath: true, programData);
        if (ResidueFileGuard.ReadRecoveryIdentity(parent, directory: true) != receipt.ParentIdentity)
            return DestinationConflict();
        using var backup = ReadPayload(store, receipt, receipt.Integrity!, maxLength: 64 * 1024);
        var metadata = JsonSerializer.Deserialize<EmptyResidueDirectory>(backup) ?? throw new IOException();
        if (metadata.Fingerprint() != receipt.DirectoryMetadata?.Fingerprint())
            throw new IOException(LocalizationService.Source(TransferChanged));
        if (programData is not null) ProgramDataResiduePath.VerifyRestoreDescriptor(metadata.Security);

        if (!IsAbsent(path))
        {
            if (receipt.State != SelectiveResidueState.Restoring || receipt.RestoredIdentity is null)
                return DestinationConflict();
            using var existing = ResidueFileGuard.OpenForMove(path, ResidueCategory.Folder, denyWrites: true,
                readSecurity: programData is not null);
            programData?.Verify(parent, path, existing.Handle);
            if (ResidueFileGuard.ReadRecoveryIdentity(path, directory: true) != receipt.RestoredIdentity ||
                EmptyResidueDirectory.Capture(path).Fingerprint() != metadata.Fingerprint())
                return DestinationConflict();
        }
        else
        {
            ResidueFileGuard.VerifyCanRestoreFileIn(parent, restoreDirectory: true);
            EnsureRecoveryContext(receipt, token);
            metadata.CreateVerifiedBackup(path, parent, Guid.NewGuid(), identity =>
            {
                EnsureRecoveryContext(receipt, token);
                programData?.Verify(parent, null);
                receipt = receipt with { State = SelectiveResidueState.Restoring, RestoredIdentity = identity };
                store.Save(receipt);
            }, protectStaging: programData?.IsSharedRoot(parent) == true);
        }
        store.Save(receipt with { State = SelectiveResidueState.Restored });
        return Restored();
    }

    private QuarantineRestoreResult RestoreTree(SelectiveResidueJournal store, SelectiveResidueReceipt operation, CancellationToken token)
    {
        EnsureRecoveryContext(operation, token);
        var members = store.ReadReceipts().Where(member => member.TreeId == operation.Id &&
                member.OwnerSid == operation.OwnerSid && member.OperationId == operation.OperationId &&
                ResiduePathRules.IsSameOrUnder(member.Path, operation.Path))
            .OrderBy(member => member.Path.Length).ToArray();
        // Each member must belong to the store that authorized the operation, not only the tree root.
        if (members.Length == 0 || members.Any(member => !ReferenceEquals(JournalFor(member), store))) throw FolderChanged();
        var restoredDirectories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pending = new List<QuarantineRestoreResult>();
        store.Save(operation with { State = SelectiveResidueState.Restoring });
        foreach (var entry in members)
        {
            token.ThrowIfCancellationRequested();
            var directory = entry.Category == ResidueCategory.Folder;
            try
            {
                if (entry.State != SelectiveResidueState.Restored && entry.Integrity is not null &&
                    !OriginalStillPresent(entry, directory))
                {
                    var parent = Path.GetDirectoryName(entry.Path)!;
                    var effective = restoredDirectories.TryGetValue(parent, out var restoredParent)
                        ? entry with { ParentIdentity = restoredParent } : entry;
                    var result = directory ? RestoreDirectoryMetadata(store, effective, token) : RestoreFile(store, effective, token);
                    if (result.Status != QuarantineRestoreStatus.Restored) pending.Add(result);
                }

                if (directory && store.Read(entry.Id) is { State: SelectiveResidueState.Restored, RestoredIdentity: { } restored })
                    restoredDirectories[entry.Path] = restored;
            }
            catch (Exception ex) when (Expected(ex))
            {
                pending.Add(new(QuarantineRestoreStatus.Failed, ex.Message, null));
            }
        }
        if (pending.Count > 0)
        {
            var reason = pending[0];
            var message = LocalizationService.Source("Uninstaller.Selective.TreeRestorePending", pending.Count, reason.Message);
            store.Save(operation with { State = SelectiveResidueState.Restoring, Message = message });
            return new(reason.Status, message, null);
        }

        // Restoring the children changes parent LastWrite. Reset it only on directories created by this receipt.
        var plannedPaths = members.Select(member => member.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in members.Reverse())
        {
            if (entry.DirectoryMetadata is not { } metadata || !restoredDirectories.TryGetValue(entry.Path, out var identity))
                continue;
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(entry.Path);
            var parent = Path.GetDirectoryName(entry.Path)!;
            using var programData = PinProgramData(store, parent);
            programData?.Verify(parent, entry.Path);
            if (Directory.EnumerateFileSystemEntries(entry.Path).All(plannedPaths.Contains))
                ResidueFileGuard.RestoreDirectoryLastWrite(entry.Path, identity, metadata.LastWrite);
        }
        store.Save(operation with { State = SelectiveResidueState.Restored, Message = null });
        return Restored();
    }

    private static bool OriginalStillPresent(SelectiveResidueReceipt receipt, bool directory)
    {
        if (receipt.State == SelectiveResidueState.Removed || receipt.State == SelectiveResidueState.Restoring ||
            receipt.OriginalIdentity is null || !File.Exists(receipt.Path) && !Directory.Exists(receipt.Path))
            return false;
        return ResidueFileGuard.ReadRecoveryIdentity(receipt.Path, directory) == receipt.OriginalIdentity;
    }
}
