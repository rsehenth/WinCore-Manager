using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;

namespace WinCoreManager.Tests;

/// <summary>Invented computers for the hardware diagnosis. The visual harness compiles this file too, to show the same results.</summary>
internal static class HardwareDiagnosisScenarios
{
    internal const ulong GiB = 1UL << 30;
    internal static readonly DateTimeOffset At = new(new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Local));
    private const ulong HeatSlowdown = 0x20, HardwareSlowdown = 0x08;
    private const string Whea = "Microsoft-Windows-WHEA-Logger";

    /// <summary>One sensor snapshot. The defaults are an idle healthy computer.</summary>
    internal sealed record Frame(double Load = 12, double? CpuTemperature = 48, double? CpuLimit = 100, double Performance = 100,
        double GpuTemperature = 45, ulong Reasons = 0x1, double Vram = 2, ulong Shared = 0, double Fan = 1100,
        double Available = 16, uint MemoryLoad = 50, double PageReads = 4, bool LowMemory = false);

    internal static readonly IReadOnlyDictionary<string, Func<HardwareFacts>> All = new Dictionary<string, Func<HardwareFacts>>
    {
        ["healthy"] = () => Computer(_ => new()),
        ["memory-pressure"] = () => Computer(_ => new(Available: 0.6, MemoryLoad: 97, PageReads: 3200, LowMemory: true)),
        ["momentary-heat"] = () => Computer(second => new(Load: 95, CpuTemperature: second is 20 or 22 ? 100 : 84)),
        ["persistent-heat"] = () => Computer(second => second < 10 ? new(Load: 97, CpuTemperature: 88)
            : new(Load: 97, CpuTemperature: 100, Performance: 71, GpuTemperature: 88, Reasons: HeatSlowdown, Fan: 0)),
        ["missing-data"] = () => Computer(_ => new(CpuTemperature: 61, CpuLimit: null)) with
        {
            Graphics = [], Boards = [], Events = [], Volumes = [],
            Sources = Sources((DiagnosticSourceKind.Graphics, ReadingState.TimedOut), (DiagnosticSourceKind.Events, ReadingState.Error),
                (DiagnosticSourceKind.Volumes, ReadingState.NoReading)),
        },
        ["no-sensors"] = () => Computer(_ => new()) with { Snapshots = [], Sources = Sources((DiagnosticSourceKind.Sensors, ReadingState.NoReading)) },
        ["incomplete-smart"] = () => Computer(_ => new()) with
        {
            Disks = [Disk(0, "SSD SATA", "SSD", 0, new(ReadingState.Available, DiskHealthState.Unknown, WindowsSmart.AtaSource, [])),
                Disk(1, "USB", null, null, new(ReadingState.Unsupported, DiskHealthState.Unknown, "USB", []))],
        },
        ["contradiction"] = () => Computer(_ => new()) with
        {
            Disks = [Disk(0, "HDD SATA", "HDD", 0, new(ReadingState.Available, DiskHealthState.Critical, WindowsSmart.AtaSource, [])
                { FailurePrediction = new(ReadingState.Available, true), CollectedAt = At })],
            Events = [Event("Microsoft-Windows-MemoryDiagnostics-Results", 1102, 20), Event("Microsoft-Windows-MemoryDiagnostics-Results", 1101, 2)],
        },
        ["isolated-events"] = () => Computer(_ => new()) with
        {
            Events = [Event(Whea, 17, 3), Event("disk", 51, 2), Event("Microsoft-Windows-Kernel-Power", 41, 1, "0"), Event("Display", 4101, 2), Event(Whea, 18, 20),
                Event(Whea, 47, 25)],
        },
        ["recurring-events"] = () => Computer(_ => new()) with
        {
            Events = [.. new[] { 1, 3, 5, 9 }.SelectMany(days => new[] { Event(Whea, 18, days), Event(Whea, 17, days), Event("disk", 153, days, "", "0x1", "0"),
                Event("Microsoft-Windows-Kernel-Power", 41, days, "0"), Event("Display", 4101, days), Event("Ntfs", 55, days) })],
        },
        ["several-gpus"] = () => Computer(_ => new(GpuTemperature: 60)) with
        {
            Graphics = [Gpu("gpu/a", "GPU A", 8 * GiB), Gpu("gpu/b", "GPU B", 128UL << 20), Gpu("gpu/c", "GPU C", 6 * GiB)],
            Events = [Event("Display", 4101, 1)],
        },
        ["failing-disk"] = () => Computer(_ => new()) with
        {
            Disks = [Disk(0, "HDD SATA", "HDD", 0, new(ReadingState.Available, DiskHealthState.Attention, WindowsSmart.AtaSource,
                [new("Pending", "24", null, DiskHealthState.Attention, 24), new("Reallocated", "8", null, DiskHealthState.Attention, 8)], 38) { CollectedAt = At })],
            Events = [Event("disk", 7, 0, @"\Device\Harddisk0\DR0")],
        },
        ["faulty-memory"] = () => Computer(_ => new()) with
        {
            Events = [Event("Microsoft-Windows-MemoryDiagnostics-Results", 1202, 1), Event(Whea, 47, 1)],
        },
        ["standard-user"] = () => Computer(_ => new(CpuTemperature: null)) with
        {
            Snapshots = [.. Computer(_ => new(CpuTemperature: null)).Snapshots.Select(snapshot => snapshot with { Host = new("", null, CpuAccessRequiresElevation: true) })],
            Disks = [Disk(0, "SSD NVMe", "SSD", 0, new(ReadingState.Restricted, DiskHealthState.Unknown, WindowsSmart.NvmeSource, [])
                { TemperatureState = ReadingState.Restricted, WearState = ReadingState.Restricted })],
        },
        ["gpu-power"] = () => Computer(_ => new(Load: 40, GpuTemperature: 70, Reasons: HardwareSlowdown | 0x80, Vram: 7.9, Shared: 2 * GiB)),
        ["devices-and-volumes"] = () => Computer(_ => new()) with
        {
            DeviceProblems = [new("USB", 43, 1), new(null, 28, 2), new("Net", 10, 1), new("Camera", 22, 1), new("Mouse", 45, 1)],
            Volumes = [new("C:", true, 500 * GiB, 9 * GiB, 0, [0xD00F]), new("D:", false, 100 * GiB, 5 * GiB, 0, [0xD00D]), new("E:", false, 4000 * GiB, 15 * GiB, 1, [2])],
        },
    };

    /// <summary>A desktop with one card and one NVMe drive, watched for one minute at the pace of the real session.</summary>
    internal static HardwareFacts Computer(Func<int, Frame> frame, int seconds = 60) => new(DiagnosticProfile.Detailed, At)
    {
        BootedAt = At.AddHours(-5),
        Processors = [new("cpu", HardwareKind.Cpu, "CPU", [Read("cpu", "Message.PhysicalCores", 8u), Read("cpu", "Message.LogicalProcessors", 16u)])],
        Graphics = [Gpu("gpu/a", "GPU A", 8 * GiB)],
        Memory = [new("ram", HardwareKind.Ram, "RAM", [Read("ram", "Message.TotalInstalled", 32 * GiB, "B")])],
        Boards = [new("board", HardwareKind.Board, "Board", [Read("board", "Message.FirmwareVersion", "1.0")])],
        Disks = [Disk(0, "SSD NVMe", "SSD", 0, new(ReadingState.Available, DiskHealthState.Healthy, WindowsSmart.NvmeSource,
            [new("NvmeWarning", "0x00"), new("MediaErrors", "0", null, DiskHealthState.Healthy, 0), new("Spare", "100%")], 41, 97)
            { CollectedAt = At, TemperatureState = ReadingState.Available, WearState = ReadingState.Available }) with
            { Thermal = new("disk/0", "disk/0", ThermalPart.Storage, 60, 70) { DeviceLimit = 80 } }],
        Volumes = [new("C:", true, 500 * GiB, 200 * GiB, 0, [2])],
        Sources = Sources(),
        Snapshots = [.. Enumerable.Range(0, seconds / 2 + 1).Select(step => Snapshot(At.AddSeconds(step * 2 - seconds), frame(step * 2)))],
    };

    internal static SensorSnapshot Snapshot(DateTimeOffset at, Frame frame)
    {
        HardwareReading Sensor(string id, string label, object value, string unit, ThermalPart? part = null, double? limit = null) =>
            HardwareReading.Create(id, label, value, "Fixture", at, unit) with
            { Thermal = part is { } known ? new(id, id, known, 80, 90) { DeviceLimit = limit } : null };
        List<SensorGroup> groups =
        [
            new("cpu/system", "CPU", [Sensor("cpu/system", "Load", frame.Load, "%")]),
            new("gpu/a", "GPU A", [Sensor("gpu/a", "Temperature", frame.GpuTemperature, "°C", ThermalPart.Gpu, 93), Sensor("gpu/a", "Fan", frame.Fan, "RPM"),
                Sensor("gpu/a", LocalizationService.Source("Message.ReportedVRAMUsage"), (ulong)(frame.Vram * GiB), "B")]) { ClockReasons = frame.Reasons },
        ];
        if (frame.CpuTemperature is { } heat) groups.Add(new("cpu/temperature", "CPU", [Sensor("cpu/temperature", "Temperature", heat, "°C", ThermalPart.Cpu, frame.CpuLimit)]));
        return new(at, groups, [])
        {
            Memory = new(new(32 * GiB, (ulong)(frame.Available * GiB), frame.MemoryLoad), at),
            ProcessGpu = new(at, new Dictionary<int, double>()) { AdapterShared = new Dictionary<string, ulong> { ["gpu/a"] = frame.Shared } },
            Counters = new(at) { PerformanceLimit = frame.Performance, Clock = 3600, PageReads = frame.PageReads, Committed = 20d * GiB, CommitLimit = 40d * GiB, LowMemory = frame.LowMemory },
        };
    }

    internal static WindowsEvent Event(string provider, int id, double daysAgo, params string[] data) =>
        new("System", provider, id, 2, At.LocalDateTime.AddDays(-daysAgo).AddMinutes(-30), "", data);

    internal static PhysicalDiskHealth Disk(int number, string name, string? type, uint? health, DiskHealthSample sample) => new(
        new($"disk/{number}", HardwareKind.Disk, name, [Read($"disk/{number}", "Message.Type", type),
            Read($"disk/{number}", "Message.ReportedHealth", WindowsStorageProvider.Health(health)), Read($"disk/{number}", "Message.SerialNumber", "SECRET-SERIAL")]), sample);

    private static HardwareDevice Gpu(string id, string name, ulong memory) =>
        new(id, HardwareKind.Gpu, name, [Read(id, "Message.DedicatedVideoMemory", memory, "B")]);

    private static HardwareReading Read(string id, string label, object? value, string unit = "") =>
        HardwareReading.Create(id, LocalizationService.Source(label), value, "Fixture", At, unit);

    private static IReadOnlyList<DiagnosticSource> Sources(params (DiagnosticSourceKind Kind, ReadingState State)[] broken) =>
        [.. Enum.GetValues<DiagnosticSourceKind>().Select(kind => new DiagnosticSource(kind,
            broken.Where(entry => entry.Kind == kind).Select(entry => (ReadingState?)entry.State).FirstOrDefault() ?? ReadingState.Available, TimeSpan.Zero))];
}
