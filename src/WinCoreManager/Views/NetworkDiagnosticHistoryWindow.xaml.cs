using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Localization;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class NetworkDiagnosticHistoryWindow : Window
{
    private readonly NetworkDiagnosticHistoryStore _store;
    private readonly NetworkDiagnosticViewModel _vm;
    private NetworkDiagnosticSnapshot[] _runs = [];

    public NetworkDiagnosticHistoryWindow(NetworkDiagnosticHistoryStore store, NetworkDiagnosticViewModel vm, Window? owner)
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
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged,
            nameof(LocalizationService.Culture));

    private void OnClosed(object? sender, EventArgs e) =>
        PropertyChangedEventManager.RemoveHandler(LocalizationService.Current, OnLanguageChanged,
            nameof(LocalizationService.Culture));

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => ApplyRuns();

    private NetworkDiagnosticSnapshot[] LoadRuns()
    {
        try
        {
            return _store.Load().ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("network.diagnostics.history.load", ex, "failed to load diagnostic history");
            StatusText.Text = LocalizationService.Current["Network.History.LoadFailed"];
            return [];
        }
    }

    private void ApplyRuns()
    {
        var rows = _runs.Select(run => new NetworkDiagnosticHistoryRow(run)).ToArray();
        HistoryGrid.ItemsSource = rows;
        EmptyText.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateActionButtons();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActionButtons();

    private void UpdateActionButtons()
    {
        if (OpenButton is null) return;
        OpenButton.IsEnabled = HistoryGrid.SelectedItem is NetworkDiagnosticHistoryRow && !_vm.IsRunning;
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (HistoryGrid.SelectedItem is not NetworkDiagnosticHistoryRow row || _vm.IsRunning) return;
        _vm.LoadHistoryRun(row.Snapshot);
        DialogResult = true;
        Close();
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Current;
        if (!LocalizedDialog.Confirm(this, loc["Network.History.ClearConfirmTitle"], loc["Network.History.ClearConfirmMessage"], symbol: "history+remove"))
            return;
        try { _store.Clear(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("network.diagnostics.history.clear", ex, "failed to clear diagnostic history");
            StatusText.Text = loc["Network.History.ClearFailed"];
            return;
        }
        _runs = [];
        ApplyRuns();
        StatusText.Text = loc["Network.History.Cleared"];
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
