using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Services.Notifications;

/// <summary>
/// Translates verified module outcomes into localized, privacy-safe operational notification requests.
/// Native titles and bodies never include file paths, program names, account names, IP/MAC addresses,
/// hardware identifiers, technical logs, or command arguments.
/// </summary>
internal static class ModuleNotificationFactory
{
    // ------------------------------------------------------------------ 1. Updates
    internal static OperationNotificationRequest ForUpdateCheck(
        string operationId,
        bool failed,
        bool cancelled,
        bool incomplete,
        int availableCount)
    {
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        if (cancelled)
        {
            outcome = NotificationOutcome.Cancelled;
            title = new("Notification.Updates.Check.TitleCancelled");
            summary = new("Notification.Updates.Check.SummaryCancelled");
        }
        else if (failed)
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.Updates.Check.TitleFailed");
            summary = new("Notification.Updates.Check.SummaryFailed");
        }
        else if (incomplete)
        {
            outcome = NotificationOutcome.Partial;
            title = new("Notification.Updates.Check.TitlePartial");
            summary = availableCount switch
            {
                0 => new("Notification.Updates.Check.SummaryPartialNone"),
                1 => new("Notification.Updates.Check.SummaryPartialOne"),
                _ => new("Notification.Updates.Check.SummaryPartialMany", availableCount),
            };
        }
        else
        {
            outcome = NotificationOutcome.Success;
            title = new("Notification.Updates.Check.TitleSuccess");
            summary = availableCount switch
            {
                0 => new("Notification.Updates.Check.SummaryNone"),
                1 => new("Notification.Updates.Check.SummaryOne"),
                _ => new("Notification.Updates.Check.SummaryMany", availableCount),
            };
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Updates,
            NotificationOperationKind.UpdateCheck,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Updates, SubSection: "Scan", FallbackHistoryType: HistoryType.Update));
    }

    internal static OperationNotificationRequest ForUpdateBatch(
        string operationId,
        int succeeded,
        int failed,
        int cancelled,
        int inconclusive,
        int notStarted,
        bool hasInterrupted,
        bool cancelRequested,
        bool restartRequired,
        bool alreadyPlayedSound)
    {
        var issues = failed + cancelled + inconclusive + notStarted;
        var hasUncertain = hasInterrupted || inconclusive > 0;
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        if (succeeded > 0 && issues == 0 && !hasInterrupted && !cancelRequested)
        {
            outcome = NotificationOutcome.Success;
            title = new(restartRequired ? "Notification.Updates.Batch.TitleRestart" : "Notification.Updates.Batch.TitleSuccess");
            summary = (succeeded, restartRequired) switch
            {
                (1, false) => new("Notification.Updates.Batch.SummarySuccessOne"),
                (1, true) => new("Notification.Updates.Batch.SummarySuccessOneRestart"),
                (_, false) => new("Notification.Updates.Batch.SummarySuccessMany", succeeded),
                (_, true) => new("Notification.Updates.Batch.SummarySuccessManyRestart", succeeded),
            };
        }
        else if (succeeded > 0)
        {
            outcome = NotificationOutcome.Partial;
            title = new("Notification.Updates.Batch.TitlePartial");
            if (failed > 0 && inconclusive == 0 && !hasInterrupted && cancelled == 0 && notStarted == 0)
            {
                summary = (succeeded, failed) switch
                {
                    (1, 1) => new("Notification.Updates.Batch.SummaryPartial1And1"),
                    (1, _) => new("Notification.Updates.Batch.SummaryPartial1AndMany", failed),
                    (_, 1) => new("Notification.Updates.Batch.SummaryPartialManyAnd1", succeeded),
                    _ => new("Notification.Updates.Batch.SummaryPartialManyAndMany", succeeded, failed),
                };
            }
            else
            {
                summary = new("Notification.Updates.Batch.SummaryPartialIssues", succeeded, Math.Max(1, issues));
            }
        }
        else if (hasUncertain)
        {
            outcome = NotificationOutcome.Inconclusive;
            title = new("Notification.Updates.Batch.TitleInconclusive");
            summary = new("Notification.Updates.Batch.SummaryInconclusive");
        }
        else if ((cancelRequested || cancelled > 0) && failed == 0)
        {
            outcome = NotificationOutcome.Cancelled;
            title = new("Notification.Updates.Batch.TitleCancelled");
            summary = new("Notification.Updates.Batch.SummaryCancelled");
        }
        else
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.Updates.Batch.TitleFailed");
            summary = failed == 1
                ? new("Notification.Updates.Batch.SummaryFailedOne")
                : new("Notification.Updates.Batch.SummaryFailedMany", Math.Max(1, failed));
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Updates,
            NotificationOperationKind.UpdateBatch,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(
                NotificationModule.Updates,
                SubSection: hasInterrupted ? "Recovery" : "Batch",
                FallbackHistoryType: HistoryType.Update),
            RestartRequired: restartRequired,
            AlreadyPlayedSound: alreadyPlayedSound);
    }

    // ------------------------------------------------------------------ 2. Cleanup
    internal static OperationNotificationRequest ForCleanupAnalysis(
        string operationId,
        bool failed,
        bool cancelled,
        bool partial,
        long potentialBytes,
        int measuredCategories)
    {
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        if (cancelled)
        {
            outcome = NotificationOutcome.Cancelled;
            title = new("Notification.Cleanup.Analysis.TitleCancelled");
            summary = new("Notification.Cleanup.Analysis.SummaryCancelled");
        }
        else if (failed)
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.Cleanup.Analysis.TitleFailed");
            summary = new("Notification.Cleanup.Analysis.SummaryFailed");
        }
        else if (partial)
        {
            outcome = NotificationOutcome.Partial;
            title = new("Notification.Cleanup.Analysis.TitlePartial");
            summary = measuredCategories > 0
                ? new("Notification.Cleanup.Analysis.SummaryPartialBytes", new NotificationByteArg(potentialBytes))
                : new("Notification.Cleanup.Analysis.SummaryPartialNoEstimate");
        }
        else
        {
            outcome = NotificationOutcome.Success;
            title = new("Notification.Cleanup.Analysis.TitleSuccess");
            summary = measuredCategories > 0
                ? new("Notification.Cleanup.Analysis.SummaryPotentialBytes", new NotificationByteArg(potentialBytes))
                : new("Notification.Cleanup.Analysis.SummaryNoEstimate");
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Cleanup,
            NotificationOperationKind.CleanupAnalysis,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Cleanup, SubSection: "Analysis", FallbackHistoryType: HistoryType.Cleanup));
    }

    internal static OperationNotificationRequest ForCleanupFiles(
        string operationId,
        CleanupFileResult result,
        bool alreadyPlayedSound)
    {
        var removedItems = result.Removed + result.RemovedFolders;
        var skippedOrFailed = result.Skipped + result.Failed;
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        if (result.Cancelled)
        {
            if (removedItems > 0 || result.Recovered > 0)
            {
                outcome = NotificationOutcome.Partial;
                title = new("Notification.Cleanup.Files.TitlePartial");
                summary = new("Notification.Cleanup.Files.SummaryCancelledPartial",
                    new NotificationByteArg(result.Recovered), result.Remaining);
            }
            else
            {
                outcome = NotificationOutcome.Cancelled;
                title = new("Notification.Cleanup.Files.TitleCancelled");
                summary = new("Notification.Cleanup.Files.SummaryCancelled");
            }
        }
        else if (result.Failed == 0 && result.Skipped == 0)
        {
            outcome = NotificationOutcome.Success;
            title = new("Notification.Cleanup.Files.TitleSuccess");
            summary = new("Notification.Cleanup.Files.SummaryFreed", new NotificationByteArg(result.Recovered));
        }
        else if (removedItems > 0 || result.Recovered > 0)
        {
            outcome = NotificationOutcome.Partial;
            title = new("Notification.Cleanup.Files.TitlePartial");
            summary = skippedOrFailed == 1
                ? new("Notification.Cleanup.Files.SummaryFreedWithOneIssue", new NotificationByteArg(result.Recovered))
                : new("Notification.Cleanup.Files.SummaryFreedWithIssues", new NotificationByteArg(result.Recovered), skippedOrFailed);
        }
        else if (result.Failed > 0)
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.Cleanup.Files.TitleFailed");
            summary = new("Notification.Cleanup.Files.SummaryNoneRemoved", skippedOrFailed);
        }
        else
        {
            outcome = NotificationOutcome.Partial;
            title = new("Notification.Cleanup.Files.TitlePartial");
            summary = result.Skipped == 1
                ? new("Notification.Cleanup.Files.SummarySkippedOnlyOne")
                : new("Notification.Cleanup.Files.SummarySkippedOnlyMany", result.Skipped);
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Cleanup,
            NotificationOperationKind.CleanupFiles,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Cleanup, SubSection: "Cleanup", FallbackHistoryType: HistoryType.Cleanup),
            AlreadyPlayedSound: alreadyPlayedSound);
    }

    internal static OperationNotificationRequest ForCleanupRecycleBin(
        string operationId,
        bool success,
        bool inconclusive,
        long? recoveredBytes,
        bool alreadyPlayedSound,
        bool cancelled = false)
    {
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        if (success)
        {
            outcome = NotificationOutcome.Success;
            title = new("Notification.Cleanup.Recycle.TitleSuccess");
            summary = recoveredBytes is { } bytes
                ? new("Notification.Cleanup.Files.SummaryFreed", new NotificationByteArg(bytes))
                : new("Notification.Cleanup.Recycle.SummarySuccess");
        }
        else if (cancelled)
        {
            outcome = NotificationOutcome.Cancelled;
            title = new("Notification.Cleanup.Recycle.TitleCancelled");
            summary = new("Notification.Cleanup.Recycle.SummaryCancelled");
        }
        else if (inconclusive)
        {
            outcome = NotificationOutcome.Inconclusive;
            title = new("Notification.Cleanup.Recycle.TitleInconclusive");
            summary = new("Notification.Cleanup.Recycle.SummaryInconclusive");
        }
        else
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.Cleanup.Recycle.TitleFailed");
            summary = new("Notification.Cleanup.Recycle.SummaryFailed");
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Cleanup,
            NotificationOperationKind.CleanupRecycleBin,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Cleanup, SubSection: "Cleanup", FallbackHistoryType: HistoryType.Cleanup),
            AlreadyPlayedSound: alreadyPlayedSound);
    }

    // ------------------------------------------------------------------ 3. Uninstaller
    internal static OperationNotificationRequest ForUninstall(
        string operationId,
        UninstallBatchReport? report,
        bool cancelledBeforeFinish,
        bool alreadyPlayedSound)
    {
        if (report is null)
        {
            var outcome = cancelledBeforeFinish ? NotificationOutcome.Cancelled : NotificationOutcome.Failure;
            var title = new NotificationText(cancelledBeforeFinish
                ? "Notification.Uninstaller.TitleCancelled"
                : "Notification.Uninstaller.TitleFailed");
            var summary = new NotificationText(cancelledBeforeFinish
                ? "Notification.Uninstaller.SummaryCancelled"
                : "Notification.Uninstaller.SummaryFailedOne");
            return new OperationNotificationRequest(
                operationId,
                NotificationModule.Uninstaller,
                NotificationOperationKind.Uninstall,
                outcome,
                title,
                summary,
                title,
                summary,
                new NotificationTarget(NotificationModule.Uninstaller, SubSection: "Summary", FallbackHistoryType: HistoryType.Uninstall));
        }

        var succeeded = report.SuccessCount;
        var failed = report.FailureCount + report.NotExecutableCount;
        var cancelled = report.CancelledCount;
        var interrupted = report.Results.Count(r => r.Outcome == UninstallOutcome.Interrupted);
        var rebootRequired = report.Results.Any(r => r.Outcome == UninstallOutcome.SuccessRebootRequired);
        var issues = failed + cancelled + interrupted;

        NotificationOutcome finalOutcome;
        NotificationText finalTitle;
        NotificationText finalSummary;

        if (succeeded > 0 && issues == 0)
        {
            finalOutcome = NotificationOutcome.Success;
            finalTitle = new(rebootRequired ? "Notification.Uninstaller.TitleRestart" : "Notification.Uninstaller.TitleSuccess");
            finalSummary = (succeeded, rebootRequired) switch
            {
                (1, false) => new("Notification.Uninstaller.SummarySuccessOne"),
                (1, true) => new("Notification.Uninstaller.SummarySuccessOneRestart"),
                (_, false) => new("Notification.Uninstaller.SummarySuccessMany", succeeded),
                (_, true) => new("Notification.Uninstaller.SummarySuccessManyRestart", succeeded),
            };
        }
        else if (succeeded > 0)
        {
            finalOutcome = NotificationOutcome.Partial;
            finalTitle = new("Notification.Uninstaller.TitlePartial");
            finalSummary = new("Notification.Uninstaller.SummaryPartial", succeeded, issues);
        }
        else if (interrupted > 0)
        {
            finalOutcome = NotificationOutcome.Inconclusive;
            finalTitle = new("Notification.Uninstaller.TitleInconclusive");
            finalSummary = new("Notification.Uninstaller.SummaryInconclusive");
        }
        else if (cancelled > 0 && failed == 0)
        {
            finalOutcome = NotificationOutcome.Cancelled;
            finalTitle = new("Notification.Uninstaller.TitleCancelled");
            finalSummary = new("Notification.Uninstaller.SummaryCancelled");
        }
        else
        {
            finalOutcome = NotificationOutcome.Failure;
            finalTitle = new("Notification.Uninstaller.TitleFailed");
            finalSummary = failed == 1
                ? new("Notification.Uninstaller.SummaryFailedOne")
                : new("Notification.Uninstaller.SummaryFailedMany", Math.Max(1, failed));
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Uninstaller,
            NotificationOperationKind.Uninstall,
            finalOutcome,
            finalTitle,
            finalSummary,
            finalTitle,
            finalSummary,
            new NotificationTarget(NotificationModule.Uninstaller, SubSection: "Summary", FallbackHistoryType: HistoryType.Uninstall),
            RestartRequired: rebootRequired,
            AlreadyPlayedSound: alreadyPlayedSound);
    }

    internal static OperationNotificationRequest ForResidueAnalysis(
        string operationId,
        int eligibleCount,
        int nonEligibleCount,
        bool cancelled,
        bool failed)
    {
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        if (cancelled)
        {
            outcome = NotificationOutcome.Cancelled;
            title = new("Notification.Uninstaller.ResidueAnalysis.TitleCancelled");
            summary = new("Notification.Uninstaller.ResidueAnalysis.SummaryCancelled");
        }
        else if (failed)
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.Uninstaller.ResidueAnalysis.TitleFailed");
            summary = new("Notification.Uninstaller.ResidueAnalysis.SummaryFailed");
        }
        else
        {
            outcome = NotificationOutcome.Success;
            title = new("Notification.Uninstaller.ResidueAnalysis.TitleSuccess");
            var total = eligibleCount + nonEligibleCount;
            summary = total switch
            {
                0 => new("Notification.Uninstaller.ResidueAnalysis.SummaryNone"),
                _ when eligibleCount == 1 => new("Notification.Uninstaller.ResidueAnalysis.SummaryEligibleOne"),
                _ when eligibleCount > 1 => new("Notification.Uninstaller.ResidueAnalysis.SummaryEligibleMany", eligibleCount),
                _ => new("Notification.Uninstaller.ResidueAnalysis.SummaryReviewOnly", nonEligibleCount),
            };
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Uninstaller,
            NotificationOperationKind.ResidueAnalysis,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Uninstaller, SubSection: "ResidueReview", FallbackHistoryType: HistoryType.ResidueCleanup));
    }

    internal static OperationNotificationRequest ForResidueCleanup(
        string operationId,
        int removed,
        int failed,
        int skipped,
        bool cancelled,
        bool reservationPending,
        bool alreadyPlayedSound)
    {
        var issues = failed + skipped;
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        if (cancelled)
        {
            outcome = removed > 0 ? NotificationOutcome.Partial : NotificationOutcome.Cancelled;
            title = new(removed > 0 ? "Notification.Uninstaller.ResidueCleanup.TitlePartial" : "Notification.Uninstaller.ResidueCleanup.TitleCancelled");
            summary = removed > 0
                ? new("Notification.Uninstaller.ResidueCleanup.SummaryCancelledPartial", removed)
                : new("Notification.Uninstaller.ResidueCleanup.SummaryCancelled");
        }
        else if (reservationPending && removed == 0 && failed == 0)
        {
            outcome = NotificationOutcome.Inconclusive;
            title = new("Notification.Uninstaller.ResidueCleanup.TitleInconclusive");
            summary = new("Notification.Uninstaller.ResidueCleanup.SummaryInconclusive");
        }
        else if (removed > 0 && issues == 0 && !reservationPending)
        {
            outcome = NotificationOutcome.Success;
            title = new("Notification.Uninstaller.ResidueCleanup.TitleSuccess");
            summary = removed == 1
                ? new("Notification.Uninstaller.ResidueCleanup.SummarySuccessOne")
                : new("Notification.Uninstaller.ResidueCleanup.SummarySuccessMany", removed);
        }
        else if (removed > 0)
        {
            outcome = NotificationOutcome.Partial;
            title = new("Notification.Uninstaller.ResidueCleanup.TitlePartial");
            summary = new("Notification.Uninstaller.ResidueCleanup.SummaryPartial", removed, Math.Max(1, issues));
        }
        else
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.Uninstaller.ResidueCleanup.TitleFailed");
            summary = new("Notification.Uninstaller.ResidueCleanup.SummaryFailed");
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Uninstaller,
            NotificationOperationKind.ResidueCleanup,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Uninstaller, SubSection: "ResidueReview", FallbackHistoryType: HistoryType.ResidueCleanup),
            AlreadyPlayedSound: alreadyPlayedSound);
    }

    internal static OperationNotificationRequest ForResidueQuarantineRestore(
        string operationId,
        QuarantineRestoreStatus status,
        bool reservationPending,
        bool alreadyPlayedSound)
    {
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        if (status == QuarantineRestoreStatus.Restored && !reservationPending)
        {
            outcome = NotificationOutcome.Success;
            title = new("Notification.Uninstaller.Quarantine.TitleSuccess");
            summary = new("Notification.Uninstaller.Quarantine.SummarySuccess");
        }
        else if (status == QuarantineRestoreStatus.Restored)
        {
            outcome = NotificationOutcome.Inconclusive;
            title = new("Notification.Uninstaller.Quarantine.TitleInconclusive");
            summary = new("Notification.Uninstaller.Quarantine.SummaryInconclusive");
        }
        else
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.Uninstaller.Quarantine.TitleFailed");
            summary = new("Notification.Uninstaller.Quarantine.SummaryFailed");
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Uninstaller,
            NotificationOperationKind.ResidueQuarantineRestore,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Uninstaller, SubSection: "Quarantine", FallbackHistoryType: HistoryType.ResidueCleanup),
            AlreadyPlayedSound: alreadyPlayedSound);
    }

    internal static OperationNotificationRequest ForResidueBackupDiscard(
        string operationId,
        int discarded,
        int skipped,
        int failed,
        bool alreadyPlayedSound)
    {
        var issues = skipped + failed;
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        if (discarded > 0 && issues == 0)
        {
            outcome = NotificationOutcome.Success;
            title = new("Notification.Uninstaller.BackupDiscard.TitleSuccess");
            summary = discarded == 1
                ? new("Notification.Uninstaller.BackupDiscard.SummarySuccessOne")
                : new("Notification.Uninstaller.BackupDiscard.SummarySuccessMany", discarded);
        }
        else if (discarded > 0)
        {
            outcome = NotificationOutcome.Partial;
            title = new("Notification.Uninstaller.BackupDiscard.TitlePartial");
            summary = new("Notification.Uninstaller.BackupDiscard.SummaryPartial", discarded, issues);
        }
        else
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.Uninstaller.BackupDiscard.TitleFailed");
            summary = new("Notification.Uninstaller.BackupDiscard.SummaryFailed");
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Uninstaller,
            NotificationOperationKind.ResidueBackupDiscard,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Uninstaller, SubSection: "Quarantine", FallbackHistoryType: HistoryType.ResidueCleanup),
            AlreadyPlayedSound: alreadyPlayedSound);
    }

    // ------------------------------------------------------------------ 4. Maintenance
    internal static OperationNotificationRequest ForMaintenanceTool(
        string operationId,
        string toolKey,
        MaintenanceDiagnostic diagnostic,
        bool alreadyPlayedSound)
    {
        var kind = toolKey switch
        {
            "sfc_scannow" or "sfc_verifyonly" => NotificationOperationKind.MaintenanceSfc,
            "dism_checkhealth" or "dism_scanhealth" or "dism_restorehealth" => NotificationOperationKind.MaintenanceDism,
            "chkdsk_scan" => NotificationOperationKind.MaintenanceChkdsk,
            MaintenanceService.WmiVerifyRepositoryKey => NotificationOperationKind.MaintenanceWmi,
            "flush_dns" => NotificationOperationKind.MaintenanceFlushDns,
            MaintenanceSummary.FullRepairKey => NotificationOperationKind.MaintenanceFullRepair,
            _ => NotificationOperationKind.MaintenanceOperation,
        };

        var outcome = ClassifyMaintenanceFinding(diagnostic.Finding);
        var titleKey = outcome switch
        {
            NotificationOutcome.Success when diagnostic.RestartRequired => "Notification.Maintenance.TitleRestart",
            NotificationOutcome.Success => "Notification.Maintenance.TitleSuccess",
            NotificationOutcome.Partial => "Notification.Maintenance.TitlePartial",
            NotificationOutcome.Cancelled => "Notification.Maintenance.TitleCancelled",
            NotificationOutcome.Inconclusive => "Notification.Maintenance.TitleInconclusive",
            _ => "Notification.Maintenance.TitleFailed",
        };
        var summaryKey = toolKey == MaintenanceSummary.FullRepairKey && diagnostic.Finding == MaintenanceFinding.Inconclusive
            ? "Maintenance.Summary.Result.FullInconclusive"
            : $"Maintenance.Summary.Result.{diagnostic.Finding}";

        var title = new NotificationText(titleKey);
        var summary = new NotificationText(summaryKey);

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Maintenance,
            kind,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Maintenance, SubSection: "Summary", FallbackHistoryType: HistoryType.Maintenance),
            RestartRequired: diagnostic.RestartRequired,
            AlreadyPlayedSound: alreadyPlayedSound);
    }

    internal static OperationNotificationRequest ForExplorerRestart(string operationId, ExplorerRestartStatus status)
    {
        var (outcome, titleKey, summaryKey) = status switch
        {
            ExplorerRestartStatus.Restored => (NotificationOutcome.Success, "Notification.Maintenance.TitleSuccess", "Maintenance.Explorer.Status.Restored"),
            ExplorerRestartStatus.Unverified => (NotificationOutcome.Inconclusive, "Notification.Maintenance.TitleInconclusive", "Maintenance.Explorer.Status.Unverified"),
            ExplorerRestartStatus.Cancelled => (NotificationOutcome.Cancelled, "Notification.Maintenance.TitleCancelled", "Maintenance.Explorer.Status.Cancelled"),
            ExplorerRestartStatus.NotAvailable => (NotificationOutcome.Failure, "Notification.Maintenance.TitleFailed", "Maintenance.Explorer.Status.NotAvailable"),
            ExplorerRestartStatus.TerminateFailed => (NotificationOutcome.Failure, "Notification.Maintenance.TitleFailed", "Maintenance.Explorer.Status.TerminateFailed"),
            _ => (NotificationOutcome.Failure, "Notification.Maintenance.TitleFailed", "Maintenance.Explorer.Status.StartFailed"),
        };
        var title = new NotificationText(titleKey);
        var summary = new NotificationText(summaryKey);
        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Maintenance,
            NotificationOperationKind.MaintenanceExplorerRestart,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Maintenance, SubSection: "Summary", FallbackHistoryType: HistoryType.Maintenance));
    }

    internal static NotificationOutcome ClassifyMaintenanceFinding(MaintenanceFinding finding) => finding switch
    {
        MaintenanceFinding.SfcClean or MaintenanceFinding.SfcRepaired or
        MaintenanceFinding.DismClean or MaintenanceFinding.DismRestored or
        MaintenanceFinding.DiskClean or MaintenanceFinding.DiskRepaired or
        MaintenanceFinding.DnsFlushed or MaintenanceFinding.FullCompleted or
        MaintenanceFinding.WmiRepositoryConsistent => NotificationOutcome.Success,

        MaintenanceFinding.SfcViolations or MaintenanceFinding.SfcPartial or
        MaintenanceFinding.DismRepairable or MaintenanceFinding.DismPartial or MaintenanceFinding.DismRepairPending or
        MaintenanceFinding.DiskProblems or MaintenanceFinding.DiskOfflineRepair or
        MaintenanceFinding.FullPartial or MaintenanceFinding.WmiRepositoryInconsistent => NotificationOutcome.Partial,

        MaintenanceFinding.Cancelled => NotificationOutcome.Cancelled,

        MaintenanceFinding.Inconclusive or MaintenanceFinding.Interrupted or MaintenanceFinding.NotRun => NotificationOutcome.Inconclusive,

        _ => NotificationOutcome.Failure,
    };

    // ------------------------------------------------------------------ 5. Benchmark
    internal static OperationNotificationRequest ForBenchmarkRun(
        BenchmarkRun run,
        bool hasMeasuredData,
        bool alreadyPlayedSound,
        bool historySaved = true)
    {
        var outcome = run.Outcome switch
        {
            BenchmarkOutcome.Completed => NotificationOutcome.Success,
            BenchmarkOutcome.Partial => NotificationOutcome.Partial,
            BenchmarkOutcome.TimedOut => hasMeasuredData ? NotificationOutcome.Partial : NotificationOutcome.Inconclusive,
            BenchmarkOutcome.Cancelled => NotificationOutcome.Cancelled,
            _ => NotificationOutcome.Failure,
        };

        var title = new NotificationText(outcome switch
        {
            NotificationOutcome.Success => "Notification.Benchmark.TitleSuccess",
            NotificationOutcome.Partial => "Notification.Benchmark.TitlePartial",
            NotificationOutcome.Cancelled => "Notification.Benchmark.TitleCancelled",
            NotificationOutcome.Inconclusive => "Notification.Benchmark.TitleInconclusive",
            _ => "Notification.Benchmark.TitleFailed",
        });

        var kindKey = run.Kind switch
        {
            BenchmarkKind.Cpu => "Benchmark.Component.Cpu",
            BenchmarkKind.Gpu => "Benchmark.Component.Gpu",
            BenchmarkKind.Memory => "Benchmark.Component.Memory",
            BenchmarkKind.Disk => "Benchmark.Component.Disk",
            _ => "Benchmark.Kind.Full",
        };

        var summary = outcome switch
        {
            NotificationOutcome.Success => new NotificationText("Notification.Benchmark.SummarySuccess", new NotificationKeyArg(kindKey)),
            NotificationOutcome.Partial => new NotificationText("Notification.Benchmark.SummaryPartial", new NotificationKeyArg(kindKey)),
            NotificationOutcome.Cancelled => new NotificationText("Notification.Benchmark.SummaryCancelled", new NotificationKeyArg(kindKey)),
            NotificationOutcome.Inconclusive => new NotificationText("Notification.Benchmark.SummaryInconclusive", new NotificationKeyArg(kindKey)),
            _ => new NotificationText("Notification.Benchmark.SummaryFailed", new NotificationKeyArg(kindKey)),
        };

        var subSection = run.Kind switch
        {
            BenchmarkKind.Cpu => "Cpu",
            BenchmarkKind.Gpu => "Gpu",
            BenchmarkKind.Memory => "Memory",
            BenchmarkKind.Disk => "Disk",
            _ => "Overview",
        };

        return new OperationNotificationRequest(
            $"benchmark:{run.Id}",
            NotificationModule.Benchmark,
            NotificationOperationKind.BenchmarkRun,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Benchmark, SubSection: subSection, ResultId: historySaved ? run.Id : null),
            AlreadyPlayedSound: alreadyPlayedSound);
    }

    internal static OperationNotificationRequest ForStressTest(
        BenchmarkRun run,
        StressResult stress,
        bool alreadyPlayedSound,
        bool historySaved = true)
    {
        var (outcome, titleKey, summaryKey) = stress.Reason switch
        {
            StressStopReason.Completed when stress.Throttle.Count > 0 =>
                (NotificationOutcome.Partial, "Notification.Benchmark.Stress.TitlePartial", "Notification.Benchmark.Stress.SummaryThrottled"),
            StressStopReason.Completed =>
                (NotificationOutcome.Success, "Notification.Benchmark.Stress.TitleSuccess", "Notification.Benchmark.Stress.SummaryStable"),
            StressStopReason.Cancelled =>
                (NotificationOutcome.Cancelled, "Notification.Benchmark.Stress.TitleCancelled", "Notification.Benchmark.Stress.SummaryCancelled"),
            StressStopReason.SensorLost or StressStopReason.NoThermalReading or StressStopReason.MaxTimeExceeded =>
                (NotificationOutcome.Inconclusive, "Notification.Benchmark.Stress.TitleInconclusive", "Notification.Benchmark.Stress.SummaryStoppedSafety"),
            _ =>
                (NotificationOutcome.Failure, "Notification.Benchmark.Stress.TitleFailed", "Notification.Benchmark.Stress.SummaryStoppedSafety"),
        };

        var title = new NotificationText(titleKey);
        var summary = new NotificationText(summaryKey);

        return new OperationNotificationRequest(
            $"benchmark:{run.Id}",
            NotificationModule.Benchmark,
            NotificationOperationKind.StressTest,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Benchmark, SubSection: "Stress", ResultId: historySaved ? run.Id : null),
            AlreadyPlayedSound: alreadyPlayedSound);
    }

    // ------------------------------------------------------------------ 6. Network & Internet
    internal static OperationNotificationRequest ForNetworkScan(
        string operationId,
        ScanOutcome scanOutcome,
        int detectedCount,
        string? runId)
    {
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        switch (scanOutcome)
        {
            case ScanOutcome.Completed:
                outcome = NotificationOutcome.Success;
                title = new("Notification.Network.Scan.TitleSuccess");
                summary = detectedCount switch
                {
                    0 => new("Notification.Network.Scan.SummaryNone"),
                    1 => new("Notification.Network.Scan.SummaryOne"),
                    _ => new("Notification.Network.Scan.SummaryMany", detectedCount),
                };
                break;
            case ScanOutcome.PartialFailure:
                outcome = NotificationOutcome.Partial;
                title = new("Notification.Network.Scan.TitlePartial");
                summary = detectedCount == 1
                    ? new("Notification.Network.Scan.SummaryPartialOne")
                    : new("Notification.Network.Scan.SummaryPartialMany", detectedCount);
                break;
            case ScanOutcome.Cancelled:
                outcome = NotificationOutcome.Cancelled;
                title = new("Notification.Network.Scan.TitleCancelled");
                summary = new("Notification.Network.Scan.SummaryCancelled");
                break;
            case ScanOutcome.NetworkChanged:
                outcome = NotificationOutcome.Inconclusive;
                title = new("Notification.Network.Scan.TitleInconclusive");
                summary = new("Notification.Network.Scan.SummaryNetworkChanged");
                break;
            default:
                outcome = NotificationOutcome.Failure;
                title = new("Notification.Network.Scan.TitleFailed");
                summary = new("Notification.Network.Scan.SummaryFailed");
                break;
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Network,
            NotificationOperationKind.NetworkScan,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Network, SubSection: "Scanner", ResultId: runId));
    }

    internal static OperationNotificationRequest ForDnsBenchmark(
        string operationId,
        DnsBenchmarkState state,
        int evaluatedCandidates)
    {
        var (outcome, titleKey, summary) = state switch
        {
            DnsBenchmarkState.Completed => (NotificationOutcome.Success, "Notification.Network.Dns.TitleSuccess",
                evaluatedCandidates == 1
                    ? new NotificationText("Notification.Network.Dns.SummarySuccessOne")
                    : new NotificationText("Notification.Network.Dns.SummarySuccessMany", evaluatedCandidates)),
            DnsBenchmarkState.Partial => (NotificationOutcome.Partial, "Notification.Network.Dns.TitlePartial",
                new NotificationText("Notification.Network.Dns.SummaryPartial")),
            DnsBenchmarkState.Cancelled => (NotificationOutcome.Cancelled, "Notification.Network.Dns.TitleCancelled",
                new NotificationText("Notification.Network.Dns.SummaryCancelled")),
            DnsBenchmarkState.Interrupted => (NotificationOutcome.Inconclusive, "Notification.Network.Dns.TitleInconclusive",
                new NotificationText("Notification.Network.Dns.SummaryInconclusive")),
            _ => (NotificationOutcome.Failure, "Notification.Network.Dns.TitleFailed",
                new NotificationText("Notification.Network.Dns.SummaryFailed")),
        };
        var title = new NotificationText(titleKey);
        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Network,
            NotificationOperationKind.DnsBenchmark,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Network, SubSection: "Dns"));
    }

    internal static OperationNotificationRequest ForConnectivityDiagnostic(
        string operationId,
        ConnectivityDiagnosticResult result)
    {
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        if (result.State == DiagnosticRunState.Cancelled)
        {
            outcome = NotificationOutcome.Cancelled;
            title = new("Notification.Network.Connectivity.TitleCancelled");
            summary = new("Notification.Network.Connectivity.SummaryCancelled");
        }
        else if (result.State == DiagnosticRunState.Failed)
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.Network.Connectivity.TitleFailed");
            summary = new("Notification.Network.Connectivity.SummaryFailed");
        }
        else
        {
            // Completing a connectivity diagnostic never implies healthy connectivity by itself: inspect checks.
            var failedChecks = result.Checks.Count(c => c.State == DiagnosticCheckState.Failed);
            var warningChecks = result.Checks.Count(c => c.State == DiagnosticCheckState.Warning);
            var passedChecks = result.Checks.Count(c => c.State == DiagnosticCheckState.Passed);
            var timedOut = string.Equals(result.Reason, "TimeLimit", StringComparison.OrdinalIgnoreCase);

            if (failedChecks > 0)
            {
                outcome = NotificationOutcome.Partial;
                title = new("Notification.Network.Connectivity.TitleIssues");
                summary = failedChecks == 1
                    ? new("Notification.Network.Connectivity.SummaryOneFailed")
                    : new("Notification.Network.Connectivity.SummaryManyFailed", failedChecks);
            }
            else if (warningChecks > 0 || timedOut)
            {
                outcome = NotificationOutcome.Partial;
                title = new("Notification.Network.Connectivity.TitleIssues");
                summary = new("Notification.Network.Connectivity.SummaryWarnings");
            }
            else if (passedChecks == 0)
            {
                outcome = NotificationOutcome.Inconclusive;
                title = new("Notification.Network.Connectivity.TitleInconclusive");
                summary = new("Notification.Network.Connectivity.SummaryInconclusive");
            }
            else
            {
                outcome = NotificationOutcome.Success;
                title = new("Notification.Network.Connectivity.TitleSuccess");
                summary = new("Notification.Network.Connectivity.SummaryHealthy");
            }
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Network,
            NotificationOperationKind.ConnectivityDiagnostic,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Network, SubSection: "Diagnostics"));
    }

    internal static OperationNotificationRequest ForTraceroute(string operationId, TracerouteResult result)
    {
        var (outcome, titleKey, summary) = result.Status switch
        {
            TracerouteResultStatus.DestinationReached => (NotificationOutcome.Success, "Notification.Network.Traceroute.TitleSuccess",
                result.Hops.Count == 1
                    ? new NotificationText("Notification.Network.Traceroute.SummaryReachedOne")
                    : new NotificationText("Notification.Network.Traceroute.SummaryReachedMany", result.Hops.Count)),
            TracerouteResultStatus.Unreachable or TracerouteResultStatus.MaxHopsReached or TracerouteResultStatus.TimeLimit =>
                (NotificationOutcome.Partial, "Notification.Network.Traceroute.TitlePartial",
                    new NotificationText("Notification.Network.Traceroute.SummaryNotReached")),
            TracerouteResultStatus.Cancelled => (NotificationOutcome.Cancelled, "Notification.Network.Traceroute.TitleCancelled",
                new NotificationText("Notification.Network.Traceroute.SummaryCancelled")),
            _ => (NotificationOutcome.Failure, "Notification.Network.Traceroute.TitleFailed",
                new NotificationText("Notification.Network.Traceroute.SummaryFailed")),
        };
        var title = new NotificationText(titleKey);
        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Network,
            NotificationOperationKind.Traceroute,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Network, SubSection: "Diagnostics"));
    }

    internal static OperationNotificationRequest ForStabilityMonitor(string operationId, StabilityMonitorResult result)
    {
        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;

        switch (result.Status)
        {
            case StabilityMonitorStatus.Completed:
                if (result.Interruptions > 0 || result.LossPercent > 0)
                {
                    outcome = NotificationOutcome.Partial;
                    title = new("Notification.Network.Monitor.TitleIssues");
                    summary = result.Interruptions == 0
                        ? new("Notification.Network.Monitor.SummaryPacketLoss")
                        : result.Interruptions == 1
                            ? new("Notification.Network.Monitor.SummaryOneInterruption")
                            : new("Notification.Network.Monitor.SummaryManyInterruptions", result.Interruptions);
                }
                else
                {
                    outcome = NotificationOutcome.Success;
                    title = new("Notification.Network.Monitor.TitleSuccess");
                    summary = new("Notification.Network.Monitor.SummaryStable");
                }
                break;
            case StabilityMonitorStatus.Cancelled:
                outcome = NotificationOutcome.Cancelled;
                title = new("Notification.Network.Monitor.TitleCancelled");
                summary = new("Notification.Network.Monitor.SummaryCancelled");
                break;
            case StabilityMonitorStatus.Interrupted:
                outcome = NotificationOutcome.Inconclusive;
                title = new("Notification.Network.Monitor.TitleInconclusive");
                summary = new("Notification.Network.Monitor.SummaryInconclusive");
                break;
            default:
                outcome = NotificationOutcome.Failure;
                title = new("Notification.Network.Monitor.TitleFailed");
                summary = new("Notification.Network.Monitor.SummaryFailed");
                break;
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.Network,
            NotificationOperationKind.StabilityMonitor,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.Network, SubSection: "Diagnostics"));
    }

    // ------------------------------------------------------------------ 7. App Center
    internal static OperationNotificationRequest ForAppCenterCheck(
        string operationId,
        AppCenterCheckStage stage,
        int installed,
        int verified,
        int unverified)
    {
        var (outcome, titleKey, summary) = stage switch
        {
            AppCenterCheckStage.Completed => (NotificationOutcome.Success, "Notification.AppCenter.Check.TitleSuccess",
                new NotificationText("Notification.AppCenter.Check.SummarySuccess", installed, verified)),
            AppCenterCheckStage.Partial => (NotificationOutcome.Partial, "Notification.AppCenter.Check.TitlePartial",
                new NotificationText("Notification.AppCenter.Check.SummaryPartial", installed, unverified)),
            AppCenterCheckStage.Cancelled => (NotificationOutcome.Cancelled, "Notification.AppCenter.Check.TitleCancelled",
                new NotificationText("Notification.AppCenter.Check.SummaryCancelled")),
            _ => (NotificationOutcome.Failure, "Notification.AppCenter.Check.TitleFailed",
                new NotificationText("Notification.AppCenter.Check.SummaryFailed")),
        };
        var title = new NotificationText(titleKey);
        return new OperationNotificationRequest(
            operationId,
            NotificationModule.AppCenter,
            NotificationOperationKind.AppCenterCheck,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.AppCenter, SubSection: "Check", FallbackHistoryType: HistoryType.AppInstall));
    }

    internal static OperationNotificationRequest? ForAppInstall(
        string operationId,
        AppInstallReport report,
        int requestedCount,
        bool alreadyPlayedSound)
    {
        // Confirmation declined before launching anything: no operation ran.
        if (report.Results.Count == 0 && !report.QueueBlocked && !report.RevalidationFailed)
            return null;

        var installed = report.Results.Count(r => r.State == AppInstallState.Installed);
        var alreadyInstalled = report.Results.Count(r => r.State == AppInstallState.AlreadyInstalled);
        var restart = report.Results.Count(r => r.State == AppInstallState.RestartRequired);
        var failed = report.Results.Count(r => r.State == AppInstallState.Failed);
        var cancelled = report.Results.Count(r => r.State == AppInstallState.Cancelled);
        var interrupted = report.Results.Count(r => r.State == AppInstallState.Interrupted);
        var waiting = report.Results.Count(r => r.State == AppInstallState.Waiting);
        var rebootRequired = restart > 0;
        var succeeded = installed + restart;
        var issues = failed + cancelled + interrupted + waiting;

        NotificationOutcome outcome;
        NotificationText title;
        NotificationText summary;
        var suppressNative = false;

        if (report.RevalidationFailed)
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.AppCenter.Install.TitleFailed");
            summary = new("Notification.AppCenter.Install.SummaryValidationFailed");
        }
        else if (succeeded == 0 && alreadyInstalled > 0 && issues == 0 && !report.QueueBlocked)
        {
            // All requested apps were already installed and nothing changed: keep in panel, skip native banner.
            outcome = NotificationOutcome.Success;
            title = new("Notification.AppCenter.Install.TitleSuccess");
            summary = new("Notification.AppCenter.Install.SummaryAlreadyInstalled");
            suppressNative = true;
        }
        else if (succeeded > 0 && issues == 0 && !report.QueueBlocked)
        {
            outcome = NotificationOutcome.Success;
            title = new(rebootRequired ? "Notification.AppCenter.Install.TitleRestart" : "Notification.AppCenter.Install.TitleSuccess");
            summary = (succeeded, rebootRequired) switch
            {
                (1, false) => new("Notification.AppCenter.Install.SummarySuccessOne"),
                (1, true) => new("Notification.AppCenter.Install.SummarySuccessOneRestart"),
                (_, false) => new("Notification.AppCenter.Install.SummarySuccessMany", succeeded),
                (_, true) => new("Notification.AppCenter.Install.SummarySuccessManyRestart", succeeded),
            };
        }
        else if (succeeded > 0)
        {
            outcome = NotificationOutcome.Partial;
            title = new("Notification.AppCenter.Install.TitlePartial");
            summary = new("Notification.AppCenter.Install.SummaryPartial", succeeded, Math.Max(1, issues));
        }
        else if (interrupted > 0 || report.QueueBlocked)
        {
            outcome = NotificationOutcome.Inconclusive;
            title = new("Notification.AppCenter.Install.TitleInconclusive");
            summary = new("Notification.AppCenter.Install.SummaryInconclusive");
        }
        else if (cancelled > 0 && failed == 0)
        {
            outcome = NotificationOutcome.Cancelled;
            title = new("Notification.AppCenter.Install.TitleCancelled");
            summary = new("Notification.AppCenter.Install.SummaryCancelled");
        }
        else
        {
            outcome = NotificationOutcome.Failure;
            title = new("Notification.AppCenter.Install.TitleFailed");
            summary = failed == 1
                ? new("Notification.AppCenter.Install.SummaryFailedOne")
                : new("Notification.AppCenter.Install.SummaryFailedMany", Math.Max(1, failed));
        }

        return new OperationNotificationRequest(
            operationId,
            NotificationModule.AppCenter,
            NotificationOperationKind.AppInstall,
            outcome,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.AppCenter, SubSection: "Install", FallbackHistoryType: HistoryType.AppInstall),
            RestartRequired: rebootRequired,
            AlreadyPlayedSound: alreadyPlayedSound,
            SuppressNative: suppressNative);
    }

    // ------------------------------------------------------------------ Gaming Boost
    internal static OperationNotificationRequest ForGamingBoost(string operationId, bool activating, bool failed, bool filesKept)
    {
        var title = new NotificationText(failed ? "Notification.GamingBoost.TitleFailed"
            : activating ? "Notification.GamingBoost.TitleActivated" : "Notification.GamingBoost.TitleRestored");
        var summary = new NotificationText(failed ? "Notification.GamingBoost.SummaryFailed"
            : activating ? "Notification.GamingBoost.SummaryActivated"
            : filesKept ? "Notification.GamingBoost.SummaryRestoredKept" : "Notification.GamingBoost.SummaryRestored");
        return new OperationNotificationRequest(
            operationId,
            NotificationModule.GamingBoost,
            NotificationOperationKind.GamingBoostChange,
            failed ? NotificationOutcome.Failure : filesKept ? NotificationOutcome.Partial : NotificationOutcome.Success,
            title,
            summary,
            title,
            summary,
            new NotificationTarget(NotificationModule.GamingBoost, FallbackHistoryType: HistoryType.GamingBoost));
    }

    /// <summary>The end of a game session, or a session of an earlier run that still has to be recovered.</summary>
    internal static OperationNotificationRequest ForGamingSession(string operationId, GamingBoost.SessionState state)
    {
        var (name, outcome) = state switch
        {
            GamingBoost.SessionState.Finished => ("Finished", NotificationOutcome.Success),
            GamingBoost.SessionState.Failed => ("Failed", NotificationOutcome.Failure),
            GamingBoost.SessionState.RecoveryNeeded => ("Recovery", NotificationOutcome.Failure),
            _ => ("Warnings", NotificationOutcome.Partial),
        };
        var title = new NotificationText($"Notification.GamingSession.Title{name}");
        var summary = new NotificationText($"Notification.GamingSession.Summary{name}");
        return new OperationNotificationRequest(operationId, NotificationModule.GamingBoost, NotificationOperationKind.GamingBoostChange, outcome,
            title, summary, title, summary, new NotificationTarget(NotificationModule.GamingBoost, FallbackHistoryType: HistoryType.GamingBoost));
    }
}
