using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services;

internal enum OperationAccess { Available, RequiresElevation, WrongUser, Unsupported, PolicyManaged, NotHomologated }

internal static class WindowsSessionCapabilities
{
    internal sealed class DesktopUserMismatchException() : Win32Exception(5);

    internal static bool IsAdministrator => Environment.IsPrivilegedProcess;
    internal static OperationAccess AdministratorAccess => IsAdministrator ? OperationAccess.Available : OperationAccess.RequiresElevation;
    internal static string CurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new UnauthorizedAccessException();
    }

    // The shell supplies the actual desktop token, including the user's logon session and package context.
    // Never use a linked token for a different desktop user, including over-the-shoulder UAC.
    internal static SafeAccessTokenHandle OpenStandardDesktopToken()
    {
        using var token = OpenDesktopToken(0x000A);
        using var shellIdentity = new WindowsIdentity(token.DangerousGetHandle());
        using var currentIdentity = WindowsIdentity.GetCurrent();
        if (currentIdentity.User is not { } currentSid || shellIdentity.User is not { } shellSid)
            throw new Win32Exception(5);
        if (!currentSid.Equals(shellSid)) throw new DesktopUserMismatchException();
        if (!IsStandardToken(token, shellIdentity)) throw new Win32Exception(5);
        // CreateProcessWithTokenW requires these rights on the new primary token.
        const uint createProcessWithTokenAccess = 0x0001 | 0x0002 | 0x0008 | 0x0080 | 0x0100;
        if (!DuplicateTokenEx(token, createProcessWithTokenAccess, 0, 2, 1, out var primary)) throw new Win32Exception();
        return primary;
    }

    internal static bool IsStandardToken(SafeAccessTokenHandle token, WindowsIdentity identity) =>
        !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) &&
        GetTokenInformation(token, 20, out var elevation, sizeof(int), out _) && elevation == 0;

    /// <summary>
    /// This user's desktop has no standard mode: UAC is off or this is the built-in Administrator. An elevated Explorer that still
    /// has a linked standard token does not count.
    /// </summary>
    internal static bool IsDesktopAlwaysPrivileged()
    {
        try
        {
            const int elevationType = 18, noLinkedToken = 1;
            using var token = OpenDesktopToken(0x000A);
            using var identity = new WindowsIdentity(token.DangerousGetHandle());
            return identity.User?.Value == CurrentUserSid() && new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) &&
                GetTokenInformation(token, elevationType, out var type, sizeof(int), out _) && type == noLinkedToken;
        }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { return false; }
    }

    /// <summary>UAC elevates into this same account: it is already elevated, or it is an administrator with a filtered token.</summary>
    internal static bool CanElevateThisAccount()
    {
        const int elevationType = 18, limitedToken = 3;
        if (IsAdministrator) return true;
        using var identity = WindowsIdentity.GetCurrent();
        return GetTokenInformation(identity.AccessToken, elevationType, out var type, sizeof(int), out _) && type == limitedToken;
    }

    internal static SafeAccessTokenHandle OpenDesktopToken(uint access)
    {
        var window = GetShellWindow();
        if (window == 0 || GetWindowThreadProcessId(window, out var pid) == 0 || pid == 0)
            throw new Win32Exception(1168);
        using var shell = Process.GetProcessById((int)pid);
        using var current = Process.GetCurrentProcess();
        if (shell.SessionId != current.SessionId) throw new Win32Exception(5);
        if (!OpenProcessToken(shell.SafeHandle, access, out var token))
            throw new Win32Exception();
        return token;
    }

    internal static bool IsInteractiveDesktopUser()
    {
        if (!Environment.UserInteractive) return false;
        try
        {
            using var shell = OpenDesktopToken(0x0008);
            using var identity = new WindowsIdentity(shell.DangerousGetHandle());
            return identity.User?.Value == CurrentUserSid();
        }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { return false; }
    }

    internal static bool CanUseDesktopUser()
    {
        if (!IsAdministrator) return true;
        try { using var token = OpenStandardDesktopToken(); return !token.IsInvalid; }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { return false; }
    }

    internal static Process LaunchStandardWorker(string image, string arguments) =>
        LaunchStandardProcess(image, arguments, Environment.SystemDirectory, hidden: true);

    internal static Process LaunchStandardProcess(string image, string arguments, string workingDirectory, bool hidden = false)
    {
        using var token = OpenStandardDesktopToken();
        return LaunchStandardProcess(token, image, arguments, workingDirectory, hidden);
    }

    internal static Process LaunchStandardProcess(SafeAccessTokenHandle token, string image, string arguments,
        string workingDirectory, bool hidden = false)
    {
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        var commandLine = new StringBuilder($"\"{image}\" {arguments}");
        if (!CreateProcessWithTokenW(token, 0, image, commandLine, hidden ? 0x08000000u : 0, 0,
                workingDirectory, ref startup, out var info))
            throw new Win32Exception();
        using var process = new SafeProcessHandle(info.Process, ownsHandle: true);
        using var thread = new SafeWaitHandle(info.Thread, ownsHandle: true);
        var child = Process.GetProcessById(info.ProcessId);
        try { _ = child.SafeHandle; return child; }
        catch { child.Dispose(); throw; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        internal int Size;
        private nint Reserved, Desktop, Title;
        private int X, Y, XSize, YSize, XChars, YChars, Fill, Flags;
        private short Show, ReservedCount;
        private nint ReservedData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        internal nint Process, Thread;
        internal int ProcessId;
        private int ThreadId;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass, out int information,
        int length, out int returned);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(SafeAccessTokenHandle token, uint desiredAccess, nint attributes,
        int impersonation, int type, out SafeAccessTokenHandle primary);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessWithTokenW(SafeAccessTokenHandle token, uint logonFlags, string application,
        StringBuilder commandLine, uint creationFlags, nint environment, string workingDirectory,
        ref StartupInfo startup, out ProcessInfo process);
}
