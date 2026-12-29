using WinCoreManager.Localization;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Notifications;

namespace WinCoreManager.ViewModels;

public partial class MaintenanceViewModel : ViewModelBase, IModuleActivitySource
{
    public WindowsEventsViewModel WindowsEvents { get; }

    internal bool DiskHealthRequested { get; set; }

    // Só as linhas visíveis são criadas na tela (lista virtualizada); o limite apenas contém a memória da sessão.
    internal const int MaxLogLines = 20_000;
    private static readonly TimeSpan QuietAfter = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan UiDrainInterval = TimeSpan.FromMilliseconds(150);

    private readonly MaintenanceService _maintenance;
    private readonly Services.Sounds.ISoundService? _sounds;
    internal IOperationNotificationService? Notifications { get; set; }
    private readonly Dispatcher _dispatcher;
    private readonly SynchronizationContext _ui;
    private CancellationTokenSource? _cts;
    private string? _selectedDrive;

    public MaintenanceViewModel(MaintenanceService maintenance, Services.Sounds.ISoundService? sounds = null)
        : this(maintenance, new WindowsEventsViewModel(), sounds) { }

    internal MaintenanceViewModel(MaintenanceService maintenance, WindowsEventsViewModel windowsEvents,
        Services.Sounds.ISoundService? sounds = null)
    {
        WindowsEvents = windowsEvents;
        WindowsEvents.Sounds = sounds;
        Title = LocalizationService.Source("Message.Maintenance");
        _maintenance = maintenance;
        _sounds = sounds;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _ui = new DispatcherSynchronizationContext(_dispatcher);

        foreach (var drive in MaintenanceService.GetFixedDriveLetters())
        {
            FixedDrives.Add(drive);
        }

        _selectedDrive = FixedDrives.Contains("C") ? "C" : FixedDrives.FirstOrDefault();
        WmiCheckTool = MaintenanceService.Tools.Single(tool => tool.Key == MaintenanceService.WmiVerifyRepositoryKey);
        Cards = MaintenanceService.Tools
            .Where(tool => tool.Key is not (MaintenanceService.WmiVerifyRepositoryKey or MaintenanceService.DismRestoreHealthLocalKey))
            .ToDictionary(tool => tool.Key, tool => new MaintenanceCard(tool));
    }

    private Action? _openNetworkDiagnosticsRequested;

    internal Action? OpenNetworkDiagnosticsRequested
    {
        get => _openNetworkDiagnosticsRequested;
        set
        {
            _openNetworkDiagnosticsRequested = value;
            OnPropertyChanged(nameof(HasNetworkDiagnosticsShortcut));
            OpenNetworkDiagnosticsCommand.NotifyCanExecuteChanged();
        }
    }

    public bool HasNetworkDiagnosticsShortcut => OpenNetworkDiagnosticsRequested is not null;

    [RelayCommand(CanExecute = nameof(HasNetworkDiagnosticsShortcut))]
    private void OpenNetworkDiagnostics() => OpenNetworkDiagnosticsRequested?.Invoke();

    internal Func<string?, Services.Hardware.DiskHealthState?>? DriveHealthLookup { get; set; }

    public Func<MaintenanceConfirmationRequest, Task<bool>>? ConfirmHandler { get; set; }

    /// <summary>
    /// Confirmação exibida antes de encerrar manualmente um reparo (SFC Scannow / DISM RestoreHealth).
    /// Recebe (título, mensagem) e devolve se a pessoa confirmou a interrupção.
    /// </summary>
    public Func<string, string, Task<bool>>? CancelConfirmHandler { get; set; }

    public IReadOnlyList<MaintenanceToolDef> Tools => MaintenanceService.Tools;

    public MaintenanceToolDef WmiCheckTool { get; }

    /// <summary>One card per tool, keyed by tool key; each keeps the state of its last run in this session.</summary>
    public IReadOnlyDictionary<string, MaintenanceCard> Cards { get; }

    public ObservableCollection<string> FixedDrives { get; } = new();

    public ObservableCollection<MaintenanceLogLine> LogLines { get; } = new();

    public bool IsElevatedSession => MaintenanceService.IsCurrentProcessElevated();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunToolCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunDismLocalCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunFullRepairCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenNativeToolCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartAdvancedStartupCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(ShowCancelButton))]
    [NotifyPropertyChangedFor(nameof(IsCheckingWmi))]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool _isCancelRequested;

    /// <summary>Barra de progresso: percentual real reportado pela ferramenta, quando existir.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressIndeterminate))]
    [NotifyPropertyChangedFor(nameof(ProgressPercentText))]
    private bool _progressDeterminate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressPercentText))]
    private int _progressValue;

    public bool ProgressIndeterminate => !ProgressDeterminate;
    public string ProgressPercentText => ProgressDeterminate
        ? LocalizationService.Source("UpdateOperation.Progress.ExactPercentage", ProgressValue)
        : string.Empty;

    [ObservableProperty]
    private bool _isCompoundOperation;

    [ObservableProperty]
    private string _compoundStepLabelText = string.Empty;

    [ObservableProperty]
    private string _compoundStepToolName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCompoundCompletedCount))]
    private string _compoundCompletedCountText = string.Empty;

    public bool HasCompoundCompletedCount => CompoundCompletedCountText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompoundProgressIndeterminate))]
    [NotifyPropertyChangedFor(nameof(CompoundPercentText))]
    private bool _compoundProgressDeterminate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompoundPercentText))]
    private int _compoundProgressValue;

    public bool CompoundProgressIndeterminate => !CompoundProgressDeterminate;
    public string CompoundPercentText => CompoundProgressDeterminate
        ? LocalizationService.Source("UpdateOperation.Progress.ExactPercentage", CompoundProgressValue)
        : string.Empty;

    [ObservableProperty]
    private bool _isAwaitingAuthorization;

    [ObservableProperty]
    private string _operationStateText = string.Empty;

    [ObservableProperty]
    private string _operationPhaseText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRemainingTime))]
    private string _remainingTimeText = string.Empty;

    public bool HasRemainingTime => RemainingTimeText.Length > 0;
    public bool ShowCancelButton => IsRunning && !ObservingNativeTool;

    /// <summary>Atividade real do SFC no CBS.log desta execução (linhas [SR] com carimbo posterior ao início).</summary>
    [ObservableProperty]
    private bool _hasCbsActivity;

    /// <summary>Linha ao vivo do cartão de progresso: tempo decorrido ou espera do cancelamento.</summary>
    [ObservableProperty]
    private string _operationDetail = string.Empty;

    [ObservableProperty]
    private string _lastActivityText = string.Empty;

    /// <summary>When the last finished run ended and how long it took; empty when nothing actually ran.</summary>
    [ObservableProperty]
    private string _lastRunTiming = string.Empty;

    [ObservableProperty]
    private bool _isLogExpanded;

    [ObservableProperty]
    private string _logTrimmedNotice = string.Empty;

    [ObservableProperty]
    private string _dismStepSymbol = "queued";

    [ObservableProperty]
    private string _sfcStepSymbol = "queued";

    private long _runStartedAt;
    private long _lastOutputAt;
    private int _droppedLines;
    private int _droppedPending;

    private readonly Stopwatch _clock = new();
    private readonly object _pendingLock = new();
    private readonly Queue<MaintenanceLogLine> _pendingLogs = new();
    private DispatcherTimer? _ticker;
    private bool _terminatesOnCancel;
    private bool _confirmsTermination;
    private bool _cancelPromptRunning;
    private MaintenanceToolDef? _runningTool;
    private string _terminationTitle = string.Empty;
    private CbsProgressMonitor? _cbsMonitor;
    private bool _repairPhaseAnnounced;
    private int _lastPercent = -1;
    private int _compoundStepIndex;
    private int? _pendingPercent;
    private string? _pendingPhaseText;
    private double? _pendingEtaSeconds;
    private DateTime? _pendingActivityTime;
    private bool _pendingCbsActivity;
    private bool _pendingRepairPhase;
    private long _lastDrainTimestamp;
    private int _uiDrainScheduled;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunToolCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunDismLocalCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunFullRepairCommand))]
    [NotifyPropertyChangedFor(nameof(PackageOperationDisabledReason))]
    private bool _applicationUpdateRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunToolCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunDismLocalCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunFullRepairCommand))]
    [NotifyPropertyChangedFor(nameof(PackageOperationDisabledReason))]
    private bool _applicationUninstallRunning;

    [ObservableProperty]
    private bool _packageConflictRunning;

    [ObservableProperty]
    private string _currentOperation = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPresentation))]
    private string _statusText = LocalizationService.Source("Message.NoMaintenanceOperationInProgress");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPresentation))]
    private LocalizedMessages? _statusDiagnostic;

    public object StatusPresentation => (object?)StatusDiagnostic ?? StatusText;

    partial void OnStatusTextChanged(string value) => StatusDiagnostic = null;

    /// <summary>Reparos, verificações e diagnósticos supervisionados. Espera por autorização fica estática.</summary>
    private readonly ModuleActivityRun _activity = new(ModuleIcon.Maintenance);

    public ModuleActivityTracker Activity => _activity.Tracker;

    partial void OnIsRunningChanged(bool value) => SyncActivity();

    partial void OnIsAwaitingAuthorizationChanged(bool value) => SyncActivity();

    partial void OnIsRestartingExplorerChanged(bool value) => SyncActivity();

    partial void OnIsCancelRequestedChanged(bool value)
    {
        if (value) _activity.RequestCancel(); // o ícone segue a operação até ela encerrar de fato
    }

    private void SyncActivity()
    {
        var active = IsRunning || IsRestartingExplorer;
        _activity.Sync(active);
        if (!active) return;
        if (IsRunning && IsAwaitingAuthorization) Activity.Wait();
        else Activity.Begin();
    }

    private void SetDiagnosticStatus()
    {
        var status = SummaryDisplay.Status;
        StatusText = status.Render(LocalizationService.SourceCulture);
        StatusDiagnostic = status;
    }

    internal Func<bool>? PackageChangesBlocked { get; set; }
    internal Func<string?>? PendingPackageChangeHint { get; set; }
    internal Func<string?>? PackageActivityReason { get; set; }
    internal TryReserveOperation? TryReservePackageChange { get; set; }
    internal WindowsServicingGate? ServicingGate { get; set; }
    // A persisted receipt may belong to a delegated process still using DISM, so servicing diagnostics wait for its recovery.
    internal Func<bool>? UncertainPackageChange { get; set; }

    public string? PendingRecoveryNotice => PendingPackageChangeHint?.Invoke();
    public string? PackageOperationDisabledReason => PendingRecoveryNotice ?? PackageActivityReason?.Invoke() ??
        (ApplicationUninstallRunning || ApplicationUpdateRunning || PackageChangesBlocked?.Invoke() == true
            ? LocalizationService.Source("UpdateOperation.PackageConflict") : null) ?? ServicingBusyReason;

    /// <summary>Why an SFC/DISM diagnostic cannot start now; application operations never appear here.</summary>
    public string? ServicingOperationDisabledReason => (UncertainPackageChange?.Invoke() == true
        ? PendingRecoveryNotice ?? LocalizationService.Source("Message.PackageAction.Pending") : null) ?? ServicingBusyReason;

    private string? ServicingBusyReason => ServicingGate?.Owner is { } owner
        ? LocalizationService.Source("Message.Servicing.Busy", owner) : null;

    internal string ActiveToolName => _terminationTitle;
    // Repairs confirm termination because stopping them can leave components half rewritten.
    internal bool RunningRepair => IsRunning && (IsCompoundOperation || _confirmsTermination) && !ObservingNativeTool;
    internal bool RunningServicingDiagnostic => IsRunning && !RunningRepair && _runningTool?.UsesServicingStack == true;

    internal string? ToolDisabledReason(MaintenanceToolDef tool) => tool.SharesPackageChangeResources
        ? PackageOperationDisabledReason : tool.UsesServicingStack ? ServicingOperationDisabledReason : null;

    internal void NotifyPackageChangeState()
    {
        OnPropertyChanged(nameof(PendingRecoveryNotice));
        OnPropertyChanged(nameof(PackageOperationDisabledReason));
        OnPropertyChanged(nameof(ServicingOperationDisabledReason));
        RunToolCommand.NotifyCanExecuteChanged();
        RunDismLocalCommand.NotifyCanExecuteChanged();
        RunFullRepairCommand.NotifyCanExecuteChanged();
    }

    private bool TryReserve(bool conflicts, string target, out PackageChangeReservation? reservation)
    {
        reservation = null;
        if (!conflicts || TryReservePackageChange is null || TryReservePackageChange(PackageChangeKind.Maintenance, target, out reservation)) return true;
        StatusText = PackageOperationDisabledReason ?? LocalizationService.Source(WinGetNative.WindowsInstallerBusy()
            ? "Message.PackageAction.WindowsInstallerBusy" : "Message.Uninstaller.ReservationUnavailable");
        return false;
    }

    private bool TryEnterServicing(bool needed, string owner, out IDisposable? lease)
    {
        lease = null;
        if (!needed || ServicingGate is null || ServicingGate.TryEnter(owner, out lease)) return true;
        StatusText = ServicingBusyReason ?? LocalizationService.Source("Message.Uninstaller.ReservationUnavailable");
        return false;
    }

    [RelayCommand(CanExecute = nameof(CanRunTool))]
    private Task RunToolAsync(MaintenanceToolDef? tool) =>
        tool is null ? Task.CompletedTask : RunToolInternalAsync(tool);

    private async Task RunToolInternalAsync(
        MaintenanceToolDef tool,
        string? driveOverride = null,
        DismLocalSourceSelection? localSource = null,
        MaintenanceConfirmationRequest? customRequest = null,
        string? customDisplayTitle = null,
        string? customCommandArguments = null)
    {
        if (!CanRunTool(tool))
        {
            return;
        }

        var request = customRequest ?? BuildRequest(tool);
        if (!await ConfirmAsync(request).ConfigureAwait(true) || !CanRunTool(tool))
        {
            return;
        }

        // Servicing first: it persists nothing, so a refused package reservation leaves no receipt behind.
        if (!TryEnterServicing(tool.UsesServicingStack, tool.DisplayName, out var servicing)) return;
        using var servicingLease = servicing;
        if (!TryReserve(tool.SharesPackageChangeResources, tool.Key, out var reservation)) return;
        using var packageLease = reservation;
        using var cancellation = new CancellationTokenSource();
        _cts = cancellation;
        var drive = driveOverride ?? (tool.Key == "chkdsk_scan" ? request.SelectedDrive : null);
        var displayTitle = customDisplayTitle ?? (drive is null ? tool.DisplayName : $"{tool.DisplayName} ({drive.ToUpperInvariant()}:)");
        var requiresUac = _maintenance.ExecutorOverride is null && tool.RequiresElevation && !MaintenanceService.IsCurrentProcessElevated();
        var operationStarted = false;
        if (!requiresUac)
        {
            StartSummary(tool.Key, displayTitle);
        }
        else
        {
            Summary = new(tool.Key, displayTitle, new(MaintenanceFinding.Empty), []);
        }
        IsRunning = true;
        PackageConflictRunning = tool.SharesPackageChangeResources;
        var operationId = $"maintenance:{tool.Key}:{Guid.NewGuid():N}";
        MaintenanceDiagnostic? finalDiagnostic = null;
        var playedSound = false;
        var skipNotification = false;

        try
        {
            // Termination requires the existing authorization and targets only the owned process.
            _runningTool = tool;
            _terminationTitle = tool.DisplayName;
            BeginOperation(displayTitle, terminatesOnCancel: tool.UserCancellable, confirmsTermination: tool.ConfirmTermination,
                compound: false, awaitingAuthorization: requiresUac, phaseText: requiresUac ? null : DefaultPhaseText(tool));

            void MarkStarted()
            {
                if (operationStarted) return;
                operationStarted = true;
                IsAwaitingAuthorization = false;
                OperationStateText = LocalizationService.Source("Maintenance.State.Running");
                OperationPhaseText = DefaultPhaseText(tool);
                if (requiresUac)
                {
                    StartSummary(tool.Key, displayTitle);
                    LastActivityText = LocalizationService.Source("Maintenance.WaitingForOutput");
                    StatusText = LocalizationService.Source("Message.Running0", tool.DisplayName);
                    _clock.Restart();
                    _runStartedAt = _lastOutputAt = Stopwatch.GetTimestamp();
                    UpdateOperationDetail();
                }
                StartCbsMonitor();
                AppendLogLine(new(LocalizationService.Source("Message.0Started1HHMmSs", tool.DisplayName, DateTime.Now), false));
                var arguments = customCommandArguments ?? (drive is null ? tool.Arguments : $"{drive}: {tool.Arguments}");
                AppendLogLine(new(LocalizationService.Source("Message.MaintenanceCommandLine", tool.ExecutableName, arguments), false));
            }

            if (!requiresUac)
            {
                StatusText = LocalizationService.Source("Message.Running0", tool.DisplayName);
                MarkStarted();
            }
            else
            {
                StatusText = OperationPhaseText;
            }

            var outcome = await _maintenance.RunAsync(
                tool,
                drive,
                OnToolOutput,
                cancellation.Token,
                reservation,
                AddNotice,
                _ => RunOnUi(() =>
                {
                    if (operationStarted) return;
                    IsAwaitingAuthorization = true;
                    OperationStateText = LocalizationService.Source("Maintenance.State.AwaitingAuthorization");
                    OperationPhaseText = LocalizationService.Source("Maintenance.Phase.AwaitingAuthorization");
                    LastActivityText = OperationPhaseText;
                }),
                _ => RunOnUi(MarkStarted),
                localSource).ConfigureAwait(true);

            DrainPendingUpdates();

            // Toda saída conclusivamente observada libera o recibo — inclusive falha e
            // cancelamento. O recibo só sobrevive quando o processo pode continuar vivo
            // (caso real de recuperação), e o banner resolve sozinho ao observar a saída.
            if (outcome.ExitObserved && reservation is not null)
                await reservation.CompleteAsync();
            finalDiagnostic = MaintenanceInterpreter.Interpret(outcome);
            FinishSummary(finalDiagnostic);
            SetDiagnosticStatus();
            if (outcome.Status == MaintenanceStatus.Success) playedSound = _sounds?.NotifyTaskCompleted() == true;

            if (!operationStarted && outcome.Status == MaintenanceStatus.Cancelled)
            {
                skipNotification = true;
                AppendLogLine(new(LocalizationService.Source("Maintenance.AuthorizationDeclined", tool.DisplayName), false));
            }
            else if (outcome.Status == MaintenanceStatus.Cancelled)
            {
                AppendLogLine(new(LocalizationService.Source("Message.0Canceled", tool.DisplayName), false));
            }
            else
            {
                AppendLogLine(new(LocalizationService.Source("Message.0Finished1HHMmSs2", tool.DisplayName, DateTime.Now, outcome.Message), false));
            }
        }
        catch (OperationCanceledException)
        {
            DrainPendingUpdates();
            finalDiagnostic = new(MaintenanceFinding.Cancelled);
            FinishSummary(finalDiagnostic);
            StatusText = LocalizationService.Source("Message.0OperationCanceled", tool.DisplayName);
            AppendLogLine(new(LocalizationService.Source("Message.0Canceled", tool.DisplayName), false));
        }
        catch (Exception ex)
        {
            DrainPendingUpdates();
            finalDiagnostic = new(MaintenanceFinding.Interrupted);
            FinishSummary(finalDiagnostic);
            SetDiagnosticStatus();
            AppendLogLine(new($"{tool.DisplayName}: {ex.Message}", false));
        }
        finally
        {
            EndOperation();
            if (!skipNotification && finalDiagnostic is not null)
                Notifications?.Publish(ModuleNotificationFactory.ForMaintenanceTool(
                    operationId, tool.Key, finalDiagnostic, playedSound));
        }
    }

    private bool CanRunTool(MaintenanceToolDef? tool) => tool is not null && !IsRunning && ToolDisabledReason(tool) is null;

    private bool CanRun() => !IsRunning && PackageOperationDisabledReason is null;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunFullRepairAsync()
    {
        if (!CanRun())
        {
            return;
        }

        var dism = Tools.First(t => t.Key == "dism_restorehealth");
        var sfc = Tools.First(t => t.Key == "sfc_scannow");

        var request = new MaintenanceConfirmationRequest
        {
            Title = LocalizationService.Source("Message.FullRepair"),
            Symbol = "system+repair",
            Description = LocalizationService.Source("Message.RunsDISMRestoreHealthToRepairTheWindowsImage"),
            CommandText = $"{dism.ExecutableName} {dism.Arguments}\n{sfc.ExecutableName} {sfc.Arguments}",
            Effects = LocalizationService.Source("Message.ChangesComponentsInTheWindowsImageAndMay"),
            TypicalDuration = LocalizationService.Source("Message.0DISM1SFC", dism.TypicalDuration, sfc.TypicalDuration),
            RequiresElevation = !IsElevatedSession,
        };

        if (!await ConfirmAsync(request).ConfigureAwait(true) || !CanRun())
        {
            return;
        }

        if (!TryEnterServicing(true, LocalizationService.Source("Message.FullRepair"), out var servicing)) return;
        using var servicingLease = servicing;
        if (!TryReserve(true, "dism_restorehealth / sfc_scannow", out var reservation)) return;
        using var packageLease = reservation;
        using var cancellation = new CancellationTokenSource();
        _cts = cancellation;
        var fullTitle = LocalizationService.Source("UI.FullRepair");
        var requiresUac = _maintenance.ExecutorOverride is null && !MaintenanceService.IsCurrentProcessElevated();
        var repairStarted = false;
        if (!requiresUac)
        {
            StartSummary(MaintenanceSummary.FullRepairKey, null);
        }
        else
        {
            Summary = new(MaintenanceSummary.FullRepairKey, null, new(MaintenanceFinding.Empty), []);
        }
        PackageConflictRunning = IsRunning = true;
        var operationId = $"maintenance:{MaintenanceSummary.FullRepairKey}:{Guid.NewGuid():N}";
        MaintenanceDiagnostic? finalDiagnostic = null;
        var playedSound = false;
        var skipNotification = false;

        try
        {
            _runningTool = dism;
            _terminationTitle = fullTitle;
            BeginOperation(fullTitle, terminatesOnCancel: true, confirmsTermination: true,
                compound: true, awaitingAuthorization: requiresUac,
                phaseText: requiresUac ? null : DefaultPhaseText(dism));
            _compoundStepIndex = 1;
            ApplyCompoundStep(1, dism);
            if (!requiresUac)
            {
                repairStarted = true;
                StatusText = LocalizationService.Source("Message.RunningFullRepairDISMRestoreHealthSFCScannow");
                AppendLogLine(new(LocalizationService.Source("Message.FullRepairStarted0HHMmSs", DateTime.Now), false));
            }
            else
            {
                StatusText = OperationPhaseText;
            }

            void OnStepStarting(MaintenanceToolDef stepTool) => RunOnUi(() =>
            {
                DrainPendingUpdates();
                StopCbsMonitor();
                _runningTool = stepTool;
                _compoundStepIndex = stepTool.Key == "dism_restorehealth" ? 1 : 2;
                ResetStepProgress();
                ApplyCompoundStep(_compoundStepIndex, stepTool);
                if (_compoundStepIndex == 2)
                {
                    CompoundProgressValue = 50;
                    CompoundProgressDeterminate = true;
                }
                OperationPhaseText = DefaultPhaseText(stepTool);
            });

            void OnStepAwaitingAuth(MaintenanceToolDef stepTool) => RunOnUi(() =>
            {
                IsAwaitingAuthorization = true;
                OperationStateText = LocalizationService.Source("Maintenance.State.AwaitingAuthorization");
                OperationPhaseText = LocalizationService.Source("Maintenance.Phase.AwaitingAuthorization");
                LastActivityText = LocalizationService.Source("Maintenance.Phase.AwaitingAuthorization");
            });

            void OnStepStarted(MaintenanceToolDef stepTool) => RunOnUi(() =>
            {
                IsAwaitingAuthorization = false;
                if (!repairStarted)
                {
                    repairStarted = true;
                    StartSummary(MaintenanceSummary.FullRepairKey, null);
                    StatusText = LocalizationService.Source("Message.RunningFullRepairDISMRestoreHealthSFCScannow");
                    AppendLogLine(new(LocalizationService.Source("Message.FullRepairStarted0HHMmSs", DateTime.Now), false));
                    _clock.Restart();
                    _runStartedAt = _lastOutputAt = Stopwatch.GetTimestamp();
                    UpdateOperationDetail();
                }
                OperationStateText = LocalizationService.Source("Maintenance.State.Running");
                OperationPhaseText = DefaultPhaseText(stepTool);
                LastActivityText = LocalizationService.Source("Maintenance.WaitingForOutput");
                StartCbsMonitor();
            });

            var outcomes = await _maintenance.RunFullRepairAsync(
                OnToolOutput, cancellation.Token, reservation, AddNotice,
                OnStepStarting, OnStepAwaitingAuth, OnStepStarted).ConfigureAwait(true);

            DrainPendingUpdates();

            foreach (var outcome in outcomes)
            {
                AppendLogLine(new($"{outcome.Tool.DisplayName} · {outcome.Message}", false));
            }

            if (outcomes.All(o => o.ExitObserved) && reservation is not null)
                await reservation.CompleteAsync();
            if (!repairStarted && outcomes is [{ Status: MaintenanceStatus.Cancelled }])
            {
                skipNotification = true;
                finalDiagnostic = new(MaintenanceFinding.Cancelled);
                FinishSummary(finalDiagnostic);
                SetDiagnosticStatus();
                AppendLogLine(new(LocalizationService.Source("Maintenance.AuthorizationDeclined", fullTitle), false));
            }
            else
            {
                Summary = MaintenanceInterpreter.FullRepair(outcomes);
                finalDiagnostic = Summary.Diagnostic;
                SetDiagnosticStatus();
                if (outcomes.Count > 0 && outcomes.All(item => item.Status == MaintenanceStatus.Success))
                    playedSound = _sounds?.NotifyTaskCompleted() == true;
                AppendLogLine(new(LocalizationService.Source("Message.FullRepairFinished0HHMmSs", DateTime.Now), false));
            }
        }
        catch (OperationCanceledException)
        {
            DrainPendingUpdates();
            finalDiagnostic = new(MaintenanceFinding.Cancelled);
            FinishSummary(finalDiagnostic);
            StatusText = LocalizationService.Source("Message.FullRepairCanceled");
            AppendLogLine(new(LocalizationService.Source("Message.FullRepairCanceled2"), false));
        }
        catch (Exception ex)
        {
            DrainPendingUpdates();
            finalDiagnostic = new(MaintenanceFinding.Interrupted);
            FinishSummary(finalDiagnostic);
            SetDiagnosticStatus();
            AppendLogLine(new(LocalizationService.Source("Message.CompleteRepairFailed", ex.Message), false));
        }
        finally
        {
            if (finalDiagnostic is null ||
                ModuleNotificationFactory.ClassifyMaintenanceFinding(finalDiagnostic.Finding) is not NotificationOutcome.Success)
                _activity.MarkIncomplete();
            EndOperation();
            if (!skipNotification && finalDiagnostic is not null)
                Notifications?.Publish(ModuleNotificationFactory.ForMaintenanceTool(
                    operationId, MaintenanceSummary.FullRepairKey, finalDiagnostic, playedSound));
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private async Task CancelAsync()
    {
        var active = _cts;
        if (_cancelPromptRunning || active is null || !CanCancel()) return;
        // Encerrar um reparo é uma decisão da pessoa: o aviso explica que o reparo pode ficar
        // pela metade. Verificações somente leitura são interrompidas sem confirmação.
        if (_confirmsTermination && !IsAwaitingAuthorization)
        {
            if (CancelConfirmHandler is not { } confirm) return;
            _cancelPromptRunning = true;
            try
            {
                var confirmed = await confirm(
                    LocalizationService.Source("Maintenance.CancelTerminateTitle", _terminationTitle),
                    LocalizationService.Source("Maintenance.CancelTerminateWarning")).ConfigureAwait(true);
                if (!confirmed) return;
            }
            finally
            {
                _cancelPromptRunning = false;
            }
        }

        if (!ReferenceEquals(active, _cts)) return;
        IsCancelRequested = true;
        OperationStateText = LocalizationService.Source("Maintenance.State.Cancelling");
        var notice = LocalizationService.Source("Message.CancellationRequestedTheCurrentStepMayNeedTo");
        StatusText = notice;
        AppendLogLine(new(notice, false));
        _clock.Restart();
        UpdateOperationDetail();
        active.Cancel();
    }

    private void BeginOperation(string displayTitle, bool terminatesOnCancel, bool confirmsTermination,
        bool compound, bool awaitingAuthorization, string? phaseText)
    {
        IsCancelRequested = false;
        _terminatesOnCancel = terminatesOnCancel;
        _confirmsTermination = confirmsTermination;
        IsCompoundOperation = compound;
        IsAwaitingAuthorization = awaitingAuthorization;
        CurrentOperation = displayTitle;
        OperationStateText = LocalizationService.Source(awaitingAuthorization
            ? "Maintenance.State.AwaitingAuthorization"
            : "Maintenance.State.Preparing");
        OperationPhaseText = phaseText ?? LocalizationService.Source(awaitingAuthorization
            ? "Maintenance.Phase.AwaitingAuthorization"
            : "Maintenance.Phase.Preparing");
        CompoundStepLabelText = CompoundStepToolName = CompoundCompletedCountText = string.Empty;
        CompoundProgressDeterminate = false;
        CompoundProgressValue = 0;
        _compoundStepIndex = 0;
        ResetStepProgress();
        LastActivityText = awaitingAuthorization
            ? LocalizationService.Source("Maintenance.Phase.AwaitingAuthorization")
            : LocalizationService.Source("Maintenance.WaitingForOutput");
        _clock.Restart();
        _runStartedAt = awaitingAuthorization ? 0 : Stopwatch.GetTimestamp();
        _lastOutputAt = Stopwatch.GetTimestamp();
        LastRunTiming = string.Empty;
        UpdateOperationDetail();
        _ticker ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal,
            (_, _) =>
            {
                DrainPendingUpdates();
                UpdateOperationDetail();
                UpdateQuietHint();
            }, _dispatcher);
        _ticker.Start();
    }

    private void ResetStepProgress()
    {
        lock (_pendingLock)
        {
            _pendingPercent = null;
            _pendingPhaseText = null;
            _pendingEtaSeconds = null;
            _pendingActivityTime = null;
            _pendingCbsActivity = false;
            _pendingRepairPhase = false;
        }
        _lastPercent = -1;
        ProgressDeterminate = false;
        ProgressValue = 0;
        RemainingTimeText = string.Empty;
    }

    // Silence is not a freeze: the run is still awaited, so say so instead of leaving an old timestamp alone.
    private void UpdateQuietHint()
    {
        if (!IsRunning || IsAwaitingAuthorization || IsCancelRequested || ObservingNativeTool || _runStartedAt == 0) return;
        var quiet = Stopwatch.GetElapsedTime(_lastOutputAt);
        if (quiet >= QuietAfter)
            LastActivityText = LocalizationService.Source("Maintenance.Quiet", UpdatesViewModel.FormatClock(Math.Floor(quiet.TotalSeconds)));
    }

    private void EndOperation()
    {
        StopCbsMonitor();
        DrainPendingUpdates();
        _ticker?.Stop();
        // Native tools run in their own window and a declined authorization runs nothing: neither has a duration.
        if (_runningTool is not null && _runStartedAt != 0)
            LastRunTiming = LocalizationService.Source("Maintenance.Result.Timing", DateTime.Now,
                UpdatesViewModel.FormatClock(Math.Floor(Stopwatch.GetElapsedTime(_runStartedAt).TotalSeconds)));
        _cts = null;
        _runningTool = null;
        IsRunning = false;
        IsAwaitingAuthorization = false;
        IsCompoundOperation = false;
        CompoundProgressDeterminate = false;
        CompoundProgressValue = 0;
        CompoundStepLabelText = CompoundStepToolName = CompoundCompletedCountText = string.Empty;
        ProgressDeterminate = false;
        ProgressValue = 0;
        RemainingTimeText = string.Empty;
        OperationStateText = string.Empty;
        OperationPhaseText = string.Empty;
        OperationDetail = CurrentOperation = string.Empty;
        PackageConflictRunning = false;
    }

    /// <summary>Só para ferramentas SFC: acompanha as linhas [SR] escritas no CBS.log por esta execução.</summary>
    private void StartCbsMonitor()
    {
        if (_cbsMonitor is not null || _runningTool is null || !_runningTool.Key.StartsWith("sfc_", StringComparison.Ordinal)) return;
        _cbsMonitor = new CbsProgressMonitor(OnCbsActivity, DateTime.Now);
    }

    private void StopCbsMonitor()
    {
        if (_cbsMonitor is not { } monitor) return;
        _cbsMonitor = null;
        monitor.Dispose();
        var (repaired, unrepaired, any) = monitor.Summary;
        if (any)
        {
            AppendLogLine(new(LocalizationService.Source("Maintenance.CbsSummary", repaired, unrepaired), false));
        }
    }

    private void OnCbsActivity(CbsProgressMonitor.CbsActivity activity)
    {
        lock (_pendingLock)
        {
            _pendingCbsActivity = true;
            _pendingActivityTime = DateTime.Now;
            if (activity.RepairStarted) _pendingRepairPhase = true;
            EnqueuePendingLogLocked(new MaintenanceLogLine($"CBS: {activity.Line}", true));
        }
        ScheduleUiDrain();
    }

    private void UpdateOperationDetail()
    {
        if (IsCancelRequested)
        {
            OperationDetail = LocalizationService.Source(_terminatesOnCancel ? "Maintenance.CancelStopping" : "Maintenance.CancelWaiting",
                (int)_clock.Elapsed.TotalSeconds);
            return;
        }

        var elapsed = IsAwaitingAuthorization ? 0L : (long)_clock.Elapsed.TotalSeconds;
        OperationDetail = LocalizationService.Source("Maintenance.Elapsed", UpdatesViewModel.FormatClock(elapsed));
    }

    private bool CanCancel() => IsRunning && !IsCancelRequested && !ObservingNativeTool;

    private MaintenanceConfirmationRequest BuildRequest(MaintenanceToolDef tool)
    {
        return new MaintenanceConfirmationRequest
        {
            Title = tool.DisplayName,
            Symbol = SymbolFor(tool.Key),
            Description = tool.Description,
            TargetLabel = tool.Key switch
            {
                MaintenanceService.DismAnalyzeComponentStoreKey or MaintenanceService.DismStartComponentCleanupKey => WindowsTargetSummary,
                _ => null,
            },
            DriveTargetPreview = tool.Key == "chkdsk_scan"
                ? drive => string.IsNullOrWhiteSpace(drive) ? null : LocalizationService.Source("Maintenance.Chkdsk.TargetDrive", drive.ToUpperInvariant())
                : null,
            WarningNotice = tool.Key switch
            {
                MaintenanceService.DismStartComponentCleanupKey => LocalizationService.Source("Maintenance.DismCleanup.ConfirmWarning"),
                MaintenanceService.WinsockResetKey => LocalizationService.Source("Maintenance.Winsock.ConfirmWarning"),
                _ => null,
            },
            DriveWarningPreview = tool.Key == "chkdsk_scan"
                ? BuildChkdskDriveWarning
                : null,
            CommandText = tool.DisplayCommand,
            DriveCommandPreview = tool.Key == "chkdsk_scan"
                ? drive => $"{tool.ExecutableName} {drive?.ToUpperInvariant() ?? "?"}: {tool.Arguments}"
                : null,
            Effects = tool.PossibleEffects,
            TypicalDuration = tool.TypicalDuration,
            RequiresElevation = tool.RequiresElevation && !IsElevatedSession,
            DriveSelection = tool.Key == "chkdsk_scan",
            DriveLetters = FixedDrives,
            SelectedDrive = _selectedDrive,
            ConfirmLabelKey = tool.Key switch
            {
                MaintenanceService.DismStartComponentCleanupKey => "Maintenance.StartCleanup",
                MaintenanceService.WinsockResetKey => "Maintenance.Winsock.Action",
                _ => null,
            },
        };
    }

    private string? BuildChkdskDriveWarning(string? drive)
    {
        if (string.IsNullOrWhiteSpace(drive) || DriveHealthLookup is null) return null;
        return DriveHealthLookup(drive) switch
        {
            Services.Hardware.DiskHealthState.Critical or Services.Hardware.DiskHealthState.Attention =>
                LocalizationService.Source("Maintenance.Chkdsk.DiskAtRiskWarning"),
            Services.Hardware.DiskHealthState.Unknown =>
                LocalizationService.Source("Maintenance.Chkdsk.DiskUnknownWarning"),
            _ => null,
        };
    }

    // chkdsk_scan may fix errors, so it is shown as a repair rather than a read-only check.
    internal static string SymbolFor(string toolKey) => toolKey switch
    {
        "sfc_verifyonly" => "files+inspect",
        "sfc_scannow" => "files+repair",
        "dism_checkhealth" or "dism_scanhealth" or MaintenanceService.DismAnalyzeComponentStoreKey => "image+inspect",
        "dism_restorehealth" or MaintenanceService.DismRestoreHealthLocalKey => "image+repair",
        MaintenanceService.DismStartComponentCleanupKey => "image+remove",
        "chkdsk_scan" => "drive+repair",
        "flushdns" or MaintenanceService.WinsockResetKey => "network+repair",
        MaintenanceService.WmiVerifyRepositoryKey => "database+inspect",
        _ => "question",
    };

    private async Task<bool> ConfirmAsync(MaintenanceConfirmationRequest request)
    {
        if (ConfirmHandler is null)
        {
            return false;
        }

        var confirmed = await ConfirmHandler(request).ConfigureAwait(true);

        if (confirmed && request.DriveSelection && !string.IsNullOrWhiteSpace(request.SelectedDrive))
        {
            _selectedDrive = request.SelectedDrive;
        }

        return confirmed;
    }

    private void OnToolOutput(string line)
    {
        var clean = line.Contains('\x1b') ? WinGetDownloadProgress.StripControls(line) : line;
        var toolKey = _runningTool?.Key ?? string.Empty;
        var transient = MaintenanceProgressParser.IsTransientProgressLine(clean);

        lock (_pendingLock)
        {
            if (!string.IsNullOrWhiteSpace(clean))
            {
                _pendingActivityTime = DateTime.Now;
            }

            if (MaintenanceProgressParser.TryReadPercent(clean, out var percent) &&
                (_pendingPercent is null || percent >= _pendingPercent))
            {
                _pendingPercent = percent;
            }

            if (MaintenanceProgressParser.TryReadEtaSeconds(clean, out var etaSeconds))
            {
                _pendingEtaSeconds = etaSeconds;
            }

            if (MaintenanceProgressParser.TryReadStageLine(clean, out var stageLine))
            {
                _pendingPhaseText = stageLine;
            }
            else if (MaintenanceProgressParser.TryReadPhaseKey(toolKey, clean) is { } phaseKey)
            {
                _pendingPhaseText = LocalizationService.Source(phaseKey);
            }

            if (!transient)
            {
                EnqueuePendingLogLocked(new MaintenanceLogLine(clean, Native: true));
            }
        }

        ScheduleUiDrain();
    }

    private void AddNotice(string line)
    {
        lock (_pendingLock)
        {
            EnqueuePendingLogLocked(new MaintenanceLogLine(line, Native: false));
        }
        ScheduleUiDrain();
    }

    private void EnqueuePendingLogLocked(MaintenanceLogLine entry)
    {
        while (_pendingLogs.Count >= MaxLogLines)
        {
            _pendingLogs.Dequeue();
            _droppedPending++;
        }
        _pendingLogs.Enqueue(entry);
    }

    private void ScheduleUiDrain()
    {
        if (Stopwatch.GetElapsedTime(_lastDrainTimestamp) < UiDrainInterval) return;
        if (Interlocked.Exchange(ref _uiDrainScheduled, 1) != 0) return;
        _ui.Post(_ =>
        {
            Interlocked.Exchange(ref _uiDrainScheduled, 0);
            DrainPendingUpdates();
        }, null);
    }

    private void DrainPendingUpdates()
    {
        List<MaintenanceLogLine>? lines = null;
        int? percent;
        string? phase;
        double? eta;
        DateTime? activityTime;
        bool cbsActivity;
        bool repairPhase;

        lock (_pendingLock)
        {
            _lastDrainTimestamp = Stopwatch.GetTimestamp();
            if (_pendingLogs.Count > 0)
            {
                lines = [.. _pendingLogs];
                _pendingLogs.Clear();
            }
            _droppedLines += _droppedPending;
            _droppedPending = 0;
            percent = _pendingPercent;
            _pendingPercent = null;
            phase = _pendingPhaseText;
            _pendingPhaseText = null;
            eta = _pendingEtaSeconds;
            _pendingEtaSeconds = null;
            activityTime = _pendingActivityTime;
            _pendingActivityTime = null;
            cbsActivity = _pendingCbsActivity;
            _pendingCbsActivity = false;
            repairPhase = _pendingRepairPhase;
            _pendingRepairPhase = false;
        }

        if (repairPhase && !_repairPhaseAnnounced)
        {
            _repairPhaseAnnounced = true;
            AppendLogLine(new(LocalizationService.Source("Maintenance.PhaseRepairing"), false));
            OperationPhaseText = LocalizationService.Source("Maintenance.PhaseRepairing");
        }

        if (cbsActivity) HasCbsActivity = true;

        if (phase is not null && !IsCancelRequested && !IsAwaitingAuthorization)
        {
            OperationPhaseText = phase;
        }

        if (percent is { } value && value >= _lastPercent)
        {
            _lastPercent = value;
            ProgressValue = value;
            ProgressDeterminate = true;
            if (IsCompoundOperation)
            {
                var overall = _compoundStepIndex <= 1 ? value / 2 : 50 + value / 2;
                CompoundProgressValue = Math.Clamp(overall, 0, 100);
                CompoundProgressDeterminate = true;
            }
        }

        if (eta is { } seconds && seconds > 0)
        {
            RemainingTimeText = UpdatesViewModel.FormatClock(seconds);
        }
        else if (ProgressDeterminate && ProgressValue >= 100)
        {
            RemainingTimeText = string.Empty;
        }

        if (activityTime is { } received)
        {
            _lastOutputAt = Stopwatch.GetTimestamp();
            LastActivityText = LocalizationService.Source("Maintenance.LastActivity", received);
        }

        if (lines is not null)
        {
            foreach (var entry in lines)
            {
                AppendLogLine(entry);
            }
        }
    }

    private void AppendLogLine(MaintenanceLogLine entry)
    {
        LogLines.Add(entry);
        while (LogLines.Count > MaxLogLines)
        {
            LogLines.RemoveAt(0);
            _droppedLines++;
        }
        if (_droppedLines > 0)
            LogTrimmedNotice = LocalizationService.Source("Maintenance.Log.Trimmed", _droppedLines);
    }

    private void RunOnUi(Action action)
    {
        if (_dispatcher.CheckAccess()) action();
        else _ui.Post(_ => action(), null);
    }

    private static string DefaultPhaseText(MaintenanceToolDef tool) => LocalizationService.Source(tool.Key switch
    {
        "sfc_verifyonly" or "sfc_scannow" => "Maintenance.Phase.SfcScan",
        "dism_checkhealth" => "Maintenance.Phase.DismCheck",
        "dism_scanhealth" => "Maintenance.Phase.DismScan",
        MaintenanceService.DismAnalyzeComponentStoreKey => "Maintenance.Phase.DismAnalyzeStore",
        "dism_restorehealth" or MaintenanceService.DismRestoreHealthLocalKey => "Maintenance.Phase.DismRestore",
        MaintenanceService.DismStartComponentCleanupKey => "Maintenance.Phase.DismCleanup",
        "chkdsk_scan" => "Maintenance.Phase.Chkdsk",
        "flushdns" => "Maintenance.Phase.FlushDns",
        MaintenanceService.WinsockResetKey => "Maintenance.Phase.WinsockReset",
        MaintenanceService.WmiVerifyRepositoryKey => "Maintenance.Phase.WmiVerify",
        _ => "Maintenance.Phase.Preparing",
    });

    private void ApplyCompoundStep(int step, MaintenanceToolDef tool)
    {
        CompoundStepLabelText = LocalizationService.Source(step <= 1
            ? "Maintenance.Progress.Step1"
            : "Maintenance.Progress.Step2");
        CompoundStepToolName = tool.DisplayName;
        // DISM finishing only means SFC may start; the verdict of each phase comes with the consolidated result.
        DismStepSymbol = step <= 1 ? "running" : "info";
        SfcStepSymbol = step <= 1 ? "queued" : "running";
        CompoundCompletedCountText = step <= 1
            ? string.Empty
            : LocalizationService.Source("Maintenance.Progress.Step1Completed");
    }
}
