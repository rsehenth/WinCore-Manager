using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services;

public interface IExternalNavigation
{
    bool OpenWeb(Uri uri);
    bool OpenFileLocation(string path);
    bool OpenFolder(string path) => false;
    bool SelectExecutable(string path) => OpenFileLocation(path);
}

internal sealed partial class WindowsExternalNavigation : IExternalNavigation
{
    internal static Uri PawnIoSite { get; } = new("https://pawnio.eu/");

    /// <summary>Documentação oficial da metodologia do Benchmark.</summary>
    public static Uri BenchmarkGuide { get; } = new("https://github.com/rsehenth/WinCore-Manager/blob/main/docs/BENCHMARK.md");

    /// <summary>Site oficial do WinCore Manager, exibido na página Sobre.</summary>
    public static Uri OfficialSite { get; } = new("https://wincoremanager.pages.dev/");

    /// <summary>Instalador de Aplicativo (WinGet) na página oficial da Microsoft Store.</summary>
    public static Uri AppInstallerPage { get; } = new("https://apps.microsoft.com/detail/9NBLGGH4NNS1");

    /// <summary>Perfil do autor (créditos do Sobre). Como as outras URLs fixas, é aceita fora do padrão dono/repositório.</summary>
    public static Uri AuthorProfile { get; } = new("https://github.com/rsehenth");

    public static Uri? RepositoryUri(string? value) =>
        value is not null && GitHubRepository().IsMatch(value) && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            ? uri : null;

    [GeneratedRegex(@"\Ahttps://github\.com/[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}/?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GitHubRepository();

    internal static bool IsAllowedWeb(Uri uri) =>
        uri == AuthorProfile || uri == PawnIoSite || uri == BenchmarkGuide || uri == OfficialSite || uri == AppInstallerPage ||
        RepositoryUri(uri.OriginalString) is not null;

    public bool OpenWeb(Uri uri) =>
        IsAllowedWeb(uri) && Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });

    public bool OpenFileLocation(string path)
    {
        if (!StartupPaths.TryLocalPath(path, out var fullPath) || !StartupPaths.IsSafeFile(fullPath)) return false;
        var folder = Path.GetDirectoryName(fullPath);
        if (!StartupPaths.IsSafeDirectory(folder)) return false;

        var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
        { UseShellExecute = false };
        info.ArgumentList.Add(folder!);
        return Start(info);
    }

    public bool OpenFolder(string path)
    {
        if (!StartupPaths.TryLocalPath(path, out var fullPath) || !StartupPaths.IsSafeDirectory(fullPath)) return false;
        var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
        { UseShellExecute = false };
        info.ArgumentList.Add(fullPath);
        return Start(info);
    }

    public bool SelectExecutable(string path)
    {
        if (!StartupPaths.TryLocalPath(path, out var fullPath) ||
            !fullPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            !StartupPaths.IsSafeDirectory(Path.GetDirectoryName(fullPath))) return false;

        if (StartupPaths.IsSafeFile(fullPath) &&
            SHParseDisplayName(fullPath, 0, out var item, 0, out _) == 0)
        {
            try { if (SHOpenFolderAndSelectItems(item, 0, 0, 0) == 0) return true; }
            finally { Marshal.FreeCoTaskMem(item); }
        }

        var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
        { UseShellExecute = false };
        info.ArgumentList.Add(Path.GetDirectoryName(fullPath)!);
        return Start(info);
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, nint bindContext, out nint item, uint mask, out uint attributes);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHOpenFolderAndSelectItems(nint item, uint count, nint selection, uint flags);

    internal static bool Start(ProcessStartInfo info) => Start(info, WindowsSessionCapabilities.IsAdministrator,
        static (image, arguments) => { using var process = WindowsSessionCapabilities.LaunchStandardProcess(image, arguments, Environment.SystemDirectory); });

    /// <summary>
    /// Elevated, a web or store address opened by ShellExecute would start the program named by the user's writable
    /// protocol association with WinCore's token (E15A-B05). Explorer in the user's standard desktop context opens it instead.
    /// </summary>
    internal static bool Start(ProcessStartInfo info, bool elevated, Action<string, string> startAsDesktopUser)
    {
        try
        {
            if (elevated && info.UseShellExecute && Uri.TryCreate(info.FileName, UriKind.Absolute, out var uri) && !uri.IsFile)
            {
                startAsDesktopUser(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    $"\"{uri.AbsoluteUri}\"");
                return true;
            }
            using var process = Process.Start(info);
            return true;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException ||
            ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException or ArgumentException) { return false; }
    }
}
