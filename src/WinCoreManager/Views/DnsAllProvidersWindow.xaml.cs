using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class DnsAllProvidersWindow : Window
{
    private readonly DnsAllProvidersViewModel _vm;

    public DnsAllProvidersWindow(DnsBenchmarkViewModel dns, Window? owner)
    {
        ArgumentNullException.ThrowIfNull(dns);
        Owner = owner;
        InitializeComponent();
        var result = dns.CurrentResult ?? throw new InvalidOperationException("No DNS benchmark results are available.");
        _vm = new DnsAllProvidersViewModel(result, dns.CopyText ?? CopyFallback);
        DataContext = _vm;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));

    private void OnClosed(object? sender, EventArgs e) =>
        PropertyChangedEventManager.RemoveHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => _vm.RefreshLocalization();

    private static bool CopyFallback(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    private void OnProviderSorting(object sender, DataGridSortingEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        _vm.SortBy(e.Column.SortMemberPath);
        e.Handled = true;
        foreach (var column in ProvidersGrid.Columns) column.SortDirection = null;
        e.Column.SortDirection = _vm.SortAscending ? ListSortDirection.Ascending : ListSortDirection.Descending;
    }

    private void OnMeasurementSorting(object sender, DataGridSortingEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        _vm.SortBy(e.Column.SortMemberPath);
        e.Handled = true;
        foreach (var column in MeasurementsGrid.Columns) column.SortDirection = null;
        e.Column.SortDirection = _vm.SortAscending ? ListSortDirection.Ascending : ListSortDirection.Descending;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
