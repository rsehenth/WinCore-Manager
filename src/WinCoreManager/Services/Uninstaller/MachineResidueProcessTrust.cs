using System.IO;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal static class MachineResidueProcessTrust
{
    internal static bool IsAvailable()
    {
        if (!Environment.IsPrivilegedProcess || !WindowsSessionCapabilities.IsInteractiveDesktopUser())
            return false;
        try
        {
            var directory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            var image = Path.Combine(directory, "WinCoreManager.exe");
            if (!string.Equals(Environment.ProcessPath, image, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(ResidueFileGuard.ResolveLocalDirectory(directory), directory, StringComparison.OrdinalIgnoreCase))
                return false;

            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(directory);
            using var entry = WindowsStartupFileMove.OpenVerifiedFileForRead(image);
            if (!MachineUninstallPolicy.IsProtectedUninstallImage(image))
                return false;
            var checkedEntries = 0;
            return VerifyPackage(directory);

            bool VerifyPackage(string folder)
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(folder))
                {
                    if (++checkedEntries > 2048) return false;
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) return false;
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        // Portable user data is not a dependency probe directory.
                        if (folder == directory && Path.GetFileName(path).Equals("Data", StringComparison.OrdinalIgnoreCase))
                            continue;
                        pins.Pin(path);
                        const uint plantOrReplace = 0xD0046;
                        if (!MachineUninstallPolicy.IsAdministratorControlled(MachineUninstallAcl.ReadFile(path), plantOrReplace) ||
                            !VerifyPackage(path))
                            return false;
                    }
                    else if (Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".dll" or ".json" or ".config")
                    {
                        using var file = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
                        const uint replaceOrWrite = 0xD0116;
                        if (!MachineUninstallPolicy.IsAdministratorControlled(MachineUninstallAcl.ReadFile(path), replaceOrWrite))
                            return false;
                    }
                }
                return true;
            }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return false; }
    }
}
