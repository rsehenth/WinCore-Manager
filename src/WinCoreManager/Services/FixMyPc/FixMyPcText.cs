using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Services.HardwareDiagnosis;

namespace WinCoreManager.Services.FixMyPc;

/// <summary>The words of FixMyPC. The engine only produces codes; what the hardware diagnosis concluded keeps the words it already has.</summary>
internal static class FixMyPcText
{
    /// <summary>The name that people see. FixMyPC stays the name in the code and in the files.</summary>
    internal static string Title(CultureInfo culture) => Text("FixMyPc.Title", culture);
    internal static string Title(FixRecommendation item, CultureInfo culture) => item.Hardware is null ? Text($"FixMyPc.{item.RuleId}.Title", culture) : DiagnosisText.Title(item.RuleId, culture);
    internal static string Finding(FixRecommendation item, CultureInfo culture) => item.Hardware is { } verdict ? DiagnosisText.Finding(item.RuleId, verdict, culture)
        : Text($"FixMyPc.{item.RuleId}.{item.Answer.Name}", culture);
    /// <summary>Why it is worth it and what to do.</summary>
    internal static string? Advice(FixRecommendation item, CultureInfo culture) => item.Hardware is { } verdict ? DiagnosisText.Advice(item.RuleId, verdict, culture)
        : Optional($"FixMyPc.{item.RuleId}.{item.Answer.Name}.Advice", culture);
    /// <summary>What this check cannot say.</summary>
    internal static string? Limits(FixRecommendation item, CultureInfo culture) => item.Hardware is null ? Optional($"FixMyPc.{item.RuleId}.Limits", culture) : DiagnosisText.Limits(item.RuleId, culture);

    /// <summary>What the numbers of the answer leave out: a size that is only a part, or a list older than the analysis.</summary>
    internal static string? Note(FixRecommendation item, DateTimeOffset? updatesAt, CultureInfo culture) =>
        item.Evidence.Any(value => value.Key == FixMyPcRules.Incomplete) ? Page("Note.Incomplete", culture)
        : item.RuleId is "updates.available" or "updates.unknown" ? UpdatesNote(updatesAt, culture) : null;
    internal static string? UpdatesNote(DateTimeOffset? at, CultureInfo culture) => at is { } read ? Page("Note.Updates", culture, read.ToLocalTime().ToString("g", culture)) : null;

    internal static string Name(FixAction action, CultureInfo culture) => Text($"FixMyPc.Action.{action.Id}.Name", culture);
    internal static string Changes(FixAction action, CultureInfo culture) => Text($"FixMyPc.Action.{action.Id}.Changes", culture);
    internal static string Benefit(FixAction action, CultureInfo culture) => Text($"FixMyPc.Action.{action.Id}.Benefit", culture);
    internal static string Risk(FixAction action, CultureInfo culture) => Text($"FixMyPc.Action.{action.Id}.Risk", culture);
    internal static string Name<T>(T value, CultureInfo culture) where T : struct, Enum => Text($"FixMyPc.{typeof(T).Name}.{value}", culture);

    internal static string Label(DiagnosticEvidence evidence, CultureInfo culture) => Optional($"FixMyPc.Evidence.{evidence.Key}", culture) ?? DiagnosisText.Label(evidence, culture);
    internal static string Value(DiagnosticEvidence evidence, CultureInfo culture) => DiagnosisText.Value(evidence, culture);

    /// <summary>The words of the page itself.</summary>
    internal static string Page(string key, CultureInfo culture, params object[] values) =>
        values.Length == 0 ? Text("FixMyPc.Page." + key, culture) : string.Format(culture, Text("FixMyPc.Page." + key, culture), values);

    internal static string Kind(FixReport report, CultureInfo culture) => report switch
    {
        { HardwareOnly: true, DetailedHardware: true } => Page("Kind.HardwareDetailed", culture),
        { HardwareOnly: true } => Page("Kind.Hardware", culture),
        _ => Name(report.Profile, culture),
    };

    internal static string Time(TimeSpan time, CultureInfo culture) => time.TotalSeconds < 60
        ? string.Create(culture, $"{time.TotalSeconds:0.#} s") : string.Create(culture, $"{(int)time.TotalMinutes} min {time.Seconds:00} s");

    /// <summary>What the result leaves for the person to do.</summary>
    internal static string? Next(FixStepState state, FixAction action, bool undo, CultureInfo culture) => state switch
    {
        FixStepState.RestartRequired => Page("Next.Restart", culture),
        FixStepState.Unverified => Page(action.Repairs ? "Next.VerifyRepair" : "Next.Verify", culture),
        FixStepState.ProblemPersists => Page("Next.Persists", culture),
        FixStepState.Partial when !undo => Page("Next.Partial", culture),
        _ => null,
    };

    /// <summary>Tones of the StatusBadge template. Something optional never looks like a problem.</summary>
    internal static string Tone(FixLevel level, DiagnosticSeverity severity) => level switch
    {
        FixLevel.ConfirmedProblem => severity >= DiagnosticSeverity.High ? "Danger" : "Warning",
        FixLevel.Indication => "Warning",
        FixLevel.Unavailable => "",
        _ => "Info",
    };
    internal static string Tone(DiagnosticState state, DiagnosticSeverity severity) => state switch
    {
        DiagnosticState.Normal => "Success",
        DiagnosticState.Confirmed => severity >= DiagnosticSeverity.High ? "Danger" : "Warning",
        DiagnosticState.Indication or DiagnosticState.Attention => "Warning",
        _ => "",
    };
    internal static string Tone(FixStepState state) => state switch
    {
        FixStepState.Verified => "Success",
        FixStepState.Unverified => "Info",
        FixStepState.Failed => "Danger",
        FixStepState.NotRun or FixStepState.Cancelled => "",
        _ => "Warning",
    };

    private static string Text(string key, CultureInfo culture) => Optional(key, culture) ?? key;
    private static string? Optional(string key, CultureInfo culture) => LocalizationService.Resources.GetString(key, culture);
}
