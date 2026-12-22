using WinCoreManager.Localization;

namespace WinCoreManager.Models;

/// <summary>Real operational stage reported during official uninstaller execution.</summary>
public enum UninstallProgressStage
{
    Starting = 0,
    AwaitingUac = 1,
    Running = 2,
    WaitingDelegated = 3,
    ConfirmingResult = 4,
}

/// <summary>Structured progress update emitted during uninstall execution.</summary>
public sealed record UninstallProgressUpdate(
    InstalledProgram Program,
    int Index,
    int Total,
    UninstallProgressStage Stage);

/// <summary>Read-only scan phase reported while checking post-uninstall leftovers.</summary>
public enum ResidueScanPhase
{
    Inventory = 0,
    Files = 1,
    Registry = 2,
}

/// <summary>Structured progress update emitted during post-uninstall leftover analysis.</summary>
/// <param name="Processed">Itens ou chaves já processados pela fonte atual, quando mensurável.</param>
/// <param name="Found">Candidatos encontrados até o momento.</param>
/// <param name="Elapsed">Tempo decorrido da investigação até o evento.</param>
public sealed record ResidueScanProgress(
    string ProgramName,
    ResidueScanPhase Phase,
    string? Location = null,
    int Processed = 0,
    int Found = 0,
    TimeSpan? Elapsed = null);

/// <summary>Request presented to the user after confirmed uninstall(s) before starting any leftover scan.</summary>
public sealed class PostUninstallOfferRequest
{
    public required IReadOnlyList<InstalledProgram> ConfirmedPrograms { get; init; }
    public required IReadOnlyList<UninstallExecutionResult> AllResults { get; init; }
    public bool HasExcludedItems { get; init; }

    public string Title => LocalizationService.Current["Uninstaller.Offer.Title"];

    public string Message => ConfirmedPrograms.Count == 1
        ? LocalizationService.Current.Format("Uninstaller.Offer.SingleSuccess", ConfirmedPrograms[0].Name)
        : LocalizationService.Current.Format("Uninstaller.Offer.BatchSuccess", ConfirmedPrograms.Count);

    public string Question => ConfirmedPrograms.Count == 1
        ? LocalizationService.Current["Uninstaller.Offer.QuestionSingle"]
        : LocalizationService.Current["Uninstaller.Offer.QuestionBatch"];

    public string? BatchNote => HasExcludedItems
        ? LocalizationService.Current["Uninstaller.Offer.BatchPartialNote"]
        : null;

    public bool ShowProgramList => ConfirmedPrograms.Count > 1;
    public IReadOnlyList<string> ConfirmedProgramNames => ConfirmedPrograms.Select(p => p.Name).ToArray();
}

/// <summary>Outcome returned from a post-uninstall leftover review and optional removal session.</summary>
public sealed class PostUninstallCleanupOutcome
{
    public int FoundEligibleCount { get; init; }
    public int NonEligibleCount { get; init; }
    public int RemovedCount { get; init; }
    public int FailedCount { get; init; }
    public int BlockedCount { get; init; }
    public int PreservedCount { get; init; }
    public bool WasCanceled { get; init; }
    public bool RemovalAttempted { get; init; }
}

/// <summary>Severity tone for the Phase 8 final summary card.</summary>
public enum PostUninstallSummarySeverity
{
    Success = 0,
    Warning = 1,
    Error = 2,
    Neutral = 3,
}

/// <summary>Final structured summary shown after an uninstall (and optional leftover analysis/removal) finishes.</summary>
public sealed class PostUninstallSummary
{
    public required PostUninstallSummarySeverity Severity { get; init; }

    /// <summary>The removal finished with some items left: shown with its own symbol.</summary>
    public bool IsPartial { get; init; }
    public required string TitleKey { get; init; }
    public required string AppsText { get; init; }
    public required string UninstallStatusText { get; init; }
    public required string AnalysisStatusText { get; init; }
    public string? FoundText { get; init; }
    public string? RemovedText { get; init; }
    public string? PreservedText { get; init; }
    public string? IssuesText { get; init; }
    public string? RebootText { get; init; }
    public bool CanReviewRemaining { get; init; }
    public bool CanInspectNonEligible { get; init; }

    public string Title => LocalizationService.Source(TitleKey);
}
