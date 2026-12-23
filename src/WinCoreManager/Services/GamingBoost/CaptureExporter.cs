using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>
/// Files the user asks for. They hold the measurement, the conditions and model names, and no path, account, session or library
/// identifier. CSV and JSON use the invariant number format; the report uses the display language.
/// </summary>
internal static class CaptureExporter
{
    internal const string Format = "wincore-game-capture";

    internal static string SuggestedName(CaptureRecord capture, string suffix)
    {
        var name = $"{capture.Game} {capture.Started.LocalDateTime:yyyy-MM-dd HHmmss} {suffix}";
        return string.Concat(name.Select(letter => Path.GetInvalidFileNameChars().Contains(letter) ? '_' : letter));
    }

    internal static Task WriteAsync(string path, string text) => HardwareReport.SaveAsync(new(path, Overwrite: true), text);

    internal static string MetricsCsv(IReadOnlyList<CaptureRecord> captures)
    {
        (string Name, Func<CaptureRecord, object?> Read)[] columns =
        [
            ("Game", item => item.Game), ("StartedUtc", item => item.Started.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)), ("State", item => item.State),
            ("Profile", CaptureText.ProfileOf), ("UnhobbleX", item => item.UnhobbleX), ("Scenario", item => item.Conditions.Scenario), ("Resolution", item => item.Conditions.Resolution),
            ("GraphicsSettings", item => item.Conditions.GraphicsSettings), ("FpsLimit", item => item.Conditions.FpsLimit), ("VSync", item => item.Conditions.VSync),
            ("Runtime", item => item.Runtime), ("PresentMode", item => item.PresentMode), ("SyncInterval", item => item.SyncInterval),
            ("Frames", item => item.Metrics?.Frames), ("DurationSeconds", item => item.Metrics?.Seconds), ("AverageFps", item => item.Metrics?.AverageFps),
            ("LowOnePercentFps", item => item.Metrics?.LowOnePercent), ("LowPointOnePercentFps", item => item.Metrics?.LowPointOnePercent),
            ("MinimumFps", item => item.Metrics?.MinimumFps), ("MaximumFps", item => item.Metrics?.MaximumFps), ("DisplayedFps", item => item.Metrics?.DisplayedFps),
            ("AverageFrameTimeMs", item => item.Metrics?.AverageFrameTime), ("MedianFrameTimeMs", item => item.Metrics?.MedianFrameTime), ("P95FrameTimeMs", item => item.Metrics?.Percentile95),
            ("P99FrameTimeMs", item => item.Metrics?.Percentile99), ("P999FrameTimeMs", item => item.Metrics?.Percentile999), ("LongestFrameTimeMs", item => item.Metrics?.LongestFrame),
            ("PacingMs", item => item.Metrics?.Pacing), ("Stutters", item => item.Metrics?.Stutters), ("StuttersPerMinute", item => item.Metrics?.StuttersPerMinute), ("StutterTimePercent", item => item.Metrics?.StutterTime),
            ("NotDisplayedFrames", item => item.Metrics?.NotDisplayed), ("InvalidFrames", item => item.Metrics?.Invalid), ("Gaps", item => item.Metrics?.Gaps), ("GapSeconds", item => item.Metrics?.GapSeconds),
            ("Engine", item => item.Environment.Engine),
        ];
        var text = new StringBuilder().AppendLine(string.Join(',', columns.Select(column => column.Name)));
        foreach (var capture in captures) text.AppendLine(string.Join(',', columns.Select(column => Cell(column.Read(capture)))));
        return text.ToString();
    }

    private static string Cell(object? value)
    {
        var text = value switch { null => "", double number => number.ToString("0.####", CultureInfo.InvariantCulture), IFormattable other => other.ToString(null, CultureInfo.InvariantCulture), _ => value.ToString()! };
        // Free text of the user must not become a formula in a spreadsheet.
        if (value is string && text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r') text = "'" + text;
        return text.AsSpan().IndexOfAny(",\"\r\n") < 0 ? text : $"\"{text.Replace("\"", "\"\"")}\"";
    }

    internal static string Json(CaptureRecord capture)
    {
        var diagnosis = capture.Metrics is null ? null : BottleneckAnalysis.Analyze(capture);
        return JsonSerializer.Serialize(new { format = Format, version = 1, capture = capture with { Session = Guid.Empty, GameId = "", Profile = CaptureText.ProfileOf(capture) }, diagnosis }, Options);
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal static string Report(CaptureRecord capture)
    {
        var text = new StringBuilder();
        Title(text, "GamingBoost.Report.Title");
        text.AppendLine($"{capture.Game} · {CaptureText.When(capture.Started)}").AppendLine(CaptureText.StateOf(capture));
        foreach (var note in CaptureText.Notes(capture)) text.AppendLine($"- {note}");
        Section(text, "GamingBoost.Capture.Results", CaptureText.Metrics(capture).Select(line => $"{line.Name}: {line.Value}"));
        Section(text, "GamingBoost.Capture.Conditions", CaptureText.Conditions(capture).Select(line => $"{line.Name}: {line.Value}"));
        if (capture.Metrics is not null)
        {
            var diagnosis = BottleneckAnalysis.Analyze(capture);
            foreach (var finding in diagnosis.Findings)
            {
                var key = $"GamingBoost.Finding.{finding.Kind}";
                Section(text, "GamingBoost.Tab.Diagnosis",
                [
                    $"{CaptureText.Text(key)} · {CaptureText.GradeOf(finding.Grade)} · {CaptureText.IntervalOf(finding)}",
                    .. finding.Evidence.Select(evidence => $"- {CaptureText.EvidenceOf(evidence)}"),
                    CaptureText.Text(key + ".Body"), CaptureText.Text(key + ".Limit"),
                ]);
            }
            foreach (var caution in diagnosis.CautionKeys) text.AppendLine($"- {CaptureText.Text(caution)}");
        }
        text.AppendLine().AppendLine(CaptureText.Text("GamingBoost.Report.Method"));
        return text.ToString();
    }

    internal static string Report(IReadOnlyList<CaptureRecord> before, IReadOnlyList<CaptureRecord> after)
    {
        var result = CaptureComparison.Compare(before, after);
        var text = new StringBuilder();
        Title(text, "GamingBoost.History.Comparison");
        text.AppendLine(before[0].Game);
        Section(text, "GamingBoost.Compare.Before", before.Select(CaptureLineOf));
        Section(text, "GamingBoost.Compare.After", after.Select(CaptureLineOf));
        Section(text, "GamingBoost.Compare.Result", result.Rows.Select(row =>
            $"{CaptureText.NameOf(row.Metric)}: {CaptureText.SideOf(row.Metric, row.Before)} → {CaptureText.SideOf(row.Metric, row.After)} | {CaptureText.DifferenceOf(row)} | {CaptureText.VerdictOf(row.Verdict)}"));
        Section(text, "GamingBoost.Compare.Differences", result.Differences.Count == 0 ? [CaptureText.Text("GamingBoost.Compare.NoDifferences")] : result.Differences.Select(CaptureText.DifferenceText));
        if (CaptureText.MissingText(result) is { Length: > 0 } missing) text.AppendLine(missing);
        Section(text, "GamingBoost.Compare.Limits", result.WarningKeys.Append("GamingBoost.Compare.Warning.Cause").Select(CaptureText.Text));
        return text.ToString();

        static string CaptureLineOf(CaptureRecord capture) => $"{CaptureText.When(capture.Started)} · {CaptureText.ProfileOf(capture)} · {CaptureText.Fps(capture.Metrics!.AverageFps)} · {CaptureText.Seconds(capture.Metrics.Seconds)}";
    }

    private static void Title(StringBuilder text, string key) =>
        text.AppendLine($"WinCore Manager · {LocalizationService.Current[key]}").AppendLine(new string('=', 48));

    private static void Section(StringBuilder text, string key, IEnumerable<string> lines)
    {
        text.AppendLine().AppendLine(LocalizationService.Current[key]).AppendLine(new string('-', 48));
        foreach (var line in lines) text.AppendLine(line);
    }
}
