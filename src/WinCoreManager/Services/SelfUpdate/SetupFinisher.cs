namespace WinCoreManager.Services.SelfUpdate;

/// <summary>How the app opens when Setup finishes: in this process, in the standard desktop user's process, or by the person.</summary>
internal enum SetupFinish { OpenHere, HandedOver, OpenFromStart }

internal static class SetupFinisher
{
    /// <summary>
    /// Setup keeps its own rights when it starts elevated, which is how the verified update is launched (B-02). The app must not
    /// inherit them: only a desktop without a standard mode, where Start itself opens everything elevated, continues here.
    /// </summary>
    internal static SetupFinish Open(bool elevated, Func<bool> desktopAlwaysPrivileged, Action openAsDesktopUser)
    {
        if (!elevated || desktopAlwaysPrivileged()) return SetupFinish.OpenHere;
        try
        {
            openAsDesktopUser();
            return SetupFinish.HandedOver;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException)
        {
            DiagnosticTrace.Operation("startup.setup-finish", ex, "the person opens the app from Start");
            return SetupFinish.OpenFromStart;
        }
    }

    /// <summary>Applies the administrator option of the final page. Returns the notice to show when it stays off.</summary>
    internal static string? EnableAdministratorStartup(SettingsService settings, bool available, bool canElevate, string? account)
    {
        // The elevated instance only accepts the same account: a standard user, or Administrator Protection, would get a prompt that changes nothing.
        if (!canElevate || AdministratorProtection.IsEnabled()) return "Administrator.DifferentAccountNotice";
        if (!available || account is null) return "Administrator.SetupNotSaved";
        try { settings.EnableAdministratorStartup(account); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("startup.setup-administrator", ex, "administrator preference was not saved");
            return "Administrator.SetupNotSaved";
        }
        return null;
    }
}
