using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WinCore.SensorContracts;

namespace WinCore.SensorHost;

/// <summary>One bounded, reusable local pipe. Sensor hardware updates are serialized.</summary>
internal sealed class SensorPipeServer(
    string name, SecurityIdentifier user, int? sessionId, Func<SensorSnapshot> read,
    Func<SensorSnapshot> status, TimeSpan idleTimeout, TimeSpan? requestTimeout = null)
{
    private readonly TimeSpan _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(4);

    public async Task RunAsync(CancellationToken token)
    {
        using var pipe = CreatePipe(name, user, sessionId is null);
        await RunAsync(pipe, token).ConfigureAwait(false);
    }

    internal async Task RunAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        var lastRequest = Stopwatch.GetTimestamp();
        while (!token.IsCancellationRequested)
        {
            var remaining = idleTimeout - Stopwatch.GetElapsedTime(lastRequest);
            if (remaining <= TimeSpan.Zero) return;

            using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
            idle.CancelAfter(remaining);
            try { await pipe.WaitForConnectionAsync(idle.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (idle.IsCancellationRequested) { return; }
            // The client connected and left before being accepted. The managed Disconnect refuses this state,
            // so release the instance natively and keep serving; a failed release still ends the server.
            catch (IOException)
            {
                if (!DisconnectNamedPipe(pipe.SafePipeHandle)) throw;
                continue;
            }

            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(remaining < _requestTimeout ? remaining : _requestTimeout);
                var handled = await HandleAsync(pipe, deadline.Token).ConfigureAwait(false);
                if (handled == true) lastRequest = Stopwatch.GetTimestamp();
                // DisconnectNamedPipe discards unread output. Let the client read and close,
                // using the same request deadline for peers that keep their handle open.
                if (handled.HasValue)
                    _ = await pipe.ReadAsync(new byte[1], deadline.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException
                or InvalidDataException or UnauthorizedAccessException or Win32Exception or System.Security.SecurityException) { }
            finally { pipe.Disconnect(); }
        }
    }

    private async Task<bool?> HandleAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        // Windows makes the identification token available after reading client data.
        var request = await SensorFrame.ReadAsync<SensorRequest>(pipe, SensorProtocol.MaxRequestBytes, token).ConfigureAwait(false);
        if (!IsAuthorized(pipe)) return null;

        var operation = SensorProtocol.IsSnapshot(request) ? read
            : request is { Version: SensorProtocol.Version, Op: SensorProtocol.Status } ? status : null;
        var response = operation is null
            ? new SensorResponse(false, null, "unsupported_request", SensorProtocol.Version)
            : new SensorResponse(true, operation(), null, SensorProtocol.Version);
        await SensorFrame.WriteAsync(pipe, response, SensorProtocol.MaxResponseBytes, token).ConfigureAwait(false);
        return operation is not null;
    }

    private bool IsAuthorized(NamedPipeServerStream pipe)
    {
        if (!GetNamedPipeClientSessionId(pipe.SafePipeHandle, out var clientSession) ||
            (sessionId is { } exact ? clientSession != exact : clientSession == 0))
            return false;

        var authorized = false;
        pipe.RunAsClient(() =>
        {
            using var identity = WindowsIdentity.GetCurrent(ifImpersonating: true);
            authorized = identity?.User == user &&
                (sessionId is null ? identity.ImpersonationLevel == TokenImpersonationLevel.Identification &&
                    identity.Groups?.Any(group => group is SecurityIdentifier sid && sid.IsWellKnown(WellKnownSidType.InteractiveSid)) == true
                    : identity.ImpersonationLevel is TokenImpersonationLevel.Identification or TokenImpersonationLevel.Impersonation);
        });
        return authorized;
    }

    internal static NamedPipeServerStream CreatePipe(string name, SecurityIdentifier sid, bool service = false)
    {
        // ReadWrite + Synchronize, without FILE_CREATE_PIPE_INSTANCE. OWNER RIGHTS replaces
        // the account owner's implicit WRITE_DAC. The medium label permits the ordinary UI.
        var ownerAccess = service ? "(A;;GA;;;SY)" : "(A;;RC;;;OW)";
        var sddl = $"D:P(D;;GA;;;NU)(D;;GA;;;AN){ownerAccess}(A;;0x0012019b;;;{sid})S:(ML;;NW;;;ME)";
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, 1, out var descriptor, out _))
            throw new IOException("Cannot create SensorHost security descriptor.", new Win32Exception());

        try
        {
            var security = new SecurityAttributes { Size = Marshal.SizeOf<SecurityAttributes>(), Descriptor = descriptor };
            const uint duplexOverlappedFirst = 0x00000003 | 0x40000000 | 0x00080000;
            const uint rejectRemoteClients = 0x00000008;
            var handle = CreateNamedPipeW(@"\\.\pipe\" + name, duplexOverlappedFirst, rejectRemoteClients, 1, 4096, 4096, 0, ref security);
            if (handle.IsInvalid)
            {
                var error = new Win32Exception();
                handle.Dispose();
                throw new IOException("Cannot open the first SensorHost pipe instance.", error);
            }
            return new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, handle);
        }
        finally { _ = LocalFree(descriptor); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes { public int Size; public nint Descriptor; public int InheritHandle; }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out nint descriptor, out uint size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipeW(string name, uint openMode, uint pipeMode, uint maxInstances,
        uint outBuffer, uint inBuffer, uint timeout, ref SecurityAttributes security);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint LocalFree(nint memory);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint sessionId);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DisconnectNamedPipe(SafePipeHandle pipe);
}
