using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace WinCoreManager.Services;

internal static class WinGetComponentCommands
{
    internal const string Source = "msstore";
    internal const string Target = "Microsoft.AppInstaller";
    private const string StoreProductId = "9NBLGGH4NNS1";
    private const string Register = "register-inbox-app-installer";

    internal static ProcessStartInfo Registration() => WinGetTrust.StartInfo(StandardWinGetWorker.AliasMarker, Register);

    internal static ProcessStartInfo Upgrade(string alias) => WinGetTrust.StartInfo(alias,
        "upgrade", "--id", StoreProductId, "--exact", "--source", Source, "--scope", "user",
        "--installer-type", "msstore", "--silent", "--disable-interactivity");

    internal static bool IsRegistration(string[] args) => args is [Register];

    internal static bool IsMutation(string[] args) => IsRegistration(args) || args is
        ["upgrade", "--id", StoreProductId, "--exact", "--source", Source, "--scope", "user",
            "--installer-type", "msstore", "--silent", "--disable-interactivity"];

    internal static Task<ProcessRunResult> RunRegistrationAsync(Action<string>? output, CancellationToken token, WinGetProcessControl? control)
    {
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        // Use the system module by path and keep the session policy in effect.
        var command = "try { Import-Module (Join-Path $PSHOME 'Modules\\Appx\\Appx.psd1') -ErrorAction Stop; " +
            "Appx\\Add-AppxPackage -RegisterByFamilyName -MainPackage " + WinGetTrust.AppInstallerFamily +
            " -ErrorAction Stop; exit 0 } catch { exit $_.Exception.HResult }";
        var start = WinGetTrust.StartInfo(powershell, "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", command);
        return ProcessRunner.RunWinGetAsync(start, output, token, control);
    }

    internal static bool IsPolicyBlocked(bool updating)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,
            Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
        using var appInstaller = machine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\AppInstaller");
        if (appInstaller?.GetValue("EnableAppInstaller") is 0 ||
            appInstaller?.GetValue("EnableWindowsPackageManagerCommandLineInterfaces") is 0)
            return true;
        if (!updating) return false;
        using var store = machine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\WindowsStore");
        return appInstaller?.GetValue("EnableMicrosoftStoreSource") is 0 ||
            appInstaller?.GetValue("EnableBypassCertificatePinningForMicrosoftStore") is 1 ||
            store?.GetValue("RemoveWindowsStore") is 1 || store?.GetValue("AutoDownload") is 2;
    }
}
