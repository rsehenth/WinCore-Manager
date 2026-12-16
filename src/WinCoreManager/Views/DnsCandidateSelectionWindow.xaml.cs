using System.ComponentModel;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class DnsCandidateSelectionWindow : Window
{
    private readonly DnsBenchmarkViewModel _vm;
    private readonly DependencyPropertyDescriptor? _queryDescriptor;
    private bool _customized;

    public DnsCandidateSelectionWindow(DnsBenchmarkViewModel vm, Window? owner)
    {
        _vm = vm;
        Owner = owner;
        InitializeComponent();

        PopulateFilters();
        CustomItemsList.ItemsSource = _vm.CustomEndpoints;
        _queryDescriptor = DependencyPropertyDescriptor.FromProperty(Components.SearchField.QueryProperty, typeof(Components.SearchField));
        _queryDescriptor?.AddValueChanged(CandidateSearch, OnSearchChanged);
        Loaded += OnLoaded;
        Closed += OnClosed;

        ApplyFilters();
        RefreshPlanPreview();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));

    private void OnClosed(object? sender, EventArgs e)
    {
        PropertyChangedEventManager.RemoveHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
        _queryDescriptor?.RemoveValueChanged(CandidateSearch, OnSearchChanged);
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        PopulateFilters();
        ApplyFilters();
        RefreshPlanPreview();
    }

    private void PopulateFilters()
    {
        var loc = LocalizationService.Current;
        var protoIndex = Math.Max(0, ProtocolFilter.SelectedIndex);
        ProtocolFilter.ItemsSource = new[]
        {
            loc["Network.Dns.Filter.AllProtocols"],
            "UDP", "TCP", "DoH", "DoT",
        };
        ProtocolFilter.SelectedIndex = protoIndex;

        var famIndex = Math.Max(0, FamilyFilter.SelectedIndex);
        FamilyFilter.ItemsSource = new[]
        {
            loc["Network.Dns.Filter.AllFamilies"],
            "IPv4", "IPv6",
        };
        FamilyFilter.SelectedIndex = famIndex;

        var filtIndex = Math.Max(0, FilteringFilter.SelectedIndex);
        FilteringFilter.ItemsSource = new[]
        {
            loc["Network.Dns.Select.AllFiltering"],
            loc["Network.Dns.Filtering.Unfiltered"],
            loc["Network.Dns.Filtering.Security"],
            loc["Network.Dns.Filtering.AdsAndTracking"],
            loc["Network.Dns.Filtering.Family"],
        };
        FilteringFilter.SelectedIndex = filtIndex;

        var customProto = Math.Max(0, CustomProtocolBox.SelectedIndex);
        CustomProtocolBox.ItemsSource = new[] { "UDP", "TCP", "DoH", "DoT" };
        CustomProtocolBox.SelectedIndex = customProto;
    }

    private void OnSearchChanged(object? sender, EventArgs e) => ApplyFilters();

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => ApplyFilters();

    private void OnCandidateCheckChanged(object sender, RoutedEventArgs e)
    {
        _customized = true;
        _vm.ApplyManualSelection(true);
        RefreshPlanPreview();
    }

    private void OnSelectDefaultClick(object sender, RoutedEventArgs e)
    {
        foreach (var item in _vm.CatalogSelections)
            item.IsSelected = item.Profile.AutoSelect;
        _customized = true;
        _vm.ApplyManualSelection(true);
        RefreshPlanPreview();
    }

    private void OnSelectVisibleClick(object sender, RoutedEventArgs e)
    {
        foreach (var item in VisibleItems())
            item.IsSelected = true;
        _customized = true;
        _vm.ApplyManualSelection(true);
        RefreshPlanPreview();
    }

    private void OnClearVisibleClick(object sender, RoutedEventArgs e)
    {
        foreach (var item in VisibleItems())
            item.IsSelected = false;
        _customized = true;
        _vm.ApplyManualSelection(true);
        RefreshPlanPreview();
    }

    private IEnumerable<DnsCatalogCandidateItem> VisibleItems()
    {
        IEnumerable<DnsCatalogCandidateItem> items = _vm.CatalogSelections;
        var query = CandidateSearch.Query;
        if (!string.IsNullOrWhiteSpace(query))
            items = items.Where(item => item.Matches(query));

        items = ProtocolFilter.SelectedIndex switch
        {
            1 => items.Where(i => i.Candidate.Protocol == DnsProtocol.Udp),
            2 => items.Where(i => i.Candidate.Protocol == DnsProtocol.Tcp),
            3 => items.Where(i => i.Candidate.Protocol == DnsProtocol.Doh),
            4 => items.Where(i => i.Candidate.Protocol == DnsProtocol.Dot),
            _ => items,
        };

        items = FamilyFilter.SelectedIndex switch
        {
            1 => items.Where(i => i.Candidate.Family == AddressFamily.InterNetwork),
            2 => items.Where(i => i.Candidate.Family == AddressFamily.InterNetworkV6),
            _ => items,
        };

        items = FilteringFilter.SelectedIndex switch
        {
            1 => items.Where(i => i.Profile.Filtering == DnsFiltering.Unfiltered),
            2 => items.Where(i => i.Profile.Filtering == DnsFiltering.Security),
            3 => items.Where(i => i.Profile.Filtering == DnsFiltering.AdsAndTracking),
            4 => items.Where(i => i.Profile.Filtering == DnsFiltering.Family),
            _ => items,
        };

        return items;
    }

    private void ApplyFilters()
    {
        if (CandidatesGrid is null) return;
        CandidatesGrid.ItemsSource = VisibleItems().ToArray();
    }

    private void OnCustomProtocolChanged(object sender, SelectionChangedEventArgs e)
    {
        var protocol = SelectedCustomProtocol();
        CustomDohPanel.Visibility = protocol == DnsProtocol.Doh ? Visibility.Visible : Visibility.Collapsed;
        CustomDotPanel.Visibility = protocol == DnsProtocol.Dot ? Visibility.Visible : Visibility.Collapsed;
        TlsExplanationText.Visibility = protocol is DnsProtocol.Doh or DnsProtocol.Dot ? Visibility.Visible : Visibility.Collapsed;
    }

    private DnsProtocol SelectedCustomProtocol() => CustomProtocolBox.SelectedIndex switch
    {
        1 => DnsProtocol.Tcp,
        2 => DnsProtocol.Doh,
        3 => DnsProtocol.Dot,
        _ => DnsProtocol.Udp,
    };

    private void OnAddCustomClick(object sender, RoutedEventArgs e)
    {
        CustomErrorText.Visibility = Visibility.Collapsed;
        CustomErrorText.Text = string.Empty;

        int? port = null;
        if (!string.IsNullOrWhiteSpace(CustomPortBox.Text))
        {
            if (!int.TryParse(CustomPortBox.Text.Trim(), out var parsedPort) || parsedPort is < 1 or > 65535)
            {
                CustomErrorText.Text = LocalizationService.Current["Network.Dns.Custom.InvalidPort"];
                CustomErrorText.Visibility = Visibility.Visible;
                return;
            }
            port = parsedPort;
        }

        var result = _vm.TryAddCustomEndpoint(
            CustomNameBox.Text,
            SelectedCustomProtocol(),
            CustomAddressesBox.Text,
            port,
            CustomDohUriBox.Text,
            CustomDotHostBox.Text,
            CustomControlCheck.IsChecked == true);

        if (!result.IsValid)
        {
            var culture = LocalizationService.Current.Culture;
            CustomErrorText.Text = string.Join(" ", result.Issues.Select(i => DnsTextFormatter.PlanIssueText(i, culture)));
            CustomErrorText.Visibility = Visibility.Visible;
            return;
        }

        CustomNameBox.Clear();
        CustomAddressesBox.Clear();
        CustomPortBox.Clear();
        CustomDohUriBox.Clear();
        CustomDotHostBox.Clear();
        CustomControlCheck.IsChecked = false;
        RefreshPlanPreview();
    }

    private void OnRemoveCustomClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DnsCustomSelectionItem item })
        {
            _vm.RemoveCustomEndpoint(item);
            RefreshPlanPreview();
        }
    }

    private void RefreshPlanPreview()
    {
        var loc = LocalizationService.Current;
        CounterText.Text = loc.Format("Network.Dns.Select.CounterFormat", _vm.SelectedCandidatesCount, DnsBenchmarkPlanner.MaxCandidates);
        SummaryText.Text = _vm.PlanSummaryText;
        PlanIssueText.Text = _vm.PlanBannerText;
        PlanIssueText.Foreground = _vm.PlanIsValid
            ? (System.Windows.Media.Brush)FindResource("WarningBrush")
            : (System.Windows.Media.Brush)FindResource("DangerTextBrush");
        PlanIssueText.Visibility = _vm.HasPlanBanner ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_customized)
            _vm.ApplyManualSelection(true);
        DialogResult = true;
        Close();
    }
}
