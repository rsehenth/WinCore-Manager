using System.Globalization;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Hardware;

internal readonly record struct ProcessGpuMemory(ulong Dedicated, ulong Shared);
internal sealed record ProcessGpuSample(DateTimeOffset At, IReadOnlyDictionary<int, double> Loads,
    IReadOnlyDictionary<int, ProcessGpuMemory>? Memory = null)
{
    internal IReadOnlyDictionary<string, ulong> AdapterDedicated { get; init; } = new Dictionary<string, ulong>();
    internal IReadOnlyDictionary<string, ulong> AdapterShared { get; init; } = new Dictionary<string, ulong>();
    internal ReadingState EngineState { get; init; } = ReadingState.Available;
}

internal sealed class WindowsGpuEngineSensors(IGraphicsAdapters graphics, IHardwareWmi wmi) : ISensorProvider
{
    internal const string EngineClass = "Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine";
    private const string Source = "Windows GPU Engine (WDDM)";
    private DxgiAdapter[]? adapters;

    public string Category => LocalizationService.Source("Message.GraphicsCard");
    public TimeSpan Interval => TimeSpan.FromSeconds(8);

    public SensorBatch Read(CancellationToken token) => Read(token, SensorDemand.Full);

    public SensorBatch Read(CancellationToken token, SensorDemand demand)
    {
        var perProcess = (demand & SensorDemand.Processes) != 0;
        var at = DateTimeOffset.UtcNow;
        adapters ??= graphics.Read(token).Where(adapter => (adapter.Flags & 2) == 0).ToArray();
        if (!perProcess && !adapters.Any(adapter => adapter.Pci.Vendor != 0x10DE))
            return SensorBatch.Empty;

        var counters = wmi.Read(HardwareWmi.Cim, EngineClass, "Name,UtilizationPercentage", token);
        var engineTotals = new Dictionary<(long Luid, uint Physical, uint Engine), ulong>();
        var loads = perProcess && !counters.Truncated && counters.State == ReadingState.Available
            ? new Dictionary<int, double>() : null;
        foreach (var row in counters.Rows)
        {
            token.ThrowIfCancellationRequested();
            if (ReadEngine(row.Text("Name")) is { } engine && row.Number("UtilizationPercentage") is <= 100 and { } value)
            {
                engineTotals[engine.Key] = engineTotals.GetValueOrDefault(engine.Key) + value;
                if (loads is not null && engine.Pid > 0 && (loads.ContainsKey(engine.Pid) || loads.Count < 16384))
                    loads[engine.Pid] = Math.Max(loads.GetValueOrDefault(engine.Pid), value);
            }
        }

        var groups = new List<SensorGroup>();
        var notices = new List<SensorNotice>();
        var dedicated = perProcess && adapters.Length != 0 ? ReadAdapterMemory(token) : [];
        var adapterMemory = new Dictionary<string, ulong>(StringComparer.Ordinal);
        var adapterShared = new Dictionary<string, ulong>(StringComparer.Ordinal);
        foreach (var adapter in adapters)
        {
            token.ThrowIfCancellationRequested();
            var name = adapter.Name ?? Category;
            var readings = engineTotals.Where(pair => pair.Key.Luid == adapter.Luid).Select(pair => pair.Value).ToArray();
            var values = new List<HardwareReading>(2);
            if (adapter.Pci.Vendor != 0x10DE)
            {
                if (readings.Length > 0 && !counters.Truncated)
                    values.Add(HardwareReading.Create(adapter.InventoryId, LocalizationService.Source("Sensors.GpuUsage"),
                        (double)Math.Min(100, readings.Max()), Source, at, "%"));
                else
                    notices.Add(new(name, counters.State == ReadingState.Available ? ReadingState.NoReading : counters.State,
                        LocalizationService.Source("Sensors.GpuUsageMissing")));
            }
            if (dedicated.TryGetValue(adapter.Luid, out var bytes))
            {
                adapterMemory[adapter.InventoryId] = bytes.Dedicated;
                if (bytes.Shared is { } shared) adapterShared[adapter.InventoryId] = shared;
            }
            if (values.Count > 0) groups.Add(new(adapter.InventoryId, name, values));
        }
        var memory = perProcess ? ReadProcessMemory(token) : null;
        var state = counters.Truncated ? ReadingState.Error :
            counters.State == ReadingState.Available && loads?.Count == 0 ? ReadingState.NoReading : counters.State;
        return new(groups, notices)
        {
            ProcessGpu = perProcess ? new(at, loads ?? [], memory) { EngineState = state, AdapterDedicated = adapterMemory, AdapterShared = adapterShared } : null
        };
    }

    private Dictionary<long, (ulong Dedicated, ulong? Shared)> ReadAdapterMemory(CancellationToken token)
    {
        const string memoryClass = "Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory";
        var counters = wmi.Read(HardwareWmi.Cim, memoryClass, "Name,DedicatedUsage,SharedUsage", token);
        if (counters.Truncated || counters.State != ReadingState.Available) return [];

        var memory = new Dictionary<long, (ulong Dedicated, ulong? Shared)>();
        var ambiguous = new HashSet<long>();
        foreach (var row in counters.Rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.Text("Name")?.Split('_') is not ["luid", var high, var low, "phys", var physical] ||
                !Hex(high, out var highBits) || !Hex(low, out var lowBits)) continue;
            var luid = unchecked((long)(((ulong)highBits << 32) | lowBits));
            // Multiple physical nodes under one LUID can report overlapping allocations.
            if (physical != "0" || row.Number("DedicatedUsage") is not { } bytes || !memory.TryAdd(luid, (bytes, row.Number("SharedUsage"))))
                ambiguous.Add(luid);
        }
        foreach (var luid in ambiguous) memory.Remove(luid);
        return memory;
    }

    private IReadOnlyDictionary<int, ProcessGpuMemory>? ReadProcessMemory(CancellationToken token)
    {
        const string memoryClass = "Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory";
        var counters = wmi.Read(HardwareWmi.Cim, memoryClass, "Name,DedicatedUsage,SharedUsage", token);
        if (counters.Truncated || counters.State != ReadingState.Available) return null;
        var seen = new HashSet<(int Pid, uint High, uint Low, uint Physical)>();
        var invalid = new HashSet<int>();
        var memory = new Dictionary<int, ProcessGpuMemory>();
        foreach (var row in counters.Rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.Text("Name")?.Split('_') is not ["pid", var pid, "luid", var high, var low, "phys", var physical] ||
                !int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out var processId) || processId <= 0 ||
                !Hex(high, out var highBits) || !Hex(low, out var lowBits) ||
                !uint.TryParse(physical, NumberStyles.None, CultureInfo.InvariantCulture, out var physicalIndex))
                continue;

            if (invalid.Contains(processId)) continue;
            var previous = memory.GetValueOrDefault(processId);
            if (!seen.Add((processId, highBits, lowBits, physicalIndex)) ||
                row.Number("DedicatedUsage") is not { } dedicated || row.Number("SharedUsage") is not { } shared ||
                dedicated > ulong.MaxValue - previous.Dedicated || shared > ulong.MaxValue - previous.Shared)
            {
                memory.Remove(processId);
                invalid.Add(processId);
                continue;
            }

            memory[processId] = new(previous.Dedicated + dedicated, previous.Shared + shared);
        }
        return memory;
    }

    private static (int Pid, (long Luid, uint Physical, uint Engine) Key)? ReadEngine(string? name)
    {
        var parts = name?.Split('_');
        if (parts is not ["pid", var pid, "luid", var high, var low, "phys", var physical, "eng", var engine, ..]
            || !int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out var processId)
            || !Hex(high, out var highBits) || !Hex(low, out var lowBits)
            || !uint.TryParse(physical, NumberStyles.None, CultureInfo.InvariantCulture, out var physicalIndex)
            || !uint.TryParse(engine, NumberStyles.None, CultureInfo.InvariantCulture, out var engineIndex))
            return null;

        return (processId, (unchecked((long)(((ulong)highBits << 32) | lowBits)), physicalIndex, engineIndex));
    }

    private static bool Hex(string text, out uint value)
    {
        value = 0;
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    public void Dispose() => (wmi as IDisposable)?.Dispose();
}
