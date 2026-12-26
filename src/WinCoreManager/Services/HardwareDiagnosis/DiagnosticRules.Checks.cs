using System.Globalization;
using System.Text.RegularExpressions;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Services.HardwareDiagnosis;

internal static partial class DiagnosticRules
{
    private const ulong Gibibyte = 1UL << 30;
    // NVML clock event reasons.
    private const ulong SlowedByHardware = 0x08, SlowedByHeat = 0x20 | 0x40, HardwareHeat = 0x40, PowerBrake = 0x80;
    // The sensor counts whole degrees.
    private const double DegreeStep = 1;
    // Rounding of the counter, which reads 100 when nothing limits the processor.
    private const double FullPerformance = 99.5;

    // ---------- What the computer has ----------

    /// <summary>Components in the order Windows lists them. The adapter identifier of a graphics card changes at each start, so a number replaces it.</summary>
    internal static IReadOnlyList<DiagnosticComponent> Components(HardwareFacts facts) =>
    [
        .. facts.Processors.Select((device, index) => Component($"cpu/{index}", DiagnosticCategory.Processor, device,
            ("Cores", "Message.PhysicalCores"), ("Threads", "Message.LogicalProcessors"), ("BaseClock", "Message.ReportedBaseClock"))),
        .. facts.Graphics.Select((device, index) => Component($"gpu/{index}", DiagnosticCategory.Graphics, device,
            ("DedicatedMemory", "Message.DedicatedVideoMemory"))),
        .. facts.Memory.Select(device => Component("ram", DiagnosticCategory.Memory, device, ("Installed", "Message.TotalInstalled"),
            ("Modules", "Message.ModulesDetected"), ("MemoryType", "Message.ReportedTypes"), ("MemorySpeed", "Message.ConfiguredSpeeds"))),
        .. facts.Boards.Select(device => Component(device.Id, DiagnosticCategory.Board, device, ("Manufacturer", "Message.Manufacturer"),
            ("Chipset", "Message.Chipset"), ("FirmwareVersion", "Message.FirmwareVersion"), ("FirmwareDate", "Message.FirmwareDate"))),
        .. facts.Disks.Select(disk => Component(disk.Device.Id, DiagnosticCategory.Storage, disk.Device,
            ("Capacity", "Message.Capacity"), ("DiskType", "Message.Type"))),
    ];

    private static DiagnosticComponent Component(string id, DiagnosticCategory category, HardwareDevice device, params (string Key, string Label)[] fields) =>
        new(id, category, device.Name, [.. fields.Select(field => (field.Key, Reading: Field(device, field.Label)))
            .Where(field => field.Reading is not null)
            .Select(field => new DiagnosticEvidence(field.Key, field.Reading!.Value!, field.Reading.Unit, field.Reading.Source, field.Reading.Timestamp))]);

    private static HardwareReading? Field(HardwareDevice device, string label) => device.Fields.FirstOrDefault(field =>
        field.Label == LocalizationService.Source(label) && field is { State: ReadingState.Available, Value: not null });

    private static IEnumerable<Finding> Identity(HardwareFacts facts, DiagnosticCategory category) => Components(facts)
        .Where(component => component.Category == category)
        .Select(component => new Finding(component.Id, component.Name, component.Details.Count > 0 ? "Normal" : "Unknown", component.Details))
        .DefaultIfEmpty(new(category.ToString().ToLowerInvariant(), null, "Unknown", []));

    // ---------- Processor ----------

    private static IReadOnlyList<Sample> Load(HardwareFacts facts) =>
        facts.Samples(snapshot => snapshot.Groups.FirstOrDefault(group => group.Id == "cpu/system")?.Readings.FirstOrDefault(reading => reading.Unit == "%"));

    private static IEnumerable<Finding> CpuLoad(HardwareFacts facts)
    {
        var load = Load(facts);
        yield return load.Count == 0 ? One("cpu", Missing) : new("cpu", null,
            HardwareFacts.Held(load, value => value >= 90) == Presence.Sustained ? "Busy" : "Normal", Range("Load", load, "%", "Windows GetSystemTimes"));
    }

    private static IEnumerable<Finding> CpuThermal(HardwareFacts facts)
    {
        var any = false;
        foreach (var id in Groups(facts, "cpu/temperature"))
        {
            var (samples, limit, source) = Temperature(facts, id);
            if (samples.Count == 0) continue;
            any = true;
            var evidence = Heat(samples, limit, source);
            var load = Load(facts);
            if (load.Count > 0) evidence.Add(new("LoadMedian", HardwareFacts.Median(load), "%", "Windows GetSystemTimes", load[^1].At));
            yield return new("cpu", null, limit is not { } at ? "NoLimit" : HardwareFacts.Held(samples, value => value >= at - DegreeStep) switch
            {
                Presence.Never => "Normal",
                Presence.Momentary => "AtLimitBriefly",
                _ => load.Count > 0 && HardwareFacts.Median(load) < 30 ? "AtLimitIdle" : "AtLimit",
            }, evidence);
        }
        if (any) yield break;
        var restricted = facts.Snapshots.Any(snapshot => snapshot.Host?.CpuAccessRequiresElevation == true || snapshot.Groups
            .Where(group => group.Id.StartsWith("cpu/temperature", StringComparison.Ordinal))
            .SelectMany(group => group.Readings).Any(reading => reading.State == ReadingState.Restricted));
        yield return One("cpu", restricted ? NeedsElevation : Missing);
    }

    private static IEnumerable<Finding> CpuLimit(HardwareFacts facts)
    {
        const string source = "Windows Processor Information";
        var limit = facts.Counters(counters => counters.PerformanceLimit);
        var events = facts.EventsOf("Microsoft-Windows-Kernel-Processor-Power", 37).ToArray();
        if (limit.Count == 0 && facts.StateOf(DiagnosticSourceKind.Events) != ReadingState.Available)
        {
            yield return One("cpu", Missing);
            yield break;
        }
        var evidence = new List<DiagnosticEvidence>();
        if (limit.Count > 0) evidence.Add(new("PerformanceLimitMin", limit.Min(sample => sample.Value), "%", source, limit[^1].At));
        if (facts.Counters(counters => counters.Clock) is { Count: > 0 } clock) evidence.Add(new("ClockMedian", HardwareFacts.Median(clock), "MHz", source, clock[^1].At));
        evidence.AddRange(Log(events));
        yield return new("cpu", null, HardwareFacts.Held(limit, value => value < FullPerformance) == Presence.Sustained ? "Limited"
            : facts.Repeats(events) == Recurrence.Recurring ? "LimitedBefore" : "Normal", evidence);
    }

    // ---------- Graphics ----------

    private sealed record Card(string Id, string Name, string SensorId, HardwareDevice? Device);

    // A card that NVML could not match to one adapter still has readings, under its own identifier.
    private static IReadOnlyList<Card> Cards(HardwareFacts facts) =>
    [
        .. facts.Graphics.Select((device, index) => new Card($"gpu/{index}", device.Name, device.Id, device)),
        .. facts.Snapshots.SelectMany(snapshot => snapshot.Groups).Where(group => group.Id.StartsWith("nvml/", StringComparison.Ordinal))
            .DistinctBy(group => group.Id).Select(group => new Card(group.Id, group.Name, group.Id, null)),
    ];

    private static IEnumerable<Finding> PerCard(HardwareFacts facts, Func<Card, Finding> check) =>
        Cards(facts).Select(check).DefaultIfEmpty(One("gpu", Missing));

    private static (DateTimeOffset At, ulong Reasons)[] Reasons(HardwareFacts facts, Card card) => facts.Snapshots
        .Select(snapshot => (At: snapshot.UpdatedAt, snapshot.Groups.FirstOrDefault(group => group.Id == card.SensorId && group.ClockReasons.HasValue)?.ClockReasons))
        .Where(entry => entry.ClockReasons.HasValue).Select(entry => (entry.At, entry.ClockReasons!.Value)).ToArray();

    private static Presence Held((DateTimeOffset At, ulong Reasons)[] reasons, Func<ulong, bool> on) =>
        HardwareFacts.Held(reasons.Select(entry => (entry.At, on(entry.Reasons))).ToArray());

    private static DiagnosticEvidence Mask((DateTimeOffset At, ulong Reasons)[] reasons) =>
        new("ClockReasons", $"0x{reasons.Aggregate(0UL, (all, entry) => all | entry.Reasons):X}", "", "NVIDIA NVML", reasons[^1].At);

    private static IEnumerable<Finding> GpuThermal(HardwareFacts facts) => PerCard(facts, card =>
    {
        var (samples, limit, source) = Temperature(facts, card.SensorId);
        var reasons = Reasons(facts, card);
        if (samples.Count == 0 && reasons.Length == 0) return One(card.Id, Missing, card.Name);
        var evidence = samples.Count == 0 ? [] : Heat(samples, limit, source);
        if (reasons.Length > 0) evidence.Add(Mask(reasons));
        var limited = Held(reasons, value => (value & SlowedByHeat) != 0);
        var hot = limit is { } at ? HardwareFacts.Held(samples, value => value >= at) : Presence.Never;
        return new(card.Id, card.Name, (limited, hot) switch
        {
            (Presence.Sustained, _) => "Limited",
            (Presence.Momentary, _) => "LimitedBriefly",
            (_, Presence.Sustained) => "AtLimit",
            (_, Presence.Momentary) => "AtLimitBriefly",
            _ => reasons.Length > 0 || limit.HasValue ? "Normal" : "NoLimit",
        }, evidence);
    });

    private static IEnumerable<Finding> GpuSlowdown(HardwareFacts facts) => PerCard(facts, card =>
    {
        var reasons = Reasons(facts, card);
        // Only NVML has this signal.
        if (reasons.Length == 0) return One(card.Id, DoesNotApply, card.Name);
        var held = Held(reasons, value => (value & PowerBrake) != 0 || (value & (SlowedByHardware | HardwareHeat)) == SlowedByHardware);
        return new(card.Id, card.Name, held switch { Presence.Never => "Normal", Presence.Momentary => "Briefly", _ => "Held" }, [Mask(reasons)]);
    });

    private static IEnumerable<Finding> GpuMemory(HardwareFacts facts) => PerCard(facts, card =>
    {
        var total = card.Device is null ? null : HardwareOverview.Bytes(card.Device, "Message.TotalMemoryReportedByNVIDIA")
            ?? HardwareOverview.Bytes(card.Device, "Message.DedicatedVideoMemory");
        // Below this the adapter works on system memory, and a small full area is how it is meant to run.
        if (total is not { } capacity || capacity < Gibibyte / 2) return One(card.Id, DoesNotApply, card.Name);
        var label = LocalizationService.Source("Message.ReportedVRAMUsage");
        var used = facts.Samples(snapshot => snapshot.Groups.Where(group => group.Id == card.SensorId)
            .SelectMany(group => group.Readings).FirstOrDefault(reading => reading.Label == label));
        if (used.Count == 0) used = Adapter(sample => sample.AdapterDedicated);
        if (used.Count == 0) return One(card.Id, Missing, card.Name);
        var shared = Adapter(sample => sample.AdapterShared);
        List<DiagnosticEvidence> evidence = [Bytes("VideoMemoryUsed", used.Max(sample => sample.Value), used[^1].At), Bytes("VideoMemoryTotal", capacity, used[^1].At)];
        if (shared.Count > 0) evidence.Add(Bytes("VideoMemoryShared", HardwareFacts.Median(shared), shared[^1].At));
        return new(card.Id, card.Name, HardwareFacts.Held(used, value => value >= 0.95 * capacity) != Presence.Sustained ? "Normal"
            : shared.Count > 0 && HardwareFacts.Median(shared) >= 0.1 * capacity ? "Pressure" : "Full", evidence);

        IReadOnlyList<Sample> Adapter(Func<ProcessGpuSample, IReadOnlyDictionary<string, ulong>> pick) => facts.Snapshots
            .Where(snapshot => snapshot.ProcessGpu is not null && pick(snapshot.ProcessGpu).ContainsKey(card.SensorId))
            .Select(snapshot => new Sample(snapshot.ProcessGpu!.At, pick(snapshot.ProcessGpu)[card.SensorId])).DistinctBy(sample => sample.At).ToArray();
        static DiagnosticEvidence Bytes(string key, double value, DateTimeOffset at) => new(key, (ulong)value, "B", "NVIDIA NVML / Windows GPU Adapter Memory", at);
    });

    private static IEnumerable<Finding> GpuDriver(HardwareFacts facts)
    {
        // The NVIDIA driver uses event 153 for several notices; its own untranslated text names the reset (TDR).
        var events = facts.EventsOf("Display", 4101).Concat(facts.EventsOf("nvlddmkm", 153)
            .Where(entry => entry.Data?.Any(text => text.Contains("TDR", StringComparison.Ordinal)) == true));
        var cards = Cards(facts);
        // The event does not say which card it was, so it is only given to a card when there is no other.
        return History(facts, events, cards is [var only] ? only.Id : "gpu", cards is [var single] ? single.Name : null);
    }

    private static IEnumerable<Finding> Fans(HardwareFacts facts)
    {
        var found = Cards(facts).Select(card => (Card: card, Samples: FanSamples(facts, card))).Where(entry => entry.Samples.Count > 0)
            .Select(entry => new Finding(entry.Card.Id, entry.Card.Name, "Normal",
                [new("FanMax", entry.Samples.Max(sample => sample.Value), FanUnit(facts, entry.Card), "NVIDIA NVML", entry.Samples[^1].At)])).ToArray();
        return found.Length > 0 ? found : [One("cooling", Missing)];
    }

    private static IEnumerable<HardwareReading> FanReadings(SensorSnapshot snapshot, Card card) => snapshot.Groups
        .Where(group => group.Id == card.SensorId).SelectMany(group => group.Readings)
        .Where(reading => reading.State == ReadingState.Available && (reading.Unit == "RPM" || reading.Unit == "%" &&
            Enumerable.Range(1, 4).Any(fan => reading.Label == LocalizationService.Source("Message.Fan0TargetSpeed", fan))));

    private static string FanUnit(HardwareFacts facts, Card card) => facts.Snapshots.SelectMany(snapshot => FanReadings(snapshot, card)).First().Unit;

    // The fastest fan of the card at each moment.
    private static IReadOnlyList<Sample> FanSamples(HardwareFacts facts, Card card) =>
        facts.Samples(snapshot => FanReadings(snapshot, card).MaxBy(HardwareFacts.Number));

    // ---------- Memory ----------

    private static IEnumerable<Finding> RamPressure(HardwareFacts facts)
    {
        var samples = facts.Snapshots.Where(snapshot => snapshot.Memory is not null)
            .Select(snapshot => (At: snapshot.UpdatedAt, snapshot.Memory!.Sample, snapshot.Counters)).ToArray();
        if (samples.Length == 0) return [One("ram", Missing)];
        // The same limits as the capture analysis of Gaming Boost, plus the commit limit, past which programs fail to get memory.
        var pressed = samples.Where(sample => sample.Counters?.LowMemory == true || sample.Sample is { Load: >= 93, Available: < Gibibyte * 3 / 2 } ||
            sample.Counters is { Committed: { } committed, CommitLimit: > 0 and { } most } && committed >= 0.9 * most).ToArray();
        var held = HardwareFacts.Held(samples.Select(sample => (sample.At, pressed.Contains(sample))).ToArray());
        // Reading pages back is ordinary while programs open. It only counts together with the shortage.
        var paging = pressed.Count(sample => sample.Counters?.PageReads >= 1000) >= 0.5 * pressed.Length;
        var last = samples[^1];
        List<DiagnosticEvidence> evidence =
        [
            new("MemoryLoadMax", (double)samples.Max(sample => sample.Sample.Load), "%", "Windows GlobalMemoryStatusEx", last.At),
            new("MemoryAvailableMin", samples.Min(sample => sample.Sample.Available), "B", "Windows GlobalMemoryStatusEx", last.At),
        ];
        if (last.Counters is { Committed: { } used, CommitLimit: > 0 and { } limit }) evidence.Add(new("Committed", 100 * used / limit, "%", "Windows Memory", last.At));
        if (facts.Counters(counters => counters.PageReads) is { Count: > 0 } reads) evidence.Add(new("PageReadsMedian", HardwareFacts.Median(reads), "/s", "Windows Memory", reads[^1].At));
        if (samples.Any(sample => sample.Counters?.LowMemory == true)) evidence.Add(new("LowMemory", true, "", "Windows QueryMemoryResourceNotification", last.At));
        return [new("ram", null, held switch { Presence.Never => "Normal", Presence.Momentary => "Now", _ => paging ? "Paging" : "Pressure" }, evidence)];
    }

    private static IEnumerable<Finding> RamTest(HardwareFacts facts)
    {
        var tests = facts.EventsOf("Microsoft-Windows-MemoryDiagnostics-Results", 1101, 1102, 1103, 1104, 1201, 1202)
            .OrderByDescending(entry => entry.Time).ToArray();
        var finished = tests.Where(entry => entry.Id is not (1103 or 1104)).ToArray();
        var verdict = tests.Length == 0 ? "NoTest" : finished.Length == 0 ? "Incomplete"
            : finished[0].Id is 1102 or 1202 ? "Errors" : finished.Any(entry => entry.Id is 1102 or 1202) ? "Mixed" : "Normal";
        return [new("ram", null, verdict, Log(tests))];
    }

    private static IEnumerable<Finding> RamErrors(HardwareFacts facts)
    {
        var fatal = facts.EventsOf(Whea, 46).ToArray();
        return facts.Repeats(fatal) is Recurrence.Recent or Recurrence.Recurring
            ? [new("ram", null, "Fatal", Log(fatal))] : History(facts, facts.EventsOf(Whea, 46, 47), "ram", null);
    }

    // ---------- Storage ----------

    private static IEnumerable<Finding> PerDisk(HardwareFacts facts, Func<PhysicalDiskHealth, Finding> check) =>
        facts.Disks.Select(check).DefaultIfEmpty(One("disk", Missing));

    private static Finding Disk(PhysicalDiskHealth disk, string verdict, params DiagnosticEvidence?[] evidence) =>
        new(disk.Device.Id, disk.Device.Name, verdict, [.. evidence.OfType<DiagnosticEvidence>()]);

    private static Finding NoAnswer(PhysicalDiskHealth disk, ReadingState state) =>
        One(disk.Device.Id, state == ReadingState.Restricted ? NeedsElevation : Missing, disk.Device.Name);

    private static DateTimeOffset Taken(HardwareFacts facts, PhysicalDiskHealth disk) => disk.Sample.CollectedAt ?? facts.At;

    // Critical Warning, first byte of the NVMe health log.
    private static uint NvmeWarning(PhysicalDiskHealth disk) =>
        disk.Sample.Metrics.FirstOrDefault(metric => metric.Label == "NvmeWarning") is { Raw: ['0', 'x', .. var digits] } &&
        uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static IEnumerable<Finding> DiskStatus(HardwareFacts facts) => PerDisk(facts, disk =>
    {
        const uint heat = 0x02, unreliable = 0x04, readOnly = 0x08, all = 0x3F;
        var at = Taken(facts, disk);
        var warning = NvmeWarning(disk);
        var windows = Field(disk.Device, "Message.ReportedHealth")?.Value as string;
        var health = Enumerable.Range(0, 3).Where(code => windows is not null && windows == WindowsStorageProvider.Health((uint)code)).Select(code => (int?)code).FirstOrDefault();
        var predicts = disk.Sample.FailurePrediction?.PredictsFailure;
        var nvme = disk.Sample.Metrics.Any(metric => metric.Label == "NvmeWarning");
        if (health is null && predicts is null && !nvme) return NoAnswer(disk, disk.Sample.State);
        // Heat has its own rule: it goes away, the other warnings do not.
        var verdict = (warning & readOnly) != 0 ? "ReadOnly"
            : predicts == true || (warning & all & ~heat) != 0 || health == 2 ? "Failing" : health == 1 ? "Warning" : "Normal";
        return Disk(disk, verdict,
            health is { } code ? new("WindowsHealth", (ulong)code, "", WindowsStorageProvider.StorageDisk, at) : null,
            predicts is { } failure ? new("PredictsFailure", failure, "", WindowsSmart.AtaSource, at) : null,
            nvme ? new("NvmeWarning", $"0x{warning:X2}", "", WindowsSmart.NvmeSource, at) : null,
            (warning & unreliable) != 0 ? new("NvmeUnreliable", true, "", WindowsSmart.NvmeSource, at) : null);
    });

    private static readonly string[] DefectMetrics = ["MediaErrors", "Reallocated", "Pending", "Uncorrectable"];

    private static IEnumerable<Finding> DiskIntegrity(HardwareFacts facts) => PerDisk(facts, disk =>
    {
        if (disk.Sample.State != ReadingState.Available) return NoAnswer(disk, disk.Sample.State);
        var counters = disk.Sample.Metrics.Where(metric => DefectMetrics.Contains(metric.Label)).ToArray();
        // The meaning of the same attributes in a SATA SSD changes with the manufacturer.
        if (counters.Length == 0) return One(disk.Device.Id, DoesNotApply, disk.Device.Name);
        return Disk(disk, counters.Any(metric => metric.Condition == DiskHealthState.Attention) ? "Defects" : "Normal",
            [.. counters.Select(metric => new DiagnosticEvidence(metric.Label, metric.Raw, "", metric.Source ?? disk.Sample.Source, Taken(facts, disk)))]);
    });

    private static IEnumerable<Finding> DiskWear(HardwareFacts facts) => PerDisk(facts, disk =>
    {
        if (disk.Device.Fields.Any(field => Equals(field.Value, "HDD"))) return One(disk.Device.Id, DoesNotApply, disk.Device.Name);
        if (disk.Sample.RemainingLife is not { } left) return NoAnswer(disk, disk.Sample.WearState);
        var spare = disk.Sample.Metrics.Any(metric => metric is { Label: "Spare", Condition: DiskHealthState.Attention });
        return Disk(disk, left == 0 || spare ? "Spent" : "Normal",
            new("Wear", (double)(100 - left), "%", disk.Sample.WearSource ?? disk.Sample.Source, Taken(facts, disk)),
            disk.Sample.Metrics.FirstOrDefault(metric => metric.Label == "Spare") is { } reserve
                ? new("Spare", reserve.Raw, "", disk.Sample.Source, Taken(facts, disk)) : null);
    });

    private static IEnumerable<Finding> DiskThermal(HardwareFacts facts) => PerDisk(facts, disk =>
    {
        var (observed, _, _) = Temperature(facts, disk.Device.Id);
        var samples = observed.Concat(disk.Sample.Celsius is { } now ? [new Sample(Taken(facts, disk), now)] : [])
            .OrderBy(sample => sample.At).DistinctBy(sample => sample.At).ToArray();
        if (samples.Length == 0) return NoAnswer(disk, disk.Sample.TemperatureState);
        var limit = disk.Thermal?.DeviceLimit;
        var evidence = Heat(samples, limit, disk.Sample.TemperatureSource ?? disk.Sample.Source);
        var hot = limit is { } at ? HardwareFacts.Held(samples, value => value >= at) : Presence.Never;
        // The drive compares with its own limits, which it does not always publish.
        var warned = (NvmeWarning(disk) & 0x02) != 0;
        if (warned) evidence.Add(new("NvmeHeat", true, "", WindowsSmart.NvmeSource, Taken(facts, disk)));
        return new(disk.Device.Id, disk.Device.Name, hot == Presence.Sustained ? "AtLimit" : hot == Presence.Momentary || warned ? "AtLimitBriefly"
            : limit.HasValue || NvmeAnswered(disk) ? "Normal" : "NoLimit", evidence);
    });

    private static bool NvmeAnswered(PhysicalDiskHealth disk) => disk.Sample.Metrics.Any(metric => metric.Label == "NvmeWarning");

    private static IEnumerable<Finding> DiskEvents(HardwareFacts facts)
    {
        var events = facts.EventsOf("disk", 7, 11, 51, 52, 153).Concat(facts.EventsOf("stornvme", 11, 129)).Concat(facts.EventsOf("storahci", 11, 129));
        return events.GroupBy(entry => DiskOf(facts, entry)).OrderBy(group => group.Key?.Device.Id, StringComparer.Ordinal).Select(group =>
        {
            var all = group.ToArray();
            var id = group.Key?.Device.Id ?? "disk";
            // What a drive said once about itself, or a block it could not read, does not need repetition to matter.
            var (repeats, strong) = (facts.Repeats(all), all.Where(entry => facts.At.LocalDateTime - entry.Time <= HardwareFacts.RecentFor &&
                entry.Provider.Equals("disk", StringComparison.OrdinalIgnoreCase)).Select(entry => entry.Id).ToArray());
            return new Finding(id, group.Key?.Device.Name, strong.Contains(52) ? "Predicted" : strong.Contains(7) ? "BadBlocks" : Name(repeats), Log(all));
        }).DefaultIfEmpty(new("disk", null, "Normal", []));
    }

    [GeneratedRegex(@"^\\Device\\Harddisk(\d+)\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiskDevice();

    // Windows numbers the disks again at each start, so an event from before it may be about another disk.
    private static PhysicalDiskHealth? DiskOf(HardwareFacts facts, WindowsEvent entry)
    {
        if (entry.Time < facts.BootedAt.LocalDateTime || entry.Data is not { } data) return null;
        var number = data.Select(text => DiskDevice().Match(text)).FirstOrDefault(match => match.Success)?.Groups[1].Value;
        // Event 153 gives the number alone, after the block address.
        if (number is null && entry.Id == 153 && data.Count > 2 && data[2].All(char.IsAsciiDigit)) number = data[2];
        return number is null ? null : facts.Disks.FirstOrDefault(disk => disk.Device.Id == $"disk/{number}");
    }

    private static IEnumerable<Finding> VolumeSpace(HardwareFacts facts) => facts.Volumes.Select(volume =>
    {
        // Windows asks for about 20 GB to install a feature update.
        var low = volume.Free < 20_000_000_000 && (volume.IsSystem || volume.Free < volume.Size / 10);
        return new Finding($"volume/{volume.Letter}", volume.Letter, !low ? "Normal" : volume.IsSystem ? "LowSystem" : "Low",
            [new("VolumeFree", volume.Free, "B", "Windows Storage · MSFT_Volume", facts.At), new("VolumeSize", volume.Size, "B", "Windows Storage · MSFT_Volume", facts.At)]);
    }).DefaultIfEmpty(One("volumes", Missing));

    private static IEnumerable<Finding> VolumeState(HardwareFacts facts) => facts.Volumes.Select(volume =>
        volume.Health is null && volume.Codes.Count == 0 ? One($"volume/{volume.Letter}", Missing, volume.Letter)
        : new Finding($"volume/{volume.Letter}", volume.Letter,
            volume.Codes.Any(code => code is 0xD00E or 0xD00F) ? "Repair" : volume.Codes.Contains(0xD00Du) ? "Scan" : volume.Health is > 0 ? "Warning" : "Normal",
            [new("VolumeCodes", string.Join(", ", volume.Codes.Select(code => $"0x{code:X}")), "", "Windows Storage · MSFT_Volume", facts.At)]))
        .DefaultIfEmpty(One("volumes", Missing));

    // ---------- Stability ----------

    private static IEnumerable<Finding> Shutdown(HardwareFacts facts)
    {
        var events = facts.EventsOf("Microsoft-Windows-Kernel-Power", 41).ToArray();
        // The first field is the stop code; zero means that Windows had no time to record a failure.
        var stops = events.Count(entry => entry.Data is [not "0" and not "", ..]);
        List<DiagnosticEvidence> evidence = Log(events);
        if (events.Length > 0) evidence.Add(new("StopCodes", (ulong)stops, "", "Microsoft-Windows-Kernel-Power 41", facts.At));
        return [new("system", null, Name(facts.Repeats(events)), evidence)];
    }

    private static IEnumerable<Finding> Devices(HardwareFacts facts) => facts.DeviceProblems
        // Turned off by the person (22) and unplugged (45) are not problems.
        .Where(problem => problem.Code is not (0 or 22 or 45))
        .Select(problem => new Finding($"device/{problem.Class ?? "unknown"}/{problem.Code}", problem.Class,
            problem.Code switch { 28 => "NoDriver", 43 => "Reported", _ => "NotWorking" },
            [new("DeviceCode", (ulong)problem.Code, "", "WMI Win32_PnPEntity", facts.At), new("DeviceCount", (ulong)problem.Count, "", "WMI Win32_PnPEntity", facts.At)]))
        .DefaultIfEmpty(new("device", null, "Normal", []));

    // ---------- Correlations ----------

    /// <summary>The processor at its own limit at the same moments in which the platform cut its performance.</summary>
    private static IEnumerable<IReadOnlyList<DiagnosticResult>> CpuThrottling(HardwareFacts facts, IReadOnlyList<DiagnosticResult> results)
    {
        var parts = results.Where(result => result is { RuleId: "cpu.thermal", Verdict.Name: "AtLimit" or "AtLimitIdle" } or { RuleId: "cpu.limit", Verdict.Name: "Limited" }).ToArray();
        if (parts.Select(result => result.RuleId).Distinct().Count() < 2) yield break;
        var both = facts.Snapshots.Where(snapshot => snapshot.Counters?.PerformanceLimit is not null).Select(snapshot => (snapshot.UpdatedAt,
            snapshot.Counters!.PerformanceLimit < FullPerformance && snapshot.Groups.Where(group => group.Id.StartsWith("cpu/temperature", StringComparison.Ordinal))
                .SelectMany(group => group.Readings).Any(reading => HardwareFacts.Number(reading) >= reading.Thermal?.DeviceLimit - DegreeStep))).ToArray();
        if (HardwareFacts.Held(both) == Presence.Sustained) yield return parts;
    }

    /// <summary>The driver cuts the clock because of heat and no fan of that card turns.</summary>
    private static IEnumerable<IReadOnlyList<DiagnosticResult>> GpuCooling(HardwareFacts facts, IReadOnlyList<DiagnosticResult> results) =>
        Cards(facts).Where(card => HardwareFacts.Held(FanSamples(facts, card), value => value == 0) == Presence.Sustained)
            .Select(card => results.Where(result => result.ComponentId == card.Id &&
                result is { RuleId: "gpu.thermal", Verdict.Name: "Limited" } or { RuleId: "cooling.fans" }).ToArray())
            .Where(parts => parts.Length == 2);

    private static IEnumerable<IReadOnlyList<DiagnosticResult>> RamFaulty(HardwareFacts facts, IReadOnlyList<DiagnosticResult> results)
    {
        var parts = results.Where(result => result is { RuleId: "ram.test", Verdict.Name: "Errors" }
            or { RuleId: "ram.errors", Verdict.Name: "Recent" or "Recurring" or "Fatal" }).ToArray();
        if (parts.Length == 2) yield return parts;
    }

    /// <summary>The drive reports damage and Windows recorded errors of that same drive.</summary>
    private static IEnumerable<IReadOnlyList<DiagnosticResult>> DiskFailing(HardwareFacts facts, IReadOnlyList<DiagnosticResult> results) => facts.Disks
        .Select(disk => results.Where(result => result.ComponentId == disk.Device.Id &&
            result is { RuleId: "disk.status", State: not (DiagnosticState.Normal or DiagnosticState.Unavailable) } or { RuleId: "disk.integrity", Verdict.Name: "Defects" }
                or { RuleId: "disk.events", Verdict.Name: not ("Normal" or "Old") }).ToArray())
        .Where(parts => parts.Any(result => result.RuleId == "disk.events") && parts.Length > 1);

    // ---------- Shared ----------

    private static Finding One(string id, DiagnosticVerdict verdict, string? name = null) => new(id, name, verdict.Name, []);

    private static string Name(Recurrence recurrence) => recurrence == Recurrence.None ? "Normal" : recurrence.ToString();

    private static IEnumerable<Finding> History(HardwareFacts facts, IEnumerable<WindowsEvent> events, string id, string? name)
    {
        var all = events.ToArray();
        return [new(id, name, Name(facts.Repeats(all)), Log(all))];
    }

    private static List<DiagnosticEvidence> Log(IReadOnlyCollection<WindowsEvent> events)
    {
        if (events.Count == 0) return [];
        var last = events.Max(entry => entry.Time);
        var source = string.Join(", ", events.Select(entry => $"{entry.Provider} {entry.Id}").Distinct().Order(StringComparer.Ordinal));
        return
        [
            new("Incidents", (ulong)HardwareFacts.Incidents(events).Count, "", source, last),
            new("Events", (ulong)events.Count, "", source, last),
            new("LastEvent", last, "", source, last),
        ];
    }

    private static IEnumerable<string> Groups(HardwareFacts facts, string prefix) => facts.Snapshots.SelectMany(snapshot => snapshot.Groups)
        .Select(group => group.Id).Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).Distinct();

    /// <summary>Only the sensor that WinCore knows how to compare, with the limit that the component itself gave.</summary>
    private static (IReadOnlyList<Sample> Samples, double? Limit, string Source) Temperature(HardwareFacts facts, string id)
    {
        HardwareReading? Pick(SensorSnapshot snapshot) => snapshot.Groups.Where(group => group.Id == id).SelectMany(group => group.Readings)
            .FirstOrDefault(reading => reading is { Unit: "°C", Thermal: not null, State: ReadingState.Available, Value: double and > 0 and <= 125 });
        var last = facts.Snapshots.Select(Pick).LastOrDefault(reading => reading is not null);
        return (facts.Samples(Pick), last?.Thermal?.DeviceLimit, last?.Source ?? "");
    }

    private static List<DiagnosticEvidence> Heat(IReadOnlyList<Sample> samples, double? limit, string source)
    {
        var at = samples[^1].At;
        List<DiagnosticEvidence> evidence = [.. Range("Temperature", samples, "°C", source)];
        if (limit is { } value) evidence.Add(new("TemperatureLimit", value, "°C", source, at));
        evidence.Add(new("ObservedFor", Math.Round((at - samples[0].At).TotalSeconds), "s", source, at));
        return evidence;
    }

    private static DiagnosticEvidence[] Range(string key, IReadOnlyList<Sample> samples, string unit, string source) =>
        [new(key + "Median", HardwareFacts.Median(samples), unit, source, samples[^1].At), new(key + "Max", samples.Max(sample => sample.Value), unit, source, samples[^1].At)];
}
