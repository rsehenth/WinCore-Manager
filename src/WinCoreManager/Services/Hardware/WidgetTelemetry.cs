using WinCoreManager.Localization;

namespace WinCoreManager.Services.Hardware;

internal sealed class SampleHistory
{
    internal const int Capacity = 60;
    private readonly double?[] _samples = new double?[Capacity];
    private readonly DateTimeOffset?[] _times = new DateTimeOffset?[Capacity];
    private int _next;
    private DateTimeOffset? _lastSample;
    internal int Count { get; private set; }
    internal int Revision { get; private set; }
    internal double? Current { get; private set; }
    internal DateTimeOffset? LastSampleAt => _lastSample;
    internal double? this[int index] => _samples[(_next - Count + Capacity + index) % Capacity];
    internal DateTimeOffset? TimeAt(int index) => _times[(_next - Count + Capacity + index) % Capacity];

    internal bool Record(double? value, DateTimeOffset? time)
    {
        if (value.HasValue && (time is null || time <= _lastSample)) return false;
        if (!value.HasValue && !Current.HasValue) return false;
        if (value.HasValue) _lastSample = time;
        _samples[_next] = Current = value;
        _times[_next] = value.HasValue ? time : null;
        _next = (_next + 1) % Capacity;
        Count = Math.Min(Count + 1, Capacity);
        Revision++;
        return true;
    }

    internal void Reset()
    {
        _next = Count = 0;
        _lastSample = null;
        Current = null;
        Revision++;
    }

    internal bool Expire(DateTimeOffset now, int seconds) =>
        _lastSample is { } at && (at < now.AddSeconds(-seconds) || at > now.AddSeconds(2)) && Record(null, null);
}

internal sealed class WidgetTelemetry
{
    private string? _cpuId, _gpuId, _volumeId;
    internal string? CpuName { get; private set; }
    internal string? GpuName { get; private set; }
    internal string? GpuId => _gpuId;
    internal string? VolumeName => _volumeId;
    internal MemorySample? Memory { get; private set; }
    internal WindowsVolumeSample? Volume { get; private set; }
    internal readonly SampleHistory CpuLoad = new(), CpuTemperature = new(), GpuLoad = new(), GpuTemperature = new(),
        RamLoad = new(), VolumeLoad = new();

    /// <summary>Invented readings for the preview in Settings.</summary>
    internal static WidgetTelemetry Sample()
    {
        var now = DateTimeOffset.UtcNow;
        var name = LocalizationService.Source("Message.WidgetSample");
        var sample = new WidgetTelemetry
        {
            CpuName = name, GpuName = name, _volumeId = "C:\\", Memory = new(32UL << 30, 18UL << 30, 44), Volume = new("C:\\", 1000L << 30, 362L << 30, now),
        };
        for (var index = 0; index < SampleHistory.Capacity; index++)
        {
            var at = now.AddSeconds(index - SampleHistory.Capacity);
            double Wave(double middle, double height, double pace) => middle + height * (Math.Sin(index / pace) + Math.Sin(index / pace * 2.7) / 2);
            sample.CpuLoad.Record(Wave(38, 14, 6), at);
            sample.CpuTemperature.Record(Wave(56, 3, 11), at);
            sample.GpuLoad.Record(Wave(62, 12, 8), at);
            sample.GpuTemperature.Record(Wave(61, 2, 14), at);
            sample.RamLoad.Record(Wave(44, 1, 17), at);
            sample.VolumeLoad.Record(64, at);
        }
        return sample;
    }

    internal void Apply(SensorSnapshot snapshot, string? inventoryCpuName)
    {
        var now = snapshot.UpdatedAt;
        var cpu = Find(snapshot, "cpu/system", "Message.TotalUtilization");
        RecordReading(CpuLoad, cpu, "%", now, 8, 0, 100);
        var cpuThermal = snapshot.Groups
            .Where(g => g.Id.StartsWith("cpu/temperature", StringComparison.Ordinal))
            .Select(g => (Group: g, Reading: g.Readings.FirstOrDefault(r =>
                r.Source is CpuTemperatureSensors.Source or HostTemperatures.Source &&
                IsFresh(r, "°C", now, 8, -30, 125))))
            .FirstOrDefault(pair => pair.Reading is not null);
        if (cpuThermal.Group is { } package && package.Id != _cpuId)
        {
            _cpuId = package.Id;
            CpuTemperature.Reset();
        }
        string? packageName = null;
        if (cpuThermal.Group is { Name: var groupName })
        {
            var sep = groupName.IndexOf(" · ", StringComparison.Ordinal);
            if (sep >= 0) packageName = groupName[(sep + 3)..];
        }
        CpuName = packageName ?? inventoryCpuName;
        RecordReading(CpuTemperature, cpuThermal.Reading, "°C", now, 8, -30, 125);

        var gpu = snapshot.Groups.FirstOrDefault(g => g.Id == _gpuId)
            ?? snapshot.Groups.Where(IsGpu).MinBy(g => g.Id, StringComparer.Ordinal);
        if (gpu is not null && _gpuId != gpu.Id)
        {
            _gpuId = gpu.Id;
            GpuName = gpu.Name;
            GpuLoad.Reset();
            GpuTemperature.Reset();
        }
        RecordReading(GpuLoad, Find(gpu, "Message.GPUUtilization") ?? Find(gpu, "Sensors.GpuUsage"), "%", now, 20, 0, 100);
        RecordReading(GpuTemperature, Find(gpu, "Message.GPUTemperature"), "°C", now, 8, 0, 150);

        var memory = snapshot.Memory;
        Memory = memory is { Sample: { Total: > 0, Load: <= 100 } sample } && sample.Available <= sample.Total &&
            Fresh(memory.At, now, 8) ? sample : null;
        RamLoad.Record(Memory?.Load, memory?.At);

        var volume = snapshot.WindowsVolume;
        Volume = volume is { Total: > 0, Free: >= 0 } && volume.Free <= volume.Total && Fresh(volume.At, now, 35) ? volume : null;
        if (Volume is { } current && _volumeId != current.Root)
        {
            _volumeId = current.Root;
            VolumeLoad.Reset();
        }
        VolumeLoad.Record(Volume?.Occupied, volume?.At);
    }

    internal bool Expire(DateTimeOffset now)
    {
        var changed = CpuLoad.Expire(now, 8);
        changed |= CpuTemperature.Expire(now, 8);
        changed |= GpuLoad.Expire(now, 20);
        changed |= GpuTemperature.Expire(now, 8);
        changed |= RamLoad.Expire(now, 8);
        changed |= VolumeLoad.Expire(now, 35);
        if (RamLoad.Current is null && Memory is not null) { Memory = null; changed = true; }
        if (VolumeLoad.Current is null && Volume is not null) { Volume = null; changed = true; }
        return changed;
    }

    private static bool IsGpu(SensorGroup group) =>
        Find(group, "Message.GPUUtilization") is not null || Find(group, "Sensors.GpuUsage") is not null ||
        Find(group, "Message.GPUTemperature") is not null;

    private static HardwareReading? Find(SensorSnapshot snapshot, string id, string key) =>
        Find(snapshot.Groups.FirstOrDefault(group => group.Id == id), key);

    private static HardwareReading? Find(SensorGroup? group, string key)
    {
        var label = LocalizationService.Source(key);
        return group?.Readings.FirstOrDefault(reading => reading.ComponentId == group.Id && reading.Label == label);
    }

    private static void RecordReading(SampleHistory history, HardwareReading? reading, string unit, DateTimeOffset now,
        int seconds, double minimum, double maximum) =>
        history.Record(IsFresh(reading, unit, now, seconds, minimum, maximum) ? (double?)reading!.Value : null, reading?.Timestamp);

    private static bool IsFresh(HardwareReading? reading, string unit, DateTimeOffset now,
        int seconds, double minimum, double maximum) =>
        reading is { State: ReadingState.Available, Value: double number } && reading.Unit == unit &&
        number >= minimum && number <= maximum && Fresh(reading.Timestamp, now, seconds);

    private static bool Fresh(DateTimeOffset at, DateTimeOffset now, int seconds) =>
        at >= now.AddSeconds(-seconds) && at <= now.AddSeconds(2);
}
