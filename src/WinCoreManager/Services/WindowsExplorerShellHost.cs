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

    /// <summary>
    /// Starts the shell with the user's own environment, built from the profile like at logon, and without inheriting
    /// any WinCore handle (E15A-B06). Elevated, the captured standard desktop token is used; otherwise this process's
    /// token, which is already the standard user's.
    /// </summary>
    public bool Start(IDisposable? launchContext)
    {
        try
        {
            return WithUserEnvironment(launchContext as SafeAccessTokenHandle, (token, environment) => Launch(token,
                launchContext is SafeAccessTokenHandle, environment));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException) { return false; }
    }

    /// <summary>
    /// Runs <paramref name="use"/> with the environment block Windows builds from the user's profile and system
    /// variables, never inheriting this process's own variables. Without a token, this process's (standard) token is used.
    /// </summary>
    internal static T WithUserEnvironment<T>(SafeAccessTokenHandle? token, Func<SafeAccessTokenHandle, nint, T> use)
    {
        SafeAccessTokenHandle? own = null;
        var environment = nint.Zero;
        try
        {
            if (token is null)
            {
                // TOKEN_QUERY | TOKEN_DUPLICATE: enough to build the environment block.
                using var current = Process.GetCurrentProcess();
                if (!OpenProcessToken(current.SafeHandle, 0x000A, out own)) throw new Win32Exception();
                token = own;
            }
            if (!CreateEnvironmentBlock(out environment, token, false)) throw new Win32Exception();
            return use(token, environment);
        }
        finally
        {
            if (environment != 0) DestroyEnvironmentBlock(environment);
            own?.Dispose();
        }
    }

    /// <summary>Variables of the block <see cref="WithUserEnvironment"/> passes to the new shell.</summary>
    internal static IReadOnlyDictionary<string, string> UserEnvironment(SafeAccessTokenHandle? token = null) =>
        WithUserEnvironment(token, (_, block) =>
        {
            var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var cursor = block; ;)
            {
                var entry = Marshal.PtrToStringUni(cursor);
                if (string.IsNullOrEmpty(entry)) return variables;
                var separator = entry.IndexOf('=', 1);
                if (separator > 0) variables[entry[..separator]] = entry[(separator + 1)..];
                cursor += (entry.Length + 1) * 2;
            }
        });

    private static bool Launch(SafeAccessTokenHandle token, bool asDesktopUser, nint environment)
    {
        {
            var directory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var commandLine = new System.Text.StringBuilder($"\"{ExplorerPath}\"");
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
            const uint unicodeEnvironment = 0x00000400;
            // No handle of WinCore is inherited: the shell outlives WinCore and would keep pipes and files open.
            var started = asDesktopUser
                ? CreateProcessWithTokenW(token, 0, ExplorerPath, commandLine, unicodeEnvironment, environment, directory, ref startup, out var info)
                : CreateProcessW(ExplorerPath, commandLine, 0, 0, false, unicodeEnvironment, environment, directory, ref startup, out info);
            if (!started) return false;
            CloseHandle(info.Thread);
            CloseHandle(info.Process);
            return true;
        }
    }

    public bool IsShellStarting(long sinceTicks)
    {
        using var current = Process.GetCurrentProcess();
        using var self = WindowsIdentity.GetCurrent();
        return AnyShellStarting(Process.GetProcessesByName("explorer"), Matches);

        bool Matches(Process process)
        {
            try
            {
                if (process.SessionId != current.SessionId || process.StartTime.Ticks < sinceTicks ||
                    !string.Equals(process.MainModule?.FileName, ExplorerPath, StringComparison.OrdinalIgnoreCase) ||
                    !OpenProcessToken(process.SafeHandle, 0x0008, out var token)) return false;
                using (token)
                using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
                    return identity.User is { } user && self.User is { } me && user.Equals(me) &&
                        WindowsSessionCapabilities.IsStandardToken(token, identity);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    internal static bool AnyShellStarting(Process[] candidates, Func<Process, bool> matches)
    {
        try { return candidates.Any(matches); }
        finally
        {
            foreach (var candidate in candidates)
                candidate.Dispose();
        }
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, Width, Height, CountX, CountY, FillAttribute, Flags;
        public short ShowWindow, Reserved2;
        public nint Reserved3, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("userenv.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateEnvironmentBlock(out nint environment, SafeAccessTokenHandle token,
        [MarshalAs(UnmanagedType.Bool)] bool inherit);

    [DllImport("userenv.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyEnvironmentBlock(nint environment);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string application, System.Text.StringBuilder commandLine, nint processAttributes,
        nint threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, nint environment,
        string currentDirectory, ref StartupInfo startup, out ProcessInformation information);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessWithTokenW(SafeAccessTokenHandle token, uint logonFlags, string application,
        System.Text.StringBuilder commandLine, uint flags, nint environment, string currentDirectory, ref StartupInfo startup,
        out ProcessInformation information);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
