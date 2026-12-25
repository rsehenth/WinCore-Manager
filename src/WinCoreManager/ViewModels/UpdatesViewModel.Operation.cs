using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.ViewModels;

public partial class UpdatesViewModel
{
    private readonly ISettingsService? _settings;
    private readonly WinGetInterruptionStore? _interruptionStore;
    private UpdateOperation? _operation;
    private DispatcherTimer? _operationTimer;
    private TaskCompletionSource? _closeCompletion;
    private bool _unpersistedInterruption;
    private PackageChangeKind? _reservedExternalChange;
    internal Func<WinGetPackage, CancellationToken, Task<string?>>? ChooseUpdateLocation { get; set; }
    internal Func<string, string, bool>? ConfirmUnknownBattleNetUpdate { get; set; }
    internal Func<WinGetPackage, string, string?>? ChooseBattleNetUpdateLocation { get; set; }

    /// <summary>True while the update queue, and nothing else, holds the package reservation.</summary>
    internal bool QueueIsOnlyPackageBlocker => IsUpdating && !HasInterruptedUpdate && !IsCheckingInterruption &&
        _reservedExternalChange is null;
    internal event Action<UpdateQueueOutcome>? BatchFinished;
    internal bool PackageChangesBlockedNow => BlocksPackageChanges || _interruptionStore?.HasReceipt == true;
    internal bool HasExternalReservation => _reservedExternalChange is not null;
    internal bool TryReserveNativeWindow(out IDisposable? lease)
    {
        lease = null;
        if (_interruptionStore is null || PackageChangesBlockedNow || WinGetNative.WindowsInstallerBusy()) return false;
        try
        {
            lease = _interruptionStore.BeginBatch();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
    // WinGet downloads and installs in one process, so the reservation spans every phase; name the item instead.
    internal string? PackageActivityReason => IsUpdating ? (CurrentOperation.Length > 0
            ? LocalizationService.Source("Message.Uninstaller.UpdateRunningItem", CurrentOperation)
            : L("Message.Uninstaller.UpdateRunning"))
        : IsCheckingInterruption ? L("Message.Uninstaller.RecoveryRunning")
        : _reservedExternalChange == PackageChangeKind.AppInstall ? L("Message.PackageAction.InstallRunning")
        : null;

    /// <summary>O aviso pode estar ocultado pela pessoa ("Ignorar aviso") enquanto o bloqueio real permanece.</summary>
    private bool _warningSuppressed;

    public bool ShowInterruptionPanel => HasInterruptedUpdate && !_warningSuppressed;

    private DispatcherTimer? _interruptionPollTimer;
    private volatile bool _interruptionPollingStopped;
    internal bool InterruptionPollingStopped => _interruptionPollingStopped;

    internal void StopInterruptionPolling()
    {
        _interruptionPollingStopped = true;
        _interruptionPollTimer?.Stop();
    }

    /// <summary>The close was abandoned: an interrupted update must reconcile on its own again.</summary>
    internal void ResumeInterruptionPolling()
    {
        if (!_interruptionPollingStopped) return;
        _interruptionPollingStopped = false;
        EnsureInterruptionPolling();
    }

    /// <summary>
    /// Reconciliação automática: enquanto houver recibo, re-observa o processo registrado a cada
    /// 5 segundos e libera o bloqueio sozinho quando o processo encerrar — nunca dependendo de a
    /// pessoa clicar em "Verificar conclusão agora".
    /// </summary>
    private void EnsureInterruptionPolling()
    {
        if (_interruptionPollingStopped)
        {
            _interruptionPollTimer?.Stop();
            return;
        }
        if (_interruptionPollTimer is null)
        {
            _interruptionPollTimer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background,
                (_, _) => PollInterruption(), Dispatcher.CurrentDispatcher);
        }

        if (HasInterruptedUpdate) _interruptionPollTimer.Start();
        else _interruptionPollTimer.Stop();
    }

    private async void PollInterruption()
    {
        // A review already waiting for the person is not re-run (and its inventory not re-read) on every tick.
        if (_interruptionPollingStopped || !HasInterruptedUpdate || IsUpdating || IsCheckingInterruption || UninstallRunning || MaintenanceRunning || IsScanning ||
            _presentedReview is not null) return;
        try
        {
            await RecheckInterruptionAsync().ConfigureAwait(true);
        }
        catch
        {
            // Um tick de reconciliação jamais pode derrubar o aplicativo.
        }
    }

    internal bool TryReservePackageChange(out PackageChangeReservation? reservation) =>
        TryReservePackageChange(PackageChangeKind.External, "External", out reservation);

    internal bool TryReservePackageChange(PackageChangeKind kind, string target, out PackageChangeReservation? reservation)
    {
        reservation = null;
        if (PackageChangesBlockedNow)
        {
            RefreshInterruptionState();
            return false;
        }
        if (_interruptionStore is null) return true;
        if (WinGetNative.WindowsInstallerBusy()) return false;
        try
        {
            var receipt = _interruptionStore.BeginExternal(kind, target);
            reservation = new PackageChangeReservation(receipt, OnExternalReservationReleased);
            _reservedExternalChange = kind;
            NotifyExternalReservationChanged();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RefreshInterruptionState();
            AppendLog(LocalizationService.Source("UpdateOperation.ReceiptError", ex.Message));
        }
        return false;
    }

    private void OnExternalReservationReleased()
    {
        _reservedExternalChange = null;
        RefreshInterruptionState();
        NotifyExternalReservationChanged();
    }

    private void NotifyExternalReservationChanged()
    {
        OnPropertyChanged(nameof(BlocksPackageChanges));
        OnPropertyChanged(nameof(PackageActivityReason));
        OnPropertyChanged(nameof(UpdateSelectedDisabledReason));
        OnPropertyChanged(nameof(ShowResumeUpdates));
        UpdateSelectedCommand.NotifyCanExecuteChanged();
        ResumeUpdatesCommand.NotifyCanExecuteChanged();
    }

    private bool TryReserveUpdateBatch(out WinGetInterruptionStore.BatchLease? batch)
    {
        batch = null;
        if (PackageChangesBlockedNow)
        {
            RefreshInterruptionState();
            StatusText = UpdateSelectedDisabledReason ?? L("UpdateOperation.PackageConflict");
            return false;
        }

        if (_interruptionStore is not null && WinGetNative.WindowsInstallerBusy())
        {
            StatusText = L("Message.PackageAction.WindowsInstallerBusy");
            return false;
        }

        try
        {
            batch = _interruptionStore?.BeginBatch();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RefreshInterruptionState();
            StatusText = PendingPackageChangeHint ?? L("Message.Uninstaller.ReservationUnavailable");
            AppendLog(LocalizationService.Source("UpdateOperation.ReceiptError", ex.Message));
            return false;
        }
    }

    internal void RefreshInterruptionState()
    {
        if (IsUpdating || IsCheckingInterruption || HasExternalReservation || UninstallRunning || MaintenanceRunning) return;
        var hasReceipt = _unpersistedInterruption || _interruptionStore?.HasReceipt == true;
        if (hasReceipt && !HasInterruptedUpdate)
            SetInterruptionNote("UpdateOperation.RecoveryReview");
        if (!hasReceipt && HasInterruptedUpdate)
        {
            _presentedReview = null;
            ObservedVersionForReview = null;
            InterruptionTarget = InterruptionState = InterruptionDetails = string.Empty;
        }
        HasInterruptedUpdate = hasReceipt;
        EnsureInterruptionPolling();
    }

    internal UpdatesViewModel(IWinGetService winGet, IHistoryService history, ISettingsService settings, WinGetInterruptionStore store,
        Services.Sounds.ISoundService? sounds = null)
        : this(winGet, history, sounds)
    {
        _settings = settings;
        LoadListPreferences(settings.Settings);
        if (winGet is not IControlledWinGetService) return;
        _interruptionStore = store;
        HasInterruptedUpdate = store.HasReceipt;
        if (HasInterruptedUpdate) SetInterruptionNote("UpdateOperation.RecoveryReview");
        EnsureInterruptionPolling();
        RestoreSuspendedQueue();
    }

    [ObservableProperty] private string _operationTitle = string.Empty;
    [ObservableProperty] private string _operationStatus = string.Empty;
    [ObservableProperty] private string _operationElapsed = string.Empty;
    [ObservableProperty] private string _operationLastMessage = string.Empty;
    [ObservableProperty] private string _operationResult = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateControls))]
    [NotifyPropertyChangedFor(nameof(ShowUpdateDetails))]
    private bool _hasOperation;
    [ObservableProperty] private bool _operationStalled;
    [ObservableProperty] private bool _operationInterrupted;
    [ObservableProperty] private bool _showForce;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnmeasuredProgress))]
    [NotifyPropertyChangedFor(nameof(ShowElapsedLine))]
    private bool _showDownloadProgress;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnmeasuredProgress))]
    [NotifyPropertyChangedFor(nameof(ShowElapsedLine))]
    private bool _showActiveProgress;
    public bool ShowUnmeasuredProgress => ShowActiveProgress && !ShowDownloadProgress;
    public bool ShowElapsedLine => ShowActiveProgress && !ShowDownloadProgress;
    [ObservableProperty] private string _progressPercentText = string.Empty;
    [ObservableProperty] private bool _operationIndeterminate = true;
    [ObservableProperty] private double _operationPercent;
    [ObservableProperty] private string _operationPercentage = string.Empty;
    [ObservableProperty] private bool _downloadIndeterminate = true;
    [ObservableProperty] private double _downloadPercent;
    [ObservableProperty] private string _downloadPercentage = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDownloadSize))]
    private string _downloadSize = string.Empty;
    [ObservableProperty] private string _downloadRate = string.Empty;
    [ObservableProperty] private string _downloadEta = string.Empty;
    public bool HasDownloadSize => DownloadSize.Length > 0;
    [ObservableProperty] private string _scanProgress = string.Empty;
    [ObservableProperty] private string _scanElapsed = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QueueProgressText))]
    private int _queueTotal;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QueueProgressText))]
    private int _queueProcessed;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QueueProgressText))]
    private int _queueSucceeded;
    [ObservableProperty] private int _queueFailed;
    [ObservableProperty] private int _queueInconclusive;
    public string QueueProgressText => LocalizationService.Source("UpdateOperation.Progress.Queue", QueueProcessed, QueueTotal);

    private long _scanStarted;
    private long _elapsedSeconds;
    private WinGetDownloadSample? _displayedDownload;
    private DownloadPresentation _downloadPresentation;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PackageChangeBlockReason))]
    [NotifyPropertyChangedFor(nameof(PendingPackageChangeHint))]
    [NotifyPropertyChangedFor(nameof(UpdateSelectedDisabledReason))]
    [NotifyPropertyChangedFor(nameof(RecoveryActionStatus))]
    private string _interruptionNote = string.Empty;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReviewInterruptionCommand))]
    private string? _observedVersionForReview;

    public bool ShowInterruptionReview => ObservedVersionForReview is not null;
    partial void OnObservedVersionForReviewChanged(string? value)
    {
        OnPropertyChanged(nameof(ShowInterruptionReview));
        OnPropertyChanged(nameof(WarningDismissalGuidance));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlocksPackageChanges))]
    [NotifyPropertyChangedFor(nameof(PackageActivityReason))]
    [NotifyPropertyChangedFor(nameof(PackageChangeBlockReason))]
    [NotifyPropertyChangedFor(nameof(PendingPackageChangeHint))]
    [NotifyPropertyChangedFor(nameof(RecoveryActionDisabledReason))]
    [NotifyPropertyChangedFor(nameof(RecoveryCompletion))]
    [NotifyPropertyChangedFor(nameof(ShowResumeUpdates))]
    [NotifyPropertyChangedFor(nameof(RefreshDisabledReason))]
    [NotifyPropertyChangedFor(nameof(UpdateSelectedDisabledReason))]
    [NotifyCanExecuteChangedFor(nameof(UpdateSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResolveInterruptionCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReviewInterruptionCommand))]
    [NotifyCanExecuteChangedFor(nameof(DismissWarningCommand))]
    private bool _hasInterruptedUpdate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlocksPackageChanges))]
    [NotifyPropertyChangedFor(nameof(PackageActivityReason))]
    [NotifyPropertyChangedFor(nameof(UpdateSelectedDisabledReason))]
    [NotifyPropertyChangedFor(nameof(RecoveryActionDisabledReason))]
    [NotifyPropertyChangedFor(nameof(RecoveryCompletion))]
    [NotifyPropertyChangedFor(nameof(ShowResumeUpdates))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(RetryPreparationCommand))]
    [NotifyCanExecuteChangedFor(nameof(UpdateSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResolveInterruptionCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReviewInterruptionCommand))]
    [NotifyCanExecuteChangedFor(nameof(DismissWarningCommand))]
    private bool _isCheckingInterruption;

    public bool BlocksPackageChanges => IsUpdating || HasInterruptedUpdate || IsCheckingInterruption || _reservedExternalChange is not null;
    internal bool CanCloseWithoutWaiting => _operation?.Control.State == WinGetControlState.NeedsDecision && _interruptionStore is not null;
    internal bool CanCancelQueueForClose => IsUpdating && CanCancelUpdate();
    internal bool CanForceForClose => CanForceUpdate();

    private void PrepareBatchPanel(int total)
    {
        QueueTotal = total;
        QueueProcessed = QueueSucceeded = QueueFailed = QueueInconclusive = 0;
        BatchTotal = total;
        BatchSucceeded = BatchFailed = BatchCancelled = BatchInconclusive = BatchNotStarted = 0;
        RemainingUpdates = total;
        BatchSummary = ResumeReview = string.Empty;
        ResumeDifferences = [];
        OperationTitle = OperationResult = OperationLastMessage = string.Empty;
        OperationElapsed = "00:00";
        OperationStalled = OperationInterrupted = false;
        OperationStatus = LocalizationService.Source("UpdateOperation.Waiting");
        OperationIndeterminate = true;
        OperationPercent = 0;
        OperationPercentage = string.Empty;
        ProgressPercentText = string.Empty;
        SetDownloadProgress(false, null);
        ShowActiveProgress = true;
        HasOperation = true;
    }

    private UpdateOperation StartOperation(UpdateItemRow row, int position, int total)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var operation = new UpdateOperation(new WinGetProcessControl
        {
            ChooseInstallLocation = ChooseUpdateLocation ?? ((package, token) =>
                dispatcher.InvokeAsync(() => SelectInstallLocation(package), DispatcherPriority.Normal, token).Task),
            ConfirmBattleNetLocation = (package, installation, token) =>
                dispatcher.InvokeAsync(() => ConfirmBattleNetLocation(package, installation, token),
                    DispatcherPriority.Normal, token).Task,
        });
        _operation = operation;
        RemainingUpdates = total - position;
        CurrentOperation = OperationTitle = LocalizationService.Source("UpdateOperation.QueuePosition", row.Name, position, total);
        OperationStatus = LocalizationService.Source("UpdateOperation.Waiting");
        OperationElapsed = "00:00";
        _elapsedSeconds = 0;
        OperationLastMessage = string.Empty;
        OperationResult = string.Empty;
        OperationStalled = OperationInterrupted = false;
        OperationIndeterminate = true;
        OperationPercent = 0;
        OperationPercentage = string.Empty;
        ProgressPercentText = string.Empty;
        SetDownloadProgress(false, null);
        HasOperation = true;
        ShowActiveProgress = true;
        RefreshOperationActions();
        StartProgressTimer();
        return operation;
    }

    private void StartProgressTimer()
    {
        _operationTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background,
            (_, _) =>
            {
                if (IsScanning)
                {
                    var seconds = (long)Stopwatch.GetElapsedTime(_scanStarted).TotalSeconds;
                    if (seconds == _elapsedSeconds) return;
                    _elapsedSeconds = seconds;
                    ScanElapsed = FormatClock(seconds);
                }
                else UpdateOperationPanel();
            }, Dispatcher.CurrentDispatcher);
        _operationTimer.Start();
    }

    // Clock text for elapsed time and ETA: MM:SS below one hour, HH:MM:SS above it.
    internal static string FormatClock(double seconds)
    {
        var total = (long)Math.Ceiling(Math.Max(0, seconds));
        return total >= 3600 ? $"{total / 3600:00}:{total / 60 % 60:00}:{total % 60:00}" : $"{total / 60:00}:{total % 60:00}";
    }

    private void UpdateOperationPanel()
    {
        if (_operation is not { } operation) return;
        var (lines, message, activity, phase, sample, installPercent, phaseStarted, unmeasuredSize) = operation.Output.Drain();
        foreach (var line in lines) AppendLogOnUi(line);
        if (message is not null) OperationLastMessage = message;

        var seconds = (long)operation.Clock.Elapsed.TotalSeconds;
        if (seconds != _elapsedSeconds)
        {
            _elapsedSeconds = seconds;
            OperationElapsed = FormatClock(seconds);
        }
        var state = operation.Control.State;
        ShowActiveProgress = IsUpdating && (operation.IsConfirming ||
            state is WinGetControlState.Waiting or WinGetControlState.Running or WinGetControlState.Cancelling);
        var activePhase = operation.IsConfirming ? "UpdateOperation.Confirming"
            : phase == "UpdateOperation.Waiting" && state == WinGetControlState.Running
                ? "UpdateOperation.Progress.Processing" : phase;
        var downloading = !IsCancelRequested && ShowActiveProgress && activePhase == "UpdateOperation.Downloading";
        SetDownloadProgress(downloading, downloading ? sample : null, phaseStarted, unmeasuredSize);
        if (!downloading && !IsCancelRequested && ShowActiveProgress && activePhase == "UpdateOperation.Installing" && installPercent is { } ip)
        {
            OperationIndeterminate = false;
            OperationPercent = ip;
            OperationPercentage = LocalizationService.Source("UpdateOperation.Progress.ExactPercentage", Math.Floor(ip));
        }
        else
        {
            OperationIndeterminate = true;
            OperationPercent = 0;
            OperationPercentage = string.Empty;
        }
        ProgressPercentText = ShowDownloadProgress ? DownloadPercentage : OperationPercentage;
        if (IsCancelRequested)
        {
            OperationStatus = LocalizationService.Source("UpdateOperation.QueueStopping");
        }
        else if (ShowActiveProgress)
        {
            OperationStatus = LocalizationService.Source(activePhase);
        }
        var inactivitySeconds = Math.Clamp(_settings?.Settings.WinGetInactivitySeconds ?? 120, 1, 600);
        OperationStalled = state is WinGetControlState.Waiting or WinGetControlState.Running &&
            Stopwatch.GetElapsedTime(activity) >= TimeSpan.FromSeconds(inactivitySeconds);
        RefreshOperationActions();
    }

    private readonly record struct DownloadPresentation(string Size, string Rate, string Eta);

    private void SetDownloadProgress(bool visible, WinGetDownloadSample? sample, long phaseStarted = 0, bool unmeasuredSize = false)
    {
        var presentation = BuildDownloadPresentation(visible, sample, phaseStarted, unmeasuredSize);
        if (visible == ShowDownloadProgress && sample == _displayedDownload && presentation == _downloadPresentation) return;
        _displayedDownload = sample;
        _downloadPresentation = presentation;
        DownloadIndeterminate = sample is null;
        DownloadPercent = sample?.Percent ?? 0;
        DownloadPercentage = sample is { } current
            ? LocalizationService.Source("UpdateOperation.Progress.ExactPercentage", Math.Floor(current.Percent))
            : string.Empty;
        DownloadSize = presentation.Size;
        DownloadRate = presentation.Rate;
        DownloadEta = presentation.Eta;
        ShowDownloadProgress = visible;
    }

    // Only values WinGet actually reported (or a smoothed estimate from those samples) reach the card.
    private static DownloadPresentation BuildDownloadPresentation(bool visible, WinGetDownloadSample? sample,
        long phaseStarted, bool unmeasuredSize)
    {
        if (!visible) return new(string.Empty, string.Empty, string.Empty);
        var size = sample is { HasSizes: true } sized ? FormatDownloadAmount(sized.Downloaded, sized.Total) : string.Empty;
        if (sample is { Percent: >= 100 }) return new(size, string.Empty, string.Empty);
        var measuring = sample is { } current
            ? current.IsMeasuringEta
            : !unmeasuredSize && phaseStarted != 0 && Stopwatch.GetElapsedTime(phaseStarted) <= TimeSpan.FromSeconds(5);
        var placeholder = LocalizationService.Source(measuring
            ? "UpdateOperation.Progress.EtaCalculating" : "UpdateOperation.Progress.EtaUnavailable");
        var rate = sample is { BytesPerSecond: { } bytes } && bytes > 0 ? FormatDownloadRate(bytes) : placeholder;
        var eta = sample?.RemainingSeconds is double remaining ? FormatClock(remaining) : placeholder;
        return new(size, rate, eta);
    }

    private static string FormatDownloadRate(double bytesPerSecond) =>
        StorageSize.FormatRate((decimal)bytesPerSecond, LocalizationService.SourceCulture, 1);

    // WinGet input is interpreted as binary by its parser; the resulting bytes are displayed in decimal units.
    internal static string FormatDownloadAmount(double downloaded, double total) =>
        StorageSize.FormatPair((decimal)downloaded, (decimal)total, LocalizationService.SourceCulture);

    private async Task<(ProcessRunResult Result, string? InstalledVersion, WinGetAttemptDecision Decision, bool HistoryHandled)> RunControlledItemAsync(
        IControlledWinGetService controlled, UpdateItemRow row, UpdateOperation operation,
        IReadOnlyList<WinGetPackage> pending, WinGetInterruptionStore.BatchLease? batch, CancellationToken token)
    {
        var package = row.Package;
        WinGetInterruptionStore.Receipt? receipt = null;
        var launchRequested = false;
        var historyHandled = false;
        ProcessRunResult result;
        string? installed = null;
        try
        {
            token.ThrowIfCancellationRequested();
            var refusal = await controlled.PrepareUpgradeAsync(package, operation.Control, token);
            token.ThrowIfCancellationRequested();
            if (refusal is not null)
                return (refusal, null, WinGetAttemptDecision.Evaluate(refusal, null, package.AvailableVersion, verifyInventory: true), false);
            if (operation.Control.PreflightNote is { } preflightNote)
            {
                AppendLog(preflightNote);
                operation.Control.PreflightNote = null;
            }
            if (_interruptionStore is not null && batch is not null)
            {
                receipt = await Task.Run(() => _interruptionStore.BeginPrepared(package, batch));
                operation.ReceiptId = receipt.OperationId;
                receipt.Bind(operation.Control);
                try { await Task.Run(() => _interruptionStore.SaveSuspendedQueue(receipt, pending.ToArray())); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { AppendLog(L("UpdateOperation.SuspendedQueueNotSaved")); }
            }
            token.ThrowIfCancellationRequested();
            launchRequested = true;
            result = await controlled.UpgradeControlledAsync(package, operation.Output.Write, operation.Control, token);
            operation.Control.State = WinGetControlState.Finished;
            if (!result.StartFailed && !(result.Interrupted && operation.Control.BatchStopRequested) && !operation.Control.DetachRequested)
            {
                operation.IsConfirming = true;
                UpdateOperationPanel();
                installed = await ConfirmInstalledVersionAsync(controlled, package, result, token);
            }
        }
        catch (OperationCanceledException) when (!launchRequested && token.IsCancellationRequested)
        {
            result = new() { StartFailed = true, Cancelled = true, HasExitCode = false };
        }
        catch (Exception ex)
        {
            result = new() { StartFailed = !launchRequested, Interrupted = launchRequested, HasExitCode = false, StartError = ex.Message };
        }

        operation.Control.State = WinGetControlState.Finished;
        var decision = WinGetAttemptDecision.Evaluate(result, installed, package.AvailableVersion, verifyInventory: true,
            identityPersisted: _interruptionStore is null || operation.Control.IdentityPersisted,
            cancelledWhileVerifying: !result.StartFailed && token.IsCancellationRequested && result.Observation.IsConclusive,
            inventoryBaseline: operation.Control.InventoryBaseline);
        var noLaunch = WinGetAttemptDecision.ProvesNoLaunch(result, operation.Control);
        if (result.StartFailed && !noLaunch) decision = decision.WithUnresolvedReceipt();
        var identityHealthy = operation.Control.IdentityPersisted && operation.Control.IdentityPersistenceError is null;
        if (operation.Control.IdentityPersistenceError is { } identityError)
        {
            AppendLog(LocalizationService.Source("UpdateOperation.ReceiptError", identityError));
            decision = decision.WithUnresolvedReceipt();
        }

        if (receipt is not null)
        {
            using var lease = receipt;
            try
            {
                if (noLaunch) await Task.Run(receipt.MarkNotStarted);
                else
                {
                    if (decision.CanAdvance)
                        decision = await Task.Run(() => decision.RevalidateRelease(operation.Control));
                    await RecordOutcomeAsync();
                }

                if (!decision.KeepReceipt && (decision.Status == WinGetAttemptStatus.Succeeded || decision.IsClosedUnconfirmed))
                {
                    historyHandled = true;
                    var confirmed = decision.Status == WinGetAttemptStatus.Succeeded;
                    // A closed but unconfirmed install is kept in the history as inconclusive for later manual review.
                    if (!await RecordHistoryAsync(row, result, confirmed ? UpdateRowStatus.Success : UpdateRowStatus.Interrupted,
                            confirmed ? LocalizationService.Source("UpdateOperation.VerifiedVersion", installed)
                                : UnconfirmedVersionMessage(decision, package.AvailableVersion, installed),
                            installed))
                    {
                        decision = decision.WithUnresolvedReceipt(WinGetPendingReason.HistoryUnavailable);
                        await RecordOutcomeAsync();
                    }
                }
                if (!noLaunch && decision.CanAdvance)
                {
                    decision = await Task.Run(() => decision.RevalidateRelease(operation.Control));
                    if (decision.KeepReceipt) await RecordOutcomeAsync();
                }
                if (operation.ReceiptId is { } id && (!decision.KeepReceipt || operation.Control.BatchStopRequested))
                {
                    try
                    {
                        if (operation.Control.BatchStopRequested) await Task.Run(() => _interruptionStore!.DiscardQueueCheckpoint(id));
                        else await Task.Run(() => _interruptionStore!.MarkSuspendedQueueReviewed(receipt));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { AppendLog(L("UpdateOperation.SuspendedQueueUnavailable")); }
                }
                if (!decision.KeepReceipt) await Task.Run(receipt.ClearOwned);

                Task RecordOutcomeAsync() => Task.Run(() => receipt.RecordOutcome(result, decision.PendingReason,
                    certifyCompletion: identityHealthy && operation.Control.IdentityPersistenceError is null &&
                        !token.IsCancellationRequested && decision.PendingReason != WinGetPendingReason.Active,
                    inventoryChangeVerified: operation.Control.InventoryBaseline == WinGetInventoryBaseline.TargetAbsent &&
                        result is { HasExitCode: true, ExitCode: 0, Interrupted: false, Cancelled: false } &&
                        string.Equals(installed, package.AvailableVersion, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppendLog(LocalizationService.Source("UpdateOperation.ReceiptError", ex.Message));
                decision = decision.WithUnresolvedReceipt();
            }
        }

        var persisted = _interruptionStore?.HasReceipt == true;
        if (persisted) decision = decision.WithUnresolvedReceipt();
        _unpersistedInterruption = decision.KeepReceipt && !persisted;
        HasInterruptedUpdate = decision.KeepReceipt;
        if (HasInterruptedUpdate)
        {
            if (decision.PendingReason == WinGetPendingReason.Active)
                RecoveryHeading = new("UpdateOperation.RecoveryHeadingRunning");
            else if (decision.Status == WinGetAttemptStatus.Failed)
                RecoveryHeading = new("UpdateOperation.RecoveryHeadingFailed");
            InterruptionTarget = receipt is null ? string.Empty : RecoveryTarget(package.Name, package.Id);
            InterruptionDetails = string.Empty;
            SetInterruptionNote(WinGetAttemptDecision.RecoveryNote(decision.PendingReason));
        }
        return (result, installed, decision, historyHandled);
    }

    /// <summary>Pausas entre as reconsultas automáticas do inventário após WinGet encerrar com código 0 (3 leituras no total).</summary>
    internal IReadOnlyList<TimeSpan> ConfirmationDelays { get; set; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)];

    // WinGet's inventory can lag the installer. One sequential, bounded series of reads; it ends at the first match, at the
    // last read, or on cancellation, and nothing else (refresh, timers) can restart it.
    private async Task<string?> ConfirmInstalledVersionAsync(IControlledWinGetService service, WinGetPackage package,
        ProcessRunResult result, CancellationToken token)
    {
        var installed = await ReadVersionAsync(service, package);
        if (result.ExitCode != 0 || !result.HasExitCode) return installed;
        foreach (var delay in ConfirmationDelays)
        {
            if (string.Equals(installed, package.AvailableVersion, StringComparison.OrdinalIgnoreCase)) break;
            try { await Task.Delay(delay, token); }
            catch (OperationCanceledException) { break; }
            installed = await ReadVersionAsync(service, package) ?? installed;
        }
        return installed;
    }

    private async Task<string?> ReadVersionAsync(IControlledWinGetService service, WinGetPackage package, bool forReview = false)
    {
        try { return forReview ? await service.ReadReviewVersionAsync(package) : await service.ReadInstalledVersionAsync(package); }
        catch (Exception ex)
        {
            AppendLog(LocalizationService.Source("UpdateOperation.InventoryError", ex.Message));
            return null;
        }
    }

    private void FinishOperation(UpdateRowStatus status, string message)
    {
        if (_operation is { } operation)
        {
            operation.IsConfirming = false;
            operation.Control.State = WinGetControlState.Finished;
        }
        UpdateOperationPanel();
        OperationInterrupted = status == UpdateRowStatus.Interrupted || status == UpdateRowStatus.Cancelled && HasInterruptedUpdate;
        if (!IsCancelRequested) OperationStatus = LocalizationService.Source(HasInterruptedUpdate &&
            InterruptionNote == L("UpdateOperation.RecoveryInstallerRestart") ? "UpdateOperation.RestartPending" : status switch
        {
            UpdateRowStatus.Success => "UpdateOperation.Completed",
            UpdateRowStatus.SuccessRebootRequired => "Message.SuccessRestartPending",
            UpdateRowStatus.Cancelled => OperationInterrupted ? "UpdateOperation.Interrupted" : "UpdateOperation.Cancelled",
            UpdateRowStatus.Interrupted => "UpdateOperation.Interrupted",
            _ => "UpdateOperation.Failed",
        });
        OperationResult = message;
        EndOperationMonitoring();
    }

    private void EndOperationMonitoring()
    {
        _operationTimer?.Stop();
        _operation = null;
        OperationStalled = false;
        ShowActiveProgress = false;
        OperationIndeterminate = true;
        OperationPercent = 0;
        OperationPercentage = string.Empty;
        ProgressPercentText = string.Empty;
        SetDownloadProgress(false, null);
        RefreshOperationActions();
    }

    private void RefreshOperationActions()
    {
        var showForce = _operation?.Control.State == WinGetControlState.NeedsDecision;
        if (ShowForce != showForce)
        {
            ShowForce = showForce;
            ForceUpdateCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanForceUpdate() => _operation?.Control.State == WinGetControlState.NeedsDecision;

    [RelayCommand(CanExecute = nameof(CanForceUpdate))]
    private void ForceUpdate() => ConfirmForce(Application.Current?.MainWindow);

    internal bool ConfirmForce(Window? owner)
    {
        var operation = _operation;
        return operation?.Control.State == WinGetControlState.NeedsDecision &&
            LocalizedDialog.Confirm(owner, LocalizationService.Source("UpdateOperation.Force"),
                LocalizationService.Source("UpdateOperation.ForceWarning"), "UpdateOperation.Force", symbol: "attention") &&
            ReferenceEquals(operation, _operation) && operation.Control.RequestForce();
    }

    internal Task? DetachForClose()
    {
        if (!CanCloseWithoutWaiting || _operation?.Control.RequestDetach() != true) return null;
        var completion = _closeCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CancelUpdate();
        return completion.Task;
    }

    private static string DiagnosticExcerpt(ProcessRunResult result, UpdateRowStatus status)
    {
        if (status is UpdateRowStatus.Success or UpdateRowStatus.SuccessRebootRequired) return string.Empty;
        var excerpt = string.Join(Environment.NewLine, result.Output.Concat(result.Errors).Append(result.StartError ?? string.Empty)
            .Select(WinGetDownloadProgress.StripControls)
            .Where(line => !IsProgressNoise(line) &&
                line != LocalizationService.Source("UpdateOperation.ExternalMayContinue")).TakeLast(6)
            .Select(line => line[..Math.Min(line.Length, 300)]));
        return excerpt.Length == 0 ? string.Empty : Environment.NewLine + excerpt;
    }

    private static string PackageLog(ProcessRunResult result)
    {
        var lines = result.Output.Concat(result.Errors).Append(result.StartError ?? string.Empty)
            .Select(WinGetDownloadProgress.StripControls)
            .Where(line => !IsProgressNoise(line))
            .Select(line => line[..Math.Min(line.Length, 1024)])
            .TakeLast(120).ToArray();
        return lines.Length == 0 ? L("UpdateOperation.NoPackageOutput") : string.Join(Environment.NewLine, lines);
    }

    private string? ConfirmBattleNetLocation(WinGetPackage package, BattleNetInstallation installation, CancellationToken token)
    {
        var title = LocalizationService.Source("UpdateOperation.BattleNetUnknownTitle");
        var message = LocalizationService.Source("UpdateOperation.BattleNetUnknownMessage",
            installation.LauncherVersion, package.AvailableVersion, installation.Location);
        var confirmed = ConfirmUnknownBattleNetUpdate?.Invoke(title, message) ??
            LocalizedDialog.Confirm(Application.Current?.MainWindow, title, message, "UpdateOperation.BattleNetChooseFolder", symbol: "folder+inspect");
        token.ThrowIfCancellationRequested();
        if (!confirmed) return null;

        return ChooseBattleNetUpdateLocation is { } choose
            ? choose(package, installation.Location)
            : SelectInstallLocation(package, installation.Location);
    }

    private static string? SelectInstallLocation(WinGetPackage package, string? suggested = null)
    {
        var key = WinGetInstallerRequirements.IsBattleNet(package)
            ? "UpdateOperation.SelectBattleNetFolder" : "UpdateOperation.SelectInstallFolder";
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = LocalizationService.Current.Format(key, package.Name), Multiselect = false,
        };
        if (suggested is not null) dialog.InitialDirectory = suggested;
        var owner = Application.Current?.MainWindow;
        if (owner is MainWindow mainWindow) mainWindow.RevealForInteraction();
        return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
    }

    private sealed class UpdateOperation(WinGetProcessControl control)
    {
        internal Stopwatch Clock { get; } = Stopwatch.StartNew();
        internal WinGetProcessControl Control { get; } = control;
        internal bool IsConfirming { get; set; }
        internal Guid? ReceiptId { get; set; }
        internal UpdateOutput Output { get; } = new();
    }

    private sealed class UpdateOutput
    {
        private readonly Lock _lock = new();
        private readonly Queue<string> _lines = new();
        private long _activity = Stopwatch.GetTimestamp();
        private long _phaseStarted = Stopwatch.GetTimestamp();
        private string? _latest;
        private string _phase = "UpdateOperation.Waiting";
        private double? _installPercent;
        private bool _unmeasuredSize;
        private readonly WinGetDownloadProgress _download = new();
        internal string Phase { get { lock (_lock) return _phase; } }

        internal void Write(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (_lock)
            {
                var raw = line;
                line = WinGetDownloadProgress.StripControls(line);
                _activity = Stopwatch.GetTimestamp();
                if (_phase == "UpdateOperation.Downloading")
                {
                    var observation = _download.ObserveProgress(raw, line, _activity);
                    if (observation == WinGetProgressObservation.Measured)
                    {
                        _unmeasuredSize = false;
                        return;
                    }
                    if (observation == WinGetProgressObservation.UnmeasuredSize)
                    {
                        _unmeasuredSize = true;
                        return;
                    }
                    if (observation == WinGetProgressObservation.Indeterminate) return;
                }
                else if (_phase == "UpdateOperation.Installing")
                {
                    if (WinGetDownloadProgress.IsByteProgress(line)) return;
                    if (WinGetDownloadProgress.TryReadInstallProgress(raw, line, out var installPercent))
                    {
                        _installPercent = installPercent;
                        return;
                    }
                }

                if (WinGetDownloadProgress.IsTransientFrame(line)) return;
                _latest = line;
                if (_lines.Count == 80) _lines.Dequeue();
                _lines.Enqueue(line);
                if (WinGetDownloadProgress.FindUpdatePhase(line) is { } phase)
                {
                    // A child installer's own URL activity is not the WinGet transfer.
                    // The CLI can begin another transfer after reporting installer completion.
                    if (_phase == "UpdateOperation.Installing" && phase == "UpdateOperation.Downloading") return;
                    _phase = phase;
                    _phaseStarted = _activity;
                    _installPercent = null;
                    _unmeasuredSize = false;
                    _download.Reset();
                }
            }
        }

        internal (string[] Lines, string? Latest, long Activity, string Phase, WinGetDownloadSample? Sample,
            double? InstallPercent, long PhaseStarted, bool UnmeasuredSize) Drain()
        {
            lock (_lock)
            {
                var now = Stopwatch.GetTimestamp();
                var snapshot = (_lines.Count == 0 ? [] : _lines.ToArray(), _latest, _activity, _phase,
                    _download.Read(now), _installPercent, _phaseStarted, _unmeasuredSize);
                _lines.Clear();
                return snapshot;
            }
        }

    }
}

internal enum UpdateQueueOutcome { Completed, Stopped, Failed, Uncertain }
