using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed partial class SelectiveResidueExecution
{
    internal Action? DuringTransferForTest { get; set; }
    private const string TransferChanged = "Message.TheQuarantinedContentChangedOrIsIncompleteRestore";

    private SelectiveResidueReceipt PreparePayloadLocation(SelectiveResidueJournal store, SelectiveResidueReceipt receipt, WindowsStartupFileMove.DirectoryPins pins)
    {
        if (!SameVolume(receipt.Path, store.Root(false)))
        {
            if (store.SourceVolumeStore(receipt.Path) is { } sourceStore)
            {
                try
                {
                    store.PinSourceVolumeStore(pins, sourceStore);
                    return receipt with { VolumeStore = sourceStore };
                }
                catch (Exception error) when (Expected(error))
                {
                    // The central protected journal is the only fallback in machine mode.
                    // No path supplied by a user receipt becomes an elevated storage location.
                }
            }

            if (store.HasAlternate && SameVolume(receipt.Path, store.Root(true)))
            {
                store.PinPayloadRoot(pins, alternate: true, create: true);
                return receipt with { AlternateVolume = true };
            }
            if (!store.Machine)
                throw new IOException(LocalizationService.Source("Message.QuarantineCrossVolume"));
        }
        if (!ResidueRecoveryIntegrity.Supports(store.Root(false)))
            throw new IOException(LocalizationService.Source("Uninstaller.Selective.VolumeUnsupported"));
        return receipt;
    }

    private void TransferToQuarantine(SelectiveResidueJournal store, ReviewedResidueSelection choice, ResidueItem current, SelectiveResidueReceipt receipt,
        GuardedFile file, CleanupFileIdentity identity, Action<SelectiveResidueReceipt> checkpoint, CancellationToken token,
        ProgramDataResiduePath? programData)
    {
        var path = receipt.Path;
        var parent = Path.GetDirectoryName(path)!;
        EnsureMachinePath(store, receipt, parent, path, requireProtectedPath: true, programData, file.Handle);
        var payload = store.Payload(receipt);
        var staging = payload + ".transfer";
        var metadata = ResidueFileTransfer.CaptureMetadata(path);
        var digest = ResidueFileTransfer.Digest(path, token, staging, DuringTransferForTest);
        using var backup = ResidueFileGuard.OpenForMove(staging, ResidueCategory.File, denyWrites: true);
        if (ResidueFileTransfer.Digest(staging, token) != digest)
            throw new IOException(LocalizationService.Source(TransferChanged));
        var backupIdentity = ResidueFileGuard.ReadRecoveryIdentity(staging, directory: false);
        ResidueFileGuard.RenameNoReplace(backup.Handle, payload);
        checkpoint(receipt with
        {
            State = SelectiveResidueState.BackedUp, Integrity = digest, Transfer = metadata, BackupIdentity = backupIdentity,
        });
        AfterBackupForTest?.Invoke();
        EnsureCurrent(choice, current, token);
        EnsureMachinePath(store, receipt, parent, path, requireProtectedPath: true, programData, file.Handle);
        if (ResidueFileTransfer.Digest(path, token) != digest ||
            !ResidueFileTransfer.MatchesMetadata(path, metadata) ||
            ResidueFileGuard.ReadCleanupIdentity(file.Handle, path) != identity)
            throw new IOException(LocalizationService.Source(Changed));
        token.ThrowIfCancellationRequested();
        if (!ResidueFileGuard.DeleteCleanupFile(file.Handle))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        file.Dispose();
        AfterFileMoveForTest?.Invoke();
        if (!IsAbsent(path) || ResidueFileTransfer.Digest(payload, CancellationToken.None) != digest ||
            ResidueFileGuard.ReadRecoveryIdentity(payload, directory: false) != backupIdentity)
            throw new IOException(LocalizationService.Source(Unverified));
    }

    private QuarantineRestoreResult RestoreTransfer(SelectiveResidueJournal store, SelectiveResidueReceipt receipt, CancellationToken token,
        ProgramDataResiduePath? programData)
    {
        var path = receipt.Path;
        var parent = Path.GetDirectoryName(path)!;
        var metadata = receipt.Transfer!;
        EnsureMachinePath(store, receipt, parent, null, requireProtectedPath: true, programData);
        if (programData is not null) ProgramDataResiduePath.VerifyRestoreDescriptor(metadata.Descriptor);
        if (ResidueFileGuard.ReadRecoveryIdentity(parent, directory: true) != receipt.ParentIdentity)
            return DestinationConflict();

        if (!IsAbsent(path))
        {
            if (receipt.State != SelectiveResidueState.Restoring || receipt.RestoredIdentity is null)
                return DestinationConflict();
            using var prior = ResidueFileGuard.OpenForMove(path, ResidueCategory.File, denyWrites: true,
                readSecurity: programData is not null);
            programData?.Verify(parent, path, prior.Handle);
            if (ResidueFileGuard.ReadRecoveryIdentity(path, directory: false) != receipt.RestoredIdentity ||
                !ResidueFileTransfer.MatchesMetadata(path, metadata) ||
                ResidueFileTransfer.Digest(path, token) != receipt.Integrity)
                return DestinationConflict();
            EnsureRecoveryContext(receipt, token);
            store.Save(receipt with { State = SelectiveResidueState.Restored });
            return Restored();
        }

        var payload = store.Payload(receipt);
        using var backup = ResidueFileGuard.OpenForMove(payload, ResidueCategory.File, denyWrites: true);
        if (ResidueFileGuard.ReadRecoveryIdentity(payload, directory: false) != receipt.BackupIdentity ||
            ResidueFileTransfer.Digest(payload, token) != receipt.Integrity)
            throw new IOException(LocalizationService.Source(TransferChanged));
        EnsureRecoveryContext(receipt, token);
        ResidueFileGuard.VerifyCanRestoreFileIn(parent);
        var staging = Path.Combine(parent, $".wincore-residue-{receipt.Id:N}-{Guid.NewGuid():N}.transfer");
        var stagingDescriptor = programData?.IsSharedRoot(parent) == true
            ? ProgramDataResiduePath.ProtectStagingDescriptor(metadata.Descriptor) : null;
        if (ResidueFileTransfer.Digest(payload, token, staging, DuringTransferForTest, stagingDescriptor) != receipt.Integrity)
            throw new IOException(LocalizationService.Source(TransferChanged));

        // The original ACL is applied only in the destination, after the copy has been flushed.
        ResidueFileTransfer.ApplyMetadata(staging, metadata);
        using var restored = ResidueFileGuard.OpenForMove(staging, ResidueCategory.File, denyWrites: true,
            readSecurity: programData is not null);
        EnsureMachinePath(store, receipt, parent, staging, requireProtectedPath: true, programData, restored.Handle);
        if (ResidueFileTransfer.Digest(staging, token) != receipt.Integrity ||
            !ResidueFileTransfer.MatchesMetadata(staging, metadata))
            throw new IOException(LocalizationService.Source(TransferChanged));
        EnsureRecoveryContext(receipt, token);
        receipt = receipt with
        {
            State = SelectiveResidueState.Restoring,
            RestoredIdentity = ResidueFileGuard.ReadRecoveryIdentity(staging, directory: false),
        };
        store.Save(receipt);
        programData?.Verify(parent, staging, restored.Handle);
        ResidueFileGuard.RenameNoReplace(restored.Handle, path);
        if (ResidueFileGuard.ReadRecoveryIdentity(path, directory: false) != receipt.RestoredIdentity ||
            !ResidueFileTransfer.MatchesMetadata(path, metadata))
            throw new IOException(LocalizationService.Source(Unverified));
        // Keep the independently verified backup until the quarantine has an explicit purge operation.
        store.Save(receipt with { State = SelectiveResidueState.Restored });
        return Restored();
    }

    private bool MatchesMovedFile(SelectiveResidueReceipt receipt, string path,
        ResidueFileTransfer.Metadata actual, CancellationToken token) =>
        ResidueFileGuard.ReadRecoveryIdentity(path, directory: false) == receipt.OriginalIdentity &&
        ResidueFileTransfer.MatchesMetadata(actual, receipt.MovedMetadata!, includeDescriptor: false) &&
        ResidueFileTransfer.Digest(path, token) == receipt.Integrity;

    private QuarantineRestoreResult RestoreMovedFile(SelectiveResidueJournal store, SelectiveResidueReceipt receipt, CancellationToken token,
        ProgramDataResiduePath? programData)
    {
        var path = receipt.Path;
        var parent = Path.GetDirectoryName(path)!;
        var payload = store.Payload(receipt);
        var metadata = receipt.MovedMetadata!;
        if (programData is not null) ProgramDataResiduePath.VerifyRestoreDescriptor(metadata.Descriptor);
        if (ResidueFileGuard.ReadRecoveryIdentity(parent, directory: true) != receipt.ParentIdentity)
            return DestinationConflict();

        var resuming = receipt.State == SelectiveResidueState.Restoring && IsAbsent(payload);
        if (IsAbsent(path) == resuming) return DestinationConflict();
        var current = resuming ? path : payload;
        using var file = ResidueFileGuard.OpenForMove(current, ResidueCategory.File, denyWrites: true,
            readSecurity: programData is not null);
        EnsureMachinePath(store, receipt, Path.GetDirectoryName(current)!, current, requireProtectedPath: true,
            resuming ? programData : null, file.Handle);
        var observed = ResidueFileTransfer.CaptureMetadata(current, ordinaryOnly: false);
        if (!MatchesMovedFile(receipt, current, observed, token) ||
            !resuming && receipt.BackupDescriptorDigest is { } expected && expected != Digest(observed.Descriptor))
            throw new IOException(LocalizationService.Source(TransferChanged));

        EnsureRecoveryContext(receipt, token);
        if (!resuming)
        {
            receipt = receipt with { State = SelectiveResidueState.Restoring };
            store.Save(receipt);
            programData?.Verify(parent, null);
            ResidueFileGuard.RenameNoReplace(file.Handle, path);
        }

        try
        {
            ResidueFileTransfer.ApplyMetadata(path, metadata, descriptorOnly: true);
            programData?.Verify(parent, path, file.Handle);
        }
        catch (Exception error) when (Expected(error))
        {
            // The handle still names the restored object. Only the private slot may receive it back.
            if (IsAbsent(payload))
            {
                ResidueFileGuard.RenameNoReplace(file.Handle, payload);
                var parked = ResidueFileTransfer.CaptureMetadata(payload, ordinaryOnly: false);
                store.Save(receipt with { State = SelectiveResidueState.BackedUp, BackupDescriptorDigest = Digest(parked.Descriptor) });
            }
            throw;
        }
        if (!IsAbsent(payload)) throw new IOException(LocalizationService.Source(Unverified));
        store.Save(receipt with { State = SelectiveResidueState.Restored });
        return Restored();
    }

    private static QuarantineRestoreResult Restored() =>
        new(QuarantineRestoreStatus.Restored, LocalizationService.Source("Message.ItemRestoredToItsOriginalLocation"), null);

    private static QuarantineRestoreResult DestinationConflict() =>
        new(QuarantineRestoreStatus.ConflictDestinationExists, LocalizationService.Source(Conflict), null);
}
