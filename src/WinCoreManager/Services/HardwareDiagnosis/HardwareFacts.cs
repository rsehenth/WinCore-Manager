using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Services.HardwareDiagnosis;

/// <summary>Codes are the OperationalStatus values of MSFT_Volume.</summary>
internal sealed record VolumeFact(string Letter, bool IsSystem, ulong Size, ulong Free, uint? Health, IReadOnlyList<uint> Codes);

/// <summary>Only the class: a device name may carry the name of its owner.</summary>
internal sealed record DeviceProblem(string? Class, uint Code, int Count);

internal readonly record struct Sample(DateTimeOffset At, double Value);

/// <summary>How long a condition held. A short analysis can never say Sustained.</summary>
internal enum Presence { Never, Momentary, Sustained }

/// <summary>Old: it happened, but neither lately nor repeatedly.</summary>
internal enum Recurrence { None, Old, Recent, Recurring }

/// <summary>Everything one analysis read, in the types of the services that read it. The rules are pure functions of this record.</summary>
internal sealed record HardwareFacts(DiagnosticProfile Profile, DateTimeOffset At)
{
    internal static readonly TimeSpan SustainedFor = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan RecentFor = TimeSpan.FromDays(7);
    private static readonly TimeSpan SameIncident = TimeSpan.FromMinutes(5);
    private const double MostSamples = 0.8;

    public DateTimeOffset BootedAt { get; init; }
    public IReadOnlyList<HardwareDevice> Processors { get; init; } = [];
    public IReadOnlyList<HardwareDevice> Graphics { get; init; } = [];
    public IReadOnlyList<HardwareDevice> Memory { get; init; } = [];
    public IReadOnlyList<HardwareDevice> Boards { get; init; } = [];
    public IReadOnlyList<PhysicalDiskHealth> Disks { get; init; } = [];
    public IReadOnlyList<VolumeFact> Volumes { get; init; } = [];
    public IReadOnlyList<DeviceProblem> DeviceProblems { get; init; } = [];
    public IReadOnlyList<WindowsEvent> Events { get; init; } = [];
    public IReadOnlyList<SensorSnapshot> Snapshots { get; init; } = [];
    public IReadOnlyList<DiagnosticSource> Sources { get; init; } = [];

    /// <summary>A source that was never asked counts as missing, never as fine.</summary>
    internal ReadingState StateOf(DiagnosticSourceKind kind) =>
        kind == DiagnosticSourceKind.Sensors && Snapshots.Count > 0 ? ReadingState.Available
            : Sources.FirstOrDefault(source => source.Kind == kind)?.State ?? ReadingState.NoReading;

    /// <summary>Readings of one sensor over the window. A slow sensor repeats its last reading, which counts once.</summary>
    internal IReadOnlyList<Sample> Samples(Func<SensorSnapshot, HardwareReading?> pick) => Snapshots.Select(pick)
        .Where(reading => reading is { State: ReadingState.Available } && Number(reading) is not null)
        .Select(reading => new Sample(reading!.Timestamp, Number(reading)!.Value)).DistinctBy(sample => sample.At).ToArray();

    internal IReadOnlyList<Sample> Counters(Func<SystemCounters, double?> pick) => Snapshots
        .Where(snapshot => snapshot.Counters is not null && pick(snapshot.Counters) is not null)
        .Select(snapshot => new Sample(snapshot.Counters!.At, pick(snapshot.Counters)!.Value)).ToArray();

    internal static double? Number(HardwareReading? reading) =>
        reading?.Value switch { double value => value, ulong value => value, uint value => value, _ => null };

    internal static double Median(IReadOnlyList<Sample> samples) =>
        samples.Select(sample => sample.Value).Order().ElementAt(samples.Count / 2);

    /// <summary>Sustained: held without a break for 30 seconds, or in four of five samples over at least as long.</summary>
    internal static Presence Held(IReadOnlyList<(DateTimeOffset At, bool On)> samples)
    {
        if (!samples.Any(sample => sample.On)) return Presence.Never;
        DateTimeOffset? since = null;
        foreach (var (at, on) in samples)
        {
            if (!on) since = null;
            else if (at - (since ??= at) >= SustainedFor) return Presence.Sustained;
        }
        return samples[^1].At - samples[0].At >= SustainedFor && samples.Count(sample => sample.On) >= MostSamples * samples.Count
            ? Presence.Sustained : Presence.Momentary;
    }

    internal static Presence Held(IReadOnlyList<Sample> samples, Func<double, bool> on) =>
        Held(samples.Select(sample => (sample.At, on(sample.Value))).ToArray());

    /// <summary>One failure writes several events, one per processor or retry, so what is counted is the incident.</summary>
    internal static IReadOnlyList<DateTime> Incidents(IEnumerable<WindowsEvent> events)
    {
        var incidents = new List<DateTime>();
        DateTime? last = null;
        foreach (var at in events.Select(entry => entry.Time).Order())
        {
            if (last is null || at - last > SameIncident) incidents.Add(at);
            last = at;
        }
        return incidents;
    }

    internal Recurrence Repeats(IEnumerable<WindowsEvent> events)
    {
        var incidents = Incidents(events);
        if (incidents.Count == 0) return Recurrence.None;
        if (At.LocalDateTime - incidents[^1] > RecentFor) return Recurrence.Old;
        return incidents.Count >= 3 && incidents.Select(at => at.Date).Distinct().Count() >= 2
            ? Recurrence.Recurring : Recurrence.Recent;
    }

    internal IEnumerable<WindowsEvent> EventsOf(string provider, params int[] ids) => Events.Where(entry =>
        ids.Contains(entry.Id) && string.Equals(entry.Provider, provider, StringComparison.OrdinalIgnoreCase));
}
