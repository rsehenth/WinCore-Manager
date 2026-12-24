using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.Services.Notifications;

namespace WinCoreManager.ViewModels;

public sealed partial class NetworkScannerViewModel : ViewModelBase
{
    private readonly NetworkAdapterCatalogService _adapters;
    private readonly NetworkDiscoveryService _discovery;
    private readonly INeighborProvider _neighbors;
    private readonly NetworkOperationGate _gate;
    private readonly NetworkHistoryStore _history;
    private readonly SynchronizationContext? _uiContext;
    private readonly Dispatcher? _uiDispatcher;
    private readonly object _flushLock = new();
    private readonly List<HostResult> _pendingHosts = [];
    private readonly List<NetworkHostRow> _allRows = [];
    private int _pendingCompleted;
    private int _pendingTotal;
    private TimeSpan _pendingElapsed;
    private int _progressGeneration;
    private int _flushRequested;
    private int _displayCompleted;
    private int _displayTotal;
    private OperationEta? _eta;
    private TimeSpan _etaRemaining;
    private CancellationTokenSource? _cts;
    private IpScanPlan? _previewPlan;
    private IpScanPlan? _lastPlan;
    private AdapterInfo? _scanAdapter;
    private NetworkScanRun? _previousRun;
    private NetworkScanRun? _currentRun;
    private DateTimeOffset? _comparisonPreviousAt;
    private int _comparisonNewCount;
    private int _comparisonNotObservedCount;
    private int _comparisonIpChangedCount;
    private string _statusKey = "Network.Outcome.Idle";
    private object?[] _statusArgs = [];

    internal NetworkScannerViewModel(
        NetworkAdapterCatalogService adapters,
        NetworkDiscoveryService discovery,
        INeighborProvider neighbors,
        NetworkOperationGate gate,
        NetworkHistoryStore history)
    {
        _adapters = adapters;
        _discovery = discovery;
        _neighbors = neighbors;
        _gate = gate;
        _history = history;
        if (Application.Current is { Dispatcher: var dispatcher } && dispatcher.CheckAccess())
        {
            _uiDispatcher = dispatcher;
            _uiContext = SynchronizationContext.Current;
        }
        FilterOptions =
        [
            new(NetworkFilter.All, "Network.Filter.All"),
            new(NetworkFilter.Detected, "Network.Filter.Detected"),
            new(NetworkFilter.Inconclusive, "Network.Filter.Inconclusive"),
            new(NetworkFilter.NoResponse, "Network.Filter.NoResponse"),
            new(NetworkFilter.New, "Network.Filter.New"),
            new(NetworkFilter.Relevant, "Network.Filter.Relevant"),
        ];
        Title = LocalizationService.Source("Network.Scanner.Title");
        LocalizationService.Current.PropertyChanged += OnLocalizationChanged;
        LoadAdapters();
        SetStatus("Network.Outcome.Idle");
    }

    public BulkObservableCollection<NetworkHostRow> Rows { get; } = [];
    public ObservableCollection<NetworkAdapterChoice> Adapters { get; } = [];
    public IReadOnlyList<NetworkFilterOption> FilterOptions { get; }

    internal NetworkHistoryStore HistoryStore => _history;
    internal IOperationNotificationService? Notifications { get; set; }

    [ObservableProperty] private NetworkAdapterChoice? _selectedAdapter;
    [ObservableProperty] private NetworkHostRow? _selectedRow;
    [ObservableProperty] private string _rangeText = string.Empty;
    [ObservableProperty] private string _rangeInfoText = string.Empty;
    [ObservableProperty] private bool _rangeInfoIsError;
    [ObservableProperty] private string _adapterNameText = string.Empty;
    [ObservableProperty] private string _adapterDescriptionText = string.Empty;
    [ObservableProperty] private string _adapterTypeText = string.Empty;
    [ObservableProperty] private string _adapterStatusText = string.Empty;
    [ObservableProperty] private string _adapterIpv4Text = string.Empty;
    [ObservableProperty] private string _adapterIpv6Text = string.Empty;
    [ObservableProperty] private string _adapterGatewayText = string.Empty;
    [ObservableProperty] private string _adapterNoticeText = string.Empty;
    [ObservableProperty] private bool _hasSelectedAdapter;
    [ObservableProperty] private bool _hasAdapterNotice;
    [ObservableProperty] private bool _checkCommonPorts;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _progressCountText = string.Empty;
    [ObservableProperty] private string _etaText = string.Empty;
    [ObservableProperty] private bool _showEta;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private ScanOutcome? _lastOutcome;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private int _filterIndex = (int)NetworkFilter.Relevant;
    [ObservableProperty] private string _sortColumn = "Ip";
    [ObservableProperty] private bool _sortAscending = true;
    [ObservableProperty] private int _detectedCount;
    [ObservableProperty] private int _inconclusiveCount;
    [ObservableProperty] private int _noResponseCount;
    [ObservableProperty] private int _evaluatedCount;
    [ObservableProperty] private int _newCount;
    [ObservableProperty] private int _notObservedCount;
    [ObservableProperty] private int _ipChangedCount;
    [ObservableProperty] private string _comparisonText = string.Empty;
    [ObservableProperty] private string _comparisonNote = string.Empty;
    [ObservableProperty] private bool _hasComparison;

    public bool IsIdle => !IsScanning;
    public bool CanConfigure => !IsScanning;
    public bool CanCancel => IsScanning;
    public bool ShowEmpty => !IsScanning && Rows.Count == 0;
    public bool CanStartScan => !IsScanning && SelectedAdapter is { Adapter.IsUp: true } &&
        _previewPlan is { IsSuccess: true, Total: > 0 };

    internal Func<string, string, string?>? PickSavePath { get; set; }
    internal Func<string, bool>? CopyText { get; set; }
    internal Func<string, string, bool>? Confirm { get; set; }
    internal Func<Uri, bool>? LaunchUri { get; set; }

    partial void OnSelectedAdapterChanged(NetworkAdapterChoice? value)
    {
        UpdateAdapterPresentation();
        if (value?.Adapter is { } adapter)
        {
            var plan = IpRangePlanner.Plan(adapter, string.Empty);
            RangeText = plan.IsSuccess && !plan.IsIpv6 ? plan.EffectiveRangeText : string.Empty;
        }
        else
        {
            RangeText = string.Empty;
        }
        ValidateRangePreview();
        OnPropertyChanged(nameof(CanStartScan));
    }

    partial void OnRangeTextChanged(string value)
    {
        if (!IsScanning) ValidateRangePreview();
    }

    partial void OnSearchQueryChanged(string value) => ApplyView();

    partial void OnFilterIndexChanged(int value) => ApplyView();

    partial void OnIsScanningChanged(bool value)
    {
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanConfigure));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanStartScan));
        OnPropertyChanged(nameof(ShowEmpty));
    }

    [RelayCommand]
    private void ReloadAdapters()
    {
        if (IsScanning) return;
        LoadAdapters();
    }

    internal event Action? CancelRequested;

    [RelayCommand]
    private void Cancel()
    {
        if (IsScanning) CancelRequested?.Invoke();
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    internal async Task ShutdownAsync()
    {
        Cancel();
        for (var i = 0; i < 40 && IsScanning; i++)
            await Task.Delay(50).ConfigureAwait(false);
    }

    internal void LoadAdapters(IReadOnlyList<AdapterInfo>? source = null, string? preserveId = null)
    {
        var adapters = source ?? _adapters.GetAdapters();
        var currentId = preserveId ?? SelectedAdapter?.Adapter.Id;
        Adapters.Clear();
        foreach (var adapter in adapters) Adapters.Add(new NetworkAdapterChoice(adapter));
        var selected = NetworkAdapterCatalogService.FindById(adapters, currentId) ??
            NetworkAdapterCatalogService.SelectDefault(adapters);
        SelectedAdapter = selected is null ? null : Adapters.FirstOrDefault(choice => choice.Adapter.Id == selected.Id);
    }

    private void UpdateAdapterPresentation()
    {
        var adapter = SelectedAdapter?.Adapter;
        HasSelectedAdapter = adapter is not null;
        if (adapter is null)
        {
            AdapterNameText = LocalizationService.Current["Network.Adapter.None"];
            AdapterDescriptionText = string.Empty;
            AdapterTypeText = "—";
            AdapterStatusText = "—";
            AdapterIpv4Text = "—";
            AdapterIpv6Text = "—";
            AdapterGatewayText = "—";
            AdapterNoticeText = string.Empty;
            HasAdapterNotice = false;
            return;
        }

        AdapterNameText = adapter.Name;
        AdapterDescriptionText = adapter.Description;
        AdapterTypeText = LocalizationService.Current[adapter.KindKey];
        AdapterStatusText = LocalizationService.Current[adapter.StatusKey];
        AdapterIpv4Text = adapter.Ipv4Addresses.Count > 0
            ? string.Join(", ", adapter.Ipv4Addresses.Select(address => address.Text))
            : LocalizationService.Current["Network.Adapter.NoIpv4"];
        AdapterIpv6Text = adapter.Ipv6Addresses.Count > 0
            ? string.Join(", ", adapter.Ipv6Addresses.Select(address => address.Text))
            : LocalizationService.Current["Network.Adapter.NoIpv6"];
        AdapterGatewayText = adapter.Gateways.Count > 0
            ? string.Join(", ", adapter.Gateways.Select(gateway => gateway.ToString()))
            : LocalizationService.Current["Network.Adapter.NoGateway"];
        AdapterNoticeText = !adapter.IsUp
            ? LocalizationService.Current["Network.Adapter.DownNotice"]
            : adapter.IsVpn
                ? LocalizationService.Current["Network.Adapter.VpnNotice"]
                : adapter.IsVirtual
                    ? LocalizationService.Current["Network.Adapter.VirtualNotice"]
                    : string.Empty;
        HasAdapterNotice = AdapterNoticeText.Length > 0;
    }

    private void ValidateRangePreview()
    {
        var adapter = SelectedAdapter?.Adapter;
        _previewPlan = adapter is null
            ? IpScanPlan.Failure(null, IpRangeError.NoAdapter)
            : IpRangePlanner.Plan(adapter, RangeText);
        if (_previewPlan.IsSuccess)
        {
            RangeInfoIsError = false;
            RangeInfoText = _previewPlan.IsIpv6 && string.IsNullOrWhiteSpace(RangeText)
                ? LocalizationService.Current["Network.Range.Ipv6Effective"]
                : LocalizationService.Current.Format("Network.Range.Effective", _previewPlan.EffectiveRangeText, _previewPlan.Total);
        }
        else
        {
            RangeInfoIsError = true;
            RangeInfoText = LocalizationService.Current[IpRangeErrorKey(_previewPlan.Error)];
        }
        OnPropertyChanged(nameof(CanStartScan));
    }

    private static string IpRangeErrorKey(IpRangeError error) => error switch
    {
        IpRangeError.NoAdapter => "Network.Error.NoAdapter",
        IpRangeError.AdapterDown => "Network.Error.AdapterDown",
        IpRangeError.NoUsableAddress => "Network.Error.NoUsableAddress",
        IpRangeError.OutsideSubnet => "Network.Error.OutsideSubnet",
        IpRangeError.LimitExceeded => "Network.Error.RangeLimit",
        IpRangeError.Ipv6SequentialNotAllowed => "Network.Error.Ipv6Sequential",
        IpRangeError.Ipv6OutsideSubnet => "Network.Error.Ipv6OutsideSubnet",
        _ => "Network.Error.InvalidRange",
    };

    [RelayCommand]
    private async Task StartScanAsync()
    {
        if (IsScanning) return;
        ValidateRangePreview();
        var selected = SelectedAdapter?.Adapter;
        if (selected is null)
        {
            RangeInfoIsError = true;
            RangeInfoText = LocalizationService.Current["Network.Error.NoAdapter"];
            return;
        }

        var freshList = _adapters.GetAdapters();
        var fresh = NetworkAdapterCatalogService.FindById(freshList, selected.Id);
        if (fresh is null || !AdapterScopeComparer.SameScope(selected, fresh))
        {
            LoadAdapters(freshList, selected.Id);
            SetStatus("Network.Error.NetworkChanged");
            return;
        }
        if (!fresh.IsUp)
        {
            RangeInfoIsError = true;
            RangeInfoText = LocalizationService.Current["Network.Error.AdapterDown"];
            return;
        }

        var lease = _gate.TryAcquire("scanner");
        if (lease is null)
        {
            SetStatus("Network.Error.Busy");
            return;
        }

        try
        {
            IReadOnlyList<NeighborEntry> neighbors = [];
            if (fresh.Ipv4Addresses.Count == 0)
            {
                try { neighbors = await Task.Run(() => _neighbors.ReadTable()); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    DiagnosticTrace.Operation("network.neighbors", ex, "neighbor table unavailable");
                    neighbors = [];
                }
            }
            var plan = IpRangePlanner.Plan(fresh, RangeText, neighbors);
            if (!plan.IsSuccess || plan.Total == 0)
            {
                RangeInfoIsError = true;
                RangeInfoText = LocalizationService.Current[IpRangeErrorKey(plan.Error)];
                return;
            }
            _lastPlan = plan;
            _scanAdapter = fresh;
            _currentRun = null;
            _previousRun = await LoadPreviousAsync(fresh, plan.EffectiveRangeText);

            lock (_flushLock)
            {
                _pendingHosts.Clear();
                _pendingCompleted = 0;
                _pendingTotal = 0;
                _pendingElapsed = TimeSpan.Zero;
                _allRows.Clear();
                Rows.ReplaceAll([]);
                SelectedRow = null;
            }
            ResetCounters();
            _eta = new OperationEta();
            Progress = 0;
            _displayCompleted = 0;
            _displayTotal = plan.Total;
            ProgressCountText = LocalizationService.Current.Format("Network.Progress.Count", 0, plan.Total);
            ShowEta = false;
            EtaText = string.Empty;
            ComparisonText = string.Empty;
            ComparisonNote = string.Empty;
            HasComparison = false;
            _comparisonPreviousAt = null;
            IsScanning = true;
            SetStatus("Network.Progress.Scanning");
            _progressGeneration++;
            var generation = _progressGeneration;
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            var options = new NetworkScanOptions { CheckCommonPorts = CheckCommonPorts };
            try
            {
                var result = await _discovery.ScanAsync(plan, options,
                    update => OnProgress(generation, update), _cts.Token);
                FlushPending(generation, force: true);
                await FinalizeScanAsync(result, fresh, plan, _previousRun);
            }
            catch (OperationCanceledException)
            {
                FlushPending(generation, force: true);
                LastOutcome = ScanOutcome.Cancelled;
                SetStatus("Network.Outcome.Cancelled");
                _currentRun = await SaveCurrentRunAsync(fresh, plan, ScanOutcome.Cancelled, _previousRun) ?? _currentRun;
                ShowEta = false;
                EtaText = string.Empty;
                ApplyView();
                Notifications?.Publish(ModuleNotificationFactory.ForNetworkScan(
                    $"network:scan:{_currentRun?.Id ?? Guid.NewGuid().ToString("N")}",
                    ScanOutcome.Cancelled, _allRows.Count, _currentRun?.Id));
            }
            catch (Exception ex)
            {
                DiagnosticTrace.Operation("network.scan", ex, "scan operation failed");
                FlushPending(generation, force: true);
                LastOutcome = ScanOutcome.Failed;
                SetStatus("Network.Outcome.Failed");
                ShowEta = false;
                EtaText = string.Empty;
                ApplyView();
                Notifications?.Publish(ModuleNotificationFactory.ForNetworkScan(
                    $"network:scan:{Guid.NewGuid():N}",
                    ScanOutcome.Failed, _allRows.Count, _currentRun?.Id));
            }
            finally
            {
                _progressGeneration++;
                _cts?.Dispose();
                _cts = null;
                IsScanning = false;
                UpdateCounters();
                ApplyView();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.scan.setup", ex, "scan setup failed");
            LastOutcome = ScanOutcome.Failed;
            SetStatus("Network.Outcome.Failed");
        }
        finally
        {
            lease.Dispose();
        }
    }

    private async Task<NetworkScanRun?> LoadPreviousAsync(AdapterInfo adapter, string rangeText)
    {
        try { return await Task.Run(() => _history.FindPreviousEquivalent(adapter, rangeText)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("network.history", ex, "previous scan unavailable");
            return null;
        }
    }

    private void OnProgress(int generation, NetworkScanProgress progress)
    {
        lock (_flushLock)
        {
            if (generation != _progressGeneration) return;
            if (progress.Host is not null) _pendingHosts.Add(progress.Host);
            _pendingCompleted = progress.Completed;
            _pendingTotal = progress.Total;
            _pendingElapsed = progress.Elapsed;
        }

        if (_uiContext is null)
        {
            FlushPending(generation);
            return;
        }

        if (Interlocked.Exchange(ref _flushRequested, 1) == 1) return;
        var context = _uiContext;
        _ = Task.Delay(100).ContinueWith(_ => context.Post(_ =>
        {
            Interlocked.Exchange(ref _flushRequested, 0);
            if (generation == _progressGeneration) FlushPending(generation);
        }, null), TaskScheduler.Default);
    }

    private void FlushPending(int generation, bool force = false)
    {
        if (!force && generation != _progressGeneration) return;
        TimeSpan elapsed;
        lock (_flushLock)
        {
            if (generation != _progressGeneration && !force) return;
            if (_pendingHosts.Count > 0)
            {
                foreach (var host in _pendingHosts)
                    _allRows.Add(new NetworkHostRow(host));
                _pendingHosts.Clear();
            }
            _displayCompleted = _pendingCompleted;
            _displayTotal = _pendingTotal;
            elapsed = _pendingElapsed;
        }

        if (_displayTotal > 0)
        {
            Progress = Math.Clamp(_displayCompleted * 100.0 / _displayTotal, 0, 100);
            ProgressCountText = LocalizationService.Current.Format("Network.Progress.Count", _displayCompleted, _displayTotal);
        }
        _eta ??= new OperationEta();
        _eta.Observe(elapsed, new NetworkEtaWork(_displayCompleted, _displayTotal));
        var eta = _eta.At(elapsed);
        if (eta.State == NetworkEtaState.Available)
        {
            _etaRemaining = eta.Remaining;
            ShowEta = true;
            EtaText = FormatRemaining(eta.Remaining);
        }
        else if (!IsScanning)
        {
            ShowEta = false;
            EtaText = string.Empty;
        }
        UpdateCounters();
        ApplyView();
    }

    private async Task FinalizeScanAsync(NetworkScanResult result, AdapterInfo adapter, IpScanPlan plan,
        NetworkScanRun? previous)
    {
        lock (_flushLock)
        {
            var addresses = _allRows.Select(row => row.IpText).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var host in result.Hosts)
            {
                if (!addresses.Contains(host.AddressText))
                    _allRows.Add(new NetworkHostRow(host));
            }
            _displayCompleted = result.Completed;
            _displayTotal = result.Total > 0 ? result.Total : _displayTotal;
        }

        if (_displayTotal > 0)
        {
            Progress = Math.Clamp(_displayCompleted * 100.0 / _displayTotal, 0, 100);
            ProgressCountText = LocalizationService.Current.Format("Network.Progress.Count", _displayCompleted, _displayTotal);
        }
        ShowEta = false;
        EtaText = string.Empty;
        LastOutcome = result.Outcome;
        if (result.Outcome == ScanOutcome.PartialFailure && result.AbortReason == ScanAbortReason.TimeLimit)
            SetStatus("Network.Error.TimeLimit");
        else
            SetStatus(OutcomeKey(result.Outcome));

        var run = await SaveCurrentRunAsync(adapter, plan, result.Outcome, previous, result.StartedAt);
        if (run is not null) _currentRun = run;
        ApplyView();
        Notifications?.Publish(ModuleNotificationFactory.ForNetworkScan(
            $"network:scan:{_currentRun?.Id ?? Guid.NewGuid().ToString("N")}",
            result.Outcome,
            DetectedCount,
            _currentRun?.Id));
    }

    private async Task<NetworkScanRun?> SaveCurrentRunAsync(AdapterInfo adapter, IpScanPlan plan, ScanOutcome outcome,
        NetworkScanRun? previous, DateTimeOffset? startedAt = null)
    {
        if (_allRows.Count == 0) return null;
        try
        {
            NetworkScanRun current;
            NetworkScanComparison comparison;
            lock (_flushLock)
            {
                var hosts = _allRows.Select(row => row.Result).ToArray();
                var detected = hosts.Count(host => host.State == DiscoveryState.Detected);
                var inconclusive = hosts.Count(host => host.State == DiscoveryState.Inconclusive);
                var noResponse = hosts.Count(host => host.State == DiscoveryState.NoResponse);
                current = new NetworkScanRun
                {
                    At = startedAt ?? DateTimeOffset.Now,
                    AdapterId = adapter.Id,
                    AdapterName = adapter.Name,
                    AdapterKind = adapter.Kind.ToString(),
                    AdapterAddress = adapter.PrimaryIpv4Text ?? adapter.PrimaryIpv6Text ?? string.Empty,
                    RangeText = plan.EffectiveRangeText,
                    Outcome = outcome,
                    TotalEvaluated = hosts.Length,
                    DetectedCount = detected,
                    InconclusiveCount = inconclusive,
                    NoResponseCount = noResponse,
                    Devices = hosts.Where(host => host.State != DiscoveryState.NoResponse)
                        .Select(NetworkScanDevice.FromHost).ToArray(),
                };
                comparison = ScanComparisonService.Compare(previous, current);
                ApplyComparisonToRows(comparison);
                _comparisonPreviousAt = previous?.At;
                _comparisonNewCount = comparison.NewAddresses.Count;
                _comparisonNotObservedCount = comparison.NotObservedAddresses.Count;
                _comparisonIpChangedCount = comparison.IpChanges.Count;
            }
            RebuildComparisonText();
            UpdateCounters();
            if (current.TotalEvaluated > 0)
            {
                try { await Task.Run(() => _history.Save(current)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    DiagnosticTrace.Operation("network.history.save", ex, "scan history was not saved");
                }
            }
            return current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            DiagnosticTrace.Operation("network.history", ex, "scan history unavailable");
            return null;
        }
    }

    private void ApplyComparisonToRows(NetworkScanComparison comparison)
    {
        var newAddresses = comparison.NewAddresses.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changedAddresses = comparison.IpChanges.Select(change => change.CurrentAddress)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in _allRows)
            row.ApplyComparison(newAddresses.Contains(row.IpText), changedAddresses.Contains(row.IpText));
    }

    private void RebuildComparisonText()
    {
        if (_comparisonPreviousAt is not { } previousAt)
        {
            HasComparison = false;
            ComparisonText = string.Empty;
            ComparisonNote = string.Empty;
            return;
        }
        var loc = LocalizationService.Current;
        HasComparison = true;
        ComparisonText = loc.Format("Network.Compare.Summary",
            previousAt.ToLocalTime().ToString("g", loc.Culture),
            _comparisonNewCount, _comparisonNotObservedCount, _comparisonIpChangedCount);
        ComparisonNote = loc["Network.Compare.Note"];
    }

    private void ResetCounters()
    {
        DetectedCount = 0;
        InconclusiveCount = 0;
        NoResponseCount = 0;
        EvaluatedCount = 0;
        NewCount = 0;
        NotObservedCount = 0;
        IpChangedCount = 0;
    }

    private void UpdateCounters()
    {
        lock (_flushLock)
        {
            EvaluatedCount = _allRows.Count;
            DetectedCount = _allRows.Count(row => row.State == DiscoveryState.Detected);
            InconclusiveCount = _allRows.Count(row => row.State == DiscoveryState.Inconclusive);
            NoResponseCount = _allRows.Count(row => row.State == DiscoveryState.NoResponse);
            NewCount = _allRows.Count(row => row.IsNew);
            IpChangedCount = _allRows.Count(row => row.IsIpChanged);
            NotObservedCount = _comparisonNotObservedCount;
        }
    }

    private static string OutcomeKey(ScanOutcome outcome) => outcome switch
    {
        ScanOutcome.Completed => "Network.Outcome.Completed",
        ScanOutcome.Cancelled => "Network.Outcome.Cancelled",
        ScanOutcome.NetworkChanged => "Network.Outcome.NetworkChanged",
        ScanOutcome.PartialFailure => "Network.Outcome.PartialFailure",
        _ => "Network.Outcome.Failed",
    };

    internal void SortBy(string column)
    {
        if (string.Equals(SortColumn, column, StringComparison.OrdinalIgnoreCase))
            SortAscending = !SortAscending;
        else
        {
            SortColumn = column;
            SortAscending = true;
        }
        ApplyView();
    }

    private void ApplyView()
    {
        lock (_flushLock)
        {
            IEnumerable<NetworkHostRow> query = _allRows;
            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                var text = SearchQuery.Trim();
                query = query.Where(row => row.Matches(text));
            }
            query = FilterOptions.ElementAtOrDefault(FilterIndex)?.Filter switch
            {
                NetworkFilter.Detected => query.Where(row => row.State == DiscoveryState.Detected),
                NetworkFilter.Inconclusive => query.Where(row => row.State == DiscoveryState.Inconclusive),
                NetworkFilter.NoResponse => query.Where(row => row.State == DiscoveryState.NoResponse),
                NetworkFilter.New => query.Where(row => row.IsNew),
                NetworkFilter.Relevant => query.Where(row => row.State != DiscoveryState.NoResponse),
                _ => query,
            };
            var comparer = StringComparer.CurrentCultureIgnoreCase;
            IOrderedEnumerable<NetworkHostRow> ordered = SortColumn switch
            {
                "Hostname" => Order(query, row => row.HostnameText, comparer),
                "Mac" => Order(query, row => row.MacText, comparer),
                "Vendor" => Order(query, row => row.VendorText, comparer),
                "Latency" => Order(query, row => row.LatencyValue, Comparer<double>.Default),
                "State" => Order(query, row => (int)row.State, Comparer<int>.Default),
                "Method" => Order(query, row => row.MethodText, comparer),
                "Services" => Order(query, row => row.ServicesText, comparer),
                "Tags" => Order(query, row => row.TagsText, comparer),
                _ => OrderByIp(query),
            };
            // Same rows in the same order: each row notifies its own values, so a reset would only rebuild the table.
            var next = ordered.ToArray();
            if (!next.SequenceEqual(Rows)) Rows.ReplaceAll(next);
        }
        OnPropertyChanged(nameof(ShowEmpty));
    }

    private IOrderedEnumerable<NetworkHostRow> Order<TKey>(IEnumerable<NetworkHostRow> source, Func<NetworkHostRow, TKey> selector,
        IComparer<TKey> comparer) =>
        SortAscending ? source.OrderBy(selector, comparer) : source.OrderByDescending(selector, comparer);

    private IOrderedEnumerable<NetworkHostRow> OrderByIp(IEnumerable<NetworkHostRow> source)
    {
        var ordered = SortAscending
            ? source.OrderBy(row => row.Address, IpAddressComparer.Instance)
            : source.OrderByDescending(row => row.Address, IpAddressComparer.Instance);
        return SortColumn == "Ip" ? ordered : ordered;
    }

    [RelayCommand]
    private void CopyIp(NetworkHostRow? row) => CopyValue(row?.IpText);

    [RelayCommand]
    private void CopyHostname(NetworkHostRow? row) => CopyValue(row?.Result.Hostname);

    [RelayCommand]
    private void CopyMac(NetworkHostRow? row) => CopyValue(row?.Result.MacAddress);

    private void CopyValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var success = CopyText?.Invoke(value) ?? false;
        SetStatus(success ? "Network.Copied" : "Network.CopyFailed");
    }

    public void OpenWeb(NetworkHostRow? row)
    {
        if (row is null) return;
        if (!NetworkWebLauncher.TryCreateUri(row.Result, out var uri) || uri is null ||
            !NetworkWebLauncher.IsAllowedUri(uri, row.Result.Address))
        {
            SetStatus("Network.Web.OpenFailed");
            return;
        }
        var loc = LocalizationService.Current;
        if (Confirm is null || !Confirm(loc["Network.Web.ConfirmTitle"], loc.Format("Network.Web.ConfirmMessage", uri.AbsoluteUri)))
            return;
        var opened = LaunchUri?.Invoke(uri) ?? false;
        SetStatus(opened ? "Network.Web.Opened" : "Network.Web.OpenFailed");
    }

    [RelayCommand]
    private Task ExportCsvAsync() => ExportAsync(csv: true);

    [RelayCommand]
    private Task ExportTxtAsync() => ExportAsync(csv: false);

    private async Task ExportAsync(bool csv)
    {
        if (_allRows.Count == 0)
        {
            SetStatus("Network.Export.Empty");
            return;
        }
        var loc = LocalizationService.Current;
        var now = DateTime.Now;
        var name = csv ? NetworkReportExporter.SuggestedCsvName(now) : NetworkReportExporter.SuggestedTxtName(now);
        var filter = loc[csv ? "Network.Export.CsvFilter" : "Network.Export.TxtFilter"];
        var path = PickSavePath?.Invoke(name, filter);
        if (string.IsNullOrWhiteSpace(path)) return;

        HostResult[] hosts;
        NetworkScanRun? run;
        lock (_flushLock)
        {
            hosts = _allRows.Select(row => row.Result).ToArray();
            run = _currentRun;
        }
        if (run is null)
        {
            var adapter = _scanAdapter ?? SelectedAdapter?.Adapter;
            run = new NetworkScanRun
            {
                At = now,
                AdapterId = adapter?.Id ?? string.Empty,
                AdapterName = adapter?.Name ?? string.Empty,
                AdapterKind = adapter?.Kind.ToString() ?? string.Empty,
                AdapterAddress = adapter?.PrimaryIpv4Text ?? adapter?.PrimaryIpv6Text ?? string.Empty,
                RangeText = _lastPlan?.EffectiveRangeText ?? RangeText,
                Outcome = LastOutcome ?? ScanOutcome.Completed,
                TotalEvaluated = hosts.Length,
                DetectedCount = hosts.Count(host => host.State == DiscoveryState.Detected),
                InconclusiveCount = hosts.Count(host => host.State == DiscoveryState.Inconclusive),
                NoResponseCount = hosts.Count(host => host.State == DiscoveryState.NoResponse),
            };
        }
        try
        {
            if (csv)
                await NetworkReportExporter.WriteCsvAsync(path, hosts, loc.Culture);
            else
                await NetworkReportExporter.WriteTxtAsync(path, run, hosts, loc.Culture, DateTimeOffset.Now);
            SetStatus("Network.Export.Saved", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            DiagnosticTrace.Operation("network.export", ex, "export failed");
            SetStatus("Network.Export.Failed");
        }
    }

    private void SetStatus(string key, params object?[] arguments)
    {
        _statusKey = key;
        _statusArgs = arguments;
        StatusText = arguments.Length == 0
            ? LocalizationService.Current[key]
            : LocalizationService.Current.Format(key, arguments);
    }

    private static string FormatRemaining(TimeSpan remaining) =>
        remaining.TotalHours >= 1
            ? remaining.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : remaining.ToString(@"mm\:ss", CultureInfo.InvariantCulture);

    private void OnLocalizationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LocalizationService.Culture)) return;
        if (_uiDispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(ApplyLocalization));
            return;
        }
        ApplyLocalization();
    }

    private void ApplyLocalization()
    {
        Title = LocalizationService.Source("Network.Scanner.Title");
        foreach (var choice in Adapters) choice.RefreshLocalization();
        foreach (var option in FilterOptions) option.RefreshLocalization();
        lock (_flushLock)
        {
            foreach (var row in _allRows) row.RefreshLocalization();
        }
        UpdateAdapterPresentation();
        ValidateRangePreview();
        StatusText = _statusArgs.Length == 0
            ? LocalizationService.Current[_statusKey]
            : LocalizationService.Current.Format(_statusKey, _statusArgs);
        if (_displayTotal > 0)
            ProgressCountText = LocalizationService.Current.Format("Network.Progress.Count", _displayCompleted, _displayTotal);
        if (ShowEta) EtaText = FormatRemaining(_etaRemaining);
        RebuildComparisonText();
        ApplyView();
    }

    private sealed class IpAddressComparer : IComparer<IPAddress>
    {
        public static readonly IpAddressComparer Instance = new();

        public int Compare(IPAddress? x, IPAddress? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;
            var a = x.GetAddressBytes();
            var b = y.GetAddressBytes();
            var family = x.AddressFamily.CompareTo(y.AddressFamily);
            if (family != 0) return family;
            var length = Math.Min(a.Length, b.Length);
            for (var index = 0; index < length; index++)
                if (a[index] != b[index]) return a[index].CompareTo(b[index]);
            return a.Length.CompareTo(b.Length);
        }
    }
}
