using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>How much of a key's own system ACL (audit, resource attributes, scoped policy) a backup holds.</summary>
internal enum SelectiveRegistrySacl
{
    /// <summary>Not read: it needs SeSecurityPrivilege enabled, and WinCore never enables a privilege by itself.</summary>
    NotReadable,
    /// <summary>Read because the privilege was already enabled; reproduced and compared byte by byte.</summary>
    Captured,
}

/// <summary>
/// Key-level metadata a copy must reproduce (E15A-B02). Backups written before RC.27 Etapa 15A have none, and a
/// key restored from them is created without class, as non-volatile, like before.
/// </summary>
internal sealed record SelectiveRegistryKeyMetadata(string? Class, bool Volatile, SelectiveRegistrySacl Sacl, byte[]? SystemAcl = null)
{
    /// <summary>Every metadata item of the key is in the backup, so a copy can be proven whole.</summary>
    internal bool Complete => Sacl == SelectiveRegistrySacl.Captured;
}

/// <summary>What currently holds one name of a no-KTM move, compared with the verified backup.</summary>
internal enum SelectiveLeafEvidence
{
    Absent,
    /// <summary>The backed-up values, types, bytes and descriptor.</summary>
    Same,
    /// <summary>A leaf whose values are a subset of the backup. This says nothing about who created it.</summary>
    Contained,
    /// <summary>Anything else, including data the backup does not hold.</summary>
    Other,
}

internal sealed partial class ResidueRegistryMutation
{
    private const int ReadControl = 0x20000;
    private const int AccessSystemSecurity = 0x01000000;
    private const int SystemAclInformation = 0x8;
    private const int VolatileOption = 0x1;
    internal static SelectiveRegistryKeyMetadata CaptureKeyMetadata(SafeRegistryHandle key) =>
        CaptureKeyMetadata(key, readSystemAclFromHandle: false);

    private static SelectiveRegistryKeyMetadata CaptureKeyMetadata(SafeRegistryHandle key, bool readSystemAclFromHandle)
    {
        var length = 1024;
        var text = new StringBuilder(length);
        // A longer class is refused instead of truncated.
        Check(RegQueryInfoKeyW(key, text, ref length, 0, 0, 0, 0, 0, 0, 0, 0, 0));
        var flags = new byte[12];
        CheckStatus(NtQueryKey(key, 5, flags, flags.Length, out _));
        var volatileKey = (BitConverter.ToInt32(flags, 4) & 1) != 0;
        var sacl = readSystemAclFromHandle ? ReadSecurity(key, SystemAclInformation) : ReadSystemAcl(key);
        return new(length == 0 ? null : text.ToString(), volatileKey,
            sacl is null ? SelectiveRegistrySacl.NotReadable : SelectiveRegistrySacl.Captured, sacl);
    }

    private static void VerifyKeyMetadata(SafeRegistryHandle key, SelectiveRegistryKeyMetadata? expected, bool stagedCreation = false)
    {
        var metadata = expected ?? new(null, false, SelectiveRegistrySacl.NotReadable);
        var knownAcl = metadata.Sacl == SelectiveRegistrySacl.Captured;
        var current = CaptureKeyMetadata(key, readSystemAclFromHandle: stagedCreation && knownAcl);
        // TxR uses a volatile staging key for both creation options. Verify the real flag after commit.
        if (!string.Equals(current.Class, metadata.Class, StringComparison.Ordinal) ||
            !stagedCreation && current.Volatile != metadata.Volatile ||
            knownAcl && (current.SystemAcl is null || !current.SystemAcl.AsSpan().SequenceEqual(metadata.SystemAcl)))
            throw Changed();
    }

    private static int SystemAclAccess(SelectiveRegistryKeyMetadata? metadata) =>
        metadata?.Sacl == SelectiveRegistrySacl.Captured ? AccessSystemSecurity : 0;

    private static void ApplySystemAcl(SafeRegistryHandle key, SelectiveRegistryKeyMetadata? metadata)
    {
        if (metadata?.Sacl != SelectiveRegistrySacl.Captured) return;
        if (metadata.SystemAcl is not { Length: > 0 and <= 65536 } acl) throw Changed();
        Check(RegSetKeySecurity(key, SystemAclInformation, acl));
    }

    // Null when the system ACL cannot be read without enabling SeSecurityPrivilege.
    private static byte[]? ReadSystemAcl(SafeRegistryHandle key)
    {
        if (RegOpenKeyExW(key, "", 0, ReadControl | AccessSystemSecurity, out var handle) != 0)
        {
            handle.Dispose();
            return null;
        }
        using (handle) return ReadSecurity(handle, SystemAclInformation);
    }

    private static string? CreationClass(SelectiveRegistryBackup backup) => backup.Key?.Class;
    private static int CreationOptions(SelectiveRegistryBackup backup) => backup.Key?.Volatile == true ? VolatileOption : 0;

    private static SelectiveLeafEvidence Evidence(SafeRegistryHandle key, SelectiveRegistryBackup backup)
    {
        SelectiveRegistryBackup current;
        try { current = CaptureLeaf(key, out _); }
        catch (IOException) { return SelectiveLeafEvidence.Other; }
        if (SameLeaf(current, backup))
        {
            if (backup.Key is not null) VerifyKeyMetadata(key, backup.Key);
            return SelectiveLeafEvidence.Same;
        }
        return current.Values.All(value => backup.Values.Any(expected => expected.Name == value.Name &&
            expected.Type == value.Type && expected.Bytes.AsSpan().SequenceEqual(value.Bytes)))
            ? SelectiveLeafEvidence.Contained : SelectiveLeafEvidence.Other;
    }

    private static SelectiveLeafEvidence InspectLeaf(DirectSession session, string path, SelectiveRegistryBackup backup)
    {
        if (IsKeyAbsent(session.Root, path, session.View)) return SelectiveLeafEvidence.Absent;
        using var key = session.Open(path, KeyRead);
        return Evidence(key, backup);
    }

    /// <summary>Both names of a rename-route receipt. Never writes. Null when the Registry cannot be read.</summary>
    internal (SelectiveLeafEvidence Parked, SelectiveLeafEvidence Original)? ObserveLeaves(SelectiveResidueReceipt receipt,
        SelectiveRegistryBackup backup)
    {
        try
        {
            using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
            var session = new DirectSession(isolatedHive ?? root.Handle, rootPath, view);
            var parent = OpenSelectiveAncestors(session.Open, path);
            return (InspectLeaf(session, QuarantinePath(parent, receipt.Id), backup), InspectLeaf(session, path, backup));
        }
        catch (Exception ex) when (IsExpected(ex) || ex is UnauthorizedAccessException)
        {
            return null;
        }
    }

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQueryKey(SafeRegistryHandle key, int informationClass, [Out] byte[] information, int size, out int used);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegQueryInfoKeyW(SafeRegistryHandle key, StringBuilder keyClass, ref int classLength, nint reserved,
        nint subKeys, nint maxSubKeyLength, nint maxClassLength, nint values, nint maxValueNameLength, nint maxValueLength,
        nint securityDescriptorLength, nint lastWriteTime);
}
