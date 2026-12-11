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
    // Install the Job at creation. A short-lived root can exit during receipt I/O, but all of its
    // in-job descendants are accounted for from the first instruction, even if the observer exits.
    internal static unsafe WinGetPipedProcess? TryStartInJob(ProcessStartInfo startInfo, List<string> diagnostics)
    {
        const int handleListAttribute = 0x00020002, jobListAttribute = 0x0002000D;
        const uint extendedStartupInfo = 0x00080000, noWindow = 0x08000000, unicodeEnvironment = 0x00000400;

        var job = CreateJob(diagnostics, out var notifications);
        if (job is null) return null;

        SafeFileHandle? outputRead = null, errorRead = null;
        var transferred = false;
        try
        {
            using var inputRead = OpenChildPipe(readableByChild: true, out var inputWrite);
            using (inputWrite) { } // EOF is available immediately. The Job is installed by CreateProcessW.
            using var outputWrite = OpenChildPipe(readableByChild: false, out outputRead);
            using var errorWrite = OpenChildPipe(readableByChild: false, out errorRead);

            var size = nint.Zero;
            _ = InitializeProcThreadAttributeList(0, 2, 0, ref size);
            if (size <= 0) throw new Win32Exception(Marshal.GetLastPInvokeError());

            var attributes = Marshal.AllocHGlobal(size);
            var initialized = false;
            try
            {
                initialized = InitializeProcThreadAttributeList(attributes, 2, 0, ref size);
                if (!initialized) throw new Win32Exception(Marshal.GetLastPInvokeError());
                var childHandles = stackalloc nint[3]
                {
                    inputRead.DangerousGetHandle(), outputWrite.DangerousGetHandle(), errorWrite.DangerousGetHandle(),
                };
                if (!UpdateProcThreadAttribute(attributes, 0, handleListAttribute, (nint)childHandles, 3 * nint.Size, 0, 0))
                    throw new Win32Exception(Marshal.GetLastPInvokeError());

                var jobHandle = job.DangerousGetHandle();
                if (!UpdateProcThreadAttribute(attributes, 0, jobListAttribute, (nint)(&jobHandle), nint.Size, 0, 0))
                    return JobUnavailable(Marshal.GetLastPInvokeError());

                var startup = new StartupInfoEx
                {
                    StartupInfo = new StartupInfo
                    {
                        Size = Marshal.SizeOf<StartupInfoEx>(),
                        Flags = 0x100, // STARTF_USESTDHANDLES
                        Input = childHandles[0],
                        Output = childHandles[1],
                        Error = childHandles[2],
                    },
                    AttributeList = attributes,
                };
                var commandLine = new StringBuilder(BuildCommandLine(startInfo));
                var workingDirectory = string.IsNullOrEmpty(startInfo.WorkingDirectory) ? null : startInfo.WorkingDirectory;
                var environment = string.Concat(startInfo.Environment.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(pair => $"{pair.Key}={pair.Value}\0")) + "\0\0";
                ProcessInfo info;
                fixed (char* environmentBlock = environment)
                {
                    if (!CreateProcessW(startInfo.FileName, commandLine, 0, 0, true, extendedStartupInfo | noWindow | unicodeEnvironment,
                        (nint)environmentBlock, workingDirectory, ref startup, out info))
                    {
                        var error = Marshal.GetLastPInvokeError();
                        // Nested jobs can be refused by system policy. Creation failed, so the caller may
                        // use the existing fallback, which still requires proof from a real Job.
                        if (error is 5 or 50 or 87) return JobUnavailable(error);
                        throw new Win32Exception(error);
                    }
                }

                using var thread = new SafeFileHandle(info.Thread, ownsHandle: true);
                var process = new SafeProcessHandle(info.Process, ownsHandle: true);
                var started = new WinGetPipedProcess(process, (int)info.ProcessId, job, notifications, outputRead, errorRead);
                transferred = true;
                return started;
            }
            finally
            {
                if (initialized) DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
            }
        }
        finally
        {
            if (!transferred)
            {
                errorRead?.Dispose();
                outputRead?.Dispose();
                notifications?.Dispose();
                job.Dispose();
            }
        }

        WinGetPipedProcess? JobUnavailable(int error)
        {
            diagnostics.Add(LocalizationService.Source("UpdateOperation.JobUnavailable", error));
            return null;
        }
    }

    private static SafeFileHandle OpenChildPipe(bool readableByChild, out SafeFileHandle parent)
    {
        if (!CreatePipe(out var read, out var write, 0, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        var child = readableByChild ? read : write;
        parent = readableByChild ? write : read;
        if (SetHandleInformation(child, 1, 1) != 0) return child;
        var error = Marshal.GetLastPInvokeError();
        child.Dispose();
        parent.Dispose();
        throw new Win32Exception(error);
    }

    internal sealed record WinGetPipedProcess(SafeProcessHandle Process, int Pid, SafeFileHandle Job,
        SafeFileHandle? Notifications, SafeFileHandle Output, SafeFileHandle Error) : IDisposable
    {
        public void Dispose()
        {
            Output.Dispose();
            Error.Dispose();
            Notifications?.Dispose();
            Job.Dispose();
            Process.Dispose();
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);
}
