using Microsoft.Win32;

namespace WinCoreManager.Services;

/// <summary>
/// Windows Administrator Protection elevates into a separate system-managed account. Its token carries another SID, so the
/// SID-bound administrator handoff can never transfer the current session to it.
/// </summary>
internal static class AdministratorProtection
{
    private const string PolicyKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

    // Tests replace the probe; production reads the machine policy (2 = Admin Approval Mode with Administrator Protection).
    internal static Func<bool> Probe { get; set; } = ReadPolicy;

    internal static bool IsEnabled() => Probe();

    private static bool ReadPolicy()
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var policy = machine.OpenSubKey(PolicyKey);
            return policy?.GetValue("TypeOfAdminApprovalMode") is int mode && mode == 2;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }
}
