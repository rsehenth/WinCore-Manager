using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WinCore.SensorClient;

internal sealed class SensorServiceControl : IDisposable
{
    internal const uint Stopped = 1, StartPending = 2, StopPending = 3, Running = 4;
    internal const uint OwnProcess = 0x10, DemandStart = 3, Disabled = 4;
    internal const uint QueryConfig = 1, QueryStatus = 4, Start = 0x10, ReadControl = 0x20000;
    internal const uint AllAccess = 0xF01FF;
    private const int Missing = 1060, AlreadyRunning = 1056, NotActive = 1062;

    private readonly ServiceHandle _manager;
    private readonly ServiceHandle _service;

    private SensorServiceControl(ServiceHandle manager, ServiceHandle service) => (_manager, _service) = (manager, service);

    internal static SensorServiceControl? Open(uint access, bool create = false)
    {
        var manager = OpenSCManagerW(null, null, create ? 3u : 1u);
        if (manager.IsInvalid)
        {
            var error = LastError();
            manager.Dispose();
            throw error;
        }

        var service = OpenServiceW(manager, SensorServiceLayout.ServiceName, access);
        if (!service.IsInvalid) return new(manager, service);
        var openError = LastError();
        service.Dispose();
        if (create && openError.NativeErrorCode == Missing)
        {
            service = CreateServiceW(manager, SensorServiceLayout.ServiceName, "WinCore Manager SensorHost", AllAccess,
                OwnProcess, Disabled, 1, SensorServiceLayout.ServiceCommand, null, 0, null, SensorServiceLayout.LocalSystem, null);
            if (!service.IsInvalid) return new(manager, service);
            openError = LastError();
            service.Dispose();
        }
        manager.Dispose();
        if (!create && openError.NativeErrorCode == Missing) return null;
        throw openError;
    }

    internal ServiceStatus Status()
    {
        if (!QueryServiceStatusEx(_service, 0, out var status, (uint)Marshal.SizeOf<ServiceStatus>(), out _))
            throw LastError();
        return status;
    }

    internal bool HasExpectedImage(bool allowDisabled = false)
    {
        return QueryBuffer(
            (nint buffer, uint size, out uint needed) => QueryServiceConfigW(_service, buffer, size, out needed),
            buffer =>
            {
                var config = Marshal.PtrToStructure<Config>(buffer);
                return config.Type == OwnProcess && (config.Start == DemandStart || allowDisabled && config.Start == Disabled) &&
                    string.Equals(Marshal.PtrToStringUni(config.Command), SensorServiceLayout.ServiceCommand, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Marshal.PtrToStringUni(config.Account), SensorServiceLayout.LocalSystem, StringComparison.OrdinalIgnoreCase);
            });
    }

    internal bool HasExpectedClientAccess(SecurityIdentifier user)
    {
        return QueryBuffer(
            (nint buffer, uint size, out uint needed) => QueryServiceObjectSecurity(_service, 5, buffer, size, out needed),
            buffer =>
            {
                var ownerPointer = Marshal.ReadInt32(buffer, 4);
                if (ownerPointer <= 0 ||
                    new SecurityIdentifier(buffer + ownerPointer).Value is not ("S-1-5-18" or "S-1-5-32-544")) return false;
                var daclOffset = Marshal.ReadInt32(buffer, 16);
                if (daclOffset <= 0) return false;
                var daclSize = (ushort)Marshal.ReadInt16(buffer, daclOffset + 2);
                var bytes = new byte[daclSize];
                Marshal.Copy(buffer + daclOffset, bytes, 0, bytes.Length);
                var acl = new RawAcl(bytes, 0);
                var expected = new RawSecurityDescriptor(SensorServiceLayout.ServiceSecurity(user)).DiscretionaryAcl!;
                if (acl.Count != expected.Count) return false;
                for (int i = 0; i < acl.Count; i++)
                {
                    if (acl[i] is not CommonAce actual || expected[i] is not CommonAce rule ||
                        actual.AceFlags != rule.AceFlags || actual.AceQualifier != rule.AceQualifier ||
                        actual.SecurityIdentifier != rule.SecurityIdentifier ||
                        actual.AccessMask != rule.AccessMask && !(rule.AccessMask == 0x10000000 && actual.AccessMask == AllAccess))
                        return false;
                }
                return true;
            });
    }

    internal bool HasMinimumPrivileges() => QueryBuffer(
        (nint buffer, uint size, out uint needed) => QueryServiceConfig2W(_service, 6, buffer, size, out needed),
        buffer =>
        {
            var list = Marshal.ReadIntPtr(buffer);
            const string privilege = "SeChangeNotifyPrivilege";
            return list != 0 && Marshal.PtrToStringUni(list) == privilege &&
                Marshal.ReadInt16(list, (privilege.Length + 1) * sizeof(char)) == 0;
        });

    internal void StartWithoutArguments()
    {
        if (!StartServiceW(_service, 0, 0) && Marshal.GetLastPInvokeError() != AlreadyRunning) throw LastError();
    }

    internal void StopAndWait()
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            var state = Status().State;
            if (state == Stopped) return;
            if (state == Running && !ControlService(_service, 1, out _) &&
                Marshal.GetLastPInvokeError() is not (NotActive or 1061))
                throw LastError();
            Thread.Sleep(100);
        }
        throw new TimeoutException("SensorHost did not stop.");
    }

    internal void SetStartMode(uint mode)
    {
        if (!ChangeServiceConfigW(_service, uint.MaxValue, mode, uint.MaxValue, null, null, 0, null, null, null, null))
            throw LastError();
    }

    internal void Configure(SecurityIdentifier user)
    {
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(SensorServiceLayout.ServiceSecurity(user), 1,
                out var security, out _)) throw LastError();
        try
        {
            if (!SetServiceObjectSecurity(_service, 4, security)) throw LastError();
        }
        finally { _ = LocalFree(security); }

        var privileges = Marshal.StringToHGlobalUni("SeChangeNotifyPrivilege\0");
        try
        {
            var data = new Privileges { Names = privileges };
            if (!ChangePrivileges(_service, 6, ref data)) throw LastError();
        }
        finally { Marshal.FreeHGlobal(privileges); }

        var actions = Marshal.AllocHGlobal(Marshal.SizeOf<FailureAction>() * 2);
        try
        {
            Marshal.StructureToPtr(new FailureAction { Action = 1, Delay = 3000 }, actions, false);
            Marshal.StructureToPtr(new FailureAction(), actions + Marshal.SizeOf<FailureAction>(), false);
            var policy = new FailurePolicy { ResetSeconds = 86400, Count = 2, Actions = actions };
            if (!ChangeFailureActions(_service, 2, ref policy)) throw LastError();
        }
        finally { Marshal.FreeHGlobal(actions); }
        if (!HasExpectedClientAccess(user) || !HasMinimumPrivileges())
            throw new UnauthorizedAccessException("SensorHost service security did not verify.");
    }

    internal void Delete()
    {
        if (!DeleteService(_service) && Marshal.GetLastPInvokeError() != 1072) throw LastError();
    }

    public void Dispose()
    {
        _service.Dispose();
        _manager.Dispose();
    }

    private delegate bool BufferQuery(nint buffer, uint size, out uint needed);

    private static bool QueryBuffer(BufferQuery query, Func<nint, bool> read)
    {
        if (query(0, 0, out var bytes) || Marshal.GetLastPInvokeError() != 122 || bytes is < 1 or > 32768)
            throw LastError();
        var buffer = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (!query(buffer, bytes, out _)) throw LastError();
            return read(buffer);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static Win32Exception LastError() => new(Marshal.GetLastPInvokeError());

    [StructLayout(LayoutKind.Sequential)]
    internal struct ServiceStatus
    {
        public uint Type, State, Controls, ExitCode, ServiceExitCode, Checkpoint, WaitHint, Pid, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BasicStatus
    {
        public uint Type, State, Controls, ExitCode, ServiceExitCode, Checkpoint, WaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Config
    {
        public uint Type, Start, Error;
        public nint Command, Group;
        public uint Tag;
        public nint Dependencies, Account, DisplayName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Privileges { public nint Names; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FailureAction { public uint Action, Delay; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FailurePolicy { public uint ResetSeconds; public nint Reboot, Command; public uint Count; public nint Actions; }

    private sealed class ServiceHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern ServiceHandle OpenSCManagerW(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern ServiceHandle OpenServiceW(ServiceHandle manager, string name, uint access);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern ServiceHandle CreateServiceW(ServiceHandle manager, string name, string displayName,
        uint access, uint type, uint start, uint error, string command, string? group, nint tag, string? dependencies,
        string account, string? password);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatusEx(ServiceHandle service, uint level, out ServiceStatus status, uint size, out uint bytes);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfigW(ServiceHandle service, nint buffer, uint size, out uint bytes);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfig2W(ServiceHandle service, uint level, nint buffer, uint size, out uint bytes);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceObjectSecurity(ServiceHandle service, uint flags, nint buffer, uint size, out uint bytes);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetServiceObjectSecurity(ServiceHandle service, uint flags, nint descriptor);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfigW(ServiceHandle service, uint type, uint start, uint error,
        string? command, string? group, nint tag, string? dependencies, string? account, string? password, string? displayName);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangePrivileges(ServiceHandle service, uint level, ref Privileges data);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeFailureActions(ServiceHandle service, uint level, ref FailurePolicy data);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceW(ServiceHandle service, uint argc, nint argv);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(ServiceHandle service, uint control, out BasicStatus status);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteService(ServiceHandle service);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(nint service);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out nint descriptor, out uint size);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint LocalFree(nint memory);
}
