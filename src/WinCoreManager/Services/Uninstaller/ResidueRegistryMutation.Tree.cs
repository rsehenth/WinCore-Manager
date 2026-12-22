using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed partial class ResidueRegistryMutation
{
    private const string RegistryTreeNeedsKtm = "Uninstaller.Selective.RegistryTreeNeedsKtm";

    internal static bool RegistryKeyIsPlain(SafeRegistryHandle key) => ValueAbsent(key, "SymbolicLinkValue");

    private void StageRegistryTreeRemoval(TransactedSession session, DirectSession direct, string path,
        RegistryResidueTreeMember[] reviewed, RegistryInvestigationFinding finding,
        Action<SelectiveRegistryBackup> saveBackup, CancellationToken token)
    {
        var (backup, members) = ReadNativeTree(direct.Open, path, token);
        if (reviewed.Length < 2 || !members.SequenceEqual(reviewed) ||
            finding.ContentFingerprint != ResidueOwnershipPolicy.Stamp(reviewed)) throw Changed();
        CheckMachineTree();
        saveBackup(backup);

        token.ThrowIfCancellationRequested();
        EnsureInstallerIdle();
        CheckMachineTree();
        // The direct read also refuses a changed source while the transaction's view still contains its original state.
        if (!ReadNativeTree(direct.Open, path, token).Members.SequenceEqual(reviewed) ||
            !ReadNativeTree(session.Open, path, token).Members.SequenceEqual(reviewed)) throw Changed();
        if (finding.ExclusiveProtocol && (RegistryProtocolReferences.Scheme(finding.Path) is not { } scheme ||
            !RegistryProtocolReferences.IsExclusive(ProtocolReaderForTest ?? new WindowsRegistryInvestigationReader(),
                finding.Scope, scheme, token))) throw Changed();
        FaultKtm("mutate");
        foreach (var member in members.Reverse())
        {
            token.ThrowIfCancellationRequested();
            DeleteTransactedKey(session, RegistryResidueTree.Address(path, member.RelativePath));
            AfterRegistryTreeNodeForTest?.Invoke();
        }
        // The ordinary view still exposes the committed tree. Revalidate after every affected key has
        // a staged deletion, so writes before staging cannot escape the comparisons.
        var committed = ReadNativeTree(direct.Open, path, token);
        if (!committed.Members.SequenceEqual(reviewed) || !SameTree(committed.Backup, backup)) throw Changed();
        token.ThrowIfCancellationRequested();

        void CheckMachineTree()
        {
            if (!finding.Scope.Machine) return;
            foreach (var member in members)
            {
                token.ThrowIfCancellationRequested();
                RequireMachineRegistryChain(direct, RegistryResidueTree.Address(path, member.RelativePath), true);
            }
        }
    }

    internal IRegistryInvestigationReader? ProtocolReaderForTest { get; set; }

    private bool CanWriteProtocol(RegistryInvestigationFinding finding) =>
        isolatedHive is null && finding is { Source: RegistryInvestigationSource.Classes, ValueName: null,
            TreeProof.Length: 4 or 5, IsProtected: false, Scope.View: RegistryInvestigationView.Shared } &&
        RegistryProtocolReferences.Scheme(finding.Path) is { } scheme &&
        (!finding.Scope.Machine || Environment.IsPrivilegedProcess) &&
        (finding.Scope.Machine || finding.Scope.Sid == WindowsSessionCapabilities.CurrentUserSid()) &&
        PathsEqual(finding.PhysicalPath, RegistryProtocolReferences.Physical(finding.Scope, scheme));

    private RegistryKey OpenProtocolRoot(SelectiveResidueReceipt receipt, string? sid,
        out string path, out string rootPath, out int view)
    {
        if (isolatedHive is not null || sid is null || sid != receipt.OwnerSid || receipt.RegistryRenamed ||
            receipt.Category != ResidueCategory.RegistryKey || receipt.ValueName is not null ||
            !ResiduePathRules.TryParseRegistryPath(receipt.Path, out var hive, out var logical) ||
            RegistryProtocolReferences.Scheme(logical) is not { } scheme)
            throw new UnauthorizedAccessException();
        var machine = hive == ResidueRegistryHive.LocalMachine;
        if (machine && !Environment.IsPrivilegedProcess ||
            !PathsEqual(receipt.PhysicalRegistryPath, RegistryProtocolReferences.Physical(
                new(machine, sid, RegistryInvestigationView.Shared), scheme))) throw new UnauthorizedAccessException();
        view = Environment.Is64BitOperatingSystem ? 0x0100 : 0;
        path = machine ? logical : $@"{sid}_Classes\{scheme}";
        rootPath = machine ? @"\REGISTRY\MACHINE" : @"\REGISTRY\USER";
        return RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.Users, RegistryView.Default);
    }

    internal Action? AfterRegistryTreeNodeForTest { get; set; }

    private static void DeleteTransactedKey(TransactedSession session, string path)
    {
        var index = path.LastIndexOf('\\');
        using var parent = session.Open(path[..index], KeyRead);
        Check(RegDeleteKeyTransactedW(parent, path[(index + 1)..], session.View, 0, session.Transaction, 0));
    }

    private void StageRegistryTreeRestore(TransactedSession session, DirectSession direct, string path,
        SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup)
    {
        if (backup.Branches is not { Length: > 0 and < RegistryResidueTree.MaxNodes } branches ||
            backup.Security is null || !IsKeyAbsent(direct.Root, path, direct.View)) throw Conflict();
        if (receipt.RegistryStructure == RegistryResidueStructure.Protocol)
        {
            if (!ResiduePathRules.TryParseRegistryPath(receipt.Path, out var hive, out var logical) ||
                RegistryProtocolReferences.Scheme(logical) is not { } scheme ||
                !RegistryProtocolReferences.IsExclusive(ProtocolReaderForTest ?? new WindowsRegistryInvestigationReader(),
                    new(hive == ResidueRegistryHive.LocalMachine, receipt.OwnerSid, RegistryInvestigationView.Shared), scheme,
                    CancellationToken.None, mustExist: false)) throw Conflict();
        }
        var parentPath = RegistryResidueTree.Owner(path);
        RequireMachineRegistryChain(direct, parentPath, IsMachineReceipt(receipt));

        var nodes = new[] { new SelectiveRegistryBranch("", backup.Values, backup.Security, backup.Key) }.Concat(branches).ToArray();
        var allowed = new HashSet<string>(RegistryResidueTree.Names);
        var bytes = 0;
        foreach (var node in nodes)
        {
            if (node.RelativePath.Length != 0 &&
                (node.RelativePath.Split('\\').Length > RegistryResidueTree.MaxDepth ||
                 !node.RelativePath.Split('\\').All(RegistryResidueTree.SafeSegment) ||
                 !allowed.Contains(RegistryResidueTree.Owner(node.RelativePath))) ||
                !allowed.Add(node.RelativePath)) throw Changed();
            ValidateBackup(new(node.Values, node.Security), leaf: true);
            bytes += node.Security.Length + node.Values.Sum(value => value.Bytes.Length);
            if (bytes > RegistryResidueTree.MaxBytes) throw Changed();
        }

        foreach (var node in nodes)
        {
            var address = RegistryResidueTree.Address(path, node.RelativePath);
            using var parent = session.Open(RegistryResidueTree.Owner(address), KeyRead | KeyCreateSubKey);
            var created = new SelectiveRegistryBackup(node.Values, node.Security, Key: node.Key);
            Check(RegCreateKeyTransactedW(parent, RegistryResidueTree.Name(address), 0, CreationClass(created),
                CreationOptions(created), KeyRead | KeySetValue | KeyCreateSubKey | WriteSecurity | SystemAclAccess(node.Key) | session.View, 0,
                out var key, out var disposition, session.Transaction, 0));
            using (key)
            {
                if (disposition != 1 || !WindowsStartupRunRegistry.MatchesPath(key, session.RootPath, address))
                    throw Conflict();
                WriteBackupValues(key, new(node.Values, node.Security));
                // Apply the parent descriptor before creating descendants so Windows derives their inherited entries.
                ApplySecurity(key, node.Security);
                if (!ReadReconstructibleSecurity(key).SequenceEqual(node.Security)) throw Changed();
                ApplySystemAcl(key, node.Key);
                VerifyKeyMetadata(key, node.Key, stagedCreation: true);
            }
        }

        if (!SameTree(ReadNativeTree(session.Open, path, CancellationToken.None).Backup, backup, stagedCreation: true)) throw Changed();
    }

    private static (SelectiveRegistryBackup Backup, RegistryResidueTreeMember[] Members) ReadNativeTree(
        Func<string, int, SafeRegistryHandle> open, string path, CancellationToken token)
    {
        var branches = new List<SelectiveRegistryBranch>();
        var members = new List<RegistryResidueTreeMember>();
        var bytes = 0;
        Read("", 0);
        return (new(branches[0].Values, branches[0].Security, branches.Skip(1).ToArray(), branches[0].Key), members.ToArray());

        void Read(string relative, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (depth > RegistryResidueTree.MaxDepth || branches.Count >= RegistryResidueTree.MaxNodes) throw Changed();
            using var handle = open(RegistryResidueTree.Address(path, relative), KeyRead);
            var stamp = WindowsResidueRegistry.QueryLeafInfo(handle, out var childCount, out var valueCount);
            if (childCount > RegistryResidueTree.MaxChildren || valueCount > RegistryResidueTree.MaxValues ||
                !RegistryKeyIsPlain(handle)) throw Changed();
            using var key = RegistryKey.FromHandle(new SafeRegistryHandle(handle.DangerousGetHandle(), ownsHandle: false));
            var names = key.GetValueNames();
            var children = key.GetSubKeyNames();
            if (names.Length != valueCount || children.Length != childCount ||
                names.Any(name => name.Length > 256 || name.Any(char.IsControl)) ||
                children.Any(name => !RegistryResidueTree.SafeSegment(name))) throw Changed();

            var values = names.Order(RegistryResidueTree.Names).Select(name => ReadSelectiveValue(handle, name)).ToArray();
            var security = ReadReconstructibleSecurity(handle);
            bytes += security.Length + values.Sum(value => value.Bytes.Length);
            if (bytes > RegistryResidueTree.MaxBytes) throw Changed();

            members.Add(new(relative, stamp, LeafFingerprint(new(values, security), dedicatedConfiguration: true),
                Convert.ToHexString(SHA256.HashData(security))));
            branches.Add(new(relative, values, security, CaptureKeyMetadata(handle)));
            foreach (var child in children.Order(RegistryResidueTree.Names))
                Read(relative.Length == 0 ? child : relative + "\\" + child, depth + 1);
            if (WindowsResidueRegistry.QueryLeafInfo(handle, out childCount, out valueCount) != stamp ||
                childCount != children.Length || valueCount != values.Length ||
                !ReadReconstructibleSecurity(handle).SequenceEqual(security)) throw Changed();
        }
    }

    private static bool SameTree(SelectiveRegistryBackup observed, SelectiveRegistryBackup expected, bool stagedCreation = false) =>
        expected.Branches is { } branches && observed.Branches is { } current && SameLeaf(observed, expected) &&
        SameKeyShape(observed.Key, expected.Key, stagedCreation) &&
        current.Length == branches.Length && current.Zip(branches).All(pair =>
            RegistryResidueTree.Names.Equals(pair.First.RelativePath, pair.Second.RelativePath) &&
            SameLeaf(new(pair.First.Values, pair.First.Security), new(pair.Second.Values, pair.Second.Security)) &&
            SameKeyShape(pair.First.Key, pair.Second.Key, stagedCreation));

    // Backups written before E15A-B02 carry no metadata; their keys were created without class and as non-volatile.
    private static bool SameKeyShape(SelectiveRegistryKeyMetadata? observed, SelectiveRegistryKeyMetadata? expected, bool stagedCreation) =>
        expected is null || observed is not null &&
        string.Equals(observed.Class, expected.Class, StringComparison.Ordinal) &&
        (stagedCreation || observed.Volatile == expected.Volatile &&
            (expected.Sacl != SelectiveRegistrySacl.Captured || observed.SystemAcl is not null &&
                observed.SystemAcl.AsSpan().SequenceEqual(expected.SystemAcl)));
}
