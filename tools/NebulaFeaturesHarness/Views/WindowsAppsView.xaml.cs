using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace NebulaFeatures.Views;

/// <summary>
/// Versão de protótipo do code-behind de OptionalWindowsAppsWindow: filtro e seleção em memória.
/// OnRemove não remove nada; no aplicativo continua o fluxo supervisionado existente.
/// </summary>
public partial class WindowsAppsView : UserControl
{
    private IReadOnlyList<WindowsAppRow> _rows = [];
    private WindowsAppRow[] _visible = [];

    public WindowsAppsView()
    {
        InitializeComponent();
        DependencyPropertyDescriptor.FromProperty(Components.SearchField.QueryProperty, typeof(Components.SearchField))
            .AddValueChanged(Search, (_, _) => ApplyFilter());
    }

    /// <summary>Pedido de confirmação: o harness mostra a UninstallConfirmDialog real.</summary>
    public event Action<IReadOnlyList<WindowsAppRow>>? RemoveRequested;

    public void Load(IReadOnlyList<WindowsAppRow> rows)
    {
        _rows = rows;
        foreach (var row in rows) row.PropertyChanged += (_, _) => UpdateSelection();
        ApplyFilter();
    }

    private void OnFilter(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (Category is null || ShowAbsent is null || Empty is null || Suggested is null) return;
        var search = Search.Query.Trim();
        _visible = _rows.Where(row => row.Installed || ShowAbsent.IsChecked == true)
            .Where(row => Category.SelectedIndex switch { 1 => row.Suggested, 2 => !row.Suggested, _ => true })
            .Where(row => search.Length == 0 || row.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        var suggested = _visible.Where(row => row.Suggested).ToArray();
        var others = _visible.Where(row => !row.Suggested).ToArray();
        Suggested.ItemsSource = suggested;
        Others.ItemsSource = others;
        SuggestedTitle.Visibility = suggested.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        OthersTitle.Visibility = others.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = _visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var count = _rows.Count(row => row.IsSelected && row.Eligible);
        Remove.IsEnabled = count > 0;
        Remove.Content = count == 0 ? Text.Get("Optional.Remove") : Text.Format("Optional.RemoveCount", count);
    }

    private void Select(Func<WindowsAppRow, bool>? matches)
    {
        var visible = matches is null ? null : _visible.ToHashSet();
        foreach (var row in _rows) row.IsSelected = visible is not null && visible.Contains(row) && row.Eligible && matches!(row);
    }

    private void OnClear(object sender, RoutedEventArgs e) => Select(null);
    private void OnSelectSuggested(object sender, RoutedEventArgs e) => Select(row => row.Suggested);
    private void OnSelectEligible(object sender, RoutedEventArgs e) => Select(_ => true);
    private void OnRefresh(object sender, RoutedEventArgs e) => ApplyFilter();
    private void OnRemove(object sender, RoutedEventArgs e) =>
        RemoveRequested?.Invoke(_rows.Where(row => row.IsSelected && row.Eligible).ToArray());
    private void OnCancelBatch(object sender, RoutedEventArgs e) => CancelBatch.IsEnabled = false;
    private void OnStoreLink(object sender, RoutedEventArgs e) => Status.Text = Text.Get("Optional.SampleOnly");
}
