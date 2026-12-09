using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services.SelfUpdate;

// The standard helper proves it can observe the elevated parent before the application commits to closing.
// Both endpoints bind the connection to kernel PIDs. The client grants identification, never impersonation.
internal sealed class UpdateParentHandoff(NamedPipeClientStream pipe, uint helperPid, long helperCreated) : IDisposable
{
    private const uint QueryAndSynchronize = 0x00101000;
    private const uint Signaled = 0;
    private const uint StillRunning = 258;
    private const byte Proceed = 1;
    private const byte Ready = 2;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

    private static string PipeName(Guid nonce) => $"WinCore.UpdateParent.{nonce:N}";

    internal static async Task<UpdateParentHandoff> ConnectAsync(Guid nonce, Process child, CancellationToken token)
    {
        var pipe = new NamedPipeClientStream(".", PipeName(nonce), PipeDirection.InOut, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(HandshakeTimeout);
        try
        {
            var connection = pipe.ConnectAsync(deadline.Token);
            if (await Task.WhenAny(connection, child.WaitForExitAsync(deadline.Token)).ConfigureAwait(false) != connection)
                throw new UpdateException(UpdateState.HelperStartFailed);
            await connection.ConfigureAwait(false);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) || server != child.Id || child.HasExited ||
                !await ReadSignalAsync(pipe, Ready, deadline.Token).ConfigureAwait(false))
                throw new UpdateException(UpdateState.HelperStartFailed);
            return new UpdateParentHandoff(pipe, server, child.StartTime.ToUniversalTime().ToFileTimeUtc());
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException or UpdateException ||
            ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            pipe.Dispose();
            throw new UpdateException(UpdateState.HelperStartFailed, ex);
        }
        catch (OperationCanceledException)
        {
            pipe.Dispose();
            throw;
        }
        finally { deadline.Cancel(); }
    }

    internal uint HelperPid => helperPid;
    internal long HelperCreated => helperCreated;

    internal void Authorize()
    {
        try { pipe.WriteByte(Proceed); }
        catch (IOException ex) { throw new UpdateException(UpdateState.HelperStartFailed, ex); }
    }

    public void Dispose() => pipe.Dispose();

    internal static SafeProcessHandle? OpenVerifiedParent(string root, int pid, long started, bool requireRunning)
    {
        // MainModule requests VM-read rights, which a medium-integrity helper need not have on its elevated parent.
        var parent = OpenProcess(QueryAndSynchronize, false, pid);
        try
        {
            if (parent.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                if (error == 87 && !requireRunning) return null;
                throw new Win32Exception(error);
            }
            var state = WaitForSingleObject(parent, 0);
            if (state == Signaled && !requireRunning) return null;
            if (state != StillRunning || !GetProcessTimes(parent, out var created, out _, out _, out _) ||
                DateTime.FromFileTimeUtc(created).Ticks != started)
                throw new UpdateException(UpdateState.HelperStartFailed);
            if (!MatchesInstallation(parent, root))
            {
                if (!requireRunning && WaitForSingleObject(parent, 0) == Signaled) return null;
                throw new UpdateException(UpdateState.HelperStartFailed);
            }

            var verified = parent;
            parent = null;
            return verified;
        }
        finally { parent?.Dispose(); }
    }

    internal static void WaitForExit(SafeProcessHandle? parent)
    {
        if (parent is not null && WaitForSingleObject(parent, 90_000) != Signaled)
            throw new UpdateException(UpdateState.Failed);
    }

    internal static bool IsRunningApplication(int pid, string root)
    {
        using var process = OpenProcess(QueryAndSynchronize, false, pid);
        if (process.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error == 87) return false;
            throw new Win32Exception(error);
        }
        return WaitForSingleObject(process, 0) switch
        {
            Signaled => false,
            StillRunning => MatchesInstallation(process, root),
            _ => throw new Win32Exception(),
        };
    }

    private static bool MatchesInstallation(SafeProcessHandle process, string root)
    {
        var path = new StringBuilder(32_768);
        var length = (uint)path.Capacity;
        if (!QueryFullProcessImageNameW(process, 0, path, ref length))
        {
            var error = Marshal.GetLastPInvokeError();
            if (WaitForSingleObject(process, 0) == Signaled) return false;
            throw new Win32Exception(error);
        }
        var image = path.ToString();
        return string.Equals(Path.GetFileName(image), PortablePackage.Executable, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(PortableFileSystem.ResolveRoot(Path.GetDirectoryName(image)!), root, StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task AwaitAuthorizationAsync(Guid nonce, uint parent)
    {
        using var pipe = UpdateReadiness.CreateServer(PipeName(nonce));
        using var deadline = new CancellationTokenSource(HandshakeTimeout);
        await pipe.WaitForConnectionAsync(deadline.Token).ConfigureAwait(false);
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) || client != parent)
            throw new UpdateException(UpdateState.HelperStartFailed);
        await pipe.WriteAsync(new byte[] { Ready }, deadline.Token).ConfigureAwait(false);
        if (!await ReadSignalAsync(pipe, Proceed, deadline.Token).ConfigureAwait(false))
            throw new UpdateException(UpdateState.Canceled);
    }

    private static async Task<bool> ReadSignalAsync(PipeStream stream, byte expected, CancellationToken token)
    {
        var buffer = new byte[1];
        return await stream.ReadAsync(buffer, token).ConfigureAwait(false) == 1 && buffer[0] == expected;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder path, ref uint length);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
}
