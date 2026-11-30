// Derived from StellarHub stellarhub/engine/drivers.py (present_devices, _devices_for).
// Copyright Esteban Arosemena and StellarHub contributors. GPL-3.0-only.
// WinCore uses SetupAPI for both known and connected devices and retains every matching ID.
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace WinCoreManager.Services.Functional;

internal static class DriverSetupApi
{
    private const uint AllClasses = 4, Present = 2;
    private const int InvalidData = 13, InsufficientBuffer = 122, NoMoreItems = 259;
    internal sealed record Device(string Name, string Ids, string? DeviceClass, bool Present);

    internal static Dictionary<string, Device> Read(CancellationToken token)
    {
        var result = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase);
        ReadSet(AllClasses, result, token);
        ReadSet(AllClasses | Present, result, token);
        return result;
    }

    private static void ReadSet(uint flags, Dictionary<string, Device> result, CancellationToken token)
    {
        var handle = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, flags);
        if (handle == new IntPtr(-1)) throw new Win32Exception();
        try
        {
            for (uint index = 0; ; index++)
            {
                token.ThrowIfCancellationRequested();
                var data = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
                if (!SetupDiEnumDeviceInfo(handle, index, ref data))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == NoMoreItems) break;
                    throw new Win32Exception(error);
                }

                var instance = new StringBuilder(512);
                if (!SetupDiGetDeviceInstanceId(handle, ref data, instance, (uint)instance.Capacity, out _))
                    throw new Win32Exception();
                var id = instance.ToString();
                var isPresent = (flags & Present) != 0;
                if (isPresent && result.TryGetValue(id, out var known))
                {
                    result[id] = known with { Present = true };
                    continue;
                }
                var ids = ReadProperty(handle, ref data, 1).Concat(ReadProperty(handle, ref data, 2));
                var name = ReadProperty(handle, ref data, 12).FirstOrDefault() ??
                    ReadProperty(handle, ref data, 0).FirstOrDefault() ?? id;
                result[id] = new(name, string.Join('\n', ids.Distinct(StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.OrdinalIgnoreCase)), ReadProperty(handle, ref data, 7).FirstOrDefault(), isPresent);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(handle); }
    }

    private static string[] ReadProperty(IntPtr handle, ref DeviceInfo data, uint property)
    {
        var buffer = new byte[512];
        if (!SetupDiGetDeviceRegistryProperty(handle, ref data, property, out _, buffer, (uint)buffer.Length, out var length))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == InvalidData) return [];
            if (error != InsufficientBuffer || length > 65536) throw new Win32Exception(error);
            buffer = new byte[length];
            if (!SetupDiGetDeviceRegistryProperty(handle, ref data, property, out _, buffer, (uint)buffer.Length, out length))
                throw new Win32Exception();
        }
        return Encoding.Unicode.GetString(buffer, 0, (int)length)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        internal uint Size;
        internal Guid ClassGuid;
        internal uint DeviceInstance;
        internal UIntPtr Reserved;
    }

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr devices, uint index, ref DeviceInfo device);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetupDiGetDeviceInstanceId(IntPtr devices, ref DeviceInfo device, StringBuilder id,
        uint size, out uint required);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr devices, ref DeviceInfo device, uint property,
        out uint type, [Out] byte[] value, uint size, out uint required);

    [DllImport("setupapi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);
}
