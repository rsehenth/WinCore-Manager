using System.Globalization;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>A named value ready to show, with the explanation of how it is measured.</summary>
public sealed record CaptureLine(string Name, string Value, string Tip = "")
{
    public string AccessibleName => $"{Name}: {Value}";
}

/// <summary>Captures, comparisons and findings in the display language. The page and the report use the same texts.</summary>
internal static class CaptureText
{
    private static CultureInfo Culture => LocalizationService.Current.Culture;
    internal static string Text(string key) => LocalizationService.Current[key];
    private static string Format(string key, params object?[] values) => LocalizationService.Current.Format(key, values);

    internal const string Missing = "–";
    internal static string Fps(double? value) => value is { } fps ? $"{fps.ToString("N1", Culture)} FPS" : Missing;
    internal static string Ms(double? value) => value is { } time ? $"{time.ToString("N2", Culture)} ms" : Missing;
    internal static string Percent(double? value) => value is { } share ? $"{share.ToString("N0", Culture)}%" : Missing;
    /// <summary>Memory is sold in binary multiples: 16 GiB must read "16 GB", as in the other pages.</summary>
    internal static string Memory(double? value) => value is >= 0 and { } bytes ? $"{(bytes / 1073741824).ToString("0.#", Culture)} GB" : Missing;
    internal static string Bytes(double? value) => value is >= 0 and { } bytes ? StorageSize.Format((long)bytes, Culture) : Missing;
    internal static string Unit(double? value, string unit) => value is { } number ? $"{number.ToString("N0", Culture)} {unit}" : Missing;
    internal static string Seconds(double value) => value < 60 ? $"{value.ToString("N0", Culture)} s" : TimeSpan.FromSeconds(Math.Round(value)).ToString(value < 3600 ? @"m\:ss" : @"h\:mm\:ss", CultureInfo.InvariantCulture);
    internal static string When(DateTimeOffset time) => time.LocalDateTime.ToString("g", Culture);

    /// <summary>Template profiles are kept by key and follow the language; own profiles keep the name the user gave.</summary>
    internal static string ProfileOf(CaptureRecord capture) => Text(capture.Profile);
    internal static string? UnhobbleXOf(CaptureRecord capture) => capture.UnhobbleX is { } state && Enum.TryParse<GameState>(state, out var known) ? Text($"GamingBoost.State.{known}") : null;
    internal static string VSyncOf(VSyncSetting setting) => Text($"GamingBoost.VSync.{setting}");
    internal static string StateOf(CaptureRecord capture) => Text($"GamingBoost.Capture.State.{capture.State}");

    internal static IReadOnlyList<CaptureLine> Metrics(CaptureRecord capture)
    {
        if (capture.Metrics is not { } metrics) return [];
        var few = Text("GamingBoost.Metric.TooFew");
        CaptureLine Line(string name, string value) => new(Text($"GamingBoost.Metric.{name}"), value, Text($"GamingBoost.Metric.{name}.Tip"));
        return
        [
            Line("AverageFps", Fps(metrics.AverageFps)),
            Line("LowOnePercent", metrics.LowOnePercent is { } one ? Fps(one) : few),
            Line("LowPointOnePercent", metrics.LowPointOnePercent is { } tenth ? Fps(tenth) : few),
            Line("MedianFrameTime", Ms(metrics.MedianFrameTime)),
            Line("AverageFrameTime", Ms(metrics.AverageFrameTime)),
            Line("Percentile95", Ms(metrics.Percentile95)),
            Line("Percentile99", Ms(metrics.Percentile99)),
            Line("Percentile999", metrics.Percentile999 is { } rare ? Ms(rare) : few),
            Line("LongestFrame", Ms(metrics.LongestFrame)),
            Line("MinimumFps", Unit(metrics.MinimumFps, "FPS")),
            Line("MaximumFps", Unit(metrics.MaximumFps, "FPS")),
            Line("Pacing", Ms(metrics.Pacing)),
            Line("Stutters", Format("GamingBoost.Metric.Stutters.Value", metrics.Stutters.ToString("N0", Culture), metrics.StuttersPerMinute.ToString("N1", Culture), metrics.StutterTime.ToString("N1", Culture))),
            Line("DisplayedFps", Fps(metrics.DisplayedFps)),
            Line("NotDisplayed", metrics.NotDisplayed.ToString("N0", Culture)),
            Line("Frames", metrics.Frames.ToString("N0", Culture)),
            Line("Duration", Seconds(metrics.Seconds)),
            Line("Invalid", metrics.Invalid.ToString("N0", Culture)),
            Line("Gaps", metrics.Gaps == 0 ? "0" : Format("GamingBoost.Metric.Gaps.Value", metrics.Gaps.ToString("N0", Culture), metrics.GapSeconds.ToString("N1", Culture))),
        ];
    }

    /// <summary>PresentMon names Direct3D 9 and DXGI (Direct3D 10 to 12) and calls every other interface "Other".</summary>
    internal static string RuntimeOf(string runtime) => runtime == "Other" ? Text("GamingBoost.Condition.RuntimeOther") : runtime;

    /// <summary>What the capture was made on. Values nobody informed or measured are left out.</summary>
    internal static IReadOnlyList<CaptureLine> Conditions(CaptureRecord capture)
    {
        var (environment, conditions) = (capture.Environment, capture.Conditions);
        (string Name, string? Value)[] lines =
        [
            ("Profile", ProfileOf(capture)), ("UnhobbleX", UnhobbleXOf(capture)), ("Scenario", conditions.Scenario), ("Resolution", conditions.Resolution),
            ("Graphics", conditions.GraphicsSettings), ("FpsLimit", conditions.FpsLimit is { } limit ? Fps(limit) : null),
            ("VSync", conditions.VSync == VSyncSetting.NotInformed ? null : VSyncOf(conditions.VSync)), ("Executable", environment.Executable), ("GameVersion", environment.GameVersion),
            ("Runtime", RuntimeOf(capture.Runtime)), ("PresentMode", capture.PresentMode), ("SyncInterval", capture.Runtime.Length > 0 ? capture.SyncInterval.ToString(Culture) : null),
            ("Window", environment.WindowSize), ("RefreshRate", environment.RefreshRate is { } rate ? Unit(rate, "Hz") : null), ("Cpu", environment.Cpu), ("Gpu", environment.Gpu),
            ("Driver", environment.GpuDriver), ("GpuMemory", environment.GpuMemory is { } memory ? Memory(memory) : null), ("Memory", environment.Memory is { } ram ? Memory(ram) : null),
            ("Windows", environment.Windows), ("Engine", environment.Engine),
        ];
        return [.. lines.Where(line => !string.IsNullOrWhiteSpace(line.Value)).Select(line => new CaptureLine(Text($"GamingBoost.Condition.{line.Name}"), line.Value!))];
    }

    /// <summary>What the reader has to know before trusting the numbers of this capture.</summary>
    internal static IReadOnlyList<string> Notes(CaptureRecord capture)
    {
        var notes = new List<string>();
        if (capture.ReasonKey is { } reason) notes.Add(Text(reason));
        if (capture.Metrics is { LowPointOnePercent: null }) notes.Add(Text(capture.Metrics.LowOnePercent is null ? "GamingBoost.Capture.Note.NoLows" : "GamingBoost.Capture.Note.NoRareLows"));
        if (capture.OtherStreams > 0) notes.Add(Format("GamingBoost.Capture.Note.Streams", capture.OtherStreams));
        if (capture.Metrics is { Gaps: > 0 }) notes.Add(Text("GamingBoost.Capture.Note.Gaps"));
        if (!capture.SamplesKept) notes.Add(Text("GamingBoost.Capture.Note.NoSamples"));
        return notes;
    }

    // ------------------------------------------------------------------ comparison

    internal static string NameOf(ComparedMetric metric) => Text($"GamingBoost.Metric.{metric}");
    internal static string ValueOf(ComparedMetric metric, double? value) => metric switch
    {
        ComparedMetric.AverageFps or ComparedMetric.LowOnePercent or ComparedMetric.LowPointOnePercent => Fps(value),
        ComparedMetric.StuttersPerMinute => value is { } count ? count.ToString("N1", Culture) : Missing,
        _ => Ms(value),
    };

    internal static string SideOf(ComparedMetric metric, ComparedSide side) => side.Deviation is { } deviation
        ? $"{ValueOf(metric, side.Value)} ± {deviation.ToString(metric is ComparedMetric.AverageFps or ComparedMetric.LowOnePercent or ComparedMetric.LowPointOnePercent or ComparedMetric.StuttersPerMinute ? "N1" : "N2", Culture)}"
        : ValueOf(metric, side.Value);

    /// <summary>The difference with its sign, absolute and in percent.</summary>
    internal static string DifferenceOf(ComparedRow row)
    {
        if (row.Difference is not { } difference) return Missing;
        var sign = difference > 0 ? "+" : "";
        if (Math.Abs(difference) < 0.005) difference = 0; // never "-0.00"
        return row.Percent is { } percent ? $"{sign}{ValueOf(row.Metric, difference)} ({sign}{percent.ToString("N1", Culture)}%)" : sign + ValueOf(row.Metric, difference);
    }

    internal static string VerdictOf(ComparisonVerdict verdict) => Text($"GamingBoost.Verdict.{verdict}");
    internal static string DifferenceText(ConditionDifference difference) => Format("GamingBoost.Compare.Difference", Text(difference.NameKey),
        difference.Before ?? Text("GamingBoost.Compare.NotInformed"), difference.After ?? Text("GamingBoost.Compare.NotInformed"));
    internal static string MissingText(ComparisonResult result) => result.MissingKeys.Count == 0 ? ""
        : Format("GamingBoost.Compare.Missing", string.Join(", ", result.MissingKeys.Select(Text)));

    // ------------------------------------------------------------------ findings

    internal static string GradeOf(FindingGrade grade) => Text($"GamingBoost.Grade.{grade}");
    internal static string EvidenceOf(Evidence evidence) => Format($"GamingBoost.Evidence.{evidence.Key}", [.. evidence.Values.Select(value => evidence.Key switch
    {
        "MemoryAvailable" or "VideoMemory" => Memory(value),
        "Steady" or "InformedLimit" or "VSync" or "CommonLimit" => value.ToString("0.#", Culture),
        _ => value.ToString("N0", Culture),
    })]);
    internal static string IntervalOf(Finding finding) => Format("GamingBoost.Diagnosis.Interval", Seconds(finding.FromSecond), Seconds(finding.ToSecond + 1));
}
