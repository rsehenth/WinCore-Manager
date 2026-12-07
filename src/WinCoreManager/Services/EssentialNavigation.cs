using System.Diagnostics;
using WinCoreManager.Models;

namespace WinCoreManager.Services;

public interface IEssentialNavigation
{
    bool OpenAppPage(string id);
    bool OpenActivationSettings();
    bool OpenActivationRepository();
}

internal sealed class EssentialNavigation : IEssentialNavigation
{
    internal const string AdvancedRecoveryPage = "https://filecr.com/windows/winpe-sergei-strelec/?id=707297448000";
    internal bool OpenAdvancedRecoveryPage() => Open(AdvancedRecoveryPage);

    private const string ActivationSettings = "ms-settings:activation";
    private const string ActivationRepository = "https://github.com/massgravel/Microsoft-Activation-Scripts";
    private readonly Func<ProcessStartInfo, bool> _start;

    public EssentialNavigation() : this(StartInDesktopSession) { }
    internal EssentialNavigation(Func<ProcessStartInfo, bool> start) => _start = start;

    public bool OpenAppPage(string id)
    {
        var page = EssentialAppCatalog.Apps.FirstOrDefault(app => app.Id == id)?.Page;
        return page is not null && IsApprovedPage(page) && Open(page.AbsoluteUri);
    }

    internal static bool IsApprovedPage(Uri page) =>
        page.IsAbsoluteUri && page.IsWellFormedOriginalString()
        && page.Scheme == Uri.UriSchemeHttps && page.HostNameType == UriHostNameType.Dns
        && page.IsDefaultPort && page.UserInfo.Length == 0 && page.Fragment.Length == 0
        && EssentialAppCatalog.Apps.Any(app =>
            string.Equals(app.Page.AbsoluteUri, page.AbsoluteUri, StringComparison.Ordinal));

    public bool OpenActivationSettings() => Open(ActivationSettings);
    public bool OpenActivationRepository() => Open(ActivationRepository);

    private bool Open(string destination) => _start(new ProcessStartInfo(destination) { UseShellExecute = true });

    internal static bool RequiresStandardDesktop(string destination) => destination is
        "https://www.techpowerup.com/download/visual-c-redistributable-runtime-package-all-in-one/" or
        "https://www.slsknet.org/news/node/1" or AdvancedRecoveryPage;

    private static bool StartInDesktopSession(ProcessStartInfo info)
    {
        if (!WindowsSessionCapabilities.IsAdministrator || !RequiresStandardDesktop(info.FileName))
            return WindowsExternalNavigation.Start(info);
        try
        {
            // Only fixed, validated destinations reach this method. Explorer in the same user's
            // standard desktop session delegates the URI to the registered default browser.
            var explorer = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using var process = WindowsSessionCapabilities.LaunchStandardProcess(explorer, $"\"{info.FileName}\"", Environment.SystemDirectory);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { return false; }
    }
}
