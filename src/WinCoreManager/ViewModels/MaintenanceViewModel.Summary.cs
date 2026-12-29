using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using static WinCoreManager.Models.MaintenanceFinding;

namespace WinCoreManager.ViewModels;

public partial class MaintenanceViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryDisplay))]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private MaintenanceSummary _summary = new(null, null, new(Empty), []);

    public MaintenanceSummaryDisplay SummaryDisplay => MaintenanceSummaryDisplay.Create(Summary);

    /// <summary>A finished (or refused) run has something to report; the card stays until the next run.</summary>
    public bool HasResult => Summary.Diagnostic.Finding is not (Empty or Running);

    internal Action? OpenHistoryRequested { get; set; }

    [RelayCommand]
    private void OpenHistory() => OpenHistoryRequested?.Invoke();

    /// <summary>The WMI check ends in moments and its card sits far below the shared progress card, so the card
    /// itself reports the run and keeps the last result.</summary>
    public bool IsCheckingWmi => IsRunning && Summary.ToolKey == Services.MaintenanceService.WmiVerifyRepositoryKey;

    [ObservableProperty]
    private LocalizedMessages? _wmiCheckResult;

    [ObservableProperty]
    private string _wmiCheckedAt = string.Empty;

    private void UpdateCards(MaintenanceSummary value)
    {
        if (value.ToolKey is not null && value.Diagnostic.Finding != Empty && Cards.TryGetValue(value.ToolKey, out var card))
            card.Set(value.Diagnostic, SummaryDisplay.Status);
        for (var index = 0; index < value.Phases.Count; index++)
            if (Cards.TryGetValue(value.Phases[index].ToolKey, out var phaseCard))
                phaseCard.Set(value.Phases[index].Diagnostic, SummaryDisplay.Phases[index].Status);
    }

    partial void OnSummaryChanged(MaintenanceSummary value)
    {
        UpdateCards(value);
        if (value.ToolKey != Services.MaintenanceService.WmiVerifyRepositoryKey) return;
        var finished = value.Diagnostic.Finding is not (Empty or Running);
        WmiCheckResult = finished ? new([.. SummaryDisplay.Status.Keys, .. SummaryDisplay.Result.Keys]) : null;
        WmiCheckedAt = finished ? LocalizationService.Source("Maintenance.WmiReport.CheckedAt", DateTime.Now) : string.Empty;
    }

    private void StartSummary(string key, string? title) => Summary = new(key, title, new(Running), []);

    private void FinishSummary(MaintenanceDiagnostic diagnostic) => Summary = Summary with { Diagnostic = diagnostic };
}

public sealed record MaintenanceLogLine(string Text, bool Native);

public sealed partial class MaintenanceCard(MaintenanceToolDef tool) : ObservableObject
{
    public MaintenanceToolDef Tool { get; } = tool;

    /// <summary>WcSymbol of the last run in this session; empty while the tool has not run.</summary>
    [ObservableProperty]
    private string _symbol = string.Empty;

    [ObservableProperty]
    private LocalizedMessages? _state;

    internal void Set(MaintenanceDiagnostic diagnostic, LocalizedMessages state)
    {
        State = state;
        Symbol = MaintenanceSummaryDisplay.SymbolOf(diagnostic);
    }
}

public sealed record MaintenancePhaseDisplay(string Title, LocalizedMessages Status, LocalizedMessages Result,
    LocalizedMessages? Recommendation, string Symbol)
{
    public bool HasRecommendation => Recommendation is not null;
}

public sealed record MaintenanceSummaryDisplay(string? Title, LocalizedMessages Status,
    LocalizedMessages? Analysis, LocalizedMessages Result, LocalizedMessages? Recommendation,
    IReadOnlyList<MaintenancePhaseDisplay> Phases, string Symbol)
{
    private const string Prefix = "Maintenance.Summary.";
    public bool ShowDetails => Analysis is not null;
    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);

    internal static MaintenanceSummaryDisplay Create(MaintenanceSummary summary)
    {
        var finding = summary.Diagnostic.Finding;
        if (summary.ToolKey is "mrt" or "memory" or "perfmon" && finding is not (Empty or Running))
            return new(summary.Title, Text("Native.Status." + finding), Text($"Analysis.{summary.ToolKey}"),
                Text("Native.Result." + finding), null, [], SymbolOf(summary.Diagnostic));
        var isFullRepair = summary.ToolKey == MaintenanceSummary.FullRepairKey;
        var title = isFullRepair ? LocalizationService.Source("UI.FullRepair") : summary.Title;
        var introductory = finding is Empty or Running;
        return new(title, State(summary.Diagnostic),
            introductory ? null : Text($"Analysis.{summary.ToolKey}"),
            isFullRepair && finding == Inconclusive ? Text("Result.FullInconclusive") : ResultText(summary.Diagnostic),
            introductory ? null : Recommend(summary.Diagnostic, summary.ToolKey),
            summary.Phases.Select(phase => new MaintenancePhaseDisplay(phase.Title,
                phase.Started || phase.Diagnostic.Finding is NotRun or Interrupted
                    ? State(phase.Diagnostic) : Text("Status.NotRun"),
                phase.Diagnostic.Finding == Cancelled && !phase.Started
                    ? Text("Result.CancelledBeforeStart") : ResultText(phase.Diagnostic),
                phase.Diagnostic.Finding is DismRestored or DismClean or SfcClean or SfcRepaired
                    ? null : Recommend(phase.Diagnostic, phase.ToolKey),
                SymbolOf(phase.Diagnostic))).ToArray(), SymbolOf(summary.Diagnostic));
    }

    // The symbol repeats the written status; it never upgrades it (only clean, repaired or completed look like success).
    internal static string SymbolOf(MaintenanceDiagnostic diagnostic) => StateKey(diagnostic) switch
    {
        "Running" => "running",
        "Clean" or "Repaired" or "Completed" or "NoCleanupNeeded" => "success",
        "Problems" or "Restart" or "CleanupRecommended" => "attention",
        "Partial" => "partial",
        "Unresolved" or "Failed" => "failure",
        "Cancelled" => "cancelled",
        _ => "info",
    };

    private static LocalizedMessages State(MaintenanceDiagnostic diagnostic) => Text("Status." + StateKey(diagnostic));

    private static string StateKey(MaintenanceDiagnostic diagnostic) => diagnostic.RestartRequired
        ? "Restart"
        : diagnostic.Finding switch
        {
            Empty => "Empty",
            Running => "Running",
            NotRun => "NotRun",
            Cancelled => "Cancelled",
            Interrupted or Inconclusive => "Inconclusive",
            SfcClean or DismClean or DiskClean => "Clean",
            DismCleanupNotNeeded => "NoCleanupNeeded",
            DismCleanupRecommended => "CleanupRecommended",
            SfcViolations or DismRepairable or DiskProblems or DiskOfflineRepair => "Problems",
            SfcRepaired or DismRestored or DiskRepaired => "Repaired",
            SfcPartial or DismPartial or FullPartial => "Partial",
            SfcUnrepaired or DismRepairPending or DismNotRepairable => "Unresolved",
            DnsFlushed or DismCleanupCompleted or WinsockReset or FullCompleted => "Completed",
            WmiRepositoryConsistent => "Clean",
            WmiRepositoryInconsistent => "Problems",
            _ => "Failed",
        };

    internal static LocalizedMessages ResultText(MaintenanceDiagnostic diagnostic) => Text($"Result.{diagnostic.Finding}",
        diagnostic.RestartRequired && diagnostic.Finding != WinsockReset ? "Result.Restart" : null);

    private static LocalizedMessages Recommend(MaintenanceDiagnostic diagnostic, string? toolKey)
    {
        var key = diagnostic.Finding switch
        {
            SfcClean or DismClean or DiskClean or DismCleanupNotNeeded or WmiRepositoryConsistent => "None",
            DismCleanupRecommended => "RunComponentCleanup",
            DismCleanupCompleted => "CheckSymptoms",
            DismAnalyzeFailed or DismCleanupFailed => "DismLog",
            WmiRepositoryInconsistent => "WmiInconsistent",
            WmiCheckFailed => "WmiFailed",
            SfcViolations or DismRestored => "RunSfc",
            SfcRepaired or FullCompleted => "CheckSymptoms",
            DiskRepaired => "DiskRepairedCheck",
            SfcPartial or SfcUnrepaired => "SfcUnrepaired",
            DismRepairable when toolKey == "dism_checkhealth" => "RunScanHealth",
            DismRepairable or DismRepairPending => "RunRestoreHealth",
            DismNotRepairable => "SeekSupport",
            DismSourceMissing => "DismSource",
            DismPartial when diagnostic.SourceMissing => "DismSource",
            DismPartial or DismRepairFailed => "DismLog",
            DiskProblems or DiskOfflineRepair => "DiskAdditional",
            DnsFlushed or DnsFailed => "DnsTest",
            WinsockReset => "WinsockRestart",
            WinsockFailed => "WinsockFailed",
            AccessDenied when toolKey == Services.MaintenanceService.WmiVerifyRepositoryKey => "WmiAccess",
            AccessDenied => "CheckAccess",
            Cancelled => "RepeatWhenReady",
            Interrupted => "CheckProcess",
            FullPartial or FullFailed or Inconclusive when toolKey == MaintenanceSummary.FullRepairKey => "ReviewPhases",
            NotRun => "AfterPreviousPhase",
            _ => "CheckLog",
        };
        if (key == "WinsockRestart")
            return Text("Next.WinsockRestart");
        if (diagnostic.RestartRequired && key is "RunSfc" or "CheckLog")
            return Text("Next.Restart");
        return Text(diagnostic.RestartRequired ? "Next.Restart" : $"Next.{key}",
            diagnostic.RestartRequired && key != "ReviewPhases" ? $"Next.{key}" : null);
    }

    private static LocalizedMessages Text(string key, string? extra = null) =>
        extra is null ? new(Prefix + key) : new(Prefix + key, Prefix + extra);
}
