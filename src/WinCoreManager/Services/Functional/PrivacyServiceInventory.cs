using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services.Functional;

public enum ServiceRunState { Running, Stopped, Pending, Unavailable }
public enum ServiceStartMode { Automatic, AutomaticDelayed, Manual, Disabled, Unknown }
public sealed record ServiceReading(string Name, ServiceRunState State, ServiceStartMode StartMode);

internal interface IServiceInventoryPlatform
{
    ServiceReading Read(string name);
}

internal sealed class PrivacyServiceInventory(IServiceInventoryPlatform platform)
{
    internal static readonly string[] Catalog = ["DiagTrack", "dmwappushservice", "RetailDemo", "MapsBroker", "RemoteRegistry", "WerSvc", "Spooler", "SysMain", "WSearch", "XboxGipSvc", "XblAuthManager", "XblGameSave", "XboxNetApiSvc", "lfsvc", "PhoneSvc", "WbioSrvc"];

    internal Task<IReadOnlyList<ServiceReading>> ReadAsync(CancellationToken token) => Task.Run<IReadOnlyList<ServiceReading>>(() =>
        Catalog.Select(name => { token.ThrowIfCancellationRequested(); return platform.Read(name); }).ToArray(), token);
}

internal sealed class WindowsServiceInventory : IServiceInventoryPlatform
{
    public ServiceReading Read(string name)
    {
        if (!PrivacyServiceInventory.Catalog.Contains(name, StringComparer.Ordinal)) throw new ArgumentException("Unknown service", nameof(name));
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) return Unavailable(name);
        using var service = OpenService(manager, name, 0x0001 | 0x0004);
        if (service.IsInvalid) return Unavailable(name);
        var status = new ServiceStatusProcess();
        var state = QueryServiceStatusEx(service, 0, ref status, Marshal.SizeOf<ServiceStatusProcess>(), out _)
            ? status.CurrentState switch { 1 => ServiceRunState.Stopped, 4 => ServiceRunState.Running, >= 2 and <= 7 => ServiceRunState.Pending, _ => ServiceRunState.Unavailable }
            : ServiceRunState.Unavailable;
        QueryServiceConfig(service, IntPtr.Zero, 0, out var needed);
        if (needed <= 0 || needed > 1024 * 1024) return new(name, state, ServiceStartMode.Unknown);
        var buffer = Marshal.AllocHGlobal(needed);
        try
        {
            if (!QueryServiceConfig(service, buffer, needed, out _)) return new(name, state, ServiceStartMode.Unknown);
            var config = Marshal.PtrToStructure<ServiceConfig>(buffer);
            var mode = config.StartType switch { 2 => ServiceStartMode.Automatic, 3 => ServiceStartMode.Manual, 4 => ServiceStartMode.Disabled, _ => ServiceStartMode.Unknown };
            if (mode == ServiceStartMode.Automatic)
            {
                var delayed = new DelayedInfo();
                if (!QueryServiceConfig2(service, 3, ref delayed, Marshal.SizeOf<DelayedInfo>(), out _)) mode = ServiceStartMode.Unknown;
                else if (delayed.Delayed != 0) mode = ServiceStartMode.AutomaticDelayed;
            }
            return new(name, state, mode);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static ServiceReading Unavailable(string name) => new(name, ServiceRunState.Unavailable, ServiceStartMode.Unknown);
    [StructLayout(LayoutKind.Sequential)] private struct ServiceConfig { public uint ServiceType, StartType, ErrorControl; public IntPtr BinaryPathName, LoadOrderGroup; public uint TagId; public IntPtr Dependencies, ServiceStartName, DisplayName; }
    [StructLayout(LayoutKind.Sequential)] private struct ServiceStatusProcess { public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint, ProcessId, ServiceFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct DelayedInfo { public int Delayed; }
    private sealed class ServiceHandle : SafeHandleZeroOrMinusOneIsInvalid { private ServiceHandle() : base(true) { } protected override bool ReleaseHandle() => CloseServiceHandle(handle); }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ServiceHandle OpenService(ServiceHandle manager, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryServiceStatusEx(ServiceHandle service, int level, ref ServiceStatusProcess status, int size, out int needed);
    [DllImport("advapi32.dll", EntryPoint = "QueryServiceConfigW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryServiceConfig(ServiceHandle service, IntPtr config, int size, out int needed);
    [DllImport("advapi32.dll", EntryPoint = "QueryServiceConfig2W", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryServiceConfig2(ServiceHandle service, int level, ref DelayedInfo config, int size, out int needed);
}
