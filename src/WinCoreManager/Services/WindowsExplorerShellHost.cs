using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services;

/// <summary>
/// Real Windows host. The shell is the owner of the desktop shell window, accepted only when it is
/// %WINDIR%\explorer.exe, in this session and owned by the same user as WinCore. When WinCore is elevated
/// the replacement Explorer is created with the interactive desktop's standard token, so it never inherits
/// administrative rights; if that token cannot be proven to be the same user, nothing is terminated.
/// </summary>
internal sealed class WindowsExplorerShellHost : IExplorerShellHost
{
    private static string ExplorerPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    public ExplorerShellState Probe()
    {
        var window = GetShellWindow();
        if (window == 0 || GetWindowThreadProcessId(window, out var pid) == 0 || pid == 0) return new(null, 0, false);
        try
        {
            using var shell = Process.GetProcessById((int)pid);
            using var current = Process.GetCurrentProcess();
            if (shell.SessionId != current.SessionId) throw new ExplorerContextUnavailableException("session");
            if (!string.Equals(shell.MainModule?.FileName, ExplorerPath, StringComparison.OrdinalIgnoreCase))
                throw new ExplorerContextUnavailableException("image");
            // TOKEN_QUERY | TOKEN_DUPLICATE, the same rights the existing desktop-token helper requests.
            if (!OpenProcessToken(shell.SafeHandle, 0x000A, out var token)) throw new ExplorerContextUnavailableException("token");
            using (token)
            using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
            using (var self = WindowsIdentity.GetCurrent())
                if (identity.User is not { } user || self.User is not { } me || !user.Equals(me))
                    throw new ExplorerContextUnavailableException("user");
            var tray = FindWindowW("Shell_TrayWnd", null);
            var taskbar = tray != 0 && GetWindowThreadProcessId(tray, out var trayPid) != 0 && trayPid == pid;
            return new((int)pid, shell.StartTime.Ticks, taskbar);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        { throw new ExplorerContextUnavailableException(ex.GetType().Name); }
    }

    public IDisposable? PrepareLaunchContext()
    {
        if (!WindowsSessionCapabilities.IsAdministrator) return null;
        try { return WindowsSessionCapabilities.OpenStandardDesktopToken(); }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { throw new ExplorerContextUnavailableException("desktop token"); }
    }

    public async Task<bool> TerminateAsync(int processId, long startTicks, TimeSpan timeout)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.StartTime.Ticks != startTicks) return false;
            process.Kill();
            using var cts = new CancellationTokenSource(timeout);
            await process.WaitForExitAsync(cts.Token);
            return true;
        }
        catch (ArgumentException) { return true; }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { return false; }
    }

    public bool Start(IDisposable? launchContext)
    {
        try
        {
            var directory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (launchContext is SafeAccessTokenHandle token)
            {
                using var child = WindowsSessionCapabilities.LaunchStandardProcess(token, ExplorerPath, string.Empty, directory);
                return true;
            }
            using var process = Process.Start(new ProcessStartInfo(ExplorerPath) { UseShellExecute = false, WorkingDirectory = directory });
            return process is not null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException) { return false; }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
}
