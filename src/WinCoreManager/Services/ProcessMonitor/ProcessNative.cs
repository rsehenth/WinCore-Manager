using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services.ProcessMonitor;

internal static class ProcessNative
{
    internal const uint Query = 0x1000, Synchronize = 0x100000, TerminateRight = 1, Pending = 258;
    internal const int ErrorBadLength = 24, ErrorInvalidParameter = 87;
    internal static readonly uint MemorySize = (uint)Marshal.SizeOf<MemoryCounters>();
    internal static readonly uint MemoryEx2Size = (uint)Marshal.SizeOf<MemoryCountersEx2>();
    private static readonly int SystemProcessInfoSize = Marshal.SizeOf<SystemProcessInfo>();
    private const int SystemProcessInformationClass = 5;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private const int MaxSystemProcessInfoBuffer = 64 * 1024 * 1024;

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

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryCountersEx2
    {
        internal uint Size, Faults;
        internal nuint PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool, PeakNonPagedPool, NonPagedPool,
            PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSet;
        internal ulong SharedCommitUsage;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        internal ushort Length, MaximumLength;
        internal nint Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemProcessInfo
    {
        internal uint NextEntryOffset, NumberOfThreads;
        internal ulong WorkingSetPrivateSize;
        internal uint HardFaultCount, NumberOfThreadsHighWatermark;
        internal ulong CycleTime;
        internal long CreateTime, UserTime, KernelTime;
        internal UnicodeString ImageName;
        internal int BasePriority;
        internal nint UniqueProcessId, InheritedFromUniqueProcessId;
        internal uint HandleCount, SessionId;
        internal nuint UniqueProcessKey, PeakVirtualSize, VirtualSize;
        internal uint PageFaultCount;
        internal nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivatePageCount;
    }

    internal readonly record struct ProcessMemoryReading(ulong? PrivateWorkingSet, ulong? WorkingSet, ulong? PrivateBytes);

    internal static ProcessMemoryReading ReadMemory(SafeProcessHandle handle, int pid, long created,
        Func<IReadOnlyDictionary<ProcessIdentity, ulong>?>? fallbackPrivateWorkingSets = null) =>
        ResolveMemory(
            TryReadMemoryEx2: (out MemoryCountersEx2 ex2, out int error) =>
            {
                ex2 = new MemoryCountersEx2 { Size = MemoryEx2Size };
                var ok = MemoryEx2(handle, ref ex2, MemoryEx2Size);
                error = ok ? 0 : Marshal.GetLastWin32Error();
                return ok;
            },
            TryReadMemoryEx: (out MemoryCounters ex) => Memory(handle, out ex, MemorySize),
            pid, created, fallbackPrivateWorkingSets);

    internal delegate bool ReadMemoryEx2Callback(out MemoryCountersEx2 counters, out int error);
    internal delegate bool ReadMemoryExCallback(out MemoryCounters counters);

    internal static ProcessMemoryReading ResolveMemory(ReadMemoryEx2Callback TryReadMemoryEx2,
        ReadMemoryExCallback TryReadMemoryEx, int pid, long created,
        Func<IReadOnlyDictionary<ProcessIdentity, ulong>?>? fallbackPrivateWorkingSets)
    {
        if (TryReadMemoryEx2(out var ex2, out var error))
        {
            ulong? privateWs = ex2.Size >= MemoryEx2Size
                ? ex2.PrivateWorkingSet
                : LookupFallbackPrivateWorkingSet(pid, created, fallbackPrivateWorkingSets);
            return new(privateWs, ex2.WorkingSet, ex2.PrivateUsage);
        }
        if (error is ErrorBadLength or ErrorInvalidParameter && TryReadMemoryEx(out var ex))
        {
            var privateWs = LookupFallbackPrivateWorkingSet(pid, created, fallbackPrivateWorkingSets);
            return new(privateWs, ex.WorkingSet, ex.PrivateUsage);
        }
        return default;
    }

    private static ulong? LookupFallbackPrivateWorkingSet(int pid, long created,
        Func<IReadOnlyDictionary<ProcessIdentity, ulong>?>? fallbackPrivateWorkingSets)
    {
        var id = new ProcessIdentity(pid, created);
        return id.Verified && fallbackPrivateWorkingSets?.Invoke() is { } map && map.TryGetValue(id, out var value)
            ? value : null;
    }

    /// <summary>
    /// Fallback for Windows 10 builds prior to the September 2023 update where PROCESS_MEMORY_COUNTERS_EX2 is unavailable.
    /// Matches entries strictly by (PID, CreateTime) so PID reuse cannot attach a reading to another process.
    /// </summary>
    internal static IReadOnlyDictionary<ProcessIdentity, ulong>? ReadPrivateWorkingSetsFallback()
    {
        var size = 512 * 1024;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            int status;
            int returned;
            while ((status = NtQuerySystemInformation(SystemProcessInformationClass, buffer, size, out returned)) == StatusInfoLengthMismatch)
            {
                var next = Math.Max(returned + 65536, size * 2);
                if (next <= size || next > MaxSystemProcessInfoBuffer) return null;
                Marshal.FreeHGlobal(buffer);
                buffer = 0;
                size = next;
                buffer = Marshal.AllocHGlobal(size);
            }
            if (status != 0) return null;
            var limit = returned > 0 ? Math.Min(returned, size) : size;
            var map = new Dictionary<ProcessIdentity, ulong>();
            var offset = 0;
            for (var count = 0; count < WindowsProcessInventory.MaximumEntries && offset >= 0 && offset + SystemProcessInfoSize <= limit; count++)
            {
                var info = Marshal.PtrToStructure<SystemProcessInfo>(buffer + offset);
                var pid = (int)info.UniqueProcessId;
                if (pid > 0 && info.CreateTime > 0)
                    map[new ProcessIdentity(pid, info.CreateTime)] = info.WorkingSetPrivateSize;
                if (info.NextEntryOffset == 0 || info.NextEntryOffset > (uint)(limit - offset)) break;
                offset += (int)info.NextEntryOffset;
            }
            return map;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            if (buffer != 0) Marshal.FreeHGlobal(buffer);
        }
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
        var buffer = ArrayPool<char>.Shared.Rent(512);
        try
        {
            var size = (uint)buffer.Length;
            if (QueryFullProcessImageName(handle, 0, buffer, ref size)) return new string(buffer, 0, (int)size);
            if (Marshal.GetLastWin32Error() != 122) return null;
        }
        finally { ArrayPool<char>.Shared.Return(buffer); }

        var large = ArrayPool<char>.Shared.Rent(32768);
        try
        {
            var size = (uint)large.Length;
            return QueryFullProcessImageName(handle, 0, large, ref size) ? new string(large, 0, (int)size) : null;
        }
        finally { ArrayPool<char>.Shared.Return(large); }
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
        var name = ArrayPool<char>.Shared.Rent(128);
        string package;
        try
        {
            var size = (uint)name.Length;
            if (GetPackageFullName(handle, ref size, name) != 0 || size is < 2 or > 128) return null;
            package = new string(name, 0, (int)size - 1);
        }
        finally { ArrayPool<char>.Shared.Return(name); }

        var path = ArrayPool<char>.Shared.Rent(32768);
        try
        {
            var size = (uint)path.Length;
            return GetPackagePathByFullName(package, ref size, path) == 0 && size is > 1 and <= 32768
                ? new string(path, 0, (int)size - 1) : null;
        }
        finally { ArrayPool<char>.Shared.Return(path); }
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
    [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo", SetLastError = true)]
    internal static extern bool MemoryEx2(SafeProcessHandle process, ref MemoryCountersEx2 counters, uint size);
    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int systemInformationClass, nint systemInformation, int systemInformationLength, out int returnLength);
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
    internal static extern uint GetPriorityClass(SafeProcessHandle process);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool SetPriorityClass(SafeProcessHandle process, uint priority);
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
