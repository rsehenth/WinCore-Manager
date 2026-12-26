using Microsoft.Win32;
using System.IO;
using System.Runtime.InteropServices;

namespace WinCoreManager.Services.SelfUpdate;

internal static class SetupInstallation
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{7E5B1C3A-9D42-4F6B-8A17-2C0E5D9B4F31}_is1";
    private const string DeploymentKey = @"Software\WinCoreManager\Deployment";

    internal const string Marker = "WinCoreManager.installed";
    internal const string Pending = "WinCoreManager.installing";
    internal const string FinishArgument = "--setup-finish";
    internal const string AdministratorArgument = "--setup-administrator";

    internal static bool IsInstalled(string directory)
    {
        if (File.Exists(Path.Combine(directory, Marker))) return true;
        try
        {
            // A missing marker on a registered installation must lead to repair, never to portable startup.
            using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var deployment = registry.OpenSubKey(DeploymentKey);
            return deployment?.GetValue("Path") is string installedPath &&
                SamePath(directory, installedPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            System.Security.SecurityException) { return false; }
    }

    internal static string UserDataDirectory(string directory, string localRoot)
    {
        if (!IsInstalled(directory)) return localRoot;
        return Path.Combine(localRoot, "Installed");
    }

    internal static void RestrictDllSearch()
    {
        // Exclude the working directory and PATH. The installed application directory is protected.
        if (!SetDefaultDllDirectories(0x0200 | 0x0400 | 0x0800))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDefaultDllDirectories(uint flags);

    internal static FileStream AcquireRunLease(string directory)
    {
        var lease = PortableFileSystem.OpenRead(Path.Combine(directory, Marker));
        if (!File.Exists(Path.Combine(directory, Pending))) return lease;
        lease.Dispose();
        throw new UpdateException(UpdateState.FilesInUse);
    }

    public static bool IsRegistered(string directory)
    {
        try
        {
            directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            return IsRegisteredInHive(RegistryHive.CurrentUser, directory) ||
                IsRegisteredInHive(RegistryHive.LocalMachine, directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            System.Security.SecurityException)
        {
            return false;
        }
    }

    private static bool IsRegisteredInHive(RegistryHive hive, string directory)
    {
        using var registry = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var entry = registry.OpenSubKey(UninstallKey);
        return entry?.GetValue("Inno Setup: App Path") is string installedPath &&
            SamePath(directory, installedPath);
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(left), Path.TrimEndingDirectorySeparator(right),
            StringComparison.OrdinalIgnoreCase);
}
