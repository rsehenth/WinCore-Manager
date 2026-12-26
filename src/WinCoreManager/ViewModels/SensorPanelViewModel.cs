using System.Collections.ObjectModel;
using WinCoreManager.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

public sealed partial class SensorPanelViewModel : ViewModelBase
{
    private readonly ISensorScheduler scheduler;

    private readonly ThermalSession _thermal;

    public SensorPanelViewModel(ISensorScheduler scheduler, ThermalSession? thermal = null)
    {
        this.scheduler = scheduler;
        _thermal = thermal ?? new();
        Title = LocalizationService.Source("UI.Sensors");
    }

    // Pedido de outra página: a visão rola até a seção de discos quando for criada.
    internal Func<Task>? RequestAdministratorRestart { get; set; }
    public AdvancedSensorsViewModel? Advanced { get; internal set; }
    public bool CanRestartForSensors => !Environment.IsPrivilegedProcess && Host?.CpuAccessRequiresElevation == true && CpuTemperature is null;
    private HardwareReading? CpuTemperature => Groups.Where(group => group.Id.StartsWith("cpu/temperature", StringComparison.Ordinal))
        .SelectMany(group => group.Readings).FirstOrDefault(reading => reading.State == ReadingState.Available && reading.Unit == "°C" &&
            reading.Value is double number && number is >= -30 and <= 125 &&
            reading.Source is CpuTemperatureSensors.Source or HostTemperatures.Source);
    public IReadOnlyList<ThermalAlert> ThermalAlerts => _thermal.Alerts;
    public ThermalAlert? CpuAlert => _thermal.Alerts.FirstOrDefault(alert => alert.Part == ThermalPart.Cpu);
    public ThermalLevel CpuThermalLevel => CpuTemperature?.ThermalState?.Level ?? ThermalLevel.Unknown;
    public LocalizedMessages CpuThermalLabel => CpuTemperature?.ThermalState?.Label ?? new("");
    public string CpuTemperatureText => CpuTemperature?.Display ?? LocalizationService.Source("Sensors.Simple.Unavailable");
    public string CpuTemperatureExplanation => CpuTemperature is not null ? "" : LocalizationService.Source("Sensors.Simple.CpuUnavailable");
    public string MonitoringStatus => LocalizationService.Source(CpuTemperature is not null ? "Sensors.Simple.Active" :
        CanRestartForSensors ? "Sensors.Simple.Limited" : "Sensors.Simple.Offline");
    public string MonitoringDescription => LocalizationService.Source(CpuTemperature is not null ? "Sensors.Simple.ActiveDescription" :
        CanRestartForSensors ? "Sensors.Simple.LimitedDescription" : "Sensors.Simple.UnavailableDescription");
    [ObservableProperty] private bool _showDetails;
    [ObservableProperty] private bool _showCpuCores;
    public int AvailableComponentCount => Groups.Count(group => group.HasCpuCoreReadings ||
        group.Readings.Any(reading => reading.State == ReadingState.Available));

    [RelayCommand]
    private void ToggleDetails() => ShowDetails = !ShowDetails;

    [RelayCommand]
    private void ToggleCpuCores() => ShowCpuCores = !ShowCpuCores;

    [RelayCommand]
    private Task RestartAsAdministratorAsync() => CanRestartForSensors
        ? RequestAdministratorRestart?.Invoke() ?? Task.CompletedTask : Task.CompletedTask;
    private bool _active;
    private bool _closed;
    private bool _pausedByUser;
    private int _holds;
    private Action<SensorSnapshot>? _widgetSample;
    private Action<SensorSnapshot>? _processSample;
    private Action<SensorSnapshot>? _diagnosisSample;
    private int _demand;
    private bool FullMonitoring => (!_pausedByUser && _active) || _holds > 0;

    internal IDisposable SubscribeProcessMonitor(Action<SensorSnapshot> sample)
    {
        if (_closed || _processSample is not null) throw new InvalidOperationException();
        _processSample = sample;
        ApplyState();
        return new Releaser(() =>
        {
            if (_processSample != sample) return;
            _processSample = null;
            if (!_closed) ApplyState();
        });
    }

    internal IDisposable SubscribeWidget(Action<SensorSnapshot> sample)
    {
        if (_closed || _widgetSample is not null) throw new InvalidOperationException("Widget telemetry already subscribed or closed.");
        _widgetSample = sample;
        ApplyState();
        return new Releaser(() =>
        {
            if (_widgetSample != sample) return;
            _widgetSample = null;
            if (!_closed) ApplyState();
        });
    }

    /// <summary>Every snapshot of the shared session for a hardware diagnosis, which also keeps the monitoring on meanwhile.</summary>
    internal IDisposable SubscribeDiagnosis(Action<SensorSnapshot> sample)
    {
        if (_closed || _diagnosisSample is not null) throw new InvalidOperationException();
        _diagnosisSample = sample;
        var hold = HoldMonitoring();
        return new Releaser(() =>
        {
            if (_diagnosisSample == sample) _diagnosisSample = null;
            hold.Dispose();
        });
    }

    /// <summary>Momento da última leitura publicada em <see cref="Groups"/>.</summary>
    internal DateTimeOffset? SnapshotAt { get; private set; }

    /// <summary>
    /// Mantém o monitoramento ligado com a janela inativa, minimizada ou pausada pelo usuário enquanto o benchmark precisa
    /// dele (proteção térmica do teste de estresse). Liberar devolve o comportamento normal.
    /// </summary>
    internal IDisposable HoldMonitoring()
    {
        _holds++;
        if (!_closed) ApplyState();
        var released = 0;
        return new Releaser(() =>
        {
            if (Interlocked.Exchange(ref released, 1) != 0) return;
            _holds--;
            if (!_closed) ApplyState();
        });
    }

    private sealed class Releaser(Action release) : IDisposable { public void Dispose() => release(); }
    private CancellationTokenSource? _monitor;
    private Task _running = Task.CompletedTask;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(AvailableComponentCount), nameof(CpuTemperatureText),
        nameof(CpuTemperatureExplanation), nameof(MonitoringStatus), nameof(MonitoringDescription), nameof(CanRestartForSensors),
        nameof(CpuThermalLevel), nameof(CpuThermalLabel), nameof(CpuAlert))]
    private IReadOnlyList<SensorGroup> _groups = [];
    /// <summary>
    /// Mesmos cartões e linhas entre amostras: os controles não são recriados, então o foco por teclado e o tooltip
    /// continuam no elemento em que estavam. Só a leitura de cada linha muda.
    /// </summary>
    public ObservableCollection<SensorGroupRow> Rows { get; } = [];

    partial void OnGroupsChanged(IReadOnlyList<SensorGroup> value) =>
        SensorGroupRow.Reconcile(Rows, value.OrderBy(SensorGroupRow.Rank).ToArray());

    /// <summary>Linha ainda exibida; usada pela página para devolver o foco depois de uma atualização.</summary>
    internal bool Contains(SensorRow row) =>
        Rows.Any(group => group.Readings.Contains(row) || group.CpuCoreReadings.Contains(row) || group.TechnicalReadings.Contains(row));

    [ObservableProperty] private IReadOnlyList<SensorNotice> _notices = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HostSampleTime), nameof(HasHostSample), nameof(CanRestartForSensors),
        nameof(MonitoringStatus), nameof(MonitoringDescription))]
    private SensorHostTelemetry? _host;
    public DateTime? HostSampleTime => Host?.SampleAt?.LocalDateTime;
    public bool HasHostSample => HostSampleTime.HasValue;
    [ObservableProperty] private string _status = LocalizationService.Source("Message.WaitingForTheFirstReading");

    // Counted in snapshots, not time: a CPU rate needs two samples and the first sensor read can come back empty.
    internal const int WarmupSnapshotLimit = 3;
    private int _warmupSnapshots;
    /// <summary>Full monitoring started and its first few snapshots have not all arrived; ends on pause or failure.</summary>
    [ObservableProperty] private bool _isWarmingUp;
    [ObservableProperty] private string _pauseLabel = LocalizationService.Source("Message.Pause");

    public void SetActive(bool active)
    {
        if (_closed || _active == active) return;
        _active = active;
        ApplyState();
    }

    public Task CloseAsync()
    {
        _closed = true;
        _processSample = null;
        _widgetSample = null;
        _diagnosisSample = null;
        _monitor?.Cancel();
        return _running;
    }

    [RelayCommand]
    private void TogglePause()
    {
        if (_closed) return;
        _pausedByUser = !_pausedByUser;
        PauseLabel = _pausedByUser ? LocalizationService.Source("Message.Resume") : LocalizationService.Source("Message.Pause");
        ApplyState();
    }

    private void ApplyState()
    {
        var full = FullMonitoring;
        var widget = _widgetSample is not null;
        var processes = _processSample is not null;
        var wasFull = ((SensorDemand)Volatile.Read(ref _demand) & SensorDemand.Full) != 0;
        if (full && !wasFull) { _warmupSnapshots = 0; IsWarmingUp = true; }
        else if (!full) IsWarmingUp = false;
        Volatile.Write(ref _demand, (int)(SensorDemand.Common | (full ? SensorDemand.Full : 0) |
            (widget ? SensorDemand.Widget : 0) | (processes ? SensorDemand.Processes : 0) |
            (_diagnosisSample is not null ? SensorDemand.Processes | SensorDemand.Diagnosis : 0)));
        if (!full)
        {
            if (!widget && !processes) _monitor?.Cancel();
            Host = null;
            if (wasFull)
            {
                _thermal.Interrupt();
                Groups = Groups.Where(g => !g.Id.StartsWith("board/temperature", StringComparison.Ordinal)
                    && !g.Readings.Concat(g.CpuCoreReadings).Any(r => r.Source == HostTemperatures.Source)).ToArray();
            }
            Status = _pausedByUser ? LocalizationService.Source("Message.MonitoringPaused") : LocalizationService.Source("Message.MonitoringPausedWhileTheWindowIsInactive");
            if (!widget && !processes) return;
        }
        if (_monitor is { IsCancellationRequested: false }) return;
        var previous = _running;
        var monitor = new CancellationTokenSource();
        _monitor = monitor;
        if (full) Status = LocalizationService.Source("Message.WaitingForAReading");
        _running = MonitorAsync(previous, monitor);
    }

    private async Task MonitorAsync(Task previous, CancellationTokenSource monitor)
    {
        var token = monitor.Token;
        try
        {
            await previous;
            token.ThrowIfCancellationRequested();
            var snapshots = scheduler is SensorScheduler shared
                ? shared.ObserveAsync(token, () => (SensorDemand)Volatile.Read(ref _demand))
                : scheduler.ObserveAsync(token);
            await foreach (var snapshot in snapshots)
            {
                if (token.IsCancellationRequested) break;
                _widgetSample?.Invoke(snapshot.ProcessGpu is null ? snapshot : snapshot with { ProcessGpu = null });
                _processSample?.Invoke(snapshot);
                _diagnosisSample?.Invoke(snapshot);
                if (!FullMonitoring) continue;
                SnapshotAt = snapshot.UpdatedAt;
                if (IsWarmingUp && ++_warmupSnapshots >= WarmupSnapshotLimit) IsWarmingUp = false;
                Groups = _thermal.Annotate(snapshot.Groups, snapshot.UpdatedAt);
                Notices = snapshot.Notices;
                Host = snapshot.Host;
                Status = Groups.Count == 0 ? LocalizationService.Source("Message.NoReadingsAreAvailableInThisSession") : "";
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("sensors.monitor", e, "monitoring can be retried");
            IsWarmingUp = false;
            if (!token.IsCancellationRequested) Status = LocalizationService.Source("Message.CouldNotStartOrRefreshMonitoringSelectPause");
        }
        finally
        {
            if (ReferenceEquals(_monitor, monitor)) _monitor = null;
            monitor.Dispose();
        }
    }
}
