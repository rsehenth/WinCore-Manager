using System.Runtime.InteropServices;
using System.ComponentModel;
using System.IO;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.WindowsFeatures;

internal static class WindowsOptimizationProbes
{
    internal static bool ReadTransparency()
    {
        const string runtimeClass = "Windows.UI.ViewManagement.UISettings";
        Marshal.ThrowExceptionForHR(RoInitialize(1)); // The acquisition runs on an MTA worker.
        try
        {
            Marshal.ThrowExceptionForHR(WindowsCreateString(runtimeClass, runtimeClass.Length, out var name));
            try
            {
                Marshal.ThrowExceptionForHR(RoActivateInstance(name, out var instance));
                try
                {
                    var settingsId = new Guid("52bb3002-919b-4d6b-9b78-8dd66ff4b93b"); // IUISettings4
                    Marshal.ThrowExceptionForHR(Marshal.QueryInterface(instance, in settingsId, out var settings));
                    try
                    {
                        // get_AdvancedEffectsEnabled follows the six IInspectable slots in the SDK ABI.
                        var vtable = Marshal.ReadIntPtr(settings);
                        var get = Marshal.GetDelegateForFunctionPointer<ReadAdvancedEffects>(Marshal.ReadIntPtr(vtable, 6 * IntPtr.Size));
                        Marshal.ThrowExceptionForHR(get(settings, out var value));
                        return value != 0;
                    }
                    finally { Marshal.Release(settings); }
                }
                finally { Marshal.Release(instance); }
            }
            finally { WindowsDeleteString(name); }
        }
        finally { RoUninitialize(); }
    }

    internal static OptimizationObservation ReadSearch()
    {
        // Avoid activating the COM catalog when Windows Search is stopped or its state is unknown.
        using var scm = OpenSCManagerW(null, null, 1);
        if (scm.IsInvalid) return OptimizationObservation.Unavailable;
        using var search = OpenServiceW(scm, "WSearch", 4);
        if (search.IsInvalid)
            return Marshal.GetLastWin32Error() == 1060 ? OptimizationObservation.Unsupported : OptimizationObservation.Unavailable;
        if (!QueryServiceStatus(search, out var status)) return OptimizationObservation.Unavailable;
        if (status.State == 1)
            return new(OptimizationState.Unavailable, LocalizationService.Source("Optimization.SearchStopped"));
        if (status.State != 4)
            return new(OptimizationState.Unavailable, LocalizationService.Source("Optimization.SearchServiceTransition"));

        var type = Type.GetTypeFromCLSID(new("7D096C5F-AC08-4F1F-BEB7-5C22C517CE39"), throwOnError: true)!;
        var searchManager = (ISearchManager)Activator.CreateInstance(type)!;
        try
        {
            searchManager.GetCatalog("SystemIndex", out var catalog);
            try
            {
                catalog.GetCatalogStatus(out var activity, out _);
                catalog.NumberOfItems(out var count);
                var activityKey = activity switch
                {
                    0 => "Optimization.IndexIdle",
                    1 => "Optimization.IndexPaused",
                    2 => "Optimization.IndexRecovering",
                    3 or 4 => "Optimization.IndexCrawling",
                    5 => "Optimization.IndexNotifying",
                    6 => "Optimization.IndexStopping",
                    _ => "Optimization.Unknown",
                };
                return new(OptimizationState.Observed,
                    LocalizationService.Source("Optimization.IndexDetails", LocalizationService.Source(activityKey), count));
            }
            finally { Marshal.ReleaseComObject(catalog); }
        }
        finally { Marshal.ReleaseComObject(searchManager); }
    }

    internal static OptimizationObservation ReadHibernation()
    {
        var current = ReadHibernationConfiguration();
        return DescribeHibernation(current.S4, current.FilePresent, current.FileType, current.FastStartupAvailable,
            current.HibernateAllowed, current.ConfiguredSize, current.Enabled == 0);
    }

    internal static HibernationConfiguration ReadHibernationConfiguration()
    {
        if (!GetPwrCapabilities(out var capabilities)) throw new Win32Exception(50);
        using var power = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
        using var sessionPower = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power");
        using var flyout = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FlyoutMenuSettings");
        return new(capabilities.SystemS4 != 0, capabilities.HiberFilePresent != 0, capabilities.HiberFileType,
            IsPwrHibernateAllowed(), capabilities.Hiberboot != 0, ReadPowerDword(power, "HibernateEnabled", 1),
            ReadPowerDword(power, "HiberFileSizePercent", 100), ReadPowerDword(sessionPower, "HiberbootEnabled", 1),
            ReadPowerDword(flyout, "ShowHibernateOption", 1));
    }

    private static int? ReadPowerDword(RegistryKey? key, string name, int maximum) => key?.GetValue(name) switch
    {
        null => null,
        int number when number >= 0 && number <= maximum => number,
        _ => throw new InvalidDataException("Invalid hibernation configuration value."),
    };

    internal static OptimizationObservation DescribeHibernation(bool s4, bool file, byte fileType, bool fastStartup,
        bool hibernateAllowed, int? sizePercent, bool explicitlyDisabled = false)
    {
        var state = (s4, file, fileType, hibernateAllowed) switch
        {
            (true, true, 2, true) => OptimizationState.Enabled,
            (_, true, 1, false) => OptimizationState.Partial,
            (true, false, 0, false) => OptimizationState.Disabled,
            (false, false, 0, false) when explicitlyDisabled => OptimizationState.Disabled,
            (false, false, 0, false) => OptimizationState.Unavailable,
            _ => OptimizationState.Unknown,
        };
        var typeKey = (file, fileType) switch
        {
            (false, 0) => "Optimization.HiberFileAbsent",
            (true, 1) => "Optimization.HiberFileReduced",
            (true, 2) => "Optimization.HiberFileFull",
            _ => "Optimization.Unknown",
        };
        var size = (file, sizePercent) switch
        {
            (true, 0) => LocalizationService.Source("Optimization.HiberSizeAutomatic"),
            (true, > 0) => LocalizationService.Source("Optimization.HiberSizePercent", sizePercent.Value),
            _ => LocalizationService.Source("Optimization.Unknown"),
        };
        return new(state, LocalizationService.Source("Optimization.HiberDetails",
            LocalizationService.Source(typeKey), size, LocalizationService.Source(fastStartup
                ? "Optimization.HiberBootAvailable" : "Optimization.HiberBootUnavailable")));
    }

    // Windows 10+ SYSTEM_POWER_CAPABILITIES, winnt.h. All fields before BatteryScale are 1-byte values.
    [StructLayout(LayoutKind.Explicit, Size = 76)]
    private struct PowerCapabilities
    {
        [FieldOffset(6)] internal byte SystemS4;
        [FieldOffset(8)] internal byte HiberFilePresent;
        [FieldOffset(18)] internal byte Hiberboot;
        [FieldOffset(22)] internal byte HiberFileType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        private uint Type;
        internal uint State;
        private uint ControlsAccepted, Win32ExitCode, ServiceExitCode, CheckPoint, WaitHint;
    }

    private sealed class ServiceHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    // Only the read methods are called. Gap counts follow the inherited IUnknown ABI in SearchAPI.h.
    [ComImport, Guid("AB310581-AC80-11D1-8DF3-00C04FB6EF69"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISearchManager
    {
        void _VtblGap1_7();
        void GetCatalog([MarshalAs(UnmanagedType.LPWStr)] string name, out ISearchCatalogManager catalog);
    }

    [ComImport, Guid("AB310581-AC80-11D1-8DF3-00C04FB6EF50"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISearchCatalogManager
    {
        void _VtblGap1_3();
        void GetCatalogStatus(out int status, out int pausedReason);
        void _VtblGap2_8();
        void NumberOfItems(out int count);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int ReadAdvancedEffects(nint instance, out byte value);

    [DllImport("combase.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RoInitialize(uint type);
    [DllImport("combase.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void RoUninitialize();
    [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WindowsCreateString(string source, int length, out nint value);
    [DllImport("combase.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WindowsDeleteString(nint value);
    [DllImport("combase.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RoActivateInstance(nint name, out nint instance);

    [DllImport("powrprof.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool GetPwrCapabilities(out PowerCapabilities capabilities);
    [DllImport("powrprof.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool IsPwrHibernateAllowed();

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern ServiceHandle OpenSCManagerW(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern ServiceHandle OpenServiceW(ServiceHandle manager, string service, uint access);
    [DllImport("advapi32.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(ServiceHandle service, out ServiceStatus status);
    [DllImport("advapi32.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(nint handle);
}
