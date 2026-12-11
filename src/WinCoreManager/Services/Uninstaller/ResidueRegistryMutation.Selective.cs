using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed record SelectiveRegistryValue(string Name, int Type, byte[] Bytes);
internal sealed record SelectiveRegistryBackup(SelectiveRegistryValue[] Values, byte[]? Security);
internal sealed class SelectiveRegistryConflictException(string message) : IOException(message);

internal sealed partial class ResidueRegistryMutation
{
    private const int WriteSecurity = 0xC0000;
    private const int OwnerGroupDacl = 7;
    private const string RegistryConflict = "Uninstaller.Selective.Conflict";

    internal bool CanWriteSelective(RegistryInvestigationFinding finding) =>
        finding.NarrowReference && finding.ContentFingerprint is not null && finding.LastWrite > 0 &&
        finding.ValueName?.Any(char.IsControl) != true &&
        (finding.Scope.Machine
            ? CanWriteMachine(finding.Path, allowUninstallEntry: finding.Source == RegistryInvestigationSource.Arp && finding.OrphanArpVerified) &&
              MachinePhysicalPath(finding.Path, finding.PhysicalPath) is not null
            : finding.Scope.Sid is { } sid && CanWrite(ResidueRegistryHive.CurrentUser, finding.Path) &&
              PathsEqual(finding.PhysicalPath, $@"\REGISTRY\USER\{sid}\{finding.Path}"));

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
        Action<SelectiveRegistryBackup, bool> saveBackup, CancellationToken token)
    {
        if (!CanWriteSelective(finding))
            throw new UnauthorizedAccessException();

        using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
        using var transaction = WindowsStartupRunRegistry.Begin();
        var session = new TransactedSession(isolatedHive ?? root.Handle, rootPath, transaction, view);
        var direct = new DirectSession(session.Root, rootPath, view);
        string parentPath;
        try { parentPath = OpenSelectiveAncestors(session.Open, path); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ResourceManagerNotActive)
        {
            QuarantineRegistryLeaf(direct, path, receipt, finding, saveBackup, token);
            return null;
        }
        var leaf = receipt.Category == ResidueCategory.RegistryKey;
        var name = receipt.ValueName;
        var guardPath = leaf ? parentPath : path;
        RequireMachineRegistryChain(direct, path, finding.Scope.Machine);
        // A retained handle cannot resolve to a replacement key after the transaction commits.
        using var guard = direct.Open(guardPath, KeyRead);
        var guardBefore = WindowsResidueRegistry.QueryLeafInfo(guard, out _, out _);
        using (var key = session.Open(path, KeyRead | (leaf ? DeleteAccess : KeySetValue)))
        {
            var stamp = WindowsResidueRegistry.QueryLeafInfo(key, out var children, out var count);
            if (stamp != finding.LastWrite || (leaf && (children != 0 || count is 0 or > 64)))
                throw Changed();
            var names = leaf ? RegistryKey.FromHandle(key).GetValueNames() : [name!];
            if (leaf && names.Length != count) throw Changed();
            var observations = names.Select(ReadObservation).ToArray();
            var fingerprint = leaf
                ? ResidueOwnershipPolicy.Stamp(observations.OrderBy(value => value.Name, StringComparer.OrdinalIgnoreCase))
                : observations.Single().Fingerprint;
            if (finding.ContentFingerprint != fingerprint ||
                !leaf && finding.ValueType != observations.Single().TypeName)
                throw Changed();

            var backup = new SelectiveRegistryBackup(names.Select(value => ReadSelectiveValue(key, value)).ToArray(),
                leaf ? ReadSecurity(key) : null);
            if (backup.Values.Zip(observations).Any(pair =>
                pair.Second.Fingerprint != Convert.ToHexString(SHA256.HashData(pair.First.Bytes))))
                throw Changed();
            saveBackup(backup, false);
            token.ThrowIfCancellationRequested();
            EnsureInstallerIdle();
            RequireMachineRegistryChain(direct, path, finding.Scope.Machine);
            if (WindowsResidueRegistry.QueryLeafInfo(key, out children, out _) != stamp || leaf && children != 0 ||
                leaf && !ReadSecurity(key).SequenceEqual(backup.Security!))
                throw Changed();
            if (!leaf)
                Check(RegDeleteValueW(key, name!));

            RegistryInvestigationValue ReadObservation(string value)
            {
                var limited = false;
                return WindowsRegistryInvestigationReader.ReadValue(key, value, finding.OrphanArpVerified, ref limited,
                    readAllNative: finding.OrphanArpVerified) is { Fingerprint: not null } observation && !limited
                    ? observation : throw Changed();
            }
        }

        if (leaf)
        {
            using var parent = session.Open(parentPath, KeyRead);
            Check(RegDeleteKeyTransactedW(parent, path[(parentPath.Length + 1)..], view, 0, transaction, 0));
        }

        Commit(transaction);
        if (!WindowsStartupRunRegistry.MatchesPath(guard, rootPath, guardPath) ||
            !(leaf ? IsKeyAbsent(session.Root, path, view) : ValueAbsent(guard, name!)))
            throw Changed();
        Check(RegFlushKey(guard));
        var guardStamp = WindowsResidueRegistry.QueryLeafInfo(guard, out _, out _);
        if (guardStamp <= guardBefore) throw Changed();
        return guardStamp;
    }

    internal void RestoreSelective(SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup, Action beforeCommit)
    {
        using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
        if (receipt.RegistryRenamed)
        {
            RestoreRegistryLeaf(new DirectSession(isolatedHive ?? root.Handle, rootPath, view), path, receipt, backup, beforeCommit);
            return;
        }
        using var transaction = WindowsStartupRunRegistry.Begin();
        var session = new TransactedSession(isolatedHive ?? root.Handle, rootPath, transaction, view);
        var parentPath = OpenSelectiveAncestors(session.Open, path);
        var leaf = receipt.Category == ResidueCategory.RegistryKey;
        var name = receipt.ValueName;
        if (!leaf && (name is null || backup.Security is not null || backup.Values is not [var single] || single.Name != name))
            throw Changed();

        var isUninstallLeaf = leaf && ResiduePathRules.IsUninstallEntryPath(receipt.Path);
        using (var guard = session.Open(leaf ? parentPath : path, KeyRead | (leaf ? KeyCreateSubKey : KeySetValue)))
        {
            if (receipt.RegistryGuardStamp is null ||
                (!isUninstallLeaf && WindowsResidueRegistry.QueryLeafInfo(guard, out _, out _) != receipt.RegistryGuardStamp))
                throw Conflict();
            EnsureInstallerIdle();
            if (leaf)
            {
                if (backup.Security is not { Length: > 0 and <= 65536 } || backup.Values.Length is 0 or > 64)
                    throw Changed();
                Check(RegCreateKeyTransactedW(guard, path[(parentPath.Length + 1)..], 0, null, 0,
                    KeyRead | KeySetValue | WriteSecurity | view, 0, out var key, out var disposition, transaction, 0));
                using (key)
                {
                    if (disposition != 1 || !WindowsStartupRunRegistry.MatchesPath(key, rootPath, path))
                        throw Conflict();
                    WriteAndVerify(key);
                    Check(RegSetKeySecurity(key, OwnerGroupDacl, backup.Security));
                    if (!ReadSecurity(key).SequenceEqual(backup.Security))
                        throw Changed();
                }
            }
            else
            {
                if (!ValueAbsent(guard, name!)) throw Conflict();
                WriteAndVerify(guard);
            }
        }

        beforeCommit();
        Commit(transaction);
        var direct = new DirectSession(session.Root, rootPath, view);
        using var committed = direct.Open(path, KeyRead);
        foreach (var value in backup.Values)
            Verify(committed, value);
        Check(RegFlushKey(committed));

        void WriteAndVerify(SafeRegistryHandle key)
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
                Verify(key, value);
            }
        }

        static void Verify(SafeRegistryHandle key, SelectiveRegistryValue value)
        {
            var observed = ReadSelectiveValue(key, value.Name);
            if (value.Type != observed.Type || !value.Bytes.SequenceEqual(observed.Bytes)) throw Changed();
        }
    }

    private RegistryKey OpenSelectiveRoot(SelectiveResidueReceipt receipt, out string path, out string rootPath, out int view)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value;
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

    private static byte[] ReadSecurity(SafeRegistryHandle key)
    {
        uint size = 0;
        if (RegGetKeySecurity(key, OwnerGroupDacl, null, ref size) != 122 || size is 0 or > 65536)
            throw Changed();
        var bytes = new byte[size];
        Check(RegGetKeySecurity(key, OwnerGroupDacl, bytes, ref size));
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
