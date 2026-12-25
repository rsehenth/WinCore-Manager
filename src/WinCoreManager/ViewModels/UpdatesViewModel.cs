using WinCoreManager.Localization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Notifications;
using WinCoreManager.Services.Sounds;

namespace WinCoreManager.ViewModels;

public partial class UpdatesViewModel : ViewModelBase
{
    private const int MaxLogLines = 600;

    private readonly IWinGetService _winGet;
    private readonly IHistoryService _history;
    private readonly ISoundService? _sounds;
    internal IOperationNotificationService? Notifications { get; set; }

    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _updateCts;
    private bool _initialized;
    private bool _batchSelecting;
    private bool _scanIncomplete;
    private ICollectionView? _filteredView;

    public UpdatesViewModel(IWinGetService winGet, IHistoryService history, ISoundService? sounds = null)
    {
        Title = LocalizationService.Source("Message.Updates");
        _winGet = winGet;
        _history = history;
        _sounds = sounds;

        Rows.CollectionChanged += (_, _) => NotifySummaryChanged();
    }

    public ObservableCollection<UpdateItemRow> Rows { get; } = new();

    public ObservableCollection<string> LogLines { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(RetryPreparationCommand))]
    [NotifyCanExecuteChangedFor(nameof(UpdateSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelUpdateCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResumeUpdatesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResolveInterruptionCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReviewInterruptionCommand))]
    [NotifyCanExecuteChangedFor(nameof(DismissWarningCommand))]
    [NotifyPropertyChangedFor(nameof(RecoveryActionDisabledReason))]
    [NotifyPropertyChangedFor(nameof(RefreshDisabledReason))]
    [NotifyPropertyChangedFor(nameof(UpdateSelectedDisabledReason))]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanSelectVisible))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ShowLog))]
    [NotifyPropertyChangedFor(nameof(HasUpdateControls))]
    [NotifyPropertyChangedFor(nameof(ShowUpdateDetails))]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(RetryPreparationCommand))]
    [NotifyCanExecuteChangedFor(nameof(UpdateSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelUpdateCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResumeUpdatesCommand))]
    [NotifyPropertyChangedFor(nameof(ShowResumeUpdates))]
    [NotifyCanExecuteChangedFor(nameof(ResolveInterruptionCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReviewInterruptionCommand))]
    [NotifyCanExecuteChangedFor(nameof(DismissWarningCommand))]
    [NotifyPropertyChangedFor(nameof(RecoveryActionDisabledReason))]
    [NotifyPropertyChangedFor(nameof(RefreshDisabledReason))]
    [NotifyPropertyChangedFor(nameof(UpdateSelectedDisabledReason))]
    [NotifyPropertyChangedFor(nameof(BlocksPackageChanges))]
    [NotifyPropertyChangedFor(nameof(PackageActivityReason))]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanSelectVisible))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ShowLog))]
    [NotifyPropertyChangedFor(nameof(ShowUpdateDetails))]
    private bool _isUpdating;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateSelectedCommand))]
    [NotifyPropertyChangedFor(nameof(AllSelected))]
    [NotifyPropertyChangedFor(nameof(VisibleSelection))]
    [NotifyPropertyChangedFor(nameof(UpdateSelectedDisabledReason))]
    private int _selectedCount;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _statusText = LocalizationService.Source("Message.Loading");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PackageActivityReason))]
    private string _currentOperation = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(UpdateSelectedDisabledReason))]
    [NotifyCanExecuteChangedFor(nameof(UpdateSelectedCommand))]
    private bool _scanFailed;

    /// <summary>Resumo para o dashboard.</summary>
    public int AvailableCount { get; private set; }

    public DateTimeOffset? LastScanTime { get; private set; }

    public bool IsBusy => IsScanning || IsUpdating;

    /// <summary>Estado do ícone do cabeçalho, derivado das operações reais; só apresentação.</summary>
    [ObservableProperty] private UpdatesIconActivity _iconActivity;

    partial void OnIsScanningChanged(bool value) => IconActivity = value ? UpdatesIconActivity.Checking
        : ScanFailed || IsCancelRequested ? UpdatesIconActivity.Stopped : UpdatesIconActivity.Completed;

    public bool HasRows => Rows.Count > 0;

    public bool ShowEmptyState => !IsScanning && !Rows.Any(FilterRow);

    public bool ShowLog => IsUpdating || LogLines.Count > 0 || ShowAttemptHistory;
    public string EmptyStateTitle => LocalizationService.Source(ScanFailed ? "Message.ScanUnavailable"
        : Rows.Count == 0 ? "Message.UpdatesList.Empty" : Rows.All(IsHidden) ? "Message.UpdatesList.AllHidden" : "Message.UpdatesList.NoMatches");

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateSelectedCommand))]
    [NotifyPropertyChangedFor(nameof(UpdateSelectedDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ShowResumeUpdates))]
    private bool _maintenanceRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateSelectedCommand))]
    [NotifyPropertyChangedFor(nameof(UpdateSelectedDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ShowResumeUpdates))]
    private bool _uninstallRunning;

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilter();
    }

    public void AttachFilter(ICollectionView view)
    {
        _filteredView = view;
        _filteredView.Filter = FilterRow;
        ApplyFilter();
    }

    public void ApplyFilter()
    {
        _filteredView?.Refresh();
        foreach (var row in Rows.Where(row => row.IsSelected && !IsVisible(row)))
        {
            row.IsSelected = false;
        }

        RecountSelected();
        NotifySummaryChanged();
    }

    private bool FilterRow(object item)
    {
        if (item is not UpdateItemRow row) return true;
        if (IsHidden(row)) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;

        var term = SearchText.Trim();
        return row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
               || row.Id.Contains(term, StringComparison.OrdinalIgnoreCase)
               || row.Source.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(AllSelected));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(UpdateListSummary));
        OnPropertyChanged(nameof(AvailableCount));
        OnPropertyChanged(nameof(LastScanTime));
    }

    private void RecountSelected()
    {
        SelectedCount = VisibleSelectableRows.Count(row => row.IsSelected);
        OnPropertyChanged(nameof(AllSelected));
        OnPropertyChanged(nameof(VisibleSelection));
        OnPropertyChanged(nameof(CanSelectVisible));
    }

    private bool IsVisible(UpdateItemRow row) => _filteredView?.Filter?.Invoke(row) ?? FilterRow(row);

    private IEnumerable<UpdateItemRow> VisibleSelectableRows => Rows.Where(row => row.CanSelect && IsVisible(row));

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        await DetectAndScanAsync(prepare: PreparationIsDue()).ConfigureAwait(true);
        if (HasInterruptedUpdate) await RecheckInterruptionAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync()
    {
        if (CanRefresh()) await DetectAndScanAsync(preserveSelection: true, notify: true, prepare: PreparationIsDue()).ConfigureAwait(true);
    }

    private bool CanRefresh() => RefreshDisabledReason is null;

    public string? RefreshDisabledReason => IsBusy || IsCheckingInterruption || IsPreparingResume
        ? L("Message.PackageAction.Busy") : null;

    public bool? VisibleSelection
    {
        get => SelectedCount == 0 ? false : AllSelected ? true : null;
        set { if (CanSelectVisible) AllSelected = value == true; }
    }
    public bool CanSelectVisible => !IsBusy && VisibleSelectableRows.Any();

    public bool AllSelected
    {
        get => SelectedCount > 0 && VisibleSelectableRows.All(row => row.IsSelected);
        set
        {
            _batchSelecting = true;
            try
            {
                foreach (var row in VisibleSelectableRows)
                {
                    row.IsSelected = value;
                }
            }
            finally
            {
                _batchSelecting = false;
            }

            RecountSelected();
        }
    }

    [RelayCommand(CanExecute = nameof(CanUpdateSelected))]
    private async Task UpdateSelectedAsync()
    {
        RefreshInterruptionState();
        if (!CanUpdateSelected())
        {
            return;
        }

        var selected = VisibleSelectableRows.Where(row => row.IsSelected).ToArray();
        if (!ConfirmBatch(selected)) return;
        RefreshInterruptionState();
        if (!CanUpdateSelected() ||
            !VisibleSelectableRows.Where(row => row.IsSelected).SequenceEqual(selected))
            return;

        await RunBatchAsync(selected);
    }

    private async Task RunBatchAsync(IReadOnlyList<UpdateItemRow> selected)
    {
        if (selected.Count == 0 || !TryReserveUpdateBatch(out var batchLease))
        {
            return;
        }

        using var packageBatch = batchLease;
        if (HasSuspendedQueue && !TryConsumeSuspendedQueue(packageBatch))
        {
            RefreshInterruptionState();
            StatusText = L("UpdateOperation.SuspendedQueueUnavailable");
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _updateCts = cancellation;
        var ct = cancellation.Token;

        var successes = 0;
        var failures = 0;
        var cancelled = 0;
        var inconclusive = 0;
        var processed = 0;
        var rebootRequired = false;
        var playedSound = false;
        var batchOperationId = $"updates:batch:{Guid.NewGuid():N}";
        Guid? suspendedReceiptId = null;
        Guid? handoffReceiptId = null;
        try
        {
            IsUpdating = true;
            SetSuspendedQueue([]);
            IsCancelRequested = false;
            PrepareBatchPanel(selected.Count);
            Results.Clear();
            _failuresToReview = [];
            PendingBatch = selected.Select(row => row.Package).ToArray();
            AppendLog(LocalizationService.Source("Message.UpdateStartedSelectedApps0", selected.Count));
            StatusText = L("Message.Updating");
            for (var index = 0; index < selected.Count; index++)
            {
                if (ct.IsCancellationRequested) break;

                var row = selected[index];
                PendingBatch = selected.Skip(index + 1).Select(item => item.Package).ToArray();
                var previousStatus = row.Status;
                row.LastAttempt = null;
                row.Status = UpdateRowStatus.Running;
                using var itemCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var operation = StartOperation(row, index + 1, selected.Count);

                ProcessRunResult result;
                string? installedVersion = null;
                WinGetAttemptDecision decision;
                var historyHandled = false;
                if (ct.IsCancellationRequested)
                {
                    row.Status = previousStatus;
                    break;
                }
                if (_winGet is IControlledWinGetService controlled)
                {
                    (result, installedVersion, decision, historyHandled) =
                        await RunControlledItemAsync(controlled, row, operation, PendingBatch, packageBatch, itemCancellation.Token);
                    handoffReceiptId = operation.ReceiptId ?? handoffReceiptId;
                }
                else
                {
                    try { result = await _winGet.UpgradePackageAsync(row.Package, operation.Output.Write, itemCancellation.Token); }
                    catch (OperationCanceledException) when (itemCancellation.IsCancellationRequested)
                    { result = new ProcessRunResult { Cancelled = true, StartFailed = true }; }
                    catch (Exception ex) { result = new ProcessRunResult { StartFailed = true, StartError = ex.Message }; }
                    decision = WinGetAttemptDecision.Evaluate(result, null, row.AvailableVersion, verifyInventory: false);
                }

                if (itemCancellation.IsCancellationRequested && result.Cancelled && !decision.KeepReceipt &&
                    WinGetAttemptDecision.ProvesNoLaunch(result, operation.Control))
                {
                    row.Status = previousStatus;
                    break;
                }

                var outcome = MapOutcome(row, result, installedVersion, decision);
                var attempt = new UpdatePackageResult(row.Name, row.Id, decision.RestartRequired ? L("UpdateOperation.RestartPending") : row.StatusText,
                    outcome.message, PackageLog(result), row.InstalledVersion, row.AvailableVersion,
                    result.StartFailed || !result.HasExitCode ? null : result.ExitCode, DateTimeOffset.Now,
                    LogTruncated: result.Output.Count + result.Errors.Count > 120 ||
                        result.Output.Concat(result.Errors).Append(result.StartError ?? "").Any(line => line.Length > 1024),
                    Phase: operation.Output.Phase)
                {
                    IsFailure = outcome.status == UpdateRowStatus.Failed,
                    DiagnosticKind = outcome.status switch
                    {
                        UpdateRowStatus.Failed => UpdateDiagnosticKind.ConfirmedFailure,
                        UpdateRowStatus.Interrupted => UpdateDiagnosticClassifier.ClassifyInterrupted(decision, result, IsCancelRequested),
                        _ => null,
                    },
                    CancellationRequested = IsCancelRequested,
                    InstallerCode = WinGetFailureDiagnostics.InstallerCode(result),
                    StartErrorCode = result.StartFailed ? result.StartErrorCode : null,
                };
                row.LastAttempt = attempt;
                Results.Add(attempt);
                processed++;
                RemainingUpdates = selected.Count - processed;
                switch (outcome.status)
                {
                    case UpdateRowStatus.Success:
                        successes++;
                        if (decision.RestartRequired) rebootRequired = true;
                        break;
                    case UpdateRowStatus.SuccessRebootRequired:
                        successes++;
                        rebootRequired = true;
                        break;
                    case UpdateRowStatus.Cancelled:
                        cancelled++;
                        break;
                    case UpdateRowStatus.Interrupted:
                        inconclusive++;
                        if (decision.RestartRequired) rebootRequired = true;
                        break;
                    default:
                        failures++;
                        break;
                }
                QueueProcessed = processed;
                QueueSucceeded = successes;
                QueueFailed = failures;
                QueueInconclusive = inconclusive;
                BatchSucceeded = successes;
                BatchFailed = failures;
                BatchCancelled = cancelled;
                BatchInconclusive = inconclusive;
                BatchNotStarted = selected.Count - processed;
                FinishOperation(outcome.status, outcome.message);

                if (!row.CanSelect)
                {
                    AvailableCount--;
                    row.IsSelected = false;
                    RecountSelected();
                    NotifySummaryChanged();
                }

                if (!historyHandled)
                    await RecordHistoryAsync(row, result, outcome.status, outcome.message, installedVersion).ConfigureAwait(true);

                if (!decision.CanAdvance || (decision.Status == WinGetAttemptStatus.Cancelled &&
                    !itemCancellation.IsCancellationRequested && !WingetExitCodes.ReportsWindowsCancellation(result)))
                {
                    suspendedReceiptId = operation.ReceiptId;
                    break;
                }
            }
        }
        finally
        {
            try
            {
                EndOperationMonitoring();
                CurrentOperation = string.Empty;
                var remaining = selected.Count - processed;
                PendingBatch = selected.Skip(processed).Select(row => row.Package).ToArray();
                // A closed but unconfirmed item (inconclusive without a receipt) does not stop the queue: it is only reported.
                var needsReview = HasInterruptedUpdate;
                if ((ct.IsCancellationRequested || needsReview) && OperationStatus != L("UpdateOperation.RestartPending"))
                    OperationStatus = LocalizationService.Source(needsReview ? "UpdateOperation.QueueNeedsReview" : "UpdateOperation.QueueStopped");
                else if (inconclusive > 0 && OperationStatus != L("UpdateOperation.RestartPending"))
                    OperationStatus = L("UpdateOperation.QueueFinishedUnconfirmed");
                // Every queued app gets an individual result; those never launched are reported as not started.
                foreach (var pending in selected.Skip(processed))
                    Results.Add(new UpdatePackageResult(pending.Name, pending.Id, L("UpdateOperation.NotStartedStatus"),
                        OperationStatus, string.Empty, pending.InstalledVersion, pending.AvailableVersion, null, DateTimeOffset.Now));
                if (!ct.IsCancellationRequested && HasInterruptedUpdate)
                    SaveSuspendedQueue(suspendedReceiptId, PendingBatch.ToArray(), packageBatch);
                else if (handoffReceiptId is { } handoff)
                {
                    // The batch ended in this session without suspending: drop its crash checkpoint.
                    try { _interruptionStore?.ConsumeSuspendedQueue(handoff, packageBatch); }
                    catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                    { AppendLog(L("UpdateOperation.SuspendedQueueUnavailable")); }
                }
                RemainingUpdates = remaining;
                BatchNotStarted = remaining;
                QueueFailed = failures;
                QueueInconclusive = inconclusive;
                var summary = LocalizationService.Source("UpdateOperation.BatchTotals", successes, failures, cancelled, inconclusive, remaining);
                BatchSummary = summary;
                AppendLog(summary);
                StatusText = summary;
                // One effect per finished batch, and only for a fully successful one.
                if (SoundCompletionPolicy.AllSucceeded(successes, failures, cancelled, inconclusive) &&
                    remaining == 0 && !ct.IsCancellationRequested && !HasInterruptedUpdate)
                    playedSound = _sounds?.NotifyTaskCompleted() == true;
            }
            finally
            {
                _updateCts = null;
                packageBatch?.Dispose();
                IsUpdating = false;
                RefreshInterruptionState();
                _closeCompletion?.TrySetResult();
                _closeCompletion = null;
                // Only a queue that installed everything it was given may start a scheduled uninstall.
                IconActivity = !HasInterruptedUpdate && inconclusive == 0 && failures == 0 && cancelled == 0 &&
                    !ct.IsCancellationRequested && processed >= selected.Count ? UpdatesIconActivity.Completed : UpdatesIconActivity.Stopped;
                var restartNeeded = rebootRequired ||
                    (HasInterruptedUpdate && InterruptionNote == L("UpdateOperation.RecoveryInstallerRestart"));
                Notifications?.Publish(ModuleNotificationFactory.ForUpdateBatch(
                    batchOperationId, successes, failures, cancelled, inconclusive,
                    selected.Count - processed, HasInterruptedUpdate, ct.IsCancellationRequested,
                    restartNeeded, playedSound));
                BatchFinished?.Invoke(HasInterruptedUpdate || inconclusive > 0 ? UpdateQueueOutcome.Uncertain
                    : ct.IsCancellationRequested || cancelled > 0 || processed < selected.Count ? UpdateQueueOutcome.Stopped
                    : failures > 0 ? UpdateQueueOutcome.Failed : UpdateQueueOutcome.Completed);
                // An item that ended while the person was cancelling is not reported as a failure to review.
                _failuresToReview = Results.Where(item => item.IsFailure && !item.CancellationRequested).ToArray();
                if (_failuresToReview.Count > 0) FailureReviewRequested?.Invoke();
            }
        }
    }

    private bool CanUpdateSelected() => UpdateSelectedDisabledReason is null;

    public string? UpdateSelectedDisabledReason
    {
        get
        {
            if (PendingPackageChangeHint is { } pending) return pending;
            if (HasInterruptedUpdate) return L("UpdateOperation.PackageConflict");
            if (MaintenanceRunning) return L("Message.PackageAction.Maintenance");
            if (IsBusy || IsCheckingInterruption || IsPreparingResume) return L("Message.PackageAction.Busy");
            if (UninstallRunning) return L("Message.PackageAction.UninstallRunning");
            if (PackageActivityReason is { } active) return active;
            if (HasExternalReservation) return L("UpdateOperation.PackageConflict");
            if (ScanFailed) return L("Message.PackageAction.InventoryUnavailable");
            return SelectedCount == 0 ? L("Message.PackageAction.NoSelection") : null;
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelUpdateCommand))]
    private bool _isCancelRequested;

    [RelayCommand(CanExecute = nameof(CanCancelUpdate))]
    private void CancelUpdate()
    {
        if (!CanCancelUpdate()) return;
        var cancellation = _updateCts ?? _scanCts!;
        _operation?.Control.RequestBatchStop();
        cancellation.Cancel();
        IsCancelRequested = true;
        if (_updateCts is not null)
        {
            OperationStatus = LocalizationService.Source("UpdateOperation.QueueStopping");
        }
        else ScanProgress = L("UpdateOperation.Progress.CancellingScan");
        UpdateOperationPanel();
    }

    private bool CanCancelUpdate() => !IsCancelRequested &&
        (_updateCts is { IsCancellationRequested: false } && IsUpdating || _scanCts is { IsCancellationRequested: false } && IsScanning);

    private (UpdateRowStatus status, string message) MapOutcome(UpdateItemRow row, ProcessRunResult result,
        string? installedVersion, WinGetAttemptDecision decision)
    {
        var status = decision.Status switch
        {
            WinGetAttemptStatus.Succeeded when decision.KeepReceipt => UpdateRowStatus.Interrupted,
            WinGetAttemptStatus.Succeeded => UpdateRowStatus.Success,
            WinGetAttemptStatus.Cancelled when decision.KeepReceipt && IsCancelRequested => UpdateRowStatus.Interrupted,
            WinGetAttemptStatus.Cancelled => UpdateRowStatus.Cancelled,
            WinGetAttemptStatus.Inconclusive => UpdateRowStatus.Interrupted,
            _ => UpdateRowStatus.Failed,
        };
        var details = new List<string>
        {
            decision.Status switch
            {
                WinGetAttemptStatus.Succeeded when decision.KeepReceipt => LocalizationService.Source("UpdateOperation.AttemptOnly"),
                WinGetAttemptStatus.Succeeded when installedVersion is not null => LocalizationService.Source("UpdateOperation.VerifiedVersion", installedVersion),
                WinGetAttemptStatus.Succeeded => LocalizationService.Source("Message.UpdatedSuccessfully"),
                WinGetAttemptStatus.Cancelled when decision.KeepReceipt && IsCancelRequested => LocalizationService.Source("UpdateOperation.ExternalMayContinue"),
                WinGetAttemptStatus.Cancelled => LocalizationService.Source("Message.CanceledByTheUser"),
                WinGetAttemptStatus.Inconclusive when result.Interrupted => LocalizationService.Source("UpdateOperation.ExternalMayContinue"),
                WinGetAttemptStatus.Inconclusive => UnconfirmedVersionMessage(decision, row.AvailableVersion, installedVersion),
                _ when result.StartFailed => result.StartError ?? LocalizationService.Source("Message.CouldNotStartWinGet"),
                _ => LocalizationService.Source("Message.Failed"),
            }
        };
        if (result.StartFailed && !result.Interrupted && !decision.KeepReceipt)
            details.Add(LocalizationService.Source("UpdateOperation.StartRejected"));
        if (status != UpdateRowStatus.Success && installedVersion is not null)
            details.Add(LocalizationService.Source("UpdateOperation.InstalledVersion", row.Name, installedVersion));
        if (!result.StartFailed && result.HasExitCode && (result.ExitCode != 0 || decision.Status == WinGetAttemptStatus.Inconclusive))
            details.Add(WingetExitCodes.Describe(result.ExitCode));
        if (decision.Status == WinGetAttemptStatus.Cancelled && !WingetExitCodes.IsWindowsCancellation(result.ExitCode) &&
            WingetExitCodes.ReportsWindowsCancellation(result))
            details.Add(L("UpdateOperation.WindowsCancelled"));
        if (!result.StartFailed && result.StartError is { } diagnostic)
            details.Add(diagnostic);
        if (decision.Status == WinGetAttemptStatus.Failed && result.InstallerFailureDetail is { } installerDetail)
            details.Add(installerDetail);
        else if (decision.Status == WinGetAttemptStatus.Failed && WingetExitCodes.ReportsWrappedInstallerCode(result, 1603))
            details.Add(L("UpdateOperation.MsiFatalError"));
        if (!result.Interrupted && result.Observation.Delegation == DelegatedProcessState.KnownActive)
            details.Add(LocalizationService.Source("UpdateOperation.ExternalMayContinue"));
        if (decision.KeepReceipt)
            details.Add(LocalizationService.Source(WinGetAttemptDecision.RecoveryNote(decision.PendingReason)));
        else if (decision.IsClosedUnconfirmed)
            details.Add(L("UpdateOperation.UnconfirmedClosedNote"));

        row.Status = status;
        var message = string.Join('\n', details);
        AppendLog($"{row.Name} \u2014 {message}");
        return (status, message);
    }

    private static string UnconfirmedVersionMessage(WinGetAttemptDecision decision, string expected, string? installed) =>
        decision.PendingReason is WinGetPendingReason.InventoryPreexisting or WinGetPendingReason.InventoryBaselineUnavailable
            ? LocalizationService.Source(WinGetAttemptDecision.RecoveryNote(decision.PendingReason))
            : LocalizationService.Source("UpdateOperation.VersionUnconfirmed", expected, installed ?? "\u2014");

    private async Task<bool> RecordHistoryAsync(UpdateItemRow row, ProcessRunResult result, UpdateRowStatus status, string message, string? installedVersion)
    {
        try
        {
            await _history.AddAsync(new HistoryRecord
            {
                Type = HistoryType.Update,
                Target = row.Name,
                Details = $"{row.Id} — origem: {(row.Source.Length > 0 ? row.Source : "—")}" +
                    $"{Environment.NewLine}TargetVersion: {row.AvailableVersion}" +
                    (WinGetFailureDiagnostics.InstallerCode(result) is { } installer
                        ? FormattableString.Invariant($"{Environment.NewLine}InstallerCode: {installer}") : "") +
                    (result.StartFailed && result.StartErrorCode is { } native
                        ? FormattableString.Invariant($"{Environment.NewLine}Win32StartError: {native}") : ""),
                Status = status switch
                {
                    UpdateRowStatus.Success or UpdateRowStatus.SuccessRebootRequired => HistoryStatus.Success,
                    UpdateRowStatus.Cancelled => HistoryStatus.Cancelled,
                    UpdateRowStatus.Interrupted => HistoryStatus.Interrupted,
                    _ => HistoryStatus.Failure,
                },
                ExitCode = result.StartFailed || !result.HasExitCode ? null : result.ExitCode,
                Message = Redact(message + DiagnosticExcerpt(result, status)),
                DurationMs = result.DurationMs,
                VersionFrom = row.InstalledVersion,
                VersionTo = installedVersion ?? (_winGet is IControlledWinGetService ? string.Empty : row.AvailableVersion),
            }).ConfigureAwait(true);
            return true;
        }
        catch
        {
            AppendLog(LocalizationService.Source("Message.ErrorCouldNotSaveTheResultFor0", row.Name));
            return false;
        }
    }

    private async Task<bool> DetectAndScanAsync(bool preserveSelection = false, bool notify = false, bool prepare = false)
    {
        if (IsScanning || IsUpdating || (IsCheckingInterruption && !preserveSelection))
        {
            return false;
        }

        var checkOperationId = notify ? $"updates:check:{Guid.NewGuid():N}" : null;
        var scanCancelled = false;
        var scanFailed = false;
        var scanIncomplete = false;
        var scanAvailable = 0;

        using var cancellation = new CancellationTokenSource();
        _scanCts = cancellation;
        var ct = cancellation.Token;
        IsCancelRequested = false;

        _scanStarted = Stopwatch.GetTimestamp();
        _elapsedSeconds = 0;
        ScanElapsed = "00:00:00";
        ScanProgress = L("Message.CheckingForAvailableUpdates");
        IsScanning = true;
        StatusText = LocalizationService.Source("Message.DetectingWinGet");
        CurrentOperation = StatusText;
        StartProgressTimer();

        try
        {
            var availability = prepare ? await PrepareAndDetectAsync() : await _winGet.DetectAsync(ct).ConfigureAwait(true);
            // WinGet was removed after a recent check that found it.
            if (!prepare && !availability.IsInstalled && _lastPreparation is { Completed: true }) availability = await PrepareAndDetectAsync();
            ct.ThrowIfCancellationRequested();
            ShowPreparationResult(availability);

            async Task<WinGetAvailability> PrepareAndDetectAsync()
            {
                await PrepareWinGetAsync(ct);
                if (ct.IsCancellationRequested) ShowPreparationResult(_winGet.LastDetection);
                ct.ThrowIfCancellationRequested();
                StatusText = CurrentOperation = ScanProgress = L("WinGetPrep.Preparing");
                return await _winGet.DetectAsync(ct).ConfigureAwait(true);
            }

            var limitation = _winGet is WinGetService { ComponentLimitationKey: { } key } &&
                !WinGetService.SupportsSupervision(availability) ? LocalizationService.Source($"Functional.AppError.{key}") : null;
            if (!availability.IsInstalled)
            {
                SetScanError(limitation ?? availability.Error ?? LocalizationService.Source("Message.WinGetIsUnavailable"));
                scanFailed = true;
                return false;
            }
            if (limitation is not null) AppendLog(limitation);

            StatusText = LocalizationService.Source("Message.CheckingForAvailableUpdates");
            CurrentOperation = StatusText;
            ScanProgress = L("UpdateOperation.Progress.QueryingSources");

            var scan = await _winGet.ListUpdatesAsync(ct).ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();

            if (scan.Failed)
            {
                SetScanError(scan.Error ?? LocalizationService.Source("Message.CouldNotCheckWinGet2"));
                AppendScanOutput(scan.RawOutput);
                scanFailed = true;
                return false;
            }

            ScanProgress = L("UpdateOperation.Progress.PublishingResults");
            var selected = preserveSelection
                ? VisibleSelectableRows.Where(row => row.IsSelected).Select(row => (row.Source, row.Id)).ToHashSet()
                : null;
            ScanFailed = false;
            _scanIncomplete = scanIncomplete = scan.Error is not null || scan.UnreadableRows > 0;
            ClearRows();
            foreach (var package in scan.Packages)
            {
                var row = new UpdateItemRow(package);
                if (selected?.Contains((row.Source, row.Id)) == true && row.CanSelect && IsVisible(row))
                    row.IsSelected = true;
                row.PropertyChanged += OnRowPropertyChanged;
                Rows.Add(row);
            }

            AvailableCount = scanAvailable = scan.Packages.Count;
            LastScanTime = DateTimeOffset.Now;

            StatusText = LocalizationService.Source("Message.UpdatesList.CheckedAt", LastScanTime.Value);

            AppendScanOutput(scan.RawOutput);
            if (scan.Error is { } catalogWarning)
            {
                StatusText = L("UpdatesList.PartialScan");
                AppendLog(catalogWarning);
            }
            if (scan.UnreadableRows > 0)
            {
                StatusText += LocalizationService.Source("Message.RowsSkippedDueToIncompleteData0", scan.UnreadableRows);
            }

            AppendLog(LocalizationService.Source("Message.UpdatesList.ScanDetected", AvailableCount));
            return true;
        }
        catch (OperationCanceledException)
        {
            scanCancelled = true;
            StatusText = LocalizationService.Source("Message.ScanCanceled");
            return false;
        }
        catch (Exception ex)
        {
            scanFailed = true;
            SetScanError(ex.Message);
            return false;
        }
        finally
        {
            _operationTimer?.Stop();
            _scanCts = null;
            RecountSelected();
            NotifySummaryChanged();
            IsScanning = false;
            CurrentOperation = string.Empty;
            if (checkOperationId is not null)
                Notifications?.Publish(ModuleNotificationFactory.ForUpdateCheck(
                    checkOperationId, scanFailed, scanCancelled, scanIncomplete, scanAvailable));
        }
    }

    private void SetScanError(string message)
    {
        ClearRows();
        LastScanTime = DateTimeOffset.Now;
        ScanFailed = true;
        _scanIncomplete = true;
        StatusText = message;
        AppendLog(LocalizationService.Source("Message.Error") + message);
    }

    private void ClearRows()
    {
        foreach (var row in Rows)
        {
            row.PropertyChanged -= OnRowPropertyChanged;
        }

        AvailableCount = 0;
        Rows.Clear();
    }

    private void AppendScanOutput(string output)
    {
        foreach (var line in output.Split(Environment.NewLine).Where(line => !IsProgressNoise(line)).TakeLast(MaxLogLines))
            AppendLogOnUi(line);
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_batchSelecting && e.PropertyName == nameof(UpdateItemRow.IsSelected))
        {
            RecountSelected();
        }
    }

    private void AppendLog(string line) => AppendLogOnUi(line);

    private void AppendLogOnUi(string line)
    {
        var first = LogLines.Count == 0;
        if (LogLines.Count == MaxLogLines) LogLines.RemoveAt(0);
        LogLines.Add(line);
        if (first)
        {
            OnPropertyChanged(nameof(ShowLog));
            OnPropertyChanged(nameof(ShowUpdateDetails));
        }
    }

    /// <summary>Filtra linhas transitórias de progresso do winget, mantendo o log legível.</summary>
    private static bool IsProgressNoise(string line) =>
        WinGetDownloadProgress.IsTransientFrame(WinGetDownloadProgress.StripControls(line));
}
