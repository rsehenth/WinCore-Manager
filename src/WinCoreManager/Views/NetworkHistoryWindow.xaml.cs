using System.ComponentModel;
using System.IO;
using System.Windows;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Network;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class NetworkHistoryWindow : Window
{
    private readonly NetworkHistoryStore _store;
    private readonly NetworkScanRun[] _runs;

    public NetworkHistoryWindow(NetworkHistoryStore store, Window? owner)
    {
        _store = store;
        _runs = [];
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

    private NetworkScanRun[] LoadRuns()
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
        var rows = _runs.Select(run => new NetworkHistoryRow(run)).ToArray();
        HistoryGrid.ItemsSource = rows;
        EmptyText.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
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
            DiagnosticTrace.Operation("network.history.clear", ex, "failed to clear network history");
            StatusText.Text = loc["Network.History.ClearFailed"];
            return;
        }
        HistoryGrid.ItemsSource = Array.Empty<NetworkHistoryRow>();
        EmptyText.Visibility = Visibility.Visible;
        StatusText.Text = loc["Network.History.Cleared"];
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
