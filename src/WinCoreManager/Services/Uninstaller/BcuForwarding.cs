using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace WinCoreManager.Services.Uninstaller;

public sealed record BcuInstallation(string ExecutablePath);

public interface IBcuIntegration
{
    BcuInstallation? FindInstallation();
    bool Launch(string executablePath);
}

public sealed class BcuIntegration : IBcuIntegration
{
    public const string OfficialSite = "https://github.com/BCUninstaller/Bulk-Crap-Uninstaller";
    private const string Executable = "BCUninstaller.exe";
    private const int MutationRights = (int)(FileSystemRights.Write | FileSystemRights.Delete
        | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions
        | FileSystemRights.TakeOwnership) | 0x50000000; // GENERIC_ALL | GENERIC_WRITE
    private const int ReplaceChildRights = MutationRights & ~(int)FileSystemRights.AppendData;
    private static readonly HashSet<string> TrustedPrincipals =
    [
        "S-1-5-18", // SYSTEM
        "S-1-5-32-544", // Administrators
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", // TrustedInstaller
    ];

    // v6.3 framework-dependent release ZIP paired with the standard installer.
    // See NOTICE-BCUninstaller.md for the reference asset and its SHA-256.
    private static readonly IReadOnlyDictionary<string, string> ReleaseHashes = new Dictionary<string, string>
    {
        [Executable] = "C375169311C9E2E63E022114EE9CF1A741923FA09DD84A8CDC534A43421084AB",
        ["BCUninstaller.dll"] = "22935786006E35EAF8799D0CC6CE68A5DF311BA28A2C6F7C2A99C36335D6C0EC",
        ["BCUninstaller.deps.json"] = "9040480DAF93919A1AB09FDA68FC6D0B6202A5135603E1B211A99DCBEA05C77F",
        ["BCUninstaller.runtimeconfig.json"] = "89AD1EA5C9C20B6B266547EF27C0AE3840CAB5642D3C2AEDF06B7026245671DD",
    };

    private readonly string[] _directories;
    private readonly IReadOnlyDictionary<string, string> _hashes;
    private readonly Func<FileSystemInfo, bool, bool> _hasTrustedAcl;
    private readonly Func<ProcessStartInfo, bool> _start;
    private readonly Func<bool> _isElevated;

    public BcuIntegration() : this(
        new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(folder => Environment.GetFolderPath(folder))
            .Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, "BCUninstaller")),
        ReleaseHashes, HasTrustedAcl, WindowsExternalNavigation.Start, () => Environment.IsPrivilegedProcess)
    {
    }

    internal BcuIntegration(IEnumerable<string> directories, IReadOnlyDictionary<string, string> hashes,
        Func<FileSystemInfo, bool, bool> hasTrustedAcl, Func<ProcessStartInfo, bool> start, Func<bool> isElevated)
    {
        _directories = directories.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _hashes = hashes;
        _hasTrustedAcl = hasTrustedAcl;
        _start = start;
        _isElevated = isElevated;
    }

    public BcuInstallation? FindInstallation()
    {
        if (_isElevated()) return null;

        foreach (var directory in _directories)
        {
            if (VerifyInstallation(directory)) return new BcuInstallation(Path.Combine(directory, Executable));
        }

        return null;
    }

    public bool Launch(string executablePath)
    {
        if (_isElevated()) return false;

        foreach (var directory in _directories)
        {
            var path = Path.Combine(directory, Executable);
            if (!path.Equals(executablePath, StringComparison.OrdinalIgnoreCase)) continue;

            return VerifyInstallation(directory) && _start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = directory,
            });
        }

        return false;
    }

    private bool VerifyInstallation(string directory)
    {
        try
        {
            if (!Path.IsPathFullyQualified(directory)
                || !Path.GetFullPath(directory).Equals(directory, StringComparison.OrdinalIgnoreCase)
                || Path.GetPathRoot(directory) is not { Length: 3 } root || root[1] != ':'
                || new DriveInfo(root).DriveType != DriveType.Fixed)
            {
                return false;
            }

            var install = new DirectoryInfo(directory);
            var ancestors = new Stack<DirectoryInfo>();
            for (var parent = install.Parent; parent is not null; parent = parent.Parent) ancestors.Push(parent);
            foreach (var parent in ancestors)
            {
                if (!IsTrusted(parent, ancestor: true)) return false;
            }

            // The loader uses DLLs and configuration beside the launcher. Reject a tree that
            // a standard account can modify, even when the launcher's bytes match.
            var pending = new Stack<FileSystemInfo>();
            pending.Push(install);
            while (pending.TryPop(out var item))
            {
                if (!IsTrusted(item, ancestor: false)) return false;
                if (item is DirectoryInfo folder)
                {
                    foreach (var child in folder.EnumerateFileSystemInfos()) pending.Push(child);
                }
            }

            foreach (var (name, digest) in _hashes)
            {
                using var stream = File.OpenRead(Path.Combine(directory, name));
                if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(digest, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                     or NotSupportedException or SecurityException)
        {
            return false;
        }
    }

    private bool IsTrusted(FileSystemInfo item, bool ancestor) =>
        (item.Attributes & FileAttributes.ReparsePoint) == 0 && _hasTrustedAcl(item, ancestor);

    private static bool HasTrustedAcl(FileSystemInfo item, bool ancestor)
    {
        const AccessControlSections sections = AccessControlSections.Owner | AccessControlSections.Access;
        var acl = item is DirectoryInfo directory ? (FileSystemSecurity)directory.GetAccessControl(sections)
            : ((FileInfo)item).GetAccessControl(sections);
        return HasTrustedAcl(new RawSecurityDescriptor(acl.GetSecurityDescriptorBinaryForm(), 0), ancestor);
    }

    internal static bool HasTrustedAcl(RawSecurityDescriptor acl, bool ancestor)
    {
        if (acl.Owner is null || !TrustedPrincipals.Contains(acl.Owner.Value) || acl.DiscretionaryAcl is null)
            return false;

        var rights = ancestor ? ReplaceChildRights : MutationRights;
        foreach (GenericAce ace in acl.DiscretionaryAcl)
        {
            if ((ace.AceFlags & AceFlags.InheritOnly) != 0) continue;
            if (ace is not QualifiedAce rule) return false;
            if (rule.AceQualifier == AceQualifier.AccessAllowed && (rule.AccessMask & rights) != 0
                && !TrustedPrincipals.Contains(rule.SecurityIdentifier.Value))
                return false;
        }

        return true;
    }
}
