using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed record SelectiveRegistryValue(string Name, int Type, byte[] Bytes);
internal sealed record SelectiveRegistryBranch(string RelativePath, SelectiveRegistryValue[] Values, byte[] Security,
    SelectiveRegistryKeyMetadata? Key = null);

internal sealed record SelectiveRegistryBackup(SelectiveRegistryValue[] Values, byte[]? Security,
    SelectiveRegistryBranch[]? Branches = null, SelectiveRegistryKeyMetadata? Key = null);
internal sealed class SelectiveRegistryConflictException(string message) : IOException(message);

internal sealed partial class ResidueRegistryMutation
{
    private const int WriteSecurity = 0xC0000;
    private const int OwnerGroupDacl = 7;
    private const string RegistryConflict = "Uninstaller.Selective.Conflict";

    internal bool CanWriteSelective(RegistryInvestigationFinding finding) =>
        finding.NarrowReference && finding.ContentFingerprint is not null && finding.LastWrite > 0 &&
        finding.ValueName?.Any(char.IsControl) != true &&
        (!finding.DedicatedConfiguration || finding is { Source: RegistryInvestigationSource.Software, ValueName: null, IsProtected: false }) &&
        (finding.ExclusiveProtocol ? CanWriteProtocol(finding) : finding.Scope.Machine
            ? CanWriteMachine(finding.Path, allowUninstallEntry: finding.Source == RegistryInvestigationSource.Arp && finding.OrphanArpVerified) &&
              MachinePhysicalPath(finding.Path, finding.PhysicalPath) is not null
            : finding.Scope.Sid is { } sid && CanWrite(ResidueRegistryHive.CurrentUser, finding.Path) &&
              PathsEqual(finding.PhysicalPath, $@"\REGISTRY\USER\{sid}\{finding.Path}"));

    /// <summary>
    /// Restriction shown before consent: values and Uninstall entries have no route without a Registry transaction
    /// (E11-A02). KTM can change within a boot, so the hive that would be written is probed on each call. The
    /// operation probes again and refuses without mutation if KTM becomes unavailable afterwards.
    /// </summary>
    internal string? TransactionRestriction(RegistryInvestigationFinding finding, bool value)
    {
        if (!value && finding.Source == RegistryInvestigationSource.Software && finding.TreeProof is null) return null;
        try
        {
            var currentUserProtocol = finding.ExclusiveProtocol && !finding.Scope.Machine;
            using var root = finding.Scope.Machine
                ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                : RegistryKey.OpenBaseKey(currentUserProtocol ? RegistryHive.Users : RegistryHive.CurrentUser, RegistryView.Default);
            var separator = finding.Path.IndexOf('\\');
            var probe = currentUserProtocol ? finding.Scope.Sid + "_Classes"
                : finding.ExclusiveProtocol ? RegistryProtocolReferences.Classes
                : separator < 0 ? finding.Path : finding.Path[..separator];
            using var transaction = WindowsStartupRunRegistry.Begin();
            var status = WindowsStartupRunRegistry.RegOpenKeyTransactedW(isolatedHive ?? root.Handle, probe,
                OpenLink, KeyRead, out var key, transaction, 0);
            key.Dispose();
            if (status != ResourceManagerNotActive && KtmUnavailableForTest?.Invoke("probe") != true) return null;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return null;
        }
        return finding.TreeProof is not null ? RegistryTreeNeedsKtm : value ? "Uninstaller.Selective.RegistryValueNeedsKtm"
            : finding.Source == RegistryInvestigationSource.Arp ? "Uninstaller.Selective.RegistryUninstallNeedsKtm"
            : "Uninstaller.Selective.RegistryLeafNeedsKtm";
    }

    // HKLM is written only by an elevated instance (or a loaded test hive), under the same protections as the review.
    internal bool CanWriteMachine(string path, bool allowUninstallEntry = false)
    {
        if (!ValidPath(path) || (isolatedHive is null ? !Environment.IsPrivilegedProcess : GetIsolatedHivePath() is null))
            return false;
        var full = @"HKEY_LOCAL_MACHINE\" + path;
        return rules.DescribeRegistryProtection(full,
            allowUninstallEntry && ResiduePathRules.IsUninstallEntryPath(full) ? [full] : []) is null;
    }

    /// <summary>
    /// Physical HKLM path, relative to \REGISTRY\MACHINE, that the reviewed logical path resolves to. Only the
    /// identity mapping and the WOW64 SOFTWARE redirection are accepted; the mutation then opens the physical key in
    /// the 64-bit view, so neither view can be redirected to another object between review and commit.
    /// </summary>
    internal static string? MachinePhysicalPath(string path, string? physical)
    {
        const string machine = @"\REGISTRY\MACHINE\";
        const string software = @"SOFTWARE\";
        if (physical is null || !physical.StartsWith(machine, StringComparison.OrdinalIgnoreCase)) return null;
        var relative = physical[machine.Length..];
        if (PathsEqual(relative, path)) return relative;
        return path.StartsWith(software, StringComparison.OrdinalIgnoreCase) &&
            PathsEqual(relative, software + @"WOW6432Node\" + path[software.Length..]) ? relative : null;
    }

    internal long? RemoveSelective(SelectiveResidueReceipt receipt, RegistryInvestigationFinding finding,
        Action<SelectiveRegistryBackup> saveBackup, CancellationToken token,
        Action<SafeRegistryHandle, long>? emptied = null)
    {
        if (!CanWriteSelective(finding) || (receipt.RegistryStructure != RegistryResidueStructure.Leaf) != (finding.TreeProof is not null) ||
            (receipt.RegistryStructure == RegistryResidueStructure.Protocol) != finding.ExclusiveProtocol)
            throw new UnauthorizedAccessException();

        using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
        var direct = new DirectSession(isolatedHive ?? root.Handle, rootPath, view);
        var leaf = receipt.Category == ResidueCategory.RegistryKey;
        var name = receipt.ValueName;
        using var transaction = WindowsStartupRunRegistry.Begin();
        var session = new TransactedSession(direct.Root, rootPath, transaction, view);
        SafeRegistryHandle? guard = null;
        var backedUp = false;
        void SaveBackup(SelectiveRegistryBackup backup)
        {
            saveBackup(backup);
            backedUp = true;
        }
        try
        {
            string guardPath;
            long guardBefore;
            // KTM can become unavailable within a boot (E11-I01), so the route is chosen per operation and per phase.
            // Every failure in this block precedes the commit: disposing the transaction leaves the Registry untouched.
            try
            {
                FaultKtm("open");
                var parentPath = OpenSelectiveAncestors(session.Open, path);
                guardPath = leaf ? parentPath : path;
                RequireMachineRegistryChain(direct, path, finding.Scope.Machine);
                // A retained handle cannot resolve to a replacement key after the transaction commits.
                guard = direct.Open(guardPath, KeyRead);
                guardBefore = WindowsResidueRegistry.QueryLeafInfo(guard, out _, out _);
                if (finding.TreeProof is { } tree)
                    StageRegistryTreeRemoval(session, direct, path, tree, finding, SaveBackup, token);
                else
                {
                    StageRemoval(session, direct, path, leaf, name, finding, SaveBackup, token);
                }
                FaultKtm("commit");
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ResourceManagerNotActive)
            {
                transaction.Dispose();
                if (finding.TreeProof is not null)
                    throw new SelectiveRegistryKtmUnavailableException(RegistryTreeNeedsKtm);
                BackupRegistryLeafWithoutKtm(direct, path, receipt, finding, backedUp ? null : SaveBackup, token);
                throw;
            }
            var stamp = CommitRemoval(transaction, direct, guard, guardPath, guardBefore, path, leaf, name);
            if (!leaf && finding.CanProveEmptyAfterRemoval && emptied is not null && IsEmptyAt(guard, stamp))
            {
                emptied(guard, stamp);
                guard = null;
            }
            return stamp;
        }
        finally { guard?.Dispose(); }
    }

    private void StageRemoval(TransactedSession session, DirectSession direct, string path, bool leaf, string? name,
        RegistryInvestigationFinding finding, Action<SelectiveRegistryBackup> saveBackup, CancellationToken token)
    {
        using var key = session.Open(path, KeyRead | (leaf ? DeleteAccess : KeySetValue));
        var stamp = WindowsResidueRegistry.QueryLeafInfo(key, out var children, out var count);
        if (stamp != finding.LastWrite || (leaf && (children != 0 || count > 64)) ||
            finding.CanProveEmptyAfterRemoval && (children != 0 || count != 1))
            throw Changed();
        using var wrapper = RegistryKey.FromHandle(new SafeRegistryHandle(key.DangerousGetHandle(), ownsHandle: false));
        var names = leaf ? wrapper.GetValueNames().Order(StringComparer.OrdinalIgnoreCase).ToArray() : [name!];
        if (leaf && names.Length != count) throw Changed();
        var observations = names.Select(ReadObservation).ToArray();
        var fingerprint = leaf
            ? ResidueOwnershipPolicy.Stamp(observations.OrderBy(value => value.Name, StringComparer.OrdinalIgnoreCase))
            : observations.Single().Fingerprint;
        if (finding.ContentFingerprint != fingerprint ||
            !leaf && finding.ValueType != observations.Single().TypeName)
            throw Changed();

        using var plain = direct.Open(path, KeyRead);
        var checkSystemAcl = leaf && (finding.DedicatedConfiguration || finding.PruneAfterValue is not null);
        SelectiveRegistryKeyMetadata? metadata = null;
        if (leaf)
        {
            // Read outside the transaction: the relative open of the system ACL needs a plain key object.
            metadata = CaptureKeyMetadata(plain);
        }
        var backup = new SelectiveRegistryBackup(names.Select(value => ReadSelectiveValue(key, value)).ToArray(),
            leaf ? ReadLeafSecurity(key) : null, Key: metadata);
        if (backup.Values.Zip(observations).Any(pair =>
            pair.Second.Type != pair.First.Type ||
            pair.Second.Fingerprint != Convert.ToHexString(SHA256.HashData(pair.First.Bytes))))
            throw Changed();
        saveBackup(backup);
        token.ThrowIfCancellationRequested();
        EnsureInstallerIdle();
        RequireMachineRegistryChain(direct, path, finding.Scope.Machine);
        if (WindowsResidueRegistry.QueryLeafInfo(key, out children, out _) != stamp || leaf && children != 0 ||
            leaf && !ReadLeafSecurity(key).SequenceEqual(backup.Security!) ||
            finding.CanProveEmptyAfterRemoval && !HasSingleValue(key))
            throw Changed();
        FaultKtm("mutate");
        if (leaf)
            DeleteTransactedKey(session, path);
        else
            Check(RegDeleteValueW(key, name!));

        // Before the first transactional write, TxR may still admit a writer using an ordinary handle.
        // Check the committed view after staging. A later conflicting write is arbitrated by KTM.
        if (WindowsResidueRegistry.QueryLeafInfo(plain, out children, out count) != stamp ||
            !WindowsStartupRunRegistry.MatchesPath(plain, direct.RootPath, path) ||
            leaf && (children != 0 || count != backup.Values.Length || !ReadLeafSecurity(plain).SequenceEqual(backup.Security!)) ||
            finding.CanProveEmptyAfterRemoval && !HasSingleValue(plain))
            throw Changed();
        foreach (var value in backup.Values)
            VerifyValue(plain, value);
        if (leaf) VerifyKeyMetadata(plain, backup.Key);
        if (WindowsResidueRegistry.QueryLeafInfo(plain, out _, out _) != stamp) throw Changed();
        token.ThrowIfCancellationRequested();

        byte[] ReadLeafSecurity(SafeRegistryHandle handle) =>
            checkSystemAcl ? ReadReconstructibleSecurity(handle) : ReadSecurity(handle);

        RegistryInvestigationValue ReadObservation(string value)
        {
            var limited = false;
            var nativeLeaf = finding.OrphanArpVerified || finding.DedicatedConfiguration;
            return WindowsRegistryInvestigationReader.ReadValue(key, value, nativeLeaf, ref limited,
                readAllNative: nativeLeaf) is { Fingerprint: not null } observation && !limited
                ? observation : throw Changed();
        }
    }

    private static bool HasSingleValue(SafeRegistryHandle handle)
    {
        WindowsResidueRegistry.QueryLeafInfo(handle, out var children, out var values);
        return children == 0 && values == 1;
    }

    private static bool IsEmptyAt(SafeRegistryHandle handle, long stamp)
    {
        try
        {
            return WindowsResidueRegistry.QueryLeafInfo(handle, out var children, out var values) == stamp &&
                children == 0 && values == 0;
        }
        catch (Exception ex) when (IsExpected(ex)) { return false; }
    }

    // A failed commit has an unknown outcome: the Registry itself decides between "not applied" and "applied".
    // After the commit, any check that cannot be completed leaves the receipt inconclusive instead of failed.
    private long CommitRemoval(SafeFileHandle transaction, DirectSession direct, SafeRegistryHandle guard, string guardPath,
        long guardBefore, string path, bool leaf, string? name)
    {
        bool Applied() => WindowsStartupRunRegistry.MatchesPath(guard, direct.RootPath, guardPath) &&
            (leaf ? IsKeyAbsent(direct.Root, path, direct.View) : ValueAbsent(guard, name!));
        try
        {
            Commit(transaction);
            FaultKtm("committed");
        }
        catch (Win32Exception ex)
        {
            bool applied;
            try { applied = Applied(); }
            catch (Exception check) when (IsExpected(check)) { throw new SelectiveRegistryInconclusiveException(ex); }
            if (!applied) throw;
        }
        try
        {
            if (!Applied()) throw Changed();
            Check(RegFlushKey(guard));
            var guardStamp = WindowsResidueRegistry.QueryLeafInfo(guard, out _, out _);
            if (guardStamp <= guardBefore) throw Changed();
            return guardStamp;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            throw new SelectiveRegistryInconclusiveException(ex);
        }
    }

    internal void RestoreSelective(SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup, Action beforeCommit)
    {
        using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
        var direct = new DirectSession(isolatedHive ?? root.Handle, rootPath, view);
        using var transaction = WindowsStartupRunRegistry.Begin();
        var session = new TransactedSession(direct.Root, rootPath, transaction, view);
        var leaf = receipt.Category == ResidueCategory.RegistryKey;
        var name = receipt.ValueName;
        if (!leaf && (name is null || backup.Security is not null || backup.Values is not [var single] || single.Name != name))
            throw Changed();

        try
        {
            FaultKtm("restore");
            var parentPath = OpenSelectiveAncestors(session.Open, path);
            var isUninstallLeaf = leaf && ResiduePathRules.IsUninstallEntryPath(receipt.Path);
            using (var guard = session.Open(leaf ? parentPath : path, KeyRead | (leaf ? KeyCreateSubKey : KeySetValue)))
            {
                var legacyCopyPresent = false;
                if (receipt.RegistryRenamed)
                {
                    if (!leaf || receipt.RegistryStructure != RegistryResidueStructure.Leaf) throw Changed();
                    legacyCopyPresent = VerifyLegacyRecoverySource(direct, parentPath, path, receipt, backup);
                    RequireMachineRegistryChain(direct, parentPath, IsMachineReceipt(receipt));
                }
                // Legacy receipts with no parked key still depend on the original parent stamp.
                if (!legacyCopyPresent)
                {
                    if (receipt.RegistryGuardStamp is null ||
                        (!isUninstallLeaf && WindowsResidueRegistry.QueryLeafInfo(guard, out _, out _) != receipt.RegistryGuardStamp))
                        throw Conflict();
                }
                EnsureInstallerIdle();
                if (receipt.RegistryStructure != RegistryResidueStructure.Leaf)
                    StageRegistryTreeRestore(session, direct, path, receipt, backup);
                else if (leaf)
                {
                    if (backup.Branches is not null) throw Changed();
                    ValidateBackup(backup, leaf: true);
                    Check(RegCreateKeyTransactedW(guard, path[(parentPath.Length + 1)..], 0, CreationClass(backup),
                        CreationOptions(backup), KeyRead | KeySetValue | WriteSecurity | SystemAclAccess(backup.Key) | view, 0, out var key, out var disposition, transaction, 0));
                    using (key)
                    {
                        if (disposition != 1 || !WindowsStartupRunRegistry.MatchesPath(key, rootPath, path))
                            throw Conflict();
                        WriteBackupValues(key, backup);
                        if (!ReadSecurity(key).SequenceEqual(backup.Security!)) ApplySecurity(key, backup.Security!);
                        var security = receipt.PrunedFromValue is null ? ReadSecurity(key) : ReadReconstructibleSecurity(key);
                        if (!security.SequenceEqual(backup.Security!)) throw Changed();
                        ApplySystemAcl(key, backup.Key);
                        VerifyKeyMetadata(key, backup.Key, stagedCreation: true);
                    }
                }
                else
                {
                    if (!ValueAbsent(guard, name!)) throw Conflict();
                    using var plain = direct.Open(path, KeyRead);
                    WriteBackupValues(guard, backup);
                    if (!ValueAbsent(plain, name!)) throw Conflict();
                }
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ResourceManagerNotActive)
        {
            throw new SelectiveRegistryKtmUnavailableException("Uninstaller.Selective.RegistryRecoveryNeedsKtm");
        }

        beforeCommit();
        Commit(transaction);
        using var committed = direct.Open(path, KeyRead);
        if (receipt.RegistryStructure != RegistryResidueStructure.Leaf)
        {
            if (!SameTree(ReadNativeTree(direct.Open, path, CancellationToken.None).Backup, backup)) throw Changed();
        }
        else if (leaf)
        {
            VerifyLeaf(direct, committed, path, backup);
            if (backup.Key is not null) VerifyKeyMetadata(committed, backup.Key);
        }
        else
            foreach (var value in backup.Values)
                VerifyValue(committed, value);
        Check(RegFlushKey(committed));
    }

    internal long RestoredPruneStamp(SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup)
    {
        if (receipt.PrunedFromValue is null || backup is not { Values.Length: 0, Branches: null, Security: not null })
            throw Changed();
        using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
        var session = new DirectSession(isolatedHive ?? root.Handle, rootPath, view);
        RequireMachineRegistryChain(session, path, IsMachineReceipt(receipt));
        using var key = session.Open(path, KeyRead);
        if (!SameLeaf(CaptureLeaf(key, out var stamp), backup)) throw Changed();
        return stamp;
    }

    private static void ValidateBackup(SelectiveRegistryBackup backup, bool leaf)
    {
        if (leaf && (backup.Security is not { Length: > 0 and <= 65536 } || backup.Values.Length > 64))
            throw Changed();
    }

    private static void WriteBackupValues(SafeRegistryHandle key, SelectiveRegistryBackup backup)
    {
        foreach (var value in backup.Values)
        {
            if (value.Name.Any(char.IsControl) || value.Type is not (0 or 1 or 2 or 3 or 4 or 7 or 11) ||
                value.Bytes.Length > 8192 ||
                value.Type is 1 or 2 or 7 && value.Bytes.Length % 2 != 0 ||
                value.Type == 4 && value.Bytes.Length != 4 ||
                value.Type == 11 && value.Bytes.Length != 8)
                throw Changed();
            Check(RegSetValueExW(key, value.Name, 0, value.Type, value.Bytes, value.Bytes.Length));
            VerifyValue(key, value);
        }
    }

    private static void VerifyValue(SafeRegistryHandle key, SelectiveRegistryValue value)
    {
        var observed = ReadSelectiveValue(key, value.Name);
        if (value.Type != observed.Type || !value.Bytes.SequenceEqual(observed.Bytes)) throw Changed();
    }

    private RegistryKey OpenSelectiveRoot(SelectiveResidueReceipt receipt, out string path, out string rootPath, out int view)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value;
        if (receipt.RegistryStructure is not (RegistryResidueStructure.Leaf or RegistryResidueStructure.ConfigurationTree or
                RegistryResidueStructure.Protocol) ||
            receipt.RegistryStructure != RegistryResidueStructure.Leaf &&
                (receipt.Category != ResidueCategory.RegistryKey || receipt.ValueName is not null || receipt.RegistryRenamed))
            throw new UnauthorizedAccessException();
        if (receipt.RegistryStructure == RegistryResidueStructure.Protocol)
            return OpenProtocolRoot(receipt, sid, out path, out rootPath, out view);
        if (sid is not null && sid == receipt.OwnerSid && ResiduePathRules.TryParseRegistryPath(receipt.Path, out var machineHive, out var logical) &&
            machineHive == ResidueRegistryHive.LocalMachine)
        {
            if (!CanWriteMachine(logical, allowUninstallEntry: ResiduePathRules.IsUninstallEntryPath(receipt.Path)) ||
                MachinePhysicalPath(logical, receipt.PhysicalRegistryPath) is not { } physical ||
                !ValidPath(physical) || receipt.Category is not (ResidueCategory.RegistryKey or ResidueCategory.RegistryValue))
                throw new UnauthorizedAccessException();
            path = physical;
            rootPath = isolatedHive is null ? @"\REGISTRY\MACHINE" : GetIsolatedHivePath() ?? throw Changed();
            view = isolatedHive is null && Environment.Is64BitOperatingSystem ? 0x0100 : 0;
            return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        }
        if (sid is null || sid != receipt.OwnerSid || !ResiduePathRules.TryParseRegistryPath(receipt.Path, out var hive, out path) ||
            !CanWrite(hive, path) || rules.DescribeRegistryProtection(receipt.Path,
                ResiduePathRules.IsUninstallEntryPath(receipt.Path) ? [receipt.Path] : []) is not null ||
            !PathsEqual(receipt.PhysicalRegistryPath, $@"\REGISTRY\USER\{sid}\{path}") ||
            receipt.Category is not (ResidueCategory.RegistryKey or ResidueCategory.RegistryValue))
            throw new UnauthorizedAccessException();
        rootPath = isolatedHive is null ? $@"\REGISTRY\USER\{sid}" : GetIsolatedHivePath() ?? throw Changed();
        view = isolatedHive is null && Environment.Is64BitOperatingSystem ? receipt.Is64BitView ? 0x0100 : 0x0200 : 0;
        return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
    }

    private static string OpenSelectiveAncestors(Func<string, int, SafeRegistryHandle> open, string path)
    {
        var segments = path.Split('\\');
        var current = segments[0];
        foreach (var segment in segments[1..])
        {
            using var key = open(current, KeyRead);
            if (!ValueAbsent(key, "SymbolicLinkValue")) throw Changed();
            if (current.Length + segment.Length + 1 == path.Length) return current;
            current += "\\" + segment;
        }
        throw Changed();
    }

    private static bool ValueAbsent(SafeRegistryHandle key, string name)
    {
        var size = 0;
        var status = RegQuerySelectiveValue(key, name, 0, out _, null, ref size);
        if (status == NotFound) return true;
        Check(status);
        return false;
    }

    private static SelectiveRegistryValue ReadSelectiveValue(SafeRegistryHandle key, string name)
    {
        var raw = WindowsResidueRegistry.ReadNativeValue(key, name, 8192);
        return new(name, NativeRegistryValue.GetTypeCode(raw.Kind), ((NativeRegistryValue)raw.Data).Bytes);
    }

    internal static byte[] ReadSecurity(SafeRegistryHandle key) => ReadSecurity(key, OwnerGroupDacl);

    internal static byte[] ReadReconstructibleSecurity(SafeRegistryHandle key)
    {
        // The label projection is readable with READ_CONTROL and can expose a system ACL even without audit access.
        // Reconstruction only writes owner, group and DACL, so preserve keys with any visible system ACL.
        const int labelSecurityInformation = 0x10;
        var descriptor = new RawSecurityDescriptor(ReadSecurity(key, labelSecurityInformation), 0);
        if ((descriptor.ControlFlags & (ControlFlags.SystemAclPresent | ControlFlags.SystemAclProtected)) != 0)
            throw new UnauthorizedAccessException();
        return ReadSecurity(key);
    }

    private static byte[] ReadSecurity(SafeRegistryHandle key, int information)
    {
        uint size = 0;
        if (RegGetKeySecurity(key, information, null, ref size) != 122 || size is 0 or > 65536)
            throw Changed();
        var bytes = new byte[size];
        Check(RegGetKeySecurity(key, information, bytes, ref size));
        if (size != bytes.Length) throw Changed();
        return bytes;
    }

    private static bool PathsEqual(string? first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static void Commit(SafeFileHandle transaction)
    {
        if (!WindowsStartupRunRegistry.CommitTransaction(transaction))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static void EnsureInstallerIdle()
    {
        if (WinGetNative.WindowsInstallerBusy()) throw Changed();
    }

    private static IOException Changed() => new(LocalizationService.Source("Message.TheItemSContentsOrIdentityChangedSince"));
    private static SelectiveRegistryConflictException Conflict() => new(LocalizationService.Source(RegistryConflict));

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegDeleteValueW(SafeRegistryHandle key, string name);

    [DllImport("advapi32.dll", EntryPoint = "RegQueryValueExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegQuerySelectiveValue(SafeRegistryHandle key, string name, nint reserved, out int type, byte[]? data, ref int size);

    [DllImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegGetKeySecurity(SafeRegistryHandle key, int securityInformation, [Out] byte[]? security, ref uint bytes);

    [DllImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegSetKeySecurity(SafeRegistryHandle key, int securityInformation, byte[] security);
}
