using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services.SelfUpdate;

// F2: the helper keeps the journal pending and the portable lease held while the new version starts. Only the exact
// child it launched may finalize, and only after presenting its main window: both ends check the peer PID through
// the kernel (the helper holds the child's handle, so the PID cannot be reused), the helper image path binds the job,
// and a one-time nonce binds this session. Command-line arguments carry no secret.
internal static class UpdateReadiness
{
    public const string Option = "--wincore-update-session";
    internal const string ResumePreviousOption = "--wincore-update-resume-previous";
    private const string NamePrefix = "WinCore.Update.";
    private const string Challenge = "WCU1";
    private const string Ready = "READY";
    private const string Committed = "COMMITTED";
    private const int MaximumLine = 256;
    // Generous for slow disks and the minimum splash; a later readiness is a failure, never a late success.
    internal static readonly TimeSpan ReadyTimeout = TimeSpan.FromMinutes(2);

    internal static void LaunchAndConfirm(string root, string job, UpdateVersion version, UpdateVersion previous, Action commit)
    {
        var name = NamePrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        using var pipe = CreateServer(name);
        var start = new ProcessStartInfo(PortablePackage.PayloadPath(root, PortablePackage.Executable))
        {
            WorkingDirectory = root,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Option);
        start.ArgumentList.Add(name);
        start.ArgumentList.Add(job);
        start.ArgumentList.Add(previous.ToString());
        using var child = Process.Start(start) ?? throw new UpdateException(UpdateState.Failed);
        var committed = false;
        try
        {
            committed = ConfirmAsync(pipe, child, job, version, commit, ReadyTimeout).GetAwaiter().GetResult();
        }
        finally
        {
            // The rollback that follows needs the new files released and no further writes from this instance.
            if (!committed) Terminate(child);
        }
        if (!committed) throw new UpdateException(UpdateState.Failed);
    }

    internal static NamedPipeServerStream CreateServer(string name) => new(name, PipeDirection.InOut, 1,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance | PipeOptions.CurrentUserOnly);

    // Returns true only after commit ran. Exceptions from commit propagate so the caller rolls back.
    internal static async Task<bool> ConfirmAsync(NamedPipeServerStream pipe, Process child, string job, UpdateVersion version,
        Action commit, TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        string nonce;
        try
        {
            var connection = pipe.WaitForConnectionAsync(deadline.Token);
            var exit = child.WaitForExitAsync(deadline.Token);
            if (await Task.WhenAny(connection, exit).ConfigureAwait(false) != connection) return false;
            await connection.ConfigureAwait(false);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) || client != child.Id) return false;
            nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await WriteLineAsync(pipe, $"{Challenge} {job} {version} {nonce}", deadline.Token).ConfigureAwait(false);
            var ready = await ReadLineAsync(pipe, deadline.Token).ConfigureAwait(false);
            if (!Matches(ready, $"{Ready} {job} {child.Id} {version} {nonce}") || child.HasExited) return false;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException) { return false; }

        commit();
        // A lost acknowledgement is harmless: the child then reads the durable final marker.
        try { await WriteLineAsync(pipe, $"{Committed} {job} {nonce}", deadline.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException) { }
        return true;
    }

    // Child side: accepts only a server whose image is this installation's helper copy for the pending job.
    internal static async Task<Session?> JoinAsync(string pipeName, string expectedHelper, string job, UpdateVersion installed,
        TimeSpan timeout)
    {
        if (pipeName.Length != NamePrefix.Length + 32 || !pipeName.StartsWith(NamePrefix, StringComparison.Ordinal) ||
            !pipeName[NamePrefix.Length..].All(char.IsAsciiHexDigitUpper) || !Guid.TryParseExact(job, "N", out _))
            return null;

        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        using var deadline = new CancellationTokenSource(timeout);
        try
        {
            await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
            if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) && IsImage((int)server, expectedHelper) &&
                await ReadLineAsync(pipe, deadline.Token).ConfigureAwait(false) is { } line &&
                line.Split(' ') is [Challenge, var offeredJob, var offeredVersion, var nonce] &&
                offeredJob == job && offeredVersion == installed.ToString() &&
                nonce.Length == 64 && nonce.All(char.IsAsciiHexDigitUpper))
                return new Session(pipe, job, installed, nonce);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException or
            InvalidOperationException or TimeoutException) { }
        pipe.Dispose();
        return null;
    }

    internal sealed class Session(NamedPipeClientStream pipe, string job, UpdateVersion version, string nonce) : IDisposable
    {
        public async Task<bool> ConfirmAsync(TimeSpan timeout)
        {
            using var deadline = new CancellationTokenSource(timeout);
            try
            {
                await WriteLineAsync(pipe, $"{Ready} {job} {Environment.ProcessId} {version} {nonce}", deadline.Token).ConfigureAwait(false);
                return Matches(await ReadLineAsync(pipe, deadline.Token).ConfigureAwait(false), $"{Committed} {job} {nonce}");
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException
                or ObjectDisposedException) { return false; }
        }

        public void Dispose() => pipe.Dispose();
    }

    private static void Terminate(Process child)
    {
        try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException) { }
        child.WaitForExit(30_000);
    }

    private static bool IsImage(int pid, string expected)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.MainModule?.FileName is { } path &&
                string.Equals(Path.GetFullPath(path), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    private static async Task WriteLineAsync(Stream pipe, string line, CancellationToken token)
    {
        await pipe.WriteAsync(Encoding.ASCII.GetBytes(line + "\n"), token).ConfigureAwait(false);
        await pipe.FlushAsync(token).ConfigureAwait(false);
    }

    private static async Task<string?> ReadLineAsync(Stream pipe, CancellationToken token)
    {
        var buffer = new byte[MaximumLine];
        for (var length = 0; length < buffer.Length; length++)
        {
            if (await pipe.ReadAsync(buffer.AsMemory(length, 1), token).ConfigureAwait(false) == 0) return null;
            if (buffer[length] == '\n') return Encoding.ASCII.GetString(buffer, 0, length);
            if (buffer[length] is < 0x20 or > 0x7E) return null;
        }
        return null;
    }

    private static bool Matches(string? actual, string expected) => actual is not null &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(actual), Encoding.ASCII.GetBytes(expected));

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
}
