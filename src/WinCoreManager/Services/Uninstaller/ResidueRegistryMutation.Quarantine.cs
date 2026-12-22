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

internal sealed partial class ResidueRegistryMutation
{
    private const string QuarantineKeyPrefix = "WinCoreQuarantine-";
    private const uint RegistryWriteMask = 0xD0026;
    // Fault injection (E11-B02): reports KTM unavailable (6801) at a named phase, independently of the host.
    internal Func<string, bool>? KtmUnavailableForTest { get; set; }

    private void FaultKtm(string phase)
    {
        if (KtmUnavailableForTest?.Invoke(phase) == true) throw new Win32Exception(ResourceManagerNotActive);
    }

    // KTM is required to delete an open Registry key safely. Keep the verified payload without creating or
    // deleting a Registry key when KTM is unavailable. A caller may already have saved it before losing KTM.
    private void BackupRegistryLeafWithoutKtm(DirectSession session, string path, SelectiveResidueReceipt receipt,
        RegistryInvestigationFinding finding, Action<SelectiveRegistryBackup>? saveBackup, CancellationToken token)
    {
        if (receipt.Category == ResidueCategory.RegistryValue)
            throw new SelectiveRegistryKtmUnavailableException("Uninstaller.Selective.RegistryValueNeedsKtm");
        if (finding.Source != RegistryInvestigationSource.Software)
            throw new SelectiveRegistryKtmUnavailableException("Uninstaller.Selective.RegistryLeafNeedsKtm");

        if (saveBackup is not null)
        {
            OpenSelectiveAncestors(session.Open, path);
            RequireMachineRegistryChain(session, path, finding.Scope.Machine);
            using var key = session.Open(path, KeyRead);
            var backup = CaptureLeaf(key, out var stamp) with { Key = CaptureKeyMetadata(key) };
            if (stamp != finding.LastWrite || finding.ContentFingerprint != LeafFingerprint(backup, finding.DedicatedConfiguration))
                throw Changed();
            token.ThrowIfCancellationRequested();
            VerifyLeaf(session, key, path, backup, stamp);
            VerifyKeyMetadata(key, backup.Key);
            saveBackup(backup);
        }
        throw new SelectiveRegistryKtmUnavailableException("Uninstaller.Selective.RegistryBackupOnly");
    }

    private bool VerifyLegacyRecoverySource(DirectSession session, string parent, string path,
        SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup)
    {
        if (!IsKeyAbsent(session.Root, path, session.View)) throw Conflict();
        var parked = QuarantinePath(parent, receipt.Id);
        var evidence = InspectLeaf(session, parked, backup);
        if (evidence == SelectiveLeafEvidence.Absent && receipt is { RegistryGuardStamp: not null, RegistryMove: SelectiveRegistryMove.None })
            return false;
        RequireMachineRegistryChain(session, parked, IsMachineReceipt(receipt));
        if (evidence != SelectiveLeafEvidence.Same &&
            !(evidence == SelectiveLeafEvidence.Contained && receipt is { RegistryGuardStamp: not null, RegistryMove: SelectiveRegistryMove.None }))
            throw Changed();
        return true;
    }

    // Owner and group are written only when they differ: a standard token may hold an owner it cannot assign again.
    private static void ApplySecurity(SafeRegistryHandle key, byte[] security)
    {
        var expected = new RawSecurityDescriptor(security, 0);
        var current = new RawSecurityDescriptor(ReadSecurity(key), 0);
        var information = 4 | (expected.Owner == current.Owner ? 0 : 1) | (expected.Group == current.Group ? 0 : 2);
        Check(RegSetKeySecurity(key, information, security));
    }

    private static void CheckStatus(int status)
    {
        if (status != 0) throw new Win32Exception(RtlNtStatusToDosError(status));
    }

    /// <summary>Current state of the original key or value of a transacted receipt. Throws when it cannot be read.</summary>
    internal bool? InspectTarget(SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup)
    {
        using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
        var session = new DirectSession(isolatedHive ?? root.Handle, rootPath, view);
        if (receipt.RegistryStructure != RegistryResidueStructure.Leaf)
            return IsKeyAbsent(session.Root, path, session.View) ? null :
                SameTree(ReadNativeTree(session.Open, path, CancellationToken.None).Backup, backup);
        if (receipt.Category == ResidueCategory.RegistryKey) return AsSame(InspectLeaf(session, path, backup));
        if (backup.Values is not [var expected] || IsKeyAbsent(session.Root, path, session.View)) return null;
        using var key = session.Open(path, KeyRead);
        if (ValueAbsent(key, expected.Name)) return null;
        var current = ReadSelectiveValue(key, expected.Name);
        return current.Type == expected.Type && current.Bytes.SequenceEqual(expected.Bytes);
    }

    // null: absent; true: identical to the backup; false: present with other content or shape.
    private static bool? AsSame(SelectiveLeafEvidence evidence) =>
        evidence == SelectiveLeafEvidence.Absent ? null : evidence == SelectiveLeafEvidence.Same;

    // Same parser as the mutation: a prefix test would miss the HKLM alias it also accepts.
    internal static bool IsMachineReceipt(SelectiveResidueReceipt receipt) =>
        ResiduePathRules.TryParseRegistryPath(receipt.Path, out var hive, out _) && hive == ResidueRegistryHive.LocalMachine;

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
        if (!WindowsStartupRunRegistry.MatchesPath(key, session.RootPath, path)) throw Changed();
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

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RtlNtStatusToDosError(int status);
}
