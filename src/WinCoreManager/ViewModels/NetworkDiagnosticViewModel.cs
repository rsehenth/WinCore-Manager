using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.Network.Diagnostics.SpeedTest;

namespace WinCoreManager.ViewModels;

public sealed partial class NetworkDiagnosticViewModel : ViewModelBase
{
    private const string RunningStatusKey = "Network.Diagnostics.Status.Running";
    private const string CompletedStatusKey = "Network.Diagnostics.Status.Completed";
    private const string CancelledStatusKey = "Network.Diagnostics.Status.Cancelled";
    private const string FailedStatusKey = "Network.Diagnostics.Status.Failed";
    private const string BusyStatusKey = "Network.Diagnostics.Status.Busy";
    private const string IdleStatusKey = "Network.Diagnostics.Status.Idle";

    private readonly NetworkAdapterCatalogService _adapters;
    private readonly INetworkAdapterDetailProvider _details;
    private readonly ConnectivityDiagnosticEngine _connectivity;
    private readonly StabilityMonitorEngine _monitor;
    private readonly TracerouteEngine _traceroute;
    private readonly NetworkSpeedTestService _speedTest;
    private readonly NetworkDiagnosticHistoryStore _history;
    private readonly Dispatcher? _uiDispatcher;

    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _detailCts;
    private Task? _activeTask;
    private bool _suppressAdapterReset;
    private AdapterDetailInfo? _adapterDetail;
    private ConnectivityDiagnosticResult? _connectivityResult;
    private StabilityMonitorResult? _monitorResult;
    private TracerouteResult? _tracerouteResult;
    private SpeedTestResult? _speedResult;
    private readonly List<double?> _monitorLiveSeries = [];
    private int _monitorLiveCount;
    private string _connectivityStatusKey = IdleStatusKey;
    private string _connectivityReasonCode = string.Empty;
    private string _monitorStatusKey = IdleStatusKey;
    private string _monitorReasonCode = string.Empty;
    private string _tracerouteStatusKey = IdleStatusKey;
    private string _tracerouteReasonCode = string.Empty;
    private string _speedStatusKey = IdleStatusKey;
    private string _speedReasonCode = string.Empty;
    private string _actionFeedbackKey = string.Empty;
    private object?[] _actionFeedbackArgs = [];

    internal NetworkDiagnosticViewModel(
        NetworkAdapterCatalogService adapters,
        INetworkAdapterDetailProvider details,
        ConnectivityDiagnosticEngine connectivity,
        StabilityMonitorEngine monitor,
        TracerouteEngine traceroute,
        NetworkSpeedTestService speedTest,
        NetworkDiagnosticHistoryStore history)
    {
        _adapters = adapters;
        _details = details;
        _connectivity = connectivity;
        _monitor = monitor;
        _traceroute = traceroute;
        _speedTest = speedTest;
        _history = history;
        if (Application.Current is { Dispatcher: var dispatcher } && dispatcher.CheckAccess())
            _uiDispatcher = dispatcher;

        Title = LocalizationService.Source("Network.Diagnostics.Title");
        LocalizationService.Current.PropertyChanged += OnLocalizationChanged;
        ApplyStaticTexts();
        LoadAdapters();
        UpdateAdapterDetailPresentation();
        UpdateConnectivityResultPresentation();
        UpdateMonitorResultPresentation();
        UpdateTracerouteResultPresentation();
        UpdateSpeedResultPresentation();
        UpdateAllStatusTexts();
        RebuildFindings();
        ActionFeedbackText = string.Empty;
    }

    public ObservableCollection<NetworkAdapterChoice> Adapters { get; } = [];
    public ObservableCollection<DiagnosticCheckRow> ConnectivityChecks { get; } = [];
    public ObservableCollection<TracerouteHopRow> TracerouteHops { get; } = [];
    public ObservableCollection<DiagnosticFindingRow> Findings { get; } = [];

    internal NetworkDiagnosticHistoryStore HistoryStore => _history;

    internal Func<string, string, string?>? PickSavePath { get; set; }
    internal Func<string, bool>? CopyText { get; set; }
    internal Func<string, string, bool>? Confirm { get; set; }
    internal Func<Uri, bool>? LaunchUri { get; set; }
    internal Action? OpenHistory { get; set; }

    [ObservableProperty] private NetworkAdapterChoice? _selectedAdapter;
    [ObservableProperty] private string _adapterNameText = string.Empty;
    [ObservableProperty] private string _adapterDescriptionText = string.Empty;
    [ObservableProperty] private string _adapterKindText = string.Empty;
    [ObservableProperty] private string _adapterStatusText = string.Empty;
    [ObservableProperty] private string _adapterIpv4Text = string.Empty;
    [ObservableProperty] private string _adapterIpv6Text = string.Empty;
    [ObservableProperty] private string _adapterGatewayText = string.Empty;
    [ObservableProperty] private string _adapterDnsText = string.Empty;
    [ObservableProperty] private string _adapterManufacturerText = string.Empty;
    [ObservableProperty] private string _adapterDhcpText = string.Empty;
    [ObservableProperty] private string _adapterReceiveSpeedText = string.Empty;
    [ObservableProperty] private string _adapterTransmitSpeedText = string.Empty;
    [ObservableProperty] private string _adapterErrorsText = string.Empty;
    [ObservableProperty] private string _adapterWifiSignalText = string.Empty;
    [ObservableProperty] private string _adapterWifiFrequencyText = string.Empty;
    [ObservableProperty] private string _adapterWifiChannelText = string.Empty;
    [ObservableProperty] private string _adapterWifiStandardText = string.Empty;
    [ObservableProperty] private string _adapterNoticeText = string.Empty;
    [ObservableProperty] private bool _hasSelectedAdapter;
    [ObservableProperty] private bool _hasAdapterNotice;
    [ObservableProperty] private bool _hasWifiDetails;

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isConnectivityRunning;
    [ObservableProperty] private bool _isMonitorRunning;
    [ObservableProperty] private bool _isTracerouteRunning;
    [ObservableProperty] private bool _isSpeedTestRunning;
    [ObservableProperty] private string _actionFeedbackText = string.Empty;

    [ObservableProperty] private string _connectivityStatusText = string.Empty;
    [ObservableProperty] private string _connectivityStatusTone = "Neutral";
    [ObservableProperty] private double _connectivityProgress;
    [ObservableProperty] private string _connectivityProgressText = string.Empty;
    [ObservableProperty] private string _connectivityLatencyText = "—";
    [ObservableProperty] private string _connectivityLatencyStatsText = "—";
    [ObservableProperty] private string _connectivityLossText = "—";
    [ObservableProperty] private string _connectivityJitterText = "—";
    [ObservableProperty] private string _connectivityInterruptionsText = "—";
    [ObservableProperty] private string _connectivityElapsedText = "—";
    [ObservableProperty] private bool _hasConnectivityResult;

    [ObservableProperty] private MonitoringMode _selectedMonitoringMode = MonitoringMode.Quick;
    [ObservableProperty] private string _monitorModeDescriptionText = string.Empty;
    [ObservableProperty] private string _monitorStatusText = string.Empty;
    [ObservableProperty] private string _monitorStatusTone = "Neutral";
    [ObservableProperty] private double _monitorProgress;
    [ObservableProperty] private string _monitorElapsedText = "00:00";
    [ObservableProperty] private string _monitorRemainingText = "00:00";
    [ObservableProperty] private string _monitorLossText = "—";
    [ObservableProperty] private string _monitorJitterText = "—";
    [ObservableProperty] private string _monitorInterruptionsText = "—";
    [ObservableProperty] private string _monitorLatencyText = "—";
    [ObservableProperty] private IReadOnlyList<double?> _monitorChartValues = [];
    [ObservableProperty] private bool _hasMonitorResult;

    [ObservableProperty] private string _tracerouteTarget = string.Empty;
    [ObservableProperty] private string _tracerouteStatusText = string.Empty;
    [ObservableProperty] private string _tracerouteStatusTone = "Neutral";
    [ObservableProperty] private double _tracerouteProgress;
    [ObservableProperty] private string _tracerouteProgressText = string.Empty;
    [ObservableProperty] private string _tracerouteResultText = string.Empty;
    [ObservableProperty] private string _tracerouteElapsedText = "—";
    [ObservableProperty] private bool _hasTracerouteResult;

    [ObservableProperty] private SpeedTestProvider _selectedProvider = SpeedTestProvider.Cloudflare;
    [ObservableProperty] private string _speedStatusText = string.Empty;
    [ObservableProperty] private string _speedStatusTone = "Neutral";
    [ObservableProperty] private double _speedProgress;
    [ObservableProperty] private string _speedPhaseText = string.Empty;
    [ObservableProperty] private string _speedServerText = "—";
    [ObservableProperty] private string _speedDownloadText = "—";
    [ObservableProperty] private string _speedUploadText = "—";
    [ObservableProperty] private string _speedIdleLatencyText = "—";
    [ObservableProperty] private string _speedDownloadLoadedLatencyText = "—";
    [ObservableProperty] private string _speedUploadLoadedLatencyText = "—";
    [ObservableProperty] private string _speedJitterText = "—";
    [ObservableProperty] private string _speedPacketLossText = "—";
    [ObservableProperty] private string _speedBufferbloatText = "—";
    [ObservableProperty] private string _speedDurationText = "—";
    [ObservableProperty] private string _speedDataText = "—";
    [ObservableProperty] private bool _hasSpeedResult;
    [ObservableProperty] private bool _speedLimitedByCap;
    [ObservableProperty] private string _speedLimitedNoticeText = string.Empty;

    [ObservableProperty] private string _speedDataCapText = string.Empty;
    [ObservableProperty] private string _speedPrivacyText = string.Empty;
    [ObservableProperty] private string _speedMethodologyText = string.Empty;
    [ObservableProperty] private string _connectivityLimitationText = string.Empty;
    [ObservableProperty] private string _monitorLimitationText = string.Empty;
    [ObservableProperty] private string _tracerouteNoteText = string.Empty;
    [ObservableProperty] private string _linkDistinctionText = string.Empty;
    [ObservableProperty] private string _summaryCaveatText = string.Empty;
    [ObservableProperty] private string _summaryEmptyText = string.Empty;
    [ObservableProperty] private bool _hasFindings;

    public bool CanConfigure => !IsRunning;
    public bool CanCancel => IsRunning;
    public bool CanStartConnectivity => !IsRunning && SelectedAdapter is not null;
    public bool CanStartMonitor => !IsRunning && SelectedAdapter is not null;
    public bool CanStartTraceroute => !IsRunning && !string.IsNullOrWhiteSpace(TracerouteTarget);
    public bool CanStartSpeedTest => !IsRunning;
    public bool HasAnyResults => _connectivityResult is not null || _monitorResult is not null ||
        _tracerouteResult is not null || _speedResult is not null;
    public bool CanSaveOrExport => !IsRunning && HasAnyResults;

    public bool IsMonitorQuick
    {
        get => SelectedMonitoringMode == MonitoringMode.Quick;
        set { if (value) SelectedMonitoringMode = MonitoringMode.Quick; }
    }
    public bool IsMonitorComplete
    {
        get => SelectedMonitoringMode == MonitoringMode.Complete;
        set { if (value) SelectedMonitoringMode = MonitoringMode.Complete; }
    }
    public bool IsMonitorExtended
    {
        get => SelectedMonitoringMode == MonitoringMode.Extended;
        set { if (value) SelectedMonitoringMode = MonitoringMode.Extended; }
    }
    public bool IsCloudflareSelected
    {
        get => SelectedProvider == SpeedTestProvider.Cloudflare;
        set { if (value) SelectedProvider = SpeedTestProvider.Cloudflare; }
    }
    public bool IsLibreSpeedSelected
    {
        get => SelectedProvider == SpeedTestProvider.LibreSpeed;
        set { if (value) SelectedProvider = SpeedTestProvider.LibreSpeed; }
    }

    partial void OnSelectedAdapterChanged(NetworkAdapterChoice? value)
    {
        OnPropertyChanged(nameof(CanStartConnectivity));
        OnPropertyChanged(nameof(CanStartMonitor));
        if (_suppressAdapterReset) return;
        ClearAllResults();
        UpdateAdapterDetailPresentation();
        _ = LoadAdapterDetailsAsync(value?.Adapter);
    }

    partial void OnTracerouteTargetChanged(string value)
    {
        OnPropertyChanged(nameof(CanStartTraceroute));
    }

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(CanConfigure));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanStartConnectivity));
        OnPropertyChanged(nameof(CanStartMonitor));
        OnPropertyChanged(nameof(CanStartTraceroute));
        OnPropertyChanged(nameof(CanStartSpeedTest));
        OnPropertyChanged(nameof(CanSaveOrExport));
    }

    partial void OnSelectedMonitoringModeChanged(MonitoringMode value)
    {
        OnPropertyChanged(nameof(IsMonitorQuick));
        OnPropertyChanged(nameof(IsMonitorComplete));
        OnPropertyChanged(nameof(IsMonitorExtended));
        UpdateMonitorModeText();
    }

    partial void OnSelectedProviderChanged(SpeedTestProvider value)
    {
        OnPropertyChanged(nameof(IsCloudflareSelected));
        OnPropertyChanged(nameof(IsLibreSpeedSelected));
    }

    private void LoadAdapters(IReadOnlyList<AdapterInfo>? source = null, string? preserveId = null)
    {
        var adapters = source ?? _adapters.GetAdapters();
        var currentId = preserveId ?? SelectedAdapter?.Adapter.Id;
        _suppressAdapterReset = true;
        try
        {
            Adapters.Clear();
            foreach (var adapter in adapters) Adapters.Add(new NetworkAdapterChoice(adapter));
            var selected = NetworkAdapterCatalogService.FindById(adapters, currentId) ??
                NetworkAdapterCatalogService.SelectDefault(adapters);
            SelectedAdapter = selected is null ? null : Adapters.FirstOrDefault(choice => choice.Adapter.Id == selected.Id);
        }
        finally
        {
            _suppressAdapterReset = false;
        }
        UpdateAdapterDetailPresentation();
        _ = LoadAdapterDetailsAsync(SelectedAdapter?.Adapter);
    }

    [RelayCommand]
    private void ReloadAdapters()
    {
        if (IsRunning) return;
        LoadAdapters();
    }

    private async Task LoadAdapterDetailsAsync(AdapterInfo? adapter)
    {
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        _detailCts = null;
        if (adapter is null)
        {
            _adapterDetail = null;
            UpdateAdapterDetailPresentation();
            RebuildFindings();
            return;
        }
        var cts = new CancellationTokenSource();
        _detailCts = cts;
        try
        {
            var detail = await _details.ReadAsync(adapter, cts.Token).ConfigureAwait(true);
            if (!cts.IsCancellationRequested && SelectedAdapter?.Adapter.Id == adapter.Id)
            {
                _adapterDetail = detail;
                UpdateAdapterDetailPresentation();
                RebuildFindings();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.diagnostics.details", ex, "adapter details unavailable");
        }
        finally
        {
            if (ReferenceEquals(_detailCts, cts))
            {
                _detailCts = null;
                cts.Dispose();
            }
        }
    }

    private void UpdateAdapterDetailPresentation()
    {
        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        var adapter = SelectedAdapter?.Adapter;
        var detail = _adapterDetail is not null && adapter is not null &&
                     string.Equals(_adapterDetail.Adapter.Id, adapter.Id, StringComparison.Ordinal)
            ? _adapterDetail
            : null;
        HasSelectedAdapter = adapter is not null;
        HasWifiDetails = detail?.Wifi is not null;
        if (adapter is null)
        {
            AdapterNameText = loc["Network.Adapter.None"];
            AdapterDescriptionText = "—";
            AdapterKindText = "—";
            AdapterStatusText = "—";
            AdapterIpv4Text = "—";
            AdapterIpv6Text = "—";
            AdapterGatewayText = "—";
            AdapterDnsText = "—";
            AdapterManufacturerText = "—";
            AdapterDhcpText = "—";
            AdapterReceiveSpeedText = "—";
            AdapterTransmitSpeedText = "—";
            AdapterErrorsText = "—";
            AdapterWifiSignalText = "—";
            AdapterWifiFrequencyText = "—";
            AdapterWifiChannelText = "—";
            AdapterWifiStandardText = "—";
            AdapterNoticeText = string.Empty;
            HasAdapterNotice = false;
            return;
        }

        var unavailable = loc["Network.Diagnostics.Unavailable"];
        AdapterNameText = adapter.Name;
        AdapterDescriptionText = string.IsNullOrWhiteSpace(adapter.Description) ? "—" : adapter.Description;
        AdapterKindText = loc[adapter.KindKey];
        AdapterStatusText = loc[adapter.StatusKey];
        AdapterIpv4Text = adapter.Ipv4Addresses.Count > 0
            ? string.Join(", ", adapter.Ipv4Addresses.Select(address => address.Text))
            : loc["Network.Adapter.NoIpv4"];
        AdapterIpv6Text = adapter.Ipv6Addresses.Count > 0
            ? string.Join(", ", adapter.Ipv6Addresses.Select(address => address.Text))
            : loc["Network.Adapter.NoIpv6"];
        AdapterGatewayText = adapter.Gateways.Count > 0
            ? string.Join(", ", adapter.Gateways.Select(gateway => gateway.ToString()))
            : loc["Network.Adapter.NoGateway"];
        AdapterDnsText = adapter.DnsServerAddresses.Count > 0
            ? string.Join(", ", adapter.DnsServerAddresses.Select(address => address.ToString()))
            : loc["Network.Dns.Adapter.NoDns"];
        AdapterManufacturerText = string.IsNullOrWhiteSpace(detail?.Manufacturer) ? unavailable : detail!.Manufacturer!;
        AdapterDhcpText = detail?.DhcpEnabled switch
        {
            true => loc["Network.Diagnostics.Adapter.DhcpEnabled"],
            false => loc["Network.Diagnostics.Adapter.DhcpStatic"],
            _ => unavailable,
        };
        AdapterReceiveSpeedText = DiagnosticText.FormatLinkSpeed(detail?.ReceiveLinkSpeedBps, culture);
        AdapterTransmitSpeedText = DiagnosticText.FormatLinkSpeed(detail?.TransmitLinkSpeedBps, culture);
        AdapterErrorsText = detail is null ||
            (detail.IncomingErrors is null && detail.OutgoingErrors is null &&
             detail.IncomingDiscards is null && detail.OutgoingDiscards is null)
            ? unavailable
            : loc.Format("Network.Diagnostics.Adapter.ErrorsDiscards",
                FormatCount(detail.IncomingErrors, culture), FormatCount(detail.OutgoingErrors, culture),
                FormatCount(detail.IncomingDiscards, culture), FormatCount(detail.OutgoingDiscards, culture));
        if (detail?.Wifi is { } wifi)
        {
            AdapterWifiSignalText = $"{wifi.SignalQualityPercent.ToString(culture)} %";
            AdapterWifiFrequencyText = wifi.FrequencyMHz is { } frequency ? $"{frequency.ToString(culture)} MHz" : unavailable;
            AdapterWifiChannelText = wifi.Channel is { } channel ? channel.ToString(culture) : unavailable;
            AdapterWifiStandardText = DiagnosticText.WifiStandardText(wifi.Standard, culture);
        }
        else
        {
            AdapterWifiSignalText = unavailable;
            AdapterWifiFrequencyText = unavailable;
            AdapterWifiChannelText = unavailable;
            AdapterWifiStandardText = unavailable;
        }
        AdapterNoticeText = !adapter.IsUp
            ? loc["Network.Adapter.DownNotice"]
            : adapter.IsVpn
                ? loc["Network.Adapter.VpnNotice"]
                : adapter.IsVirtual
                    ? loc["Network.Adapter.VirtualNotice"]
                    : string.Empty;
        HasAdapterNotice = AdapterNoticeText.Length > 0;
    }

    private static string FormatCount(long? value, CultureInfo culture) =>
        value is { } number ? number.ToString("N0", culture) : "—";

    [RelayCommand]
    private async Task StartConnectivityAsync()
    {
        if (IsRunning) return;
        if (SelectedAdapter?.Adapter is not { } adapter)
        {
            SetActionFeedback("Network.Diagnostics.Error.NoAdapter");
            return;
        }
        var cts = BeginOperation();
        IsConnectivityRunning = true;
        _connectivityResult = null;
        ConnectivityChecks.Clear();
        HasConnectivityResult = false;
        ConnectivityProgress = 0;
        ConnectivityProgressText = string.Empty;
        SetConnectivityStatus(RunningStatusKey, "Info", null);
        try
        {
            _activeTask = ExecuteConnectivityAsync(adapter, cts.Token);
            await _activeTask.ConfigureAwait(true);
        }
        finally
        {
            IsConnectivityRunning = false;
            EndOperation();
            _activeTask = null;
        }
    }

    private async Task ExecuteConnectivityAsync(AdapterInfo adapter, CancellationToken token)
    {
        try
        {
            var progress = new InlineProgress<ConnectivityDiagnosticProgress>(update =>
                Dispatch(() => OnConnectivityProgress(update)));
            var result = await _connectivity.RunAsync(adapter, new ConnectivityDiagnosticOptions(), progress, token)
                .ConfigureAwait(true);
            ApplyConnectivityResult(result);
        }
        catch (OperationCanceledException)
        {
            SetConnectivityStatus(CancelledStatusKey, "Warning", "UserCancelled");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.diagnostics.connectivity.ui", ex, "connectivity diagnostic failed");
            SetConnectivityStatus(FailedStatusKey, "Danger", "UnexpectedError");
        }
    }

    private void OnConnectivityProgress(ConnectivityDiagnosticProgress update)
    {
        if (!IsConnectivityRunning) return;
        UpdateChecks(update.Checks);
        ConnectivityProgress = update.TotalSamples > 0
            ? Math.Clamp(update.CompletedSamples * 100.0 / update.TotalSamples, 0, 100)
            : 0;
        ConnectivityProgressText = LocalizationService.Current.Format("Network.Diagnostics.Progress.Samples",
            update.CompletedSamples, update.TotalSamples);
    }

    private void ApplyConnectivityResult(ConnectivityDiagnosticResult result)
    {
        _connectivityResult = result;
        UpdateChecks(result.Checks);
        var (key, tone) = result.State switch
        {
            DiagnosticRunState.Completed when result.Reason == "TimeLimit" =>
                ("Network.Diagnostics.Status.TimeLimit", "Warning"),
            DiagnosticRunState.Completed => (CompletedStatusKey, "Success"),
            DiagnosticRunState.Cancelled => (CancelledStatusKey, "Warning"),
            DiagnosticRunState.Busy => (BusyStatusKey, "Warning"),
            _ => (FailedStatusKey, "Danger"),
        };
        SetConnectivityStatus(key, tone, result.Reason);
        UpdateConnectivityResultPresentation();
        RebuildFindings();
        OnPropertyChanged(nameof(HasAnyResults));
        OnPropertyChanged(nameof(CanSaveOrExport));
    }

    private void UpdateChecks(IReadOnlyList<DiagnosticCheck> checks)
    {
        ConnectivityChecks.Clear();
        foreach (var check in checks) ConnectivityChecks.Add(new DiagnosticCheckRow(check));
        HasConnectivityResult = checks.Count > 0;
    }

    private void UpdateConnectivityResultPresentation()
    {
        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        var result = _connectivityResult;
        if (result is null)
        {
            ConnectivityLatencyText = "—";
            ConnectivityLatencyStatsText = "—";
            ConnectivityLossText = "—";
            ConnectivityJitterText = "—";
            ConnectivityInterruptionsText = "—";
            ConnectivityElapsedText = "—";
            return;
        }
        ConnectivityLatencyText = DiagnosticText.FormatLatencySummary(result.Latency, culture);
        ConnectivityLatencyStatsText = loc.Format("Network.Diagnostics.Metrics.LatencyStats",
            DiagnosticText.FormatMs(result.Latency.MinMs, culture),
            DiagnosticText.FormatMs(result.Latency.MeanMs, culture),
            DiagnosticText.FormatMs(result.Latency.MedianMs, culture),
            DiagnosticText.FormatMs(result.Latency.MaxMs, culture));
        ConnectivityLossText = DiagnosticText.FormatPercent(result.Latency.LossPercent, culture);
        ConnectivityJitterText = DiagnosticText.FormatMs(result.Latency.JitterMs, culture);
        ConnectivityInterruptionsText = result.Interruptions.ToString(culture);
        ConnectivityElapsedText = $"{result.Elapsed.TotalSeconds.ToString("0.0", culture)} s";
        if (result.State == DiagnosticRunState.Completed)
        {
            ConnectivityProgress = 100;
            ConnectivityProgressText = LocalizationService.Current.Format("Network.Diagnostics.Progress.Samples",
                result.Latency.Sent, result.Latency.Sent);
        }
        else
        {
            ConnectivityProgressText = LocalizationService.Current.Format("Network.Diagnostics.Progress.Samples",
                result.Latency.Sent, result.Latency.Sent);
        }
    }

    [RelayCommand]
    private async Task StartMonitorAsync()
    {
        if (IsRunning) return;
        if (SelectedAdapter?.Adapter is not { } adapter)
        {
            SetActionFeedback("Network.Diagnostics.Error.NoAdapter");
            return;
        }
        var cts = BeginOperation();
        IsMonitorRunning = true;
        _monitorResult = null;
        _monitorLiveSeries.Clear();
        _monitorLiveCount = 0;
        MonitorChartValues = [];
        HasMonitorResult = false;
        MonitorProgress = 0;
        MonitorElapsedText = "00:00";
        var planned = StabilityMonitorOptions.ForMode(SelectedMonitoringMode, adapter).Duration;
        MonitorRemainingText = FormatDuration(planned);
        MonitorLossText = "—";
        MonitorJitterText = "—";
        MonitorInterruptionsText = "—";
        MonitorLatencyText = "—";
        SetMonitorStatus(RunningStatusKey, "Info", null);
        try
        {
            _activeTask = ExecuteMonitorAsync(adapter, cts.Token);
            await _activeTask.ConfigureAwait(true);
        }
        finally
        {
            IsMonitorRunning = false;
            EndOperation();
            _activeTask = null;
        }
    }

    private async Task ExecuteMonitorAsync(AdapterInfo adapter, CancellationToken token)
    {
        try
        {
            var options = StabilityMonitorOptions.ForMode(SelectedMonitoringMode, adapter);
            var progress = new InlineProgress<StabilityMonitorProgress>(update =>
                Dispatch(() => OnMonitorProgress(update)));
            var result = await _monitor.RunAsync(adapter, options, progress, token).ConfigureAwait(true);
            ApplyMonitorResult(result);
        }
        catch (OperationCanceledException)
        {
            SetMonitorStatus(CancelledStatusKey, "Warning", "UserCancelled");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.diagnostics.monitor.ui", ex, "stability monitor failed");
            SetMonitorStatus(FailedStatusKey, "Danger", "UnexpectedError");
        }
    }

    private void OnMonitorProgress(StabilityMonitorProgress update)
    {
        if (!IsMonitorRunning) return;
        MonitorProgress = update.Fraction * 100;
        MonitorElapsedText = FormatDuration(update.Elapsed);
        MonitorRemainingText = FormatDuration(update.Remaining);
        MonitorLossText = DiagnosticText.FormatPercent(update.LossPercent, LocalizationService.Current.Culture);
        MonitorJitterText = DiagnosticText.FormatMs(update.JitterMs, LocalizationService.Current.Culture);
        MonitorInterruptionsText = update.Interruptions.ToString(LocalizationService.Current.Culture);
        MonitorLatencyText = DiagnosticText.FormatMs(update.LastRttMs, LocalizationService.Current.Culture);
        if (update.Samples > _monitorLiveCount)
        {
            _monitorLiveSeries.Add(update.LastRttMs);
            _monitorLiveCount = update.Samples;
            MonitorChartValues = _monitorLiveSeries.ToArray();
        }
        HasMonitorResult = update.Samples > 0;
    }

    private void ApplyMonitorResult(StabilityMonitorResult result)
    {
        _monitorResult = result;
        _monitorLiveSeries.Clear();
        _monitorLiveSeries.AddRange(result.Samples.Select(sample => sample.RttMs));
        _monitorLiveCount = result.Samples.Count;
        MonitorChartValues = _monitorLiveSeries.ToArray();
        var (key, tone) = result.Status switch
        {
            StabilityMonitorStatus.Completed => (CompletedStatusKey, "Success"),
            StabilityMonitorStatus.Cancelled => (CancelledStatusKey, "Warning"),
            StabilityMonitorStatus.Interrupted => ("Network.Diagnostics.Status.Interrupted", "Warning"),
            StabilityMonitorStatus.Busy => (BusyStatusKey, "Warning"),
            _ => (FailedStatusKey, "Danger"),
        };
        SetMonitorStatus(key, tone, result.Reason);
        UpdateMonitorResultPresentation();
        RebuildFindings();
        OnPropertyChanged(nameof(HasAnyResults));
        OnPropertyChanged(nameof(CanSaveOrExport));
    }

    private void UpdateMonitorResultPresentation()
    {
        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        var result = _monitorResult;
        if (result is null)
        {
            MonitorElapsedText = "00:00";
            MonitorRemainingText = FormatDuration(StabilityMonitorOptions.ForMode(SelectedMonitoringMode,
                SelectedAdapter?.Adapter ?? new AdapterInfo()).Duration);
            MonitorLossText = "—";
            MonitorJitterText = "—";
            MonitorInterruptionsText = "—";
            MonitorLatencyText = "—";
            return;
        }
        MonitorProgress = result.PlannedDuration > TimeSpan.Zero
            ? Math.Clamp(result.Elapsed / result.PlannedDuration * 100, 0, 100)
            : 100;
        if (result.Status == StabilityMonitorStatus.Completed) MonitorProgress = 100;
        MonitorElapsedText = FormatDuration(result.Elapsed);
        MonitorRemainingText = FormatDuration(result.PlannedDuration - result.Elapsed);
        MonitorLossText = DiagnosticText.FormatPercent(result.LossPercent, culture);
        MonitorJitterText = DiagnosticText.FormatMs(result.JitterMs, culture);
        MonitorInterruptionsText = result.Interruptions.ToString(culture);
        MonitorLatencyText = DiagnosticText.FormatLatencySummary(result.Latency, culture);
        HasMonitorResult = result.Samples.Count > 0 || result.Status == StabilityMonitorStatus.Completed;
    }

    [RelayCommand]
    private async Task StartTracerouteAsync()
    {
        if (IsRunning) return;
        var target = TracerouteTarget.Trim();
        if (target.Length == 0)
        {
            SetActionFeedback("Network.Diagnostics.Error.TargetRequired");
            return;
        }
        var cts = BeginOperation();
        IsTracerouteRunning = true;
        _tracerouteResult = null;
        TracerouteHops.Clear();
        HasTracerouteResult = false;
        TracerouteProgress = 0;
        TracerouteProgressText = string.Empty;
        TracerouteResultText = string.Empty;
        TracerouteElapsedText = "—";
        SetTracerouteStatus(RunningStatusKey, "Info", null);
        try
        {
            _activeTask = ExecuteTracerouteAsync(target, cts.Token);
            await _activeTask.ConfigureAwait(true);
        }
        finally
        {
            IsTracerouteRunning = false;
            EndOperation();
            _activeTask = null;
        }
    }

    private async Task ExecuteTracerouteAsync(string target, CancellationToken token)
    {
        try
        {
            var progress = new InlineProgress<TracerouteProgress>(update =>
                Dispatch(() => OnTracerouteProgress(update)));
            var result = await _traceroute.RunAsync(target, new TracerouteDiagnosticOptions(), progress, token)
                .ConfigureAwait(true);
            ApplyTracerouteResult(result);
        }
        catch (OperationCanceledException)
        {
            SetTracerouteStatus(CancelledStatusKey, "Warning", "UserCancelled");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.diagnostics.traceroute.ui", ex, "traceroute failed");
            SetTracerouteStatus(FailedStatusKey, "Danger", "UnexpectedError");
        }
    }

    private void OnTracerouteProgress(TracerouteProgress update)
    {
        if (!IsTracerouteRunning) return;
        TracerouteProgress = update.MaxHops > 0 ? Math.Clamp(update.CompletedHops * 100.0 / update.MaxHops, 0, 100) : 0;
        TracerouteProgressText = LocalizationService.Current.Format("Network.Diagnostics.Progress.Hops",
            update.CompletedHops, update.MaxHops);
        if (update.Hop is { } hop)
        {
            var existing = TracerouteHops.FirstOrDefault(row => row.Hop.Hop == hop.Hop);
            if (existing is not null)
            {
                var index = TracerouteHops.IndexOf(existing);
                TracerouteHops[index] = new TracerouteHopRow(hop);
            }
            else
            {
                TracerouteHops.Add(new TracerouteHopRow(hop));
            }
            HasTracerouteResult = TracerouteHops.Count > 0;
        }
    }

    private void ApplyTracerouteResult(TracerouteResult result)
    {
        _tracerouteResult = result;
        TracerouteHops.Clear();
        foreach (var hop in result.Hops) TracerouteHops.Add(new TracerouteHopRow(hop));
        HasTracerouteResult = result.Hops.Count > 0 || result.Status != TracerouteResultStatus.Busy;
        var (key, tone) = result.Status switch
        {
            TracerouteResultStatus.DestinationReached => (CompletedStatusKey, "Success"),
            TracerouteResultStatus.Unreachable => ("Network.Diagnostics.Status.Unreachable", "Danger"),
            TracerouteResultStatus.Busy => (BusyStatusKey, "Warning"),
            TracerouteResultStatus.Cancelled => (CancelledStatusKey, "Warning"),
            TracerouteResultStatus.Failed or TracerouteResultStatus.ResolutionFailed =>
                (FailedStatusKey, "Danger"),
            _ => (CompletedStatusKey, "Warning"),
        };
        SetTracerouteStatus(key, tone, result.Reason);
        UpdateTracerouteResultPresentation();
        RebuildFindings();
        OnPropertyChanged(nameof(HasAnyResults));
        OnPropertyChanged(nameof(CanSaveOrExport));
    }

    private void UpdateTracerouteResultPresentation()
    {
        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        var result = _tracerouteResult;
        if (result is null)
        {
            TracerouteResultText = string.Empty;
            TracerouteElapsedText = "—";
            return;
        }
        TracerouteResultText = loc[result.IsConclusive
            ? "Network.Diagnostics.Traceroute.Conclusive"
            : "Network.Diagnostics.Traceroute.Inconclusive"];
        TracerouteElapsedText = $"{result.Elapsed.TotalSeconds.ToString("0.0", culture)} s";
        if (result.Status != TracerouteResultStatus.Busy && result.Status != TracerouteResultStatus.Cancelled)
        {
            TracerouteProgress = 100;
            TracerouteProgressText = LocalizationService.Current.Format("Network.Diagnostics.Progress.Hops",
                result.Hops.Count, 30);
        }
    }

    [RelayCommand]
    private async Task StartSpeedTestAsync()
    {
        if (IsRunning) return;
        var provider = SelectedProvider;
        var cts = BeginOperation();
        IsSpeedTestRunning = true;
        _speedResult = null;
        HasSpeedResult = false;
        SpeedLimitedByCap = false;
        SpeedProgress = 0;
        SpeedPhaseText = string.Empty;
        SetSpeedStatus(RunningStatusKey, "Info", null);
        try
        {
            _activeTask = ExecuteSpeedTestAsync(provider, cts.Token);
            await _activeTask.ConfigureAwait(true);
        }
        finally
        {
            IsSpeedTestRunning = false;
            EndOperation();
            _activeTask = null;
        }
    }

    private async Task ExecuteSpeedTestAsync(SpeedTestProvider provider, CancellationToken token)
    {
        try
        {
            var progress = new InlineProgress<SpeedTestProgress>(update =>
                Dispatch(() => OnSpeedProgress(update)));
            var result = await _speedTest.RunAsync(provider, progress, token).ConfigureAwait(true);
            ApplySpeedResult(result);
        }
        catch (OperationCanceledException)
        {
            SetSpeedStatus(CancelledStatusKey, "Warning", "UserCancelled");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.diagnostics.speed.ui", ex, "speed test failed");
            SetSpeedStatus(FailedStatusKey, "Danger", "UnexpectedError");
        }
    }

    private void OnSpeedProgress(SpeedTestProgress update)
    {
        if (!IsSpeedTestRunning) return;
        var loc = LocalizationService.Current;
        SpeedProgress = update.Fraction * 100;
        SpeedPhaseText = loc[update.Phase switch
        {
            SpeedTestPhase.Preparing => "Network.Diagnostics.Speed.Phase.Preparing",
            SpeedTestPhase.Latency => "Network.Diagnostics.Speed.Phase.Latency",
            SpeedTestPhase.Download => "Network.Diagnostics.Speed.Phase.Download",
            SpeedTestPhase.Upload => "Network.Diagnostics.Speed.Phase.Upload",
            SpeedTestPhase.Completed => "Network.Diagnostics.Speed.Phase.Completed",
            _ => "Network.Diagnostics.Speed.Phase.Idle",
        }];
        if (update.DownloadMbps is not null)
            SpeedDownloadText = DiagnosticText.FormatMbps(update.DownloadMbps, loc.Culture);
        if (update.UploadMbps is not null)
            SpeedUploadText = DiagnosticText.FormatMbps(update.UploadMbps, loc.Culture);
        if (update.IdleLatencyMs is not null)
            SpeedIdleLatencyText = DiagnosticText.FormatMs(update.IdleLatencyMs, loc.Culture);
    }

    private void ApplySpeedResult(SpeedTestResult result)
    {
        _speedResult = result;
        var (key, tone) = result.Status switch
        {
            SpeedTestStatus.Completed => (CompletedStatusKey, "Success"),
            SpeedTestStatus.Cancelled => (CancelledStatusKey, "Warning"),
            SpeedTestStatus.Busy => (BusyStatusKey, "Warning"),
            _ => (FailedStatusKey, "Danger"),
        };
        SetSpeedStatus(key, tone, result.Reason);
        UpdateSpeedResultPresentation();
        RebuildFindings();
        OnPropertyChanged(nameof(HasAnyResults));
        OnPropertyChanged(nameof(CanSaveOrExport));
        if (result.Status != SpeedTestStatus.Busy)
            UpdateSpeedPhasePresentation(result.Status);
    }

    private void UpdateSpeedPhasePresentation(SpeedTestStatus status)
    {
        if (IsSpeedTestRunning) return;
        SpeedProgress = status == SpeedTestStatus.Completed ? 100 : 0;
        SpeedPhaseText = LocalizationService.Current[status switch
        {
            SpeedTestStatus.Completed => "Network.Diagnostics.Speed.Phase.Completed",
            SpeedTestStatus.Cancelled => "Network.Diagnostics.Status.Cancelled",
            SpeedTestStatus.Failed => "Network.Diagnostics.Status.Failed",
            _ => "Network.Diagnostics.Speed.Phase.Idle",
        }];
    }

    private void UpdateSpeedResultPresentation()
    {
        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        var result = _speedResult;
        if (result is null)
        {
            SpeedServerText = "—";
            SpeedDownloadText = "—";
            SpeedUploadText = "—";
            SpeedIdleLatencyText = "—";
            SpeedDownloadLoadedLatencyText = "—";
            SpeedUploadLoadedLatencyText = "—";
            SpeedJitterText = "—";
            SpeedPacketLossText = "—";
            SpeedBufferbloatText = "—";
            SpeedDurationText = "—";
            SpeedDataText = "—";
            SpeedLimitedByCap = false;
            SpeedLimitedNoticeText = string.Empty;
            return;
        }
        SpeedServerText = string.IsNullOrWhiteSpace(result.ServerName)
            ? result.ServerEndpoint ?? "—"
            : result.ServerEndpoint is { Length: > 0 } endpoint
                ? $"{result.ServerName} ({endpoint})"
                : result.ServerName!;
        SpeedDownloadText = DiagnosticText.FormatMbps(result.DownloadMbps, culture);
        SpeedUploadText = DiagnosticText.FormatMbps(result.UploadMbps, culture);
        SpeedIdleLatencyText = DiagnosticText.FormatMs(result.IdleLatencyMs, culture);
        SpeedDownloadLoadedLatencyText = DiagnosticText.FormatMs(result.DownloadLoadedLatencyMs, culture);
        SpeedUploadLoadedLatencyText = DiagnosticText.FormatMs(result.UploadLoadedLatencyMs, culture);
        SpeedJitterText = DiagnosticText.FormatMs(result.JitterMs, culture);
        SpeedPacketLossText = result.PacketLossPercent is { } loss
            ? DiagnosticText.FormatPercent(loss, culture)
            : loc["Network.Diagnostics.Metric.Unavailable"];
        SpeedBufferbloatText = DiagnosticText.FormatMs(result.BufferbloatMs, culture);
        SpeedDurationText = $"{result.Duration.TotalSeconds.ToString("0.0", culture)} s";
        SpeedDataText = $"{DiagnosticText.FormatBytesSummary(result.DownloadedBytes, result.UploadedBytes, culture)} · {DiagnosticText.FormatBytes(result.DataCapBytes, culture)}";
        SpeedLimitedByCap = result.LimitedByCap;
        SpeedLimitedNoticeText = result.LimitedByCap
            ? loc.Format("Network.Diagnostics.Speed.LimitedByCap", DiagnosticText.FormatBytes(result.DataCapBytes, culture))
            : string.Empty;
        HasSpeedResult = result.Status != SpeedTestStatus.Busy || HasAnyResults;
    }

    [RelayCommand]
    private void Cancel()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    [RelayCommand]
    private void OpenHistoryWindow() => OpenHistory?.Invoke();

    [RelayCommand]
    private void SaveToHistory()
    {
        if (IsRunning) return;
        var snapshot = BuildSnapshot();
        if (snapshot is null)
        {
            SetActionFeedback("Network.Diagnostics.History.Empty");
            return;
        }
        try
        {
            _history.Save(snapshot);
            SetActionFeedback("Network.Diagnostics.History.Saved");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            DiagnosticTrace.Operation("network.diagnostics.history.save", ex, "failed to save diagnostic history");
            SetActionFeedback("Network.Diagnostics.History.SaveFailed");
        }
    }

    [RelayCommand]
    private Task ExportCsvAsync() => ExportAsync(csv: true);

    [RelayCommand]
    private Task ExportTxtAsync() => ExportAsync(csv: false);

    private async Task ExportAsync(bool csv)
    {
        if (IsRunning) return;
        var snapshot = BuildSnapshot();
        if (snapshot is null)
        {
            SetActionFeedback("Network.Diagnostics.Export.Empty");
            return;
        }
        var loc = LocalizationService.Current;
        var now = DateTime.Now;
        var name = csv
            ? NetworkReportExporter.SuggestedDiagnosticCsvName(now)
            : NetworkReportExporter.SuggestedDiagnosticTxtName(now);
        var filter = loc[csv ? "Network.Export.CsvFilter" : "Network.Export.TxtFilter"];
        var path = PickSavePath?.Invoke(name, filter);
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (csv)
                await NetworkReportExporter.WriteDiagnosticCsvAsync(path, snapshot, loc.Culture).ConfigureAwait(true);
            else
                await NetworkReportExporter.WriteDiagnosticTxtAsync(path, snapshot, loc.Culture, DateTimeOffset.Now)
                    .ConfigureAwait(true);
            SetActionFeedback("Network.Export.Saved", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            DiagnosticTrace.Operation("network.diagnostics.export", ex, "diagnostic report export failed");
            SetActionFeedback("Network.Export.Failed");
        }
    }

    [RelayCommand]
    private void OpenFast() => OpenExternalUri(new Uri("https://fast.com/"));

    [RelayCommand]
    private void OpenSpeedtest() => OpenExternalUri(new Uri("https://www.speedtest.net/pt"));

    internal static bool IsAllowedExternalUri(Uri? uri)
    {
        if (uri is not { IsAbsoluteUri: true } || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.Query.Length > 0 || uri.Fragment.Length > 0)
            return false;
        return (string.Equals(uri.Host, "fast.com", StringComparison.OrdinalIgnoreCase) &&
                uri.AbsolutePath == "/") ||
               (string.Equals(uri.Host, "www.speedtest.net", StringComparison.OrdinalIgnoreCase) &&
                uri.AbsolutePath == "/pt");
    }

    private void OpenExternalUri(Uri uri)
    {
        if (!IsAllowedExternalUri(uri))
        {
            SetActionFeedback("Network.Diagnostics.External.OpenFailed");
            return;
        }
        var opened = LaunchUri?.Invoke(uri) ?? false;
        SetActionFeedback(opened ? "Network.Diagnostics.External.Opened" : "Network.Diagnostics.External.OpenFailed");
    }

    internal void LoadHistoryRun(NetworkDiagnosticSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (IsRunning) return;
        _connectivityResult = snapshot.Checks.Count > 0
            ? new ConnectivityDiagnosticResult
            {
                AdapterId = snapshot.AdapterId,
                AdapterName = snapshot.AdapterName,
                AdapterAddress = snapshot.AdapterAddress,
                At = snapshot.At,
                State = snapshot.ConnectivityState,
                Reason = snapshot.ConnectivityReason,
                Checks = snapshot.Checks,
                Latency = snapshot.Latency,
                Interruptions = snapshot.Interruptions,
                Elapsed = snapshot.ConnectivityElapsed,
            }
            : null;
        _monitorResult = snapshot.Monitor;
        _tracerouteResult = snapshot.Traceroute;
        _speedResult = snapshot.SpeedTest;
        ConnectivityChecks.Clear();
        foreach (var check in snapshot.Checks) ConnectivityChecks.Add(new DiagnosticCheckRow(check));
        HasConnectivityResult = ConnectivityChecks.Count > 0;
        if (_connectivityResult is { } connectivity)
        {
            SetConnectivityStatus(ConnectivityStatusKey(connectivity.State),
                ConnectivityTone(connectivity.State), connectivity.Reason);
        }
        UpdateConnectivityResultPresentation();
        UpdateMonitorResultPresentation();
        if (_monitorResult is { } monitor)
        {
            SelectedMonitoringMode = monitor.Mode;
            MonitorChartValues = monitor.Samples.Select(sample => sample.RttMs).ToArray();
            SetMonitorStatus(StatusKey(monitor.Status), Tone(monitor.Status), monitor.Reason);
        }
        UpdateTracerouteResultPresentation();
        TracerouteHops.Clear();
        if (_tracerouteResult is { } trace)
        {
            foreach (var hop in trace.Hops) TracerouteHops.Add(new TracerouteHopRow(hop));
            HasTracerouteResult = true;
            SetTracerouteStatus(StatusKey(trace.Status), Tone(trace.Status), trace.Reason);
        }
        UpdateSpeedResultPresentation();
        if (_speedResult is { } speed)
        {
            SetSpeedStatus(StatusKey(speed.Status), Tone(speed.Status), speed.Reason);
            HasSpeedResult = true;
            UpdateSpeedPhasePresentation(speed.Status);
        }
        if (snapshot.Findings.Count > 0)
        {
            Findings.Clear();
            foreach (var finding in snapshot.Findings) Findings.Add(new DiagnosticFindingRow(finding));
            HasFindings = Findings.Count > 0;
        }
        else
        {
            RebuildFindings();
        }
        SetActionFeedback("Network.Diagnostics.History.Loaded",
            snapshot.At.ToLocalTime().ToString("g", LocalizationService.Current.Culture));
        OnPropertyChanged(nameof(HasAnyResults));
        OnPropertyChanged(nameof(CanSaveOrExport));
    }

    private NetworkDiagnosticSnapshot? BuildSnapshot()
    {
        if (!HasAnyResults) return null;
        var adapter = SelectedAdapter?.Adapter;
        var now = DateTimeOffset.Now;
        var findings = DiagnosticSummaryBuilder.Build(_adapterDetail, _connectivityResult, _monitorResult,
            _tracerouteResult, _speedResult, LocalizationService.Current.Culture);
        return new NetworkDiagnosticSnapshot
        {
            At = _connectivityResult?.At ?? _monitorResult?.At ?? _tracerouteResult?.At ?? _speedResult?.At ?? now,
            AdapterId = adapter?.Id ?? _connectivityResult?.AdapterId ?? _monitorResult?.AdapterId ?? string.Empty,
            AdapterName = adapter?.Name ?? _connectivityResult?.AdapterName ?? _monitorResult?.AdapterName ?? string.Empty,
            AdapterKind = adapter?.Kind.ToString() ?? string.Empty,
            AdapterAddress = adapter?.PrimaryIpv4Text ?? adapter?.PrimaryIpv6Text ??
                _connectivityResult?.AdapterAddress ?? string.Empty,
            Checks = _connectivityResult?.Checks ?? [],
            Latency = _connectivityResult?.Latency ?? _monitorResult?.Latency ?? LatencySummary.Empty,
            Interruptions = _connectivityResult?.Interruptions ?? 0,
            ConnectivityElapsed = _connectivityResult?.Elapsed ?? TimeSpan.Zero,
            ConnectivityState = _connectivityResult?.State ?? DiagnosticRunState.Completed,
            ConnectivityReason = _connectivityResult?.Reason,
            Monitor = _monitorResult,
            Traceroute = _tracerouteResult,
            SpeedTest = _speedResult,
            Findings = findings,
        };
    }

    private void RebuildFindings()
    {
        var findings = DiagnosticSummaryBuilder.Build(_adapterDetail, _connectivityResult, _monitorResult,
            _tracerouteResult, _speedResult, LocalizationService.Current.Culture);
        Findings.Clear();
        foreach (var finding in findings) Findings.Add(new DiagnosticFindingRow(finding));
        HasFindings = Findings.Count > 0;
    }

    private void ClearAllResults()
    {
        _connectivityResult = null;
        _monitorResult = null;
        _tracerouteResult = null;
        _speedResult = null;
        ConnectivityChecks.Clear();
        TracerouteHops.Clear();
        Findings.Clear();
        _monitorLiveSeries.Clear();
        _monitorLiveCount = 0;
        MonitorChartValues = [];
        HasConnectivityResult = false;
        HasMonitorResult = false;
        HasTracerouteResult = false;
        HasSpeedResult = false;
        HasFindings = false;
        SpeedLimitedByCap = false;
        SpeedLimitedNoticeText = string.Empty;
        UpdateConnectivityResultPresentation();
        UpdateMonitorResultPresentation();
        UpdateTracerouteResultPresentation();
        UpdateSpeedResultPresentation();
        SetConnectivityStatus(IdleStatusKey, "Neutral", null);
        SetMonitorStatus(IdleStatusKey, "Neutral", null);
        SetTracerouteStatus(IdleStatusKey, "Neutral", null);
        SetSpeedStatus(IdleStatusKey, "Neutral", null);
        OnPropertyChanged(nameof(HasAnyResults));
        OnPropertyChanged(nameof(CanSaveOrExport));
    }

    private CancellationTokenSource BeginOperation()
    {
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        IsRunning = true;
        return _cts;
    }

    private void EndOperation()
    {
        _cts?.Dispose();
        _cts = null;
        IsRunning = false;
    }

    internal async Task ShutdownAsync()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { }
        try { _detailCts?.Cancel(); }
        catch (ObjectDisposedException) { }
        var active = _activeTask;
        if (active is null) return;
        try { await active.WaitAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.diagnostics.shutdown", ex, "diagnostic shutdown incomplete");
        }
    }

    private void SetConnectivityStatus(string key, string tone, string? reason)
    {
        _connectivityStatusKey = key;
        _connectivityReasonCode = reason ?? string.Empty;
        ConnectivityStatusTone = tone;
        UpdateConnectivityStatusText();
    }

    private void SetMonitorStatus(string key, string tone, string? reason)
    {
        _monitorStatusKey = key;
        _monitorReasonCode = reason ?? string.Empty;
        MonitorStatusTone = tone;
        UpdateMonitorStatusText();
    }

    private void SetTracerouteStatus(string key, string tone, string? reason)
    {
        _tracerouteStatusKey = key;
        _tracerouteReasonCode = reason ?? string.Empty;
        TracerouteStatusTone = tone;
        UpdateTracerouteStatusText();
    }

    private void SetSpeedStatus(string key, string tone, string? reason)
    {
        _speedStatusKey = key;
        _speedReasonCode = reason ?? string.Empty;
        SpeedStatusTone = tone;
        UpdateSpeedStatusText();
    }

    private void UpdateAllStatusTexts()
    {
        UpdateConnectivityStatusText();
        UpdateMonitorStatusText();
        UpdateTracerouteStatusText();
        UpdateSpeedStatusText();
        if (_actionFeedbackKey.Length > 0)
            ActionFeedbackText = _actionFeedbackArgs.Length == 0
                ? LocalizationService.Current[_actionFeedbackKey]
                : LocalizationService.Current.Format(_actionFeedbackKey, _actionFeedbackArgs);
    }

    private void UpdateConnectivityStatusText() =>
        ConnectivityStatusText = ComposeStatus(_connectivityStatusKey, _connectivityReasonCode, speedReason: false);

    private void UpdateMonitorStatusText() =>
        MonitorStatusText = ComposeStatus(_monitorStatusKey, _monitorReasonCode, speedReason: false);

    private void UpdateTracerouteStatusText() =>
        TracerouteStatusText = ComposeStatus(_tracerouteStatusKey, _tracerouteReasonCode, speedReason: false);

    private void UpdateSpeedStatusText() =>
        SpeedStatusText = ComposeStatus(_speedStatusKey, _speedReasonCode, speedReason: true);

    private static string ComposeStatus(string key, string reason, bool speedReason)
    {
        var loc = LocalizationService.Current;
        var text = loc[key];
        if (string.IsNullOrEmpty(reason)) return text;
        var reasonText = speedReason
            ? DiagnosticText.SpeedReasonText(reason, loc.Culture)
            : DiagnosticText.ReasonText(reason, loc.Culture);
        return string.IsNullOrEmpty(reasonText) ? text : $"{text} — {reasonText}";
    }

    private void SetActionFeedback(string key, params object?[] arguments)
    {
        _actionFeedbackKey = key;
        _actionFeedbackArgs = arguments;
        ActionFeedbackText = arguments.Length == 0
            ? LocalizationService.Current[key]
            : LocalizationService.Current.Format(key, arguments);
    }

    private void ApplyStaticTexts()
    {
        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        SpeedDataCapText = loc.Format("Network.Diagnostics.Speed.DataCap",
            DiagnosticText.FormatBytes(SpeedTestLimits.MaxDownloadBytes, culture),
            DiagnosticText.FormatBytes(SpeedTestLimits.MaxUploadBytes, culture),
            DiagnosticText.FormatBytes(SpeedTestLimits.DefaultDataCapBytes, culture));
        SpeedPrivacyText = loc["Network.Diagnostics.Speed.Privacy"];
        SpeedMethodologyText = loc["Network.Diagnostics.Export.SpeedMethodology"];
        ConnectivityLimitationText = loc["Network.Diagnostics.Limitation.InterfaceAttribution"];
        MonitorLimitationText = loc["Network.Diagnostics.Limitation.InterfaceAttribution"];
        TracerouteNoteText = loc["Network.Diagnostics.Traceroute.Note"];
        LinkDistinctionText = loc["Network.Diagnostics.Adapter.LinkDistinction"];
        SummaryCaveatText = loc["Network.Diagnostics.Summary.Caveat"];
        SummaryEmptyText = loc["Network.Diagnostics.Summary.Empty"];
        UpdateMonitorModeText();
        UpdateSpeedPhaseText();
    }

    private void UpdateMonitorModeText()
    {
        var loc = LocalizationService.Current;
        MonitorModeDescriptionText = SelectedMonitoringMode switch
        {
            MonitoringMode.Complete => loc["Network.Diagnostics.Monitor.CompleteHint"],
            MonitoringMode.Extended => loc["Network.Diagnostics.Monitor.ExtendedHint"],
            _ => loc["Network.Diagnostics.Monitor.QuickHint"],
        };
        if (!IsMonitorRunning && _monitorResult is null)
            MonitorRemainingText = FormatDuration(StabilityMonitorOptions.ForMode(SelectedMonitoringMode,
                SelectedAdapter?.Adapter ?? new AdapterInfo()).Duration);
    }

    private void UpdateSpeedPhaseText()
    {
        if (IsSpeedTestRunning) return;
        SpeedPhaseText = LocalizationService.Current["Network.Diagnostics.Speed.Phase.Idle"];
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;
        return duration.TotalHours >= 1
            ? duration.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : duration.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }

    private static string ConnectivityStatusKey(DiagnosticRunState state) => state switch
    {
        DiagnosticRunState.Completed => CompletedStatusKey,
        DiagnosticRunState.Cancelled => CancelledStatusKey,
        DiagnosticRunState.Busy => BusyStatusKey,
        _ => FailedStatusKey,
    };

    private static string ConnectivityTone(DiagnosticRunState state) => state switch
    {
        DiagnosticRunState.Completed => "Success",
        DiagnosticRunState.Cancelled or DiagnosticRunState.Busy => "Warning",
        _ => "Danger",
    };

    private static string StatusKey(StabilityMonitorStatus status) => status switch
    {
        StabilityMonitorStatus.Completed => CompletedStatusKey,
        StabilityMonitorStatus.Cancelled => CancelledStatusKey,
        StabilityMonitorStatus.Interrupted => "Network.Diagnostics.Status.Interrupted",
        StabilityMonitorStatus.Busy => BusyStatusKey,
        _ => FailedStatusKey,
    };

    private static string StatusKey(SpeedTestStatus status) => status switch
    {
        SpeedTestStatus.Completed => CompletedStatusKey,
        SpeedTestStatus.Cancelled => CancelledStatusKey,
        SpeedTestStatus.Busy => BusyStatusKey,
        _ => FailedStatusKey,
    };

    private static string StatusKey(TracerouteResultStatus status) => status switch
    {
        TracerouteResultStatus.DestinationReached => CompletedStatusKey,
        TracerouteResultStatus.Unreachable => "Network.Diagnostics.Status.Unreachable",
        TracerouteResultStatus.Busy => BusyStatusKey,
        TracerouteResultStatus.Cancelled => CancelledStatusKey,
        TracerouteResultStatus.Failed or TracerouteResultStatus.ResolutionFailed => FailedStatusKey,
        _ => CompletedStatusKey,
    };

    private static string Tone(StabilityMonitorStatus status) => status switch
    {
        StabilityMonitorStatus.Completed => "Success",
        StabilityMonitorStatus.Failed or StabilityMonitorStatus.Busy => status == StabilityMonitorStatus.Busy ? "Warning" : "Danger",
        _ => "Warning",
    };

    private static string Tone(SpeedTestStatus status) => status switch
    {
        SpeedTestStatus.Completed => "Success",
        SpeedTestStatus.Failed => "Danger",
        _ => "Warning",
    };

    private static string Tone(TracerouteResultStatus status) => status switch
    {
        TracerouteResultStatus.DestinationReached => "Success",
        TracerouteResultStatus.Unreachable => "Danger",
        TracerouteResultStatus.Busy or TracerouteResultStatus.Cancelled or TracerouteResultStatus.MaxHopsReached or
            TracerouteResultStatus.TimeLimit => "Warning",
        TracerouteResultStatus.Failed or TracerouteResultStatus.ResolutionFailed => "Danger",
        _ => "Neutral",
    };

    private void OnLocalizationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (null or "" or nameof(LocalizationService.Culture))) return;
        if (_uiDispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            if (!dispatcher.HasShutdownStarted)
                dispatcher.BeginInvoke(() => OnLocalizationChanged(sender, e));
            return;
        }
        Title = LocalizationService.Source("Network.Diagnostics.Title");
        foreach (var adapter in Adapters) adapter.RefreshLocalization();
        foreach (var row in ConnectivityChecks) row.RefreshLocalization();
        foreach (var row in TracerouteHops) row.RefreshLocalization();
        foreach (var row in Findings) row.RefreshLocalization();
        ApplyStaticTexts();
        UpdateAdapterDetailPresentation();
        UpdateConnectivityResultPresentation();
        UpdateMonitorResultPresentation();
        UpdateTracerouteResultPresentation();
        UpdateSpeedResultPresentation();
        UpdateAllStatusTexts();
        RebuildFindings();
    }

    private void Dispatch(Action action)
    {
        if (_uiDispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            if (!dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(action);
            return;
        }
        action();
    }

    private sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
