using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Services.FixMyPc;

// The only shape that may be saved, compared or exported. Each field is copied by name below: a new field of the analysis stays out until
// someone writes it here, and FixMyPcTests has the list of what is allowed.
internal sealed record FixReport(int Version, string App, FixProfile Profile, bool HardwareOnly, bool DetailedHardware, FixOutcome Outcome, DateTimeOffset At, double Seconds,
    IReadOnlyList<FixReportSource> Sources, IReadOnlyList<FixReportItem> Items, IReadOnlyList<FixReportComponent> Components, IReadOnlyList<FixReportResult> Hardware,
    IReadOnlyList<FixReportStep> Steps,
    // Optional so that the history saved before this field still opens.
    DateTimeOffset? HardwareAt = null,
    // When the list of updates is older than the analysis: the day it was read.
    DateTimeOffset? UpdatesAt = null)
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() },
        // A damaged history must fail here and not on the screen.
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    };

    internal static FixReport From(FixAnalysis analysis, FixRun? run = null) => new(2, GitHubReleases.InstalledVersion.ToString(), analysis.Request.Profile,
        analysis.Request.HardwareOnly, analysis.Facts.Hardware?.Profile == DiagnosticProfile.Detailed, analysis.Outcome, analysis.FinishedAt,
        Math.Round((analysis.FinishedAt - analysis.StartedAt).TotalSeconds, 1),
        [.. analysis.Sources.Select(source => new FixReportSource(source.Kind, source.State, Math.Round(source.Took.TotalSeconds, 1)))],
        [.. analysis.Recommendations.Select(item => new FixReportItem(item.RuleId, item.Answer.Name, item.Area, item.Answer.Level, item.Answer.Severity,
            item.Answer.Confidence, Target(item.Target), item.Personal ? null : item.Name, item.Personal, Values(item.Evidence), [.. item.Offers.Select(offer => offer.ActionId).Distinct()]))],
        [.. analysis.Facts.Hardware?.Inventory.Select(part => new FixReportComponent(part.Id, part.Category, part.Name, Values(part.Details))) ?? []],
        [.. analysis.Facts.Hardware?.Alerts.Select(alert => new FixReportResult(alert.Id, alert.Verdict.Name, alert.Category, alert.Verdict.State, alert.Verdict.Severity,
                alert.Verdict.Confidence, alert.ComponentId, alert.Component, false, Values([.. alert.Because.SelectMany(part => part.Evidence)]))) ?? [],
            .. analysis.Facts.Hardware?.Results.Select(result => new FixReportResult(result.RuleId, result.Verdict.Name, result.Category, result.State, result.Verdict.Severity,
                result.Verdict.Confidence, result.ComponentId, result.Component, result.AlertId is not null, Values(result.Evidence))) ?? []],
        run is null ? [] : StepsOf(run.Results, run.StartedAt), analysis.Facts.HardwareReadAt, analysis.Facts.Updates is { Reused: true } updates ? updates.At : null);

    internal static IReadOnlyList<FixReportStep> StepsOf(IEnumerable<FixStepResult> results, DateTimeOffset at, bool undo = false) =>
        [.. results.Select(result => new FixReportStep(at, result.Step.Action.Id, undo, Target(result.Step.Target),
            result.Step.Action.Service == FixService.Startup ? null : result.Step.Name, result.State, result.Reason, Values(result.Before),
            Values(result.After), Math.Round(result.Took.TotalSeconds, 1)))];

    internal string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>The id of a startup entry is made from its path or its name, so only its kind is kept.</summary>
    private static string Target(string target) => target.StartsWith("startup/", StringComparison.Ordinal) ? "startup" : target;

    private static IReadOnlyList<FixReportValue> Values(IReadOnlyList<DiagnosticEvidence> evidence) =>
        [.. evidence.Select(value => new FixReportValue(value.Key, value.Value is DateTime date ? date.ToString("s", CultureInfo.InvariantCulture)
            : Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? "", value.Unit))];
}

internal sealed record FixReportSource(FixSourceKind Kind, ReadingState State, double Seconds);
internal sealed record FixReportItem(string Rule, string Answer, FixArea Area, FixLevel Level, DiagnosticSeverity Severity, DiagnosticConfidence Confidence,
    string Target, string? Component, bool Personal, IReadOnlyList<FixReportValue> Evidence, IReadOnlyList<string> Actions)
{
    /// <summary>The shape that has the words. The hardware diagnosis names its own answers.</summary>
    internal FixRecommendation Recommendation => new(Rule, Area, new(Answer, Level, Severity, Confidence), Target, Component, Personal, [.. Evidence.Select(value => value.Read())], [],
        default, FixMyPcRules.All.Any(rule => rule.Id == Rule) ? null : FixReportResult.VerdictOf(Rule, Answer));
}

/// <summary>The id is a position, such as disk/0, and never comes from a serial number.</summary>
internal sealed record FixReportComponent(string Id, DiagnosticCategory Category, string Name, IReadOnlyList<FixReportValue> Details);

/// <param name="Told">An alert of this list already tells it.</param>
internal sealed record FixReportResult(string Rule, string Answer, DiagnosticCategory Category, DiagnosticState State, DiagnosticSeverity Severity, DiagnosticConfidence Confidence,
    string Target, string? Component, bool Told, IReadOnlyList<FixReportValue> Evidence)
{
    internal static DiagnosticVerdict VerdictOf(string rule, string answer) => DiagnosticRules.All.Where(known => known.Id == rule).SelectMany(known => known.Verdicts)
        .Concat(DiagnosticRules.Correlations.Where(known => known.Id == rule).Select(known => known.Verdict)).Concat(DiagnosticRules.Common)
        .FirstOrDefault(verdict => verdict.Name == answer) ?? new(answer, DiagnosticState.Inconclusive);
}

/// <param name="Undo">The step put the change back.</param>
internal sealed record FixReportStep(DateTimeOffset At, string Action, bool Undo, string Target, string? Name, FixStepState State, FixReason Reason, IReadOnlyList<FixReportValue> Before,
    IReadOnlyList<FixReportValue> After, double Seconds);

internal sealed record FixReportValue(string Key, string Value, string Unit)
{
    /// <summary>The value in the type it had, so that it is written in the language of the person. Text that looks like a number, such as the version
    /// of a firmware, has no unit and stays as it is.</summary>
    internal DiagnosticEvidence Read() => new(Key, bool.TryParse(Value, out var flag) ? flag
        : DateTime.TryParseExact(Value, "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
        : Unit is "B" or "B/s" && ulong.TryParse(Value, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) ? bytes
        : Unit.Length > 0 && double.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : Value, Unit, "", default);
}

/// <summary>How many of each kind. A result that an alert already tells, and a rule that could not be answered, are not counted twice.</summary>
internal sealed record FixSummary(int Confirmed, int Attention, int Improvements, int Normal, int Unavailable)
{
    internal static FixSummary Of(FixReport report)
    {
        int Count(params FixLevel[] levels) => report.Items.Count(item => levels.Contains(item.Level));
        // A rule of the system is silent when all is well. It only counts when its source was read and no other rule says the reading was not enough.
        var unsure = FixMyPcRules.All.Where(rule => report.Items.Any(item => item.Rule == rule.Id && item.Level == FixLevel.Unavailable)).Select(rule => rule.Requires).ToHashSet();
        var quiet = FixMyPcRules.All.Count(rule => rule.Requires is { } source && source != FixSourceKind.Hardware && !unsure.Contains(source) &&
            report.Sources.Any(read => read.Kind == source && read.State == ReadingState.Available) && report.Items.All(item => item.Rule != rule.Id));
        return new(Count(FixLevel.ConfirmedProblem), Count(FixLevel.Indication), Count(FixLevel.Opportunity, FixLevel.Prevention, FixLevel.Optional),
            quiet + report.Hardware.Count(result => result is { State: DiagnosticState.Normal, Told: false }),
            report.Items.Where(item => item.Level == FixLevel.Unavailable).Sum(item => item.Evidence.Where(value => value.Key == "Checks")
                .Select(value => int.TryParse(value.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var checks) ? checks : 1).DefaultIfEmpty(1).Sum()));
    }

    /// <summary>The name of the sentence that describes the whole. There is no score: the counts are of different things.</summary>
    internal string Overall(FixReport report) => report.Outcome == FixOutcome.Cancelled ? "Cancelled" : Confirmed > 0 ? "Confirmed" : Attention > 0 ? "Attention"
        : Improvements > 0 ? "Improvements" : Normal > 0 ? "Nothing" : "Unknown";
    /// <summary>A confirmed problem that is not serious, such as a leftover startup entry, does not alarm.</summary>
    internal string Tone(FixReport report) => Overall(report) switch
    {
        "Confirmed" => report.Items.Any(item => item is { Level: FixLevel.ConfirmedProblem, Severity: >= DiagnosticSeverity.High }) ? "Danger" : "Warning",
        "Attention" or "Cancelled" => "Warning",
        "Improvements" => "Info",
        "Nothing" => "Success",
        _ => "",
    };
}
