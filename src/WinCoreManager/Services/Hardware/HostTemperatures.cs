using WinCore.SensorClient;
using WinCore.SensorContracts;
using WinCoreManager.Localization;
using HostSnapshot = WinCore.SensorContracts.SensorSnapshot;

namespace WinCoreManager.Services.Hardware;

public sealed record SensorHostTelemetry(string StatusKey, DateTimeOffset? SampleAt, bool CpuAccessRequiresElevation = false)
{
    public LocalizedMessages Status => new(StatusKey);
}

internal sealed class HostTemperatures(AdvancedSensors advanced, TimeProvider clock) : ISensorProvider
{
    internal const string Source = "WinCore SensorHost · LibreHardwareMonitor · PawnIO";
    public string Category => LocalizationService.Source("Sensors.CpuTemperature");
    public TimeSpan Interval => TimeSpan.Zero;
    private bool? _cpuAccessRestricted;

    public SensorBatch Read(CancellationToken token)
    {
        if (advanced.Preference is not { Choice: AdvancedChoice.Advanced, Installed: true })
        {
            var pawn = advanced.Current.PawnIo;
            return WithoutCpuReading("Advanced.SensorLimited", pawn == PawnIoAvailability.Missing
                ? "Advanced.PawnMissing" : "Advanced.SensorLimitedReason", ReadingState.NoReading);
        }

        var result = advanced.ReadAsync(token).GetAwaiter().GetResult();
        if (result.Snapshot is not { } snapshot)
        {
            var connection = result.Connection == SensorConnection.Unavailable && advanced.Current.Host == SensorConnection.Stopped
                ? SensorConnection.Stopped : result.Connection;
            var key = StatusKey(connection);
            return WithoutCpuReading(key, key, connection == SensorConnection.TimedOut ? ReadingState.TimedOut : ReadingState.NoReading);
        }
        return Project(snapshot, clock.GetUtcNow());
    }

    private SensorBatch WithoutCpuReading(string status, string reason, ReadingState state)
    {
        var result = Unavailable(status, reason, state);
        if (advanced.Current.PawnIo == PawnIoAvailability.Detected &&
            (_cpuAccessRestricted ??= LibreCpuTemperatureSession.IsIntelWithRestrictedDriver()))
            result = result with { Host = new(status, null, CpuAccessRequiresElevation: true) };
        return result;
    }

    public void Dispose() { }

    internal static SensorBatch Project(HostSnapshot snapshot, DateTimeOffset now)
    {
        if (!IsFresh(snapshot, now))
            return Unavailable("Advanced.SensorStale", "Advanced.SensorStale", ReadingState.TimedOut);
        if (snapshot.PawnIoState != SensorState.Ok)
            return Unavailable("Advanced.HostConnected", PawnKey(snapshot.PawnIoState, snapshot.PawnIoVersion), MapState(snapshot.PawnIoState));
        if (snapshot.Error is not null)
            return Unavailable("Advanced.HostConnected", "Advanced.CollectorError", ReadingState.Error);

        var groups = new List<SensorGroup>();
        var notices = new List<SensorNotice>();
        var cpuTitle = LocalizationService.Source("Sensors.CpuTemperature");
        var boardTitle = LocalizationService.Source("Advanced.BoardTemperature");
        foreach (var hardware in snapshot.Readings.GroupBy(r => (r.Area, r.HardwareId, r.HardwareName)))
        {
            var (area, hardwareId, hardwareName) = hardware.Key;
            if (hardware.Any(r => r.Reason == "hardware_update"))
                notices.Add(new(area == SensorArea.Cpu ? cpuTitle : boardTitle, ReadingState.Error,
                    LocalizationService.Source("Advanced.CollectorError")));

            var readings = hardware.Where(r => r.Reason != "hardware_update").ToArray();
            if (readings.Length == 0) continue;
            if (area == SensorArea.Cpu)
            {
                var componentKey = "cpu/temperature" + hardwareId;
                HardwareReading Classified(SensorReading reading) =>
                    Reading(reading, snapshot.At) with { Thermal = ThermalPolicy.Cpu(componentKey, reading.Label, null) };
                var main = readings.Where(r => r.Label is "CPU Package" or "Core (Tctl/Tdie)" or "CPU (Tctl/Tdie)"
                    or "Core (Tdie)" or "CPU (Tdie)").Select(Classified).ToArray();
                var cores = readings.Where(r => LibreCpuTemperatureSession.IsCoreTemperatureName(r.Label))
                    .Select(Classified).Where(r => r.State == ReadingState.Available).ToArray();
                if (main.Length > 0 || cores.Length > 0)
                    groups.Add(new(componentKey, cpuTitle + " · " + hardwareName, main)
                    { CpuCoreReadings = cores });
            }
            else
            {
                // LHM's generic/default chip names do not establish a board-specific mapping.
                // Leave every currently unverified motherboard channel in technical details.
                groups.Add(new("board/temperature" + hardwareId, hardwareName, [])
                {
                    TechnicalReadings = readings.Select(r => Reading(r, snapshot.At)).ToArray()
                });
            }
        }
        if (!groups.Any(g => g.Id.StartsWith("cpu/", StringComparison.Ordinal)))
            notices.Add(new(cpuTitle, ReadingState.NoReading, LocalizationService.Source("Sensors.CpuPackageUnavailable")));
        if (!groups.Any(g => g.Id.StartsWith("board/", StringComparison.Ordinal)))
            notices.Add(new(boardTitle, ReadingState.NoReading, LocalizationService.Source("Advanced.BoardUnavailable")));

        var hasReading = groups.Any(g => g.HasCpuCoreReadings ||
            g.Readings.Concat(g.TechnicalReadings).Any(r => r.State == ReadingState.Available));
        return new(groups, notices) { Host = new("Advanced.HostConnected", hasReading ? snapshot.At : null) };
    }

    internal static bool IsFresh(HostSnapshot snapshot, DateTimeOffset now) =>
        snapshot.At >= now.AddSeconds(-8) && snapshot.At <= now.AddSeconds(2);

    internal static string StatusKey(SensorConnection? connection) => connection switch
    {
        SensorConnection.Connected => "Advanced.HostConnected",
        SensorConnection.Stopped => "Advanced.HostStopped",
        SensorConnection.Unavailable => "Advanced.HostUnavailable",
        SensorConnection.TimedOut => "Advanced.HostTimedOut",
        SensorConnection.Untrusted => "Advanced.HostUntrusted",
        SensorConnection.Incompatible => "Advanced.HostIncompatible",
        SensorConnection.Error => "Advanced.HostError",
        _ => "Advanced.Checking"
    };

    private static SensorBatch Unavailable(string statusKey, string reason, ReadingState state = ReadingState.NoReading) =>
        new([], [new(LocalizationService.Source("Advanced.TemperatureScope"), state, LocalizationService.Source(reason))])
        { Host = new(statusKey, null) };

    private static HardwareReading Reading(SensorReading reading, DateTimeOffset time) =>
        HardwareReading.Create(reading.Id, reading.Label, reading.Celsius, Source, time, "°C", MapState(reading.State))
            with { Reason = reading.State == SensorState.Ok ? null : LocalizationService.Source("Message.NoReading") };

    private static ReadingState MapState(SensorState state) => state switch
    {
        SensorState.Ok => ReadingState.Available,
        SensorState.Restricted => ReadingState.Restricted,
        SensorState.Unsupported => ReadingState.Unsupported,
        SensorState.Error => ReadingState.Error,
        _ => ReadingState.NoReading
    };

    private static string PawnKey(SensorState state, string? version) => state switch
    {
        SensorState.Unsupported when version is null => "Advanced.PawnMissing",
        SensorState.Unsupported => "Advanced.PawnIncompatible",
        SensorState.Restricted => "Advanced.PawnRestricted",
        _ => "Advanced.PawnUnavailable"
    };
}
