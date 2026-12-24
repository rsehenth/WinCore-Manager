using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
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
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.Services.Notifications;

namespace WinCoreManager.ViewModels;

public sealed partial class DnsBenchmarkViewModel : ViewModelBase
{
    private readonly DnsCatalog _catalog;
    private readonly DnsBenchmarkPlanner _planner;
    private readonly DnsBenchmarkEngine _engine;
    private readonly NetworkAdapterCatalogService _adapters;
    private readonly INetworkOperationGate _gate;
    private readonly DnsBenchmarkHistoryStore _history;
    private readonly DnsBenchmarkReportStore _reportStore;
    internal IOperationNotificationService? Notifications { get; set; }
    private readonly Dispatcher? _uiDispatcher;
    private readonly Dictionary<string, DnsCandidateRow> _rowsByKey = new(StringComparer.Ordinal);
    private readonly List<DnsCandidateRow> _allRows = [];
    private CancellationTokenSource? _cts;
    private DnsPlanResult _latestPlanResult = new(null, []);
    private DnsBenchmarkResult? _currentResult;
    private DnsBenchmarkPlan? _activePlan;
    private string? _resultAdapterName;
    private bool _hasManualCatalogOverride;
    private string _statusKey = "Network.Dns.Status.Idle";
    private string? _statusReason;

    internal DnsBenchmarkViewModel(
        DnsCatalog catalog,
        DnsBenchmarkPlanner planner,
        DnsBenchmarkEngine engine,
        NetworkAdapterCatalogService adapters,
        INetworkOperationGate gate,
        DnsBenchmarkHistoryStore history,
        DnsBenchmarkReportStore reportStore)
    {
        _catalog = catalog;
        _planner = planner;
        _engine = engine;
        _adapters = adapters;
        _gate = gate;
        _history = history;
        _reportStore = reportStore;

        if (Application.Current is { Dispatcher: var dispatcher } && dispatcher.CheckAccess())
            _uiDispatcher = dispatcher;

        Title = LocalizationService.Source("Network.Dns.Title");

        ProtocolFilterOptions =
        [
            new(-1, "Network.Dns.Filter.AllProtocols"),
            new((int)DnsProtocol.Udp, "Network.Dns.Protocol.Udp"),
            new((int)DnsProtocol.Tcp, "Network.Dns.Protocol.Tcp"),
            new((int)DnsProtocol.Doh, "Network.Dns.Protocol.Doh"),
            new((int)DnsProtocol.Dot, "Network.Dns.Protocol.Dot"),
        ];
        FamilyFilterOptions =
        [
            new(-1, "Network.Dns.Filter.AllFamilies"),
            new((int)AddressFamily.InterNetwork, "Network.Dns.Family.Ipv4"),
            new((int)AddressFamily.InterNetworkV6, "Network.Dns.Family.Ipv6"),
        ];
        StateFilterOptions =
        [
            new(-1, "Network.Dns.Filter.AllStates"),
            new(100, "Network.Dns.Filter.RankedOnly"),
            new((int)DnsCandidateState.Measured, "Network.Dns.CandidateState.Measured"),
            new((int)DnsCandidateState.FailFast, "Network.Dns.CandidateState.FailFast"),
            new((int)DnsCandidateState.LocalIpv6Unavailable, "Network.Dns.CandidateState.LocalIpv6Unavailable"),
        ];
        ChartCategories =
        [
            new((int)DnsChartCategory.Overall, "Network.Dns.Category.Overall"),
            new((int)DnsChartCategory.Cached, "Network.Dns.Category.Cached"),
            new((int)DnsChartCategory.UncachedApproximation, "Network.Dns.Category.Uncached"),
            new((int)DnsChartCategory.DotCom, "Network.Dns.Category.DotCom"),
        ];

        InitializeCatalogItems();
        System.ComponentModel.PropertyChangedEventManager.AddHandler(
            LocalizationService.Current, OnLocalizationChanged, nameof(LocalizationService.Culture));
        LoadAdapters();
        SyncCatalogSelectionFromMode();
        RebuildPlan();
        UpdateStatusText();
    }

    public ObservableCollection<NetworkAdapterChoice> Adapters { get; } = [];
    public ObservableCollection<DnsCustomSelectionItem> CustomEndpoints { get; } = [];
    public ObservableCollection<DnsRankGroupOption> RankGroups { get; } = [];
    public ObservableCollection<DnsRecommendedServerOption> RecommendedServers { get; } = [];
    public ObservableCollection<DnsChartBarItem> ChartBars { get; } = [];
    public ObservableCollection<string> RecommendationLimitations { get; } = [];
    public BulkObservableCollection<DnsCandidateRow> Rows { get; } = [];
    public IReadOnlyList<DnsCatalogCandidateItem> CatalogSelections { get; private set; } = [];
    public IReadOnlyList<DnsFilterOption> ProtocolFilterOptions { get; }
    public IReadOnlyList<DnsFilterOption> FamilyFilterOptions { get; }
    public IReadOnlyList<DnsFilterOption> StateFilterOptions { get; }
    public IReadOnlyList<DnsFilterOption> ChartCategories { get; }

    internal DnsBenchmarkHistoryStore HistoryStore => _history;
    internal DnsCatalog Catalog => _catalog;
    internal DnsBenchmarkPlanner Planner => _planner;
    internal DnsBenchmarkResult? CurrentResult => _currentResult;

    internal Func<string, string, string?>? PickSavePath { get; set; }
    internal Func<string, bool>? CopyText { get; set; }
    internal Func<string, string, bool>? Confirm { get; set; }
    internal Action? OpenCandidateSelector { get; set; }
    internal Action? OpenHistory { get; set; }
    internal Action? ShowAllProviders { get; set; }

    [ObservableProperty] private NetworkAdapterChoice? _selectedAdapter;
    [ObservableProperty] private string _currentDnsSummaryText = string.Empty;
    [ObservableProperty] private bool _includeCurrent = true;
    [ObservableProperty] private DnsBenchmarkMode _selectedMode = DnsBenchmarkMode.Quick;
    [ObservableProperty] private bool _useUdp = true;
    [ObservableProperty] private bool _useTcp = true;
    [ObservableProperty] private bool _useDoh = true;
    [ObservableProperty] private bool _useDot = true;
    [ObservableProperty] private bool _useIpv4 = true;
    [ObservableProperty] private bool _useIpv6 = true;
    [ObservableProperty] private int _customSamples = 30;
    [ObservableProperty] private int _customConcurrency = 12;
    [ObservableProperty] private int _customTimeoutMs = 2000;

    [ObservableProperty] private int _selectedCandidatesCount;
    [ObservableProperty] private int _plannedQueriesCount;
    [ObservableProperty] private int _effectiveSamplesCount;
    [ObservableProperty] private string _candidatesCounterText = "0 / 100";
    [ObservableProperty] private string _planSummaryText = string.Empty;
    [ObservableProperty] private string _planScopeNoticeText = string.Empty;
    [ObservableProperty] private string _resultScopeNoticeText = string.Empty;
    [ObservableProperty] private string _planBannerText = string.Empty;
    [ObservableProperty] private string _planBannerTone = "Neutral";
    [ObservableProperty] private bool _hasPlanBanner;
    [ObservableProperty] private bool _planIsValid;

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private DnsBenchmarkState? _benchmarkState;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _statusTone = "Neutral";
    [ObservableProperty] private string _operationNoticeText = string.Empty;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _candidatesProgressText = "0 / 0";
    [ObservableProperty] private string _queriesProgressText = "0 / 0";
    [ObservableProperty] private string _etaText = "—";
    [ObservableProperty] private bool _hasRunDetails;

    [ObservableProperty] private int _resultSubTabIndex;
    [ObservableProperty] private bool _hasResults;
    [ObservableProperty] private bool _canSaveHistory;
    [ObservableProperty] private bool _hasSavedCurrentToHistory;
    [ObservableProperty] private DnsRankGroupOption? _selectedRankGroup;
    [ObservableProperty] private int _chartCategoryIndex;
    [ObservableProperty] private string _chartCategoryNote = string.Empty;
    [ObservableProperty] private string _chartScaleLabel = string.Empty;
    [ObservableProperty] private string _currentBaselineText = string.Empty;

    [ObservableProperty] private bool _hasRecommendation;
    [ObservableProperty] private bool _showAllCandidates;
    [ObservableProperty] private string _currentDnsAssessment = string.Empty;
    [ObservableProperty] private IReadOnlyList<DnsWindowsChoice> _windowsChoices = [];
    [ObservableProperty] private AddressFamily _recommendedFamily = AddressFamily.InterNetwork;
    [ObservableProperty] private bool _hasRecommendedServers;
    [ObservableProperty] private int _testedProviderCount;
    [ObservableProperty] private int _evaluatedCandidateCount;
    [ObservableProperty] private int _respondedCount;
    [ObservableProperty] private int _unresponsiveCount;
    [ObservableProperty] private int _eligibleProviderCount;
    [ObservableProperty] private string _recommendedListNoteText = string.Empty;

    public bool IsRecommendedIpv4
    {
        get => RecommendedFamily == AddressFamily.InterNetwork;
        set { if (value) RecommendedFamily = AddressFamily.InterNetwork; }
    }

    public bool IsRecommendedIpv6
    {
        get => RecommendedFamily == AddressFamily.InterNetworkV6;
        set { if (value) RecommendedFamily = AddressFamily.InterNetworkV6; }
    }

    public sealed record DnsWindowsChoice(string Family, string Message, string? Preferred = null, string? Alternate = null)
    {
        public bool CanCopy => Preferred is not null && Alternate is not null;
    }
    [ObservableProperty] private string _noRecommendationText = string.Empty;
    [ObservableProperty] private string _recommendedGroupDetails = string.Empty;
    [ObservableProperty] private string _recommendedPrimaryName = string.Empty;
    [ObservableProperty] private string _recommendedPrimaryAddress = string.Empty;
    [ObservableProperty] private string _recommendedPrimaryEndpoint = string.Empty;
    [ObservableProperty] private bool _hasPrimaryEndpoint;
    [ObservableProperty] private string _recommendedPrimaryLatency = string.Empty;
    [ObservableProperty] private string _recommendedPrimaryReliability = string.Empty;
    [ObservableProperty] private bool _hasRecommendedSecondary;
    [ObservableProperty] private string _recommendedSecondaryName = string.Empty;
    [ObservableProperty] private string _recommendedSecondaryAddress = string.Empty;
    [ObservableProperty] private string _recommendedSecondaryEndpoint = string.Empty;
    [ObservableProperty] private bool _hasSecondaryEndpoint;
    [ObservableProperty] private string _recommendationReasonText = string.Empty;
    [ObservableProperty] private string _recommendationComparisonText = string.Empty;

    [ObservableProperty] private DnsCandidateRow? _selectedRow;
    [ObservableProperty] private bool _showAdvancedColumns;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private int _protocolFilterIndex;
    [ObservableProperty] private int _familyFilterIndex;
    [ObservableProperty] private int _stateFilterIndex;
    [ObservableProperty] private string _sortColumn = "Rank";
    [ObservableProperty] private bool _sortAscending = true;
    [ObservableProperty] private string _actionFeedbackText = string.Empty;

    public bool CanConfigure => !IsRunning;
    public bool CanStart => !IsRunning && PlanIsValid;
    public bool CanCancel => IsRunning;
    public bool CanOpenAllProviders => !IsRunning && HasResults && _currentResult is { Candidates.Count: > 0 };
    public bool ShowEmpty => !IsRunning && !HasResults;
    public bool CanExport => !IsRunning && _currentResult is { Candidates.Count: > 0 };
    public bool IsQuickMode
    {
        get => SelectedMode == DnsBenchmarkMode.Quick;
        set { if (value) SelectedMode = DnsBenchmarkMode.Quick; }
    }
    public bool IsCompleteMode
    {
        get => SelectedMode == DnsBenchmarkMode.Complete;
        set { if (value) SelectedMode = DnsBenchmarkMode.Complete; }
    }
    public bool IsCustomMode
    {
        get => SelectedMode == DnsBenchmarkMode.Custom;
        set { if (value) SelectedMode = DnsBenchmarkMode.Custom; }
    }

    public string ModeDescriptionText => LocalizationService.Current[SelectedMode switch
    {
        DnsBenchmarkMode.Quick => "Network.Dns.Mode.QuickHint",
        DnsBenchmarkMode.Complete => "Network.Dns.Mode.CompleteHint",
        _ => "Network.Dns.Mode.CustomHint",
    }];

    partial void OnSelectedAdapterChanged(NetworkAdapterChoice? value)
    {
        UpdateCurrentDnsSummary();
        if (!IsRunning) RebuildPlan();
    }

    partial void OnIncludeCurrentChanged(bool value) { if (!IsRunning) RebuildPlan(); }
    partial void OnUseUdpChanged(bool value) { if (!IsRunning) OnProtocolOrFamilyChanged(); }
    partial void OnUseTcpChanged(bool value) { if (!IsRunning) OnProtocolOrFamilyChanged(); }
    partial void OnUseDohChanged(bool value) { if (!IsRunning) OnProtocolOrFamilyChanged(); }
    partial void OnUseDotChanged(bool value) { if (!IsRunning) OnProtocolOrFamilyChanged(); }
    partial void OnUseIpv4Changed(bool value) { if (!IsRunning) OnProtocolOrFamilyChanged(); }
    partial void OnUseIpv6Changed(bool value) { if (!IsRunning) OnProtocolOrFamilyChanged(); }
    partial void OnCustomSamplesChanged(int value) { if (!IsRunning) RebuildPlan(); }
    partial void OnCustomConcurrencyChanged(int value) { if (!IsRunning) RebuildPlan(); }
    partial void OnCustomTimeoutMsChanged(int value) { if (!IsRunning) RebuildPlan(); }

    partial void OnSelectedModeChanged(DnsBenchmarkMode value)
    {
        OnPropertyChanged(nameof(IsQuickMode));
        OnPropertyChanged(nameof(IsCompleteMode));
        OnPropertyChanged(nameof(IsCustomMode));
        OnPropertyChanged(nameof(ModeDescriptionText));
        if (IsRunning) return;
        _hasManualCatalogOverride = false;
        SyncCatalogSelectionFromMode();
        RebuildPlan();
    }

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(CanConfigure));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanSaveHistory));
        OnPropertyChanged(nameof(CanOpenAllProviders));
    }

    partial void OnHasResultsChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(CanOpenAllProviders));
    }
    partial void OnPlanIsValidChanged(bool value) => OnPropertyChanged(nameof(CanStart));
    partial void OnSearchQueryChanged(string value) => ApplyRowView();
    partial void OnProtocolFilterIndexChanged(int value) => ApplyRowView();
    partial void OnFamilyFilterIndexChanged(int value) => ApplyRowView();
    partial void OnStateFilterIndexChanged(int value) => ApplyRowView();
    partial void OnSelectedRankGroupChanged(DnsRankGroupOption? value)
    {
        RefreshGroupPresentation();
        ApplyRowView();
    }

    partial void OnShowAllCandidatesChanged(bool value) => ApplyRowView();
    partial void OnChartCategoryIndexChanged(int value) => RefreshChart();
    partial void OnRecommendedFamilyChanged(AddressFamily value)
    {
        OnPropertyChanged(nameof(IsRecommendedIpv4));
        OnPropertyChanged(nameof(IsRecommendedIpv6));
        RefreshRecommendedServers();
    }

    private void OnProtocolOrFamilyChanged()
    {
        if (!_hasManualCatalogOverride)
            SyncCatalogSelectionFromMode();
        RebuildPlan();
    }

    private void InitializeCatalogItems()
    {
        var snapshot = _catalog.GetSnapshot();
        var expanded = DnsBenchmarkPlanner.ExpandCatalog(snapshot);
        CatalogSelections = expanded.Select(entry => new DnsCatalogCandidateItem(entry.Profile, entry.Candidate)).ToArray();
    }

    internal void LoadAdapters(IReadOnlyList<AdapterInfo>? source = null, string? preserveId = null)
    {
        var adapters = source ?? _adapters.GetAdapters();
        var currentId = preserveId ?? SelectedAdapter?.Adapter.Id;
        Adapters.Clear();
        foreach (var adapter in adapters)
            Adapters.Add(new NetworkAdapterChoice(adapter));
        var selected = NetworkAdapterCatalogService.FindById(adapters, currentId) ??
            NetworkAdapterCatalogService.SelectDefault(adapters);
        SelectedAdapter = selected is null ? null : Adapters.FirstOrDefault(choice => choice.Adapter.Id == selected.Id);
        UpdateCurrentDnsSummary();
    }

    [RelayCommand]
    private void ReloadAdapters()
    {
        if (IsRunning) return;
        LoadAdapters();
        RebuildPlan();
    }

    private void UpdateCurrentDnsSummary()
    {
        var adapter = SelectedAdapter?.Adapter;
        if (adapter is null)
        {
            CurrentDnsSummaryText = LocalizationService.Current["Network.Adapter.None"];
            return;
        }
        var servers = adapter.DnsServerAddresses.Where(address => !DnsBenchmarkPlanner.IsLegacyIpv6Placeholder(address)).Distinct().ToArray();
        CurrentDnsSummaryText = servers.Length > 0
            ? string.Join(", ", servers.Select(address => address.ToString()))
            : LocalizationService.Current["Network.Dns.Adapter.NoDns"];
    }

    private void SyncCatalogSelectionFromMode()
    {
        var activeProtocols = ActiveProtocols().ToHashSet();
        if (SelectedMode == DnsBenchmarkMode.Quick)
        {
            var quickKeys = CatalogSelections
                .Where(item => item.Profile.AutoSelect && item.Profile.Quick &&
                    activeProtocols.Contains(item.Candidate.Protocol) &&
                    IsFamilyEnabled(item.Candidate.Family))
                .Select(item => item.Candidate.Key)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var item in CatalogSelections)
                item.IsSelected = quickKeys.Contains(item.Candidate.Key);
        }
        else if (SelectedMode == DnsBenchmarkMode.Complete)
        {
            foreach (var item in CatalogSelections)
            {
                item.IsSelected = item.Profile.AutoSelect &&
                    activeProtocols.Contains(item.Candidate.Protocol) &&
                    IsFamilyEnabled(item.Candidate.Family);
            }
        }
        else
        {
            foreach (var item in CatalogSelections)
                item.IsSelected = false;
        }
    }

    private bool IsFamilyEnabled(AddressFamily family) =>
        (family == AddressFamily.InterNetwork && UseIpv4) ||
        (family == AddressFamily.InterNetworkV6 && UseIpv6);

    private List<DnsProtocol> ActiveProtocols()
    {
        var list = new List<DnsProtocol>(4);
        if (UseUdp) list.Add(DnsProtocol.Udp);
        if (UseTcp) list.Add(DnsProtocol.Tcp);
        if (UseDoh) list.Add(DnsProtocol.Doh);
        if (UseDot) list.Add(DnsProtocol.Dot);
        return list;
    }

    internal DnsBenchmarkRequest BuildRequest()
    {
        var protocols = ActiveProtocols();
        var customSelections = CustomEndpoints.Where(e => !e.IsControl).Select(e => e.Selection).ToList();
        var controlSelections = CustomEndpoints.Where(e => e.IsControl).Select(e => e.Selection).ToList();
        IReadOnlyList<string>? profileIds = null;

        if (!_hasManualCatalogOverride && UseIpv4 && UseIpv6)
        {
            profileIds = SelectedMode == DnsBenchmarkMode.Custom ? Array.Empty<string>() : null;
        }
        else
        {
            var checkedItems = CatalogSelections
                .Where(item => item.IsSelected && protocols.Contains(item.Candidate.Protocol) && IsFamilyEnabled(item.Candidate.Family))
                .ToArray();

            var groupedByProfile = CatalogSelections
                .Where(item => protocols.Contains(item.Candidate.Protocol))
                .GroupBy(item => item.Profile.Id, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

            var allSelectedProfilesWhole = UseIpv4 && UseIpv6 && checkedItems
                .GroupBy(item => item.Profile.Id, StringComparer.Ordinal)
                .All(group => groupedByProfile.TryGetValue(group.Key, out var all) && group.Count() == all.Length);

            if (allSelectedProfilesWhole)
            {
                profileIds = checkedItems.Select(item => item.Profile.Id).Distinct(StringComparer.Ordinal).ToArray();
            }
            else
            {
                profileIds = Array.Empty<string>();
                foreach (var item in checkedItems)
                {
                    customSelections.Add(new DnsEndpointSelection(
                        item.Profile.Name,
                        item.Candidate.Protocol,
                        [item.Candidate.Address],
                        item.Candidate.Port,
                        item.Candidate.DohUri,
                        item.Candidate.DotHost));
                }
            }
        }

        int? samples = SelectedMode == DnsBenchmarkMode.Custom ? CustomSamples : null;
        int? concurrency = SelectedMode == DnsBenchmarkMode.Custom ? CustomConcurrency : null;
        int? timeoutMs = SelectedMode == DnsBenchmarkMode.Custom ? CustomTimeoutMs : null;

        return new DnsBenchmarkRequest(
            SelectedMode,
            SelectedAdapter?.Adapter.Id,
            IncludeCurrent,
            profileIds,
            protocols,
            customSelections.Count > 0 ? customSelections : null,
            controlSelections.Count > 0 ? controlSelections : null,
            samples,
            concurrency,
            timeoutMs);
    }

    internal DnsPlanResult PreviewPlan(DnsBenchmarkRequest? overrideRequest = null) =>
        _planner.CreatePlan(overrideRequest ?? BuildRequest());

    internal void ApplyManualSelection(bool customized)
    {
        _hasManualCatalogOverride = customized;
        RebuildPlan();
    }

    internal DnsPlanResult TryAddCustomEndpoint(string name, DnsProtocol protocol, string addressesRaw,
        int? port, string? dohUri, string? dotHost, bool isControl)
    {
        var addresses = addressesRaw
            .Split([',', ';', '\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var selection = new DnsEndpointSelection(
            name.Trim(),
            protocol,
            addresses,
            port,
            protocol == DnsProtocol.Doh ? dohUri?.Trim() : null,
            protocol == DnsProtocol.Dot ? dotHost?.Trim() : null);

        var tempItem = new DnsCustomSelectionItem(Guid.NewGuid().ToString("N"), selection, isControl);
        CustomEndpoints.Add(tempItem);
        var result = PreviewPlan();
        if (!result.IsValid)
        {
            CustomEndpoints.Remove(tempItem);
            RebuildPlan();
            return result;
        }
        RebuildPlan();
        return result;
    }

    internal void RemoveCustomEndpoint(DnsCustomSelectionItem item)
    {
        if (CustomEndpoints.Remove(item))
            RebuildPlan();
    }

    internal void RebuildPlan()
    {
        _latestPlanResult = PreviewPlan();
        var plan = _latestPlanResult.Plan;
        SelectedCandidatesCount = plan?.Candidates.Count ?? 0;
        PlannedQueriesCount = plan?.PlannedQueries ?? 0;
        EffectiveSamplesCount = plan?.SamplesPerCandidate ?? 0;
        CandidatesCounterText = $"{SelectedCandidatesCount} / {DnsBenchmarkPlanner.MaxCandidates}";
        PlanIsValid = _latestPlanResult.IsValid;
        PlanSummaryText = plan is not null
            ? LocalizationService.Current.Format("Network.Dns.Plan.Summary",
                plan.Candidates.Count, plan.PlannedQueries, plan.SamplesPerCandidate)
            : LocalizationService.Current["Network.Dns.Plan.InvalidSummary"];
        PlanScopeNoticeText = QuickScopeText(plan, "Network.Dns.Scope.QuickPlan");

        if (_latestPlanResult.Issues.Count > 0)
        {
            var culture = LocalizationService.Current.Culture;
            PlanBannerText = string.Join(" ", _latestPlanResult.Issues.Select(issue => DnsTextFormatter.PlanIssueText(issue, culture)));
            PlanBannerTone = _latestPlanResult.IsValid ? "Warning" : "Danger";
            HasPlanBanner = true;
        }
        else
        {
            PlanBannerText = string.Empty;
            PlanBannerTone = "Neutral";
            HasPlanBanner = false;
        }
    }

    [RelayCommand]
    private void OpenCandidates()
    {
        if (!CanConfigure) return;
        OpenCandidateSelector?.Invoke();
    }

    [RelayCommand]
    private void OpenHistoryWindow() => OpenHistory?.Invoke();

    [RelayCommand]
    private void OpenAllProviders()
    {
        if (!CanOpenAllProviders) return;
        ShowAllProviders?.Invoke();
    }

    [RelayCommand]
    private async Task StartBenchmarkAsync()
    {
        if (IsRunning) return;
        RebuildPlan();
        if (!_latestPlanResult.IsValid || _latestPlanResult.Plan is not { } plan)
            return;

        if (_gate.IsBusy)
        {
            OperationNoticeText = LocalizationService.Current["Network.Dns.Error.OperationBusy"];
            StatusTone = "Warning";
            return;
        }

        _activePlan = plan;
        _resultAdapterName = SelectedAdapter?.Adapter.Name;
        OperationNoticeText = string.Empty;
        ActionFeedbackText = string.Empty;
        ResultScopeNoticeText = string.Empty;
        HasSavedCurrentToHistory = false;
        CanSaveHistory = false;

        _rowsByKey.Clear();
        _allRows.Clear();
        foreach (var candidate in plan.Candidates)
        {
            var initial = new DnsCandidateResult(
                candidate,
                DnsCandidateState.Pending,
                new DnsStatistics(0, 0, 0, 0, 0, 0, null, null, null, null, null, null, null, null),
                new Dictionary<DnsCategory, DnsStatistics>(),
                DnsDiagnosis.NotRun,
                DnsDiagnosis.NotRun,
                DnsDiagnosis.NotRun,
                DnsDiagnosis.NotRun,
                new DnsConnectionTimings(null, null, 0, null, null),
                new DnsPhaseCounts(
                    DnsBenchmarkPlanner.AuxiliaryQueries(candidate, plan.Mode) +
                    (DnsBenchmarkPlanner.ShouldMeasure(candidate) ? plan.SamplesPerCandidate : 0),
                    0, 0, 0, 0, 0, 0),
                []);
            var row = new DnsCandidateRow(initial);
            _rowsByKey[candidate.Key] = row;
            _allRows.Add(row);
        }
        ApplyRowView();
        HasResults = true;
        CurrentDnsAssessment = string.Empty;
        WindowsChoices = [];
        RecommendedServers.Clear();
        HasRecommendedServers = false;
        TestedProviderCount = 0;
        EvaluatedCandidateCount = 0;
        EligibleProviderCount = 0;
        RecommendedListNoteText = string.Empty;
        RankGroups.Clear();
        ChartBars.Clear();
        SelectedRankGroup = null;
        RefreshGroupPresentation();

        BenchmarkState = DnsBenchmarkState.Running;
        _statusKey = "Network.Dns.RunState.Running";
        _statusReason = null;
        StatusTone = "Info";
        UpdateStatusText();
        ProgressPercent = 0;
        CandidatesProgressText = $"0 / {plan.Candidates.Count}";
        QueriesProgressText = $"0 / {plan.PlannedQueries}";
        EtaText = LocalizationService.Current["Network.Dns.Eta.Unavailable"];
        HasRunDetails = true;
        IsRunning = true;

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        IProgress<DnsBenchmarkProgress> progress = new Progress<DnsBenchmarkProgress>(OnProgressUpdate);

        try
        {
            var result = await _engine.RunAsync(plan, progress, _cts.Token);
            ApplyFinalResult(result);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("network.dns.ui", error, "DNS benchmark failed");
            BenchmarkState = DnsBenchmarkState.Failed;
            _statusKey = "Network.Dns.RunState.Failed";
            _statusReason = "UnexpectedError";
            StatusTone = "Danger";
            UpdateStatusText();
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            IsRunning = false;
            OnPropertyChanged(nameof(CanExport));
            OnPropertyChanged(nameof(CanSaveHistory));
        }
    }

    internal event Action? CancelRequested;

    [RelayCommand]
    private void Cancel()
    {
        if (!IsRunning) return;
        CancelRequested?.Invoke();
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { }
        _engine.Cancel();
    }

    private void OnProgressUpdate(DnsBenchmarkProgress update)
    {
        if (_uiDispatcher is not null && !_uiDispatcher.CheckAccess())
        {
            _uiDispatcher.BeginInvoke(() => OnProgressUpdate(update));
            return;
        }
        if (!IsRunning) return;

        foreach (var item in update.UpdatedResults)
        {
            if (_rowsByKey.TryGetValue(item.Candidate.Key, out var row))
                row.Update(item);
        }

        var completedCandidates = _allRows.Count(r => r.State != DnsCandidateState.Pending);
        CandidatesProgressText = $"{completedCandidates} / {update.Candidates}";
        QueriesProgressText = FormatQueriesProgress(update.FinalizedQueries, update.PlannedQueries, update.OmittedQueries, update.InterruptedQueries);
        ProgressPercent = update.PlannedQueries > 0
            ? Math.Clamp(update.FractionFinalized * 100.0, 0, 100)
            : 0;
        EtaText = update.Eta is { } eta
            ? FormatRemaining(eta)
            : LocalizationService.Current["Network.Dns.Eta.Unavailable"];

        ApplyRowView();
    }

    private void ApplyFinalResult(DnsBenchmarkResult result, bool fromHistory = false)
    {
        _currentResult = result;
        _activePlan = result.Plan;
        BenchmarkState = result.State;

        if (result.Candidates.Count > 0)
        {
            foreach (var item in result.Candidates)
            {
                if (_rowsByKey.TryGetValue(item.Candidate.Key, out var row))
                {
                    row.Update(item, null);
                }
                else
                {
                    var created = new DnsCandidateRow(item);
                    _rowsByKey[item.Candidate.Key] = created;
                    _allRows.Add(created);
                }
            }
        }

        var completedCandidates = _allRows.Count(r => r.State != DnsCandidateState.Pending);
        CandidatesProgressText = $"{completedCandidates} / {result.Plan.Candidates.Count}";
        QueriesProgressText = FormatQueriesProgress(
            result.Queries.Finalized, result.Queries.Planned,
            result.Queries.Omitted, result.Queries.Interrupted);

        if (result.State == DnsBenchmarkState.Completed && result.Queries.Omitted == 0 && result.Queries.Interrupted == 0)
            ProgressPercent = 100.0;
        else
            ProgressPercent = result.Queries.Planned > 0
                ? Math.Clamp(result.Queries.Finalized * 100.0 / result.Queries.Planned, 0, 100)
                : 0;

        EtaText = LocalizationService.Current["Network.Dns.Eta.Unavailable"];
        HasRunDetails = true;
        HasResults = _allRows.Count > 0;
        CanSaveHistory = !fromHistory && result.Candidates.Count > 0;

        (_statusKey, StatusTone) = result.State switch
        {
            DnsBenchmarkState.Completed => ("Network.Dns.RunState.Completed", "Success"),
            DnsBenchmarkState.Cancelled => ("Network.Dns.RunState.Cancelled", "Warning"),
            DnsBenchmarkState.Interrupted => ("Network.Dns.RunState.Interrupted", "Warning"),
            DnsBenchmarkState.Partial => ("Network.Dns.RunState.Partial", "Warning"),
            _ => ("Network.Dns.RunState.Failed", "Danger"),
        };
        _statusReason = result.Reason;
        UpdateStatusText();

        OperationNoticeText = result.Reason == "NetworkOperationBusy"
            ? LocalizationService.Current["Network.Dns.Error.OperationBusy"]
            : DnsTextFormatter.ResultReasonText(result.Reason, LocalizationService.Current.Culture);
        ResultScopeNoticeText = QuickScopeText(result.Plan, "Network.Dns.Scope.QuickResult", result.Candidates);
        RefreshWindowsRecommendations();
        RefreshRecommendedServers();

        RankGroups.Clear();
        foreach (var group in result.Ranking)
            RankGroups.Add(new DnsRankGroupOption(group));

        SelectedRankGroup = RankGroups
            .Where(g => g.HasRecommendation)
            .OrderByDescending(g => g.Group.Recommendation?.Secondary is not null)
            .ThenByDescending(g => g.Group.Protocol == DnsProtocol.Udp)
            .ThenByDescending(g => g.Group.Filtering != DnsFiltering.Unknown)
            .ThenByDescending(g => g.Group.Ordered.Count)
            .FirstOrDefault() ?? RankGroups.FirstOrDefault();
        ApplyRowView();
        RefreshGroupPresentation();
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanSaveHistory));
        OnPropertyChanged(nameof(CanOpenAllProviders));

        if (!fromHistory && result.Reason != "NetworkOperationBusy")
            Notifications?.Publish(ModuleNotificationFactory.ForDnsBenchmark(
                $"network:dns:{Guid.NewGuid():N}", result.State, completedCandidates));
    }

    internal void LoadHistoryRun(DnsHistoryRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (IsRunning) return;
        _rowsByKey.Clear();
        _allRows.Clear();
        _resultAdapterName = run.AdapterName;
        HasSavedCurrentToHistory = true;
        ApplyFinalResult(run.ToBenchmarkResult(), fromHistory: true);
        ActionFeedbackText = LocalizationService.Current.Format("Network.Dns.History.Loaded",
            run.At.ToLocalTime().ToString("g", LocalizationService.Current.Culture));
    }

    [RelayCommand]
    private void SaveToHistory()
    {
        if (IsRunning || _currentResult is not { Candidates.Count: > 0 } result) return;
        try
        {
            _history.Save(result, _resultAdapterName);
            HasSavedCurrentToHistory = true;
            ActionFeedbackText = LocalizationService.Current["Network.Dns.History.Saved"];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            DiagnosticTrace.Operation("network.dns.history.save", ex, "failed to save DNS history");
            ActionFeedbackText = LocalizationService.Current["Network.Dns.History.SaveFailed"];
        }
    }

    [RelayCommand]
    private Task ExportCsvAsync() => ExportFileAsync(csv: true);

    [RelayCommand]
    private Task ExportTxtAsync() => ExportFileAsync(csv: false);

    [RelayCommand]
    private async Task ExportJsonAsync()
    {
        if (IsRunning || _currentResult is null) return;
        try
        {
            var path = await _reportStore.SaveAsync(_currentResult);
            ActionFeedbackText = LocalizationService.Current.Format("Network.Export.Saved", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            DiagnosticTrace.Operation("network.dns.export.json", ex, "DNS JSON export failed");
            ActionFeedbackText = LocalizationService.Current["Network.Export.Failed"];
        }
    }

    private async Task ExportFileAsync(bool csv)
    {
        if (IsRunning || _currentResult is not { Candidates.Count: > 0 } result)
        {
            ActionFeedbackText = LocalizationService.Current["Network.Export.Empty"];
            return;
        }
        var loc = LocalizationService.Current;
        var now = DateTime.Now;
        var name = csv ? NetworkReportExporter.SuggestedDnsCsvName(now) : NetworkReportExporter.SuggestedDnsTxtName(now);
        var filter = loc[csv ? "Network.Export.CsvFilter" : "Network.Export.TxtFilter"];
        var path = PickSavePath?.Invoke(name, filter);
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            if (csv)
                await NetworkReportExporter.WriteDnsCsvAsync(path, result, _resultAdapterName, loc.Culture);
            else
                await NetworkReportExporter.WriteDnsTxtAsync(path, result, _resultAdapterName, loc.Culture, DateTimeOffset.Now);
            ActionFeedbackText = loc.Format("Network.Export.Saved", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            DiagnosticTrace.Operation("network.dns.export", ex, "DNS report export failed");
            ActionFeedbackText = loc["Network.Export.Failed"];
        }
    }

    [RelayCommand]
    private void CopyWindowsAddress(string? address)
    {
        if (address is not null && WindowsChoices.Any(choice => choice.CanCopy &&
                (choice.Preferred == address || choice.Alternate == address)))
            CopyValue(address);
    }

    private void RefreshWindowsRecommendations()
    {
        if (_currentResult is not { } result)
            return;

        var loc = LocalizationService.Current;
        var current = result.Candidates.Where(item => item.Candidate.Protocol == DnsProtocol.Udp &&
            item.Candidate.Source.HasFlag(DnsCandidateSource.Current) && item.Overall.Executed > 0).ToArray();
        var healthy = current.Count(item => DnsRanking.Eligible(item, result.Plan.SamplesPerCandidate));
        var interrupted = result.State is not (DnsBenchmarkState.Completed or DnsBenchmarkState.Partial);
        CurrentDnsAssessment = interrupted ? loc["Network.Dns.Simple.RunIncomplete"] : current.Length == 0
            ? loc["Network.Dns.Simple.CurrentUntested"]
            : loc.Format(healthy == current.Length ? "Network.Dns.Simple.CurrentGood" : "Network.Dns.Simple.CurrentIssues",
                healthy, current.Length);

        WindowsChoices = new[] { AddressFamily.InterNetwork, AddressFamily.InterNetworkV6 }.Select(family =>
        {
            var label = loc[family == AddressFamily.InterNetwork ? "Network.Dns.Family.Ipv4" : "Network.Dns.Family.Ipv6"];
            if (!interrupted && DnsOfficialPairs.SelectWindowsPair(result, family) is { } pair)
            {
                var latency = DnsTextFormatter.FormatLatency(pair.Preferred.Overall.MedianMs, loc.Culture);
                var reliability = DnsTextFormatter.FormatRate(
                    Math.Min(pair.Preferred.Overall.SuccessRate ?? 0, pair.Alternate.Overall.SuccessRate ?? 0), loc.Culture);
                var filtering = DnsTextFormatter.FilteringText(pair.Preferred.Candidate.Filtering, loc.Culture);
                return new DnsWindowsChoice(label, loc.Format("Network.Dns.Simple.Pair", pair.Preferred.Candidate.Name,
                    latency, reliability, filtering), pair.Preferred.Candidate.Address, pair.Alternate.Candidate.Address);
            }

            var candidates = result.Candidates.Where(item => item.Candidate.Family == family &&
                item.Candidate.Protocol == DnsProtocol.Udp && item.Candidate.Port == 53).ToArray();
            var key = interrupted ? "RunIncomplete" :
                candidates.Length == 0 ? "FamilyUntested" :
                candidates.All(item => item.State == DnsCandidateState.LocalIpv6Unavailable) ? "Ipv6Unavailable" :
                candidates.All(item => !DnsRanking.Eligible(item, result.Plan.SamplesPerCandidate)) ? "TooFewResponses" :
                "NoTestedPair";
            var documented = candidates.FirstOrDefault(item => DnsRanking.Eligible(item, result.Plan.SamplesPerCandidate) &&
                DnsOfficialPairs.Find(item.Candidate) is { } official &&
                !candidates.Any(other => other.Candidate.Address == (item.Candidate.Address == official.Preferred ?
                    official.Alternate : official.Preferred) && other.Overall.Executed > 0));
            var message = loc["Network.Dns.Simple." + key];
            if (!interrupted && documented is not null && DnsOfficialPairs.Find(documented.Candidate) is { } pairInfo)
                message += " " + loc.Format("Network.Dns.Simple.Documented", documented.Candidate.Address == pairInfo.Preferred
                    ? pairInfo.Alternate : pairInfo.Preferred);
            return new DnsWindowsChoice(label, message);
        }).ToArray();
    }

    private void RefreshRecommendedServers()
    {
        RecommendedServers.Clear();
        if (_currentResult is not { } result)
        {
            HasRecommendedServers = false;
            TestedProviderCount = 0;
            EvaluatedCandidateCount = 0;
            EligibleProviderCount = 0;
            RecommendedListNoteText = string.Empty;
            return;
        }

        var loc = LocalizationService.Current;
        var measured = result.Candidates.Where(candidate => candidate.Overall.Executed > 0).ToArray();
        EvaluatedCandidateCount = measured.Length;
        TestedProviderCount = measured
            .Where(candidate => candidate.Candidate.Source.HasFlag(DnsCandidateSource.Catalog) ||
                candidate.Candidate.Source.HasFlag(DnsCandidateSource.Custom) ||
                candidate.Candidate.Source.HasFlag(DnsCandidateSource.Control))
            .Select(candidate => candidate.Candidate.Provider ?? candidate.Candidate.Name)
            .Where(provider => !string.IsNullOrWhiteSpace(provider))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        var eligible = DnsOfficialPairs.SelectRecommendations(result, RecommendedFamily, int.MaxValue);
        EligibleProviderCount = eligible.Select(pair => pair.ProfileName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var shown = DnsOfficialPairs.SelectRecommendations(result, RecommendedFamily, 5);
        var slowestMs = shown.Select(pair => pair.Preferred.Overall.MedianMs ?? 0).DefaultIfEmpty().Max();
        foreach (var pair in shown)
            RecommendedServers.Add(new DnsRecommendedServerOption(pair, slowestMs));
        HasRecommendedServers = RecommendedServers.Count > 0;

        var interrupted = result.State is not (DnsBenchmarkState.Completed or DnsBenchmarkState.Partial);
        if (shown.Count == 0)
            RecommendedListNoteText = RecommendationUnavailableReason(result, RecommendedFamily, interrupted);
        else if (shown.Count < 5)
            RecommendedListNoteText = loc.Format("Network.Dns.Recommended.Fewer", shown.Count);
        else if (eligible.Count > shown.Count)
            RecommendedListNoteText = loc.Format("Network.Dns.Recommended.Capped", shown.Count, EligibleProviderCount);
        else
            RecommendedListNoteText = string.Empty;
    }

    private static string RecommendationUnavailableReason(DnsBenchmarkResult result, AddressFamily family, bool interrupted)
    {
        var loc = LocalizationService.Current;
        if (interrupted) return loc["Network.Dns.Simple.RunIncomplete"];
        var candidates = result.Candidates.Where(item => item.Candidate.Family == family &&
            item.Candidate.Protocol == DnsProtocol.Udp && item.Candidate.Port == 53).ToArray();
        var key = candidates.Length == 0 ? "FamilyUntested" :
            candidates.All(item => item.State == DnsCandidateState.LocalIpv6Unavailable) ? "Ipv6Unavailable" :
            candidates.All(item => !DnsRanking.Eligible(item, result.Plan.SamplesPerCandidate)) ? "TooFewResponses" :
            "NoTestedPair";
        return loc["Network.Dns.Simple." + key];
    }

    [RelayCommand]
    private void CopyRecommendedPreferred(DnsRecommendedServerOption? item)
    {
        if (item is not null && RecommendedServers.Contains(item)) CopyValue(item.PreferredAddress);
    }

    [RelayCommand]
    private void CopyRecommendedAlternate(DnsRecommendedServerOption? item)
    {
        if (item is not null && RecommendedServers.Contains(item)) CopyValue(item.AlternateAddress);
    }

    [RelayCommand]
    private void CopyPrimaryIp() => CopyValue(_currentResult is null ? null : SelectedRankGroup?.Group.Recommendation?.Primary.Address);

    [RelayCommand]
    private void CopyPrimaryEndpoint()
    {
        var primary = SelectedRankGroup?.Group.Recommendation?.Primary;
        if (primary is null) return;
        CopyValue(primary.DohUri ?? primary.DotHost ?? primary.Address);
    }

    [RelayCommand]
    private void CopySecondaryIp() => CopyValue(SelectedRankGroup?.Group.Recommendation?.Secondary?.Address);

    [RelayCommand]
    private void CopySecondaryEndpoint()
    {
        var secondary = SelectedRankGroup?.Group.Recommendation?.Secondary;
        if (secondary is null) return;
        CopyValue(secondary.DohUri ?? secondary.DotHost ?? secondary.Address);
    }

    [RelayCommand]
    private void CopyRowIp(DnsCandidateRow? row) => CopyValue(row?.Candidate.Address);

    [RelayCommand]
    private void CopyRowEndpoint(DnsCandidateRow? row) => CopyValue(row?.CopyEndpointValue);

    private void CopyValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var ok = CopyText?.Invoke(value) ?? false;
        ActionFeedbackText = LocalizationService.Current[ok ? "Network.Copied" : "Network.CopyFailed"];
    }

    private void RefreshGroupPresentation()
    {
        var culture = LocalizationService.Current.Culture;
        var loc = LocalizationService.Current;
        if (RecommendationLimitations.Count > 0)
            RecommendationLimitations.Clear();

        if (SelectedRankGroup?.Group is not { } group)
        {
            HasRecommendation = false;
            NoRecommendationText = HasResults ? loc["Network.Dns.Recommend.NoneAvailable"] : string.Empty;
            RecommendedGroupDetails = string.Empty;
            RecommendedPrimaryName = string.Empty;
            RecommendedPrimaryAddress = string.Empty;
            RecommendedPrimaryEndpoint = string.Empty;
            HasPrimaryEndpoint = false;
            RecommendedPrimaryLatency = string.Empty;
            RecommendedPrimaryReliability = string.Empty;
            HasRecommendedSecondary = false;
            RecommendedSecondaryName = string.Empty;
            RecommendedSecondaryAddress = string.Empty;
            RecommendedSecondaryEndpoint = string.Empty;
            HasSecondaryEndpoint = false;
            RecommendationReasonText = string.Empty;
            RecommendationComparisonText = string.Empty;
            RefreshChart();
            return;
        }

        RecommendedGroupDetails = DnsTextFormatter.FormatGroupTitle(group.Protocol, group.Family, group.Filtering, culture);

        if (group.Recommendation is not { } rec)
        {
            HasRecommendation = false;
            NoRecommendationText = loc["Network.Dns.Recommend.NoneAvailable"];
            HasRecommendedSecondary = false;
            HasPrimaryEndpoint = false;
            HasSecondaryEndpoint = false;
            RecommendationReasonText = string.Empty;
            RecommendationComparisonText = string.Empty;
        }
        else
        {
            HasRecommendation = true;
            NoRecommendationText = string.Empty;

            var primaryResult = group.Ordered.FirstOrDefault(r => r.Candidate.Key == rec.Primary.Key);
            RecommendedPrimaryName = rec.Primary.Name;
            RecommendedPrimaryAddress = $"{rec.Primary.Address}:{rec.Primary.Port}";
            RecommendedPrimaryEndpoint = rec.Primary.DohUri ?? rec.Primary.DotHost ?? string.Empty;
            HasPrimaryEndpoint = RecommendedPrimaryEndpoint.Length > 0;
            RecommendedPrimaryLatency = DnsTextFormatter.FormatLatency(primaryResult?.Overall.MedianMs, culture);
            RecommendedPrimaryReliability = DnsTextFormatter.FormatRate(primaryResult?.Overall.SuccessRate, culture);

            if (rec.Secondary is { } sec)
            {
                HasRecommendedSecondary = true;
                RecommendedSecondaryName = sec.Name;
                RecommendedSecondaryAddress = $"{sec.Address}:{sec.Port}";
                RecommendedSecondaryEndpoint = sec.DohUri ?? sec.DotHost ?? string.Empty;
                HasSecondaryEndpoint = RecommendedSecondaryEndpoint.Length > 0;
            }
            else
            {
                HasRecommendedSecondary = false;
                RecommendedSecondaryName = string.Empty;
                RecommendedSecondaryAddress = string.Empty;
                RecommendedSecondaryEndpoint = string.Empty;
                HasSecondaryEndpoint = false;
            }

            RecommendationReasonText = DnsTextFormatter.RecommendationReasonText(rec.ReasonCode, culture);

            if (rec.CurrentComparisons.Count > 0)
            {
                var parts = rec.CurrentComparisons.Select(comp =>
                {
                    var currentLat = DnsTextFormatter.FormatLatency(comp.CurrentMedianMs, culture);
                    var delta = comp.DifferenceMs is { } diff
                        ? (diff > 0
                            ? loc.Format("Network.Dns.Recommend.FasterBy", diff.ToString("0.0", culture))
                            : diff < 0
                                ? loc.Format("Network.Dns.Recommend.SlowerBy", Math.Abs(diff).ToString("0.0", culture))
                                : loc["Network.Dns.Recommend.SameLatency"])
                        : loc["Network.Dns.Unavailable"];
                    var policyNote = comp.PolicyComparable
                        ? loc["Network.Dns.Recommend.PolicyComparable"]
                        : loc["Network.Dns.Recommend.PolicyDifferent"];
                    return $"{comp.Current.Address}: {currentLat} ({delta} · {policyNote})";
                });
                RecommendationComparisonText = string.Join(" | ", parts);
            }
            else
            {
                RecommendationComparisonText = loc["Network.Dns.Limit.NoCurrentBaseline"];
            }

            foreach (var limit in rec.Limitations)
                RecommendationLimitations.Add(DnsTextFormatter.LimitationText(limit, culture));
        }

        RefreshChart();
    }

    private void RefreshChart()
    {
        if (ChartBars.Count > 0)
            ChartBars.Clear();
        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        var category = (DnsChartCategory)Math.Clamp(ChartCategoryIndex, 0, 3);

        ChartCategoryNote = category == DnsChartCategory.UncachedApproximation
            ? loc["Network.Dns.Chart.UncachedNote"]
            : string.Empty;

        if (SelectedRankGroup?.Group is not { } group)
        {
            ChartScaleLabel = string.Empty;
            CurrentBaselineText = string.Empty;
            return;
        }

        double? ReadCategoryMedian(DnsCandidateResult item) => category switch
        {
            DnsChartCategory.Cached => item.ByCategory.TryGetValue(DnsCategory.Cached, out var c) ? c.MedianMs : null,
            DnsChartCategory.UncachedApproximation => item.ByCategory.TryGetValue(DnsCategory.UncachedApproximation, out var u) ? u.MedianMs : null,
            DnsChartCategory.DotCom => item.ByCategory.TryGetValue(DnsCategory.DotCom, out var d) ? d.MedianMs : null,
            _ => item.Overall.MedianMs,
        };

        var topCandidates = group.Ordered.Take(8).ToList();
        var currentComparable = (_currentResult?.Candidates ?? [])
            .Where(c => c.Candidate.Source.HasFlag(DnsCandidateSource.Current) &&
                        c.Candidate.Protocol == group.Protocol &&
                        c.Candidate.Family == group.Family)
            .ToArray();

        // Include current DNS in the same protocol/family as reference if not already in topCandidates
        var displayEntries = new List<DnsCandidateResult>(topCandidates);
        foreach (var curr in currentComparable)
        {
            if (displayEntries.All(x => x.Candidate.Key != curr.Candidate.Key))
                displayEntries.Add(curr);
        }

        var measuredValues = displayEntries
            .Select(ReadCategoryMedian)
            .Where(v => v is { } d && double.IsFinite(d) && d > 0)
            .Select(v => v!.Value)
            .ToArray();
        var maxMs = measuredValues.Length > 0 ? measuredValues.Max() : 0.0;

        var referenceCurrent = currentComparable
            .Select(c => new { Candidate = c, Value = ReadCategoryMedian(c) })
            .Where(x => x.Value is { } d && double.IsFinite(d) && d > 0)
            .OrderBy(x => x.Value!.Value)
            .FirstOrDefault();

        var referenceFraction = referenceCurrent is not null && maxMs > 0
            ? Math.Clamp(referenceCurrent.Value!.Value / maxMs, 0.02, 0.999)
            : 0.0;

        ChartScaleLabel = maxMs > 0
            ? loc.Format("Network.Dns.Chart.ScaleRange", maxMs.ToString("0.0", culture))
            : loc["Network.Dns.Chart.NoDataScale"];

        CurrentBaselineText = referenceCurrent is not null
            ? loc.Format("Network.Dns.Chart.CurrentRef",
                referenceCurrent.Candidate.Candidate.Address,
                DnsTextFormatter.FormatLatency(referenceCurrent.Value, culture),
                DnsTextFormatter.FilteringText(referenceCurrent.Candidate.Candidate.Filtering, culture))
            : loc["Network.Dns.Chart.NoCurrentRef"];

        var primaryKey = group.Recommendation?.Primary.Key;

        foreach (var entry in displayEntries)
        {
            var ms = ReadCategoryMedian(entry);
            var isCurrent = entry.Candidate.Source.HasFlag(DnsCandidateSource.Current);
            var isPrimary = entry.Candidate.Key == primaryKey;
            var fraction = ms is { } val && double.IsFinite(val) && maxMs > 0
                ? Math.Clamp(val / maxMs, 0.02, 1.0)
                : 0.0;

            var badge = isCurrent && isPrimary
                ? $"{loc["Network.Dns.Chart.CurrentBadge"]} · {loc["Network.Dns.Chart.BestBadge"]}"
                : isCurrent
                    ? loc["Network.Dns.Chart.CurrentBadge"]
                    : isPrimary
                        ? loc["Network.Dns.Chart.BestBadge"]
                        : string.Empty;

            var subLabel = $"{entry.Candidate.Address} · {DnsTextFormatter.FilteringText(entry.Candidate.Filtering, culture)}";
            ChartBars.Add(new DnsChartBarItem
            {
                CandidateKey = entry.Candidate.Key,
                Label = entry.Candidate.Name,
                SubLabel = subLabel,
                LatencyMs = ms,
                LatencyText = DnsTextFormatter.FormatLatency(ms, culture),
                Fraction = fraction,
                ReferenceFraction = fraction > 0 ? referenceFraction : 0.0,
                IsCurrent = isCurrent,
                IsRecommended = isPrimary,
                BadgeText = badge,
                TooltipText = $"{entry.Candidate.Name} ({subLabel}): {DnsTextFormatter.FormatLatency(ms, culture)}",
            });
        }
    }

    internal void SortBy(string column)
    {
        if (string.Equals(SortColumn, column, StringComparison.OrdinalIgnoreCase))
            SortAscending = !SortAscending;
        else
        {
            SortColumn = column;
            SortAscending = true;
        }
        ApplyRowView();
    }

    // Live tally of the run: a candidate counts only after it left Pending.
    private void UpdateResponseCounts()
    {
        var measured = _allRows.Where(row => row.State != DnsCandidateState.Pending && row.Result.Overall.Executed > 0).ToArray();
        RespondedCount = measured.Count(row => row.Result.Overall.Successful > 0);
        UnresponsiveCount = measured.Length - RespondedCount;
    }

    internal void ApplyRowView()
    {
        UpdateResponseCounts();
        var group = ShowAllCandidates ? null : SelectedRankGroup?.Group;
        var members = group?.Ordered.Select(item => item.Candidate.Key).ToHashSet(StringComparer.Ordinal);
        var comparable = group is not null && _activePlan is { } plan
            ? DnsRanking.NumberedCandidates(group, plan.SamplesPerCandidate) : [];
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < comparable.Count; i++)
            ranks[comparable[i].Candidate.Key] = i + 1;

        foreach (var row in _allRows)
        {
            int? rank = ranks.TryGetValue(row.Candidate.Key, out var position) ? position : null;
            if (row.Rank != rank)
                row.Update(row.Result, rank);
        }
        IEnumerable<DnsCandidateRow> query = members is null ? _allRows :
            _allRows.Where(row => members.Contains(row.Candidate.Key));
        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            var text = SearchQuery.Trim();
            query = query.Where(row => row.Matches(text));
        }
        if (ProtocolFilterIndex is > 0 and <= 4)
        {
            var protocol = (DnsProtocol)ProtocolFilterOptions[ProtocolFilterIndex].Value;
            query = query.Where(row => row.Protocol == protocol);
        }
        if (FamilyFilterIndex is > 0 and <= 2)
        {
            var family = (AddressFamily)FamilyFilterOptions[FamilyFilterIndex].Value;
            query = query.Where(row => row.Family == family);
        }
        if (StateFilterIndex > 0 && StateFilterIndex < StateFilterOptions.Count)
        {
            var val = StateFilterOptions[StateFilterIndex].Value;
            query = val == 100
                ? query.Where(row => row.IsRanked)
                : query.Where(row => (int)row.State == val);
        }

        var comparer = StringComparer.CurrentCultureIgnoreCase;
        IOrderedEnumerable<DnsCandidateRow> ordered = SortColumn switch
        {
            "Provider" => Order(query, r => r.ProviderText, comparer),
            "Address" => Order(query, r => r.AddressText, comparer),
            "Protocol" => Order(query, r => r.ProtocolFamilyText, comparer),
            "Median" => Order(query, r => r.SortMedian, Comparer<double>.Default),
            "SuccessRate" => SortAscending
                ? query.OrderBy(r => r.SortSuccessRate)
                : query.OrderByDescending(r => r.SortSuccessRate),
            "State" => Order(query, r => (int)r.State, Comparer<int>.Default),
            "P95" => Order(query, r => r.Result.Overall.P95Ms ?? double.MaxValue, Comparer<double>.Default),
            "Jitter" => Order(query, r => r.Result.Overall.JitterMs ?? double.MaxValue, Comparer<double>.Default),
            _ => Order(query, r => r.SortRank, Comparer<int>.Default).ThenBy(r => r.SortMedian),
        };

        // Same rows in the same order: each row notifies its own values, so a reset would only rebuild the table.
        var next = ordered.ToArray();
        if (!next.SequenceEqual(Rows)) Rows.ReplaceAll(next);
    }

    private IOrderedEnumerable<DnsCandidateRow> Order<TKey>(IEnumerable<DnsCandidateRow> source,
        Func<DnsCandidateRow, TKey> selector, IComparer<TKey> comparer) =>
        SortAscending ? source.OrderBy(selector, comparer) : source.OrderByDescending(selector, comparer);

    private string FormatQueriesProgress(int finalized, int planned, int omitted, int interrupted)
    {
        var loc = LocalizationService.Current;
        var baseText = loc.Format("Network.Dns.Progress.QueriesCount", finalized, planned);
        if (omitted > 0 || interrupted > 0)
            return $"{baseText} ({loc.Format("Network.Dns.Progress.SkippedDetail", omitted, interrupted)})";
        return baseText;
    }

    private void UpdateStatusText() =>
        StatusText = LocalizationService.Current[_statusKey];

    private static string QuickScopeText(DnsBenchmarkPlan? plan, string key, IReadOnlyList<DnsCandidateResult>? results = null)
    {
        if (plan is not { Mode: DnsBenchmarkMode.Quick }) return string.Empty;
        var candidates = results is null ? plan.Candidates :
            results.Where(item => item.Overall.Executed > 0).Select(item => item.Candidate);
        var providers = candidates
            .Where(candidate => candidate.Source.HasFlag(DnsCandidateSource.Catalog))
            .Select(candidate => candidate.Provider ?? candidate.Name)
            .Where(provider => !string.IsNullOrWhiteSpace(provider))
            .Select(provider => provider.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(provider => provider, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        return providers.Length == 0
            ? string.Empty
            : LocalizationService.Current.Format(key, string.Join(", ", providers));
    }

    private static string FormatRemaining(TimeSpan remaining) =>
        remaining.TotalHours >= 1
            ? remaining.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : remaining.ToString(@"mm\:ss", CultureInfo.InvariantCulture);

    private void OnLocalizationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (null or "" or nameof(LocalizationService.Culture)))
            return;

        if (_uiDispatcher is not null && !_uiDispatcher.CheckAccess())
        {
            if (!_uiDispatcher.HasShutdownStarted)
                _uiDispatcher.BeginInvoke(() => OnLocalizationChanged(sender, e));
            return;
        }

        Title = LocalizationService.Current["Network.Dns.Title"];
        OnPropertyChanged(nameof(ModeDescriptionText));
        foreach (var adapter in Adapters) adapter.RefreshLocalization();
        foreach (var item in CatalogSelections) item.RefreshLocalization();
        foreach (var option in ProtocolFilterOptions) option.RefreshLocalization();
        foreach (var option in FamilyFilterOptions) option.RefreshLocalization();
        foreach (var option in StateFilterOptions) option.RefreshLocalization();
        foreach (var option in ChartCategories) option.RefreshLocalization();
        foreach (var group in RankGroups) group.RefreshLocalization();
        foreach (var row in _allRows) row.RefreshLocalization();

        UpdateCurrentDnsSummary();
        RebuildPlan();
        UpdateStatusText();
        if (_currentResult is { } current)
        {
            QueriesProgressText = FormatQueriesProgress(
                current.Queries.Finalized, current.Queries.Planned,
                current.Queries.Omitted, current.Queries.Interrupted);
            OperationNoticeText = current.Reason == "NetworkOperationBusy"
                ? LocalizationService.Current["Network.Dns.Error.OperationBusy"]
                : DnsTextFormatter.ResultReasonText(current.Reason, LocalizationService.Current.Culture);
            ResultScopeNoticeText = QuickScopeText(current.Plan, "Network.Dns.Scope.QuickResult", current.Candidates);
            RefreshWindowsRecommendations();
            RefreshRecommendedServers();
        }
        if (!IsRunning && HasRunDetails)
            EtaText = LocalizationService.Current["Network.Dns.Eta.Unavailable"];
        RefreshGroupPresentation();
    }
}
