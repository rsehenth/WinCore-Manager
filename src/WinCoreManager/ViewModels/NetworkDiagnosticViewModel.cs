using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;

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
    private readonly NetworkDiagnosticHistoryStore _history;
    private readonly BenchmarkHistory? _benchmarkHistory;
    private readonly INetworkOperationGate? _networkGate;
    private readonly Func<NetworkBenchmark> _networkFactory;
    private readonly bool _internetTestAuthorized;
    private readonly Dispatcher? _uiDispatcher;

    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _detailCts;
    private Task? _activeTask;
    private bool _suppressAdapterReset;
    private AdapterDetailInfo? _adapterDetail;
    private ConnectivityDiagnosticResult? _connectivityResult;
    private StabilityMonitorResult? _monitorResult;
    private TracerouteResult? _tracerouteResult;
    private readonly List<double?> _monitorLiveSeries = [];
    private int _monitorLiveCount;
    private string _connectivityStatusKey = IdleStatusKey;
    private string _connectivityReasonCode = string.Empty;
    private string _monitorStatusKey = IdleStatusKey;
    private string _monitorReasonCode = string.Empty;
    private string _tracerouteStatusKey = IdleStatusKey;
    private string _tracerouteReasonCode = string.Empty;
    private string _internetTestStatusKey = IdleStatusKey;
    private object?[] _internetTestStatusArgs = [];
    private string _actionFeedbackKey = string.Empty;
    private object?[] _actionFeedbackArgs = [];
    private NetworkResult? _internetTestResult;
    private DateTimeOffset? _internetTestAt;

    internal NetworkDiagnosticViewModel(
        NetworkAdapterCatalogService adapters,
        INetworkAdapterDetailProvider details,
        ConnectivityDiagnosticEngine connectivity,
        StabilityMonitorEngine monitor,
        TracerouteEngine traceroute,
        NetworkDiagnosticHistoryStore history,
        BenchmarkHistory? benchmarkHistory = null,
        INetworkOperationGate? networkGate = null,
        Func<NetworkBenchmark>? networkFactory = null,
        Func<bool>? internetTestAuthorized = null)
    {
        _adapters = adapters;
        _details = details;
        _connectivity = connectivity;
        _monitor = monitor;
        _traceroute = traceroute;
        _history = history;
        _benchmarkHistory = benchmarkHistory;
        _networkGate = networkGate;
        _networkFactory = networkFactory ?? (() => new NetworkBenchmark());
        _internetTestAuthorized = internetTestAuthorized?.Invoke() ?? InternetTestAuthorization.ProviderUseAuthorized;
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
        UpdateAllStatusTexts();
        RefreshInternetTestHistory();
        ActionFeedbackText = string.Empty;
    }

    public ObservableCollection<NetworkAdapterChoice> Adapters { get; } = [];
    public ObservableCollection<DiagnosticCheckRow> ConnectivityChecks { get; } = [];
    public ObservableCollection<TracerouteHopRow> TracerouteHops { get; } = [];

    internal NetworkDiagnosticHistoryStore HistoryStore => _history;

    internal double NetworkTestDurationScale { get; set; } = 1;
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
    [ObservableProperty] private string _adapterConnectionText = string.Empty;
    [ObservableProperty] private string _adapterPrimaryIpv4Text = string.Empty;
    [ObservableProperty] private string _adapterPrimaryGatewayText = string.Empty;
    [ObservableProperty] private string _adapterIpv6AvailabilityText = string.Empty;
    [ObservableProperty] private string _adapterLinkText = string.Empty;
    [ObservableProperty] private string _adapterDnsIpv4Text = string.Empty;
    [ObservableProperty] private string _adapterDnsIpv6Text = string.Empty;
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

    [ObservableProperty] private string _connectivityLimitationText = string.Empty;
    [ObservableProperty] private string _tracerouteNoteText = string.Empty;
    [ObservableProperty] private string _linkDistinctionText = string.Empty;

    [ObservableProperty] private bool _isInternetTestRunning;
    [ObservableProperty] private double _internetTestProgress;
    [ObservableProperty] private string _internetTestStatusText = string.Empty;
    [ObservableProperty] private string _internetTestStatusTone = "Neutral";
    [ObservableProperty] private string _internetTestPhaseText = string.Empty;
    [ObservableProperty] private string _internetTestDownloadText = "—";
    [ObservableProperty] private string _internetTestUploadText = "—";
    [ObservableProperty] private string _internetTestLatencyText = "—";
    [ObservableProperty] private string _internetTestJitterText = string.Empty;
    [ObservableProperty] private string _internetTestServerText = string.Empty;
    [ObservableProperty] private string _internetTestDataText = string.Empty;
    [ObservableProperty] private string _internetTestMeasuredAtText = string.Empty;
    [ObservableProperty] private bool _hasInternetTestResult;

    public bool CanConfigure => !IsRunning;
    public bool CanCancel => IsRunning;
    public bool CanStartConnectivity => !IsRunning && SelectedAdapter is not null;
    public bool CanStartMonitor => !IsRunning && SelectedAdapter is not null;
    public bool CanStartTraceroute => !IsRunning && !string.IsNullOrWhiteSpace(TracerouteTarget);
    public bool CanStartInternetTest => !IsRunning && _internetTestAuthorized;
    public bool IsInternetTestAuthorized => _internetTestAuthorized;
    public bool ShowInternetTestAuthorizationNotice => !_internetTestAuthorized;
    public bool HasAnyResults => _connectivityResult is not null || _monitorResult is not null ||
        _tracerouteResult is not null;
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
        OnPropertyChanged(nameof(CanStartInternetTest));
        OnPropertyChanged(nameof(CanSaveOrExport));
    }

    partial void OnSelectedMonitoringModeChanged(MonitoringMode value)
    {
        OnPropertyChanged(nameof(IsMonitorQuick));
        OnPropertyChanged(nameof(IsMonitorComplete));
        OnPropertyChanged(nameof(IsMonitorExtended));
        UpdateMonitorModeText();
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
            ? string.Join(", ", adapter.Ipv4Addresses.Select(address => address.Text).Distinct())
            : loc["Network.Adapter.NoIpv4"];
        AdapterIpv6Text = adapter.Ipv6Addresses.Count > 0
            ? string.Join(", ", adapter.Ipv6Addresses.Select(address => address.Text).Distinct())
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
        AdapterConnectionText = $"{AdapterKindText} · {AdapterStatusText}";
        AdapterPrimaryIpv4Text = adapter.Ipv4Addresses.FirstOrDefault()?.Address.ToString() ?? loc["Network.Adapter.NoIpv4"];
        AdapterPrimaryGatewayText = (adapter.Gateways.FirstOrDefault(address => address.AddressFamily ==
            System.Net.Sockets.AddressFamily.InterNetwork) ?? adapter.Gateways.FirstOrDefault())?.ToString()
            ?? loc["Network.Adapter.NoGateway"];
        AdapterIpv6AvailabilityText = loc[adapter.Ipv6Addresses.Count == 0 ? "Network.Adapter.NoIpv6" :
            adapter.Ipv6Addresses.All(address => address.Address.IsIPv6LinkLocal) ?
                "Network.Diagnostics.Adapter.Ipv6Local" : "Network.Diagnostics.Adapter.Ipv6Configured"];
        AdapterLinkText = AdapterReceiveSpeedText == AdapterTransmitSpeedText ? AdapterReceiveSpeedText :
            loc.Format("Network.Diagnostics.Adapter.LinkBoth", AdapterReceiveSpeedText, AdapterTransmitSpeedText);
        AdapterDnsIpv4Text = DnsAddresses(System.Net.Sockets.AddressFamily.InterNetwork);
        AdapterDnsIpv6Text = DnsAddresses(System.Net.Sockets.AddressFamily.InterNetworkV6);

        string DnsAddresses(System.Net.Sockets.AddressFamily family)
        {
            var addresses = adapter.DnsServerAddresses.Where(address => address.AddressFamily == family &&
                !Services.Network.Dns.DnsBenchmarkPlanner.IsLegacyIpv6Placeholder(address)).Distinct().ToArray();
            return addresses.Length == 0 ? loc["Network.Dns.Adapter.NoDns"] :
                string.Join(", ", addresses.Select(address => address.ToString()));
        }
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
        TracerouteResultText = loc[result.Status == TracerouteResultStatus.DestinationReached
            ? "Network.Diagnostics.Traceroute.Reached"
            : "Network.Diagnostics.Traceroute.NotReached"];
        TracerouteElapsedText = $"{result.Elapsed.TotalSeconds.ToString("0.0", culture)} s";
        if (result.Status != TracerouteResultStatus.Busy && result.Status != TracerouteResultStatus.Cancelled)
        {
            TracerouteProgress = 100;
            TracerouteProgressText = LocalizationService.Current.Format("Network.Diagnostics.Progress.Hops",
                result.Hops.Count, 30);
        }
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
    private void OpenCloudflare() => OpenExternalUri(new Uri("https://speed.cloudflare.com/"));

    [RelayCommand]
    private void OpenLibreSpeed() => OpenExternalUri(new Uri("https://librespeed.org/"));

    [RelayCommand]
    private void OpenFast() => OpenExternalUri(new Uri("https://fast.com/"));

    [RelayCommand]
    private void OpenSpeedtest() => OpenExternalUri(SpeedtestUri(LocalizationService.Current.Culture));

    internal static Uri SpeedtestUri(CultureInfo culture) =>
        new(culture.TwoLetterISOLanguageName.Equals("pt", StringComparison.OrdinalIgnoreCase)
            ? "https://www.speedtest.net/pt"
            : "https://www.speedtest.net/");

    internal static bool IsAllowedExternalUri(Uri? uri)
    {
        if (uri is not { IsAbsoluteUri: true } || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            return false;
        if (string.Equals(uri.Host, "www.speedtest.net", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath is "/" or "/pt";
        return uri.AbsolutePath == "/" &&
               (string.Equals(uri.Host, "speed.cloudflare.com", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(uri.Host, "librespeed.org", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(uri.Host, "fast.com", StringComparison.OrdinalIgnoreCase));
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

    [RelayCommand]
    private async Task StartInternetTestAsync()
    {
        if (IsRunning) return;
        if (!_internetTestAuthorized)
        {
            SetInternetTestStatus(IdleStatusKey, "Neutral");
            return;
        }
        if (_networkGate?.IsBusy == true)
        {
            SetInternetTestStatus(BusyStatusKey, "Warning");
            return;
        }
        var loc = LocalizationService.Current;
        var confirmed = Confirm?.Invoke(loc["Benchmark.Network.Title"], loc.Format("Benchmark.Network.Confirm",
            NetworkBenchmark.DefaultEndpoint.Host,
            BenchmarkViewModel.N(NetworkBenchmark.DefaultCapBytes * 2 / 1e6))) == true;
        if (!confirmed) return;

        IDisposable? lease = null;
        if (_networkGate is not null)
        {
            lease = _networkGate.TryAcquire("internet-test");
            if (lease is null)
            {
                SetInternetTestStatus(BusyStatusKey, "Warning");
                return;
            }
        }

        var cts = BeginOperation();
        IsInternetTestRunning = true;
        InternetTestProgress = 0;
        InternetTestPhaseText = loc["Benchmark.Phase.Network.connect"];
        SetInternetTestStatus(RunningStatusKey, "Info");
        try
        {
            _activeTask = ExecuteInternetTestAsync(cts.Token);
            await _activeTask.ConfigureAwait(true);
        }
        finally
        {
            IsInternetTestRunning = false;
            InternetTestPhaseText = string.Empty;
            EndOperation();
            _activeTask = null;
            lease?.Dispose();
        }
    }

    private async Task ExecuteInternetTestAsync(CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        using var timeout = new CancellationTokenSource(BenchmarkViewModel.TimeoutFor(BenchmarkKind.Network));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            var progress = new InlineProgress<BenchmarkProgress>(update => Dispatch(() => OnInternetTestProgress(update)));
            var result = await _networkFactory().RunAsync(progress, linked.Token, NetworkTestDurationScale).ConfigureAwait(true);
            var run = new BenchmarkRun
            {
                Kind = BenchmarkKind.Network,
                At = DateTimeOffset.Now,
                Outcome = BenchmarkOutcome.Completed,
                Seconds = Math.Round(clock.Elapsed.TotalSeconds, 1),
                Network = result,
            };
            if (_benchmarkHistory is not null)
            {
                try { run = _benchmarkHistory.Save(run); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    DiagnosticTrace.Operation("network.diagnostics.internet.history", ex, "failed to save shared internet test");
                    SetActionFeedback("Network.Diagnostics.InternetTest.HistoryFailed");
                }
            }
            ApplyInternetTestResult(run.Network ?? result, run.At);
            InternetTestProgress = 100;
            SetInternetTestStatus(CompletedStatusKey, "Success");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            SetInternetTestStatus(CancelledStatusKey, "Warning");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            SetInternetTestStatus("Network.Diagnostics.Status.TimeLimit", "Warning");
        }
        catch (BenchmarkUnavailableException ex)
        {
            SetInternetTestStatus(ex.Key, "Danger", ex.Arguments);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.diagnostics.internet.ui", ex, "shared internet test failed");
            SetInternetTestStatus(FailedStatusKey, "Danger", ["UnexpectedError"]);
        }
        finally
        {
            InternetTestPhaseText = string.Empty;
        }
    }

    private void OnInternetTestProgress(BenchmarkProgress update)
    {
        if (!IsInternetTestRunning) return;
        InternetTestProgress = Math.Clamp(update.Fraction * 100.0, 0, 100);
        var phase = BenchmarkViewModel.PhaseName(update.Phase);
        var value = update.Value ?? update.Rate;
        var live = value is { } measured && update.Unit is { } unit
            ? $" · {BenchmarkViewModel.N(measured, measured < 100 ? 1 : 0)} {unit}"
            : string.Empty;
        InternetTestPhaseText = phase + live;
    }

    private void SetInternetTestStatus(string key, string tone, object?[]? arguments = null)
    {
        _internetTestStatusKey = key;
        _internetTestStatusArgs = arguments ?? [];
        InternetTestStatusTone = tone;
        UpdateInternetTestStatusText();
    }

    private void UpdateInternetTestStatusText()
    {
        var loc = LocalizationService.Current;
        InternetTestStatusText = _internetTestStatusArgs.Length == 0
            ? loc[_internetTestStatusKey]
            : loc.Format(_internetTestStatusKey, _internetTestStatusArgs);
    }

    internal void RefreshInternetTestHistory()
    {
        if (_benchmarkHistory is null)
        {
            ApplyInternetTestResult(null, null);
            return;
        }
        IReadOnlyList<BenchmarkRun> runs;
        try { runs = _benchmarkHistory.Load(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("network.diagnostics.internet.history.load", ex, "failed to load shared internet test");
            return;
        }
        var latest = InternetTestResults.LatestCompatible(runs);
        ApplyInternetTestResult(latest?.Network, latest?.At);
    }

    private void ApplyInternetTestResult(NetworkResult? result, DateTimeOffset? at)
    {
        _internetTestResult = result;
        _internetTestAt = at;
        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        HasInternetTestResult = result is not null;
        if (result is null)
        {
            InternetTestDownloadText = "—";
            InternetTestUploadText = "—";
            InternetTestLatencyText = "—";
            InternetTestJitterText = string.Empty;
            InternetTestServerText = string.Empty;
            InternetTestDataText = string.Empty;
            InternetTestMeasuredAtText = loc["Network.Diagnostics.InternetTest.NoMeasurement"];
            return;
        }

        InternetTestDownloadText = $"{BenchmarkViewModel.R(result.Down)} Mbps";
        InternetTestUploadText = $"{BenchmarkViewModel.R(result.Up)} Mbps";
        InternetTestLatencyText = result.Latency is { } latency
            ? $"{latency.ToString("0.0", culture)} ms"
            : "—";
        InternetTestJitterText = result.Jitter is { } jitter
            ? loc.Format("Benchmark.Network.Jitter", jitter.ToString("0.0", culture))
            : string.Empty;
        InternetTestServerText = result.Colo is null ? result.Host : $"{result.Host} ({result.Colo})";
        InternetTestDataText = loc.Format("Network.Diagnostics.InternetTest.TransferredValue",
            BenchmarkViewModel.N((result.DownBytes + result.UpBytes) / 1e6),
            BenchmarkViewModel.N(result.DownBytes / 1e6),
            BenchmarkViewModel.N(result.UpBytes / 1e6));
        InternetTestMeasuredAtText = at is { } measured
            ? loc.Format("Network.Diagnostics.InternetTest.MeasuredAt",
                measured.ToLocalTime().ToString("g", culture))
            : string.Empty;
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
            _tracerouteResult, LocalizationService.Current.Culture);
        return new NetworkDiagnosticSnapshot
        {
            At = _connectivityResult?.At ?? _monitorResult?.At ?? _tracerouteResult?.At ?? now,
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
            Findings = findings,
        };
    }

    private void ClearAllResults()
    {
        _connectivityResult = null;
        _monitorResult = null;
        _tracerouteResult = null;
        ConnectivityChecks.Clear();
        TracerouteHops.Clear();
        _monitorLiveSeries.Clear();
        _monitorLiveCount = 0;
        MonitorChartValues = [];
        HasConnectivityResult = false;
        HasMonitorResult = false;
        HasTracerouteResult = false;
        UpdateConnectivityResultPresentation();
        UpdateMonitorResultPresentation();
        UpdateTracerouteResultPresentation();
        SetConnectivityStatus(IdleStatusKey, "Neutral", null);
        SetMonitorStatus(IdleStatusKey, "Neutral", null);
        SetTracerouteStatus(IdleStatusKey, "Neutral", null);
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

    private void UpdateAllStatusTexts()
    {
        UpdateConnectivityStatusText();
        UpdateMonitorStatusText();
        UpdateTracerouteStatusText();
        UpdateInternetTestStatusText();
        if (_actionFeedbackKey.Length > 0)
            ActionFeedbackText = _actionFeedbackArgs.Length == 0
                ? LocalizationService.Current[_actionFeedbackKey]
                : LocalizationService.Current.Format(_actionFeedbackKey, _actionFeedbackArgs);
    }

    private void UpdateConnectivityStatusText() =>
        ConnectivityStatusText = ComposeStatus(_connectivityStatusKey, _connectivityReasonCode);

    private void UpdateMonitorStatusText() =>
        MonitorStatusText = ComposeStatus(_monitorStatusKey, _monitorReasonCode);

    private void UpdateTracerouteStatusText() =>
        TracerouteStatusText = ComposeStatus(_tracerouteStatusKey, _tracerouteReasonCode);

    private static string ComposeStatus(string key, string reason)
    {
        var loc = LocalizationService.Current;
        var text = loc[key];
        if (string.IsNullOrEmpty(reason)) return text;
        var reasonText = DiagnosticText.ReasonText(reason, loc.Culture);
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
        ConnectivityLimitationText = loc["Network.Diagnostics.Limitation.InterfaceAttribution"];
        TracerouteNoteText = loc["Network.Diagnostics.Traceroute.Note"];
        LinkDistinctionText = loc["Network.Diagnostics.Adapter.LinkDistinction"];
        UpdateMonitorModeText();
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
        ApplyStaticTexts();
        UpdateAdapterDetailPresentation();
        UpdateConnectivityResultPresentation();
        UpdateMonitorResultPresentation();
        UpdateTracerouteResultPresentation();
        UpdateAllStatusTexts();
        UpdateInternetTestStatusText();
        ApplyInternetTestResult(_internetTestResult, _internetTestAt);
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
