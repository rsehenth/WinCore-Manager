using WinCoreManager.Localization;
using WinCoreManager.Services.HardwareDiagnosis;
using System.Runtime.CompilerServices;

namespace WinCoreManager.Services.Hardware;

public sealed record SensorGroup(string Id, string Name, IReadOnlyList<HardwareReading> Readings)
{
    public override string ToString() => Localization.PresentationText.Translate(Name, Localization.LocalizationService.Current.Culture);
    public string Condition { get; init; } = "Unknown";
    public string ConditionLabel { get; init; } = "";
    /// <summary>Why the graphics driver holds the clock down now, as the NVML bit mask. Read only for a diagnosis.</summary>
    internal ulong? ClockReasons { get; init; }
    public IReadOnlyList<HardwareReading> CpuCoreReadings { get; init; } = [];
    public IReadOnlyList<HardwareReading> TechnicalReadings { get; init; } = [];
    public bool HasTechnicalReadings => TechnicalReadings.Count > 0;
    public int CpuCoreCount => CpuCoreReadings.Count;
    public bool HasCpuCoreReadings => CpuCoreCount > 0;
}
public sealed record SensorNotice(string Category, ReadingState State, string Reason)
{
    public override string ToString() => Localization.PresentationText.Translate(Category, Localization.LocalizationService.Current.Culture);

    public string Status => HardwareReading.Create("", "", null, "", default, absent: State).Display;
}
public sealed record SensorBatch(IReadOnlyList<SensorGroup> Groups, IReadOnlyList<SensorNotice> Notices)
{
    public SensorHostTelemetry? Host { get; init; }
    internal TimedMemorySample? Memory { get; init; }
    internal ProcessGpuSample? ProcessGpu { get; init; }
    internal WindowsVolumeSample? WindowsVolume { get; init; }
    internal SystemCounters? Counters { get; init; }
    public static SensorBatch Empty { get; } = new([], []);
}
public sealed record SensorSnapshot(DateTimeOffset UpdatedAt, IReadOnlyList<SensorGroup> Groups, IReadOnlyList<SensorNotice> Notices)
{
    public SensorHostTelemetry? Host { get; init; }
    internal TimedMemorySample? Memory { get; init; }
    internal ProcessGpuSample? ProcessGpu { get; init; }
    internal WindowsVolumeSample? WindowsVolume { get; init; }
    internal SystemCounters? Counters { get; init; }
}

[Flags]
internal enum SensorDemand { Common = 1, Full = 2, Widget = 4, Processes = 8, Diagnosis = 16 }

internal interface ISensorProvider : IDisposable
{
    string Category { get; }
    TimeSpan Interval { get; }
    SensorDemand Demand => SensorDemand.Common;
    bool RefreshOnDemandChange => false;
    SensorBatch Read(CancellationToken token);
    SensorBatch Read(CancellationToken token, SensorDemand demand) => Read(token);
}

internal interface ISensorProviderFactory { IReadOnlyList<ISensorProvider> Create(); }

public interface ISensorScheduler
{
    IAsyncEnumerable<SensorSnapshot> ObserveAsync(CancellationToken token);
}

internal sealed class SensorScheduler(ISensorProviderFactory factory, TimeProvider clock, TimeSpan interval,
    Func<TimeSpan>? cadence = null) : ISensorScheduler
{
    // Pausing, reopening and rapid focus changes can leave a native call draining.
    private readonly SemaphoreSlim _session = new(1, 1);

    public IAsyncEnumerable<SensorSnapshot> ObserveAsync(CancellationToken token) =>
        ObserveAsync(token, () => SensorDemand.Common | SensorDemand.Full);

    internal async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token,
        Func<SensorDemand> demand)
    {
        await _session.WaitAsync(token).ConfigureAwait(false);
        Slot[] slots = [];
        try
        {
            var created = await Task.Run(factory.Create, token).ConfigureAwait(false);
            slots = created.Select(p => new Slot(p)).ToArray();
            var first = true;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var tick = cadence?.Invoke() ?? interval;
                var consumers = demand();
                foreach (var slot in slots)
                {
                    if ((slot.Provider.Demand & consumers) == 0)
                    {
                        slot.Batch = SensorBatch.Empty;
                        slot.HasRead = false;
                        if (slot.Pending is { IsCompleted: true } finished)
                        {
                            await finished.ConfigureAwait(false);
                            slot.Pending = null;
                        }
                        continue;
                    }
                    var slowerThanTick = slot.Provider.Interval > tick;
                    if (first && slowerThanTick && slot.Provider.Demand != SensorDemand.Widget) continue;
                    var requested = slot.Provider.Demand & consumers;
                    if (slot.Pending is null && (!slot.HasRead || clock.GetElapsedTime(slot.LastRead) >= slot.Provider.Interval ||
                        (slot.Provider.RefreshOnDemandChange && slot.LastDemand != requested)))
                    {
                        slot.LastDemand = requested;
                        slot.Pending = Task.Run(() => Read(slot.Provider, token, consumers), token);
                    }
                    if (slot.Pending is { } read && (!slowerThanTick || read.IsCompleted))
                    {
                        var batch = await read.ConfigureAwait(false);
                        if (!slot.Provider.RefreshOnDemandChange || slot.LastDemand == requested) slot.Batch = batch;
                        slot.Pending = null;
                        slot.LastRead = clock.GetTimestamp();
                        slot.HasRead = true;
                    }
                }
                first = false;
                token.ThrowIfCancellationRequested();
                TimedMemorySample? memory = null;
                WindowsVolumeSample? volume = null;
                if ((consumers & (SensorDemand.Widget | SensorDemand.Processes)) != 0)
                    foreach (var slot in slots)
                    {
                        memory ??= slot.Batch.Memory;
                        volume ??= slot.Batch.WindowsVolume;
                    }
                yield return new(clock.GetLocalNow(), slots.SelectMany(s => s.Batch.Groups).ToArray(),
                    slots.SelectMany(s => s.Batch.Notices).ToArray())
                {
                    Host = slots.Select(s => s.Batch.Host).FirstOrDefault(h => h is not null),
                    Memory = memory,
                    WindowsVolume = volume,
                    Counters = slots.Select(s => s.Batch.Counters).FirstOrDefault(c => c is not null),
                    ProcessGpu = (consumers & SensorDemand.Processes) == 0 ? null :
                        slots.Select(s => s.Batch.ProcessGpu).FirstOrDefault(gpu => gpu is not null)
                };
                await Task.Delay(tick, clock, token).ConfigureAwait(false);
            }
        }
        finally
        {
            try
            {
                try
                {
                    await Task.WhenAll(slots.Select(slot => slot.Pending ?? Task.CompletedTask)).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                finally
                {
                    await Task.Run(() =>
                    {
                        foreach (var slot in slots)
                            try { slot.Provider.Dispose(); }
                            catch (Exception e) when (e is not OutOfMemoryException) { /* Continue closing other providers. */ }
                    }).ConfigureAwait(false);
                }
            }
            finally { _session.Release(); }
        }
    }

    private static SensorBatch Read(ISensorProvider provider, CancellationToken token, SensorDemand demand)
    {
        try { return provider.Read(token, demand); }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
        {
            var state = e is UnauthorizedAccessException ? ReadingState.Restricted : ReadingState.Error;
            return new([], [new(provider.Category, state, LocalizationService.Source("Message.TheProviderReturnedNoReadings"))]);
        }
    }

    private sealed class Slot(ISensorProvider provider)
    {
        public ISensorProvider Provider { get; } = provider;
        public long LastRead { get; set; }
        public bool HasRead { get; set; }
        public SensorDemand LastDemand { get; set; }
        public Task<SensorBatch>? Pending { get; set; }
        public SensorBatch Batch { get; set; } = SensorBatch.Empty;
    }
}

internal sealed class WindowsSensorFactory(IMemoryFacts memory, IGraphicsAdapters graphics, IHardwareWmi wmi, IDiskHealthProbe smart,
    AdvancedSensors? advanced = null) : ISensorProviderFactory
{
    // This provider retains only the most recent slow snapshot across focus changes.
    private readonly StorageSensors _storage = new(wmi, new WindowsDiskTemperatures(), smart);

    public IReadOnlyList<ISensorProvider> Create() =>
        [new WindowsPerformanceSensors(memory), CpuTemperature(advanced, Environment.IsPrivilegedProcess),
            new NvidiaSensors(graphics), new WindowsGpuEngineSensors(graphics, new PdhGpuCounters(wmi)), _storage, new WindowsVolumeSensor(), new SystemCounterSensor()];

    // An elevated session reads the CPU through an already installed PawnIO driver, as rc.4 did; a standard session
    // needs the SensorHost service, which stays gated until its binaries carry a production signature.
    internal static ISensorProvider CpuTemperature(AdvancedSensors? advanced, bool elevated) => advanced is null || elevated
        ? new CpuTemperatureSensors(() => new LibreCpuTemperatureSession())
        : new HostTemperatures(advanced, TimeProvider.System);
}
