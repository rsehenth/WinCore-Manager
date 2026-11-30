using Microsoft.Win32;
using System.IO;

namespace WinCoreManager.Services.SelfUpdate;

internal static class SetupInstallation
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{7E5B1C3A-9D42-4F6B-8A17-2C0E5D9B4F31}_is1";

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
            string.Equals(Path.TrimEndingDirectorySeparator(installedPath), directory, StringComparison.OrdinalIgnoreCase);
    }
}
