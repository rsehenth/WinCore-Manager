using WinCoreManager.Localization;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services.Startup;

internal sealed record StartupRunValue(string Name, uint Type, byte[] Bytes)
{
    private static readonly UnicodeEncoding StrictUnicode = new(false, false, true);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Command
    {
        get
        {
            if (Type is not (1 or 2) || Bytes.Length is < 4 or > 32768 || Bytes.Length % 2 != 0
                || Bytes[^1] != 0 || Bytes[^2] != 0) return null;
            try
            {
                var text = StrictUnicode.GetString(Bytes, 0, Bytes.Length - 2);
                return text.Contains('\0') ? null : text;
            }
            catch (DecoderFallbackException) { return null; }
        }
    }

    public bool Matches(StartupRunValue? other) =>
        other is not null && Name == other.Name && Type == other.Type && Bytes.AsSpan().SequenceEqual(other.Bytes);
}

internal interface IStartupRunRegistry
{
    IReadOnlyList<StartupRunValue> Read();
    string? WriteRestriction();
    bool SupportsApprovalChanges => false;
    bool CanElevate => false;
    bool RequiresElevation => false;
    bool CompareApproval(StartupRunValue expected, byte[] before, byte[] after, CancellationToken token) => false;
    bool CompareApproval(StartupRunValue expected, RegistryHive targetHive, byte[]? before, byte[]? after, CancellationToken token) =>
        before is not null && after is not null && CompareApproval(expected, before, after, token);
    bool CompareExchange(string name, StartupRunValue? expected, StartupRunValue? replacement,
        string approval, CancellationToken token);
}

internal sealed record StartupRunSnapshot(StartupRunValue Value, string Approval)
{
    // Optional so existing journals retain exactly the same serialized fingerprint.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? EnabledApproval { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? DisabledApproval { get; init; }

    public string Fingerprint() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this)));
}

internal sealed class StartupRunSource(IStartupRunRegistry values, IStartupRegistry approvals,
    IStartupProductReader products, StartupPolicy policy, StartupRunBackups backups, StartupSource source = StartupSource.UserRun) : IStartupSource
{
    private RegistryHive Hive => source == StartupSource.UserRun ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
    private string ApprovalKey => source == StartupSource.MachineRun32 ? "Run32" : "Run";
    public string Label => source == StartupSource.UserRun ? "HKCU Run" : source == StartupSource.MachineRun32 ? "HKLM Run (32 bits)" : "HKLM Run (64 bits)";

    private StartupApproval ReadApproval(string name)
    {
        var user = StartupApproval.Read(approvals, RegistryHive.CurrentUser, ApprovalKey);
        var machine = Hive == RegistryHive.LocalMachine ? StartupApproval.Read(approvals, Hive, ApprovalKey) : StartupApproval.Empty;
        return StartupApproval.For(name, user, machine);
    }

    public void Read(List<StartupEntry> entries, List<string> warnings, CancellationToken token)
    {
        var live = values.Read();
        Dictionary<string, StartupRunSnapshot?> stored = new(StringComparer.OrdinalIgnoreCase);
        var backupAvailable = backups.IsAvailable();
        if (backupAvailable)
        {
            try { stored = backups.Read(warnings); }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { backupAvailable = false; }
        }
        var approved = StartupApproval.Read(approvals, RegistryHive.CurrentUser, ApprovalKey);
        var machine = Hive == RegistryHive.LocalMachine ? StartupApproval.Read(approvals, Hive, ApprovalKey) : StartupApproval.Empty;
        var restriction = values.WriteRestriction();
        if (approved is null || machine is null) warnings.Add(LocalizationService.Source("Message.0PartialStatus", Label));
        if (!backupAvailable) warnings.Add(LocalizationService.Source("Message.ASafeBackupLocationIsUnavailable"));
        foreach (var value in live)
        {
            token.ThrowIfCancellationRequested();
            if (!ValidName(value.Name)) continue;
            var approval = StartupApproval.For(value.Name, approved, machine);
            var hasSnapshot = stored.TryGetValue(value.Name, out var snapshot);
            var disabledByWinCore = hasSnapshot && snapshot is { DisabledApproval: { } dis } && snapshot.Value.Matches(value) && dis == approval.Token;
            var approvalJournalActive = hasSnapshot && snapshot is not null && snapshot.Value.Matches(value) &&
                (snapshot.Approval == approval.Token || snapshot.EnabledApproval == approval.Token || snapshot.DisabledApproval == approval.Token
                 || (snapshot.DisabledApproval is not null && approval.Status == StartupStatus.Enabled));
            var entry = Inspect(value, approval, backupAvailable, restriction, stored: false, disabledByWinCore: disabledByWinCore);
            if (backups.HasCorruption(value.Name, stored) || (hasSnapshot && !approvalJournalActive))
                entry = entry with { Protection = LocalizationService.Source("Message.ThisValueHasAConflictingOrInvalidBackup") };
            entries.Add(entry);
        }

        foreach (var (name, backup) in stored)
        {
            token.ThrowIfCancellationRequested();
            if (backup is null) continue;
            var current = live.FirstOrDefault(value => value.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var approval = StartupApproval.For(name, approved, machine);
            if (backup.Value.Matches(current) &&
                (backup.Approval == approval.Token || backup.EnabledApproval == approval.Token || backup.DisabledApproval == approval.Token
                 || (backup.DisabledApproval is not null && approval.Status == StartupStatus.Enabled))) continue;
            var entry = Inspect(backup.Value, approval, backupAvailable, restriction, stored: true, disabledByWinCore: false);
            if (current is not null)
                entry = entry with { Id = entry.Id + ":backup", Protection = LocalizationService.Source("Message.AnotherValueUsesTheOriginalRegistryName") };
            else if (approval.Token != backup.Approval)
                entry = entry with { Protection = LocalizationService.Source("Message.WindowsStateChangedAfterStartupWasDisabledCheck") };
            entries.Add(entry);
        }
    }

    public StartupChangeResult SetEnabled(StartupEntry expected, bool enabled, CancellationToken token)
    {
        if (expected.Source != source || !expected.CanChange || !ValidName(expected.Name)
            || expected.Id != Id(expected.Name))
            return new(StartupChangeStatus.Protected, LocalizationService.Source("Message.ThisRegistryEntryIsProtected"));
        if (enabled == (expected.Status == StartupStatus.Enabled))
            return new(StartupChangeStatus.Unchanged, LocalizationService.Source("Message.NoChangeNeeded"));

        using var backupLock = backups.Lock();
        var current = Find(expected.Id, token);
        if (current is null || !current.CanChange || current.Status != expected.Status || current.Stored != expected.Stored
            || current.Fingerprint != expected.Fingerprint || current.FilePath != expected.FilePath
            || current.Arguments != expected.Arguments) return Conflict();

        var snapshots = backups.Read([]);
        snapshots.TryGetValue(expected.Name, out var snapshot);
        var liveNow = values.Read().SingleOrDefault(value => value.Name == expected.Name);
        if (liveNow is not null && values.SupportsApprovalChanges)
            return SetApproval(current, liveNow, snapshot, enabled, token);
        StartupRunSnapshot? prepared = null;
        if (!enabled)
        {
            var live = liveNow;
            var approval = ReadApproval(expected.Name);
            if (live is null || approval.Status != StartupStatus.Enabled) return Conflict();
            var candidate = new StartupRunSnapshot(live, approval.Token);
            if (candidate.Fingerprint() != current.Fingerprint) return Conflict();
            snapshot ??= prepared = backups.Prepare(candidate);
        }

        try
        {
            if (snapshot is null || snapshot.Fingerprint() != current.Fingerprint
                || !values.CompareExchange(snapshot.Value.Name, enabled ? null : snapshot.Value,
                    enabled ? snapshot.Value : null, snapshot.Approval, token))
            {
                DiscardPreparedBackup(prepared);
                return Conflict();
            }
        }
        catch (StartupRunCommitException) { return Unconfirmed(); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            DiscardPreparedBackup(prepared);
            throw;
        }

        try
        {
            var after = Find(expected.Id, CancellationToken.None);
            if (after?.Stored == !enabled && after.Fingerprint == expected.Fingerprint && after.CanChange
                && after.Status == (enabled ? StartupStatus.Enabled : StartupStatus.Disabled))
            {
                if (enabled) backups.Complete(snapshot);
                return new(StartupChangeStatus.Applied, enabled
                    ? LocalizationService.Source("Message.OriginalValueRestoredTheChangeTakesEffectAt")
                    : LocalizationService.Source("Message.EntryDisabledAndSavedTheChangeTakesEffect"));
            }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { }
        return Unconfirmed();
    }

    private StartupChangeResult SetApproval(StartupEntry current, StartupRunValue live, StartupRunSnapshot? journal, bool enabled, CancellationToken token)
    {
        if (!values.SupportsApprovalChanges) return Conflict();
        var approval = ReadApproval(live.Name);
        var snapshot = new StartupRunSnapshot(live, approval.Token);
        if (snapshot.Fingerprint() != current.Fingerprint) return Conflict();
        var machineScoped = Hive == RegistryHive.LocalMachine;
        if (!StartupApproval.TryResolveTarget(approval.Token, machineScoped, out var targetHive, out var beforeBytes))
            return Conflict();

        StartupRunSnapshot? prepared = null;
        StartupRunSnapshot? superseded = null;
        byte[]? afterBytes;
        string expectedNextToken;
        var restoreOriginal = false;

        if (enabled)
        {
            if (approval.Status != StartupStatus.Disabled) return Conflict();
            if (journal is { DisabledApproval: { } dis } && journal.Value.Matches(live) && dis == approval.Token)
            {
                if (!StartupApproval.TryGetHiveBytes(journal.Approval, targetHive, out afterBytes)
                    || !StartupApproval.IsEnabledPart(afterBytes)) return Conflict();
                expectedNextToken = journal.Approval;
                restoreOriginal = true;
            }
            else
            {
                afterBytes = StartupApproval.EnabledBytes;
                expectedNextToken = StartupApproval.WithHiveBytes(approval.Token, targetHive, afterBytes);
                if (journal is not null && (!journal.Value.Matches(live) || journal.Approval != approval.Token
                    || journal.EnabledApproval != expectedNextToken)) return Conflict();
                journal ??= prepared = backups.Prepare(snapshot with { EnabledApproval = expectedNextToken });
            }
        }
        else
        {
            if (approval.Status != StartupStatus.Enabled) return Conflict();
            if (journal is { EnabledApproval: { } activeToken } && journal.Value.Matches(live) && activeToken == approval.Token)
            {
                if (!StartupApproval.TryGetHiveBytes(journal.Approval, targetHive, out afterBytes)
                    || !StartupApproval.IsDisabledPart(afterBytes)) return Conflict();
                expectedNextToken = journal.Approval;
                restoreOriginal = true;
            }
            else
            {
                if (journal is not null)
                {
                    if (journal.DisabledApproval is not null && journal.Value.Matches(live))
                        superseded = journal;
                    else
                        return Conflict();
                }
                afterBytes = StartupApproval.CreateDisabledBytes();
                expectedNextToken = StartupApproval.WithHiveBytes(approval.Token, targetHive, afterBytes);
                if (superseded is not null) backups.Complete(superseded);
                journal = prepared = backups.Prepare(snapshot with { DisabledApproval = expectedNextToken });
            }
        }

        bool changed;
        try { changed = values.CompareApproval(live, targetHive, beforeBytes, afterBytes, token); }
        catch (StartupRunCommitException) { return Unconfirmed(); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            DiscardPreparedBackup(prepared);
            throw;
        }
        if (!changed)
        {
            DiscardPreparedBackup(prepared);
            return Conflict();
        }

        try
        {
            var next = Find(current.Id, CancellationToken.None);
            var verified = new StartupRunSnapshot(live, expectedNextToken);
            if (next?.Fingerprint == verified.Fingerprint() && next.Status == (enabled ? StartupStatus.Enabled : StartupStatus.Disabled))
            {
                if (restoreOriginal && journal is not null) backups.Complete(journal);
                return new(StartupChangeStatus.Applied, LocalizationService.Source(enabled
                    ? "Startup.ApprovalEnabled"
                    : restoreOriginal ? "Startup.ApprovalRestored" : "Startup.ApprovalDisabled"));
            }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { }
        return Unconfirmed();
    }

    private void DiscardPreparedBackup(StartupRunSnapshot? prepared)
    {
        if (prepared is null) return;
        try { backups.Complete(prepared); }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { }
    }

    private StartupEntry? Find(string id, CancellationToken token)
    {
        List<StartupEntry> entries = [];
        Read(entries, [], token);
        return entries.SingleOrDefault(entry => entry.Id == id);
    }

    private StartupEntry Inspect(StartupRunValue value, StartupApproval approval, bool backupAvailable,
        string? restriction, bool stored, bool disabledByWinCore)
    {
        var command = value.Command;
        var target = command is null ? StartupTarget.Unresolved(LocalizationService.Source("Message.TheValueTypeOrDataIsUnsupported"))
            : StartupPaths.Command(command, expand: value.Type == 2);
        var product = products.Read(target.Path);
        var machineScoped = Hive == RegistryHive.LocalMachine;
        var targetHive = Hive;
        var approvalResolvable = !stored && values.SupportsApprovalChanges &&
            StartupApproval.TryResolveTarget(approval.Token, machineScoped, out targetHive, out _);
        var requiresElevation = stored
            ? values.RequiresElevation
            : approvalResolvable
                ? targetHive == RegistryHive.LocalMachine && values.RequiresElevation
                : values.RequiresElevation;

        string? approvalProtection = null;
        if (approval.Status == StartupStatus.Unknown)
        {
            approvalProtection = LocalizationService.Source("Message.StartupIsDisabledInWindowsOrItsStatus");
        }
        else if (!stored)
        {
            if (values.SupportsApprovalChanges)
            {
                if (!approvalResolvable)
                    approvalProtection = LocalizationService.Source("Startup.ApprovalStateUnsupported");
                else if (requiresElevation && !values.CanElevate && restriction is not null)
                    approvalProtection = restriction;
            }
            else if (approval.Status == StartupStatus.Disabled)
            {
                approvalProtection = LocalizationService.Source("Message.StartupIsDisabledInWindowsOrItsStatus");
            }
        }

        var effectiveRestriction = approvalResolvable && !requiresElevation ? null : restriction;
        var protection = policy.RegistryProtection(product, value.Name, command)
            ?? (!backupAvailable ? LocalizationService.Source("Message.ASafeBackupLocationIsUnavailable")
            : approvalProtection ?? effectiveRestriction);
        return new(Id(value.Name), value.Name, product?.Publisher, source,
            stored ? StartupStatus.Disabled : approval.Status, $"{Label} · {value.Name}",
            target.Path, target.Arguments, target.Problem, policy.Recognized(value.Name, product), protection,
            command is null ? null : new StartupRunSnapshot(value, approval.Token).Fingerprint(),
            Stored: stored || disabledByWinCore, command)
        {
            // Launcher completo mesmo quando indireto: permite localizar o aplicativo real e o ícone dele.
            DisplayName = DisplayName(value.Name, product?.Name),
            IconLauncher = command is null ? null : ProgramIconSource.LauncherPath(command, expand: value.Type == 2),
            RequiresElevation = requiresElevation,
        };
    }

    internal static string DisplayName(string name, string? productName)
    {
        const string electronPrefix = "electron.app.";
        if (!name.StartsWith(electronPrefix, StringComparison.OrdinalIgnoreCase)) return name;
        var suffix = name[electronPrefix.Length..];
        if (string.IsNullOrWhiteSpace(suffix) || !suffix.All(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_'))
            return name;
        return productName is { Length: > 0 and <= 120 } && !productName.Any(char.IsControl) &&
            productName.Equals(suffix, StringComparison.OrdinalIgnoreCase) ? productName : suffix;
    }

    internal static bool ValidName(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 512
        && !value.Any(char.IsControl);

    private string Id(string name) => source + ":" + name.ToUpperInvariant();

    private static StartupChangeResult Conflict() =>
        new(StartupChangeStatus.Conflict, LocalizationService.Source("Message.TheValueTargetOrWindowsStateChangedRefresh"));

    private static StartupChangeResult Unconfirmed() =>
        new(StartupChangeStatus.Unconfirmed, LocalizationService.Source("Message.TheValueWasWrittenButItsFinalState"));
}

internal sealed class StartupRunCommitException(Exception inner)
    : IOException(LocalizationService.Source("Message.CouldNotConfirmTheRegistryWriteWasSaved"), inner);

