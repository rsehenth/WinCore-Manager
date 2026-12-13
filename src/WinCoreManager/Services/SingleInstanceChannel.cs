using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services;

internal enum InstanceAcquireFailure { None, AlreadyHeld, AccessDenied }

internal enum ActivationSendResult { Activated, ShuttingDown, AccessDenied, InvalidServer, TimeoutOrUnavailable }

internal readonly record struct InstanceIdentity(string Key, int SessionId, string PipeName)
{
    internal static InstanceIdentity ForCurrentProcess(string root)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new UnauthorizedAccessException();
        var sessionId = Process.GetCurrentProcess().SessionId;
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)).ToUpperInvariant();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{sid}|{path}")));
        return new(key, sessionId, $"WinCore.Manager.Activate.{sessionId}.{key}");
    }

    internal string MutexName(bool transition) => $@"Local\WinCore.Manager.{Key}.{(transition ? "transition" : "instance")}";
}

internal static partial class SingleInstanceChannel
{
    internal const string WindowsStartupArgument = "--windows-startup";
    internal const string ActivateCommand = "ACTIVATE";
    internal const string OkResponse = "OK";
    internal const string BusyResponse = "BUSY";
    private const int MaxLineBytes = 32;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint Synchronize = 0x00100000;
    private const uint TokenQuery = 0x0008;
    private const uint WaitTimeout = 258;
    private const uint PipeAccessDuplex = 0x00000003;
    private const uint PipeTypeMessage = 0x00000004;
    private const uint PipeReadModeMessage = 0x00000002;
    private const uint PipeRejectRemoteClients = 0x00000008;
    private const PipeAccessRights ClientAccess = PipeAccessRights.ReadData | PipeAccessRights.WriteData |
        PipeAccessRights.ReadAttributes | PipeAccessRights.ReadPermissions | PipeAccessRights.Synchronize;

    internal static NamedPipeClientStream CreateClient(string pipeName) =>
        new(".", pipeName, ClientAccess, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification, HandleInheritability.None);

    internal static async Task<ActivationSendResult> SendActivationAsync(
        string pipeName,
        TimeSpan timeout,
        Func<int, bool>? isTrustedServer = null,
        Action<int>? allowForeground = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pipeName))
            return ActivationSendResult.TimeoutOrUnavailable;

        var allowFg = allowForeground ?? TryAllowSetForegroundWindow;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        try
        {
            using var pipe = CreateClient(pipeName);
            await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);

            using var server = OpenTrustedPeer(pipe, isServerPeer: true, isTrustedServer, out var serverPid);
            if (server is null) return ActivationSendResult.InvalidServer;

            allowFg((int)serverPid);
            await WriteLineAsync(pipe, ActivateCommand, deadline.Token).ConfigureAwait(false);
            var reply = await ReadLineAsync(pipe, deadline.Token).ConfigureAwait(false);
            if (!IsRunning(server)) return ActivationSendResult.InvalidServer;
            if (Matches(reply, OkResponse)) return ActivationSendResult.Activated;
            if (Matches(reply, BusyResponse)) return ActivationSendResult.ShuttingDown;
            return ActivationSendResult.TimeoutOrUnavailable;
        }
        catch (UnauthorizedAccessException)
        {
            return ActivationSendResult.AccessDenied;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or InvalidOperationException)
        {
            return ActivationSendResult.TimeoutOrUnavailable;
        }
    }

    internal static SingleInstanceServer StartServer(
        string pipeName,
        Action onActivate,
        Func<bool> isShuttingDown,
        Func<int, bool>? isTrustedClient = null) =>
        new(pipeName, onActivate, isShuttingDown, isTrustedClient);

    private static SafeProcessHandle? OpenTrustedPeer(
        PipeStream pipe, bool isServerPeer, Func<int, bool>? matchesImage, out uint pid)
    {
        pid = 0;
        var handle = pipe.SafePipeHandle;
        var sessionFound = isServerPeer
            ? GetNamedPipeServerSessionId(handle, out var peerSession)
            : GetNamedPipeClientSessionId(handle, out peerSession);
        if (!sessionFound || peerSession == 0 ||
            !ProcessIdToSessionId((uint)Environment.ProcessId, out var currentSession) ||
            currentSession != peerSession)
            return null;

        var found = isServerPeer
            ? GetNamedPipeServerProcessId(handle, out pid)
            : GetNamedPipeClientProcessId(handle, out pid);
        if (!found || pid == 0 || pid == Environment.ProcessId) return null;

        var process = OpenProcess(ProcessQueryLimitedInformation | Synchronize, false, pid);
        var trusted = false;
        try
        {
            if (process.IsInvalid || !IsRunning(process) ||
                !ProcessIdToSessionId(pid, out var processSession) || processSession != peerSession ||
                !OpenProcessToken(process, TokenQuery, out var token))
                return null;

            using (token)
            using (var peer = new WindowsIdentity(token.DangerousGetHandle()))
            using (var current = WindowsIdentity.GetCurrent())
            {
                if (peer.User is null || peer.User != current.User) return null;
                if (isServerPeer && (peer.Owner is null ||
                    !peer.Owner.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)))))
                    return null;
            }

            trusted = (matchesImage?.Invoke((int)pid) ?? MatchesCurrentImage(process)) && IsRunning(process);
            return trusted ? process : null;
        }
        finally
        {
            if (!trusted) process.Dispose();
        }
    }

    internal static bool IsCurrentUserInSession(int pid) => IsCurrentUserInSession(pid, out _);

    /// <param name="differentUser">True only for a live WinCore process in this session whose token belongs to another account.</param>
    internal static bool IsCurrentUserInSession(int pid, out bool differentUser)
    {
        differentUser = false;
        if (pid == Environment.ProcessId ||
            !ProcessIdToSessionId((uint)pid, out var session) || session == 0 ||
            !ProcessIdToSessionId((uint)Environment.ProcessId, out var currentSession) || session != currentSession)
            return false;

        using var process = OpenProcess(ProcessQueryLimitedInformation | Synchronize, false, (uint)pid);
        if (process.IsInvalid || !IsRunning(process) || !OpenProcessToken(process, TokenQuery, out var token))
            return false;
        using (token)
        using (var peer = new WindowsIdentity(token.DangerousGetHandle()))
        using (var current = WindowsIdentity.GetCurrent())
        {
            var sameImage = MatchesCurrentImage(process) && IsRunning(process);
            differentUser = sameImage && peer.User is { } other && other != current.User;
            return peer.User is { } sid && sid == current.User && sameImage;
        }
    }

    private static bool IsRunning(SafeProcessHandle process) => WaitForSingleObject(process, 0) == WaitTimeout;

    private static bool ClientTokenMatches(NamedPipeServerStream pipe)
    {
        using var current = WindowsIdentity.GetCurrent();
        var sameUser = false;
        pipe.RunAsClient(() =>
        {
            using var client = WindowsIdentity.GetCurrent(ifImpersonating: true);
            sameUser = client?.User is { } sid && sid == current.User;
        });
        return sameUser;
    }

    private static bool MatchesCurrentImage(SafeProcessHandle process)
    {
        var expectedPath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(expectedPath)) return false;
        var buffer = new char[expectedPath.Length + 1];
        var length = (uint)buffer.Length;
        return QueryFullProcessImageName(process, 0, buffer, ref length) &&
            buffer.AsSpan(0, (int)length).Equals(expectedPath, StringComparison.OrdinalIgnoreCase);
    }

    private static void TryAllowSetForegroundWindow(int pid)
    {
        if (pid > 0) _ = AllowSetForegroundWindow((uint)pid);
    }

    internal static async Task WriteLineAsync(Stream pipe, string line, CancellationToken token)
    {
        var bytes = Encoding.ASCII.GetBytes(line + "\n");
        await pipe.WriteAsync(bytes, token).ConfigureAwait(false);
        await pipe.FlushAsync(token).ConfigureAwait(false);
    }

    internal static async Task<string?> ReadLineAsync(Stream pipe, CancellationToken token)
    {
        var buffer = new byte[MaxLineBytes];
        for (var length = 0; length < buffer.Length; length++)
        {
            var read = await pipe.ReadAsync(buffer.AsMemory(length, 1), token).ConfigureAwait(false);
            if (read == 0) return null;
            var messageBoundary = pipe is NamedPipeServerStream server ? server.IsMessageComplete : (bool?)null;
            if (buffer[length] == '\n')
                return messageBoundary == false ? null : Encoding.ASCII.GetString(buffer, 0, length);
            if (messageBoundary == true) return null;
            if (buffer[length] is < 0x20 or > 0x7E) return null;
        }
        return null;
    }

    internal static bool Matches(string? actual, string expected) =>
        actual is not null &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(actual), Encoding.ASCII.GetBytes(expected));

    internal static NamedPipeServerStream CreateServerPipe(string pipeName)
    {
        using var current = WindowsIdentity.GetCurrent();
        var user = current.User ?? throw new UnauthorizedAccessException();
        // Grant message I/O to this account. Exclude FILE_CREATE_PIPE_INSTANCE and
        // suppress implicit WRITE_DAC for the owner of this medium-integrity object.
        var sddl = $"D:P(A;;0x{(int)ClientAccess:X};;;{user.Value})(A;;RC;;;OW)S:(ML;;NW;;;ME)";
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, 1, out var descriptor, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                Descriptor = descriptor
            };
            var handle = CreateNamedPipeW($@"\\.\pipe\{pipeName}",
                PipeAccessDuplex | (uint)(PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance),
                PipeTypeMessage | PipeReadModeMessage | PipeRejectRemoteClients, 1, MaxLineBytes, MaxLineBytes, 0, ref attributes);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw new Win32Exception(error);
            }
            NamedPipeServerStream? stream = null;
            try
            {
                stream = new NamedPipeServerStream(PipeDirection.InOut, true, false, handle);
                stream.ReadMode = PipeTransmissionMode.Message;
                return stream;
            }
            catch
            {
                if (stream is null) handle.Dispose();
                else stream.Dispose();
                throw;
            }
        }
        finally { _ = LocalFree(descriptor); }
    }

    internal sealed class SingleInstanceServer : IDisposable
    {
        private readonly string _pipeName;
        private readonly Action _onActivate;
        private readonly Func<bool> _isShuttingDown;
        private readonly Func<int, bool>? _isTrustedClient;
        private readonly object _pipeGate = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private NamedPipeServerStream? _pipe;
        private int _disposed;

        internal SingleInstanceServer(
            string pipeName,
            Action onActivate,
            Func<bool> isShuttingDown,
            Func<int, bool>? isTrustedClient)
        {
            _pipeName = pipeName;
            _onActivate = onActivate;
            _isShuttingDown = isShuttingDown;
            _isTrustedClient = isTrustedClient;
            _pipe = CreateServerPipe(pipeName);
            _loop = Task.Run(RunAsync);
        }

        private async Task RunAsync()
        {
            var token = _cts.Token;
            while (!token.IsCancellationRequested)
            {
                var pipe = _pipe;
                if (pipe is null)
                {
                    try
                    {
                        lock (_pipeGate)
                        {
                            if (token.IsCancellationRequested) break;
                            pipe = CreateServerPipe(_pipeName);
                            _pipe = pipe;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
                    {
                        DiagnosticTrace.Operation("single-instance.pipe", ex, "cannot recreate activation pipe");
                        break;
                    }
                }

                try
                {
                    await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (IOException ex)
                {
                    DiagnosticTrace.Operation("single-instance.accept", ex, "activation pipe listener reset");
                    ResetPipe();
                    continue;
                }

                try
                {
                    await HandleClientAsync(pipe, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or UnauthorizedAccessException or SecurityException)
                {
                    DiagnosticTrace.Operation("single-instance.client", ex, "activation client reset");
                    ResetPipe();
                    continue;
                }

                try
                {
                    if (pipe.IsConnected) pipe.Disconnect();
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
                {
                    ResetPipe();
                }
            }
        }

        private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken shutdownToken)
        {
            using var client = OpenTrustedPeer(pipe, isServerPeer: false, _isTrustedClient, out _);
            if (client is null) return;

            using var clientTimeout = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
            clientTimeout.CancelAfter(TimeSpan.FromMilliseconds(1500));

            try
            {
                var token = clientTimeout.Token;
                var command = await ReadLineAsync(pipe, token).ConfigureAwait(false);
                if (!Matches(command, ActivateCommand) || !IsRunning(client) || !ClientTokenMatches(pipe))
                    return;

                token.ThrowIfCancellationRequested();
                var busy = _isShuttingDown();
                if (!busy) _onActivate();
                await WriteLineAsync(pipe, busy ? BusyResponse : OkResponse, token).ConfigureAwait(false);

                // Disconnect discards unread output. Allow the client to read its response and close first.
                await pipe.ReadAsync(new byte[1], token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!shutdownToken.IsCancellationRequested)
            {
                return;
            }
        }

        private void ResetPipe()
        {
            lock (_pipeGate)
            {
                _pipe?.Dispose();
                _pipe = null;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _cts.Cancel();
            ResetPipe();
            try { _loop.Wait(TimeSpan.FromMilliseconds(500)); }
            catch (Exception ex) when (ex is AggregateException or OperationCanceledException) { }
            if (_loop.IsCompleted) _cts.Dispose();
            else _ = _loop.ContinueWith(_ => _cts.Dispose(), TaskScheduler.Default);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        internal int Length;
        internal nint Descriptor;
        internal int InheritHandle;
    }

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
        string sddl, uint revision, out nint descriptor, nint size);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint LocalFree(nint memory);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafePipeHandle CreateNamedPipeW(string name, uint openMode, uint pipeMode,
        uint maxInstances, int outBufferSize, int inBufferSize, uint defaultTimeout, ref SecurityAttributes attributes);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint sessionId);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint sessionId);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeProcessHandle OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle hProcess, uint dwFlags, [Out] char[] lpExeName, ref uint lpdwSize);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);
}
