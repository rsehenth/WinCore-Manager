using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>
/// The state of the PC at one moment of a capture. Null always means "not measured". Everything the hardware services of WinCore
/// already read comes from them; <see cref="SystemLoad"/> adds only what they do not have.
/// </summary>
internal sealed record SystemReading
{
    public double? CpuLoad { get; init; }
    /// <summary>Load of the busiest logical processor, in percent.</summary>
    public double? BusiestCore { get; init; }
    /// <summary>Load of the busiest thread of the game, in percent of one processor. Windows may move it, so no single processor has to look full.</summary>
    public double? GameThread { get; init; }
    /// <summary>Mean clock of the processors that are working, in MHz. The hardware services only have the nominal clock on many processors.</summary>
    public double? CpuClock { get; init; }
    public double? CpuTemperature { get; init; }
    public double? GpuLoad { get; init; }
    public double? GpuClock { get; init; }
    public double? GpuTemperature { get; init; }
    public double? GpuPower { get; init; }
    public double? GpuMemoryUsed { get; init; }
    public double? MemoryLoad { get; init; }
    public double? MemoryAvailable { get; init; }
    /// <summary>Windows itself reports that memory is running low.</summary>
    public bool? MemoryLow { get; init; }
    /// <summary>Share of the time in which the volume of the game had requests in progress, and its transfer rate in bytes per second.</summary>
    public double? DiskActive { get; init; }
    public double? DiskRate { get; init; }
    /// <summary>Bytes per second the game itself read or wrote through files.</summary>
    public double? GameFileRate { get; init; }

    /// <summary>Joins both sources. A sensor sample older than a few seconds is no longer the current state.</summary>
    internal static SystemReading From(TelemetrySample? sensors, SystemReading load, DateTimeOffset now) =>
        sensors is null || now - sensors.At > TimeSpan.FromSeconds(6) ? load : load with
        {
            CpuLoad = sensors.CpuLoad, CpuTemperature = sensors.CpuTemp, GpuLoad = sensors.GpuLoad, GpuClock = sensors.GpuClock,
            GpuTemperature = sensors.GpuTemp, GpuPower = sensors.GpuPower, GpuMemoryUsed = sensors.GpuMemoryUsed,
            MemoryLoad = sensors.MemoryLoad, MemoryAvailable = sensors.MemoryAvailable,
        };
}

/// <summary>Light counters read once per second, only while a capture runs: load per processor, the volume of the game and its file traffic.</summary>
internal sealed class SystemLoad : IDisposable
{
    private readonly SafeProcessHandle _process;
    private readonly SafeFileHandle? _volume;
    private readonly nint _lowMemory;
    private readonly nint _clocks, _performance, _frequency;
    private readonly byte[] _cores = new byte[Environment.ProcessorCount * CoreSize];
    private const int CoreSize = 48;
    private const int ProcessHeader = 256, ThreadSize = 80, LargestProcessList = 64 * 1024 * 1024;
    private readonly ProcessIdentity _game;
    private byte[] _processes = new byte[1 << 20];
    private Dictionary<(long Id, long Created), long> _threads = [];
    private long _threadsAt;
    private long[]? _idle, _busy;
    private (long Idle, long Bytes, long Time)? _disk;
    private (ulong Bytes, long Time)? _files;

    internal SystemLoad(ProcessIdentity game, string path)
    {
        _game = game;
        _process = ProcessNative.Open(ProcessNative.Query, false, game.Pid);
        if (!_process.IsInvalid && (!ProcessNative.Times(_process, out var created, out _, out _, out _) || created != game.Created)) _process.Dispose();
        // Reading the counters needs no access to the volume itself, and so no administrator rights.
        if (path is [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', ..]) _volume = CreateFileW($@"\\.\{path[..2]}", 0, 3, 0, 3, 0, 0);
        _lowMemory = CreateMemoryResourceNotification(0);
        if (PdhOpenQueryW(0, 0, out _clocks) == 0)
        {
            _ = PdhAddEnglishCounterW(_clocks, @"\Processor Information(_Total)\% Processor Performance", 0, out _performance);
            _ = PdhAddEnglishCounterW(_clocks, @"\Processor Information(_Total)\Processor Frequency", 0, out _frequency);
        }
        Read();
    }

    /// <summary>Rates since the previous call. The first call only takes the starting point.</summary>
    internal SystemReading Read()
    {
        var now = Stopwatch.GetTimestamp();
        var disk = Disk();
        return new()
        {
            BusiestCore = Busiest(),
            GameThread = Thread(),
            CpuClock = Clock(),
            MemoryLow = _lowMemory != 0 && QueryMemoryResourceNotification(_lowMemory, out var low) ? low : null,
            DiskActive = disk?.Active,
            DiskRate = disk?.Rate,
            GameFileRate = Files(now),
        };
    }

    // SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION: idle, kernel (which includes idle) and user time of each processor.
    // shortcut: covers one processor group (64 logical processors), extend with NtQuerySystemInformationEx if such PCs matter.
    private double? Busiest()
    {
        if (NtQuerySystemInformation(8, _cores, _cores.Length, out var size) < 0 || size < CoreSize) return null;
        var count = size / CoreSize;
        var values = MemoryMarshal.Cast<byte, long>(_cores.AsSpan(0, count * CoreSize));
        double? busiest = null;
        var (idle, busy) = (new long[count], new long[count]);
        for (var core = 0; core < count; core++)
        {
            idle[core] = values[core * 6];
            busy[core] = values[core * 6 + 1] + values[core * 6 + 2];
            if (_idle is null || _busy is null || _idle.Length != count || busy[core] <= _busy[core]) continue;
            var load = 100 * (1 - (idle[core] - _idle[core]) / (double)(busy[core] - _busy[core]));
            busiest = Math.Max(busiest ?? 0, Math.Clamp(load, 0, 100));
        }
        (_idle, _busy) = (idle, busy);
        return busiest;
    }

    // SYSTEM_PROCESS_INFORMATION of every process, each followed by its threads. It needs no access to the game itself.
    private double? Thread()
    {
        int status, size;
        while ((status = NtQuerySystemInformation(5, _processes, _processes.Length, out size)) == unchecked((int)0xC0000004) && size < LargestProcessList) _processes = new byte[size + (1 << 18)];
        if (status != 0) return null;
        var now = Stopwatch.GetTimestamp();
        var current = new Dictionary<(long, long), long>();
        double? busiest = null;
        for (var at = 0; at >= 0 && at + ProcessHeader <= size;)
        {
            var process = _processes.AsSpan(at, size - at);
            if (BitConverter.ToInt64(process[80..]) == _game.Pid && BitConverter.ToInt64(process[32..]) == _game.Created)
            {
                var elapsed = Stopwatch.GetElapsedTime(_threadsAt, now).Ticks;
                for (var (left, thread) = (BitConverter.ToInt32(process[4..]), ProcessHeader); left > 0 && thread + ThreadSize <= process.Length; left--, thread += ThreadSize)
                {
                    var key = (BitConverter.ToInt64(process[(thread + 48)..]), BitConverter.ToInt64(process[(thread + 16)..]));
                    var used = BitConverter.ToInt64(process[thread..]) + BitConverter.ToInt64(process[(thread + 8)..]);
                    current[key] = used;
                    if (_threads.TryGetValue(key, out var before)) busiest = Math.Max(busiest ?? 0, Math.Clamp(100d * (used - before) / elapsed, 0, 100));
                }
                break;
            }
            var next = BitConverter.ToInt32(process);
            if (next <= 0) break;
            at += next;
        }
        (_threads, _threadsAt) = (current, now);
        return busiest;
    }

    private double? Clock() =>
        _clocks != 0 && PdhCollectQueryData(_clocks) == 0 && Value(_performance) is { } percent && Value(_frequency) is { } nominal ? nominal * percent / 100 : null;

    // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100: a processor above its nominal clock reads more than 100%.
    private static double? Value(nint counter) =>
        counter != 0 && PdhGetFormattedCounterValue(counter, 0x8200, 0, out var value) == 0 && value.Number > 0 ? value.Number : null;

    private (double Active, double Rate)? Disk()
    {
        if (_volume is not { IsInvalid: false }) return null;
        var data = new long[11]; // DISK_PERFORMANCE, 88 bytes
        if (!DeviceIoControl(_volume, 0x00070020, 0, 0, data, 88, out _, 0)) return null; // IOCTL_DISK_PERFORMANCE
        var current = (Idle: data[4], Bytes: data[0] + data[1], Time: data[7]);
        var before = _disk;
        _disk = current;
        if (before is not { } last || current.Time <= last.Time) return null;
        var elapsed = (double)(current.Time - last.Time); // 100 ns
        return (Math.Clamp(100 * (1 - (current.Idle - last.Idle) / elapsed), 0, 100), Math.Max(0, current.Bytes - last.Bytes) / (elapsed / 1e7));
    }

    private double? Files(long now)
    {
        if (_process.IsInvalid || _process.IsClosed || !ProcessNative.Io(_process, out var counters)) return null;
        var before = _files;
        var bytes = counters.ReadBytes + counters.WriteBytes;
        _files = (bytes, now);
        return before is { } last && now > last.Time && bytes >= last.Bytes ? (bytes - last.Bytes) / Stopwatch.GetElapsedTime(last.Time, now).TotalSeconds : null;
    }

    public void Dispose()
    {
        _process.Dispose();
        _volume?.Dispose();
        if (_lowMemory != 0) CloseHandle(_lowMemory);
        if (_clocks != 0) _ = PdhCloseQuery(_clocks);
    }

    [DllImport("ntdll.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQuerySystemInformation(int kind, byte[] data, int size, out int returned);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, nint input, uint inputSize, [Out] long[] output, uint outputSize, out uint returned, nint overlapped);
    [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint CreateMemoryResourceNotification(int kind);
    [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryMemoryResourceNotification(nint notification, [MarshalAs(UnmanagedType.Bool)] out bool low);
    [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct CounterValue
    {
        [FieldOffset(8)] public double Number;
    }

    [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PdhOpenQueryW(nint source, nint user, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PdhAddEnglishCounterW(nint query, string path, nint user, out nint counter);
    [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PdhCollectQueryData(nint query);
    [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PdhGetFormattedCounterValue(nint counter, uint format, nint type, out CounterValue value);
    [DllImport("pdh.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PdhCloseQuery(nint query);
}

/// <summary>
/// What a capture was made on. It holds model names and versions only: no path, account, serial number or identifier of the PC.
/// </summary>
internal sealed record CaptureEnvironment
{
    public string Executable { get; init; } = "";
    public string? GameVersion { get; init; }
    public string? Cpu { get; init; }
    public string? Gpu { get; init; }
    public string? GpuDriver { get; init; }
    public double? GpuMemory { get; init; }
    public double? Memory { get; init; }
    public string? Windows { get; init; }
    /// <summary>Size of the game window in pixels. The game may render at another resolution and scale it.</summary>
    public string? WindowSize { get; init; }
    public double? RefreshRate { get; init; }
    public string Engine { get; init; } = $"PresentMon {PresentMonComponent.Version}";

    internal static CaptureEnvironment Read(ProcessIdentity game, string path)
    {
        var graphics = Attempt(() => new DxgiGraphicsAdapters().Read(CancellationToken.None).Where(item => (item.Flags & 2) == 0).MaxBy(item => item.DedicatedBytes));
        var window = Attempt(() => Window(game.Pid));
        return new()
        {
            Executable = Path.GetFileName(path),
            GameVersion = Attempt(() => FileVersionInfo.GetVersionInfo(path).FileVersion?.Trim() is { Length: > 0 } version ? version[..Math.Min(version.Length, 60)] : null),
            Cpu = Attempt(() => (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string)?.Trim()),
            Gpu = graphics?.Name,
            GpuDriver = graphics is null ? null : Attempt(() => Driver(graphics.Pci)),
            GpuMemory = graphics?.DedicatedBytes,
            Memory = Attempt(() => (double?)MemoryBenchmark.TotalPhysical()),
            Windows = Attempt(() => $"Windows {(Environment.OSVersion.Version.Build >= 22000 ? 11 : 10)} {Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion", "")} ({Environment.OSVersion.Version.Build})"),
            WindowSize = window?.Size,
            RefreshRate = window?.Refresh,
        };
    }

    // One value that cannot be read leaves a blank and never stops a capture.
    private static T? Attempt<T>(Func<T?> read)
    {
        try { return read(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or ExternalException or InvalidOperationException or ArgumentException)
        {
            DiagnosticTrace.Operation("gamingboost.capture.environment", error, "value left blank");
            return default;
        }
    }

    private static string? Driver(PciModel model)
    {
        using var adapters = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        foreach (var name in adapters?.GetSubKeyNames() ?? [])
        {
            if (name.Length != 4) continue;
            using var adapter = adapters!.OpenSubKey(name);
            if (adapter?.GetValue("MatchingDeviceId") is string id && id.Contains($"VEN_{model.Vendor:X4}&DEV_{model.Device:X4}", StringComparison.OrdinalIgnoreCase))
                return adapter.GetValue("DriverVersion") as string;
        }
        return null;
    }

    private static (string Size, double? Refresh)? Window(int pid)
    {
        if (!ProcessNative.GetWindows(CancellationToken.None).TryGetValue(pid, out var window) || !GetClientRect(window, out var area)) return null;
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
        var mode = new byte[220]; // DEVMODEW: its size at 68, the refresh rate at 184
        BitConverter.TryWriteBytes(mode.AsSpan(68), (ushort)mode.Length);
        double? refresh = GetMonitorInfoW(MonitorFromWindow(window, 2), ref monitor) && EnumDisplaySettingsW(monitor.Device, -1, mode) &&
            BitConverter.ToInt32(mode, 184) is var rate and > 1 ? rate : null;
        return ($"{area.Right} × {area.Bottom}", refresh);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Area { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        internal int Size;
        internal Area Monitor, Work;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Device;
    }

    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint window, out Area area);
    [DllImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint MonitorFromWindow(nint window, uint fallback);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettingsW(string device, int mode, byte[] settings);
}
