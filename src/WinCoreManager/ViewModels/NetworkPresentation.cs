using System.ComponentModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Scanner;

namespace WinCoreManager.ViewModels;

public enum NetworkFilter
{
    All,
    Detected,
    Inconclusive,
    NoResponse,
    New,
    Relevant,
}

public sealed partial class NetworkAdapterChoice : ObservableObject
{
    public NetworkAdapterChoice(AdapterInfo adapter) => Adapter = adapter;

    public AdapterInfo Adapter { get; }
    public string Name => Adapter.Name;

    public string KindText => LocalizationService.Current[Adapter.KindKey];
    public string StatusText => LocalizationService.Current[Adapter.StatusKey];
    public string Summary
    {
        get
        {
            var address = Adapter.PrimaryIpv4Text ?? Adapter.PrimaryIpv6Text ??
                LocalizationService.Current["Network.Adapter.NoIpAddress"];
            return $"{KindText} · {StatusText} · {address}";
        }
    }

    public string BadgeText
    {
        get
        {
            var tags = new List<string>();
            if (Adapter.IsVpn) tags.Add(LocalizationService.Current["Network.Adapter.VpnBadge"]);
            if (Adapter.IsVirtual) tags.Add(LocalizationService.Current["Network.Adapter.VirtualBadge"]);
            if (!Adapter.IsUp) tags.Add(LocalizationService.Current["Network.Adapter.DisconnectedBadge"]);
            return string.Join(" · ", tags);
        }
    }

    public bool HasBadge => BadgeText.Length > 0;
    public string AccessibleName => $"{Name}, {Summary}";

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(KindText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(HasBadge));
        OnPropertyChanged(nameof(AccessibleName));
    }

    public override string ToString() => Name;
}

public sealed partial class NetworkFilterOption : ObservableObject
{
    public NetworkFilterOption(NetworkFilter filter, string labelKey)
    {
        Filter = filter;
        LabelKey = labelKey;
    }

    public NetworkFilter Filter { get; }
    public string LabelKey { get; }
    public string Label => LocalizationService.Current[LabelKey];

    public void RefreshLocalization() => OnPropertyChanged(nameof(Label));
}

public sealed class NetworkHostRow : ObservableObject
{
    private bool _isNew;
    private bool _isIpChanged;

    public NetworkHostRow(HostResult result) => Result = result;

    public HostResult Result { get; }
    public IPAddress Address => Result.Address;
    public string IpText => Result.AddressText;
    public DiscoveryState State => Result.State;
    public DiscoveryMethod Method => Result.Method;
    public bool IsGateway => Result.IsGateway;
    public bool IsSelf => Result.IsSelf;
    public bool IsNew => _isNew;
    public bool IsIpChanged => _isIpChanged;
    public bool CanOpenWeb => Result.HasWebService && NetworkWebLauncher.TryCreateUri(Result, out _);
    public double LatencyValue => Result.LatencyMs ?? double.MaxValue;

    public string HostnameText => Result.Hostname ?? LocalizationService.Current["Network.Hostname.Unavailable"];
    public string MacText => Result.MacAddress ?? LocalizationService.Current["Network.Mac.Unavailable"];
    public string VendorText => NetworkReportExporter.VendorText(Result, LocalizationService.Current.Culture);
    public string VendorTooltip => Result.IsLocallyAdministered
        ? $"{VendorText} — {LocalizationService.Current["Network.Mac.LocallyAdministeredHint"]}"
        : VendorText;
    public string StateTooltip => $"{StateText} — {EvidenceTooltip}";
    public string LatencyText => Result.LatencyMs is { } latency
        ? $"{latency.ToString("N0", LocalizationService.Current.Culture)} ms"
        : "—";
    public string StateText => NetworkReportExporter.StateText(Result.State, LocalizationService.Current.Culture);
    public string MethodText => NetworkReportExporter.MethodText(Result.Method, LocalizationService.Current.Culture);
    public string EvidenceTooltip => NetworkReportExporter.EvidenceText(Result, LocalizationService.Current.Culture);
    public string ServicesText => NetworkReportExporter.ServicesText(Result.Services, LocalizationService.Current.Culture);
    public string TagsText => NetworkReportExporter.TagsText(Result, _isNew, _isIpChanged, LocalizationService.Current.Culture);
    public string AccessibleName => $"{IpText}, {StateText}, {MethodText}";

    public void ApplyComparison(bool isNew, bool isIpChanged)
    {
        if (_isNew == isNew && _isIpChanged == isIpChanged) return;
        _isNew = isNew;
        _isIpChanged = isIpChanged;
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(IsIpChanged));
        OnPropertyChanged(nameof(TagsText));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(HostnameText));
        OnPropertyChanged(nameof(MacText));
        OnPropertyChanged(nameof(VendorText));
        OnPropertyChanged(nameof(VendorTooltip));
        OnPropertyChanged(nameof(LatencyText));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(StateTooltip));
        OnPropertyChanged(nameof(MethodText));
        OnPropertyChanged(nameof(EvidenceTooltip));
        OnPropertyChanged(nameof(ServicesText));
        OnPropertyChanged(nameof(TagsText));
        OnPropertyChanged(nameof(AccessibleName));
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var text = query.Trim();
        return IpText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            HostnameText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            MacText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            VendorText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            StateText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            MethodText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            ServicesText.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            TagsText.Contains(text, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class NetworkHistoryRow
{
    public NetworkHistoryRow(NetworkScanRun run) => Run = run;

    public NetworkScanRun Run { get; }
    public string DateText => Run.At.ToLocalTime().ToString("g", LocalizationService.Current.Culture);
    public string AdapterText => string.IsNullOrWhiteSpace(Run.AdapterAddress)
        ? Run.AdapterName
        : $"{Run.AdapterName} ({Run.AdapterAddress})";
    public string RangeText => Run.RangeText;
    public string OutcomeText => NetworkReportExporter.OutcomeLabel(Run.Outcome, LocalizationService.Current.Culture);
    public string DetectedText => Run.DetectedCount.ToString(LocalizationService.Current.Culture);
    public string InconclusiveText => Run.InconclusiveCount.ToString(LocalizationService.Current.Culture);
}
