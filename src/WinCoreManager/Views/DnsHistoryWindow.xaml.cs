using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.Network.Dns;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class DnsHistoryWindow : Window
{
    private readonly DnsBenchmarkHistoryStore _store;
    private readonly DnsBenchmarkViewModel _vm;
    private DnsHistoryRun[] _runs = [];

    public DnsHistoryWindow(DnsBenchmarkHistoryStore store, DnsBenchmarkViewModel vm, Window? owner)
    {
        _store = store;
        _vm = vm;
        Owner = owner;
        InitializeComponent();
        _runs = LoadRuns();
        ApplyRuns();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));

    private void OnClosed(object? sender, EventArgs e) =>
        PropertyChangedEventManager.RemoveHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => ApplyRuns();

    private DnsHistoryRun[] LoadRuns()
    {
        try
        {
            return _store.Load().ToArray();
        }
        catch
        {
            StatusText.Text = LocalizationService.Current["Network.History.LoadFailed"];
            return [];
        }
    }

    private void ApplyRuns()
    {
        var rows = _runs.Select(run => new DnsHistoryRow(run)).ToArray();
        HistoryGrid.ItemsSource = rows;
        EmptyText.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateActionButtons();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActionButtons();

    private void UpdateActionButtons()
    {
        var selected = HistoryGrid.SelectedItems.Cast<DnsHistoryRow>().ToArray();
        OpenButton.IsEnabled = selected.Length == 1 && !_vm.IsRunning;
        CompareButton.IsEnabled = selected.Length == 2 || (selected.Length == 1 && _vm.CurrentResult is not null);
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (HistoryGrid.SelectedItem is not DnsHistoryRow row || _vm.IsRunning) return;
        _vm.LoadHistoryRun(row.Run);
        DialogResult = true;
        Close();
    }

    private void OnCompareClick(object sender, RoutedEventArgs e)
    {
        var selected = HistoryGrid.SelectedItems.Cast<DnsHistoryRow>().ToArray();
        DnsHistoryRun baseline;
        DnsHistoryRun target;
        if (selected.Length == 2)
        {
            var ordered = selected.OrderBy(r => r.Run.At).ToArray();
            baseline = ordered[0].Run;
            target = ordered[1].Run;
        }
        else if (selected.Length == 1 && _vm.CurrentResult is { } current)
        {
            baseline = selected[0].Run;
            target = DnsHistoryRun.FromResult(current, _vm.SelectedAdapter?.Adapter.Name);
        }
        else
        {
            return;
        }

        var loc = LocalizationService.Current;
        var culture = loc.Culture;
        var comparison = DnsBenchmarkHistoryStore.Compare(baseline, target);
        ComparePanel.Visibility = Visibility.Visible;

        if (!comparison.IsComparable)
        {
            CompareNoticeText.Text = loc["Network.Dns.History.NotComparable"];
            CompareGrid.ItemsSource = Array.Empty<CompareRow>();
            CompareGrid.Visibility = Visibility.Collapsed;
            return;
        }

        var notes = new List<string>
        {
            loc.Format("Network.Dns.History.CompareSummary",
                baseline.At.ToLocalTime().ToString("g", culture),
                target.At.ToLocalTime().ToString("g", culture),
                comparison.Deltas.Count),
        };
        if (!comparison.SameMode || !comparison.SameSampleCount)
            notes.Add(loc["Network.Dns.History.CompareDiffMethod"]);
        if (!comparison.SameAdapter)
            notes.Add(loc["Network.Dns.History.CompareDiffAdapter"]);

        CompareNoticeText.Text = string.Join(" ", notes);
        CompareGrid.Visibility = Visibility.Visible;
        CompareGrid.ItemsSource = comparison.Deltas.Select(d => new CompareRow(
            d.Name,
            DnsTextFormatter.ProtocolText(d.Protocol),
            DnsTextFormatter.FamilyText(d.Family, culture),
            d.Address,
            DnsTextFormatter.FormatLatency(d.BaselineMedianMs, culture),
            DnsTextFormatter.FormatLatency(d.CurrentMedianMs, culture),
            (d.MedianDeltaMs >= 0 ? "+" : "") + $"{d.MedianDeltaMs.ToString("0.0", culture)} ms"
        )).ToArray();
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Current;
        if (!LocalizedDialog.Confirm(this, loc["Network.History.ClearConfirmTitle"], loc["Network.History.ClearConfirmMessage"], symbol: "history+remove"))
            return;
        try { _store.Clear(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A locked or read-only file must not reach the fatal dispatcher handler.
            DiagnosticTrace.Operation("network.dns.history.clear", ex, "failed to clear DNS history");
            StatusText.Text = loc["Network.History.ClearFailed"];
            return;
        }
        _runs = [];
        ApplyRuns();
        ComparePanel.Visibility = Visibility.Collapsed;
        StatusText.Text = loc["Network.History.Cleared"];
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private sealed record CompareRow(string Name, string ProtocolText, string FamilyText, string Address,
        string BaselineText, string TargetText, string DeltaText);
}
