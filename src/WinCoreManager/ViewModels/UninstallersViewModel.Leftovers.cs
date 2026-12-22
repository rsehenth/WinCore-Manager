using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Notifications;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.ViewModels;

public sealed record UninstallLogEntry(string Text, bool IsTechnical);

public sealed class PostUninstallResultRow : ObservableObject
{
    private PostUninstallReview _review;
    internal PostUninstallResultRow(PostUninstallReview review)
    {
        _review = review;
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
    }
    internal PostUninstallReview Review => _review;
    public string Status => _review.Status;
    public bool CanReview => _review.Items.Count > 0;
    public bool HasNonEligible => _review.NonEligibleItems.Count > 0 || _review.Investigation is not null || _review.RegistryInvestigation is not null;

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(Status));

    internal void Update(PostUninstallReview review)
    {
        _review = review;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(HasNonEligible));
    }
}

public partial class UninstallersViewModel
{
    public ObservableCollection<PostUninstallResultRow> PostUninstallResults { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(ShowOperationProgress))]
    [NotifyPropertyChangedFor(nameof(CancelButtonText))]
    [NotifyPropertyChangedFor(nameof(CanOpenManualResidue))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(UninstallSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelUninstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReviewPostUninstallResiduesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReviewAllPostUninstallResiduesCommand))]
    [NotifyCanExecuteChangedFor(nameof(InspectNonEligibleResiduesCommand))]
    private bool _isAnalyzingPostUninstall;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFinalSummary))]
    [NotifyCanExecuteChangedFor(nameof(ReviewAllPostUninstallResiduesCommand))]
    [NotifyCanExecuteChangedFor(nameof(InspectNonEligibleResiduesCommand))]
    private PostUninstallSummary? _finalSummary;

    public bool HasFinalSummary => FinalSummary is not null;

    internal Action<PostUninstallReview>? ShowPostUninstallReview { get; set; }
    internal Func<IReadOnlyList<PostUninstallReview>, PostUninstallCleanupOutcome>? ShowPostUninstallBatchReview { get; set; }

    private async Task<IReadOnlyList<PostUninstallTarget>> CaptureResidueTargetsAsync(
        IReadOnlyList<InstalledProgram> programs, CancellationToken token)
    {
        var inventory = Rows.Select(row => row.Program).ToArray();
        var targets = _residues is IPostUninstallResidues scanner
            ? await scanner.CaptureAsync(programs, token)
            : programs.Select(program => new PostUninstallTarget(program)).ToArray();
        return targets.Select(target => target with { InventoryBeforeUninstall = inventory }).ToArray();
    }

    private static IReadOnlyDictionary<InstalledProgram, Guid> SavedResidueSnapshots(IReadOnlyList<PostUninstallTarget> targets) =>
        targets.Where(target => target.SavedSnapshotId.HasValue)
            .ToDictionary(target => target.Program, target => target.SavedSnapshotId!.Value);

    internal Task<ResidueIdentitySnapshot?> LoadResidueSnapshotAsync(Guid id) =>
        _residues is IPostUninstallResidues scanner ? scanner.LoadSnapshotAsync(id) : Task.FromResult<ResidueIdentitySnapshot?>(null);

    private async Task HandlePostUninstallFlowAsync(
        UninstallBatchReport report,
        IReadOnlyList<PostUninstallTarget> targets,
        bool hasInterrupted)
    {
        var confirmedScannable = new List<(UninstallExecutionResult Result, PostUninstallTarget Target)>();
        var rebootRequired = false;
        var hasExcluded = false;

        foreach (var result in report.Results)
        {
            var isReboot = result.Outcome == UninstallOutcome.SuccessRebootRequired ||
                result.ExitCode is { } code && WingetExitCodes.RequiresReboot(code);
            if (isReboot) rebootRequired = true;

            var target = targets.FirstOrDefault(entry => ReferenceEquals(entry.Program, result.Program))
                ?? new PostUninstallTarget(result.Program);

            if (result.Outcome == UninstallOutcome.Interrupted || hasInterrupted && result.Outcome == UninstallOutcome.Success)
            {
                hasExcluded = true;
                var review = new PostUninstallReview(target, [], "Uninstaller.Residue.Observation");
                PostUninstallResults.Add(new PostUninstallResultRow(review));
                AppendLog(review.Status);
                continue;
            }

            if (isReboot)
            {
                hasExcluded = true;
                var review = new PostUninstallReview(target, [], "Uninstaller.Residue.Reboot");
                PostUninstallResults.Add(new PostUninstallResultRow(review));
                AppendLog(review.Status);
                continue;
            }

            if (result.Outcome != UninstallOutcome.Success)
            {
                hasExcluded = true;
                continue;
            }

            // A listed entry is handled as an unconfirmed removal.
            if (!ScanFailed && Rows.Any(row => SameInventoryEntry(row.Program, result.Program)))
            {
                hasExcluded = true;
                var review = new PostUninstallReview(target, [], "Uninstaller.Residue.InstallationUnverified");
                PostUninstallResults.Add(new PostUninstallResultRow(review));
                AppendLog(review.Status);
                continue;
            }

            confirmedScannable.Add((result, target));
        }

        // No eligible confirmed uninstalls -> never offer or run residue analysis.
        if (confirmedScannable.Count == 0)
        {
            FinalSummary = BuildSummary(report, analysisRan: false, declined: false, analysisCanceled: false,
                reviews: PostUninstallResults.Select(r => r.Review).ToArray(), cleanupOutcome: null, rebootRequired);
            return;
        }

        // Phase 3 & 4: Confirmed uninstall(s) -> ask user explicitly before running any residue analysis.
        var offer = new PostUninstallOfferRequest
        {
            ConfirmedPrograms = confirmedScannable.Select(entry => entry.Result.Program).ToArray(),
            AllResults = report.Results,
            HasExcludedItems = hasExcluded,
        };

        var accepted = OfferResidueScanHandler is not null && await OfferResidueScanHandler(offer).ConfigureAwait(true);
        if (!accepted)
        {
            FinalSummary = BuildSummary(report, analysisRan: false, declined: true, analysisCanceled: false,
                reviews: PostUninstallResults.Select(r => r.Review).ToArray(), cleanupOutcome: null, rebootRequired);
            return;
        }

        // Phase 5: User explicitly authorized read-only residue analysis.
        var residueAnalysisId = $"uninstall:residue-analysis:{Guid.NewGuid():N}";
        var (reviews, analysisCanceled) = await AnalyzeSelectedTargetsAsync(
            confirmedScannable.Select(entry => entry.Target).ToArray()).ConfigureAwait(true);

        Notifications?.Publish(ModuleNotificationFactory.ForResidueAnalysis(
            residueAnalysisId,
            reviews.Sum(r => r.Items.Count),
            reviews.Sum(r => r.NonEligibleItems.Count),
            cancelled: analysisCanceled,
            failed: false));

        foreach (var review in reviews)
        {
            PostUninstallResults.Add(new PostUninstallResultRow(review));
            AppendLog(review.Status);
        }

        // Phase 6 & 7: Open review window immediately when eligible leftovers are found.
        PostUninstallCleanupOutcome? cleanupOutcome = null;
        var withEligible = reviews.Where(r => r.Items.Count > 0).ToArray();
        if (!analysisCanceled && withEligible.Length > 0 && ShowPostUninstallBatchReview is { } showBatch)
        {
            cleanupOutcome = showBatch(reviews.Where(r => r.Items.Count > 0 || r.NonEligibleItems.Count > 0 || r.RegistryInvestigation is not null).ToArray());
            if (cleanupOutcome is { RemovalAttempted: true })
            {
                await RefreshPostUninstallRowsAfterReviewAsync().ConfigureAwait(true);
            }
        }

        // Phase 8: Final summary separating uninstall result and residue analysis/removal result.
        FinalSummary = BuildSummary(report, analysisRan: true, declined: false, analysisCanceled: analysisCanceled,
            reviews: PostUninstallResults.Select(r => r.Review).ToArray(), cleanupOutcome: cleanupOutcome, rebootRequired);
    }

    private PostUninstallCleanupOutcome? OpenReviewIfAvailable(IReadOnlyList<PostUninstallReview> reviews)
    {
        if (reviews.Count == 0) return null;
        if (ShowPostUninstallBatchReview is { } showBatch)
            return showBatch(reviews);
        if (reviews.Count == 1 && ShowPostUninstallReview is { } showSingle)
        {
            showSingle(reviews[0]);
            return new PostUninstallCleanupOutcome
            {
                FoundEligibleCount = reviews[0].Items.Count,
                NonEligibleCount = reviews[0].NonEligibleItems.Count,
                PreservedCount = reviews[0].Items.Count + reviews[0].NonEligibleItems.Count,
                RemovalAttempted = false,
            };
        }
        return null;
    }

    private async Task<(IReadOnlyList<PostUninstallReview> Reviews, bool Canceled)> AnalyzeSelectedTargetsAsync(
        IReadOnlyList<PostUninstallTarget> targets)
    {
        // Uma investigação anterior não pode continuar publicando sobre a nova sessão.
        _residueScanCts?.Cancel();
        using var cancellation = new CancellationTokenSource();
        _residueScanCts = cancellation;
        var version = ++_residueScanVersion;
        var token = cancellation.Token;

        IsAnalyzingPostUninstall = true;
        OperationPhaseTitle = LocalizationService.Source("Uninstaller.Progress.AnalyzingTitle");
        OperationItemText = targets.Count > 0 ? FormatBatchItem(1, targets.Count, targets[0].Program.Name) : string.Empty;
        OperationLocationText = string.Empty;
        OperationDetailText = string.Empty;
        _lastResiduePhase = null;
        _lastResidueProgressAt = 0;
        OperationProgressValue = 0;
        IsOperationProgressIndeterminate = true;
        OperationProgressCountText = targets.Count > 1
            ? LocalizationService.Source("Uninstaller.Progress.AnalyzingTargetCount", 0, targets.Count)
            : string.Empty;
        StartOperationTimer();

        var results = new List<PostUninstallReview>(targets.Count);
        var canceled = false;
        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (token.IsCancellationRequested)
                {
                    canceled = true;
                    results.Add(new PostUninstallReview(target, [], "Uninstaller.Residue.Canceled"));
                    continue;
                }

                OperationItemText = FormatBatchItem(i + 1, targets.Count, target.Program.Name);
                CurrentOperation = LocalizationService.Source("Uninstaller.Residue.Analyzing", target.Program.Name);

                var review = await InspectPostUninstallAsync(target, token).ConfigureAwait(true);
                if (version != _residueScanVersion)
                {
                    canceled = true;
                    break;
                }

                if (review.Limitation == "Uninstaller.Residue.Canceled")
                    canceled = true;
                results.Add(review);

                if (targets.Count > 1)
                {
                    IsOperationProgressIndeterminate = false;
                    OperationProgressValue = (i + 1) * 100.0 / targets.Count;
                    OperationProgressCountText = LocalizationService.Source("Uninstaller.Progress.AnalyzingTargetCount", i + 1, targets.Count);
                }
            }
        }
        finally
        {
            if (ReferenceEquals(_residueScanCts, cancellation))
            {
                StopOperationTimer();
                _residueScanCts = null;
                IsAnalyzingPostUninstall = false;
                IsOperationProgressIndeterminate = true;
                OperationProgressValue = 0;
                OperationPhaseTitle = string.Empty;
                OperationItemText = string.Empty;
                OperationLocationText = string.Empty;
                OperationDetailText = string.Empty;
                OperationProgressCountText = string.Empty;
                CurrentOperation = string.Empty;
            }
        }

        return (results, canceled);
    }

    private async Task<PostUninstallReview> InspectPostUninstallAsync(PostUninstallTarget target, CancellationToken token)
    {
        var alreadyAnalyzing = IsAnalyzingPostUninstall;
        var session = _residueScanCts;
        var acceptingProgress = true;
        if (!alreadyAnalyzing)
        {
            IsAnalyzingPostUninstall = true;
            OperationPhaseTitle = LocalizationService.Source("Uninstaller.Progress.AnalyzingTitle");
            OperationItemText = target.Program.Name;
            StartOperationTimer();
        }
        CurrentOperation = LocalizationService.Source("Uninstaller.Residue.Analyzing", target.Program.Name);
        try
        {
            return _residues is IPostUninstallResidues scanner
                ? await scanner.ScanAsync(target, _inventory, progress => Post(() =>
                {
                    if (acceptingProgress && ReferenceEquals(session, _residueScanCts) && !token.IsCancellationRequested)
                        UpdateResidueProgress(progress);
                }), token)
                : new(target, [], "Uninstaller.Residue.Metadata");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(target, [], "Uninstaller.Residue.Canceled");
        }
        finally
        {
            acceptingProgress = false;
            if (!alreadyAnalyzing && ReferenceEquals(session, _residueScanCts))
            {
                StopOperationTimer();
                IsAnalyzingPostUninstall = false;
                OperationPhaseTitle = string.Empty;
                OperationItemText = string.Empty;
                OperationLocationText = string.Empty;
                OperationDetailText = string.Empty;
            }
        }
    }

    private void UpdateResidueProgress(ResidueScanProgress progress)
    {
        // A troca de fase é imediata; contagens da mesma fase são limitadas a quatro atualizações por segundo.
        var now = Environment.TickCount64;
        var phaseChanged = _lastResiduePhase != progress.Phase;
        if (!phaseChanged && now - _lastResidueProgressAt < 250) return;
        _lastResiduePhase = progress.Phase;
        _lastResidueProgressAt = now;
        OperationPhaseTitle = progress.Phase switch
        {
            ResidueScanPhase.Inventory => LocalizationService.Source("Uninstaller.Progress.AnalyzingPhaseInventory"),
            ResidueScanPhase.Files => LocalizationService.Source("Uninstaller.Progress.AnalyzingPhaseFiles"),
            _ => LocalizationService.Source("Uninstaller.Progress.AnalyzingPhaseRegistry"),
        };
        OperationLocationText = progress.Location ?? string.Empty;
        OperationDetailText = progress.Processed > 0 || progress.Found > 0
            ? LocalizationService.Source("Uninstaller.Progress.AnalyzingDetail", progress.Processed, progress.Found)
            : string.Empty;
    }

    private async Task RefreshPostUninstallRowsAfterReviewAsync()
    {
        _residueScanCts?.Cancel();
        using var cancellation = new CancellationTokenSource();
        _residueScanCts = cancellation;
        var version = ++_residueScanVersion;
        _lastResiduePhase = null;
        _lastResidueProgressAt = 0;
        try
        {
            foreach (var row in PostUninstallResults.Where(r => r.CanReview).ToArray())
            {
                var remaining = await InspectPostUninstallAsync(row.Review.Target, cancellation.Token).ConfigureAwait(true);
                if (cancellation.IsCancellationRequested || version != _residueScanVersion) break;
                remaining = row.Review.Intersect(remaining);
                if (remaining.Items.Count == 0 && remaining.NonEligibleItems.Count == 0)
                    remaining = remaining with { Limitation = remaining.Limitation ?? "Uninstaller.Residue.Changed" };
                row.Update(remaining);
            }
        }
        finally
        {
            if (ReferenceEquals(_residueScanCts, cancellation))
            {
                _residueScanCts = null;
                CurrentOperation = string.Empty;
            }
        }
    }

    private PostUninstallSummary BuildSummary(
        UninstallBatchReport report,
        bool analysisRan,
        bool declined,
        bool analysisCanceled,
        IReadOnlyList<PostUninstallReview> reviews,
        PostUninstallCleanupOutcome? cleanupOutcome,
        bool rebootRequired)
    {
        var appsText = string.Join(", ", report.Results.Select(r => r.Program.Name));
        var hasInterrupted = report.Results.Any(r => r.Outcome == UninstallOutcome.Interrupted);
        var hasSuccess = report.SuccessCount > 0;
        var hasIssues = report.FailureCount > 0 || report.CancelledCount > 0 || report.NotExecutableCount > 0 || hasInterrupted;

        string titleKey;
        PostUninstallSummarySeverity severity;
        if (hasInterrupted && !hasSuccess)
        {
            titleKey = "Uninstaller.Summary.TitleInterrupted";
            severity = PostUninstallSummarySeverity.Warning;
        }
        else if (report.SuccessCount == 0 && report.CancelledCount > 0 && report.FailureCount == 0)
        {
            titleKey = "Uninstaller.Summary.TitleCanceled";
            severity = PostUninstallSummarySeverity.Neutral;
        }
        else if (report.SuccessCount == 0)
        {
            titleKey = "Uninstaller.Summary.TitleFailed";
            severity = PostUninstallSummarySeverity.Error;
        }
        else if (hasIssues)
        {
            titleKey = "Uninstaller.Summary.TitlePartial";
            severity = PostUninstallSummarySeverity.Warning;
        }
        else if (rebootRequired)
        {
            titleKey = "Uninstaller.Summary.TitleReboot";
            severity = PostUninstallSummarySeverity.Warning;
        }
        else
        {
            titleKey = "Uninstaller.Summary.TitleSuccess";
            severity = PostUninstallSummarySeverity.Success;
        }

        string uninstallStatus;
        if (report.Results.Count == 1)
        {
            uninstallStatus = report.Results[0].Outcome switch
            {
                UninstallOutcome.Success => LocalizationService.Source("Uninstaller.Summary.UninstallSuccess"),
                UninstallOutcome.SuccessRebootRequired => LocalizationService.Source("Uninstaller.Summary.UninstallReboot"),
                UninstallOutcome.Cancelled => LocalizationService.Source("Uninstaller.Summary.UninstallCanceled"),
                UninstallOutcome.Interrupted => LocalizationService.Source("Uninstaller.Summary.UninstallInterrupted"),
                _ => $"{LocalizationService.Source("Uninstaller.Summary.UninstallFailure")} — {report.Results[0].Message}",
            };
        }
        else
        {
            var pendingCount = report.Results.Count(r => r.Outcome == UninstallOutcome.Interrupted);
            uninstallStatus = pendingCount > 0
                ? LocalizationService.Source("Uninstaller.Summary.UninstallBatchCountsPending",
                    report.SuccessCount, pendingCount, report.FailureCount + report.NotExecutableCount, report.CancelledCount)
                : LocalizationService.Source("Uninstaller.Summary.UninstallBatchCounts",
                    report.SuccessCount, report.FailureCount + report.NotExecutableCount, report.CancelledCount);
        }

        var totalEligibleFound = cleanupOutcome?.FoundEligibleCount ?? reviews.Sum(r => r.Items.Count);
        var totalNonEligible = cleanupOutcome?.NonEligibleCount ?? reviews.Sum(r => r.NonEligibleItems.Count);
        var limitations = reviews
            .Where(r => r.Limitation is not null && r.Limitation is not ("Uninstaller.Residue.Changed" or "Uninstaller.Residue.Canceled"))
            .Select(r => LocalizationService.Source(r.Limitation!))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        string analysisStatus;
        string? foundText = null;
        string? removedText = null;
        string? preservedText = null;
        string? issuesText = null;

        if (!analysisRan)
        {
            analysisStatus = declined
                ? LocalizationService.Source("Uninstaller.Summary.AnalysisNotRunDeclined")
                : LocalizationService.Source("Uninstaller.Summary.AnalysisNotRunNotApplicable");
        }
        else if (analysisCanceled)
        {
            analysisStatus = LocalizationService.Source("Uninstaller.Summary.AnalysisCanceled");
        }
        else if (totalEligibleFound == 0 && limitations.Length > 0)
        {
            analysisStatus = LocalizationService.Source("Uninstaller.Summary.AnalysisCompletedIncomplete", string.Join(" ", limitations));
            if (totalNonEligible > 0)
                foundText = LocalizationService.Source("Uninstaller.Summary.FoundCountsWithNonEligible", 0, totalNonEligible);
        }
        else if (totalEligibleFound == 0 && totalNonEligible > 0)
        {
            analysisStatus = LocalizationService.Source("Uninstaller.Summary.AnalysisCompletedProtectedOnly", totalNonEligible);
            foundText = LocalizationService.Source("Uninstaller.Summary.FoundCountsWithNonEligible", 0, totalNonEligible);
            preservedText = totalNonEligible.ToString();
        }
        else if (totalEligibleFound == 0)
        {
            analysisStatus = LocalizationService.Source("Uninstaller.Summary.AnalysisCompletedNone");
            foundText = LocalizationService.Source("Uninstaller.Summary.FoundCounts", 0);
        }
        else
        {
            analysisStatus = limitations.Length > 0
                ? LocalizationService.Source("Uninstaller.Summary.AnalysisCompletedIncomplete", string.Join(" ", limitations))
                : LocalizationService.Source("Uninstaller.Summary.AnalysisCompletedFound");
            foundText = totalNonEligible > 0
                ? LocalizationService.Source("Uninstaller.Summary.FoundCountsWithNonEligible", totalEligibleFound, totalNonEligible)
                : LocalizationService.Source("Uninstaller.Summary.FoundCounts", totalEligibleFound);
            if (cleanupOutcome is not null)
            {
                removedText = cleanupOutcome.RemovedCount.ToString();
                preservedText = cleanupOutcome.PreservedCount.ToString();
                if (cleanupOutcome.FailedCount > 0 || cleanupOutcome.BlockedCount > 0 || cleanupOutcome.WasCanceled)
                {
                    issuesText = LocalizationService.Source("Message.Complete0Removed1Failed2BlockedOr",
                        cleanupOutcome.RemovedCount, cleanupOutcome.FailedCount, cleanupOutcome.BlockedCount);
                }
            }
            else
            {
                removedText = "0";
                preservedText = (totalEligibleFound + totalNonEligible).ToString();
            }
        }

        if (issuesText is null && hasIssues && report.Results.Count > 1)
        {
            var failedNames = report.Results
                .Where(r => r.Outcome is not (UninstallOutcome.Success or UninstallOutcome.SuccessRebootRequired))
                .Select(r => $"{r.Program.Name} ({LocalizationService.Source(r.OutcomeLabelKey)})");
            issuesText = string.Join(" · ", failedNames);
        }

        var canReviewRemaining = PostUninstallResults.Any(r => r.CanReview);
        var canInspectNonEligible = !canReviewRemaining && PostUninstallResults.Any(r => r.HasNonEligible);

        return new PostUninstallSummary
        {
            Severity = severity,
            IsPartial = titleKey == "Uninstaller.Summary.TitlePartial",
            TitleKey = titleKey,
            AppsText = appsText,
            UninstallStatusText = uninstallStatus,
            AnalysisStatusText = analysisStatus,
            FoundText = foundText,
            RemovedText = removedText,
            PreservedText = preservedText,
            IssuesText = issuesText,
            RebootText = rebootRequired ? LocalizationService.Source("Uninstaller.Summary.RebootNeeded") : null,
            CanReviewRemaining = canReviewRemaining,
            CanInspectNonEligible = canInspectNonEligible,
        };
    }

    private void BuildCancelledBeforeStartSummary(IReadOnlyList<InstalledProgram> programs)
    {
        FinalSummary = new PostUninstallSummary
        {
            Severity = PostUninstallSummarySeverity.Neutral,
            TitleKey = "Uninstaller.Summary.TitleCanceled",
            AppsText = string.Join(", ", programs.Select(p => p.Name)),
            UninstallStatusText = LocalizationService.Source("Uninstaller.Summary.UninstallCanceled"),
            AnalysisStatusText = LocalizationService.Source("Uninstaller.Summary.AnalysisNotRunNotApplicable"),
        };
    }

    [RelayCommand]
    private void DismissSummary()
    {
        FinalSummary = null;
        PostUninstallResults.Clear();
    }

    [RelayCommand]
    private void OpenHistory() => OpenHistoryRequested?.Invoke();

    private bool CanReviewAllPostUninstallResidues() => !IsBusy && PostUninstallResults.Any(r => r.CanReview);

    [RelayCommand(CanExecute = nameof(CanReviewAllPostUninstallResidues))]
    private async Task ReviewAllPostUninstallResiduesAsync()
    {
        if (IsBusy) return;
        var reviewable = PostUninstallResults.Where(r => r.CanReview).ToArray();
        if (reviewable.Length == 0) return;

        if (reviewable.Length == 1 && ShowPostUninstallBatchReview is null)
        {
            await ReviewPostUninstallResiduesAsync(reviewable[0]).ConfigureAwait(true);
            return;
        }

        var refreshed = new List<PostUninstallReview>();
        using var cancellation = new CancellationTokenSource();
        _residueScanCts = cancellation;
        try
        {
            foreach (var row in reviewable)
            {
                var current = row.Review.Intersect(await InspectPostUninstallAsync(row.Review.Target, cancellation.Token).ConfigureAwait(true));
                if (cancellation.IsCancellationRequested) return;
                if (current.Items.Count == 0)
                {
                    current = current with { Limitation = current.Limitation ?? "Uninstaller.Residue.Changed" };
                    row.Update(current);
                    AppendLog(current.Status);
                    continue;
                }
                row.Update(current);
                refreshed.Add(current);
            }
        }
        finally
        {
            if (ReferenceEquals(_residueScanCts, cancellation))
            {
                _residueScanCts = null;
                CurrentOperation = string.Empty;
            }
        }

        if (refreshed.Count == 0)
        {
            if (FinalSummary is not null)
                FinalSummary = new PostUninstallSummary
                {
                    Severity = FinalSummary.Severity,
                    TitleKey = FinalSummary.TitleKey,
                    AppsText = FinalSummary.AppsText,
                    UninstallStatusText = FinalSummary.UninstallStatusText,
                    AnalysisStatusText = LocalizationService.Source("Uninstaller.Residue.Changed"),
                    FoundText = FinalSummary.FoundText,
                    RemovedText = FinalSummary.RemovedText,
                    PreservedText = FinalSummary.PreservedText,
                    IssuesText = FinalSummary.IssuesText,
                    RebootText = FinalSummary.RebootText,
                    CanReviewRemaining = false,
                    CanInspectNonEligible = PostUninstallResults.Any(r => r.HasNonEligible),
                };
            return;
        }

        var outcome = OpenReviewIfAvailable(refreshed);
        if (outcome is { RemovalAttempted: true })
        {
            await RefreshPostUninstallRowsAfterReviewAsync().ConfigureAwait(true);
            if (FinalSummary is not null)
            {
                var remainingEligible = PostUninstallResults.Sum(r => r.Review.Items.Count);
                var remainingNonEligible = PostUninstallResults.Sum(r => r.Review.NonEligibleItems.Count);
                FinalSummary = new PostUninstallSummary
                {
                    Severity = FinalSummary.Severity,
                    TitleKey = FinalSummary.TitleKey,
                    AppsText = FinalSummary.AppsText,
                    UninstallStatusText = FinalSummary.UninstallStatusText,
                    AnalysisStatusText = FinalSummary.AnalysisStatusText,
                    FoundText = FinalSummary.FoundText,
                    RemovedText = outcome.RemovedCount.ToString(),
                    PreservedText = (remainingEligible + remainingNonEligible).ToString(),
                    IssuesText = outcome.FailedCount > 0 || outcome.BlockedCount > 0
                        ? LocalizationService.Source("Message.Complete0Removed1Failed2BlockedOr", outcome.RemovedCount, outcome.FailedCount, outcome.BlockedCount)
                        : FinalSummary.IssuesText,
                    RebootText = FinalSummary.RebootText,
                    CanReviewRemaining = PostUninstallResults.Any(r => r.CanReview),
                    CanInspectNonEligible = !PostUninstallResults.Any(r => r.CanReview) && PostUninstallResults.Any(r => r.HasNonEligible),
                };
            }
        }
    }

    private bool CanInspectNonEligibleResidues() => !IsBusy && PostUninstallResults.Any(r => r.HasNonEligible);

    [RelayCommand(CanExecute = nameof(CanInspectNonEligibleResidues))]
    private void InspectNonEligibleResidues()
    {
        var reviews = PostUninstallResults.Where(r => r.HasNonEligible).Select(r => r.Review).ToArray();
        if (reviews.Length > 0) OpenReviewIfAvailable(reviews);
    }

    private bool CanReviewPostUninstallResidues(PostUninstallResultRow? row) => row?.CanReview == true && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanReviewPostUninstallResidues))]
    private async Task ReviewPostUninstallResiduesAsync(PostUninstallResultRow? row)
    {
        if (!CanReviewPostUninstallResidues(row) || row is null) return;
        if (ShowPostUninstallReview is null && ShowPostUninstallBatchReview is null) return;
        using var cancellation = new CancellationTokenSource();
        _residueScanCts = cancellation;
        PostUninstallReview current;
        try { current = row.Review.Intersect(await InspectPostUninstallAsync(row.Review.Target, cancellation.Token)); }
        finally
        {
            if (ReferenceEquals(_residueScanCts, cancellation))
            {
                _residueScanCts = null;
                CurrentOperation = string.Empty;
            }
        }

        if (cancellation.IsCancellationRequested)
        {
            AppendLog(current.Status);
            return;
        }
        if (current.Items.Count == 0)
        {
            current = current with { Limitation = current.Limitation ?? "Uninstaller.Residue.Changed" };
            row.Update(current);
            AppendLog(current.Status);
            return;
        }

        row.Update(current);
        OpenReviewIfAvailable([current]);

        using var afterCancellation = new CancellationTokenSource();
        _residueScanCts = afterCancellation;
        try
        {
            var remaining = await InspectPostUninstallAsync(current.Target, afterCancellation.Token);
            if (afterCancellation.IsCancellationRequested) return;
            remaining = current.Intersect(remaining);
            if (remaining.Items.Count == 0)
                remaining = remaining with { Limitation = remaining.Limitation ?? "Uninstaller.Residue.Changed" };
            row.Update(remaining);
        }
        finally
        {
            if (ReferenceEquals(_residueScanCts, afterCancellation))
            {
                _residueScanCts = null;
                CurrentOperation = string.Empty;
            }
        }
    }

    internal async Task<PostUninstallReview?> ReviewHistoricalMachineAsync(ResidueIdentitySnapshot hint) =>
        _residues is IPostUninstallResidues scanner
            ? await scanner.ReviewHistoricalMachineAsync(hint, _inventory, CancellationToken.None)
            : null;

    internal async Task<PostUninstallReview?> ReviewHistoricalMachineAsync(InstalledProgram clue) =>
        _residues is IPostUninstallResidues scanner
            ? await scanner.ReviewHistoricalMachineAsync(clue, _inventory, CancellationToken.None)
            : null;

    internal async Task<PostUninstallReview?> ReviewHistoricalUserAsync(ResidueIdentitySnapshot hint) =>
        _residues is IPostUninstallResidues scanner
            ? await scanner.ReviewHistoricalUserAsync(hint, _inventory, CancellationToken.None)
            : null;

    internal async Task<PostUninstallReview?> ReviewHistoricalUserAsync(InstalledProgram clue) =>
        _residues is IPostUninstallResidues scanner
            ? await scanner.ReviewHistoricalUserAsync(clue, _inventory, CancellationToken.None)
            : null;

    internal Task<PostUninstallReview> RevalidatePostUninstallAsync(PostUninstallTarget target, CancellationToken token) =>
        RescanPostUninstallAsync(target, null, token);

    internal async Task<PostUninstallReview> RescanPostUninstallAsync(PostUninstallTarget target,
        Action<ResidueScanProgress>? progress, CancellationToken token) =>
        _residues is IPostUninstallResidues scanner
            ? await scanner.ScanAsync(target, _inventory, progress, token)
            : new(target, [], "Uninstaller.Residue.Metadata");
}
