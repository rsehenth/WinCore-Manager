using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed record ReviewedResidueSelection(PostUninstallTarget Target, ResidueItem Item, bool ConsentGranted);

/// <summary>
/// Selective execution and recovery. The standard instance handles profile items with the user journal. The elevated
/// instance handles only machine items (Program Files, Program Files (x86), ProgramData and HKLM) with the
/// administrator-only journal, and only when the reviewed snapshot carries the machine evidence record. Each mode
/// rejects the other's items, so elevation never promotes a profile item and a standard token never mutates the machine.
/// </summary>
internal sealed partial class SelectiveResidueExecution(
    SelectiveResidueJournal journal, ResiduePathRules rules, ResidueRegistryMutation registry, IHistoryService history,
    Func<PostUninstallTarget, string, bool> canMutate, bool elevated = false,
    Func<ResidueIdentitySnapshot?, bool>? machineEvidence = null, Func<bool>? trustedMachineProcess = null,
    Func<SelectiveResidueReceipt, InstalledProgram, CancellationToken, bool>? recoveryInventoryCheck = null)
{
    private const string Changed = "Message.TheItemSContentsOrIdentityChangedSince";
    private const string Conflict = "Uninstaller.Selective.Conflict";
    private const string Unverified = "Message.TheOperationFailedOrCouldNotBeVerified";
    private const string Canceled = "Message.SkippedBecauseTheUserCanceledTheRemainingOperations";
    private const string MachineElevation = "Uninstaller.Selective.MachineElevation";
    private const string MachineEvidenceMissing = "Uninstaller.Selective.MachineEvidence";
    private const string ElevatedUserScope = "Uninstaller.Selective.ElevatedUserScope";

    internal Action? AfterFileMoveForTest { get; set; }
    internal Action? AfterBackupForTest { get; set; }
    internal Action? AfterRegistryCommitForTest { get; set; }

    internal bool HasMachineEvidence(PostUninstallTarget target) =>
        elevated && journal.Machine && machineEvidence?.Invoke(target.IdentitySnapshot) == true;

    internal string? UnsupportedReason(ResidueItem item, PostUninstallTarget target, bool? hasMachineEvidence = null) =>
        ModeReason(IsMachine(item, target)) ?? (IsMachine(item, target) && !(hasMachineEvidence ?? HasMachineEvidence(target))
            ? MachineEvidenceMissing : CategoryReason(item, target));

    private string? CategoryReason(ResidueItem item, PostUninstallTarget target) => item.Category switch
    {
        ResidueCategory.Folder => item.Investigation is
            { DirectoryIdentity: not null, ParentIdentity: not null, EmptyDirectoryFingerprint: not null }
                ? FileProtection(item.Location, MachineScope(target)) : "Uninstaller.Selective.Folder",
        ResidueCategory.RegistryKey or ResidueCategory.RegistryValue =>
            item.RegistryInvestigation is { } finding && registry.CanWriteSelective(finding)
                ? registry.TransactionRestriction(finding, item.Category == ResidueCategory.RegistryValue)
                : "ResidueAdvanced.RegistryReadOnly",
        ResidueCategory.File when item.Investigation is { FileIdentity: not null, ParentIdentity: not null } => FileProtection(item.Location, MachineScope(target)),
        _ => Changed,
    };

    internal async Task<ResidueCleanupReport> ExecuteAsync(IReadOnlyList<ReviewedResidueSelection> selection,
        Func<PostUninstallTarget, CancellationToken, Task<PostUninstallReview>> revalidate,
        Func<ReviewedResidueSelection, PostUninstallReview, CancellationToken, Task<ResidueCleanupItemResult>> executeLegacy,
        Action<ResidueCleanupItemResult> completed, CancellationToken token)
    {
        if (journal.Machine && trustedMachineProcess?.Invoke() == false)
            throw new UnauthorizedAccessException(LocalizationService.Source("Uninstaller.Selective.MachineSource"));
        using var lease = journal.Acquire();
        var operation = Guid.NewGuid();
        var sid = WindowsSessionCapabilities.CurrentUserSid();
        if (sid.Length == 0) throw new UnauthorizedAccessException();
        var receipts = selection.Select(choice => NewReceipt(choice, operation, sid)).ToArray();
        for (var i = 0; i < selection.Count; i++)
            journal.Save(receipts[i], first: true);

        var program = string.Join(", ", selection.Select(choice => choice.Target.Program.Name).Distinct());
        var details = LocalizationService.Source("Uninstaller.Selective.History", operation.ToString("N"));
        var historyRecord = new HistoryRecord
        {
            Timestamp = DateTimeOffset.Now, Type = HistoryType.ResidueCleanup, Target = program, Details = details,
            Status = HistoryStatus.Interrupted,
            Message = LocalizationService.Source("Uninstaller.Selective.State.Selected"),
        };
        if (history is HistoryService)
            await history.AddAsync(historyRecord).ConfigureAwait(false);
        var results = new List<ResidueCleanupItemResult>(selection.Count);
        var partialCancel = false;
        for (var i = 0; i < selection.Count; i++)
        {
            var choice = selection[i];
            var receipt = receipts[i];
            var item = choice.Item;
            var result = default(ResidueCleanupItemResult);
            string? technical = null;
            var inconclusive = false;
            // E15A-B02: a key backup without its system ACL is never reported as whole.
            var partialKeyMetadata = false;
            using var emptyProof = new EmptyKeyHandle();
            try
            {
                token.ThrowIfCancellationRequested();
                if (!choice.ConsentGranted || selection.Where((_, index) => index != i)
                        .Any(other => ResidueOwnershipPolicy.Overlaps(other.Item, item)))
                {
                    result = Result(item, ResidueCleanupItemOutcome.SkippedInvalid, Changed);
                }
                else if ((item.Policy is null ? elevated || journal.Machine ? ElevatedUserScope : null
                             : UnsupportedReason(item, choice.Target)) is { } unsupported)
                {
                    result = Result(item, ResidueCleanupItemOutcome.SkippedInvalid, unsupported);
                }
                else
                {
                    Checkpoint(receipt with { State = SelectiveResidueState.Checking });
                    var review = await revalidate(choice.Target, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    var current = review.Items.SingleOrDefault(candidate => PostUninstallReview.SameCandidate(item, candidate));
                    var orphanArpExecution = current?.RegistryInvestigation is { Source: RegistryInvestigationSource.Arp, OrphanArpVerified: true } &&
                        review.OrphanArpVerified;
                    if (!ReferenceEquals(choice.Target, review.Target) || (!review.AbsenceVerified && !orphanArpExecution) ||
                        current is null || current.Policy is { } decision &&
                        (decision.ExpiresAt <= DateTimeOffset.UtcNow || decision.Ownership != ResidueOwnership.Exclusive))
                    {
                        var currentProtection = review.NonEligibleItems.FirstOrDefault(candidate => SameLocation(item, candidate))?.Policy;
                        var focusCoverage = review.Investigation?.Coverage.LastOrDefault(source =>
                            source.Scope is { } scope && source.State == ResidueSourceState.Limited && source.Limit is not null &&
                            ResiduePathRules.IsSameOrUnder(item.Location, scope));
                        result = Result(item, ResidueCleanupItemOutcome.SkippedInvalid,
                            review.Limitation is "Uninstaller.Residue.InstallationUnverified" or "Uninstaller.Residue.Reboot"
                                ? review.Limitation : focusCoverage is not null ? "Uninstaller.Selective.RevalidationCoverage" :
                                currentProtection is null ? Changed : $"Uninstaller.Ownership.Reason.{currentProtection.Reason}");
                    }
                    else if (current.Policy is null)
                    {
                        EnsureCurrent(choice, current, token);
                        result = await executeLegacy(choice, review, token).ConfigureAwait(false);
                    }
                    else if (current.IsRegistry)
                    {
                        var stamp = registry.RemoveSelective(receipt, current.RegistryInvestigation ?? throw new IOException(), (backup, renamed) =>
                        {
                            partialKeyMetadata = backup.Key is { Complete: false };
                            var bytes = JsonSerializer.SerializeToUtf8Bytes(backup);
                            journal.SavePayload(receipt.Id, bytes);
                            using var readBack = ReadPayload(receipt, Digest(bytes), maxLength: 2 * 1024 * 1024);
                            Checkpoint(receipt with
                            {
                                State = SelectiveResidueState.BackedUp, Integrity = Digest(bytes), RegistryRenamed = renamed,
                            });
                            AfterBackupForTest?.Invoke();
                            EnsureCurrent(choice, current, token);
                        }, token, move => Checkpoint(receipt with { RegistryRenamed = true, RegistryMove = move }),
                            (handle, _) => emptyProof.Handle = handle);
                        AfterRegistryCommitForTest?.Invoke();
                        receipt = receipt with { RegistryGuardStamp = stamp };
                    }
                    else if (current.Category == ResidueCategory.Folder)
                    {
                        if (current.Investigation is { Children.Count: > 0 })
                            RemoveTree(choice, current, review, receipt, Checkpoint, token);
                        else
                            RemoveEmptyDirectory(choice, current, receipt, Checkpoint, token);
                    }
                    else
                    {
                        MoveFile(choice, current, receipt, Checkpoint, token);
                    }
                    result ??= Result(item, ResidueCleanupItemOutcome.Success, receipt.RegistryRenamed
                        ? partialKeyMetadata ? "Uninstaller.Selective.RegistryQuarantinedSaclNotRead" : "Uninstaller.Selective.RegistryQuarantined"
                        : partialKeyMetadata ? "Uninstaller.Selective.RegistryRemovedSaclNotRead" : "Message.RemovedAfterBackup", receipt.Id);
                }
            }
            catch (SelectiveTreePartialException ex)
            {
                // Some members left with a verified backup: neither "cancelled" nor "removed" describes the item.
                partialCancel |= ex.Canceled;
                result = new() { Item = item, Outcome = ResidueCleanupItemOutcome.PartiallyRemoved, Message = ex.Message, QuarantineEntryId = receipt.Id };
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                result = Result(item, ResidueCleanupItemOutcome.SkippedCancelled, Canceled);
            }
            catch (SelectiveRegistryKtmUnavailableException ex)
            {
                // Refused before any mutation; another attempt can succeed once KTM is available again.
                result = new() { Item = item, Outcome = ResidueCleanupItemOutcome.SkippedInvalid, Message = ex.Message };
            }
            catch (Exception ex) when (Expected(ex))
            {
                inconclusive = ex is SelectiveRegistryInconclusiveException;
                var technicalException = ex.InnerException ?? ex;
                result = new()
                {
                    Item = item,
                    Outcome = inconclusive ? ResidueCleanupItemOutcome.Inconclusive : ResidueCleanupItemOutcome.Failed,
                    // Keep the cause visible: a changed key and an unreadable one need different reviews.
                    Message = inconclusive ? $"{ex.Message} {technicalException.Message}" : ex.Message,
                };
                technical = technicalException is Win32Exception win32 ? $"Win32 {win32.NativeErrorCode}" : $"HRESULT 0x{technicalException.HResult:X8}";
            }

            Checkpoint(receipt with
            {
                State = inconclusive ? SelectiveResidueState.Inconclusive : result.Outcome switch
                {
                    ResidueCleanupItemOutcome.Success => SelectiveResidueState.Removed,
                    ResidueCleanupItemOutcome.PartiallyRemoved => SelectiveResidueState.PartiallyRemoved,
                    ResidueCleanupItemOutcome.SkippedInvalid => SelectiveResidueState.Blocked,
                    ResidueCleanupItemOutcome.SkippedCancelled => SelectiveResidueState.Canceled,
                    _ => SelectiveResidueState.Failed,
                },
                Message = technical is null ? result.Message : $"{result.Message} ({technical})",
                LegacyBackupId = item.Policy is null ? result.QuarantineEntryId : null,
            });
            if (receipt.State == SelectiveResidueState.Removed && receipt.PhysicalRegistryPath is { } physical)
            {
                if (emptyProof.Handle is { } handle && receipt.RegistryGuardStamp is { } recordedStamp)
                {
                    choice.Target.RegistryPruning.Save(physical, receipt.Id, recordedStamp, handle);
                    emptyProof.Handle = null;
                }
                else if (receipt.PrunedFromValue is not null) choice.Target.RegistryPruning.Forget(physical);
            }
            results.Add(result);
            completed(result);

            void Checkpoint(SelectiveResidueReceipt next)
            {
                journal.Save(next);
                receipt = next;
            }
        }

        var report = new ResidueCleanupReport
        {
            OperationId = operation, ProgramName = program, Results = results,
            WasCancelledByUser = partialCancel || results.Any(r => r.Outcome == ResidueCleanupItemOutcome.SkippedCancelled),
        };
        historyRecord.Status = HistoryStatusOf(report);
        historyRecord.Message = Summary(report);
        if (history is not HistoryService persistent ||
            await persistent.UpdateResidueOperationAsync(details, historyRecord.Status, historyRecord.Message).ConfigureAwait(false) == 0)
            await history.AddAsync(historyRecord).ConfigureAwait(false);
        return report;
    }

    internal static string Summary(ResidueCleanupReport report) =>
        LocalizationService.Source("Uninstaller.Selective.Summary", report.SuccessCount, report.PartialCount,
            report.InconclusiveCount, report.FailureCount,
            report.Results.Count(result => result.Outcome == ResidueCleanupItemOutcome.SkippedInvalid),
            report.Results.Count(result => result.Outcome == ResidueCleanupItemOutcome.SkippedCancelled));

    // "Cancelled" only when nothing changed; a partial or unproven change stays visible as interrupted.
    internal static HistoryStatus HistoryStatusOf(ResidueCleanupReport report) =>
        report.IsFullSuccess ? HistoryStatus.Success
        : report.PartialCount + report.InconclusiveCount > 0 ? HistoryStatus.Interrupted
        : report.WasCancelledByUser && report.FailureCount == 0 ? HistoryStatus.Cancelled : HistoryStatus.Failure;

    internal static MachineResidueEvidence MachineEvidence(ResiduePathRules rules) =>
        new(Path.Combine(rules.MachineQuarantineDirectory, "Evidence"), MachineResidueProcessTrust.IsAvailable);

    internal static SelectiveResidueExecution ForEnvironment(ISettingsService settings, ResiduePathRules rules, IHistoryService history) =>
        new(Environment.IsPrivilegedProcess
                ? new SelectiveResidueJournal(Path.Combine(rules.MachineQuarantineDirectory, "Selective"), null, machine: true)
                : new SelectiveResidueJournal(Path.Combine(settings.DataDirectory, "Quarantine", "Selective"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", "Quarantine", "Selective")),
            rules, new ResidueRegistryMutation(rules), history,
            (target, path) => (target.HistoricalAnchor is null
                ? MachineUninstallPolicy.EntryExists(target.Program) == false
                : PostUninstallResidues.IsHistoricalRegistrationAbsent(target.Program, MachineUninstallPolicy.EntryExists)) &&
                !WinGetNative.WindowsInstallerBusy() &&
                (target.Location is not { } scope || !PostUninstallResidues.HasPendingFileOperations(scope)) &&
                (!ResiduePathRules.TryNormalize(path, out _) || !PostUninstallResidues.HasPendingFileOperations(path)),
            elevated: Environment.IsPrivilegedProcess, MachineEvidence(rules).IsAttested,
            trustedMachineProcess: MachineResidueProcessTrust.IsAvailable,
            recoveryInventoryCheck: VerifyRecoveryInventory);

    private static bool VerifyRecoveryInventory(SelectiveResidueReceipt receipt, InstalledProgram program, CancellationToken token)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        var inventory = new RegistryProgramScanner(new WindowsUninstallRegistryView(), includeWindowsInstaller: true);
        var scope = receipt.MachineScope ?? (receipt.Category == ResidueCategory.File ? Path.GetDirectoryName(receipt.Path) :
            receipt.Category == ResidueCategory.Folder ? receipt.Path : null);
        try
        {
            var programs = inventory.ReadForResidueVerificationAsync(budget.Token)
                .WaitAsync(budget.Token).GetAwaiter().GetResult();
            return programs.Count <= 8192 && !programs.Any(other => PostUninstallResidues.ConflictsWith(scope, program.Name, other));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return false;
        }
    }

    internal IReadOnlyList<SelectiveResidueReceipt> GetReceipts(bool includeTreeMembers = false)
    {
        if (journal.Machine && trustedMachineProcess?.Invoke() == false)
            throw new UnauthorizedAccessException(LocalizationService.Source("Uninstaller.Selective.MachineSource"));
        var sid = WindowsSessionCapabilities.CurrentUserSid();
        return journal.GetReceipts().Where(receipt => receipt.OwnerSid == sid &&
            (includeTreeMembers || receipt.TreeId is null)).ToArray();
    }

    /// <summary>
    /// Whether the recovery list offers the receipt. Derived from the same assessment as Backups; a conflict stays
    /// listed so that the attempt reports the occupied destination instead of hiding the preserved copy.
    /// </summary>
    internal bool IsRecoverable(SelectiveResidueReceipt receipt, IReadOnlyList<SelectiveResidueReceipt>? receipts = null)
    {
        if (elevated != journal.Machine || receipt.TreeId is not null) return false;
        var members = receipt.Tree
            ? (receipts ?? journal.GetReceipts()).Where(member => member.TreeId == receipt.Id).ToArray()
            : [];
        var assessment = Assess(receipt, members);
        return (assessment.CanRecover || assessment.State == ResidueBackupState.Conflict) &&
            (receipt.Tree || receipt.Category != ResidueCategory.Folder || receipt.DirectoryMetadata is not null ||
                receipt.State == SelectiveResidueState.Restoring || VerifyDirectoryBackup(receipt));
    }

    internal async Task<QuarantineRestoreResult> RestoreWithHistoryAsync(Guid id, string program, CancellationToken token)
    {
        var result = Restore(id, token);
        await history.AddAsync(new HistoryRecord
        {
            Timestamp = DateTimeOffset.Now,
            Type = HistoryType.ResidueCleanup,
            Target = program,
            Details = LocalizationService.Source("Uninstaller.Selective.RestoreHistory", id.ToString("N")),
            Status = result.Status == QuarantineRestoreStatus.Restored ? HistoryStatus.Success : HistoryStatus.Failure,
            Message = result.Message,
        }).ConfigureAwait(false);
        return result;
    }

    internal QuarantineRestoreResult Restore(Guid id, CancellationToken token)
    {
        try
        {
            if (journal.Machine && trustedMachineProcess?.Invoke() == false)
                return new(QuarantineRestoreStatus.Failed, LocalizationService.Source("Uninstaller.Selective.MachineSource"), null);
            using var lease = journal.Acquire(create: false);
            var receipt = journal.Read(id);
            if (receipt.OwnerSid != WindowsSessionCapabilities.CurrentUserSid() ||
                !IsRecoverable(receipt, receipt.Tree ? journal.ReadReceipts() : null))
                return new(QuarantineRestoreStatus.Failed, LocalizationService.Source(Unverified), null);
            token.ThrowIfCancellationRequested();

            if (receipt.Tree) return RestoreTree(receipt, token);
            if (receipt.Category == ResidueCategory.File) return RestoreFile(receipt, token);
            if (receipt.Category == ResidueCategory.Folder)
                return receipt.DirectoryMetadata is null ? RestoreEmptyDirectory(receipt, token) : RestoreDirectoryMetadata(receipt, token);

            using var content = ReadPayload(receipt, receipt.Integrity!, maxLength: 2 * 1024 * 1024);
            var backup = JsonSerializer.Deserialize<SelectiveRegistryBackup>(content) ?? throw new IOException();
            var assessment = Assess(receipt);
            if (assessment.Detail == "Uninstaller.Backup.Detail.InterruptedRestore")
            {
                // E15A-M01: an interrupted no-KTM recovery left a WinCore copy that holds nothing beyond the backup. The
                // key being rebuilt under the quarantine name is finished; a copy at the original name is removed through
                // its handle. Then the recovery runs as usual.
                EnsureRecoveryContext(receipt, token);
                if (assessment.State == ResidueBackupState.Pending)
                    registry.CompleteInterruptedCopy(receipt, backup);
                else
                    registry.RemoveInterruptedCopy(receipt, backup, parkedSide: false, evidence => evidence == SelectiveLeafEvidence.Same);
                assessment = Assess(receipt);
            }
            switch (assessment)
            {
                // Reconciliation: the journal records the restore and the Registry holds exactly the backup. Complete
                // the receipt without repeating any mutation.
                case { State: ResidueBackupState.Recovered }:
                    journal.Save(receipt with { State = SelectiveResidueState.Restored, Message = null });
                    return Restored();
                case { State: ResidueBackupState.Conflict }:
                    return DestinationConflict();
            }
            // A transacted removal whose no-KTM recovery stopped before rebuilding the key starts over.
            if (receipt is { RegistryRenamed: true, RegistryMove: SelectiveRegistryMove.None, RegistryGuardStamp: not null } &&
                registry.Observe(receipt, backup) == SelectiveRegistryObservation.Missing)
                receipt = receipt with { RegistryRenamed = false };
            var current = receipt;
            try
            {
                registry.RestoreSelective(receipt, backup, () =>
                {
                    EnsureRecoveryContext(current, token);
                    journal.Save(current = current with { State = SelectiveResidueState.Restoring });
                }, move => journal.Save(current = current with { RegistryRenamed = true, RegistryMove = move }));
            }
            catch (SelectiveRegistryInconclusiveException ex)
            {
                journal.Save(current with
                {
                    State = SelectiveResidueState.Inconclusive, Message = $"{ex.Message} {ex.InnerException?.Message}",
                });
                throw;
            }
            journal.Save(current with { State = SelectiveResidueState.Restored, Message = null });
            if (receipt.PrunedFromValue is { } previous && receipt.PhysicalRegistryPath is { } physical)
            {
                // Recovery of the empty key and its value are still separate operations. Rebind the earlier
                // value receipt only after verified publication, under the same journal lease.
                try
                {
                    var predecessor = journal.Read(previous);
                    if (IsPrunePredecessor(predecessor, receipt.SnapshotId, receipt.Path, physical, receipt.BeforePruneStamp) &&
                        ReadRegistryBackup(journal, predecessor) is not null)
                        journal.Save(predecessor with { RegistryGuardStamp = registry.RestoredPruneStamp(receipt, backup) });
                }
                catch (Exception ex) when (Expected(ex))
                {
                    System.Diagnostics.Trace.WriteLine($"Registry prune predecessor remained guarded: {ex.GetType().Name}");
                }
            }
            return new(QuarantineRestoreStatus.Restored, LocalizationService.Source("Message.ItemRestoredToItsOriginalLocation"), null);
        }
        catch (SelectiveRegistryConflictException ex)
        {
            return new(QuarantineRestoreStatus.ConflictDestinationExists, ex.Message, null);
        }
        catch (Exception ex) when (Expected(ex))
        {
            return new(QuarantineRestoreStatus.Failed, ex.Message, null);
        }
    }

    private void MoveFile(ReviewedResidueSelection choice, ResidueItem current, SelectiveResidueReceipt receipt,
        Action<SelectiveResidueReceipt> checkpoint, CancellationToken token)
    {
        var path = receipt.Path;
        if (FileProtection(path, receipt.MachineScope) is { } protection)
            throw new IOException(LocalizationService.Source(protection));
        if (!rules.IsInsideApprovedScope(path, choice.Target.Location))
            throw new IOException(LocalizationService.Source("Uninstaller.Selective.FileScope"));
        var parent = Path.GetDirectoryName(path)!;
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(parent);
        using var programData = PinProgramData(parent);
        EnsureMachinePath(receipt, parent, path, requireProtectedPath: true, programData);
        ResidueFileGuard.VerifyCanRestoreFileIn(parent);
        receipt = PreparePayloadLocation(receipt, pins);

        using var file = ResidueFileGuard.OpenForMove(path, ResidueCategory.File, denyWrites: true,
            readSecurity: programData is not null);
        var identity = current.Investigation?.FileIdentity;
        if (identity is null || ResidueFileGuard.ReadCleanupIdentity(file.Handle, path) != identity)
            throw new IOException(LocalizationService.Source(Changed));
        var parentIdentity = ResidueFileGuard.ReadRecoveryIdentity(parent, true);
        if (parentIdentity != current.Investigation?.ParentIdentity)
            throw new IOException(LocalizationService.Source(Changed));
        receipt = receipt with
        {
            ParentIdentity = parentIdentity, OriginalIdentity = ResidueFileGuard.ReadRecoveryIdentity(path, directory: false),
        };
        var payload = journal.Payload(receipt);
        if (file.VolumeSerial != ResidueFileGuard.GetVolumeSerial(journal.PayloadRoot(receipt)))
        {
            TransferToQuarantine(choice, current, receipt, file, identity.Value, checkpoint, token, programData);
            return;
        }
        var metadata = ResidueFileTransfer.CaptureMetadata(path, ordinaryOnly: false);
        var fingerprint = ResidueFileTransfer.Digest(path, token);
        receipt = receipt with { State = SelectiveResidueState.BackedUp, Integrity = fingerprint, MovedMetadata = metadata };
        checkpoint(receipt);
        AfterBackupForTest?.Invoke();
        EnsureCurrent(choice, current, token);
        EnsureMachinePath(receipt, parent, path, requireProtectedPath: true, programData, file.Handle);
        if (ResidueFileTransfer.Digest(path, token) != fingerprint ||
            !ResidueFileTransfer.MatchesMetadata(path, metadata) ||
            ResidueFileGuard.ReadCleanupIdentity(file.Handle, path) != identity)
            throw new IOException(LocalizationService.Source(Changed));
        ResidueFileGuard.RenameNoReplace(file.Handle, payload);
        var parked = ResidueFileTransfer.CaptureMetadata(payload, ordinaryOnly: false);
        if (!IsAbsent(path) || !MatchesMovedFile(receipt, payload, parked, CancellationToken.None))
            throw new IOException(LocalizationService.Source(Unverified));
        // NTFS can update inherited ACEs when changing parents. Preserve the reviewed descriptor in
        // the receipt, and bind the effective descriptor of the parked file for subsequent recovery.
        checkpoint(receipt with { BackupDescriptorDigest = Digest(parked.Descriptor) });
        AfterFileMoveForTest?.Invoke();
    }

    private QuarantineRestoreResult RestoreFile(SelectiveResidueReceipt receipt, CancellationToken token)
    {
        var path = receipt.Path;
        if (FileProtection(path, receipt.MachineScope) is { } protection)
            throw new IOException(LocalizationService.Source(protection));
        var parent = Path.GetDirectoryName(path)!;
        var payload = journal.Payload(receipt);
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(parent);
        using var programData = PinProgramData(parent);
        journal.PinPayloadRoot(pins, receipt);
        EnsureMachinePath(receipt, parent, null, requireProtectedPath: receipt.MovedMetadata is not null, programData);
        if (receipt.Transfer is not null) return RestoreTransfer(receipt, token, programData);
        if (receipt.MovedMetadata is not null) return RestoreMovedFile(receipt, token, programData);
        if (receipt.State == SelectiveResidueState.Restoring && IsAbsent(payload) &&
            !IsAbsent(path) && ResidueFileGuard.ReadRecoveryIdentity(parent, true) == receipt.ParentIdentity)
        {
            using var restored = ResidueFileGuard.OpenForMove(path, ResidueCategory.File, denyWrites: true);
            if (ResidueRecoveryIntegrity.Capture(path, false, token) == receipt.Integrity)
            {
                journal.Save(receipt with { State = SelectiveResidueState.Restored });
                return Restored();
            }
        }
        if (!IsAbsent(path) || ResidueFileGuard.ReadRecoveryIdentity(parent, true) != receipt.ParentIdentity)
            return new(QuarantineRestoreStatus.ConflictDestinationExists, LocalizationService.Source(Conflict), null);

        using var file = ResidueFileGuard.OpenForMove(payload, ResidueCategory.File, denyWrites: true);
        if (programData is not null)
            ProgramDataResiduePath.VerifyRestoreDescriptor(ResidueFileTransfer.CaptureMetadata(payload, ordinaryOnly: false).Descriptor);
        if (ResidueRecoveryIntegrity.Capture(payload, false, token) != receipt.Integrity)
            throw new IOException(LocalizationService.Source("Message.TheQuarantinedContentChangedOrIsIncompleteRestore"));
        EnsureRecoveryContext(receipt, token);
        journal.Save(receipt with { State = SelectiveResidueState.Restoring });
        programData?.Verify(parent, null);
        ResidueFileGuard.RenameNoReplace(file.Handle, path);
        if (!IsAbsent(payload) || ResidueRecoveryIntegrity.Capture(path, false, CancellationToken.None) != receipt.Integrity)
            throw new IOException(LocalizationService.Source(Unverified));
        journal.Save(receipt with { State = SelectiveResidueState.Restored });
        return new(QuarantineRestoreStatus.Restored, LocalizationService.Source("Message.ItemRestoredToItsOriginalLocation"), null);
    }

    private void EnsureRecoveryContext(SelectiveResidueReceipt receipt, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var program = receipt.Registration?.ToProgram(receipt.Program);
        if (program is null || recoveryInventoryCheck?.Invoke(receipt, program, token) == false ||
            !canMutate(new PostUninstallTarget(program, receipt.MachineScope), receipt.Path))
            throw new IOException(LocalizationService.Source("Uninstaller.Residue.InstallationUnverified"));
    }

    private void EnsureCurrent(ReviewedResidueSelection choice, ResidueItem item, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (IsMachine(item, choice.Target) && !HasMachineEvidence(choice.Target))
            throw new IOException(LocalizationService.Source(MachineEvidenceMissing));
        if (item.Policy?.ExpiresAt <= DateTimeOffset.UtcNow)
            throw new IOException(LocalizationService.Source("Uninstaller.Residue.InstallationUnverified"));
        if (item.RegistryInvestigation is { Source: RegistryInvestigationSource.Arp, OrphanArpVerified: true })
        {
            if (WinGetNative.WindowsInstallerBusy())
                throw new IOException(LocalizationService.Source("Uninstaller.Residue.InstallationUnverified"));
            return;
        }
        if (item.RegistryInvestigation is { PruneAfterValue: { } prior, PhysicalPath: var physical, LastWrite: var stamp } &&
            (choice.Target.RegistryPruning.Match(physical, stamp) != prior ||
                !IsPrunePredecessor(journal.Read(prior), choice.Target.IdentitySnapshot?.Id, item.Location, physical, stamp)))
            throw new IOException(LocalizationService.Source(Changed));
        if (!canMutate(choice.Target, item.Location))
            throw new IOException(LocalizationService.Source("Uninstaller.Residue.InstallationUnverified"));
    }

    private string? FileProtection(string path, string? machineScope = null)
    {
        const string unavailable = "Uninstaller.Selective.FileScope";
        try
        {
            var machine = rules.IsMachineCleanupPath(path) || machineScope is not null &&
                ResiduePathRules.IsSameOrUnder(path, machineScope);
            if (ModeReason(machine) is { } mode)
                return mode;
            if (Path.GetPathRoot(path) is not { Length: 3 } root || !new DriveInfo(root).IsReady)
                return "Uninstaller.Selective.VolumeUnavailable";
            if (!ResidueRecoveryIntegrity.Supports(path) || new DriveInfo(root).DriveType != DriveType.Fixed)
                return "Uninstaller.Selective.VolumeUnsupported";
            return ResiduePathRules.TryNormalize(path, out var normalized) && PathsEqual(path, normalized) &&
                !ResiduePathRules.IsSameOrUnder(path, journal.Root(false)) &&
                (!journal.HasAlternate || !ResiduePathRules.IsSameOrUnder(path, journal.Root(true))) &&
                rules.DescribeFileSystemProtection(path, false, allowMachineCleanup: machine) is null ? null : unavailable;
        }
        catch (Exception ex) when (Expected(ex))
        {
            return unavailable;
        }
    }

    // Machine items need the elevated instance and its administrator-only journal; profile items need the opposite.
    private string? ModeReason(bool machine) =>
        machine == elevated && machine == journal.Machine ? null : machine ? MachineElevation : ElevatedUserScope;

    private bool IsMachine(ResidueItem item, PostUninstallTarget target) => item.IsRegistry
        ? item.RegistryInvestigation?.Scope.Machine ?? item.Location.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)
        : rules.IsMachineCleanupPath(item.Location) || IsCustomMachineLocation(target, item.Location);

    private bool IsCustomMachineLocation(PostUninstallTarget target, string path) =>
        target.Location is { } scope && ResiduePathRules.IsSameOrUnder(path, scope) &&
        !rules.IsInsideApprovedScope(scope, installLocation: null) &&
        MachineUninstallPolicy.IsMachine(target.Program);

    private string? MachineScope(PostUninstallTarget target) =>
        target.Location is { } scope && IsCustomMachineLocation(target, scope) &&
        target.IdentitySnapshot is { Machine: true } snapshot &&
        snapshot.Observations.Any(o => o.Source == ResidueIdentitySource.Arp && o.Is64BitView == target.Program.Is64Bit &&
            PathsEqual(o.Location, target.Program.RegistryPath)) &&
        snapshot.Observations.Any(o => o.Kind == ResidueIdentityKind.Directory &&
            o.Source is ResidueIdentitySource.InstallLocation or ResidueIdentitySource.WindowsInstaller &&
            PathsEqual(o.Location, scope) && o.DirectoryIdentity is not null) ? scope : null;

    private ProgramDataResiduePath? PinProgramData(string parent) =>
        journal.Machine && !journal.TrustCurrentUserForTest &&
        ResiduePathRules.TryNormalize(rules.ProgramData, out var programData) &&
        ResiduePathRules.IsSameOrUnder(parent, programData)
            ? ProgramDataResiduePath.Open(programData)
            : null;

    private void EnsureMachinePath(SelectiveResidueReceipt receipt, string parent, string? path,
        bool requireProtectedPath = false, ProgramDataResiduePath? programData = null, SafeFileHandle? target = null)
    {
        if (programData is not null)
        {
            programData.Verify(parent, path, target);
            return;
        }

        if (!journal.Machine || journal.TrustCurrentUserForTest || receipt.MachineScope is null && !requireProtectedPath) return;
        const uint writeOrReplace = 0x000D0156;
        if (!WindowsRecycleRemover.IsAdministratorControlledChain(parent) ||
            path is not null && !MachineUninstallAcl.IsAdministratorControlled(MachineUninstallAcl.ReadFile(path),
                writeOrReplace, registry: false, allowLegacyTerminalAce: false, inheritedOnly: false))
            throw new UnauthorizedAccessException(LocalizationService.Source("Uninstaller.Selective.VolumeTrust"));
    }

    private FileStream ReadPayload(SelectiveResidueReceipt receipt, string digest, int maxLength)
    {
        var stream = SelectiveResidueJournal.OpenPlain(journal.Payload(receipt.Id));
        if (stream.Length <= maxLength && Convert.ToHexString(SHA256.HashData(stream)) == digest)
        {
            stream.Position = 0;
            return stream;
        }
        stream.Dispose();
        throw new IOException(LocalizationService.Source("Message.TheSnapshotChangedAfterBackupRestoreWasBlocked"));
    }

    private SelectiveResidueReceipt NewReceipt(ReviewedResidueSelection choice, Guid operation, string sid) =>
        new(Guid.NewGuid(), operation, choice.Target.IdentitySnapshot?.Id, sid, choice.Target.Program.Name,
            choice.Target.Program.DisplayVersion, choice.Item.Location, choice.Item.Category, choice.Item.Policy?.Revision,
            DateTimeOffset.Now, choice.Item.ValueName, choice.Item.Is64BitView, choice.Item.RegistryInvestigation?.PhysicalPath,
            AdditionalConsent: choice.ConsentGranted && choice.Item.Policy?.RequiresAdditionalConsent == true,
            Registration: new(choice.Target.Program.RegistryPath, choice.Target.Program.RegistryKeyName, choice.Target.Program.Is64Bit,
                choice.Target.Program.Kind, choice.Target.Program.MsiProductCode, choice.Target.Program.MsiContext),
            MachineScope: MachineScope(choice.Target),
            RegistryStructure: choice.Item.RegistryInvestigation is { ExclusiveProtocol: true }
                ? RegistryResidueStructure.Protocol : choice.Item.RegistryInvestigation?.TreeProof is not null
                    ? RegistryResidueStructure.ConfigurationTree : RegistryResidueStructure.Leaf,
            PrunedFromValue: choice.Item.RegistryInvestigation?.PruneAfterValue,
            BeforePruneStamp: choice.Item.RegistryInvestigation is { PruneAfterValue: not null } prune ? prune.LastWrite : null);

    private static bool IsPrunePredecessor(SelectiveResidueReceipt predecessor, Guid? snapshot, string path,
        string physical, long? stamp) => snapshot is not null && predecessor.SnapshotId == snapshot &&
            predecessor.State == SelectiveResidueState.Removed && predecessor.Category == ResidueCategory.RegistryValue &&
            predecessor.RegistryGuardStamp == stamp && PathsEqual(predecessor.Path, path) &&
            PathsEqual(predecessor.PhysicalRegistryPath, physical);

    private sealed class EmptyKeyHandle : IDisposable
    {
        internal Microsoft.Win32.SafeHandles.SafeRegistryHandle? Handle { get; set; }
        public void Dispose() => Handle?.Dispose();
    }

    private static bool SameLocation(ResidueItem item, ResidueItem other) =>
        item.Category == other.Category && item.Is64BitView == other.Is64BitView &&
        PathsEqual(item.Location, other.Location) && PathsEqual(item.ValueName, other.ValueName);

    private static bool PathsEqual(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    private static bool SameVolume(string path, string root) => PathsEqual(Path.GetPathRoot(path), Path.GetPathRoot(root));
    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool IsAbsent(string path)
    {
        try { File.GetAttributes(path); return false; }
        catch (FileNotFoundException) { return true; }
    }

    private static bool Expected(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidOperationException or
        ArgumentException or Win32Exception or System.Security.SecurityException or JsonException;

    private static ResidueCleanupItemResult Result(ResidueItem item, ResidueCleanupItemOutcome outcome, string key, Guid? id = null) =>
        new() { Item = item, Outcome = outcome, Message = LocalizationService.Source(key), QuarantineEntryId = id };
}
