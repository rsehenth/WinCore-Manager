using WinCoreManager.Localization;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

public partial class MaintenanceViewModel : ViewModelBase
{
    public WindowsEventsViewModel WindowsEvents { get; }

    internal bool DiskHealthRequested { get; set; }

    private const int MaxLogLines = 600;

    private readonly MaintenanceService _maintenance;
    private readonly SynchronizationContext _ui;
    private CancellationTokenSource? _cts;
    private string? _selectedDrive;

    public MaintenanceViewModel(MaintenanceService maintenance) : this(maintenance, new WindowsEventsViewModel()) { }

    internal MaintenanceViewModel(MaintenanceService maintenance, WindowsEventsViewModel windowsEvents)
    {
        WindowsEvents = windowsEvents;
        Title = LocalizationService.Source("Message.Maintenance");
        _maintenance = maintenance;
        _ui = new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher);

        foreach (var drive in MaintenanceService.GetFixedDriveLetters())
        {
            FixedDrives.Add(drive);
        }

        _selectedDrive = FixedDrives.Contains("C") ? "C" : FixedDrives.FirstOrDefault();
        _maintenance.StatusChanged += OnServiceStatusChanged;
    }

    public Func<MaintenanceConfirmationRequest, Task<bool>>? ConfirmHandler { get; set; }

    /// <summary>
    /// Confirmação exibida antes de encerrar manualmente um reparo (SFC Scannow / DISM RestoreHealth).
    /// Recebe (título, mensagem) e devolve se a pessoa confirmou a interrupção.
    /// </summary>
    public Func<string, string, Task<bool>>? CancelConfirmHandler { get; set; }

    public IReadOnlyList<MaintenanceToolDef> Tools => MaintenanceService.Tools;

    public ObservableCollection<string> FixedDrives { get; } = new();

    public ObservableCollection<MaintenanceLogLine> LogLines { get; } = new();

    public bool IsElevatedSession => MaintenanceService.IsCurrentProcessElevated();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunToolCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunFullRepairCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenNativeToolCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool _isCancelRequested;

    /// <summary>Barra de progresso: percentual real reportado pela ferramenta, quando existir.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressIndeterminate))]
    private bool _progressDeterminate;

    [ObservableProperty]
    private int _progressValue;

    public bool ProgressIndeterminate => !ProgressDeterminate;

    /// <summary>Atividade real do SFC no CBS.log desta execução (linhas [SR] com carimbo posterior ao início).</summary>
    [ObservableProperty]
    private bool _hasCbsActivity;

    /// <summary>Linha ao vivo do cartão de progresso: tempo decorrido ou espera do cancelamento.</summary>
    [ObservableProperty]
    private string _operationDetail = string.Empty;

    [ObservableProperty]
    private string _lastActivityText = string.Empty;

    private readonly Stopwatch _clock = new();
    private DispatcherTimer? _ticker;
    private bool _terminatesOnCancel;
    private bool _confirmsTermination;
    private bool _cancelPromptRunning;
    private MaintenanceToolDef? _runningTool;
    private string _terminationTitle = string.Empty;
    private CbsProgressMonitor? _cbsMonitor;
    private bool _repairPhaseAnnounced;
    private int _lastPercent = -1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunToolCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunFullRepairCommand))]
    [NotifyPropertyChangedFor(nameof(PackageOperationDisabledReason))]
    private bool _applicationUpdateRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunToolCommand))]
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
    internal bool RunningRepair => IsRunning && _confirmsTermination && !ObservingNativeTool;

    internal string? ToolDisabledReason(MaintenanceToolDef tool) => tool.SharesPackageChangeResources
        ? PackageOperationDisabledReason : tool.UsesServicingStack ? ServicingOperationDisabledReason : null;

    internal void NotifyPackageChangeState()
    {
        OnPropertyChanged(nameof(PendingRecoveryNotice));
        OnPropertyChanged(nameof(PackageOperationDisabledReason));
        OnPropertyChanged(nameof(ServicingOperationDisabledReason));
        RunToolCommand.NotifyCanExecuteChanged();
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
    private async Task RunToolAsync(MaintenanceToolDef? tool)
    {
        if (tool is null || !CanRunTool(tool))
        {
            return;
        }

        var request = BuildRequest(tool);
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
        var drive = tool.Key == "chkdsk_scan" ? request.SelectedDrive : null;
        StartSummary(tool.Key, drive is null ? tool.DisplayName : $"{tool.DisplayName} ({drive.ToUpperInvariant()}:)");
        IsRunning = true;
        PackageConflictRunning = tool.SharesPackageChangeResources;

        try
        {
            // Termination requires the existing authorization and targets only the owned process.
            _runningTool = tool;
            _terminationTitle = tool.DisplayName;
            BeginOperation(terminatesOnCancel: tool.UserCancellable);
            _confirmsTermination = tool.ConfirmTermination;
            StartCbsMonitor();
            CurrentOperation = LocalizationService.Source("Message.Running0", tool.DisplayName);
            StatusText = CurrentOperation;
            AddLog(LocalizationService.Source("Message.0Started1HHMmSs", tool.DisplayName, DateTime.Now));
            var arguments = drive is null ? tool.Arguments : $"{drive}: {tool.Arguments}";
            AddLog(LocalizationService.Source("Message.MaintenanceCommandLine", tool.ExecutableName, arguments));

            var outcome = await _maintenance.RunAsync(
                tool,
                drive,
                OnToolOutput,
                cancellation.Token, reservation, AddNotice).ConfigureAwait(true);

            // Toda saída conclusivamente observada libera o recibo — inclusive falha e
            // cancelamento. O recibo só sobrevive quando o processo pode continuar vivo
            // (caso real de recuperação), e o banner resolve sozinho ao observar a saída.
            if (outcome.ExitObserved && reservation is not null)
                await reservation.CompleteAsync();
            FinishSummary(MaintenanceInterpreter.Interpret(outcome));
            SetDiagnosticStatus();

            if (outcome.Status == MaintenanceStatus.Cancelled)
            {
                AddLog(LocalizationService.Source("Message.0Canceled", tool.DisplayName));
            }
            else
            {
                AddLog(LocalizationService.Source("Message.0Finished1HHMmSs2", tool.DisplayName, DateTime.Now, outcome.Message));
            }
        }
        catch (OperationCanceledException)
        {
            FinishSummary(new(MaintenanceFinding.Cancelled));
            StatusText = LocalizationService.Source("Message.0OperationCanceled", tool.DisplayName);
            AddLog(LocalizationService.Source("Message.0Canceled", tool.DisplayName));
        }
        catch (Exception ex)
        {
            FinishSummary(new(MaintenanceFinding.Interrupted));
            SetDiagnosticStatus();
            AddLog($"{tool.DisplayName}: {ex.Message}");
        }
        finally
        {
            EndOperation();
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
        StartSummary(MaintenanceSummary.FullRepairKey, null);
        PackageConflictRunning = IsRunning = true;

        try
        {
            _runningTool = sfc;
            _terminationTitle = LocalizationService.Source("Message.FullRepair");
            BeginOperation(terminatesOnCancel: true);
            _confirmsTermination = true;
            StatusText = LocalizationService.Source("Message.RunningFullRepairDISMRestoreHealthSFCScannow");
            AddLog(LocalizationService.Source("Message.FullRepairStarted0HHMmSs", DateTime.Now));
            var outcomes = await _maintenance.RunFullRepairAsync(OnToolOutput, cancellation.Token, reservation, AddNotice).ConfigureAwait(true);
            foreach (var outcome in outcomes)
            {
                AddLog($"{outcome.Tool.DisplayName} · {outcome.Message}");
            }

            if (outcomes.All(o => o.ExitObserved) && reservation is not null)
                await reservation.CompleteAsync();
            Summary = MaintenanceInterpreter.FullRepair(outcomes);
            SetDiagnosticStatus();

            AddLog(LocalizationService.Source("Message.FullRepairFinished0HHMmSs", DateTime.Now));
        }
        catch (OperationCanceledException)
        {
            FinishSummary(new(MaintenanceFinding.Cancelled));
            StatusText = LocalizationService.Source("Message.FullRepairCanceled");
            AddLog(LocalizationService.Source("Message.FullRepairCanceled2"));
        }
        catch (Exception ex)
        {
            FinishSummary(new(MaintenanceFinding.Interrupted));
            SetDiagnosticStatus();
            AddLog(LocalizationService.Source("Message.CompleteRepairFailed", ex.Message));
        }
        finally
        {
            EndOperation();
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private async Task CancelAsync()
    {
        var active = _cts;
        if (_cancelPromptRunning || active is null || !CanCancel()) return;
        // Encerrar um reparo é uma decisão da pessoa: o aviso explica que o reparo pode ficar
        // pela metade. Verificações somente leitura são interrompidas sem confirmação.
        if (_confirmsTermination)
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
        var notice = LocalizationService.Source("Message.CancellationRequestedTheCurrentStepMayNeedTo");
        StatusText = notice;
        AddLog(notice);
        _clock.Restart();
        UpdateOperationDetail();
        active.Cancel();
    }

    private void BeginOperation(bool terminatesOnCancel)
    {
        IsCancelRequested = false;
        _terminatesOnCancel = terminatesOnCancel;
        ProgressDeterminate = false;
        ProgressValue = 0;
        _lastPercent = -1;
        _repairPhaseAnnounced = false;
        LastActivityText = LocalizationService.Source("Maintenance.WaitingForOutput");
        _clock.Restart();
        UpdateOperationDetail();
        _ticker ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal,
            (_, _) => UpdateOperationDetail(), Dispatcher.CurrentDispatcher);
        _ticker.Start();
    }

    private void EndOperation()
    {
        StopCbsMonitor();
        _ticker?.Stop();
        _cts = null;
        OperationDetail = CurrentOperation = string.Empty;
        IsRunning = false;
        PackageConflictRunning = false;
    }

    /// <summary>Só para ferramentas SFC: acompanha as linhas [SR] escritas no CBS.log por esta execução.</summary>
    private void StartCbsMonitor()
    {
        if (_runningTool is null || !_runningTool.Key.StartsWith("sfc_", StringComparison.Ordinal)) return;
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
            AddLog(LocalizationService.Source("Maintenance.CbsSummary", repaired, unrepaired));
        }
    }

    private void OnCbsActivity(CbsProgressMonitor.CbsActivity activity)
    {
        _ui.Post(_ =>
        {
            if (activity.RepairStarted && !_repairPhaseAnnounced)
            {
                _repairPhaseAnnounced = true;
                AddLog(LocalizationService.Source("Maintenance.PhaseRepairing"));
            }

            HasCbsActivity = true;
            OnToolOutput($"CBS: {activity.Line}");
        }, null);
    }

    private void UpdateOperationDetail() => OperationDetail = !IsCancelRequested
        ? LocalizationService.Source("Maintenance.Elapsed", _clock.Elapsed.ToString(@"hh\:mm\:ss"))
        : LocalizationService.Source(_terminatesOnCancel ? "Maintenance.CancelStopping" : "Maintenance.CancelWaiting",
            (int)_clock.Elapsed.TotalSeconds);

    private bool CanCancel() => IsRunning && !IsCancelRequested;

    private MaintenanceConfirmationRequest BuildRequest(MaintenanceToolDef tool)
    {
        return new MaintenanceConfirmationRequest
        {
            Title = tool.DisplayName,
            Description = tool.Description,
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
        };
    }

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

    private void OnServiceStatusChanged(MaintenanceStatus status, string toolName)
    {
        _ui.Post(_ =>
        {
            CurrentOperation = status == MaintenanceStatus.Running
                ? LocalizationService.Source("Message.Running0", toolName)
                : string.Empty;
        }, null);
    }

    private void OnToolOutput(string line)
    {
        if (!string.IsNullOrWhiteSpace(line))
        {
            var received = DateTime.Now;
            _ui.Post(_ => LastActivityText = LocalizationService.Source("Maintenance.LastActivity", received), null);
        }
        AddLog(line, native: true);
    }

    private void AddNotice(string line) => AddLog(line);

    private void AddLog(string line, bool native = false)
    {
        _ui.Post(_ =>
        {
            // Percentual real reportado pela ferramenta (pt-BR/EN), sempre monotônico.
            if (MaintenanceProgressParser.TryReadPercent(line, out var percent) && percent >= _lastPercent)
            {
                _lastPercent = percent;
                ProgressValue = percent;
                ProgressDeterminate = true;
            }

            LogLines.Add(new(line, native));
            while (LogLines.Count > MaxLogLines)
            {
                LogLines.RemoveAt(0);
            }
        }, null);
    }
}
