namespace WinCoreManager.Services.GamingBoost;

internal enum ComparedMetric { AverageFps, LowOnePercent, LowPointOnePercent, MedianFrameTime, Percentile95, Percentile99, Pacing, StuttersPerMinute }
internal enum ComparisonVerdict
{
    /// <summary>One of the sides has no value.</summary>
    NotAvailable,
    /// <summary>The difference is smaller than what counts, or the captures vary too much to tell.</summary>
    Inconclusive,
    /// <summary>Repeated captures agree that there is no relevant difference.</summary>
    NoRelevantChange,
    /// <summary>A relevant difference between single captures. It was observed, not demonstrated.</summary>
    ObservedImprovement, ObservedRegression,
    /// <summary>A relevant difference that repeated captures on both sides confirm.</summary>
    Improvement, Regression,
}

/// <summary>One side of a comparison: the mean of the captures and how much they vary.</summary>
internal sealed record ComparedSide(double? Value, double? Deviation, double? Minimum, double? Maximum, int Captures);
internal sealed record ComparedRow(ComparedMetric Metric, ComparedSide Before, ComparedSide After, double? Difference, double? Percent, ComparisonVerdict Verdict);

/// <summary>A condition that differs between the sides, or that nobody informed (null values).</summary>
internal sealed record ConditionDifference(string NameKey, string? Before, string? After);
internal sealed record ComparisonResult(IReadOnlyList<ComparedRow> Rows, IReadOnlyList<ConditionDifference> Differences, IReadOnlyList<string> MissingKeys, IReadOnlyList<string> WarningKeys);

/// <summary>
/// Compares captures of the same game. Each capture counts once: its metrics are computed first and then averaged, so a long
/// capture does not outweigh a short one. The result describes a difference. It never says what caused it.
/// </summary>
internal static class CaptureComparison
{
    /// <summary>Smallest relative change that counts, in percent. Rare frames vary more from run to run, so they need more.</summary>
    internal static double Threshold(ComparedMetric metric) => metric switch
    {
        ComparedMetric.AverageFps or ComparedMetric.MedianFrameTime => 3,
        ComparedMetric.LowPointOnePercent or ComparedMetric.Pacing => 10,
        ComparedMetric.StuttersPerMinute => 25,
        _ => 5,
    };

    internal static bool HigherIsBetter(ComparedMetric metric) => metric is ComparedMetric.AverageFps or ComparedMetric.LowOnePercent or ComparedMetric.LowPointOnePercent;

    internal static double? ValueOf(FrameMetrics? metrics, ComparedMetric metric) => metrics is null ? null : metric switch
    {
        ComparedMetric.AverageFps => metrics.AverageFps,
        ComparedMetric.LowOnePercent => metrics.LowOnePercent,
        ComparedMetric.LowPointOnePercent => metrics.LowPointOnePercent,
        ComparedMetric.MedianFrameTime => metrics.MedianFrameTime,
        ComparedMetric.Percentile95 => metrics.Percentile95,
        ComparedMetric.Percentile99 => metrics.Percentile99,
        ComparedMetric.Pacing => metrics.Pacing,
        _ => metrics.StuttersPerMinute,
    };

    internal static bool CanCompare(IReadOnlyList<CaptureRecord> before, IReadOnlyList<CaptureRecord> after) =>
        before.Count > 0 && after.Count > 0 && before.Concat(after).All(record => record.Metrics is not null && record.GameId == before[0].GameId) &&
        !before.Select(record => record.Id).Intersect(after.Select(record => record.Id)).Any();

    internal static ComparisonResult Compare(IReadOnlyList<CaptureRecord> before, IReadOnlyList<CaptureRecord> after)
    {
        var rows = Enum.GetValues<ComparedMetric>().Select(metric => Row(metric,
            [.. before.Select(record => ValueOf(record.Metrics, metric))], [.. after.Select(record => ValueOf(record.Metrics, metric))])).ToArray();
        var (differences, missing) = Conditions(before, after);
        var all = before.Concat(after).ToArray();
        var warnings = new List<string>();
        if (before.Count < 2 || after.Count < 2) warnings.Add("GamingBoost.Compare.Warning.Single");
        if (all.Any(record => record.State != CaptureState.Completed)) warnings.Add("GamingBoost.Compare.Warning.Incomplete");
        if (all.Max(record => record.Metrics!.Seconds) > 1.5 * all.Min(record => record.Metrics!.Seconds)) warnings.Add("GamingBoost.Compare.Warning.Duration");
        if (all.Any(record => record.Metrics!.LowOnePercent is null || record.Metrics.LowPointOnePercent is null)) warnings.Add("GamingBoost.Compare.Warning.FewFrames");
        if (all.Any(record => record.Metrics!.Gaps > 0)) warnings.Add("GamingBoost.Compare.Warning.Gaps");
        if (all.Select(record => record.Metrics!.Method).Distinct().Count() > 1) warnings.Add("GamingBoost.Compare.Warning.Method");
        return new(rows, differences, missing, warnings);
    }

    internal static ComparedRow Row(ComparedMetric metric, IReadOnlyList<double?> before, IReadOnlyList<double?> after)
    {
        var (first, second) = (Side(before), Side(after));
        if (first.Value is not { } old || second.Value is not { } now) return new(metric, first, second, null, null, ComparisonVerdict.NotAvailable);
        var difference = now - old;
        double? percent = old == 0 ? null : 100 * difference / old;
        return new(metric, first, second, difference, percent, Judge(metric, first, second, difference, percent));
    }

    private static ComparisonVerdict Judge(ComparedMetric metric, ComparedSide before, ComparedSide after, double difference, double? percent)
    {
        // Without a base value there is no percentage: only stutters can be zero, and then an absolute change decides.
        var relevant = metric == ComparedMetric.StuttersPerMinute ? Math.Abs(difference) >= 1 && (percent is null || Math.Abs(percent.Value) >= Threshold(metric))
            : percent is { } relative && Math.Abs(relative) >= Threshold(metric);
        var better = difference > 0 == HigherIsBetter(metric);
        if (before.Captures < 2 || after.Captures < 2)
            return !relevant ? ComparisonVerdict.Inconclusive : better ? ComparisonVerdict.ObservedImprovement : ComparisonVerdict.ObservedRegression;
        var margin = Margin(before, after);
        if (relevant && Math.Abs(difference) > margin) return better ? ComparisonVerdict.Improvement : ComparisonVerdict.Regression;
        var limit = metric == ComparedMetric.StuttersPerMinute ? 1 : Math.Abs(before.Value!.Value) * Threshold(metric) / 100;
        return Math.Abs(difference) + margin < limit ? ComparisonVerdict.NoRelevantChange : ComparisonVerdict.Inconclusive;
    }

    /// <summary>Half of the 95% confidence interval of the difference of two means (Welch), which does not assume equal variation.</summary>
    internal static double Margin(ComparedSide before, ComparedSide after)
    {
        var first = before.Deviation!.Value * before.Deviation.Value / before.Captures;
        var second = after.Deviation!.Value * after.Deviation.Value / after.Captures;
        if (first + second == 0) return 0;
        var freedom = (first + second) * (first + second) / (first * first / (before.Captures - 1) + second * second / (after.Captures - 1));
        return Student95(freedom) * Math.Sqrt(first + second);
    }

    // Two-sided 95% points of Student's t for 1 to 30 degrees of freedom; rounded down, which widens the interval.
    private static readonly double[] Student =
    [
        12.706, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228, 2.201, 2.179, 2.160, 2.145, 2.131,
        2.120, 2.110, 2.101, 2.093, 2.086, 2.080, 2.074, 2.069, 2.064, 2.060, 2.056, 2.052, 2.048, 2.045, 2.042,
    ];

    internal static double Student95(double freedom) => Student[Math.Clamp((int)freedom, 1, Student.Length) - 1];

    private static ComparedSide Side(IReadOnlyList<double?> values)
    {
        // A value missing in one capture is missing in the mean: averaging the others would compare different things.
        if (values.Count == 0 || values.Any(value => value is null || !double.IsFinite(value.Value))) return new(null, null, null, null, values.Count);
        var known = values.Select(value => value!.Value).ToArray();
        var mean = known.Average();
        double? deviation = known.Length < 2 ? null : Math.Sqrt(known.Sum(value => (value - mean) * (value - mean)) / (known.Length - 1));
        return new(mean, deviation, known.Min(), known.Max(), known.Length);
    }

    private static (IReadOnlyList<ConditionDifference>, IReadOnlyList<string>) Conditions(IReadOnlyList<CaptureRecord> before, IReadOnlyList<CaptureRecord> after)
    {
        var differences = new List<ConditionDifference>();
        var missing = new List<string>();
        void Check(string name, Func<CaptureRecord, string?> read, bool reportMissing = false)
        {
            static string[] Values(IReadOnlyList<CaptureRecord> side, Func<CaptureRecord, string?> read) =>
                [.. side.Select(record => read(record)?.Trim() ?? "").Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCulture)];
            var (first, second) = (Values(before, read), Values(after, read));
            if (first.Concat(second).Any(value => value.Length == 0))
            {
                if (reportMissing) missing.Add(name);
                if (first.Concat(second).All(value => value.Length == 0)) return;
            }
            if (first.Length > 1 || second.Length > 1 || !first.SequenceEqual(second, StringComparer.CurrentCultureIgnoreCase))
                differences.Add(new(name, Join(first), Join(second)));
            static string? Join(string[] values) => string.Join(" / ", values.Where(value => value.Length > 0)) is { Length: > 0 } text ? text : null;
        }
        const string key = "GamingBoost.Condition.";
        Check(key + "Profile", CaptureText.ProfileOf);
        Check(key + "UnhobbleX", CaptureText.UnhobbleXOf);
        Check(key + "Executable", record => record.Environment.Executable);
        Check(key + "GameVersion", record => record.Environment.GameVersion);
        Check(key + "Scenario", record => record.Conditions.Scenario, true);
        Check(key + "Resolution", record => record.Conditions.Resolution, true);
        Check(key + "Graphics", record => record.Conditions.GraphicsSettings, true);
        Check(key + "VSync", record => record.Conditions.VSync == VSyncSetting.NotInformed ? null : CaptureText.VSyncOf(record.Conditions.VSync), true);
        Check(key + "FpsLimit", record => record.Conditions.FpsLimit?.ToString(System.Globalization.CultureInfo.CurrentCulture));
        Check(key + "Window", record => record.Environment.WindowSize);
        Check(key + "RefreshRate", record => record.Environment.RefreshRate?.ToString(System.Globalization.CultureInfo.CurrentCulture));
        Check(key + "Runtime", record => CaptureText.RuntimeOf(record.Runtime));
        Check(key + "PresentMode", record => record.PresentMode);
        Check(key + "SyncInterval", record => record.SyncInterval.ToString(System.Globalization.CultureInfo.CurrentCulture));
        Check(key + "Cpu", record => record.Environment.Cpu);
        Check(key + "Gpu", record => record.Environment.Gpu);
        Check(key + "Driver", record => record.Environment.GpuDriver);
        Check(key + "Windows", record => record.Environment.Windows);
        Check(key + "Engine", record => record.Environment.Engine);
        return (differences, missing);
    }
}
