using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services.ProcessMonitor;

internal static class ProcessNative
{
    internal const uint Query = 0x1000, Synchronize = 0x100000, TerminateRight = 1, Pending = 258;
    internal static readonly uint MemorySize = (uint)Marshal.SizeOf<MemoryCounters>();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct Entry
    {
        internal uint Size, Usage, Pid;
        internal nuint Heap;
        internal uint Module, Threads, Parent;
        internal int Priority;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Executable;

        internal static Entry New() => new() { Size = (uint)Marshal.SizeOf<Entry>(), Executable = "" };
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IoCounters
    {
        internal ulong Reads, Writes, Other, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryCounters
    {
        internal uint Size, Faults;
        internal nuint PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool, PeakNonPagedPool, NonPagedPool,
            PagefileUsage, PeakPagefileUsage, PrivateUsage;
    }

    internal static ProcessProtection Protection(SafeProcessHandle handle)
    {
        if (!IsProcessCritical(handle, out var critical)) return ProcessProtection.Unverified;
        if (critical) return ProcessProtection.Critical;
        if (!GetProcessInformation(handle, 7, out var level, sizeof(uint))) return ProcessProtection.Unverified;
        return level != 0xfffffffe ? ProcessProtection.Protected : ProcessProtection.Candidate;
    }

    internal static string? ImagePath(SafeProcessHandle handle)
    {
        var buffer = new char[512];
        var size = (uint)buffer.Length;
        if (QueryFullProcessImageName(handle, 0, buffer, ref size)) return new string(buffer, 0, (int)size);
        if (Marshal.GetLastWin32Error() != 122) return null;
        buffer = new char[32768];
        size = (uint)buffer.Length;
        return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
    }

    internal static (string? Owner, int? Session, bool? Elevated) Identity(SafeProcessHandle handle)
    {
        if (!OpenProcessToken(handle, 8, out var token)) return default;
        using (token)
        {
            try
            {
                using var identity = new WindowsIdentity(token.DangerousGetHandle());
                return (identity.User?.Value,
                    GetTokenInformation(token, 12, out var session, sizeof(int), out _) ? session : null,
                    GetTokenInformation(token, 20, out var elevated, sizeof(int), out _) ? elevated != 0 : null);
            }
            catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
            {
                return default;
            }
        }
    }

    internal static uint? Integrity(SafeProcessHandle handle)
    {
        if (!OpenProcessToken(handle, 8, out var token)) return null;
        using (token)
        {
            const int tokenIntegrityLevel = 25;
            GetTokenInformationBuffer(token, tokenIntegrityLevel, 0, 0, out var length);
            if (length < IntPtr.Size || length > 4096) return null;
            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (!GetTokenInformationBuffer(token, tokenIntegrityLevel, buffer, length, out _)) return null;
                var sid = Marshal.ReadIntPtr(buffer);
                // TOKEN_MANDATORY_LABEL points to a SID stored in the same returned buffer.
                var offset = sid.ToInt64() - buffer.ToInt64();
                if (offset < IntPtr.Size || offset > length - 12) return null;
                var count = Marshal.ReadByte(sid, 1);
                if (count == 0 || offset + 8 + 4 * count > length) return null;
                return unchecked((uint)Marshal.ReadInt32(sid, 8 + 4 * (count - 1)));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    internal static string? PackageDirectory(SafeProcessHandle handle)
    {
        // Read registration for the package identity attached to this exact process object.
        var name = new char[128];
        var size = (uint)name.Length;
        if (GetPackageFullName(handle, ref size, name) != 0 || size is < 2 or > 128) return null;
        var package = new string(name, 0, (int)size - 1);
        var path = new char[32768];
        size = (uint)path.Length;
        return GetPackagePathByFullName(package, ref size, path) == 0 && size is > 1 and <= 32768
            ? new string(path, 0, (int)size - 1) : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackageFullName(SafeProcessHandle process, ref uint size, [Out] char[] name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackagePathByFullName(string name, ref uint size, [Out] char[] path);

    internal static Dictionary<int, nint> GetWindows(CancellationToken token) => GetWindows(token, out _);

    internal static Dictionary<int, nint> GetWindows(CancellationToken token, out bool complete)
    {
        var windows = new Dictionary<int, nint>();
        complete = EnumWindows((window, _) =>
        {
            if (token.IsCancellationRequested) return false;
            if (IsWindowVisible(window) && GetWindow(window, 4) == 0 && WindowPid(window) is > 0 and var pid)
                windows.TryAdd(pid, window);
            return true;
        }, 0);
        if (!complete) windows.Clear();
        token.ThrowIfCancellationRequested();
        return windows;
    }

    internal static int WindowPid(nint window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return pid;
    }

    internal static bool RequestClose(nint window) => PostMessage(window, 0x10, 0, 0);

    [DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
    internal static extern SafeProcessHandle Open(uint rights, bool inherit, int pid);
    [DllImport("kernel32.dll")]
    internal static extern int GetActiveProcessorCount(ushort group);
    [DllImport("kernel32.dll", EntryPoint = "CreateToolhelp32Snapshot", SetLastError = true)]
    internal static extern SafeFileHandle Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true)]
    internal static extern bool First(SafeFileHandle snapshot, ref Entry entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true)]
    internal static extern bool Next(SafeFileHandle snapshot, ref Entry entry);
    [DllImport("kernel32.dll", EntryPoint = "GetProcessTimes", SetLastError = true)]
    internal static extern bool Times(SafeProcessHandle process, out long created, out long exited, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll", EntryPoint = "WaitForSingleObject", SetLastError = true)]
    internal static extern uint Wait(SafeProcessHandle process, uint ms);
    [DllImport("kernel32.dll", EntryPoint = "GetProcessIoCounters", SetLastError = true)]
    internal static extern bool Io(SafeProcessHandle process, out IoCounters counters);
    [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo", SetLastError = true)]
    internal static extern bool Memory(SafeProcessHandle process, out MemoryCounters counters, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetProcessHandleCount", SetLastError = true)]
    internal static extern bool Handles(SafeProcessHandle process, out uint count);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsProcessCritical(SafeProcessHandle process, [MarshalAs(UnmanagedType.Bool)] out bool critical);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessInformation(SafeProcessHandle process, int info, out uint protection, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] name, ref uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool IsProcessInJob(SafeProcessHandle process, nint job, [MarshalAs(UnmanagedType.Bool)] out bool inJob);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool TerminateProcess(SafeProcessHandle process, uint code);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint rights, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, out int value, int size, out int needed);

    [DllImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)]
    private static extern bool GetTokenInformationBuffer(SafeAccessTokenHandle token, int kind, nint value, int size, out int needed);

    private delegate bool EnumWindow(nint window, nint value);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindow callback, nint value);
    [DllImport("user32.dll")]
    internal static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll", EntryPoint = "IsHungAppWindow")]
    internal static extern bool IsHung(nint window);
    [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
