using System.Text.Json.Serialization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Services.HardwareDiagnosis;

internal enum DiagnosticProfile { Quick, Detailed }
internal enum DiagnosticCategory { Processor, Graphics, Memory, Storage, Board, Cooling, Stability }

/// <summary>What the evidence allows to say. Indication is a suspicion; Confirmed means the component, its driver or Windows said so itself.</summary>
internal enum DiagnosticState { Normal, Attention, Indication, Confirmed, Inconclusive, Unavailable, NotApplicable }

/// <summary>How much the condition matters if it is true. It says nothing about how sure the engine is.</summary>
internal enum DiagnosticSeverity { None, Low, Moderate, High, Critical }

/// <summary>How well the evidence supports the conclusion. It says nothing about how serious the condition is.</summary>
internal enum DiagnosticConfidence { None, Low, Medium, High }

internal enum DiagnosticSourceKind { Processor, Graphics, Memory, Board, Disks, Volumes, Devices, Events, Sensors }
internal enum DiagnosticOutcome { Completed, Partial, Cancelled }

/// <summary>One observed fact. The key is stable and the value is raw, so no conclusion or export depends on the display language.</summary>
internal sealed record DiagnosticEvidence(string Key, object Value, string Unit, string Source, DateTimeOffset At);

/// <summary>One possible answer of a rule. Physical: only an inspection of the computer can settle it.</summary>
internal sealed record DiagnosticVerdict(string Name, DiagnosticState State, DiagnosticSeverity Severity = DiagnosticSeverity.None,
    DiagnosticConfidence Confidence = DiagnosticConfidence.None, bool Physical = false);

/// <summary>What a rule concluded about one component. AlertId points to the correlated alert that already tells the same story.</summary>
internal sealed record DiagnosticResult(string RuleId, DiagnosticCategory Category, string ComponentId, string? Component,
    DiagnosticVerdict Verdict, IReadOnlyList<DiagnosticEvidence> Evidence, DateTimeOffset At)
{
    public DiagnosticState State => Verdict.State;
    public bool NeedsElevation => Verdict == DiagnosticRules.NeedsElevation;
    public string? AlertId { get; init; }
}

/// <summary>A conclusion that needs more than one result. The results stay in the session with their own evidence.</summary>
internal sealed record DiagnosticAlert(string Id, DiagnosticCategory Category, string ComponentId, string? Component,
    DiagnosticVerdict Verdict, IReadOnlyList<DiagnosticResult> Because, DateTimeOffset At);

/// <summary>A component without serial number, unique identifier, path or computer name.</summary>
internal sealed record DiagnosticComponent(string Id, DiagnosticCategory Category, string Name, IReadOnlyList<DiagnosticEvidence> Details);

internal sealed record DiagnosticSource(DiagnosticSourceKind Kind, ReadingState State, TimeSpan Took, bool Cancelled = false);

/// <summary>Observed goes from 0 to 1 over the sensor window.</summary>
internal sealed record DiagnosticProgress(int FinishedSources, int TotalSources, double Observed);

/// <summary>
/// The whole answer of one run. A cancelled or partial session is still valid: what could not be read is Unavailable, never normal.
/// Facts keeps what was read, for the next step to use without asking the computer again. It stays in memory and is never exported.
/// </summary>
internal sealed record DiagnosticSession(Guid Id, DiagnosticProfile Profile, DiagnosticOutcome Outcome, DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt, IReadOnlyList<DiagnosticComponent> Inventory, IReadOnlyList<DiagnosticResult> Results,
    IReadOnlyList<DiagnosticAlert> Alerts, IReadOnlyList<DiagnosticSource> Sources,
    [property: JsonIgnore] HardwareFacts Facts);
