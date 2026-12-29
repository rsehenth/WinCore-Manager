namespace WinCoreManager.Models;

public enum MaintenanceFinding
{
    Empty, Running, NotRun, StartFailed, Interrupted, Cancelled, Inconclusive,
    AccessDenied, SfcClean, SfcViolations, SfcRepaired, SfcUnrepaired, SfcPartial, SfcOperationFailed,
    DismClean, DismRepairable, DismNotRepairable, DismRestored, DismRepairPending, DismPartial,
    DismRepairFailed, DismSourceMissing, DismInvalidArguments,
    DismCleanupRecommended, DismCleanupNotNeeded, DismAnalyzeFailed,
    DismCleanupCompleted, DismCleanupFailed,
    DiskClean, DiskRepaired, DiskProblems, DiskOfflineRepair,
    DnsFlushed, DnsFailed,
    WinsockReset, WinsockFailed,
    FullCompleted, FullPartial, FullFailed,
    WmiRepositoryConsistent, WmiRepositoryInconsistent, WmiCheckFailed,
}

public sealed record MaintenanceDiagnostic(
    MaintenanceFinding Finding, bool RestartRequired = false, bool SourceMissing = false);

public sealed record MaintenancePhase(
    string ToolKey, string Title, MaintenanceDiagnostic Diagnostic, bool Started);

public sealed record MaintenanceSummary(
    string? ToolKey, string? Title, MaintenanceDiagnostic Diagnostic, IReadOnlyList<MaintenancePhase> Phases)
{
    public const string FullRepairKey = "full_repair";
}
