using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using WinCoreManager.Localization;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Uninstaller;

internal sealed record EmptyResidueDirectory(FileAttributes Attributes, long Creation, long LastWrite, byte[] Security)
{
    private const FileAttributes Supported = FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.Archive |
        FileAttributes.NotContentIndexed;
    private const AccessControlSections Sections = AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access;
    private static readonly EnumerationOptions Enumeration = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    // Archive is excluded, as in ResidueFileGuard.Mask: security and backup filters set it on a folder that is merely opened.
    internal string Fingerprint() => ResidueOwnershipPolicy.Stamp(this with { Attributes = Attributes & ~FileAttributes.Archive });

    internal static EmptyResidueDirectory Capture(string path, bool requireEmpty = true)
    {
        if (!ResidueFileGuard.IsPlainDirectory(path)) throw Changed();
        var info = new DirectoryInfo(path);
        if ((info.Attributes & ~Supported) != 0 || !info.Attributes.HasFlag(FileAttributes.Directory) ||
            requireEmpty && Directory.EnumerateFileSystemEntries(path, "*", Enumeration).Any() ||
            ResidueRecoveryIntegrity.HasDirectoryStreams(path))
            throw Changed();
        return new(info.Attributes, info.CreationTimeUtc.Ticks, info.LastWriteTimeUtc.Ticks,
            info.GetAccessControl(Sections).GetSecurityDescriptorBinaryForm());
    }

    internal static string? Observe(string path, bool requireEmpty = true)
    {
        try { return Capture(path, requireEmpty).Fingerprint(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
            System.Security.SecurityException or Win32Exception)
        {
            return null;
        }
    }

    internal void CreateVerifiedBackup(string path, string sourceParent, Guid receiptId,
        Action<string>? beforePublish = null, bool protectStaging = false)
    {
        // Windows derives inherited ACEs at creation. Use the original parent and keep the
        // resulting descriptor intact during the same-volume rename to quarantine.
        var staging = Path.Combine(sourceParent, $".wincore-residue-{receiptId:N}");
        CreateStagingDirectory(staging, protectStaging ? ProgramDataResiduePath.ProtectStagingDescriptor(Security) : null);
        using var guarded = ResidueFileGuard.OpenForMove(staging, ResidueCategory.Folder, denyWrites: true,
            readSecurity: protectStaging);
        var copy = new DirectoryInfo(staging);
        try
        {
            if (!copy.GetAccessControl(Sections).GetSecurityDescriptorBinaryForm().SequenceEqual(Security))
            {
                var security = new DirectorySecurity();
                security.SetSecurityDescriptorBinaryForm(Security, Sections);
                copy.SetAccessControl(security);
            }
            copy.CreationTimeUtc = new DateTime(Creation, DateTimeKind.Utc);
            copy.LastWriteTimeUtc = new DateTime(LastWrite, DateTimeKind.Utc);
            copy.Attributes = Attributes;
            if (Capture(staging).Fingerprint() != Fingerprint()) throw Changed();
            beforePublish?.Invoke(ResidueFileGuard.ReadRecoveryIdentity(guarded.Handle, staging, directory: true));
            if (protectStaging && !ProgramDataResiduePath.AllowsObject(MachineUninstallAcl.ReadFile(guarded.Handle)))
                throw Changed();
            ResidueFileGuard.RenameNoReplace(guarded.Handle, path);
        }
        catch
        {
            // This can only dispose of our empty staging directory, never its children.
            _ = ResidueFileGuard.DeleteCleanupFile(guarded.Handle);
            throw;
        }

        if (Capture(path).Fingerprint() != Fingerprint()) throw Changed();
    }

    private static unsafe void CreateStagingDirectory(string path, byte[]? descriptor)
    {
        fixed (byte* security = descriptor)
        {
            var attributes = new SecurityAttributes { Length = (uint)sizeof(SecurityAttributes), Descriptor = security };
            if (!CreateDirectoryW(@"\\?\" + path, descriptor is null ? 0 : (nint)(&attributes)))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct SecurityAttributes
    {
        internal uint Length;
        internal byte* Descriptor;
        private int InheritHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(string path, IntPtr securityAttributes);

    internal static string BackupFingerprint(string path) => BackupFingerprint(path, Capture(path));

    /// <summary>Compares with a stored receipt. Receipts keep the exact attributes, so either state of the Archive bit matches.</summary>
    internal static bool BackupMatches(string path, string? integrity)
    {
        var current = Capture(path);
        return BackupFingerprint(path, current) == integrity ||
            BackupFingerprint(path, current with { Attributes = current.Attributes ^ FileAttributes.Archive }) == integrity;
    }

    private static string BackupFingerprint(string path, EmptyResidueDirectory metadata) =>
        ResidueOwnershipPolicy.Stamp(new
        {
            Metadata = ResidueOwnershipPolicy.Stamp(metadata),
            Identity = ResidueFileGuard.ReadRecoveryIdentity(path, directory: true),
        });

    private static IOException Changed() =>
        new(LocalizationService.Source("Uninstaller.Selective.FolderChanged"));
}
