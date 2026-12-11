using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed class SelectiveRegistryInconclusiveException(Exception cause)
    : IOException(LocalizationService.Source("Uninstaller.Selective.RegistryInconclusive"), cause);

internal sealed partial class ResidueRegistryMutation
{
    private const string QuarantineKeyPrefix = "WinCoreQuarantine-";
    private const uint RegistryWriteMask = 0xD0026;
    internal Action? AfterRegistryRenameForTest { get; set; }

    private void QuarantineRegistryLeaf(DirectSession session, string path, SelectiveResidueReceipt receipt,
        RegistryInvestigationFinding finding, Action<SelectiveRegistryBackup, bool> saveBackup, CancellationToken token)
    {
        if (receipt.Category == ResidueCategory.RegistryValue)
            throw new IOException(LocalizationService.Source("Uninstaller.Selective.RegistryValueNeedsKtm"));
        if (finding.Source != RegistryInvestigationSource.Software)
            throw new IOException(LocalizationService.Source("Uninstaller.Selective.RegistryLeafNeedsKtm"));

        var parent = OpenSelectiveAncestors(session.Open, path);
        var parked = QuarantinePath(parent, receipt.Id);
        if (!IsKeyAbsent(session.Root, parked, session.View)) throw Conflict();
        using var key = session.Open(path, KeyRead | KeyCreateSubKey | KeySetValue | DeleteAccess);
        var backup = CaptureLeaf(key, out var stamp);
        RequireMachineRegistryChain(session, path, finding.Scope.Machine);
        if (stamp != finding.LastWrite || finding.ContentFingerprint != LeafFingerprint(backup))
            throw Changed();

        saveBackup(backup, true);
        token.ThrowIfCancellationRequested();
        EnsureInstallerIdle();
        RequireMachineRegistryChain(session, path, finding.Scope.Machine);
        VerifyLeaf(session, key, path, backup, stamp);
        MoveRegistryLeaf(session, key, path, parked, backup);
    }

    private void RestoreRegistryLeaf(DirectSession session, string path, SelectiveResidueReceipt receipt,
        SelectiveRegistryBackup backup, Action beforeMutation)
    {
        if (receipt.Category != ResidueCategory.RegistryKey)
            throw Changed();
        var parent = OpenSelectiveAncestors(session.Open, path);
        var parked = QuarantinePath(parent, receipt.Id);
        if (!IsKeyAbsent(session.Root, path, session.View)) throw Conflict();
        using var key = session.Open(parked, KeyRead | KeyCreateSubKey | KeySetValue | DeleteAccess);
        RequireMachineRegistryChain(session, parked,
            receipt.Path.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase));
        VerifyLeaf(session, key, parked, backup);
        beforeMutation();
        EnsureInstallerIdle();
        VerifyLeaf(session, key, parked, backup);
        MoveRegistryLeaf(session, key, parked, path, backup);
    }

    private void MoveRegistryLeaf(DirectSession session, SafeRegistryHandle key, string source, string destination,
        SelectiveRegistryBackup backup)
    {
        if (!IsKeyAbsent(session.Root, destination, session.View)) throw Conflict();
        // Bind the rename to the open key. The destination must not exist, including if a writer creates it here.
        Check(RegRenameKey(key, null, destination[(destination.LastIndexOf('\\') + 1)..]));
        try
        {
            AfterRegistryRenameForTest?.Invoke();
            Check(RegFlushKey(key));
            VerifyLeaf(session, key, destination, backup);
            if (!IsKeyAbsent(session.Root, source, session.View)) throw Changed();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            // A writer may still hold a handle. Keep both names and all bytes instead of attempting a rollback.
            throw new SelectiveRegistryInconclusiveException(ex);
        }
    }

    private static SelectiveRegistryBackup CaptureLeaf(SafeRegistryHandle key, out long stamp)
    {
        stamp = WindowsResidueRegistry.QueryLeafInfo(key, out var children, out var count);
        if (children != 0 || count is 0 or > 64 || !ValueAbsent(key, "SymbolicLinkValue")) throw Changed();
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

    private static void VerifyLeaf(DirectSession session, SafeRegistryHandle key, string path, SelectiveRegistryBackup backup,
        long? stamp = null)
    {
        if (!WindowsStartupRunRegistry.MatchesPath(key, session.RootPath, path)) throw Changed();
        var current = CaptureLeaf(key, out var observedStamp);
        if (stamp is not null && observedStamp != stamp ||
            backup.Security is null || !current.Security!.SequenceEqual(backup.Security) ||
            current.Values.Length != backup.Values.Length ||
            current.Values.Zip(backup.Values).Any(pair => pair.First.Name != pair.Second.Name ||
                pair.First.Type != pair.Second.Type || !pair.First.Bytes.SequenceEqual(pair.Second.Bytes)))
            throw Changed();
    }

    private static string LeafFingerprint(SelectiveRegistryBackup backup) =>
        ResidueOwnershipPolicy.Stamp(backup.Values.Select(value =>
        {
            if (value.Type is not (1 or 2) || value.Bytes.Length % 2 != 0) throw Changed();
            var text = Encoding.Unicode.GetString(value.Bytes).TrimEnd('\0');
            if (text.Contains('\0')) throw Changed();
            return new RegistryInvestigationValue(value.Name, value.Type, [text],
                Fingerprint: Convert.ToHexString(SHA256.HashData(value.Bytes)));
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
