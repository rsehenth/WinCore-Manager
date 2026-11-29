using System.Diagnostics;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCore.SensorContracts;

namespace WinCore.SensorHost;

/// <summary>Read-only LHM collector adapted from the standalone SensorHost prototype.</summary>
internal sealed class SensorReader(string hostVersion) : IDisposable
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMilliseconds(900);
    private Computer? _computer;
    private SensorSnapshot? _cached;
    private long _sampledAt;

    public SensorSnapshot Status()
    {
        var (version, state) = PawnIoStatus();
        return new(DateTimeOffset.UtcNow, hostVersion, true, version, state, [], null);
    }

    public SensorSnapshot Read()
    {
        if (_cached is { } cached && Stopwatch.GetElapsedTime(_sampledAt) < CacheLifetime)
            return cached;

        _cached = ReadCore();
        _sampledAt = Stopwatch.GetTimestamp();
        return _cached;
    }

    private SensorSnapshot ReadCore()
    {
        var status = Status();
        if (status.PawnIoState != SensorState.Ok)
        {
            Dispose();
            return status;
        }

        try { _computer ??= Open(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return status with { Error = "collector_unavailable" };
        }

        var readings = new List<SensorReading>();
        foreach (var hardware in _computer.Hardware)
            Collect(hardware, readings);

        return status with { At = DateTimeOffset.UtcNow, Readings = readings };
    }

    private static void Collect(IHardware hardware, List<SensorReading> readings)
    {
        if (readings.Count >= SensorProtocol.MaxReadings) return;
        SensorArea? area = hardware.HardwareType switch
        {
            HardwareType.Cpu => SensorArea.Cpu,
            HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => SensorArea.Motherboard,
            _ => null
        };
        if (area is null) return;

        var hardwareId = Limit(hardware.Identifier.ToString());
        var hardwareName = Limit(hardware.Name);
        try
        {
            hardware.Update();
            foreach (var sensor in hardware.Sensors)
            {
                if (sensor.SensorType != SensorType.Temperature) continue;
                if (readings.Count >= SensorProtocol.MaxReadings) break;

                var value = sensor.Value;
                var valid = value is >= -30 and <= 150;
                readings.Add(new(Limit(sensor.Identifier.ToString()), area.Value, Limit(sensor.Name),
                    valid ? value : null, valid ? SensorState.Ok : SensorState.Unavailable,
                    valid ? null : "no_reading", hardwareId, hardwareName));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (readings.Count < SensorProtocol.MaxReadings)
                readings.Add(new(Limit(hardwareId + "/update"), area.Value, hardwareName,
                    null, SensorState.Error, "hardware_update", hardwareId, hardwareName));
        }

        foreach (var child in hardware.SubHardware)
            Collect(child, readings);
    }

    private static string Limit(string value) => value.Length switch
    {
        0 => "Unknown",
        > 88 => value[..88],
        _ => value
    };

    private static Computer Open()
    {
        var computer = new Computer { IsCpuEnabled = true, IsMotherboardEnabled = true };
        try
        {
            computer.Open();
            return computer;
        }
        catch
        {
            computer.Close();
            throw;
        }
    }

    private static (string? Version, SensorState State) PawnIoStatus()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            if (key is null) return (null, SensorState.Unsupported);
            var version = key.GetValue("DisplayVersion") as string;
            if (!Version.TryParse(version, out var parsed) || parsed < new Version(2, 2))
                return (version is { Length: <= 40 } ? version : null, SensorState.Unsupported);

            // Probe access to the existing device only. LHM owns its driver handle.
            using var handle = CreateFileW(@"\\?\GLOBALROOT\Device\PawnIO", 0xC0000000, 3, 0, 3, 0, 0);
            if (!handle.IsInvalid) return (version, SensorState.Ok);

            return (version, Marshal.GetLastPInvokeError() is 5 or 1314 ? SensorState.Restricted : SensorState.Error);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (null, SensorState.Error);
        }
    }

    public void Dispose()
    {
        try { _computer?.Close(); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        _computer = null;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint sharing, nint security, uint creation, uint flags, nint template);
}
