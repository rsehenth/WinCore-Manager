using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;

namespace WinCoreManager.Services.FixMyPc;

// The only shape that may be saved, compared or exported. Each field is copied by name below: a new field of the analysis stays out until
// someone writes it here, and FixMyPcTests has the list of what is allowed.
internal sealed record FixReport(int Version, FixProfile Profile, FixOutcome Outcome, DateTimeOffset At, double Seconds,
    IReadOnlyList<FixReportSource> Sources, IReadOnlyList<FixReportItem> Items, IReadOnlyList<FixReportStep> Steps)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() },
    };

    internal static FixReport From(FixAnalysis analysis, FixRun? run = null) => new(1, analysis.Request.Profile, analysis.Outcome, analysis.FinishedAt,
        Math.Round((analysis.FinishedAt - analysis.StartedAt).TotalSeconds, 1),
        [.. analysis.Sources.Select(source => new FixReportSource(source.Kind, source.State, Math.Round(source.Took.TotalSeconds, 1)))],
        [.. analysis.Recommendations.Select(item => new FixReportItem(item.RuleId, item.Answer.Name, item.Area, item.Answer.Level, item.Answer.Severity,
            item.Answer.Confidence, Target(item.Target), item.Personal ? null : item.Name, Values(item.Evidence), [.. item.Offers.Select(offer => offer.ActionId).Distinct()]))],
        [.. run?.Results.Select(result => new FixReportStep(result.Step.Action.Id, Target(result.Step.Target), result.State, result.Reason, Values(result.Before),
            Values(result.After), Math.Round(result.Took.TotalSeconds, 1))) ?? []]);

    internal string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>The id of a startup entry is made from its path or its name, so only its kind is kept.</summary>
    private static string Target(string target) => target.StartsWith("startup/", StringComparison.Ordinal) ? "startup" : target;

    private static IReadOnlyList<FixReportValue> Values(IReadOnlyList<DiagnosticEvidence> evidence) =>
        [.. evidence.Select(value => new FixReportValue(value.Key, Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? "", value.Unit))];
}

internal sealed record FixReportSource(FixSourceKind Kind, ReadingState State, double Seconds);
internal sealed record FixReportItem(string Rule, string Answer, FixArea Area, FixLevel Level, DiagnosticSeverity Severity, DiagnosticConfidence Confidence,
    string Target, string? Component, IReadOnlyList<FixReportValue> Evidence, IReadOnlyList<string> Actions);
internal sealed record FixReportStep(string Action, string Target, FixStepState State, FixReason Reason, IReadOnlyList<FixReportValue> Before,
    IReadOnlyList<FixReportValue> After, double Seconds);
internal sealed record FixReportValue(string Key, string Value, string Unit);
