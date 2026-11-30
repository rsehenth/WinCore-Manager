using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services;

internal enum AdministratorPage { Settings, Sensors, Drivers, Startup, Privacy, Maintenance, Uninstaller, Dashboard }
internal enum AdministratorRestartResult { Transferred, Cancelled, Failed }

internal sealed record AdministratorHandoff(int ParentPid, Guid Token, AdministratorPage Page)
{
    internal const string Option = "--restart-as-administrator";
    internal string PipeName => $"WinCore.Manager.Admin.{Token:N}";
    internal IReadOnlyList<DriverIdentity>? DriverSelection { get; init; }

    internal static AdministratorHandoff? Parse(string[] args)
    {
        if (args is not [Option, var pid, var token, var page, ..] || args.Length > 5 ||
            !int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out var parent) || parent <= 0 ||
            !Guid.TryParseExact(token, "N", out var id) || id == Guid.Empty ||
            !Enum.TryParse<AdministratorPage>(page, out var target) || !Enum.IsDefined(target) || target.ToString() != page)
            return null;
        if (args.Length == 4) return new(parent, id, target);
        if (target != AdministratorPage.Drivers || args[4].Length > 4500) return null;
        var selection = new List<DriverIdentity>();
        foreach (var entry in args[4].Split(','))
        {
            if (entry.Split(':') is not [var update, var revision] || !Guid.TryParseExact(update, "N", out var updateId) ||
                !int.TryParse(revision, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
                updateId == Guid.Empty || number <= 0) return null;
            selection.Add(new(updateId, number));
        }
        return selection.Count is > 0 and <= 100 && selection.Select(item => item.Id).Distinct().Count() == selection.Count
            ? new(parent, id, target) { DriverSelection = selection.AsReadOnly() } : null;
    }
}

internal static class AdministratorRestart
{
    private const byte Ready = 1;
    private const byte Commit = 2;
    private const byte Acknowledged = 3;

    internal static async Task<AdministratorRestartResult> RequestAsync(AdministratorPage page, Func<bool> canClose,
        IReadOnlyList<DriverIdentity>? driverSelection = null)
    {
        if (Environment.IsPrivilegedProcess || !canClose()) return AdministratorRestartResult.Failed;
        try
        {
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException();
            var handoff = new AdministratorHandoff(Environment.ProcessId, Guid.NewGuid(), page) { DriverSelection = driverSelection };
            using var paths = new WindowsStartupFileMove.DirectoryPins();
            var start = CreateStartInfo(executable, handoff, paths);
            using var pin = WindowsStartupFileMove.OpenVerifiedFileForRead(start.FileName);
            using var entryAssembly = WindowsStartupFileMove.OpenVerifiedFileForRead(Path.ChangeExtension(start.FileName, ".dll"));
            return await RunHandoffAsync(handoff, () => Process.Start(start), canClose, TimeSpan.FromSeconds(20));
        }
        catch (Exception error) when (IsHandoffError(error))
        {
            DiagnosticTrace.Operation("administrator.restart.prepare", error, "standard instance retained");
            return AdministratorRestartResult.Failed;
        }
    }

    internal static async Task<AdministratorRestartResult> RunHandoffAsync(AdministratorHandoff handoff,
        Func<Process?> launch, Func<bool> canClose, TimeSpan timeout)
    {
        try
        {
            using var pipe = new NamedPipeServerStream(handoff.PipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);
            using var child = await Task.Run(launch);
            if (child is null) return AdministratorRestartResult.Failed;

            using var deadline = new CancellationTokenSource(timeout);
            try
            {
                var connection = pipe.WaitForConnectionAsync(deadline.Token);
                var exit = child.WaitForExitAsync(deadline.Token);
                if (await Task.WhenAny(connection, exit) != connection) return AdministratorRestartResult.Failed;
                await connection;
                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var clientPid) || clientPid != child.Id)
                    return AdministratorRestartResult.Failed;

                var expected = ReadyProof(handoff);
                var received = new byte[expected.Length];
                await pipe.ReadExactlyAsync(received, deadline.Token);
                if (!received.AsSpan().SequenceEqual(expected) || child.HasExited || !canClose())
                    return AdministratorRestartResult.Failed;
                await pipe.WriteAsync(new byte[] { Commit }, deadline.Token);
                var acknowledgement = new byte[1];
                await pipe.ReadExactlyAsync(acknowledgement, deadline.Token);
                return acknowledgement[0] == Acknowledged && !child.HasExited && canClose()
                    ? AdministratorRestartResult.Transferred : AdministratorRestartResult.Failed;
            }
            finally { deadline.Cancel(); }
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223) { return AdministratorRestartResult.Cancelled; }
        catch (Exception error) when (IsHandoffError(error))
        {
            DiagnosticTrace.Operation("administrator.restart", error, "standard instance retained");
            return AdministratorRestartResult.Failed;
        }
    }

    internal static bool Accept(AdministratorHandoff handoff)
    {
        if (!Environment.IsPrivilegedProcess) return false;
        try
        {
            using var parent = Process.GetProcessById(handoff.ParentPid);
            // Keep the original process identity available through the final wait.
            _ = parent.SafeHandle;
            using var current = Process.GetCurrentProcess();
            if (parent.SessionId != current.SessionId ||
                !string.Equals(parent.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                return false;

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            return ReceiveCommitAsync(handoff, deadline.Token).GetAwaiter().GetResult() && parent.WaitForExit(15000);
        }
        catch (Exception error) when (IsHandoffError(error))
        {
            DiagnosticTrace.Operation("administrator.handoff", error, "restart abandoned");
            return false;
        }
    }

    internal static async Task<bool> ReceiveCommitAsync(AdministratorHandoff handoff, CancellationToken token)
    {
        using var pipe = new NamedPipeClientStream(".", handoff.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(token).ConfigureAwait(false);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid) || serverPid != handoff.ParentPid)
            return false;
        await pipe.WriteAsync(ReadyProof(handoff), token).ConfigureAwait(false);
        var message = new byte[1];
        await pipe.ReadExactlyAsync(message, token).ConfigureAwait(false);
        if (message[0] != Commit) return false;
        await pipe.WriteAsync(new byte[] { Acknowledged }, token).ConfigureAwait(false);
        return true;
    }

    internal static ProcessStartInfo CreateStartInfo(string executable, AdministratorHandoff handoff,
        WindowsStartupFileMove.DirectoryPins directories)
    {
        var location = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var expected = Path.Combine(location, "WinCoreManager.exe");
        if (!string.Equals(expected, executable, StringComparison.OrdinalIgnoreCase) ||
            ResidueFileGuard.ResolveLocalDirectory(location) is not { } canonical ||
            !string.Equals(canonical, location, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The running WinCore executable is outside its expected local directory.");
        directories.Pin(location);
        var start = new ProcessStartInfo(expected)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Environment.SystemDirectory,
        };
        start.ArgumentList.Add(AdministratorHandoff.Option);
        start.ArgumentList.Add(handoff.ParentPid.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(handoff.Token.ToString("N"));
        start.ArgumentList.Add(handoff.Page.ToString());
        if (handoff.DriverSelection is { } selection)
            start.ArgumentList.Add(string.Join(',', selection.Select(item =>
                FormattableString.Invariant($"{item.Id:N}:{item.Revision}"))));
        return start;
    }

    // The pipe client offers Identification only. The standard process cannot impersonate its elevated token.
    // Both endpoints check the peer PID through the kernel. The SID proof rejects alternate UAC credentials.
    internal static byte[] ReadyProof(AdministratorHandoff? handoff = null)
    {
        // Driver handoff may use alternate UAC credentials. Only the peer PIDs and this one-time token
        // authorize the restart. Installation still requires a fresh scan and consent in the elevated UI.
        if (handoff?.DriverSelection is not null)
            return [Ready, .. SHA256.HashData(handoff.Token.ToByteArray())];
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new UnauthorizedAccessException();
        return [Ready, .. SHA256.HashData(Encoding.UTF8.GetBytes(sid))];
    }

    internal static bool IsHandoffError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidOperationException or Win32Exception or OperationCanceledException or ArgumentException;

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
}

internal sealed class WinCoreInstanceLease : IDisposable
{
    private readonly Mutex _mutex;
    private bool _owns;

    private WinCoreInstanceLease(Mutex mutex) => _mutex = mutex;

    // Used only on the application dispatcher. The handoff owns the transition lock
    // before announcing readiness, so a regular launch cannot take the old instance's place.
    internal static WinCoreInstanceLease? TryAcquire(string root, bool transition)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)).ToUpperInvariant();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{identity.User}|{path}")));
        var lease = new WinCoreInstanceLease(new Mutex(false, $@"Local\WinCore.Manager.{key}.{(transition ? "transition" : "instance")}"));
        try { lease._owns = lease._mutex.WaitOne(0); }
        catch (AbandonedMutexException) { lease._owns = true; }
        catch { lease.Dispose(); throw; }
        if (lease._owns) return lease;
        lease.Dispose();
        return null;
    }

    public void Dispose()
    {
        if (_owns)
        {
            _owns = false;
            _mutex.ReleaseMutex();
        }
        _mutex.Dispose();
    }
}
