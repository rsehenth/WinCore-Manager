using WinCoreManager.Localization;
using WinCoreManager.Services.GamingBoost;
using WinCoreManager.Services.Hardware;
using static WinCoreManager.Services.Hardware.PdhNative;

namespace WinCoreManager.Services.HardwareDiagnosis;

/// <summary>Where a diagnosis takes its samples from. The sensor session accepts one reader, so the application lends the one it has.</summary>
internal interface IDiagnosticSensors { IAsyncEnumerable<SensorSnapshot> ObserveAsync(CancellationToken token); }

/// <summary>For a process without the sensor panel. With the panel open it would wait for the session forever.</summary>
internal sealed class SchedulerDiagnosticSensors(SensorScheduler scheduler) : IDiagnosticSensors
{
    public IAsyncEnumerable<SensorSnapshot> ObserveAsync(CancellationToken token) => scheduler.ObserveAsync(token,
        () => SensorDemand.Common | SensorDemand.Full | SensorDemand.Processes | SensorDemand.Diagnosis);
}

/// <summary>Signals of the whole system that no other sensor reads. Null means that Windows did not answer.</summary>
internal sealed record SystemCounters(DateTimeOffset At)
{
    /// <summary>Performance the platform guarantees now, in percent of the nominal one.</summary>
    public double? PerformanceLimit { get; init; }
    /// <summary>Mean clock of the processors while they work, in MHz.</summary>
    public double? Clock { get; init; }
    public double? PageReads { get; init; }
    public double? Committed { get; init; }
    public double? CommitLimit { get; init; }
    /// <summary>Windows itself reports that physical memory is running low.</summary>
    public bool? LowMemory { get; init; }
}

internal sealed class SystemCounterSensor : ISensorProvider
{
    private static readonly string[] Paths =
    [
        @"\Processor Information(_Total)\% Performance Limit", @"\Processor Information(_Total)\% Processor Performance",
        @"\Processor Information(_Total)\Processor Frequency", @"\Memory\Page Reads/sec", @"\Memory\Committed Bytes", @"\Memory\Commit Limit",
    ];
    private readonly nint[] _counters = new nint[Paths.Length];
    private nint _query, _lowMemory;
    private bool _opened;

    public string Category => LocalizationService.Source("Message.ProcessorAndMemory");
    public TimeSpan Interval => TimeSpan.Zero;
    public SensorDemand Demand => SensorDemand.Diagnosis;

    public SensorBatch Read(CancellationToken token)
    {
        if (!_opened)
        {
            _opened = true;
            _lowMemory = SystemLoad.CreateMemoryResourceNotification(0);
            if (PdhOpenQueryW(0, 0, out _query) == 0)
                for (var i = 0; i < Paths.Length; i++)
                    if (PdhAddEnglishCounterW(_query, Paths[i], 0, out _counters[i]) != 0) _counters[i] = 0;
        }
        var ready = _query != 0 && PdhCollectQueryData(_query) == 0;
        // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100. A rate has no value before the second sample.
        double? Value(int index) => ready && _counters[index] != 0 &&
            SystemLoad.PdhGetFormattedCounterValue(_counters[index], 0x8200, 0, out var value) == 0 && value.Number >= 0 ? value.Number : null;
        return SensorBatch.Empty with
        {
            Counters = new(DateTimeOffset.Now)
            {
                PerformanceLimit = Value(0),
                Clock = Value(1) is > 0 and { } percent && Value(2) is > 0 and { } nominal ? nominal * percent / 100 : null,
                PageReads = Value(3),
                Committed = Value(4),
                CommitLimit = Value(5),
                LowMemory = _lowMemory != 0 && SystemLoad.QueryMemoryResourceNotification(_lowMemory, out var low) ? low : null,
            }
        };
    }

    public void Dispose()
    {
        if (_query != 0) _ = PdhCloseQuery(_query);
        if (_lowMemory != 0) SystemLoad.CloseHandle(_lowMemory);
        (_query, _lowMemory) = (0, 0);
    }
}
