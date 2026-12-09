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

    /// <summary>
    /// Reconciliação automática: enquanto houver recibo, re-observa o processo registrado a cada
    /// 5 segundos e libera o bloqueio sozinho quando o processo encerrar — nunca dependendo de a
    /// pessoa clicar em "Verificar conclusão agora".
    /// </summary>
    private void EnsureInterruptionPolling()
    {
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
        if (!HasInterruptedUpdate || IsUpdating || IsCheckingInterruption || UninstallRunning || MaintenanceRunning || IsScanning) return;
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

    internal UpdatesViewModel(IWinGetService winGet, IHistoryService history, ISettingsService settings, WinGetInterruptionStore store)
        : this(winGet, history)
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
    private bool _showDownloadProgress;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnmeasuredProgress))]
    private bool _showActiveProgress;
    public bool ShowUnmeasuredProgress => ShowActiveProgress && !ShowDownloadProgress;
    [ObservableProperty] private bool _operationIndeterminate = true;
    [ObservableProperty] private double _operationPercent;
    [ObservableProperty] private string _operationPercentage = string.Empty;
    [ObservableProperty] private bool _downloadIndeterminate = true;
    [ObservableProperty] private double _downloadPercent;
    [ObservableProperty] private string _downloadPercentage = string.Empty;
    [ObservableProperty] private string _downloadSize = string.Empty;
    [ObservableProperty] private string _downloadRate = string.Empty;
    [ObservableProperty] private string _downloadEta = string.Empty;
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
    public string QueueProgressText => LocalizationService.Source("UpdateOperation.Progress.Queue", QueueProcessed, QueueTotal, QueueSucceeded);

    private long _scanStarted;
    private long _elapsedSeconds;
    private WinGetDownloadSample? _displayedDownload;
    private static readonly string[] TransferUnits = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];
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
        QueueProcessed = QueueSucceeded = 0;
        RemainingUpdates = total;
        BatchSummary = ResumeReview = string.Empty;
        ResumeDifferences = [];
        OperationTitle = OperationResult = OperationLastMessage = string.Empty;
        OperationElapsed = "00:00:00";
        OperationStalled = OperationInterrupted = false;
        OperationStatus = LocalizationService.Source("UpdateOperation.Waiting");
        OperationIndeterminate = true;
        OperationPercent = 0;
        OperationPercentage = string.Empty;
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
        OperationElapsed = "00:00:00";
        _elapsedSeconds = 0;
        OperationLastMessage = string.Empty;
        OperationResult = string.Empty;
        OperationStalled = OperationInterrupted = false;
        OperationIndeterminate = true;
        OperationPercent = 0;
        OperationPercentage = string.Empty;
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
                    ScanElapsed = FormatElapsed(seconds);
                }
                else UpdateOperationPanel();
            }, Dispatcher.CurrentDispatcher);
        _operationTimer.Start();
    }

    private static string FormatElapsed(long seconds) => $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";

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
            OperationElapsed = FormatElapsed(seconds);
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

    private void SetDownloadProgress(bool visible, WinGetDownloadSample? sample, long phaseStarted = 0, bool unmeasuredSize = false)
    {
        var eta = ComputeDownloadEta(visible, sample, phaseStarted, unmeasuredSize);
        if (visible == ShowDownloadProgress && sample == _displayedDownload && eta == DownloadEta) return;
        _displayedDownload = sample;
        DownloadIndeterminate = sample is null;
        DownloadPercent = sample?.Percent ?? 0;
        DownloadPercentage = sample is not { } current ? string.Empty
            : LocalizationService.Source(current.HasSizes ? "UpdateOperation.DownloadPercentage" : "UpdateOperation.Progress.ExactPercentage",
                Math.Floor(DownloadPercent));
        DownloadSize = sample is { HasSizes: true } progress
            ? LocalizationService.Source("UpdateOperation.Progress.DownloadAmount", FormatTransferSize(progress.Downloaded), FormatTransferSize(progress.Total))
            : string.Empty;
        DownloadRate = sample is { HasSizes: true, Percent: < 100, BytesPerSecond: { } rate }
            ? LocalizationService.Source("UpdateOperation.Progress.DownloadRate", FormatDownloadRate(rate)) : string.Empty;
        DownloadEta = eta;
        ShowDownloadProgress = visible;
    }

    private static string ComputeDownloadEta(bool visible, WinGetDownloadSample? sample, long phaseStarted, bool unmeasuredSize)
    {
        if (!visible || sample is { Percent: >= 100 }) return string.Empty;
        if (sample?.RemainingSeconds is double seconds && seconds is > 0 and <= 86_400)
        {
            var rounded = (long)Math.Ceiling(seconds);
            var formatted = rounded < 60 ? $"{rounded} s"
                : rounded < 3600 ? (rounded % 60 == 0 ? $"{rounded / 60} min" : $"{rounded / 60} min {rounded % 60:00} s")
                : $"{rounded / 3600} h {rounded / 60 % 60:00} min";
            return LocalizationService.Source("UpdateOperation.Progress.DownloadEta", formatted);
        }
        if (!unmeasuredSize && (sample is { IsMeasuringEta: true } ||
            sample is null && phaseStarted != 0 && Stopwatch.GetElapsedTime(phaseStarted) <= TimeSpan.FromSeconds(5)))
        {
            return LocalizationService.Source("UpdateOperation.Progress.EtaCalculating");
        }
        return LocalizationService.Source("UpdateOperation.Progress.EtaUnavailable");
    }

    private static string FormatDownloadRate(double bytesPerSecond)
    {
        if (bytesPerSecond < StorageSize.Kilobyte)
        {
            var kb = Math.Max(0.01m, decimal.Round((decimal)(bytesPerSecond / StorageSize.Kilobyte), 2));
            return $"{kb.ToString("0.##", LocalizationService.SourceCulture)} KB";
        }
        return StorageSize.Format((decimal)bytesPerSecond, LocalizationService.SourceCulture);
    }

    private static string FormatTransferSize(double bytes)
    {
        var unit = 0;
        while (bytes >= 1024 && unit < TransferUnits.Length - 1)
        {
            bytes /= 1024;
            unit++;
        }
        return string.Format(LocalizationService.SourceCulture, "{0:0.##} {1}", bytes, TransferUnits[unit]);
    }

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
                installed = await ReadVersionAsync(controlled, package);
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
            cancelledWhileVerifying: !result.StartFailed && token.IsCancellationRequested && result.Observation.IsConclusive);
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
                else await Task.Run(() => receipt.RecordOutcome(result, decision.PendingReason,
                    certifyCompletion: identityHealthy && !token.IsCancellationRequested));

                if (!decision.KeepReceipt && decision.Status == WinGetAttemptStatus.Succeeded)
                {
                    historyHandled = true;
                    if (!await RecordHistoryAsync(row, result, UpdateRowStatus.Success,
                            LocalizationService.Source("UpdateOperation.VerifiedVersion", installed), installed))
                    {
                        decision = decision.WithUnresolvedReceipt(WinGetPendingReason.HistoryUnavailable);
                        await Task.Run(() => receipt.RecordOutcome(result, decision.PendingReason,
                            certifyCompletion: identityHealthy && !token.IsCancellationRequested));
                    }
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
                LocalizationService.Source("UpdateOperation.ForceWarning"), "UpdateOperation.Force") &&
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
            LocalizedDialog.Confirm(Application.Current?.MainWindow, title, message, "UpdateOperation.BattleNetChooseFolder");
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
