using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed partial class SelectiveResidueExecution
{
    internal Action? BeforeEmptyDirectoryDeleteForTest { get; set; }

    private void RemoveEmptyDirectory(SelectiveResidueJournal store, ReviewedResidueSelection choice, ResidueItem current, SelectiveResidueReceipt receipt,
        Action<SelectiveResidueReceipt> checkpoint, CancellationToken token)
    {
        var path = receipt.Path;
        if (FileProtection(path, receipt.MachineScope) is { } protection)
            throw new IOException(LocalizationService.Source(protection));
        if (!rules.IsInsideApprovedScope(path, choice.Target.Location) || current.Investigation is not
            { Children.Count: 0, DirectoryIdentity: { } identity, ParentIdentity: { } parentIdentity, EmptyDirectoryFingerprint: { } expected })
            throw FolderChanged();

        var parent = Path.GetDirectoryName(path)!;
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(parent);
        using var programData = PinProgramData(store, parent);
        EnsureMachinePath(store, receipt, parent, path, programData: programData);
        ResidueFileGuard.VerifyCanRestoreFileIn(parent, restoreDirectory: true);
        if (ResidueFileGuard.ReadRecoveryIdentity(parent, directory: true) != parentIdentity)
            throw FolderChanged();

        if (!store.Machine) receipt = PreparePayloadLocation(store, receipt, pins);
        if (store.Machine)
        {
            var metadata = EmptyResidueDirectory.Capture(path);
            SelectiveResidueReceipt initial;
            using (var handle = ResidueFileGuard.OpenCleanupFile(path, deleting: false))
            {
                if (metadata.Fingerprint() != expected || ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, path) != identity)
                    throw FolderChanged();
                initial = receipt with
                {
                    ParentIdentity = parentIdentity,
                    OriginalIdentity = ResidueFileGuard.ReadRecoveryIdentity(handle, path, directory: true),
                };
            }
            // The inspection handle must be closed for NTFS to finish the deletion before the absence check.
            RemoveDirectoryMetadata(store, choice, current, initial, metadata, checkpoint, token, programData);
            return;
        }
        var payload = store.Payload(receipt);
        var alternate = receipt.AlternateVolume;

        using (var directory = ResidueFileGuard.OpenForMove(path, ResidueCategory.Folder, denyWrites: true))
        {
            if (directory.VolumeSerial != ResidueFileGuard.GetVolumeSerial(store.Root(alternate)) ||
                ResidueFileGuard.ReadCleanupDirectoryIdentity(directory.Handle, path) != identity)
                throw FolderChanged();
            var metadata = EmptyResidueDirectory.Capture(path);
            if (metadata.Fingerprint() != expected) throw FolderChanged();

            metadata.CreateVerifiedBackup(payload, parent, receipt.Id);
            using var backup = ResidueFileGuard.OpenForMove(payload, ResidueCategory.Folder, denyWrites: true);
            var integrity = EmptyResidueDirectory.BackupFingerprint(payload);
            checkpoint(receipt with
            {
                State = SelectiveResidueState.BackedUp, Integrity = integrity, ParentIdentity = parentIdentity,
                AlternateVolume = alternate,
            });
            AfterBackupForTest?.Invoke();
            EnsureCurrent(choice, current, token);
            if (ResidueFileGuard.ReadCleanupDirectoryIdentity(directory.Handle, path) != identity ||
                EmptyResidueDirectory.Capture(path).Fingerprint() != expected ||
                EmptyResidueDirectory.BackupFingerprint(payload) != integrity)
                throw FolderChanged();

            // Even if a child appears after the last comparison, this operation cannot remove it.
            BeforeEmptyDirectoryDeleteForTest?.Invoke();
            ResidueFileGuard.DeleteEmptyDirectory(directory);
        }

        AfterFileMoveForTest?.Invoke();
        if (!IsAbsent(path)) throw new IOException(LocalizationService.Source(Unverified));
    }

    private bool VerifyDirectoryBackup(SelectiveResidueJournal store, SelectiveResidueReceipt receipt)
    {
        try
        {
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            store.PinPayloadRoot(pins, receipt.AlternateVolume);
            var payload = store.Payload(receipt.Id, receipt.AlternateVolume);
            return EmptyResidueDirectory.BackupFingerprint(payload) == receipt.Integrity;
        }
        catch (Exception ex) when (Expected(ex))
        {
            return false;
        }
    }

    private QuarantineRestoreResult RestoreEmptyDirectory(SelectiveResidueJournal store, SelectiveResidueReceipt receipt, CancellationToken token)
    {
        var path = receipt.Path;
        if (FileProtection(path) is { } protection)
            throw new IOException(LocalizationService.Source(protection));
        var parent = Path.GetDirectoryName(path)!;
        var payload = store.Payload(receipt.Id, receipt.AlternateVolume);

        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(parent);
        store.PinPayloadRoot(pins, receipt.AlternateVolume);
        EnsureMachinePath(store, receipt, parent, null);
        if (!IsAbsent(path) || ResidueFileGuard.ReadRecoveryIdentity(parent, directory: true) != receipt.ParentIdentity)
            return new(QuarantineRestoreStatus.ConflictDestinationExists, LocalizationService.Source(Conflict), null);
        ResidueFileGuard.VerifyCanRestoreFileIn(parent, restoreDirectory: true);
        using var backup = ResidueFileGuard.OpenForMove(payload, ResidueCategory.Folder, denyWrites: true);
        if (EmptyResidueDirectory.BackupFingerprint(payload) != receipt.Integrity)
            throw new IOException(LocalizationService.Source("Message.TheQuarantinedContentChangedOrIsIncompleteRestore"));
        EnsureRecoveryContext(receipt, token);
        store.Save(receipt with { State = SelectiveResidueState.Restoring });
        ResidueFileGuard.RenameNoReplace(backup.Handle, path);
        if (EmptyResidueDirectory.BackupFingerprint(path) != receipt.Integrity || !IsAbsent(payload))
            throw new IOException(LocalizationService.Source(Unverified));
        store.Save(receipt with { State = SelectiveResidueState.Restored });
        return new(QuarantineRestoreStatus.Restored, LocalizationService.Source("Message.ItemRestoredToItsOriginalLocation"), null);
    }

    private static IOException FolderChanged() => new(LocalizationService.Source("Uninstaller.Selective.FolderChanged"));
}
