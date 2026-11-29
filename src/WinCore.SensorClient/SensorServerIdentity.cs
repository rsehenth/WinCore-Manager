using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using WinCore.SensorContracts;
using static WinCore.SensorClient.SensorServiceControl;

namespace WinCore.SensorClient;

internal sealed class SensorServerIdentity(SecurityIdentifier user, IReadOnlyDictionary<string, string> expectedDigests)
{
    private uint _verifiedPid;

    public bool Validate(SafePipeHandle pipe)
    {
        if (!GetNamedPipeServerSessionId(pipe, out var session) || session != 0 ||
            !GetNamedPipeServerProcessId(pipe, out var pid) || pid == 0) return false;

        using var service = Open(QueryConfig | QueryStatus | ReadControl);
        if (service is null || !IsRunningInstance(service, pid)) return false;

        if (Volatile.Read(ref _verifiedPid) != pid)
        {
            if (Inspect(service) != SensorConnection.Stopped) return false;
            Volatile.Write(ref _verifiedPid, pid);
        }

        return IsRunningInstance(service, pid) &&
            GetNamedPipeServerProcessId(pipe, out var stillConnected) && stillConnected == pid;
    }

    private static bool IsRunningInstance(SensorServiceControl service, uint pid) =>
        service.Status() is { Type: OwnProcess, State: Running } status && status.Pid == pid;

    public SensorConnection InspectInstallation()
    {
        try
        {
            var record = SensorServiceLayout.ReadRecord();
            if (record is null)
                return SensorServiceLayout.TryGetAttributes(SensorServiceLayout.Active) is null &&
                    SensorServiceLayout.TryGetAttributes(SensorServiceLayout.Incoming) is null
                    ? SensorConnection.Unavailable : SensorConnection.Untrusted;
            using var service = Open(QueryConfig | QueryStatus | ReadControl);
            return Inspect(service, record);
        }
        catch (Exception e) when (SensorServiceLayout.IsExpectedWindowsError(e)) { return SensorConnection.Untrusted; }
    }

    public SensorConnection EnsureStarted()
    {
        if (!AdvancedSetupPolicy.AdministrativeEnabled) return SensorConnection.Unavailable;
        try
        {
            var record = SensorServiceLayout.ReadRecord();
            if (record is null) return InspectInstallation();
            using var service = Open(QueryConfig | QueryStatus | ReadControl | Start);
            var installation = Inspect(service, record);
            if (installation == SensorConnection.Stopped && service!.Status().State == Stopped)
            {
                Volatile.Write(ref _verifiedPid, 0);
                service.StartWithoutArguments();
            }
            return installation;
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 5) { return SensorConnection.Untrusted; }
        catch (Exception e) when (SensorServiceLayout.IsExpectedWindowsError(e)) { return SensorConnection.Error; }
    }

    private SensorConnection Inspect(SensorServiceControl? service, InstallRecord? known = null)
    {
        var record = known ?? SensorServiceLayout.ReadRecord();
        if (record is null || record.User != user) return SensorConnection.Untrusted;
        if (record.Version.ToString() != SensorProtocol.HostVersion) return SensorConnection.Incompatible;
        if (!record.Committed || service is null || !service.HasExpectedImage() ||
            !service.HasExpectedClientAccess(user) || !service.HasMinimumPrivileges() ||
            !SensorServiceLayout.IsPayloadIntact(SensorServiceLayout.Active, expectedDigests))
            return SensorConnection.Untrusted;
        return SensorConnection.Stopped;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint sessionId);
}
