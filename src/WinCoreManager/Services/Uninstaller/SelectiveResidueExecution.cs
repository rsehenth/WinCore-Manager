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
/// instance handles machine items (Program Files, Program Files (x86), ProgramData and HKLM) with the
/// administrator-only journal when attested by machine evidence, and may also handle the same user's profile items
/// through a separate user-scope journal without ever mixing machine and user stores.
/// </summary>
internal sealed partial class SelectiveResidueExecution(
    SelectiveResidueJournal journal, ResiduePathRules rules, ResidueRegistryMutation registry, IHistoryService history,
    Func<PostUninstallTarget, string, bool> canMutate, bool elevated = false,
    Func<ResidueIdentitySnapshot?, bool>? machineEvidence = null, Func<bool>? trustedMachineProcess = null,
    Func<SelectiveResidueReceipt, InstalledProgram, CancellationToken, bool>? recoveryInventoryCheck = null,
    SelectiveResidueJournal? userJournal = null)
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
        var itemStores = selection.Select(choice => JournalFor(IsMachine(choice.Item, choice.Target)) ?? journal).ToArray();
        var activeStores = itemStores.Distinct().OrderByDescending(store => store.Machine).ToArray();
        if (activeStores.Any(store => store.Machine) && trustedMachineProcess?.Invoke() == false)
            throw new UnauthorizedAccessException(LocalizationService.Source("Uninstaller.Selective.MachineSource"));
        var leases = new List<IDisposable>(activeStores.Length);
        try
        {
            foreach (var store in activeStores) leases.Add(store.Acquire());
            var operation = Guid.NewGuid();
            var sid = WindowsSessionCapabilities.CurrentUserSid();
            if (sid.Length == 0) throw new UnauthorizedAccessException();
            var receipts = selection.Select(choice => NewReceipt(choice, operation, sid)).ToArray();
            for (var i = 0; i < selection.Count; i++)
                itemStores[i].Save(receipts[i], first: true);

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
                var store = itemStores[i];
                var receipt = receipts[i];
                var item = choice.Item;
                var result = default(ResidueCleanupItemResult);
                string? technical = null;
                var inconclusive = false;
                // E15A-B02: a key backup without its system ACL is never reported as whole.
                var partialKeyMetadata = false;
                FileStream? verifiedRegistryBackup = null;
                using var emptyProof = new EmptyKeyHandle();
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (!choice.ConsentGranted || selection.Where((_, index) => index != i)
                            .Any(other => ResidueOwnershipPolicy.Overlaps(other.Item, item)))
                    {
                        result = Result(item, ResidueCleanupItemOutcome.SkippedInvalid, Changed);
                    }
                    else if ((item.Policy is null ? ModeReason(false)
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
                            (!decision.CanSelect || decision.ExpiresAt <= DateTimeOffset.UtcNow))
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
                            var stamp = registry.RemoveSelective(receipt, current.RegistryInvestigation ?? throw new IOException(), backup =>
                            {
                                partialKeyMetadata = backup.Key is { Complete: false };
                                var bytes = JsonSerializer.SerializeToUtf8Bytes(backup);
                                var digest = Digest(bytes);
                                store.SavePayload(receipt.Id, bytes);
                                // Deny replacement or writes to the verified payload until the Registry operation returns.
                                verifiedRegistryBackup = ReadPayload(store, receipt, digest, maxLength: 2 * 1024 * 1024);
                                Checkpoint(receipt with { State = SelectiveResidueState.BackedUp, Integrity = digest });
                                AfterBackupForTest?.Invoke();
                                EnsureCurrent(choice, current, token);
                            }, token,
                                (handle, _) => emptyProof.Handle = handle);
                            AfterRegistryCommitForTest?.Invoke();
                            receipt = receipt with { RegistryGuardStamp = stamp };
                        }
                        else if (current.Category == ResidueCategory.Folder)
                        {
                            if (current.Investigation is { Children.Count: > 0 })
                                RemoveTree(store, choice, current, review, receipt, Checkpoint, token);
                            else
                                RemoveEmptyDirectory(store, choice, current, receipt, Checkpoint, token);
                        }
                        else
                        {
                            MoveFile(store, choice, current, receipt, Checkpoint, token);
                        }
                        result ??= Result(item, ResidueCleanupItemOutcome.Success,
                            partialKeyMetadata ? "Uninstaller.Selective.RegistryRemovedSaclNotRead" : "Message.RemovedAfterBackup", receipt.Id);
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
                    result = new()
                    {
                        Item = item, Outcome = ResidueCleanupItemOutcome.SkippedInvalid, Message = ex.Message,
                        QuarantineEntryId = receipt.Integrity is null ? null : receipt.Id,
                    };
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

                finally { verifiedRegistryBackup?.Dispose(); }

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
                    store.Save(next);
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
        finally
        {
            for (var i = leases.Count - 1; i >= 0; i--) leases[i].Dispose();
        }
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

    internal static SelectiveResidueExecution ForEnvironment(ISettingsService settings, ResiduePathRules rules, IHistoryService history)
    {
        var profileStore = new SelectiveResidueJournal(
            Path.Combine(settings.DataDirectory, "Quarantine", "Selective"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinCoreManager", "Quarantine", "Selective"));
        var primary = Environment.IsPrivilegedProcess
            ? new SelectiveResidueJournal(Path.Combine(rules.MachineQuarantineDirectory, "Selective"), null, machine: true)
            : profileStore;
        return new(primary,
            rules, new ResidueRegistryMutation(rules), history,
            (target, path) => (target.HistoricalAnchor is null
                ? MachineUninstallPolicy.EntryExists(target.Program) == false
                : PostUninstallResidues.IsHistoricalRegistrationAbsent(target.Program, MachineUninstallPolicy.EntryExists)) &&
                !WinGetNative.WindowsInstallerBusy() &&
                (target.Location is not { } scope || !PostUninstallResidues.HasPendingFileOperations(scope)) &&
                (!ResiduePathRules.TryNormalize(path, out _) || !PostUninstallResidues.HasPendingFileOperations(path)),
            elevated: Environment.IsPrivilegedProcess, MachineEvidence(rules).IsAttested,
            trustedMachineProcess: MachineResidueProcessTrust.IsAvailable,
            recoveryInventoryCheck: VerifyRecoveryInventory,
            userJournal: Environment.IsPrivilegedProcess ? profileStore : null);
    }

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
        IEnumerable<SelectiveResidueReceipt> all = journal.GetReceipts();
        if (userJournal is { Machine: false } profile)
            all = all.Concat(profile.GetReceipts());
        return all.Where(receipt => receipt.OwnerSid == sid &&
            (includeTreeMembers || receipt.TreeId is null)).ToArray();
    }

    /// <summary>
    /// Whether the recovery list offers the receipt. Derived from the same assessment as Backups; a conflict stays
    /// listed so that the attempt reports the occupied destination instead of hiding the preserved copy.
    /// </summary>
    internal bool IsRecoverable(SelectiveResidueReceipt receipt, IReadOnlyList<SelectiveResidueReceipt>? receipts = null)
    {
        if (receipt.TreeId is not null) return false;
        var store = JournalFor(receipt);
        if (store is null) return false;
        var members = receipt.Tree
            ? (receipts ?? store.GetReceipts()).Where(member => member.TreeId == receipt.Id).ToArray()
            : [];
        var assessment = Assess(store, registry, receipt, members);
        return (assessment.CanRecover || assessment.State == ResidueBackupState.Conflict) &&
            (receipt.Tree || receipt.Category != ResidueCategory.Folder || receipt.DirectoryMetadata is not null ||
                receipt.State == SelectiveResidueState.Restoring || VerifyDirectoryBackup(store, receipt));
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
            var store = ResolveStoreForRestore(id);
            if (store is null)
                return new(QuarantineRestoreStatus.Failed, LocalizationService.Source(Unverified), null);
            if (store.Machine && trustedMachineProcess?.Invoke() == false)
                return new(QuarantineRestoreStatus.Failed, LocalizationService.Source("Uninstaller.Selective.MachineSource"), null);
            using var lease = store.Acquire(create: false);
            var receipt = store.Read(id);
            if (receipt.OwnerSid != WindowsSessionCapabilities.CurrentUserSid() ||
                !ReferenceEquals(JournalFor(receipt), store) ||
                !IsRecoverable(receipt, receipt.Tree ? store.ReadReceipts() : null))
                return new(QuarantineRestoreStatus.Failed, LocalizationService.Source(Unverified), null);
            token.ThrowIfCancellationRequested();

            if (receipt.Tree) return RestoreTree(store, receipt, token);
            if (receipt.Category == ResidueCategory.File) return RestoreFile(store, receipt, token);
            if (receipt.Category == ResidueCategory.Folder)
                return receipt.DirectoryMetadata is null ? RestoreEmptyDirectory(store, receipt, token) : RestoreDirectoryMetadata(store, receipt, token);

            using var content = ReadPayload(store, receipt, receipt.Integrity!, maxLength: 2 * 1024 * 1024);
            var backup = JsonSerializer.Deserialize<SelectiveRegistryBackup>(content) ?? throw new IOException();
            var assessment = Assess(store, registry, receipt, []);
            switch (assessment)
            {
                // Reconciliation: the journal records the restore and the Registry holds exactly the backup. Complete
                // the receipt without repeating any mutation.
                case { State: ResidueBackupState.Recovered }:
                    store.Save(receipt with { State = SelectiveResidueState.Restored });
                    return Restored();
                case { State: ResidueBackupState.Conflict }:
                    return DestinationConflict();
            }
            var current = receipt;
            try
            {
                registry.RestoreSelective(receipt, backup, () =>
                {
                    EnsureRecoveryContext(current, token);
                    store.Save(current = current with { State = SelectiveResidueState.Restoring });
                });
            }
            catch (SelectiveRegistryInconclusiveException ex)
            {
                store.Save(current with
                {
                    State = SelectiveResidueState.Inconclusive, Message = $"{ex.Message} {ex.InnerException?.Message}",
                });
                throw;
            }
            store.Save(current with { State = SelectiveResidueState.Restored, Message = null });
            if (receipt.PrunedFromValue is { } previous && receipt.PhysicalRegistryPath is { } physical)
            {
                // Recovery of the empty key and its value are still separate operations. Rebind the earlier
                // value receipt only after verified publication, under the same journal lease.
                try
                {
                    var predecessor = store.Read(previous);
                    if (IsPrunePredecessor(predecessor, receipt.SnapshotId, receipt.Path, physical, receipt.BeforePruneStamp) &&
                        ReadRegistryBackup(store, predecessor) is not null)
                        store.Save(predecessor with { RegistryGuardStamp = registry.RestoredPruneStamp(receipt, backup) });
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

    private SelectiveResidueJournal? ResolveStoreForRestore(Guid id)
    {
        if (userJournal is not { Machine: false } profile) return journal;
        if (File.Exists(Path.Combine(journal.Root(false), $"{id:N}.json"))) return journal;
        if (File.Exists(Path.Combine(profile.Root(false), $"{id:N}.json"))) return profile;
        return null;
    }

    private void MoveFile(SelectiveResidueJournal store, ReviewedResidueSelection choice, ResidueItem current, SelectiveResidueReceipt receipt,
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
        using var programData = PinProgramData(store, parent);
        EnsureMachinePath(store, receipt, parent, path, requireProtectedPath: true, programData);
        ResidueFileGuard.VerifyCanRestoreFileIn(parent);
        receipt = PreparePayloadLocation(store, receipt, pins);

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
        var payload = store.Payload(receipt);
        if (file.VolumeSerial != ResidueFileGuard.GetVolumeSerial(store.PayloadRoot(receipt)))
        {
            TransferToQuarantine(store, choice, current, receipt, file, identity.Value, checkpoint, token, programData);
            return;
        }
        var metadata = ResidueFileTransfer.CaptureMetadata(path, ordinaryOnly: false);
        var fingerprint = ResidueFileTransfer.Digest(path, token);
        receipt = receipt with { State = SelectiveResidueState.BackedUp, Integrity = fingerprint, MovedMetadata = metadata };
        checkpoint(receipt);
        AfterBackupForTest?.Invoke();
        EnsureCurrent(choice, current, token);
        EnsureMachinePath(store, receipt, parent, path, requireProtectedPath: true, programData, file.Handle);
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

    private QuarantineRestoreResult RestoreFile(SelectiveResidueJournal store, SelectiveResidueReceipt receipt, CancellationToken token)
    {
        var path = receipt.Path;
        if (FileProtection(path, receipt.MachineScope) is { } protection)
            throw new IOException(LocalizationService.Source(protection));
        var parent = Path.GetDirectoryName(path)!;
        var payload = store.Payload(receipt);
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(parent);
        using var programData = PinProgramData(store, parent);
        store.PinPayloadRoot(pins, receipt);
        EnsureMachinePath(store, receipt, parent, null, requireProtectedPath: receipt.MovedMetadata is not null, programData);
        if (receipt.Transfer is not null) return RestoreTransfer(store, receipt, token, programData);
        if (receipt.MovedMetadata is not null) return RestoreMovedFile(store, receipt, token, programData);
        if (receipt.State == SelectiveResidueState.Restoring && IsAbsent(payload) &&
            !IsAbsent(path) && ResidueFileGuard.ReadRecoveryIdentity(parent, true) == receipt.ParentIdentity)
        {
            using var restored = ResidueFileGuard.OpenForMove(path, ResidueCategory.File, denyWrites: true);
            if (ResidueRecoveryIntegrity.Capture(path, false, token) == receipt.Integrity)
            {
                store.Save(receipt with { State = SelectiveResidueState.Restored });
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
        store.Save(receipt with { State = SelectiveResidueState.Restoring });
        programData?.Verify(parent, null);
        ResidueFileGuard.RenameNoReplace(file.Handle, path);
        if (!IsAbsent(payload) || ResidueRecoveryIntegrity.Capture(path, false, CancellationToken.None) != receipt.Integrity)
            throw new IOException(LocalizationService.Source(Unverified));
        store.Save(receipt with { State = SelectiveResidueState.Restored });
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
                JournalFor(IsMachine(item, choice.Target)) is not { } pruneStore ||
                !IsPrunePredecessor(pruneStore.Read(prior), choice.Target.IdentitySnapshot?.Id, item.Location, physical, stamp)))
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
                !IsInsideJournal(path, journal) && (userJournal is null || !IsInsideJournal(path, userJournal)) &&
                rules.DescribeFileSystemProtection(path, false, allowMachineCleanup: machine) is null ? null : unavailable;
        }
        catch (Exception ex) when (Expected(ex))
        {
            return unavailable;
        }
    }

    private static bool IsInsideJournal(string path, SelectiveResidueJournal store) =>
        ResiduePathRules.IsSameOrUnder(path, store.Root(false)) ||
        store.HasAlternate && ResiduePathRules.IsSameOrUnder(path, store.Root(true));

    private SelectiveResidueJournal? JournalFor(bool machine) => machine
        ? (elevated && journal.Machine ? journal : null)
        : (!elevated && !journal.Machine ? journal : elevated && userJournal is { Machine: false } ? userJournal : null);

    private SelectiveResidueJournal? JournalFor(SelectiveResidueReceipt receipt) =>
        JournalFor(IsMachineReceipt(receipt));

    private bool IsMachineReceipt(SelectiveResidueReceipt receipt) =>
        receipt.Category is ResidueCategory.RegistryKey or ResidueCategory.RegistryValue
            ? ResidueRegistryMutation.IsMachineReceipt(receipt)
            : rules.IsMachineCleanupPath(receipt.Path) || receipt.MachineScope is not null;

    // Machine items strictly require elevation and the admin-only store; profile items require a user-scope store.
    private string? ModeReason(bool machine) =>
        JournalFor(machine) is not null ? null : machine ? MachineElevation : ElevatedUserScope;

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

    private ProgramDataResiduePath? PinProgramData(SelectiveResidueJournal store, string parent) =>
        store.Machine && !store.TrustCurrentUserForTest &&
        ResiduePathRules.TryNormalize(rules.ProgramData, out var programData) &&
        ResiduePathRules.IsSameOrUnder(parent, programData)
            ? ProgramDataResiduePath.Open(programData)
            : null;

    private void EnsureMachinePath(SelectiveResidueJournal store, SelectiveResidueReceipt receipt, string parent, string? path,
        bool requireProtectedPath = false, ProgramDataResiduePath? programData = null, SafeFileHandle? target = null)
    {
        if (programData is not null)
        {
            programData.Verify(parent, path, target);
            return;
        }

        if (!store.Machine)
        {
            // A standard token can edit the profile store and HKCU, so elevation adds no reach outside the profile.
            if (elevated && !rules.IsInsideApprovedScope(parent, installLocation: null) &&
                !MachineUninstallAcl.StandardTokenCanAddTo(parent))
                throw new UnauthorizedAccessException(LocalizationService.Source("Uninstaller.Selective.VolumeTrust"));
            return;
        }
        if (store.TrustCurrentUserForTest || receipt.MachineScope is null && !requireProtectedPath) return;
        const uint writeOrReplace = 0x000D0156;
        if (!WindowsRecycleRemover.IsAdministratorControlledChain(parent) ||
            path is not null && !MachineUninstallAcl.IsAdministratorControlled(MachineUninstallAcl.ReadFile(path),
                writeOrReplace, registry: false, allowLegacyTerminalAce: false, inheritedOnly: false))
            throw new UnauthorizedAccessException(LocalizationService.Source("Uninstaller.Selective.VolumeTrust"));
    }

    private FileStream ReadPayload(SelectiveResidueJournal store, SelectiveResidueReceipt receipt, string digest, int maxLength)
    {
        var stream = SelectiveResidueJournal.OpenPlain(store.Payload(receipt.Id));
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
