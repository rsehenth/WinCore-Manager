using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Services.HardwareDiagnosis;

/// <summary>The words of a diagnosis. The engine only produces codes; this is the one place where they become text.</summary>
internal static class DiagnosisText
{
    internal static string Title(string ruleId, CultureInfo culture) => Text($"Diagnosis.{ruleId}.Title", culture);
    internal static string Finding(string ruleId, DiagnosticVerdict verdict, CultureInfo culture) => Text(Key(ruleId, verdict), culture);
    /// <summary>What can be checked next. Empty when there is nothing to do.</summary>
    internal static string? Advice(string ruleId, DiagnosticVerdict verdict, CultureInfo culture) => Optional(Key(ruleId, verdict) + ".Advice", culture);
    /// <summary>What this check cannot say.</summary>
    internal static string? Limits(string ruleId, CultureInfo culture) => Optional($"Diagnosis.{ruleId}.Limits", culture);
    internal static string Name<T>(T value, CultureInfo culture) where T : struct, Enum => Text($"Diagnosis.{typeof(T).Name}.{value}", culture);

    internal static string Label(DiagnosticEvidence evidence, CultureInfo culture) => Text($"Diagnosis.Evidence.{evidence.Key}", culture);
    // The evidence that measures memory, not disk space. Keys are saved in the history, so old analyses read the same way.
    private static readonly HashSet<string> Memory =
        ["Installed", "DedicatedMemory", "VideoMemoryUsed", "VideoMemoryTotal", "VideoMemoryShared", "MemoryAvailableMin", "ProcessMemory"];

    internal static string Value(DiagnosticEvidence evidence, CultureInfo culture) => evidence.Value is bool flag
        ? Text(flag ? "Diagnosis.Yes" : "Diagnosis.No", culture)
        : HardwareReading.Create(Memory.Contains(evidence.Key) ? "ram" : "", "", evidence.Value, evidence.Source, evidence.At, evidence.Unit).Render(culture);

    internal static string Key(string ruleId, DiagnosticVerdict verdict) =>
        DiagnosticRules.Common.Contains(verdict) ? $"Diagnosis.Common.{verdict.Name}" : $"Diagnosis.{ruleId}.{verdict.Name}";

    private static string Text(string key, CultureInfo culture) => Optional(key, culture) ?? key;
    private static string? Optional(string key, CultureInfo culture) => LocalizationService.Resources.GetString(key, culture);
}
