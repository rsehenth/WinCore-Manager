using System.Globalization;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>One metric ready to draw. A missing value is "–", never zero.</summary>
public sealed record OverlayItem(OverlayMetric Metric, string Value, string Unit, double? Fill = null, IReadOnlyList<double>? Series = null);

/// <summary>What the overlay shows right now, in the order the user chose. The same builder serves the game and the preview.</summary>
public sealed record OverlayContent(IReadOnlyList<OverlayItem> Items, string Note)
{
    public static OverlayContent Empty { get; } = new([], "");

    public bool Equals(OverlayContent? other) => other is not null && Note == other.Note && Items.SequenceEqual(other.Items);
    public override int GetHashCode() => HashCode.Combine(Note, Items.Count);

    /// <param name="now">The latest capture reading. Only a running capture supplies numbers.</param>
    internal static OverlayContent From(OverlaySettings settings, GameTelemetrySnapshot? now, TimeSpan? session, string note)
    {
        var live = now is { State: CaptureState.Capturing } ? now : null;
        var system = live?.System;
        var items = new List<OverlayItem>(settings.Metrics.Count);
        foreach (var metric in settings.Metrics)
        {
            if (!settings.Graphs && metric is OverlayMetric.FpsGraph or OverlayMetric.FrameTimeGraph) continue;
            items.Add(metric switch
            {
                OverlayMetric.Fps => Number(metric, live?.Fps, "N0", "FPS"),
                OverlayMetric.AverageFps => Number(metric, live?.AverageFps, "N0", "FPS"),
                OverlayMetric.LowOne => Number(metric, live?.LowOnePercent, "N0", "FPS"),
                OverlayMetric.LowPointOne => Number(metric, live?.LowPointOnePercent, "N0", "FPS"),
                OverlayMetric.FrameTime => Number(metric, live?.FrameTime, "N1", "ms"),
                OverlayMetric.FpsGraph => Number(metric, live?.Fps, "N0", "FPS") with { Series = live?.FpsHistory ?? [] },
                OverlayMetric.FrameTimeGraph => Number(metric, live?.FrameTime, "N1", "ms") with { Series = live?.FrameTimeHistory ?? [] },
                OverlayMetric.Stutters => Number(metric, live?.Stutters, "N0", ""),
                OverlayMetric.CpuUsage => Share(metric, system?.CpuLoad),
                OverlayMetric.CpuClock => Number(metric, system?.CpuClock, "N0", "MHz"),
                OverlayMetric.CpuTemperature => Temperature(metric, system?.CpuTemperature),
                OverlayMetric.GpuUsage => Share(metric, system?.GpuLoad),
                OverlayMetric.GpuClock => Number(metric, system?.GpuClock, "N0", "MHz"),
                OverlayMetric.GpuTemperature => Temperature(metric, system?.GpuTemperature),
                OverlayMetric.GpuPower => Number(metric, system?.GpuPower, "N0", "W"),
                OverlayMetric.VideoMemory => Memory(metric, system?.GpuMemoryUsed, live?.GpuMemoryTotal),
                OverlayMetric.Memory => Memory(metric,
                    live?.MemoryTotal is { } total && system?.MemoryAvailable is { } free ? total - free : null, live?.MemoryTotal),
                OverlayMetric.Disk => Share(metric, system?.DiskActive),
                _ => new(metric, session is { } time ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : CaptureText.Missing, ""),
            });
        }
        return new(items, note);

        static OverlayItem Number(OverlayMetric metric, double? value, string format, string unit) =>
            value is { } number && double.IsFinite(number)
                ? new(metric, number.ToString(format, LocalizationService.Current.Culture), unit) : new(metric, CaptureText.Missing, "");

        static OverlayItem Share(OverlayMetric metric, double? value) => Number(metric, value, "N0", "%") with { Fill = value / 100 };

        static OverlayItem Temperature(OverlayMetric metric, double? value) => Number(metric, value, "N0", "°C") with { Fill = value / 100 };

        static OverlayItem Memory(OverlayMetric metric, double? used, double? total)
        {
            if (used is not >= 0) return new(metric, CaptureText.Missing, "");
            var culture = LocalizationService.Current.Culture;
            var text = (used.Value / 1073741824).ToString("0.0", culture);
            if (total is > 0) text += " / " + (total.Value / 1073741824).ToString("0", culture);
            return new(metric, text, "GiB", total is > 0 ? used / total : null);
        }
    }

    // Built once: the same lists let an unchanged preview compare equal and stay undrawn.
    private static readonly double[] SampleFps =
        [.. Enumerable.Range(0, 120).Select(i => 141 + 9 * Math.Sin(i / 7.0) + 4 * Math.Sin(i / 2.3) - (i % 47 == 0 ? 38 : 0))];
    private static readonly double[] SampleFrameTimes = [.. SampleFps.Select(value => 1000 / value)];

    /// <summary>Illustrative numbers for the editor. They are drawn and thrown away, never stored or exported.</summary>
    internal static OverlayContent Sample(OverlaySettings settings, string note)
    {
        var reading = new SystemReading
        {
            CpuLoad = 46, CpuClock = 4650, CpuTemperature = 61, GpuLoad = 93, GpuClock = 1905, GpuTemperature = 67, GpuPower = 285,
            GpuMemoryUsed = 7.4 * 1073741824, MemoryLoad = 44, MemoryAvailable = 17.9 * 1073741824, DiskActive = 6,
        };
        var sample = new GameTelemetrySnapshot(default, Guid.Empty, "", CaptureState.Capturing, TimeSpan.Zero, 1000,
            144, 6.9, 141, 112, 12 * 1073741824.0, 32 * 1073741824.0, reading)
        {
            LowPointOnePercent = 96, Stutters = 2, FpsHistory = SampleFps, FrameTimeHistory = SampleFrameTimes,
        };
        return From(settings, sample, new TimeSpan(0, 42, 17), note);
    }
}
