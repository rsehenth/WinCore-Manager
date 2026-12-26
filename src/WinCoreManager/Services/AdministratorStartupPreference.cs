using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using WinCoreManager.Models;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Services;

internal static class AdministratorStartupPreference
{
    internal static string? CurrentAccountKey()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User is { } sid ? AccountKey(sid.Value) : null;
    }

    internal static string AccountKey(string sid) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sid)));

    internal static bool IsAccountKey(string key) =>
        key.Length == 64 && key.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    internal static bool IsEnabled(AppSettings settings, string? accountKey) =>
        accountKey is not null && settings.AdministratorStartupAccounts.Contains(accountKey);

    // Any other arguments belong to their original startup protocol, including the Windows logon entry. Opening from the final
    // page of Setup is a manual start.
    internal static bool ShouldRequest(string[] args, bool isPrivileged, AppSettings settings, string? accountKey) =>
        args is [] or [SetupInstallation.FinishArgument] && !isPrivileged && IsEnabled(settings, accountKey);
}
