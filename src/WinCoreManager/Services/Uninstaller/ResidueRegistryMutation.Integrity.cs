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
    /// <summary>A leaf whose every value equals the backup value of the same name: deleting it loses nothing the backup lacks.</summary>
    Contained,
    /// <summary>Anything else, including data the backup does not hold.</summary>
    Other,
}

internal sealed partial class ResidueRegistryMutation
{
    private const int ReadControl = 0x20000;
    private const int KeyNotify = 0x0010;
    private const int AccessSystemSecurity = 0x01000000;
    private const int SystemAclInformation = 0x8;
    private const int VolatileOption = 0x1;
    private const int StatusPending = 0x103;
    // The first event after arming was the deletion of the watched key (or closing the watch handle).
    private const int StatusNotifyCleanup = 0x10B;
    // NAME | ATTRIBUTES | LAST_SET | SECURITY: any change to the key itself.
    private const int NotifyAnyChange = 0x1 | 0x2 | 0x4 | 0x8;
    private static readonly TimeSpan NotifyCompletion = TimeSpan.FromSeconds(5);

    // Fault injection (E15A-B01/B03): runs at a named phase ("destination-free", "verified", "checked") with its key path.
    internal Action<string, string?>? RegistryPhaseForTest { get; set; }

    internal static SelectiveRegistryKeyMetadata CaptureKeyMetadata(SafeRegistryHandle key)
    {
        var length = 1024;
        var text = new StringBuilder(length);
        // A longer class is refused instead of truncated. shortcut: 1023 chars covers every class seen, raise it if one is refused.
        Check(RegQueryInfoKeyW(key, text, ref length, 0, 0, 0, 0, 0, 0, 0, 0, 0));
        var flags = new byte[12];
        CheckStatus(NtQueryKey(key, 5, flags, flags.Length, out _));
        var volatileKey = (BitConverter.ToInt32(flags, 4) & 1) != 0;
        var sacl = ReadSystemAcl(key);
        return new(length == 0 ? null : text.ToString(), volatileKey,
            sacl is null ? SelectiveRegistrySacl.NotReadable : SelectiveRegistrySacl.Captured, sacl);
    }

    /// <summary>The copy was created with the class and volatility of the backup and holds its system ACL when known.</summary>
    private static void VerifyKeyMetadata(SafeRegistryHandle key, SelectiveRegistryKeyMetadata? expected)
    {
        var current = CaptureKeyMetadata(key);
        var metadata = expected ?? new(null, false, SelectiveRegistrySacl.NotReadable);
        if (!string.Equals(current.Class, metadata.Class, StringComparison.Ordinal) || current.Volatile != metadata.Volatile ||
            metadata.Sacl == SelectiveRegistrySacl.Captured &&
                (current.SystemAcl is null || !current.SystemAcl.AsSpan().SequenceEqual(metadata.SystemAcl)))
            throw Changed();
    }

    /// <summary>A known system ACL is written back; if it cannot be, the copy is refused rather than reported whole.</summary>
    private static void ApplySystemAcl(SafeRegistryHandle key, SelectiveRegistryKeyMetadata? metadata)
    {
        if (metadata is not { Sacl: SelectiveRegistrySacl.Captured, SystemAcl: { } acl }) return;
        if (RegOpenKeyExW(key, "", 0, ReadControl | AccessSystemSecurity, out var handle) != 0)
        {
            handle.Dispose();
            throw new UnauthorizedAccessException();
        }
        using (handle) Check(RegSetKeySecurity(handle, SystemAclInformation, acl));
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

    /// <summary>
    /// Deletes the key behind a verified handle while watching it (E15A-B01). Without KTM nothing can lock a key, so
    /// the guarantee is about knowledge, not prevention: a notification is armed on a separate handle before the last
    /// verification, so every change after that read is seen. A change seen before the delete keeps the key and fails
    /// the call. A change that lands between the final check and the delete completes the notification with a status
    /// other than "cleanup", because the notification reports only its first event; the method then returns true and
    /// the caller reports the loss. Writers holding a handle receive ERROR_KEY_DELETED once the key is gone.
    /// </summary>
    /// <returns>True when a change reached the key after its last verification and before the deletion.</returns>
    private bool DeleteWatched(SafeRegistryHandle key, Action verify)
    {
        using var watch = new KeyChangeWatch(key);
        verify();
        RegistryPhaseForTest?.Invoke("verified", WindowsStartupRunRegistry.KeyPath(key));
        if (watch.Fired) throw Changed();
        RegistryPhaseForTest?.Invoke("checked", WindowsStartupRunRegistry.KeyPath(key));
        CheckStatus(NtDeleteKey(key));
        return !watch.EndedByDeletion();
    }

    /// <summary>
    /// Removes a key this route created, but only while it holds nothing the backup lacks: no subkey and no value
    /// other than an exact backup value. A key that a third party wrote into is kept.
    /// </summary>
    private void RemoveOwnCopy(SafeRegistryHandle copy, SelectiveRegistryBackup backup)
    {
        if (DeleteWatched(copy, () => { if (Evidence(copy, backup) is not (SelectiveLeafEvidence.Same or SelectiveLeafEvidence.Contained)) throw Changed(); }))
            throw new SelectiveRegistryInconclusiveException(new IOException(LocalizationService.Source("Uninstaller.Selective.RegistryConcurrentWrite")));
    }

    private static SelectiveLeafEvidence Evidence(SafeRegistryHandle key, SelectiveRegistryBackup backup)
    {
        SelectiveRegistryBackup current;
        try { current = CaptureLeaf(key, out _); }
        catch (IOException) { return SelectiveLeafEvidence.Other; }
        if (SameLeaf(current, backup)) return SelectiveLeafEvidence.Same;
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

    /// <summary>
    /// Removes the copy an interrupted no-KTM move left under one name (E15A-M01), only while the other name is in the
    /// state the caller relies on (<paramref name="other"/>) and the copy holds nothing beyond the backup.
    /// </summary>
    internal void RemoveInterruptedCopy(SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup, bool parkedSide,
        Func<SelectiveLeafEvidence, bool> other)
    {
        using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
        var session = new DirectSession(isolatedHive ?? root.Handle, rootPath, view);
        var parked = QuarantinePath(OpenSelectiveAncestors(session.Open, path), receipt.Id);
        var (target, keep) = parkedSide ? (parked, path) : (path, parked);
        RequireMachineRegistryChain(session, target, IsMachineReceipt(receipt));
        if (!other(InspectLeaf(session, keep, backup))) throw Changed();
        using var copy = session.Open(target, KeyRead | DeleteAccess);
        RemoveOwnCopy(copy, backup);
        TryFlushParent(session.Root, target, session.View);
    }

    /// <summary>
    /// Finishes the key an interrupted no-KTM recovery was rebuilding under the receipt's quarantine name (E15A-M01),
    /// while it holds nothing beyond the backup and the original name is free. Deleting it and starting over would
    /// change the parent's stamp and lose the guard the recovery relies on; completing it keeps the guard intact.
    /// </summary>
    internal void CompleteInterruptedCopy(SelectiveResidueReceipt receipt, SelectiveRegistryBackup backup)
    {
        using var root = OpenSelectiveRoot(receipt, out var path, out var rootPath, out var view);
        var session = new DirectSession(isolatedHive ?? root.Handle, rootPath, view);
        var parked = QuarantinePath(OpenSelectiveAncestors(session.Open, path), receipt.Id);
        if (!IsKeyAbsent(session.Root, path, session.View)) throw Conflict();
        RequireMachineRegistryChain(session, parked, IsMachineReceipt(receipt));
        using var key = session.Open(parked, KeyRead | KeySetValue | WriteSecurity);
        if (Evidence(key, backup) is not (SelectiveLeafEvidence.Same or SelectiveLeafEvidence.Contained)) throw Changed();
        EnsureInstallerIdle();
        WriteBackupValues(key, backup);
        if (!ReadSecurity(key).SequenceEqual(backup.Security!)) ApplySecurity(key, backup.Security!);
        ApplySystemAcl(key, backup.Key);
        VerifyLeaf(session, key, parked, backup);
        VerifyKeyMetadata(key, backup.Key);
        Check(RegFlushKey(key));
    }

    private sealed class KeyChangeWatch : IDisposable
    {
        private readonly SafeRegistryHandle _watch;
        private readonly ManualResetEvent _signal = new(false);
        // The kernel writes this status block when the notification completes, possibly after this object is disposed.
        private readonly nint _status = Marshal.AllocHGlobal(16);
        private readonly bool _pending;

        internal KeyChangeWatch(SafeRegistryHandle key)
        {
            Marshal.WriteInt64(_status, 0);
            Marshal.WriteInt64(_status, 8, 0);
            // A separate key object: closing it completes a pending notification, so the status block can be freed.
            var opened = RegOpenKeyExW(key, "", 0, KeyNotify, out _watch);
            var armed = opened == 0
                ? NtNotifyChangeKey(_watch, _signal.SafeWaitHandle, 0, 0, _status, NotifyAnyChange, false, 0, 0, true)
                : 0;
            _pending = opened == 0 && armed == StatusPending;
            if (_pending) return;
            Dispose();
            throw new Win32Exception(opened != 0 ? opened : RtlNtStatusToDosError(armed));
        }

        internal bool Fired => _signal.WaitOne(0);

        internal bool EndedByDeletion() => _signal.WaitOne(NotifyCompletion) && Marshal.ReadInt32(_status) == StatusNotifyCleanup;

        public void Dispose()
        {
            _watch.Dispose();
            // shortcut: 16 bytes leak if the kernel never completes the notification; freeing them earlier could corrupt memory.
            if (!_pending || _signal.WaitOne(NotifyCompletion)) Marshal.FreeHGlobal(_status);
            _signal.Dispose();
        }
    }

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtNotifyChangeKey(SafeRegistryHandle key, SafeWaitHandle signal, nint apcRoutine, nint apcContext,
        nint ioStatus, int filter, [MarshalAs(UnmanagedType.U1)] bool watchTree, nint buffer, int bufferSize,
        [MarshalAs(UnmanagedType.U1)] bool asynchronous);

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQueryKey(SafeRegistryHandle key, int informationClass, [Out] byte[] information, int size, out int used);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegQueryInfoKeyW(SafeRegistryHandle key, StringBuilder keyClass, ref int classLength, nint reserved,
        nint subKeys, nint maxSubKeyLength, nint maxClassLength, nint values, nint maxValueNameLength, nint maxValueLength,
        nint securityDescriptorLength, nint lastWriteTime);
}
