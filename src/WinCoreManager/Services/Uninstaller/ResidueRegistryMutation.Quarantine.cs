using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed class SelectiveRegistryInconclusiveException(Exception cause)
    : IOException(LocalizationService.Source("Uninstaller.Selective.RegistryInconclusive"), cause);

/// <summary>The route needs a Registry transaction and KTM is unavailable. Nothing was changed; a later attempt may succeed.</summary>
internal sealed class SelectiveRegistryKtmUnavailableException(string key) : IOException(LocalizationService.Source(key));

/// <summary>Current evidence for a key handled by the rename route, compared with the verified backup.</summary>
internal enum SelectiveRegistryObservation
{
    /// <summary>Quarantine name holds the backed-up key and the original name is free: the removal is effective.</summary>
    Parked,
    /// <summary>Original name holds the backed-up key and the quarantine name is free.</summary>
    OriginalPresent,
    /// <summary>Quarantine key intact and the original name occupied again.</summary>
    Conflict,
    /// <summary>Quarantine key differs from the backup.</summary>
    ParkedChanged,
    /// <summary>Quarantine name free and the original name holds other content.</summary>
    OriginalChanged,
    /// <summary>Neither name exists.</summary>
    Missing,
    /// <summary>The Registry could not be read.</summary>
    Unknown,
}

internal sealed partial class ResidueRegistryMutation
{
    private const string QuarantineKeyPrefix = "WinCoreQuarantine-";
    private const uint RegistryWriteMask = 0xD0026;
    internal Action? AfterRegistryRenameForTest { get; set; }
    // Fault injection (E11-B02): reports KTM unavailable (6801) at a named phase, independently of the host.
    internal Func<string, bool>? KtmUnavailableForTest { get; set; }
    // Fault injection (E11-A02): the retained handle keeps reporting its pre-rename name, as observed natively.
    internal bool StaleRenamedHandleNameForTest { get; set; }
    private (SafeRegistryHandle Key, string Path)? staleName;

    private void FaultKtm(string phase)
    {
        if (KtmUnavailableForTest?.Invoke(phase) == true) throw new Win32Exception(ResourceManagerNotActive);
    }

    private void QuarantineRegistryLeaf(DirectSession session, string path, SelectiveResidueReceipt receipt,
        RegistryInvestigationFinding finding, Action<SelectiveRegistryBackup, bool> saveBackup,
        Action<SelectiveRegistryMove>? moved, CancellationToken token)
    {
        if (receipt.Category == ResidueCategory.RegistryValue)
            throw new SelectiveRegistryKtmUnavailableException("Uninstaller.Selective.RegistryValueNeedsKtm");
        if (finding.Source != RegistryInvestigationSource.Software)
            throw new SelectiveRegistryKtmUnavailableException("Uninstaller.Selective.RegistryLeafNeedsKtm");

        var parent = OpenSelectiveAncestors(session.Open, path);
        var parked = QuarantinePath(parent, receipt.Id);
        if (!IsKeyAbsent(session.Root, parked, session.View)) throw Conflict();
        using var key = session.Open(path, KeyRead | KeyCreateSubKey | KeySetValue | DeleteAccess);
        var backup = CaptureLeaf(key, out var stamp);
        RequireMachineRegistryChain(session, path, finding.Scope.Machine);
        if (stamp != finding.LastWrite || finding.ContentFingerprint != LeafFingerprint(backup, finding.DedicatedConfiguration))
            throw Changed();

        saveBackup(backup, true);
        token.ThrowIfCancellationRequested();
        EnsureInstallerIdle();
        RequireMachineRegistryChain(session, path, finding.Scope.Machine);
        VerifyLeaf(session, key, path, backup, stamp);
        MoveRegistryLeaf(session, key, path, parked, backup, SelectiveRegistryMove.Parked, moved);
    }

    private void RestoreRegistryLeaf(DirectSession session, string path, SelectiveResidueReceipt receipt,
        SelectiveRegistryBackup backup, Action beforeMutation, Action<SelectiveRegistryMove>? moved)
    {
        if (receipt.Category != ResidueCategory.RegistryKey)
            throw Changed();
        var parent = OpenSelectiveAncestors(session.Open, path);
        var parked = QuarantinePath(parent, receipt.Id);
        if (!IsKeyAbsent(session.Root, path, session.View)) throw Conflict();
        using var key = session.Open(parked, KeyRead | KeyCreateSubKey | KeySetValue | DeleteAccess);
        RequireMachineRegistryChain(session, parked, IsMachineReceipt(receipt));
        VerifyLeaf(session, key, parked, backup);
        beforeMutation();
        EnsureInstallerIdle();
        VerifyLeaf(session, key, parked, backup);
        MoveRegistryLeaf(session, key, parked, path, backup, SelectiveRegistryMove.Original, moved);
    }

    /// <summary>
    /// Recovery of a key removed in a transaction while KTM is now unavailable. The backup is rebuilt under the
    /// receipt's quarantine name, which the journal records first, and then moved to the original name without
    /// replacement. An interruption leaves the rebuilt key under the quarantine name, where the rename route resumes.
    /// </summary>
    private void RestoreLeafWithoutKtm(DirectSession session, string path, SelectiveResidueReceipt receipt,
        SelectiveRegistryBackup backup, Action beforeMutation, Action<SelectiveRegistryMove>? moved)
    {
        if (receipt.Category != ResidueCategory.RegistryKey)
            throw new SelectiveRegistryKtmUnavailableException("Uninstaller.Selective.RegistryValueNeedsKtm");
        // A quarantine name under Uninstall would be listed as a program while the recovery runs.
        if (ResiduePathRules.IsUninstallEntryPath(receipt.Path))
            throw new SelectiveRegistryKtmUnavailableException("Uninstaller.Selective.RegistryUninstallNeedsKtm");
        ValidateBackup(backup, leaf: true);
        var parentPath = OpenSelectiveAncestors(session.Open, path);
        var staging = QuarantinePath(parentPath, receipt.Id);
        var stagingName = staging[(parentPath.Length + 1)..];
        if (!IsKeyAbsent(session.Root, path, session.View) || !IsKeyAbsent(session.Root, staging, session.View))
            throw Conflict();
        using var guard = session.Open(parentPath, KeyRead | KeyCreateSubKey);
        if (receipt.RegistryGuardStamp is null ||
            WindowsResidueRegistry.QueryLeafInfo(guard, out _, out _) != receipt.RegistryGuardStamp)
            throw Conflict();
        RequireMachineRegistryChain(session, parentPath, IsMachineReceipt(receipt));
        beforeMutation();
        EnsureInstallerIdle();
        moved?.Invoke(SelectiveRegistryMove.None);
        Check(RegCreateKeyExW(guard, stagingName, 0, null, 0,
            KeyRead | KeySetValue | KeyCreateSubKey | WriteSecurity | DeleteAccess | session.View, 0, out var key, out var disposition));
        using (key)
        {
            // Never write into a key this call did not create.
            if (disposition != 1) throw Conflict();
            try
            {
                WriteBackupValues(key, backup);
                ApplySecurity(key, backup.Security!);
                VerifyLeaf(session, key, staging, backup);
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                // Nothing reached the original name: drop the partial copy so the receipt stays retryable.
                _ = RegDeleteKeyExW(guard, stagingName, session.View, 0);
                throw;
            }
            MoveRegistryLeaf(session, key, staging, path, backup, SelectiveRegistryMove.Original, moved);
        }
    }

    // Owner and group are written only when they differ: a standard token may hold an owner it cannot assign again.
    private static void ApplySecurity(SafeRegistryHandle key, byte[] security)
    {
        var expected = new RawSecurityDescriptor(security, 0);
        var current = new RawSecurityDescriptor(ReadSecurity(key), 0);
        var information = 4 | (expected.Owner == current.Owner ? 0 : 1) | (expected.Group == current.Group ? 0 : 2);
        Check(RegSetKeySecurity(key, information, security));
    }

    private void MoveRegistryLeaf(DirectSession session, SafeRegistryHandle key, string source, string destination,
        SelectiveRegistryBackup backup, SelectiveRegistryMove direction, Action<SelectiveRegistryMove>? moved)
    {
        if (!IsKeyAbsent(session.Root, destination, session.View)) throw Conflict();
        // Bind the rename to the open key. The destination must not exist, including if a writer creates it here.
        Check(RegRenameKey(key, null, destination[(destination.LastIndexOf('\\') + 1)..]));
        if (StaleRenamedHandleNameForTest) staleName = (key, source);
        try
        {
            // The kernel moved the verified handle. Persist that before any later check can fail.
            moved?.Invoke(direction);
            AfterRegistryRenameForTest?.Invoke();
            Check(RegFlushKey(key));
            VerifyMoved(session, key, source, destination, backup);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            // A writer may still hold a handle. Keep both names and all bytes instead of attempting a rollback.
            throw new SelectiveRegistryInconclusiveException(ex);
        }
        finally { staleName = null; }
    }

    /// <summary>
    /// Post-rename proof (E11-A02). The name reported for the renamed handle may stay stale, so it is not used. The
    /// source name must be free, the unique destination must open without following links in the same hive and view,
    /// and both the retained handle and the reopened destination must hold the backed-up values, native types, bytes,
    /// security descriptor and the same write stamp. Any divergence keeps both names for review.
    /// </summary>
    private void VerifyMoved(DirectSession session, SafeRegistryHandle key, string source, string destination,
        SelectiveRegistryBackup backup)
    {
        if (!IsKeyAbsent(session.Root, source, session.View)) throw Changed();
        using var reopened = session.Open(destination, KeyRead);
        var retained = CaptureLeaf(key, out var retainedStamp);
        var current = CaptureLeaf(reopened, out var currentStamp);
        if (currentStamp != retainedStamp || !SameLeaf(retained, backup) || !SameLeaf(current, backup))
            throw Changed();
    }

    /// <summary>Reads the current state of both names of a rename-route receipt. Never writes.</summary>
    internal SelectiveRegistryObservation Observe(SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup)
    {
        try
        {
            using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
            var session = new DirectSession(isolatedHive ?? root.Handle, rootPath, view);
            var parent = OpenSelectiveAncestors(session.Open, path);
            var parked = Inspect(session, QuarantinePath(parent, receipt.Id), backup);
            var original = Inspect(session, path, backup);
            return (parked, original) switch
            {
                (null, null) => SelectiveRegistryObservation.Missing,
                (true, null) => SelectiveRegistryObservation.Parked,
                (true, _) => SelectiveRegistryObservation.Conflict,
                (false, _) => SelectiveRegistryObservation.ParkedChanged,
                (null, true) => SelectiveRegistryObservation.OriginalPresent,
                (null, false) => SelectiveRegistryObservation.OriginalChanged,
            };
        }
        catch (Exception ex) when (IsExpected(ex) || ex is UnauthorizedAccessException)
        {
            return SelectiveRegistryObservation.Unknown;
        }
    }

    /// <summary>Current state of the original key or value of a transacted receipt. Throws when it cannot be read.</summary>
    internal bool? InspectTarget(SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup)
    {
        using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
        var session = new DirectSession(isolatedHive ?? root.Handle, rootPath, view);
        if (receipt.RegistryStructure != RegistryResidueStructure.Leaf)
            return IsKeyAbsent(session.Root, path, session.View) ? null :
                SameTree(ReadNativeTree(session.Open, path, CancellationToken.None).Backup, backup);
        if (receipt.Category == ResidueCategory.RegistryKey) return Inspect(session, path, backup);
        if (backup.Values is not [var expected] || IsKeyAbsent(session.Root, path, session.View)) return null;
        using var key = session.Open(path, KeyRead);
        if (ValueAbsent(key, expected.Name)) return null;
        var current = ReadSelectiveValue(key, expected.Name);
        return current.Type == expected.Type && current.Bytes.SequenceEqual(expected.Bytes);
    }

    // null: absent; true: identical to the backup; false: present with other content or shape.
    private static bool? Inspect(DirectSession session, string path, SelectiveRegistryBackup backup)
    {
        if (IsKeyAbsent(session.Root, path, session.View)) return null;
        using var key = session.Open(path, KeyRead);
        try { return SameLeaf(CaptureLeaf(key, out _), backup); }
        catch (IOException) { return false; }
    }

    private static bool IsMachineReceipt(SelectiveResidueReceipt receipt) =>
        receipt.Path.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase);

    private static SelectiveRegistryBackup CaptureLeaf(SafeRegistryHandle key, out long stamp)
    {
        stamp = WindowsResidueRegistry.QueryLeafInfo(key, out var children, out var count);
        if (children != 0 || count > 64 || !ValueAbsent(key, "SymbolicLinkValue")) throw Changed();
        using var wrapper = RegistryKey.FromHandle(new SafeRegistryHandle(key.DangerousGetHandle(), ownsHandle: false));
        var names = wrapper.GetValueNames();
        if (names.Length != count || names.Any(name => name.Any(char.IsControl))) throw Changed();
        var values = names.Order(StringComparer.OrdinalIgnoreCase).Select(name => ReadSelectiveValue(key, name)).ToArray();
        var security = ReadSecurity(key);
        if (WindowsResidueRegistry.QueryLeafInfo(key, out children, out count) != stamp ||
            children != 0 || count != values.Length)
            throw Changed();
        return new(values, security);
    }

    private void VerifyLeaf(DirectSession session, SafeRegistryHandle key, string path, SelectiveRegistryBackup backup,
        long? stamp = null)
    {
        var at = staleName is { } stale && ReferenceEquals(stale.Key, key)
            ? PathsEqual(stale.Path, path)
            : WindowsStartupRunRegistry.MatchesPath(key, session.RootPath, path);
        if (!at) throw Changed();
        var current = CaptureLeaf(key, out var observedStamp);
        if (stamp is not null && observedStamp != stamp || !SameLeaf(current, backup))
            throw Changed();
    }

    private static bool SameLeaf(SelectiveRegistryBackup current, SelectiveRegistryBackup backup) =>
        backup.Security is not null && current.Security!.SequenceEqual(backup.Security) &&
        current.Values.Length == backup.Values.Length &&
        current.Values.Zip(backup.Values).All(pair => pair.First.Name == pair.Second.Name &&
            pair.First.Type == pair.Second.Type && pair.First.Bytes.SequenceEqual(pair.Second.Bytes));

    private static string LeafFingerprint(SelectiveRegistryBackup backup, bool dedicatedConfiguration) =>
        ResidueOwnershipPolicy.Stamp(backup.Values.Select(value =>
        {
            if (!dedicatedConfiguration && value.Type is not (1 or 2)) throw Changed();
            var limited = false;
            return WindowsRegistryInvestigationReader.DescribeValue(value.Name, value.Type, value.Bytes,
                dedicatedConfiguration, ref limited) ?? throw Changed();
        }));

    internal bool IsProtectedHistoricalRegistryKey(string logical, string physical)
    {
        if (!Environment.IsPrivilegedProcess || MachinePhysicalPath(logical, physical) is not { } path)
            return false;
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            var session = new DirectSession(root.Handle, @"\REGISTRY\MACHINE", Environment.Is64BitOperatingSystem ? 0x100 : 0);
            RequireMachineRegistryChain(session, path, true);
            return true;
        }
        catch (Exception ex) when (IsExpected(ex)) { return false; }
    }

    private void RequireMachineRegistryChain(DirectSession session, string path, bool machine)
    {
        if (!machine || isolatedHive is not null) return;
        var current = path;
        var allowLegacy = MachineUninstallPolicy.IsLocalWindowsClient();
        while (current.Length > 0)
        {
            using var key = session.Open(current, KeyRead);
            if (!ValueAbsent(key, "SymbolicLinkValue") ||
                !MachineUninstallPolicy.IsAdministratorControlled(new RawSecurityDescriptor(ReadSecurity(key), 0),
                    RegistryWriteMask, registry: true, allowLegacyTerminalAce: allowLegacy, inheritedOnly: !PathsEqual(current, "SOFTWARE")))
                throw new UnauthorizedAccessException();
            var separator = current.LastIndexOf('\\');
            current = separator < 0 ? "" : current[..separator];
        }
    }

    private static string QuarantinePath(string parent, Guid id) => parent + "\\" + QuarantineKeyPrefix + id.ToString("N");

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegRenameKey(SafeRegistryHandle key, string? subKeyName, string newKeyName);
}
