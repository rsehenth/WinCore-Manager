using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>
/// Keeps the shared ProgramData root bound while selective cleanup uses absolute paths for metadata and ADS.
/// NTFS cannot turn a nonempty ordinary directory into a junction or another reparse point.
/// </summary>
internal sealed class ProgramDataResiduePath : IDisposable
{
    private const uint ChangeOwnerAclOrDelete = 0xD0000;
    private const uint DeleteChild = 0x40;
    private const uint WriteDataOrMetadata = 0x116;
    private readonly string _root;
    private readonly SafeFileHandle _rootHandle;
    private readonly string _rootIdentity;
    private readonly SafeFileHandle _anchor;
    private readonly string _anchorPath;

    private ProgramDataResiduePath(string root, SafeFileHandle rootHandle, string rootIdentity,
        SafeFileHandle anchor, string anchorPath)
    {
        _root = root;
        _rootHandle = rootHandle;
        _rootIdentity = rootIdentity;
        _anchor = anchor;
        _anchorPath = anchorPath;
    }

    // The caller already pins the directory chain from the volume down to the destination parent.
    internal static ProgramDataResiduePath Open(string root)
    {
        if (Path.GetPathRoot(root) is not { Length: 3 } volume || new DriveInfo(volume).DriveType != DriveType.Fixed ||
            !ResidueRecoveryIntegrity.Supports(root) ||
            Path.GetDirectoryName(root) is not { } ancestor ||
            !WindowsRecycleRemover.IsAdministratorControlledChain(ancestor))
            throw Refused();

        var rootHandle = ResidueFileGuard.OpenForSecurity(root, pin: true);
        SafeFileHandle? anchor = null;
        try
        {
            var identity = ResidueFileGuard.ReadRecoveryIdentity(rootHandle, root, directory: true);
            if (!AllowsSharedRoot(MachineUninstallAcl.ReadFile(rootHandle))) throw Refused();

            // The anchor is empty, exclusive and delete-on-close. Open it relative to the root handle.
            // It keeps the root nonempty even when the operation removes its last approved child.
            var name = $".wincore-residue-{Guid.NewGuid():N}.pin";
            var anchorPath = Path.Combine(root, name);
            anchor = CreateAnchor(rootHandle, name, new RawSecurityDescriptor("O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)"));
            var guard = new ProgramDataResiduePath(root, rootHandle, identity, anchor, anchorPath);
            guard.VerifyRoot();
            return guard;
        }
        catch
        {
            anchor?.Dispose();
            rootHandle.Dispose();
            throw;
        }
    }

    internal void Verify(string parent, string? target, SafeFileHandle? targetHandle = null)
    {
        VerifyRoot();
        if (!ResiduePathRules.IsSameOrUnder(parent, _root) ||
            target is not null && !SamePath(Path.GetDirectoryName(target), parent))
            throw Refused();

        for (var directory = parent; !SamePath(directory, _root); directory = Path.GetDirectoryName(directory)!)
            VerifyPath(directory, directory: true);

        if (target is not null) VerifyPath(target, directory: null, targetHandle);
    }

    internal bool IsSharedRoot(string parent) => SamePath(parent, _root);

    internal static bool AllowsSharedRoot(RawSecurityDescriptor descriptor) =>
        IsControlled(descriptor, ChangeOwnerAclOrDelete | DeleteChild);

    internal static bool AllowsObject(RawSecurityDescriptor descriptor) =>
        IsControlled(descriptor, ChangeOwnerAclOrDelete | DeleteChild | WriteDataOrMetadata);

    internal static void VerifyRestoreDescriptor(byte[] descriptor)
    {
        if (!AllowsObject(new RawSecurityDescriptor(descriptor, 0))) throw Refused();
    }

    internal static byte[] ProtectStagingDescriptor(byte[] descriptor)
    {
        var security = new RawSecurityDescriptor(descriptor, 0);
        if (!AllowsObject(security)) throw Refused();
        security.SetFlags(security.ControlFlags | ControlFlags.DiscretionaryAclProtected);
        var protectedBytes = new byte[security.BinaryLength];
        security.GetBinaryForm(protectedBytes, 0);
        return protectedBytes;
    }

    private static bool IsControlled(RawSecurityDescriptor security, uint mask) =>
        MachineUninstallAcl.IsAdministratorControlled(security, mask, registry: false,
            allowLegacyTerminalAce: false, inheritedOnly: false);

    private static void VerifyPath(string path, bool? directory, SafeFileHandle? held = null)
    {
        using var observed = held is null ? ResidueFileGuard.OpenForSecurity(path) : null;
        var handle = held ?? observed!;
        ResidueFileGuard.ReadRecoveryIdentity(handle, path, directory);
        if (!AllowsObject(MachineUninstallAcl.ReadFile(handle))) throw Refused();
    }

    private void VerifyRoot()
    {
        if (ResidueFileGuard.ReadRecoveryIdentity(_rootHandle, _root, directory: true) != _rootIdentity ||
            !AllowsSharedRoot(MachineUninstallAcl.ReadFile(_rootHandle)))
            throw Refused();
        // Check the anchor through its own handle. Reject short-name aliases, crossed mounts and links.
        ResidueFileGuard.ReadRecoveryIdentity(_anchor, _anchorPath, directory: false);
    }

    private static bool SamePath(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static UnauthorizedAccessException Refused() =>
        new(LocalizationService.Source("Uninstaller.Selective.VolumeTrust"));

    public void Dispose()
    {
        _anchor.Dispose();
        _rootHandle.Dispose();
    }

    internal static unsafe SafeFileHandle CreateAnchor(SafeFileHandle root, string name, RawSecurityDescriptor? descriptor)
    {
        if (string.IsNullOrEmpty(name) || name is "." or ".." || name.IndexOfAny(['\\', '/', ':', '\0']) >= 0)
            throw new ArgumentException("Expected one file name.", nameof(name));
        const uint objCaseInsensitive = 0x40, objDontReparse = 0x1000;
        const uint delete = 0x10000, synchronize = 0x100000, readAttributes = 0x80;
        const uint fileCreate = 2, fileNonDirectory = 0x40, fileDeleteOnClose = 0x1000;
        const uint fileOpenReparsePoint = 0x200000, synchronousNonAlert = 0x20;
        // FILE_CREATE never adopts an existing name. The machine caller supplies an explicit DACL at creation.
        var bytes = descriptor is null ? null : new byte[descriptor.BinaryLength];
        if (bytes is not null) descriptor!.GetBinaryForm(bytes, 0);
        fixed (char* characters = name)
        fixed (byte* security = bytes)
        {
            var unicode = new UnicodeString
            {
                Length = checked((ushort)(name.Length * sizeof(char))),
                MaximumLength = checked((ushort)((name.Length + 1) * sizeof(char))),
                Buffer = characters,
            };
            var attributes = new ObjectAttributes
            {
                Length = (uint)sizeof(ObjectAttributes),
                RootDirectory = root.DangerousGetHandle(),
                ObjectName = &unicode,
                Attributes = objCaseInsensitive | objDontReparse,
                SecurityDescriptor = security,
            };
            var status = NtCreateFile(out var anchor, delete | synchronize | readAttributes, in attributes,
                out _, 0, 0x80, 0, fileCreate,
                fileNonDirectory | fileDeleteOnClose | fileOpenReparsePoint | synchronousNonAlert, 0, 0);
            GC.KeepAlive(root);
            if (status >= 0 && !anchor.IsInvalid) return anchor;
            anchor.Dispose();
            throw new Win32Exception((int)RtlNtStatusToDosError(status));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct UnicodeString
    {
        internal ushort Length, MaximumLength;
        internal char* Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ObjectAttributes
    {
        internal uint Length;
        internal nint RootDirectory;
        internal UnicodeString* ObjectName;
        internal uint Attributes;
        internal void* SecurityDescriptor;
        private nint SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        private nint Status;
        private nuint Information;
    }

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtCreateFile(out SafeFileHandle file, uint access, in ObjectAttributes attributes,
        out IoStatusBlock status, nint allocationSize, uint fileAttributes, uint share, uint disposition,
        uint options, nint eaBuffer, uint eaLength);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint RtlNtStatusToDosError(int status);
}
