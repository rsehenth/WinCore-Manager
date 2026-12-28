using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;

namespace WinCoreManager.Services;

internal static partial class WinGetNative
{
    private const int BasicAccountingInformation = 1;
    private const int AssociateCompletionPortInformation = 7;
    private const int ExtendedLimitInformation = 9;
    private const uint BreakawayOk = 0x800;
    private const uint JobMessageNewProcess = 6;
    private const uint CancelledExitCode = 1223;

    internal static SafeFileHandle? TryCreateJob(SafeProcessHandle root, List<string> diagnostics,
        out SafeFileHandle? notifications)
    {
        var job = CreateJob(diagnostics, out notifications);
        if (job is null || AssignProcessToJobObject(job, root) != 0) return job;

        var assignError = Marshal.GetLastPInvokeError();
        diagnostics.Add(LocalizationService.Source("UpdateOperation.JobUnavailable", assignError));
        notifications?.Dispose();
        notifications = null;
        job.Dispose();
        return null;
    }

    private static SafeFileHandle? CreateJob(List<string> diagnostics, out SafeFileHandle? notifications)
    {
        notifications = null;
        var job = CreateJobObject(0, 0);
        // No kill-on-close. Allow installers that explicitly request breakaway to leave the job.
        var limits = new ExtendedLimits { Basic = new BasicLimits { Flags = BreakawayOk } };
        if (job.IsInvalid ||
            SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()) == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            diagnostics.Add(LocalizationService.Source("UpdateOperation.JobUnavailable", error));
            job.Dispose();
            return null;
        }

        // Kernel NEW_PROCESS events capture short-lived job children before they exit and leave breakaway orphans.
        var port = CreateIoCompletionPort(new nint(-1), 0, 0, 1);
        if (!port.IsInvalid)
        {
            var assoc = new AssociateCompletionPort { CompletionKey = 1, CompletionPort = port.DangerousGetHandle() };
            if (SetJobCompletionPort(job, AssociateCompletionPortInformation, ref assoc, (uint)Marshal.SizeOf<AssociateCompletionPort>()) != 0)
                notifications = port;
            else
                port.Dispose();
        }
        else
        {
            port.Dispose();
        }

        return job;
    }

    internal static IReadOnlyList<WinGetProcessIdentity> DrainNewJobMembers(SafeFileHandle? notifications, WinGetProcessIdentity root)
    {
        if (notifications is null || notifications.IsInvalid || notifications.IsClosed) return [];
        List<WinGetProcessIdentity>? found = null;
        for (var i = 0; i < 64; i++)
        {
            if (GetQueuedCompletionStatus(notifications, out var message, out _, out var overlapped, 0) == 0)
                break;
            if (message != JobMessageNewProcess) continue;
            var pid = (uint)overlapped.ToInt64();
            if (pid == 0 || pid == root.Pid || ReadIdentity(pid) is not { } identity || identity.Created < root.Created)
                continue;
            found ??= [];
            found.Add(identity);
        }
        return found ?? (IReadOnlyList<WinGetProcessIdentity>)[];
    }

    internal static uint ActiveProcesses(SafeFileHandle job)
    {
        if (QueryInformationJobObject(job, BasicAccountingInformation, out var info, (uint)Marshal.SizeOf<Accounting>(), 0) == 0)
            throw new Win32Exception();
        return info.ActiveProcesses;
    }

    internal static IReadOnlyList<WinGetProcessIdentity>? ReadActiveJobMembers(SafeFileHandle job, uint count)
    {
        if (count is 0 or > 512) return null;
        var length = 8 + (int)count * IntPtr.Size;
        var list = Marshal.AllocHGlobal(length);
        try
        {
            if (QueryJobProcessList(job, 3, list, (uint)length, 0) == 0 ||
                Marshal.ReadInt32(list, 4) != count) return null;
            var identities = new List<WinGetProcessIdentity>((int)count);
            for (var index = 0; index < count; index++)
            {
                var pid = (uint)Marshal.ReadIntPtr(list, 8 + index * IntPtr.Size).ToInt64();
                using var process = new SafeProcessHandle(OpenProcess(0x1000, 0, pid), ownsHandle: true);
                if (pid == 0 || process.IsInvalid || !IsMember(process, job) || CaptureIdentity(process, pid) is not { } identity)
                    return null;
                identities.Add(identity);
            }
            return identities;
        }
        finally { Marshal.FreeHGlobal(list); }
    }

    internal static bool IsMember(SafeProcessHandle process, SafeFileHandle job) =>
        IsProcessInJob(process, job, out var result) != 0 && result != 0;

    internal static WinGetProcessIdentity? CaptureIdentity(SafeProcessHandle process, uint pid) =>
        GetProcessTimes(process, out var created, out _, out _, out _) != 0 && created > 0
            ? new WinGetProcessIdentity(pid, created) : null;

    // Parentage is positive evidence only. A service or broker can start work with a different parent.
    internal static IEnumerable<WinGetProcessIdentity> FindDescendants(WinGetProcessIdentity root,
        IEnumerable<WinGetProcessIdentity> known)
    {
        using var snapshot = CreateToolhelp32Snapshot(2, 0);
        var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
        if (snapshot.IsInvalid || Process32First(snapshot, ref entry) == 0) return [];
        var parents = new Dictionary<uint, List<uint>>();
        do
        {
            if (!parents.TryGetValue(entry.Parent, out var list)) parents.Add(entry.Parent, list = []);
            list.Add(entry.Pid);
        } while (Process32Next(snapshot, ref entry) != 0);

        var queue = new Queue<WinGetProcessIdentity>(known.Prepend(root));
        var seen = new HashSet<uint>(queue.Select(process => process.Pid));
        var found = new List<WinGetProcessIdentity>();
        while (queue.TryDequeue(out var parent))
        {
            // A departed parent may still have surviving children. A reused PID cannot identify them.
            var liveParent = ReadIdentity(parent.Pid);
            if (liveParent is not null && liveParent != parent) continue;
            if (!parents.TryGetValue(parent.Pid, out var children)) continue;
            foreach (var child in children)
            {
                if (!seen.Add(child) || ReadIdentity(child) is not { } identity || identity.Created < parent.Created)
                    continue;
                found.Add(identity);
                queue.Enqueue(identity);
            }
        }
        return found;
    }

    private static WinGetProcessIdentity? ReadIdentity(uint pid)
    {
        using var handle = new SafeProcessHandle(OpenProcess(0x1000, 0, pid), ownsHandle: true);
        return handle.IsInvalid ? null : CaptureIdentity(handle, pid);
    }

    // For reopening only. A persisted PID can never authorize termination.
    internal static bool OriginalProcessMayStillBeActive(WinGetProcessIdentity identity, out int nativeError)
    {
        nativeError = 0;
        if (identity.Pid == 0 || identity.Created <= 0) return true;
        const uint queryAndSynchronize = 0x00101000;
        var raw = OpenProcess(queryAndSynchronize, 0, identity.Pid);
        var error = Marshal.GetLastPInvokeError();
        if (raw == 0)
        {
            if (error == 87) return false; // No process with this PID.
            if (error == 5)
            {
                // Cross-elevation observation: a standard-user observer cannot request SYNCHRONIZE on an
                // elevated process, but PROCESS_QUERY_LIMITED_INFORMATION still lets us verify creation
                // time and exit code (STILL_ACTIVE == 259) without loosening any privilege boundary.
                var limitedRaw = OpenProcess(0x1000, 0, identity.Pid);
                var limitedError = Marshal.GetLastPInvokeError();
                if (limitedRaw == 0)
                {
                    if (limitedError == 87) return false;
                    nativeError = limitedError;
                    return true;
                }
                using var limited = new SafeProcessHandle(limitedRaw, ownsHandle: true);
                if (GetProcessTimes(limited, out var limitedCreated, out _, out _, out _) == 0)
                {
                    nativeError = Marshal.GetLastPInvokeError();
                    return true;
                }
                if (limitedCreated != identity.Created) return false;
                if (!GetExitCodeProcess(limited, out var code))
                {
                    nativeError = Marshal.GetLastPInvokeError();
                    return true;
                }
                return code == 259; // STILL_ACTIVE
            }
            nativeError = error;
            return true;
        }
        using var process = new SafeProcessHandle(raw, ownsHandle: true);
        if (GetProcessTimes(process, out var created, out _, out _, out _) == 0)
        {
            nativeError = Marshal.GetLastPInvokeError();
            return true;
        }
        if (created != identity.Created) return false;
        var state = WaitForSingleObject(process, 0);
        if (state == uint.MaxValue) nativeError = Marshal.GetLastPInvokeError();
        return state != 0;
    }

    internal static bool IsInstallerOrUnverified(WinGetProcessIdentity identity) =>
        IsLikelyInstallerProcess(identity, out _);

    internal static bool IsWindowsInstallerClientOrUnverified(WinGetProcessIdentity identity) =>
        ReadOriginalImage(identity) is not { } image || Path.GetFileNameWithoutExtension(image).ToUpperInvariant()
            is "MSIEXEC" or "WINGET" or "WINGETSERVER" or "APPINSTALLERCLI" or "WINDOWSPACKAGEMANAGERSERVER";

    internal static bool IsLikelyInstallerProcess(WinGetProcessIdentity identity, out string? imagePath)
    {
        imagePath = ReadOriginalImage(identity);
        if (imagePath is null) return true;
        return IsLikelyInstallerImage(imagePath);
    }

    internal static bool IsLikelyInstallerImage(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath)) return true;
        var fileName = Path.GetFileNameWithoutExtension(imagePath).ToUpperInvariant();
        if (fileName is "MSIEXEC" or "WINGET" or "WINGETSERVER" or "APPINSTALLERCLI"
            or "WINDOWSPACKAGEMANAGERSERVER" or "DISM" or "WUSA" or "TRUSTEDINSTALLER"
            or "TIWORKER" or "PKGMGR" or "SETUP" or "INSTALL" or "INSTALLER" or "BOOTSTRAPPER"
            or "MAINTENANCESERVICE_INSTALLER" or "CMD" or "POWERSHELL" or "PWSH"
            or "WSCRIPT" or "CSCRIPT" or "MSHTA" or "RUNDLL32" or "REGSVR32")
            return true;
        if (fileName.StartsWith("UNINS", StringComparison.Ordinal) ||
            fileName.StartsWith("_IU", StringComparison.Ordinal) ||
            fileName.StartsWith("SETUP", StringComparison.Ordinal) && fileName.Contains("INSTALL", StringComparison.Ordinal) ||
            fileName.EndsWith("SETUP", StringComparison.Ordinal) ||
            fileName.EndsWith("INSTALLER", StringComparison.Ordinal))
            return true;

        var full = imagePath.Replace('/', '\\');
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\');
        var userTemp = Path.GetTempPath().TrimEnd('\\');
        if (!string.IsNullOrEmpty(userTemp) && IsUnderDirectory(full, userTemp)) return true;
        if (!string.IsNullOrEmpty(windowsDir) &&
            (IsUnderDirectory(full, Path.Combine(windowsDir, "Temp")) ||
             IsUnderDirectory(full, Path.Combine(windowsDir, "Installer")) ||
             IsUnderDirectory(full, Path.Combine(windowsDir, "System32")) ||
             IsUnderDirectory(full, Path.Combine(windowsDir, "SysWOW64"))))
            return true;
        if (!string.IsNullOrEmpty(localAppData) &&
            (IsUnderDirectory(full, Path.Combine(localAppData, "Temp")) ||
             full.Contains(@"\Packages\Microsoft.DesktopAppInstaller", StringComparison.OrdinalIgnoreCase) &&
             full.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    private static bool IsUnderDirectory(string filePath, string directory) =>
        filePath.StartsWith(directory + "\\", StringComparison.OrdinalIgnoreCase);

    internal static SafeProcessHandle OpenProcessForObservation(uint pid) =>
        new(OpenProcess(0x00101000, 0, pid), ownsHandle: true); // Query limited information and synchronize.

    internal static string? ReadOriginalImage(WinGetProcessIdentity identity)
    {
        using var process = new SafeProcessHandle(OpenProcess(0x1000, 0, identity.Pid), ownsHandle: true);
        if (process.IsInvalid || CaptureIdentity(process, identity.Pid) != identity) return null;
        var buffer = new StringBuilder(32_768);
        var length = (uint)buffer.Capacity;
        return QueryFullProcessImageNameW(process, 0, buffer, ref length) ? buffer.ToString() : null;
    }

    internal static bool IsSystemConsoleHost(WinGetProcessIdentity identity) =>
        string.Equals(ReadOriginalImage(identity), Path.Combine(Environment.SystemDirectory, "conhost.exe"),
            StringComparison.OrdinalIgnoreCase);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder path, ref uint length);

    // Documented Windows Installer signal: the service holds this mutex while a transaction executes.
    // It also covers MSI work started by brokers outside the supervised tree. Unknown states count as busy.
    internal const string WindowsInstallerMutex = @"Global\_MSIExecute";
    // Tests point this at a private name so an installation running on the build machine cannot hold their queues.
    internal static string InstallerMutexName = WindowsInstallerMutex;

    internal static bool WindowsInstallerBusy(string? name = null)
    {
        try
        {
            if (!Mutex.TryOpenExisting(name ?? InstallerMutexName, out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        { return true; }
    }

    internal static void Terminate(SafeFileHandle job)
    {
        if (TerminateJobObject(job, CancelledExitCode) == 0) throw new Win32Exception();
    }

    internal static void TerminateRoot(SafeProcessHandle process)
    {
        if (TerminateProcess(process, CancelledExitCode) == 0) throw new Win32Exception();
    }

    internal static int ReadAvailable(SafeFileHandle pipe, byte[] buffer)
    {
        // This handle has exactly one consumer. Read only bytes already reported available.
        if (PeekNamedPipe(pipe, 0, 0, 0, out var available, 0) == 0)
            return PipeError();
        if (available == 0) return 0;

        return ReadFile(pipe, buffer, Math.Min(available, (uint)buffer.Length), out var count, 0) != 0
            ? (int)count : PipeError();

        static int PipeError()
        {
            var code = Marshal.GetLastPInvokeError();
            return code is 109 or 232 or 233 ? -1 : throw new Win32Exception(code);
        }
    }

    internal static bool HasExited(SafeProcessHandle process, out int exitCode)
    {
        if (WaitForSingleObject(process, 0) == 0 && GetExitCodeProcess(process, out var code))
        {
            exitCode = unchecked((int)code);
            return true;
        }
        exitCode = -1;
        return false;
    }

    internal static async Task WaitForExitAsync(SafeProcessHandle process, CancellationToken token)
    {
        if (HasExited(process, out _)) return;
        token.ThrowIfCancellationRequested();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var waitHandle = new ProcessWaitHandle(process);
        var registered = ThreadPool.RegisterWaitForSingleObject(
            waitHandle,
            static (state, _) => ((TaskCompletionSource)state!).TrySetResult(),
            tcs,
            Timeout.Infinite,
            executeOnlyOnce: true);
        try
        {
            using var cancel = token.Register(
                static state =>
                {
                    var (completion, ct) = ((TaskCompletionSource, CancellationToken))state!;
                    completion.TrySetCanceled(ct);
                },
                (tcs, token));
            await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            registered.Unregister(null);
        }
    }

    private sealed class ProcessWaitHandle : WaitHandle
    {
        private readonly SafeProcessHandle _process;
        private bool _added;

        internal ProcessWaitHandle(SafeProcessHandle process)
        {
            _process = process;
            process.DangerousAddRef(ref _added);
            SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), ownsHandle: false);
        }

        protected override void Dispose(bool disposing)
        {
            try { base.Dispose(disposing); }
            finally
            {
                if (_added)
                {
                    _added = false;
                    _process.DangerousRelease();
                }
            }
        }
    }

    internal static bool TryStartPseudoConsole(ProcessStartInfo startInfo, out SafeProcessHandle? processHandle,
        out int processId, out SafeFileHandle? outputRead, out WinGetPseudoConsole? session)
    {
        processHandle = null;
        processId = 0;
        outputRead = null;
        session = null;

        SafeFileHandle? inRead = null, inWrite = null, outRead = null, outWrite = null;
        nint console = 0;
        var attrList = nint.Zero;
        try
        {
            if (!CreatePipe(out inRead, out inWrite, 0, 0) || !CreatePipe(out outRead, out outWrite, 0, 0))
            {
                inRead?.Dispose(); inWrite?.Dispose(); outRead?.Dispose(); outWrite?.Dispose();
                return false;
            }

            if (CreatePseudoConsole(new Coord(240, 30), inRead, outWrite, 0, out console) != 0)
            {
                inRead.Dispose(); inWrite.Dispose(); outRead.Dispose(); outWrite.Dispose();
                return false;
            }
            inRead.Dispose(); inRead = null;
            outWrite.Dispose(); outWrite = null;

            var attrSize = nint.Zero;
            InitializeProcThreadAttributeList(0, 1, 0, ref attrSize);
            if (attrSize <= 0)
            {
                ClosePseudoConsole(console); inWrite.Dispose(); outRead.Dispose();
                return false;
            }

            attrList = Marshal.AllocHGlobal(attrSize);
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize) ||
                !UpdateProcThreadAttribute(attrList, 0, (nint)0x00020016, console, (nint)nint.Size, 0, 0))
            {
                Marshal.FreeHGlobal(attrList);
                ClosePseudoConsole(console); inWrite.Dispose(); outRead.Dispose();
                return false;
            }

            var startup = new StartupInfoEx
            {
                StartupInfo = new StartupInfo
                {
                    Size = Marshal.SizeOf<StartupInfoEx>(),
                    Flags = 0x00000100, // STARTF_USESTDHANDLES with null handles binds std handles to ConPTY instead of inheriting the parent's pipes.
                },
                AttributeList = attrList,
            };
            var commandLine = new StringBuilder(BuildCommandLine(startInfo));
            var workingDirectory = string.IsNullOrEmpty(startInfo.WorkingDirectory) ? null : startInfo.WorkingDirectory;
            // EXTENDED_STARTUPINFO_PRESENT (0x00080000) | CREATE_SUSPENDED (0x00000004)
            const uint flags = 0x00080000 | 0x00000004;
            var ok = CreateProcessW(startInfo.FileName, commandLine, 0, 0, false, flags, 0, workingDirectory, ref startup, out var info);
            var error = ok ? 0 : Marshal.GetLastPInvokeError();
            DeleteProcThreadAttributeList(attrList);
            Marshal.FreeHGlobal(attrList);
            attrList = nint.Zero;

            if (!ok)
            {
                ClosePseudoConsole(console);
                inWrite.Dispose();
                outRead.Dispose();
                throw new Win32Exception(error);
            }

            processHandle = new SafeProcessHandle(info.Process, ownsHandle: true);
            processId = (int)info.ProcessId;
            outputRead = outRead;
            session = new WinGetPseudoConsole(console, inWrite, outRead, info.Thread);
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            if (attrList != nint.Zero) { DeleteProcThreadAttributeList(attrList); Marshal.FreeHGlobal(attrList); }
            if (console != 0) ClosePseudoConsole(console);
            inRead?.Dispose(); inWrite?.Dispose(); outRead?.Dispose(); outWrite?.Dispose();
            return false;
        }
    }

    private static string BuildCommandLine(ProcessStartInfo startInfo)
    {
        var command = new StringBuilder();
        AppendQuoted(command, startInfo.FileName);
        if (startInfo.ArgumentList.Count > 0)
        {
            foreach (var argument in startInfo.ArgumentList)
            {
                command.Append(' ');
                AppendQuoted(command, argument);
            }
        }
        else if (!string.IsNullOrEmpty(startInfo.Arguments))
        {
            command.Append(' ').Append(startInfo.Arguments);
        }
        return command.ToString();
    }

    private static void AppendQuoted(StringBuilder target, string argument)
    {
        if (argument.Length > 0 && !argument.Any(ch => char.IsWhiteSpace(ch) || ch == '"'))
        {
            target.Append(argument);
            return;
        }
        target.Append('"');
        var backslashes = 0;
        foreach (var ch in argument)
        {
            if (ch == '\\') { backslashes++; continue; }
            if (ch == '"')
            {
                target.Append('\\', backslashes * 2 + 1).Append('"');
                backslashes = 0;
                continue;
            }
            if (backslashes > 0) { target.Append('\\', backslashes); backslashes = 0; }
            target.Append(ch);
        }
        if (backslashes > 0) target.Append('\\', backslashes * 2);
        target.Append('"');
    }

    internal sealed class WinGetPseudoConsole : IDisposable
    {
        private readonly SafeFileHandle _inputWrite;
        private readonly SafeFileHandle _outputRead;
        private nint _console;
        private nint _thread;
        private int _closeRequested;
        private Task? _closeTask;

        internal WinGetPseudoConsole(nint console, SafeFileHandle inputWrite, SafeFileHandle outputRead, nint thread)
        {
            _console = console;
            _inputWrite = inputWrite;
            _outputRead = outputRead;
            _thread = thread;
        }

        internal void Resume()
        {
            var thread = Interlocked.Exchange(ref _thread, 0);
            if (thread == 0) return;
            _ = ResumeThread(thread);
            _ = CloseHandle(thread);
        }

        internal void BeginClose()
        {
            if (Interlocked.Exchange(ref _closeRequested, 1) == 0)
                _closeTask = Task.Run(CloseConsole);
        }

        private void CloseConsole()
        {
            var console = Interlocked.Exchange(ref _console, 0);
            if (console != 0) ClosePseudoConsole(console);
            _inputWrite.Dispose();
        }

        public void Dispose()
        {
            Resume();
            // Always close the read pipe before awaiting ClosePseudoConsole so conhost never blocks on a full buffer.
            _outputRead.Dispose();
            BeginClose();
            try { _closeTask?.Wait(1000); }
            catch (AggregateException) { }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Coord(short x, short y)
    {
        public readonly short X = x;
        public readonly short Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public nint AttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XChars, YChars, FillAttribute, Flags;
        public short ShowWindow, ReservedSize;
        public nint ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTime, PerJobUserTime;
        public uint Flags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AssociateCompletionPort
    {
        public nint CompletionKey;
        public nint CompletionPort;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Accounting
    {
        public long TotalUserTime, TotalKernelTime, PeriodUserTime, PeriodKernelTime;
        public uint TotalPageFaults, TotalProcesses, ActiveProcesses, TerminatedProcesses;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct ProcessEntry
    {
        public uint Size, Usage, Pid;
        public nuint DefaultHeap;
        public uint Module, Threads, Parent;
        public int Priority;
        public uint Flags;
        public fixed char Name[260];
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint pid);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true)]
    private static partial int Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true)]
    private static partial int Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    private static partial SafeFileHandle CreateJobObject(nint attributes, nint name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int SetInformationJobObject(SafeFileHandle job, int kind, ref ExtendedLimits limits, uint length);

    [LibraryImport("kernel32.dll", EntryPoint = "SetInformationJobObject", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SetJobCompletionPort(SafeFileHandle job, int kind, ref AssociateCompletionPort port, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeFileHandle CreateIoCompletionPort(nint fileHandle, nint existingCompletionPort, nuint completionKey, uint concurrentThreads);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int GetQueuedCompletionStatus(SafeFileHandle completionPort, out uint bytesTransferred, out nuint completionKey, out nint overlapped, uint milliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int QueryInformationJobObject(SafeFileHandle job, int kind, out Accounting info, uint length, nint returned);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryInformationJobObject", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int QueryJobProcessList(SafeFileHandle job, int kind, nint info, uint length, nint returned);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int IsProcessInJob(SafeProcessHandle process, SafeFileHandle job, out int result);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int TerminateJobObject(SafeFileHandle job, uint code);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int TerminateProcess(SafeProcessHandle process, uint code);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial uint GetProcessId(SafeProcessHandle process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, int inherit, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int PeekNamedPipe(SafeFileHandle pipe, nint buffer, uint size, nint bytesRead, out uint available, nint left);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int ReadFile(SafeFileHandle pipe, [Out] byte[] buffer, uint size, out uint read, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreatePipe(out SafeFileHandle readPipe, out SafeFileHandle writePipe, nint securityAttributes, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int CreatePseudoConsole(Coord size, SafeFileHandle input, SafeFileHandle output, uint flags, out nint console);

    [LibraryImport("kernel32.dll")]
    private static partial void ClosePseudoConsole(nint console);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InitializeProcThreadAttributeList(nint attributeList, int attributeCount, uint flags, ref nint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateProcThreadAttribute(nint attributeList, uint flags, nint attribute, nint value, nint size, nint previousValue, nint returnSize);

    [LibraryImport("kernel32.dll")]
    private static partial void DeleteProcThreadAttributeList(nint attributeList);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string applicationName, StringBuilder commandLine, nint processAttributes, nint threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint creationFlags, nint environment, string? currentDirectory,
        ref StartupInfoEx startupInfo, out ProcessInfo processInfo);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint ResumeThread(nint thread);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);
}
