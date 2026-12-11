using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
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
    Func<ResidueIdentitySnapshot?, bool>? machineEvidence = null, Func<bool>? trustedMachineProcess = null)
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
        ModeReason(IsMachine(item)) ?? (IsMachine(item) && !(hasMachineEvidence ?? HasMachineEvidence(target))
            ? MachineEvidenceMissing : CategoryReason(item));

    private string? CategoryReason(ResidueItem item) => item.Category switch
    {
        ResidueCategory.Folder => item.Investigation is
            { Children.Count: 0, DirectoryIdentity: not null, ParentIdentity: not null, EmptyDirectoryFingerprint: not null }
                ? FileProtection(item.Location) : "Uninstaller.Selective.Folder",
        ResidueCategory.RegistryKey or ResidueCategory.RegistryValue =>
            item.RegistryInvestigation is { } finding && registry.CanWriteSelective(finding)
                ? null : "ResidueAdvanced.RegistryReadOnly",
        ResidueCategory.File when item.Investigation is { FileIdentity: not null, ParentIdentity: not null } => FileProtection(item.Location),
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
        for (var i = 0; i < selection.Count; i++)
        {
            var choice = selection[i];
            var receipt = receipts[i];
            var item = choice.Item;
            var result = default(ResidueCleanupItemResult);
            string? technical = null;
            var inconclusive = false;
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
                    if (!ReferenceEquals(choice.Target, review.Target) || !review.AbsenceVerified ||
                        current is null || current.Policy is { } decision &&
                        (decision.ExpiresAt <= DateTimeOffset.UtcNow || decision.Ownership != ResidueOwnership.Exclusive))
                    {
                        var currentProtection = review.NonEligibleItems.FirstOrDefault(candidate => SameLocation(item, candidate))?.Policy;
                        result = Result(item, ResidueCleanupItemOutcome.SkippedInvalid,
                            review.Limitation is "Uninstaller.Residue.InstallationUnverified" or "Uninstaller.Residue.Reboot"
                                ? review.Limitation : currentProtection is null ? Changed :
                                    $"Uninstaller.Ownership.Reason.{currentProtection.Reason}");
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
                            var bytes = JsonSerializer.SerializeToUtf8Bytes(backup);
                            journal.SavePayload(receipt.Id, bytes);
                            using var readBack = ReadPayload(receipt, Digest(bytes), maxLength: 2 * 1024 * 1024);
                            Checkpoint(receipt with
                            {
                                State = SelectiveResidueState.BackedUp, Integrity = Digest(bytes), RegistryRenamed = renamed,
                            });
                            AfterBackupForTest?.Invoke();
                            EnsureCurrent(choice, current, token);
                        }, token);
                        AfterRegistryCommitForTest?.Invoke();
                        receipt = receipt with { RegistryGuardStamp = stamp };
                    }
                    else if (current.Category == ResidueCategory.Folder)
                    {
                        RemoveEmptyDirectory(choice, current, receipt, Checkpoint, token);
                    }
                    else
                    {
                        MoveFile(choice, current, receipt, Checkpoint, token);
                    }
                    result ??= Result(item, ResidueCleanupItemOutcome.Success, receipt.RegistryRenamed
                        ? "Uninstaller.Selective.RegistryQuarantined" : "Message.RemovedAfterBackup", receipt.Id);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                result = Result(item, ResidueCleanupItemOutcome.SkippedCancelled, Canceled);
            }
            catch (Exception ex) when (Expected(ex))
            {
                result = new()
                {
                    Item = item,
                    Outcome = ResidueCleanupItemOutcome.Failed,
                    Message = ex.Message,
                };
                inconclusive = ex is SelectiveRegistryInconclusiveException;
                var technicalException = ex.InnerException ?? ex;
                technical = technicalException is Win32Exception win32 ? $"Win32 {win32.NativeErrorCode}" : $"HRESULT 0x{technicalException.HResult:X8}";
            }

            Checkpoint(receipt with
            {
                State = inconclusive ? SelectiveResidueState.Inconclusive : result.Outcome switch
                {
                    ResidueCleanupItemOutcome.Success => SelectiveResidueState.Removed,
                    ResidueCleanupItemOutcome.SkippedInvalid => SelectiveResidueState.Blocked,
                    ResidueCleanupItemOutcome.SkippedCancelled => SelectiveResidueState.Canceled,
                    _ => SelectiveResidueState.Failed,
                },
                Message = technical is null ? result.Message : $"{result.Message} ({technical})",
                LegacyBackupId = item.Policy is null ? result.QuarantineEntryId : null,
            });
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
            WasCancelledByUser = results.Any(r => r.Outcome == ResidueCleanupItemOutcome.SkippedCancelled),
        };
        historyRecord.Status = report.IsFullSuccess ? HistoryStatus.Success
            : report.WasCancelledByUser && report.FailureCount == 0 ? HistoryStatus.Cancelled : HistoryStatus.Failure;
        historyRecord.Message = Summary(report);
        if (history is not HistoryService persistent ||
            await persistent.UpdateResidueOperationAsync(details, historyRecord.Status, historyRecord.Message).ConfigureAwait(false) == 0)
            await history.AddAsync(historyRecord).ConfigureAwait(false);
        return report;
    }

    internal static string Summary(ResidueCleanupReport report) =>
        LocalizationService.Source("Uninstaller.Selective.Summary", report.SuccessCount, report.FailureCount,
            report.Results.Count(result => result.Outcome == ResidueCleanupItemOutcome.SkippedInvalid),
            report.Results.Count(result => result.Outcome == ResidueCleanupItemOutcome.SkippedCancelled));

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
            trustedMachineProcess: MachineResidueProcessTrust.IsAvailable);

    internal IReadOnlyList<SelectiveResidueReceipt> GetReceipts() => journal.GetReceipts()
        .Where(receipt => receipt.OwnerSid == WindowsSessionCapabilities.CurrentUserSid()).ToArray();

    internal bool IsRecoverable(SelectiveResidueReceipt receipt) =>
        elevated == journal.Machine && receipt.Integrity is not null &&
        (receipt.Category == ResidueCategory.File
            ? receipt.State is SelectiveResidueState.Removed or SelectiveResidueState.BackedUp or SelectiveResidueState.Restoring or SelectiveResidueState.Failed
                && receipt.ParentIdentity is not null && File.Exists(journal.Payload(receipt.Id, receipt.AlternateVolume))
            : receipt.Category == ResidueCategory.Folder
                ? receipt.State == SelectiveResidueState.Removed && VerifyDirectoryBackup(receipt)
                : receipt.RegistryRenamed
                    ? receipt.State is SelectiveResidueState.Removed or SelectiveResidueState.BackedUp or
                        SelectiveResidueState.Inconclusive or SelectiveResidueState.Restoring
                    : receipt.State == SelectiveResidueState.Removed && receipt.RegistryGuardStamp is not null);

    internal QuarantineRestoreResult Restore(Guid id, CancellationToken token)
    {
        try
        {
            if (journal.Machine && trustedMachineProcess?.Invoke() == false)
                return new(QuarantineRestoreStatus.Failed, LocalizationService.Source("Uninstaller.Selective.MachineSource"), null);
            using var lease = journal.Acquire(create: false);
            var receipt = journal.Read(id);
            if (receipt.OwnerSid != WindowsSessionCapabilities.CurrentUserSid() || !IsRecoverable(receipt))
                return new(QuarantineRestoreStatus.Failed, LocalizationService.Source(Unverified), null);
            token.ThrowIfCancellationRequested();

            if (receipt.Category == ResidueCategory.File)
                return RestoreFile(receipt, token);
            if (receipt.Category == ResidueCategory.Folder)
                return RestoreEmptyDirectory(receipt, token);

            using var content = ReadPayload(receipt, receipt.Integrity!, maxLength: 2 * 1024 * 1024);
            var backup = JsonSerializer.Deserialize<SelectiveRegistryBackup>(content) ?? throw new IOException();
            try
            {
                registry.RestoreSelective(receipt, backup, () =>
                {
                    EnsureRecoveryContext(receipt, token);
                    journal.Save(receipt with { State = SelectiveResidueState.Restoring });
                });
            }
            catch (SelectiveRegistryInconclusiveException ex)
            {
                journal.Save(receipt with { State = SelectiveResidueState.Inconclusive, Message = ex.Message });
                throw;
            }
            journal.Save(receipt with { State = SelectiveResidueState.Restored });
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
        if (FileProtection(path) is { } protection)
            throw new IOException(LocalizationService.Source(protection));
        if (!rules.IsInsideApprovedScope(path, choice.Target.Location))
            throw new IOException(LocalizationService.Source("Uninstaller.Selective.FileScope"));
        var parent = Path.GetDirectoryName(path)!;
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(parent);
        ResidueFileGuard.VerifyCanRestoreFileIn(parent);
        var alternate = !SameVolume(path, journal.Root(false));
        if (alternate && (!journal.HasAlternate || !SameVolume(path, journal.Root(true))))
            throw new IOException(LocalizationService.Source("Message.QuarantineCrossVolume"));
        var root = journal.Root(alternate);
        journal.PinPayloadRoot(pins, alternate, create: true);

        using var file = ResidueFileGuard.OpenForMove(path, ResidueCategory.File, denyWrites: true);
        var identity = current.Investigation?.FileIdentity;
        if (identity is null || ResidueFileGuard.ReadCleanupIdentity(file.Handle, path) != identity ||
            file.VolumeSerial != ResidueFileGuard.GetVolumeSerial(root))
            throw new IOException(LocalizationService.Source(Changed));
        var fingerprint = ResidueRecoveryIntegrity.Capture(path, false, token);
        var parentIdentity = ResidueFileGuard.ReadRecoveryIdentity(parent, true);
        if (parentIdentity != current.Investigation?.ParentIdentity)
            throw new IOException(LocalizationService.Source(Changed));
        var payload = journal.Payload(receipt.Id, alternate);
        checkpoint(receipt with
        {
            State = SelectiveResidueState.BackedUp, Integrity = fingerprint, ParentIdentity = parentIdentity, AlternateVolume = alternate,
        });
        AfterBackupForTest?.Invoke();
        EnsureCurrent(choice, current, token);
        if (ResidueFileGuard.ReadCleanupIdentity(file.Handle, path) != identity)
            throw new IOException(LocalizationService.Source(Changed));
        ResidueFileGuard.RenameNoReplace(file.Handle, payload);
        AfterFileMoveForTest?.Invoke();
        if (!IsAbsent(path) || ResidueRecoveryIntegrity.Capture(payload, false, CancellationToken.None) != fingerprint)
            throw new IOException(LocalizationService.Source(Unverified));
    }

    private QuarantineRestoreResult RestoreFile(SelectiveResidueReceipt receipt, CancellationToken token)
    {
        var path = receipt.Path;
        if (FileProtection(path) is { } protection)
            throw new IOException(LocalizationService.Source(protection));
        var parent = Path.GetDirectoryName(path)!;
        var payload = journal.Payload(receipt.Id, receipt.AlternateVolume);
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(parent);
        journal.PinPayloadRoot(pins, receipt.AlternateVolume);
        if (!IsAbsent(path) || ResidueFileGuard.ReadRecoveryIdentity(parent, true) != receipt.ParentIdentity)
            return new(QuarantineRestoreStatus.ConflictDestinationExists, LocalizationService.Source(Conflict), null);

        using var file = ResidueFileGuard.OpenForMove(payload, ResidueCategory.File, denyWrites: true);
        if (ResidueRecoveryIntegrity.Capture(payload, false, token) != receipt.Integrity)
            throw new IOException(LocalizationService.Source("Message.TheQuarantinedContentChangedOrIsIncompleteRestore"));
        EnsureRecoveryContext(receipt, token);
        journal.Save(receipt with { State = SelectiveResidueState.Restoring });
        ResidueFileGuard.RenameNoReplace(file.Handle, path);
        if (!IsAbsent(payload) || ResidueRecoveryIntegrity.Capture(path, false, CancellationToken.None) != receipt.Integrity)
            throw new IOException(LocalizationService.Source(Unverified));
        journal.Save(receipt with { State = SelectiveResidueState.Restored });
        return new(QuarantineRestoreStatus.Restored, LocalizationService.Source("Message.ItemRestoredToItsOriginalLocation"), null);
    }

    private void EnsureRecoveryContext(SelectiveResidueReceipt receipt, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (receipt.Registration is not { } registration ||
            !canMutate(new PostUninstallTarget(registration.ToProgram(receipt.Program)), receipt.Path))
            throw new IOException(LocalizationService.Source("Uninstaller.Residue.InstallationUnverified"));
    }

    private void EnsureCurrent(ReviewedResidueSelection choice, ResidueItem item, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (IsMachine(item) && !HasMachineEvidence(choice.Target))
            throw new IOException(LocalizationService.Source(MachineEvidenceMissing));
        if (item.Policy?.ExpiresAt <= DateTimeOffset.UtcNow || !canMutate(choice.Target, item.Location))
            throw new IOException(LocalizationService.Source("Uninstaller.Residue.InstallationUnverified"));
    }

    private string? FileProtection(string path)
    {
        const string unavailable = "Uninstaller.Selective.FileScope";
        try
        {
            var machine = rules.IsMachineCleanupPath(path);
            if (ModeReason(machine) is { } mode)
                return mode;
            if (machine && !SameVolume(path, journal.Root(false)))
                return "Message.QuarantineCrossVolume";
            return ResiduePathRules.TryNormalize(path, out var normalized) && PathsEqual(path, normalized) &&
                ResidueRecoveryIntegrity.Supports(path) &&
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

    private bool IsMachine(ResidueItem item) => item.IsRegistry
        ? item.RegistryInvestigation?.Scope.Machine ?? item.Location.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)
        : rules.IsMachineCleanupPath(item.Location);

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

    private static SelectiveResidueReceipt NewReceipt(ReviewedResidueSelection choice, Guid operation, string sid) =>
        new(Guid.NewGuid(), operation, choice.Target.IdentitySnapshot?.Id, sid, choice.Target.Program.Name,
            choice.Target.Program.DisplayVersion, choice.Item.Location, choice.Item.Category, choice.Item.Policy?.Revision,
            DateTimeOffset.Now, choice.Item.ValueName, choice.Item.Is64BitView, choice.Item.RegistryInvestigation?.PhysicalPath,
            AdditionalConsent: choice.ConsentGranted && choice.Item.Policy?.RequiresAdditionalConsent == true,
            Registration: new(choice.Target.Program.RegistryPath, choice.Target.Program.RegistryKeyName, choice.Target.Program.Is64Bit,
                choice.Target.Program.Kind, choice.Target.Program.MsiProductCode, choice.Target.Program.MsiContext));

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
