using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Dns;

namespace WinCoreManager.ViewModels;

public enum DnsChartCategory
{
    Overall,
    Cached,
    UncachedApproximation,
    DotCom,
}

public sealed partial class DnsCandidateRow : ObservableObject
{
    public DnsCandidateRow(DnsCandidateResult result, int? rank = null)
    {
        Result = result;
        Rank = rank;
    }

    public DnsCandidateResult Result { get; private set; }
    public int? Rank { get; private set; }
    public string Key => Result.Candidate.Key;
    public DnsCandidate Candidate => Result.Candidate;
    public DnsProtocol Protocol => Candidate.Protocol;
    public AddressFamily Family => Candidate.Family;
    public DnsFiltering Filtering => Candidate.Filtering;
    public DnsCandidateState State => Result.State;
    public bool IsRanked => Rank.HasValue;

    public string RankText => Rank is { } r ? $"#{r}" : "—";
    public string ProviderText => Candidate.Provider ?? Candidate.Name;
    public string NameText => Candidate.Name;
    public string AddressText => (Protocol, Candidate.Port, Family) switch
    {
        (DnsProtocol.Udp or DnsProtocol.Tcp, 53, _) => Candidate.Address,
        (_, _, AddressFamily.InterNetworkV6) => $"[{Candidate.Address}]:{Candidate.Port}",
        _ => $"{Candidate.Address}:{Candidate.Port}",
    };
    public string EndpointText => Candidate.DohUri ?? Candidate.DotHost ?? "—";
    public bool HasEndpoint => !string.IsNullOrWhiteSpace(Candidate.DohUri) || !string.IsNullOrWhiteSpace(Candidate.DotHost);
    public string CopyEndpointValue => Candidate.DohUri ?? Candidate.DotHost ?? Candidate.Address;

    public string ProtocolText => DnsTextFormatter.ProtocolText(Candidate.Protocol);
    public string FamilyText => DnsTextFormatter.FamilyText(Candidate.Family, LocalizationService.Current.Culture);
    public string ProtocolFamilyText => $"{ProtocolText} · {FamilyText}";
    public string FilteringText => DnsTextFormatter.FilteringText(Candidate.Filtering, LocalizationService.Current.Culture);
    public string SourceText => DnsTextFormatter.SourceText(Candidate.Source, LocalizationService.Current.Culture);
    public string StateText => DnsTextFormatter.CandidateStateText(Result.State, LocalizationService.Current.Culture);

    public string StateTone => Result.State switch
    {
        DnsCandidateState.Measured when Rank == 1 => "Success",
        DnsCandidateState.Measured => "Info",
        DnsCandidateState.FailFast or DnsCandidateState.LocalIpv6Unavailable => "Warning",
        _ => "Neutral",
    };

    public double? MedianValue => Result.Overall.MedianMs;
    public double SortMedian => MedianValue ?? double.MaxValue;
    public double SortSuccessRate => Result.Overall.SuccessRate ?? -1.0;
    public int SortRank => Rank ?? int.MaxValue;

    public string MedianText => DnsTextFormatter.FormatLatency(Result.Overall.MedianMs, LocalizationService.Current.Culture);
    public string SuccessRateText => DnsTextFormatter.FormatRate(Result.Overall.SuccessRate, LocalizationService.Current.Culture);
    public string MinText => DnsTextFormatter.FormatLatency(Result.Overall.MinMs, LocalizationService.Current.Culture);
    public string MaxText => DnsTextFormatter.FormatLatency(Result.Overall.MaxMs, LocalizationService.Current.Culture);
    public string MeanText => DnsTextFormatter.FormatLatency(Result.Overall.MeanMs, LocalizationService.Current.Culture);
    public string P95Text
    {
        get
        {
            var culture = LocalizationService.Current.Culture;
            var value = DnsTextFormatter.FormatLatency(Result.Overall.P95Ms, culture);
            if (Result.Overall.P95Ms.HasValue && Result.Overall.IsTailEstimateLimited)
                return $"{value} *";
            return value;
        }
    }
    public string JitterText => DnsTextFormatter.FormatLatency(Result.Overall.JitterMs, LocalizationService.Current.Culture);
    public string StdDevText => DnsTextFormatter.FormatLatency(Result.Overall.StandardDeviationMs, LocalizationService.Current.Culture);

    public string CachedMedianText => DnsTextFormatter.FormatLatency(
        Result.ByCategory.TryGetValue(DnsCategory.Cached, out var s) ? s.MedianMs : null,
        LocalizationService.Current.Culture);
    public string UncachedMedianText => DnsTextFormatter.FormatLatency(
        Result.ByCategory.TryGetValue(DnsCategory.UncachedApproximation, out var s) ? s.MedianMs : null,
        LocalizationService.Current.Culture);
    public string DotComMedianText => DnsTextFormatter.FormatLatency(
        Result.ByCategory.TryGetValue(DnsCategory.DotCom, out var s) ? s.MedianMs : null,
        LocalizationService.Current.Culture);

    public string SamplesText => $"{Result.Overall.ValidSamples} / {Result.Queries.Planned}";
    public int ValidSamplesCount => Result.Overall.ValidSamples;
    public int TimeoutsCount => Result.Overall.Timeouts;
    public int FailuresCount => Result.Overall.Failures;
    public int SuspectedFilteredCount => Result.Overall.SuspectedFiltered;
    public int OmittedCount => Result.Queries.Omitted;
    public int InterruptedCount => Result.Queries.Interrupted;

    public string DnssecText => DnsTextFormatter.DiagnosisText(Result.Dnssec, LocalizationService.Current.Culture);
    public string NxDomainText => DnsTextFormatter.DiagnosisText(Result.NxDomain, LocalizationService.Current.Culture);
    public string UnexpectedAnswersText => DnsTextFormatter.DiagnosisText(Result.UnexpectedAnswers, LocalizationService.Current.Culture);
    public string ConnectivityText => DnsTextFormatter.DiagnosisText(Result.Connectivity, LocalizationService.Current.Culture);

    public string InitialConnectText => DnsTextFormatter.FormatLatency(Result.Connections.InitialConnectMs, LocalizationService.Current.Culture);
    public string InitialHandshakeText => DnsTextFormatter.FormatLatency(Result.Connections.InitialHandshakeMs, LocalizationService.Current.Culture);
    public int ReconnectsCount => Result.Connections.Reconnects;

    public string TailEstimateNote => Result.Overall.IsTailEstimateLimited && Result.Overall.P95Ms.HasValue
        ? LocalizationService.Current["Network.Dns.Detail.LimitedTail"]
        : string.Empty;

    public string AccessibleName => $"{RankText}, {NameText}, {AddressText}, {ProtocolFamilyText}, {MedianText}, {SuccessRateText}, {StateText}";

    public void Update(DnsCandidateResult result, int? rank = null)
    {
        Result = result;
        Rank = rank;
        RefreshLocalization();
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StateTone));
        OnPropertyChanged(nameof(Rank));
        OnPropertyChanged(nameof(IsRanked));
        OnPropertyChanged(nameof(ValidSamplesCount));
        OnPropertyChanged(nameof(TimeoutsCount));
        OnPropertyChanged(nameof(FailuresCount));
        OnPropertyChanged(nameof(SuspectedFilteredCount));
        OnPropertyChanged(nameof(OmittedCount));
        OnPropertyChanged(nameof(InterruptedCount));
        OnPropertyChanged(nameof(ReconnectsCount));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(RankText));
        OnPropertyChanged(nameof(ProviderText));
        OnPropertyChanged(nameof(NameText));
        OnPropertyChanged(nameof(AddressText));
        OnPropertyChanged(nameof(EndpointText));
        OnPropertyChanged(nameof(ProtocolText));
        OnPropertyChanged(nameof(FamilyText));
        OnPropertyChanged(nameof(ProtocolFamilyText));
        OnPropertyChanged(nameof(FilteringText));
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(MedianText));
        OnPropertyChanged(nameof(SuccessRateText));
        OnPropertyChanged(nameof(MinText));
        OnPropertyChanged(nameof(MaxText));
        OnPropertyChanged(nameof(MeanText));
        OnPropertyChanged(nameof(P95Text));
        OnPropertyChanged(nameof(JitterText));
        OnPropertyChanged(nameof(StdDevText));
        OnPropertyChanged(nameof(CachedMedianText));
        OnPropertyChanged(nameof(UncachedMedianText));
        OnPropertyChanged(nameof(DotComMedianText));
        OnPropertyChanged(nameof(SamplesText));
        OnPropertyChanged(nameof(DnssecText));
        OnPropertyChanged(nameof(NxDomainText));
        OnPropertyChanged(nameof(UnexpectedAnswersText));
        OnPropertyChanged(nameof(ConnectivityText));
        OnPropertyChanged(nameof(InitialConnectText));
        OnPropertyChanged(nameof(InitialHandshakeText));
        OnPropertyChanged(nameof(TailEstimateNote));
        OnPropertyChanged(nameof(AccessibleName));
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var text = query.Trim();
        return ProviderText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            NameText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            AddressText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            EndpointText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            ProtocolText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            FamilyText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            FilteringText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            StateText.Contains(text, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed partial class DnsRankGroupOption : ObservableObject
{
    public DnsRankGroupOption(DnsRankGroup group) => Group = group;

    public DnsRankGroup Group { get; }
    public string Title => DnsTextFormatter.FormatGroupTitle(Group.Protocol, Group.Family, Group.Filtering, LocalizationService.Current.Culture);
    public bool HasRecommendation => Group.Recommendation is not null;

    public void RefreshLocalization() => OnPropertyChanged(nameof(Title));
    public override string ToString() => Title;
}

public sealed class DnsRecommendedServerOption
{
    internal DnsRecommendedServerOption(DnsOfficialPairs.RecommendedPair pair, double slowestMs = 0)
    {
        LatencyFraction = slowestMs > 0 && pair.Preferred.Overall.MedianMs is { } median ? median / slowestMs : 0;
        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        ProviderName = pair.ProfileName;
        PreferredAddress = pair.Preferred.Candidate.Address;
        AlternateAddress = pair.Alternate.Candidate.Address;
        LatencyText = DnsTextFormatter.FormatLatency(pair.Preferred.Overall.MedianMs, culture);
        ReliabilityText = DnsTextFormatter.FormatRate(
            Math.Min(pair.Preferred.Overall.SuccessRate ?? 0, pair.Alternate.Overall.SuccessRate ?? 0), culture);
        FilteringText = DnsTextFormatter.FilteringText(pair.Filtering, culture);
        IsBestInCategory = pair.IsBestInCategory;
        BestBadgeText = IsBestInCategory ? loc["Network.Dns.Recommended.BestInCategory"] : string.Empty;
        PreferredCopyName = loc.Format("Network.Dns.Recommended.CopyPreferredName", PreferredAddress);
        AlternateCopyName = loc.Format("Network.Dns.Recommended.CopyAlternateName", AlternateAddress);
        AccessibleName = $"{ProviderName}, {LatencyText}, {ReliabilityText}, {FilteringText}, " +
            $"{PreferredAddress}, {AlternateAddress}";
    }

    public string ProviderName { get; }
    public string PreferredAddress { get; }
    public string AlternateAddress { get; }
    public string PreferredCopyName { get; }
    public string AlternateCopyName { get; }
    public string LatencyText { get; }
    /// <summary>Median latency relative to the slowest option listed (0..1).</summary>
    public double LatencyFraction { get; }
    public string ReliabilityText { get; }
    public string FilteringText { get; }
    public bool IsBestInCategory { get; }
    public string BestBadgeText { get; }
    public bool HasBestBadge => IsBestInCategory;
    public string BothTestedText => LocalizationService.Current["Network.Dns.Recommended.BothTested"];
    public string AccessibleName { get; }
}

public sealed class DnsChartBarItem
{
    public required string CandidateKey { get; init; }
    public required string Label { get; init; }
    public required string SubLabel { get; init; }
    public double? LatencyMs { get; init; }
    public required string LatencyText { get; init; }
    public double Fraction { get; init; }
    public double ReferenceFraction { get; init; }
    public bool IsCurrent { get; init; }
    public bool IsRecommended { get; init; }
    public string BadgeText { get; init; } = string.Empty;
    public bool HasBadge => BadgeText.Length > 0;
    public string TooltipText { get; init; } = string.Empty;
}

public sealed partial class DnsCatalogCandidateItem : ObservableObject
{
    public DnsCatalogCandidateItem(DnsCatalogProfile profile, DnsCandidate candidate)
    {
        Profile = profile;
        Candidate = candidate;
    }

    public DnsCatalogProfile Profile { get; }
    public DnsCandidate Candidate { get; }

    [ObservableProperty] private bool _isSelected;

    public string Provider => Profile.Provider;
    public string ProfileName => Profile.Name;
    public string Address => Candidate.Address;
    public int Port => Candidate.Port;
    public string EndpointText => Candidate.DohUri ?? Candidate.DotHost ?? "—";
    public string ProtocolText => DnsTextFormatter.ProtocolText(Candidate.Protocol);
    public string FamilyText => DnsTextFormatter.FamilyText(Candidate.Family, LocalizationService.Current.Culture);
    public string FilteringText => DnsTextFormatter.FilteringText(Profile.Filtering, LocalizationService.Current.Culture);
    public bool IsRegionalOptIn => !Profile.AutoSelect || !string.IsNullOrWhiteSpace(Profile.RegionScope);

    public string AvailabilityText => IsRegionalOptIn
        ? LocalizationService.Current.Format("Network.Dns.Select.RegionalNotice", Profile.RegionScope ?? string.Empty)
        : Profile.DeclaredDnssec == true
            ? LocalizationService.Current["Network.Dns.Select.StandardDnssec"]
            : LocalizationService.Current["Network.Dns.Select.Standard"];

    public string TooltipText
    {
        get
        {
            var lines = new List<string>
            {
                $"{Profile.Name} ({ProtocolText} · {FamilyText})",
                $"{LocalizationService.Current["Network.Dns.Column.Address"]}: {Address}:{Port}",
            };
            if (EndpointText != "—")
                lines.Add($"{LocalizationService.Current["Network.Dns.Column.Endpoint"]}: {EndpointText}");
            if (IsRegionalOptIn)
                lines.Add(LocalizationService.Current["Network.Dns.Select.Dns4EuDetails"]);
            lines.Add($"{LocalizationService.Current["Network.Dns.Select.SourceInfo"]}: {Profile.EndpointSource}");
            if (!string.IsNullOrWhiteSpace(Profile.TermsSource))
                lines.Add($"{LocalizationService.Current["Network.Dns.Select.TermsInfo"]}: {Profile.TermsSource}");
            return string.Join(Environment.NewLine, lines);
        }
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(FamilyText));
        OnPropertyChanged(nameof(FilteringText));
        OnPropertyChanged(nameof(AvailabilityText));
        OnPropertyChanged(nameof(TooltipText));
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var text = query.Trim();
        return Provider.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            ProfileName.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            Address.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            EndpointText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            ProtocolText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            FamilyText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            FilteringText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            AvailabilityText.Contains(text, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class DnsCustomSelectionItem
{
    public DnsCustomSelectionItem(string id, DnsEndpointSelection selection, bool isControl)
    {
        Id = id;
        Selection = selection;
        IsControl = isControl;
    }

    public string Id { get; }
    public DnsEndpointSelection Selection { get; }
    public bool IsControl { get; }
    public string Name => Selection.Name;
    public string ProtocolText => DnsTextFormatter.ProtocolText(Selection.Protocol);
    public string AddressesText => string.Join(", ", Selection.Addresses);
    public string EndpointText => Selection.DohUri ?? Selection.DotHost ?? (Selection.Port is { } p ? $":{p}" : "—");
    public string RoleText => IsControl
        ? LocalizationService.Current["Network.Dns.Source.Control"]
        : LocalizationService.Current["Network.Dns.Source.Custom"];
}

public sealed partial class DnsFilterOption : ObservableObject
{
    public DnsFilterOption(int value, string labelKey)
    {
        Value = value;
        LabelKey = labelKey;
    }

    public int Value { get; }
    public string LabelKey { get; }
    public string Label => LocalizationService.Current[LabelKey];
    public void RefreshLocalization() => OnPropertyChanged(nameof(Label));
}

public sealed class DnsHistoryRow
{
    public DnsHistoryRow(DnsHistoryRun run) => Run = run;

    public DnsHistoryRun Run { get; }
    public string DateText => Run.At.ToLocalTime().ToString("g", LocalizationService.Current.Culture);
    public string ModeText => DnsTextFormatter.ModeText(Run.Mode, LocalizationService.Current.Culture);
    public string ProtocolsText => Run.Protocols.Count > 0
        ? string.Join(", ", Run.Protocols.Select(DnsTextFormatter.ProtocolText))
        : "—";
    public string FamiliesText => Run.Families.Count > 0
        ? string.Join(", ", Run.Families.Select(f => DnsTextFormatter.FamilyText(f, LocalizationService.Current.Culture)))
        : "—";
    public string AdapterText => string.IsNullOrWhiteSpace(Run.AdapterName)
        ? LocalizationService.Current["Network.Dns.Unavailable"]
        : Run.AdapterName;
    public string StateText => DnsTextFormatter.BenchmarkStateText(Run.State, LocalizationService.Current.Culture);
    public string CandidatesText => Run.Candidates.Count.ToString(LocalizationService.Current.Culture);
    public string SummaryText
    {
        get
        {
            var top = Run.Ranking.Select(g => g.Recommendation?.Primary).FirstOrDefault(p => p is not null);
            return top is null
                ? LocalizationService.Current["Network.Dns.Recommend.NoneShort"]
                : $"{top.Name} ({top.Address})";
        }
    }
}
