using System.ComponentModel;
using System.IO;
using Microsoft.Win32;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services;

internal static class WinGetPostInstallApp
{
    private const string OllamaUninstallKey =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{44E83376-CE68-45EB-8FC1-393500EB558C}_is1";

    internal static Func<WinGetProcessIdentity, bool>? For(string id, string source) =>
        id.Equals("Ollama.Ollama", StringComparison.OrdinalIgnoreCase) && source == "winget" ? IsOllamaApp : null;

    private static bool IsOllamaApp(WinGetProcessIdentity identity)
    {
        try
        {
            if (WinGetNative.ReadOriginalImage(identity) is not { } path ||
                !StartupPaths.IsSafeFile(path)) return false;
            using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var registration = user.OpenSubKey(OllamaUninstallKey);
            return registration?.GetValue("Publisher") is "Ollama" &&
                registration.GetValue("InstallLocation") is string install &&
                IsInstalledImage(install, path);
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is Win32Exception or InvalidOperationException)
        { return false; }
    }

    internal static bool IsInstalledApplicationProcess(WinGetProcessIdentity identity,
        Func<WinGetProcessIdentity, string?>? readImage = null)
    {
        try
        {
            var path = (readImage ?? WinGetNative.ReadOriginalImage)(identity);
            if (path is null || !StartupPaths.IsSafeFile(path)) return false;
            return !WinGetNative.IsLikelyInstallerImage(path);
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is Win32Exception or InvalidOperationException)
        { return false; }
    }

    internal static bool IsInstalledImage(string location, string image)
    {
        if (!StartupPaths.TryLocalPath(Path.TrimEndingDirectorySeparator(location), out var installRoot) ||
            !StartupPaths.TryLocalPath(image, out var fullImage)) return false;
        var name = Path.GetFileName(fullImage);
        return (name.Equals("ollama app.exe", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("ollama.exe", StringComparison.OrdinalIgnoreCase)) &&
            string.Equals(Path.GetDirectoryName(fullImage), installRoot, StringComparison.OrdinalIgnoreCase);
    }
}
