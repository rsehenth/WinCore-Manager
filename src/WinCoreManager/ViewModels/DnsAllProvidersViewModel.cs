using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Dns;

namespace WinCoreManager.ViewModels;

public enum DnsProviderRecommendationState
{
    Recommended,
    NotRecommended,
    NotEvaluated,
}

public sealed class DnsProviderRow
{
    public required string ProviderName { get; init; }
    public required string ProfileName { get; init; }
    public required DnsProtocol Protocol { get; init; }
    public required AddressFamily Family { get; init; }
    public required DnsFiltering Filtering { get; init; }
    public string ProtocolText { get; init; } = string.Empty;
    public string FamilyText { get; init; } = string.Empty;
    public string TypeText => $"{ProtocolText} · {FamilyText}";
    public string FilteringText { get; init; } = string.Empty;
    public string PreferredDisplay { get; init; } = string.Empty;
    public string AlternateDisplay { get; init; } = string.Empty;
    public string? PreferredAddress { get; init; }
    public string? AlternateAddress { get; init; }
    public string PreferredCopyName { get; init; } = string.Empty;
    public string AlternateCopyName { get; init; } = string.Empty;
    public string LatencyText { get; init; } = string.Empty;
    public string ReliabilityText { get; init; } = string.Empty;
    public double? MedianMs { get; init; }
    public double? SuccessRate { get; init; }
    public required DnsProviderRecommendationState RecommendationState { get; init; }
    public required string StatusText { get; init; }
    public required string RecommendationReasonText { get; init; }
    public string AccessibleName =>
        $"{ProviderName}, {ProfileName}, {ProtocolText}, {FamilyText}, {FilteringText}, {PreferredDisplay}, {AlternateDisplay}, {LatencyText}, {ReliabilityText}, {StatusText}";
    public bool HasDistinctProfile => !string.Equals(ProviderName, ProfileName, StringComparison.OrdinalIgnoreCase);
    public bool HasPreferredAddress => !string.IsNullOrWhiteSpace(PreferredAddress);
    public bool HasAlternateAddress => !string.IsNullOrWhiteSpace(AlternateAddress);
    public bool IsRecommended => RecommendationState == DnsProviderRecommendationState.Recommended;
    public double SortLatency => MedianMs ?? double.MaxValue;
    public double SortReliability => SuccessRate ?? -1.0;

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var text = query.Trim();
        return new[] { ProviderName, ProfileName, PreferredAddress, AlternateAddress }
            .Any(value => value?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true);
    }
}

public sealed class DnsEndpointRow
{
    public required string ProviderName { get; init; }
    public required string ProfileName { get; init; }
    public required DnsProtocol Protocol { get; init; }
    public required AddressFamily Family { get; init; }
    public required DnsFiltering Filtering { get; init; }
    public string ProtocolText { get; init; } = string.Empty;
    public string FamilyText { get; init; } = string.Empty;
    public string FilteringText { get; init; } = string.Empty;
    public string AddressText { get; init; } = string.Empty;
    public string EndpointText { get; init; } = string.Empty;
    public string? CopyAddress { get; init; }
    public string CopyAddressName { get; init; } = string.Empty;
    public string LatencyText { get; init; } = string.Empty;
    public string ReliabilityText { get; init; } = string.Empty;
    public string SamplesText { get; init; } = string.Empty;
    public string StateText { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public double? MedianMs { get; init; }
    public double? SuccessRate { get; init; }
    public bool IsRecommended { get; init; }
    public bool IsEncrypted { get; init; }
    public string AccessibleName =>
        $"{ProviderName}, {ProfileName}, {ProtocolText}, {FamilyText}, {AddressText}, {EndpointText}, {LatencyText}, {ReliabilityText}, {StateText}, {StatusText}";
    public bool HasDistinctProfile => !string.Equals(ProviderName, ProfileName, StringComparison.OrdinalIgnoreCase);
    public bool HasCopyAddress => !string.IsNullOrWhiteSpace(CopyAddress);
    public double SortLatency => MedianMs ?? double.MaxValue;
    public double SortReliability => SuccessRate ?? -1.0;
    public int SortState { get; init; }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var text = query.Trim();
        return new[] { ProviderName, ProfileName, AddressText, EndpointText }
            .Any(value => value?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true);
    }
}

public sealed partial class DnsAllProvidersViewModel : ObservableObject
{
    private static readonly IReadOnlyList<DnsFiltering> FilteringFilters =
    [
        DnsFiltering.Unfiltered,
        DnsFiltering.Security,
        DnsFiltering.AdsAndTracking,
        DnsFiltering.Family,
        DnsFiltering.Unknown,
    ];

    private readonly DnsBenchmarkResult _result;
    private readonly Func<string, bool>? _copyText;
    private readonly List<DnsProviderRow> _allProviderRows = [];
    private readonly List<DnsEndpointRow> _allMeasurementRows = [];

    internal DnsAllProvidersViewModel(DnsBenchmarkResult result, Func<string, bool>? copyText = null)
    {
        _result = result ?? throw new ArgumentNullException(nameof(result));
        _copyText = copyText;
        BuildLocalizedRows();
    }

    public ObservableCollection<DnsProviderRow> ProviderRows { get; } = [];
    public ObservableCollection<DnsEndpointRow> MeasurementRows { get; } = [];
    public IReadOnlyList<string> FamilyOptions => BuildFamilyOptions();
    public IReadOnlyList<string> FilteringOptions => BuildFilteringOptions();

    [ObservableProperty] private int _familyFilterIndex;
    [ObservableProperty] private int _filteringFilterIndex;
    [ObservableProperty] private int _recommendationFilterIndex;
    public bool ShowAllEvaluated
    {
        get => RecommendationFilterIndex == 0;
        set { if (value) RecommendationFilterIndex = 0; }
    }
    public bool ShowOnlyRecommended
    {
        get => RecommendationFilterIndex == 1;
        set { if (value) RecommendationFilterIndex = 1; }
    }
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _sortColumn = "Reliability";
    [ObservableProperty] private bool _sortAscending;
    [ObservableProperty] private string _feedbackText = string.Empty;

    public string ProviderCountText => LocalizationService.Current.Format(
        "Network.Dns.AllProviders.Count", ProviderRows.Count, _allProviderRows.Count);
    public string MeasurementCountText => LocalizationService.Current.Format(
        "Network.Dns.AllProviders.Count", MeasurementRows.Count, _allMeasurementRows.Count);
    public bool HasProviderRows => ProviderRows.Count > 0;
    public bool HasMeasurementRows => MeasurementRows.Count > 0;

    partial void OnFamilyFilterIndexChanged(int value) => ApplyFilters();
    partial void OnFilteringFilterIndexChanged(int value) => ApplyFilters();
    partial void OnRecommendationFilterIndexChanged(int value)
    {
        OnPropertyChanged(nameof(ShowAllEvaluated));
        OnPropertyChanged(nameof(ShowOnlyRecommended));
        ApplyFilters();
    }
    partial void OnSearchQueryChanged(string value) => ApplyFilters();

    internal void RefreshLocalization()
    {
        BuildLocalizedRows();
        OnPropertyChanged(nameof(FamilyOptions));
        OnPropertyChanged(nameof(FilteringOptions));
        ApplyFilters();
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
        ApplyFilters();
    }

    [RelayCommand]
    private void CopyAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return;
        var copied = _copyText?.Invoke(address) ?? false;
        FeedbackText = LocalizationService.Current[copied ? "Network.Copied" : "Network.CopyFailed"];
    }

    private void BuildLocalizedRows()
    {
        _allProviderRows.Clear();
        _allMeasurementRows.Clear();
        ProviderRows.Clear();
        MeasurementRows.Clear();

        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        var plannedSamples = _result.Plan.SamplesPerCandidate;
        var recommendedPairs = BuildRecommendedPairMap();
        var recommendedCandidateKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in recommendedPairs.Values)
        {
            recommendedCandidateKeys.Add(pair.Preferred.Candidate.Key);
            recommendedCandidateKeys.Add(pair.Alternate.Candidate.Key);
        }

        var pairedCandidates = new HashSet<string>(StringComparer.Ordinal);
        var pairGroups = new Dictionary<string, PairGroup>(StringComparer.Ordinal);
        foreach (var item in _result.Candidates)
        {
            if (DnsOfficialPairs.Find(item.Candidate) is not { } official) continue;
            var key = PairGroupKey(item.Candidate, official);
            if (!pairGroups.TryGetValue(key, out var group))
            {
                group = new PairGroup(item.Candidate, official);
                pairGroups[key] = group;
            }
            group.Items.Add(item.Candidate.Address == official.Preferred ? (true, item) : (false, item));
            pairedCandidates.Add(item.Candidate.Key);
        }

        foreach (var group in pairGroups.Values
                     .OrderBy(g => ProtocolOrder(g.Protocol)).ThenBy(g => FamilyOrder(g.Family))
                     .ThenBy(g => FilteringOrder(g.Filtering)).ThenBy(g => g.ProfileName, StringComparer.CurrentCultureIgnoreCase))
        {
            _allProviderRows.Add(BuildPairRow(group, plannedSamples, recommendedPairs, loc, culture));
        }

        foreach (var item in _result.Candidates.Where(candidate => !pairedCandidates.Contains(candidate.Candidate.Key)))
        {
            _allProviderRows.Add(BuildIndividualRow(item, plannedSamples, loc, culture));
        }

        foreach (var item in _result.Candidates)
        {
            _allMeasurementRows.Add(BuildMeasurementRow(item, plannedSamples, recommendedCandidateKeys, loc, culture));
        }

        ApplyFilters();
    }

    private DnsProviderRow BuildPairRow(PairGroup group, int plannedSamples,
        IReadOnlyDictionary<string, DnsOfficialPairs.RecommendedPair> recommendedPairs,
        LocalizationService loc, CultureInfo culture)
    {
        var preferred = group.Items.FirstOrDefault(entry => entry.IsPreferred).Result;
        var alternate = group.Items.FirstOrDefault(entry => !entry.IsPreferred).Result;
        var provider = group.Candidate.Provider ?? group.Candidate.Name;
        var profile = group.Candidate.Name;
        var protocolText = DnsTextFormatter.ProtocolText(group.Protocol);
        var familyText = DnsTextFormatter.FamilyText(group.Family, culture);
        var filteringText = DnsTextFormatter.FilteringText(group.Filtering, culture);

        var preferredAddress = preferred?.Candidate.Address;
        var alternateAddress = alternate?.Candidate.Address;
        var preferredDisplay = preferredAddress ?? loc["Network.Dns.AllProviders.NotMeasured"];
        var alternateDisplay = alternateAddress ?? loc["Network.Dns.AllProviders.NotMeasured"];

        var measuredRates = new[] { preferred, alternate }
            .Where(item => item is { Overall.SuccessRate: not null })
            .Select(item => item!.Overall.SuccessRate!.Value)
            .ToArray();
        double? successRate = measuredRates.Length == 0 ? null : measuredRates.Min();
        double? median = preferred is { Overall.Executed: > 0 } ? preferred.Overall.MedianMs : null;

        DnsProviderRecommendationState state;
        string statusText;
        string reasonText;
        var bestInCategory = false;
        if (group.Protocol != DnsProtocol.Udp)
        {
            state = DnsProviderRecommendationState.NotRecommended;
            reasonText = loc["Network.Dns.AllProviders.Reason.ProtocolNotRecommended"];
            statusText = ComposeNotRecommended(loc, reasonText);
        }
        else if (group.Filtering == DnsFiltering.Unknown)
        {
            state = DnsProviderRecommendationState.NotRecommended;
            reasonText = loc["Network.Dns.AllProviders.Reason.UnknownPolicy"];
            statusText = ComposeNotRecommended(loc, reasonText);
        }
        else if (preferred is null)
        {
            state = DnsProviderRecommendationState.NotEvaluated;
            reasonText = loc["Network.Dns.AllProviders.Reason.PreferredNotMeasured"];
            statusText = ComposeNotEvaluated(loc, reasonText);
        }
        else
        {
            var preferredAssessment = DnsCandidateClassification.Assess(preferred, plannedSamples);
            if (!preferredAssessment.IsEligible)
            {
                reasonText = ReasonText(preferredAssessment, loc, culture);
                state = preferredAssessment.IsPending
                    ? DnsProviderRecommendationState.NotEvaluated
                    : DnsProviderRecommendationState.NotRecommended;
                statusText = state == DnsProviderRecommendationState.NotEvaluated
                    ? ComposeNotEvaluated(loc, reasonText)
                    : ComposeNotRecommended(loc, reasonText);
            }
            else if (alternate is null)
            {
                state = DnsProviderRecommendationState.NotRecommended;
                reasonText = loc["Network.Dns.AllProviders.Reason.AlternateNotMeasured"];
                statusText = ComposeNotRecommended(loc, reasonText);
            }
            else
            {
                var alternateAssessment = DnsCandidateClassification.Assess(alternate, plannedSamples);
                if (!alternateAssessment.IsEligible)
                {
                    var alternateReason = ReasonText(alternateAssessment, loc, culture);
                    reasonText = loc.Format("Network.Dns.AllProviders.Reason.AlternateNotEligible", alternateReason);
                    state = alternateAssessment.IsPending
                        ? DnsProviderRecommendationState.NotEvaluated
                        : DnsProviderRecommendationState.NotRecommended;
                    statusText = state == DnsProviderRecommendationState.NotEvaluated
                        ? ComposeNotEvaluated(loc, reasonText)
                        : ComposeNotRecommended(loc, reasonText);
                }
                else if (recommendedPairs.TryGetValue(PairKey(preferred.Candidate, alternate.Candidate), out var pair))
                {
                    state = DnsProviderRecommendationState.Recommended;
                    reasonText = loc["Network.Dns.AllProviders.Reason.Eligible"];
                    bestInCategory = pair.IsBestInCategory;
                    statusText = bestInCategory
                        ? $"{loc["Network.Dns.AllProviders.Recommended"]} · {loc["Network.Dns.Recommended.BestInCategory"]}"
                        : loc["Network.Dns.AllProviders.Recommended"];
                }
                else
                {
                    state = DnsProviderRecommendationState.NotRecommended;
                    reasonText = loc["Network.Dns.AllProviders.Reason.PairNotRecommended"];
                    statusText = ComposeNotRecommended(loc, reasonText);
                }
            }
        }

        return new DnsProviderRow
        {
            ProviderName = provider,
            ProfileName = profile,
            Protocol = group.Protocol,
            Family = group.Family,
            Filtering = group.Filtering,
            ProtocolText = protocolText,
            FamilyText = familyText,
            FilteringText = filteringText,
            PreferredDisplay = preferredDisplay,
            AlternateDisplay = alternateDisplay,
            PreferredAddress = preferredAddress,
            AlternateAddress = alternateAddress,
            PreferredCopyName = preferredAddress is null ? string.Empty : loc.Format("Network.Dns.AllProviders.CopyPreferred", preferredAddress),
            AlternateCopyName = alternateAddress is null ? string.Empty : loc.Format("Network.Dns.AllProviders.CopyAlternate", alternateAddress),
            LatencyText = DnsTextFormatter.FormatLatency(median, culture),
            ReliabilityText = DnsTextFormatter.FormatRate(successRate, culture),
            MedianMs = median,
            SuccessRate = successRate,
            RecommendationState = state,
            StatusText = statusText,
            RecommendationReasonText = reasonText,
        };
    }

    private DnsProviderRow BuildIndividualRow(DnsCandidateResult item, int plannedSamples, LocalizationService loc, CultureInfo culture)
    {
        var candidate = item.Candidate;
        var provider = candidate.Provider ?? candidate.Name;
        var profile = candidate.Name;
        var encrypted = DnsCandidateClassification.IsEncrypted(candidate.Protocol);
        var assessment = DnsCandidateClassification.Assess(item, plannedSamples);
        string preferredDisplay;
        string alternateDisplay;
        string? preferredAddress;
        if (encrypted)
        {
            preferredAddress = null;
            preferredDisplay = candidate.Protocol == DnsProtocol.Doh
                ? loc["Network.Dns.AllProviders.NotApplicableDoh"]
                : loc["Network.Dns.AllProviders.NotApplicableDot"];
            alternateDisplay = loc["Network.Dns.AllProviders.NotApplicable"];
        }
        else
        {
            preferredAddress = candidate.Address;
            preferredDisplay = candidate.Address;
            alternateDisplay = loc["Network.Dns.AllProviders.NotMeasured"];
        }

        DnsProviderRecommendationState state;
        string reasonText;
        if (!assessment.IsEligible)
        {
            reasonText = ReasonText(assessment, loc, culture);
            state = assessment.IsPending
                ? DnsProviderRecommendationState.NotEvaluated
                : DnsProviderRecommendationState.NotRecommended;
        }
        else if (encrypted)
        {
            reasonText = loc["Network.Dns.AllProviders.Reason.EncryptedProtocol"];
            state = DnsProviderRecommendationState.NotRecommended;
        }
        else
        {
            reasonText = loc["Network.Dns.AllProviders.Reason.NoOfficialPair"];
            state = DnsProviderRecommendationState.NotRecommended;
        }

        var statusText = state switch
        {
            DnsProviderRecommendationState.NotEvaluated => ComposeNotEvaluated(loc, reasonText),
            _ => ComposeNotRecommended(loc, reasonText),
        };
        var median = item.Overall.Executed > 0 ? item.Overall.MedianMs : null;
        var successRate = item.Overall.Executed > 0 ? item.Overall.SuccessRate : null;

        return new DnsProviderRow
        {
            ProviderName = provider,
            ProfileName = profile,
            Protocol = candidate.Protocol,
            Family = candidate.Family,
            Filtering = candidate.Filtering,
            ProtocolText = DnsTextFormatter.ProtocolText(candidate.Protocol),
            FamilyText = DnsTextFormatter.FamilyText(candidate.Family, culture),
            FilteringText = DnsTextFormatter.FilteringText(candidate.Filtering, culture),
            PreferredDisplay = preferredDisplay,
            AlternateDisplay = alternateDisplay,
            PreferredAddress = preferredAddress,
            AlternateAddress = null,
            PreferredCopyName = preferredAddress is null ? string.Empty : loc.Format("Network.Dns.AllProviders.CopyPreferred", preferredAddress),
            AlternateCopyName = string.Empty,
            LatencyText = DnsTextFormatter.FormatLatency(median, culture),
            ReliabilityText = DnsTextFormatter.FormatRate(successRate, culture),
            MedianMs = median,
            SuccessRate = successRate,
            RecommendationState = state,
            StatusText = statusText,
            RecommendationReasonText = reasonText,
        };
    }

    private DnsEndpointRow BuildMeasurementRow(DnsCandidateResult item, int plannedSamples,
        IReadOnlySet<string> recommendedCandidateKeys, LocalizationService loc, CultureInfo culture)
    {
        var candidate = item.Candidate;
        var provider = candidate.Provider ?? candidate.Name;
        var profile = candidate.Name;
        var encrypted = DnsCandidateClassification.IsEncrypted(candidate.Protocol);
        var assessment = DnsCandidateClassification.Assess(item, plannedSamples);
        var isRecommended = recommendedCandidateKeys.Contains(candidate.Key);
        string statusText;
        if (!assessment.IsEligible)
            statusText = ReasonText(assessment, loc, culture);
        // A measurement is only technically eligible; recommendations are made per pair in the Providers tab.
        else if (encrypted)
            statusText = $"{loc["Network.Dns.AllProviders.Eligible"]} · {loc["Network.Dns.AllProviders.Reason.EncryptedProtocol"]}";
        else if (isRecommended)
            statusText = loc["Network.Dns.AllProviders.InRecommendedPair"];
        else
            statusText = loc["Network.Dns.AllProviders.Eligible"];

        var copyAddress = candidate.Protocol is DnsProtocol.Udp or DnsProtocol.Tcp ? candidate.Address : null;
        var addressText = (candidate.Protocol, candidate.Port, candidate.Family) switch
        {
            (DnsProtocol.Udp or DnsProtocol.Tcp, 53, _) => candidate.Address,
            (_, _, AddressFamily.InterNetworkV6) => $"[{candidate.Address}]:{candidate.Port}",
            _ => $"{candidate.Address}:{candidate.Port}",
        };
        var endpointText = candidate.DohUri ?? candidate.DotHost ?? "—";
        var median = item.Overall.Executed > 0 ? item.Overall.MedianMs : null;
        var successRate = item.Overall.Executed > 0 ? item.Overall.SuccessRate : null;
        var samplesText = $"{item.Overall.ValidSamples} / {item.Queries.Planned}";
        var stateText = DnsTextFormatter.CandidateStateText(item.State, culture);
        return new DnsEndpointRow
        {
            ProviderName = provider,
            ProfileName = profile,
            Protocol = candidate.Protocol,
            Family = candidate.Family,
            Filtering = candidate.Filtering,
            ProtocolText = DnsTextFormatter.ProtocolText(candidate.Protocol),
            FamilyText = DnsTextFormatter.FamilyText(candidate.Family, culture),
            FilteringText = DnsTextFormatter.FilteringText(candidate.Filtering, culture),
            AddressText = addressText,
            EndpointText = endpointText,
            CopyAddress = copyAddress,
            CopyAddressName = copyAddress is null ? string.Empty : loc.Format("Network.Dns.AllProviders.CopyAddress", copyAddress),
            LatencyText = DnsTextFormatter.FormatLatency(median, culture),
            ReliabilityText = DnsTextFormatter.FormatRate(successRate, culture),
            SamplesText = samplesText,
            StateText = stateText,
            StatusText = statusText,
            MedianMs = median,
            SuccessRate = successRate,
            IsRecommended = isRecommended,
            IsEncrypted = encrypted,
            SortState = (int)item.State,
        };
    }

    private void ApplyFilters()
    {
        var query = SearchQuery;
        var filtering = FilteringFilterIndex is > 0 and <= 5 ? FilteringFilters[FilteringFilterIndex - 1] : (DnsFiltering?)null;
        IEnumerable<DnsProviderRow> providers = _allProviderRows.Where(row =>
            (FamilyFilterIndex switch
            {
                1 => row.Family == AddressFamily.InterNetwork,
                2 => row.Family == AddressFamily.InterNetworkV6,
                _ => true,
            }) &&
            (filtering is null || row.Filtering == filtering) &&
            (RecommendationFilterIndex != 1 || row.IsRecommended) &&
            row.Matches(query));
        IEnumerable<DnsEndpointRow> measurements = _allMeasurementRows.Where(row =>
            (FamilyFilterIndex switch
            {
                1 => row.Family == AddressFamily.InterNetwork,
                2 => row.Family == AddressFamily.InterNetworkV6,
                _ => true,
            }) &&
            (filtering is null || row.Filtering == filtering) &&
            (RecommendationFilterIndex != 1 || row.IsRecommended) &&
            row.Matches(query));

        ProviderRows.Clear();
        foreach (var row in OrderComparable(providers, row => row.ProviderName, row => row.ProfileName,
                     row => row.SortLatency, row => row.SortReliability, row => row.Protocol, row => row.Family, row => row.Filtering))
            ProviderRows.Add(row);
        MeasurementRows.Clear();
        foreach (var row in OrderComparable(measurements, row => row.ProviderName, row => row.ProfileName,
                     row => row.SortLatency, row => row.SortReliability, row => row.Protocol, row => row.Family, row => row.Filtering,
                     row => row.SortState))
            MeasurementRows.Add(row);

        OnPropertyChanged(nameof(ProviderCountText));
        OnPropertyChanged(nameof(MeasurementCountText));
        OnPropertyChanged(nameof(HasProviderRows));
        OnPropertyChanged(nameof(HasMeasurementRows));
    }

    private IEnumerable<T> OrderComparable<T>(IEnumerable<T> source,
        Func<T, string> provider, Func<T, string> profile,
        Func<T, double> latency, Func<T, double> reliability,
        Func<T, DnsProtocol> protocol, Func<T, AddressFamily> family, Func<T, DnsFiltering> filtering,
        Func<T, int>? state = null)
    {
        var comparer = StringComparer.CurrentCultureIgnoreCase;
        foreach (var group in source
                     .GroupBy(row => (Protocol: ProtocolOrder(protocol(row)), Family: FamilyOrder(family(row)), Filtering: FilteringOrder(filtering(row))))
                     .OrderBy(group => group.Key))
        {
            IOrderedEnumerable<T> ordered = SortColumn switch
            {
                "Provider" => Order(group, provider, comparer),
                "Profile" => Order(group, profile, comparer),
                "Median" => Order(group, latency, Comparer<double>.Default),
                "State" when state is not null => Order(group, state, Comparer<int>.Default),
                _ => Order(group, reliability, Comparer<double>.Default),
            };
            ordered = ordered.ThenBy(latency).ThenByDescending(reliability).ThenBy(provider, comparer).ThenBy(profile, comparer);
            foreach (var row in ordered) yield return row;
        }
    }

    private IOrderedEnumerable<T> Order<T, TKey>(IEnumerable<T> source, Func<T, TKey> selector, IComparer<TKey> comparer) =>
        SortAscending
            ? source.OrderBy(selector, comparer)
            : source.OrderByDescending(selector, comparer);

    private Dictionary<string, DnsOfficialPairs.RecommendedPair> BuildRecommendedPairMap()
    {
        var map = new Dictionary<string, DnsOfficialPairs.RecommendedPair>(StringComparer.Ordinal);
        foreach (var family in new[] { AddressFamily.InterNetwork, AddressFamily.InterNetworkV6 })
        foreach (var pair in DnsOfficialPairs.SelectRecommendations(_result, family, int.MaxValue))
            map[PairKey(pair.Preferred.Candidate, pair.Alternate.Candidate)] = pair;
        return map;
    }

    private static string PairKey(DnsCandidate preferred, DnsCandidate alternate) =>
        $"{(int)preferred.Protocol}|{(int)preferred.Family}|{preferred.Provider}|{(int)preferred.Filtering}|{alternate.Provider}|{alternate.Filtering}|{preferred.Address}|{alternate.Address}";

    private static string PairGroupKey(DnsCandidate candidate, (string Preferred, string Alternate) pair) =>
        $"{(int)candidate.Protocol}|{(int)candidate.Family}|{candidate.Provider}|{(int)candidate.Filtering}|{candidate.Name}|{pair.Preferred}|{pair.Alternate}";

    private static string ReasonText(DnsCandidateAssessment assessment, LocalizationService loc, CultureInfo culture)
    {
        var args = DnsCandidateClassification.FormatArguments(assessment, culture);
        return args.Length == 0 ? loc[assessment.DetailKey] : loc.Format(assessment.DetailKey, args);
    }

    private static string ComposeNotRecommended(LocalizationService loc, string reason) =>
        $"{loc["Network.Dns.AllProviders.NotRecommended"]}: {reason}";

    private static string ComposeNotEvaluated(LocalizationService loc, string reason) =>
        $"{loc["Network.Dns.AllProviders.NotEvaluated"]}: {reason}";

    private static int ProtocolOrder(DnsProtocol protocol) => protocol switch
    {
        DnsProtocol.Udp => 0,
        DnsProtocol.Tcp => 1,
        DnsProtocol.Doh => 2,
        _ => 3,
    };

    private static int FamilyOrder(AddressFamily family) => family == AddressFamily.InterNetwork ? 0 : 1;

    private static int FilteringOrder(DnsFiltering filtering) => filtering switch
    {
        DnsFiltering.Unfiltered => 0,
        DnsFiltering.Security => 1,
        DnsFiltering.AdsAndTracking => 2,
        DnsFiltering.Family => 3,
        _ => 4,
    };

    private static IReadOnlyList<string> BuildFamilyOptions()
    {
        var loc = LocalizationService.Current;
        return [loc["Network.Dns.Filter.AllFamilies"], loc["Network.Dns.Family.Ipv4"], loc["Network.Dns.Family.Ipv6"]];
    }

    private static IReadOnlyList<string> BuildFilteringOptions()
    {
        var loc = LocalizationService.Current;
        return
        [
            loc["Network.Dns.Select.AllFiltering"],
            loc["Network.Dns.Filtering.Unfiltered"],
            loc["Network.Dns.Filtering.Security"],
            loc["Network.Dns.Filtering.AdsAndTracking"],
            loc["Network.Dns.Filtering.Family"],
            loc["Network.Dns.Filtering.Unknown"],
        ];
    }

    private sealed class PairGroup
    {
        public PairGroup(DnsCandidate candidate, (string Preferred, string Alternate) official)
        {
            Candidate = candidate;
            Official = official;
        }

        public DnsCandidate Candidate { get; }
        public (string Preferred, string Alternate) Official { get; }
        public List<(bool IsPreferred, DnsCandidateResult Result)> Items { get; } = [];
        public string ProfileName => Candidate.Name;
        public DnsProtocol Protocol => Candidate.Protocol;
        public AddressFamily Family => Candidate.Family;
        public DnsFiltering Filtering => Candidate.Filtering;
    }
}
