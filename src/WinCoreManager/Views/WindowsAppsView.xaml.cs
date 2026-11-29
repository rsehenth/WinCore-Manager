using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using static WinCoreManager.ViewModels.FunctionalPresentation;

namespace WinCoreManager.Views;

public partial class WindowsAppsView : UserControl
{
    private WindowsAppsViewModel? _model;
    private WindowsAppPresentation[] _rows = [];
    private ICollectionView? _view;
    private int _attempted;
    private IReadOnlyList<WindowsAppRow>? _inventory;
    private bool _inventoryAvailable;
    private string? _localError;

    public WindowsAppsView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DependencyPropertyDescriptor.FromProperty(SearchField.QueryProperty, typeof(SearchField))
            .AddValueChanged(Search, (_, _) => ApplyFilter());
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_model is not null || DataContext is not WindowsAppsViewModel model) return;
        _model = model;
        _inventory = null;
        model.PropertyChanged += OnModelChanged;
        model.RefreshCommand.PropertyChanged += OnModelChanged;
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
        Synchronize();
        Search.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        model.RefreshCommand.Execute(null);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_model is not { } model) return;
        model.RefreshCommand.Cancel();
        model.PropertyChanged -= OnModelChanged;
        model.RefreshCommand.PropertyChanged -= OnModelChanged;
        PropertyChangedEventManager.RemoveHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
        _model = null;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e) => Synchronize();

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        foreach (var row in _rows) row.NotifyLanguage();
        Synchronize();
    }

    private bool Busy => _model is { } model && (model.IsRemoving || model.RefreshCommand.IsRunning);
    private bool SelectionAllowed => !Busy && _model is { InventoryAvailable: true, CanRemoveNow: true, ConfirmRemoval: not null };

    private void Synchronize()
    {
        if (_model is not { } model) return;
        if (!ReferenceEquals(_inventory, model.Apps) || _inventoryAvailable != model.InventoryAvailable)
        {
            _inventory = model.Apps;
            _inventoryAvailable = model.InventoryAvailable;
            foreach (var row in _rows) row.PropertyChanged -= OnSelectionChanged;
            var present = model.Apps.Select(row => row.Family).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _rows = model.Apps.Select(row => new WindowsAppPresentation(row,
                OptionalWindowsApps.Catalog.FirstOrDefault(def => def.Family.Equals(row.Family, StringComparison.OrdinalIgnoreCase))))
                .Concat(model.InventoryAvailable ? OptionalWindowsApps.Catalog.Where(def => !present.Contains(def.Family))
                    .Select(def => new WindowsAppPresentation(null, def)) : [])
                .OrderBy(row => row.CategoryIndex).ThenByDescending(row => row.Eligible)
                .ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            foreach (var row in _rows) row.PropertyChanged += OnSelectionChanged;
            _view = CollectionViewSource.GetDefaultView(_rows);
            _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(WindowsAppPresentation.Category)));
            _view.Filter = Match;
            AppList.ItemsSource = _view;
        }

        var result = model.LatestResult;
        var report = model.LastReport;
        Status.Text = _localError is not null ? L(_localError)
            : model.Error is { } error ? L($"Functional.AppxError.{error}")
            : report?.Results.Any(row => row.Outcome == UninstallOutcome.Interrupted) == true && result is not null ? Describe(result)
            : report is not null ? F("Optional.Summary", report.SuccessCount, report.FailureCount, report.CancelledCount, report.NotExecutableCount)
            : result is not null ? Describe(result)
            : model.IsRemoving ? F("Functional.AppxProgress", model.Completed, _attempted)
            : model.RefreshCommand.IsRunning ? L("Optional.Loading")
            : model.RemovalCancelled ? L("Message.Canceled") : "";
        var results = report?.Results;
        Report.Visibility = results is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        Results.ItemsSource = results?.Select(Describe).ToArray();
        Controls.IsEnabled = AppList.IsEnabled = !Busy;
        CloseButton.IsEnabled = HistoryButton.IsEnabled = !model.IsRemoving;
        CancelBatch.Visibility = Progress.Visibility = Busy ? Visibility.Visible : Visibility.Collapsed;
        CancelBatch.IsEnabled = model.IsRemoving ? model.RemoveSelectedCancelCommand.CanExecute(null) : model.RefreshCancelCommand.CanExecute(null);
        Progress.IsIndeterminate = model.Completed == 0 || !model.IsRemoving;
        Progress.Maximum = Math.Max(1, _attempted);
        Progress.Value = model.Completed;
        UpdateSelection();
        Empty.Visibility = model.InventoryAvailable && !Busy && _view?.IsEmpty == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Describe(UninstallExecutionResult row) => string.Join(" · ", new[]
    {
        row.Program.Name, PresentationText.Translate(row.OutcomeLabel, LocalizationService.Current.Culture),
        PresentationText.Translate(row.Message, LocalizationService.Current.Culture),
        row.ExitCode is { } code ? F("Functional.ExitCode", code) : "",
    }.Where(value => value.Length > 0));

    private void OnFilter(object sender, RoutedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        if (_view is null) return;
        _view.Refresh();
        Empty.Visibility = _model?.InventoryAvailable == true && !Busy && _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private bool Match(object item)
    {
        if (item is not WindowsAppPresentation row || Category is null || ShowAbsent is null) return false;
        var search = Search.Query?.Trim() ?? "";
        return (row.Installed || ShowAbsent.IsChecked == true)
            && (Category.SelectedIndex == 0 || Category.SelectedIndex == row.CategoryIndex)
            && (row.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
                row.Family.Contains(search, StringComparison.OrdinalIgnoreCase));
    }

    private void OnSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WindowsAppPresentation.IsSelected)) UpdateSelection();
    }

    private void UpdateSelection()
    {
        var count = _rows.Count(row => row.IsSelected && row.Eligible);
        Remove.IsEnabled = SelectionAllowed && count is > 0 and <= 32;
        Remove.Content = count == 0 ? L("Optional.Remove") : F("Optional.RemoveCount", count);
        Remove.ToolTip = count > 32 ? L("Functional.AppxLimit") : !Busy && !SelectionAllowed ? L("Functional.AppxBlocked") : null;
    }

    private void Select(Func<WindowsAppPresentation, bool>? matches)
    {
        if (Busy) return;
        var candidates = matches is null ? [] : _rows.Where(row => row.Eligible && Match(row) && matches(row)).Take(32).ToHashSet();
        foreach (var row in _rows) row.IsSelected = candidates.Contains(row);
        UpdateSelection();
    }

    private void OnClear(object sender, RoutedEventArgs e) => Select(null);
    private void OnSelectSuggested(object sender, RoutedEventArgs e) => Select(row => row.CanSuggest);
    private void OnSelectEligible(object sender, RoutedEventArgs e) => Select(_ => true);
    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        _localError = null;
        _model?.RefreshCommand.Execute(null);
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (!SelectionAllowed || _model is not { } model) return;
        var selected = _rows.Where(row => row.IsSelected && row.Eligible).Select(row => row.Identity).ToArray();
        if (selected.Length is not (> 0 and <= 32)) return;
        _localError = null;
        _attempted = selected.Length;
        await model.RemoveSelectedCommand.ExecuteAsync(selected);
    }

    private void OnCancelBatch(object sender, RoutedEventArgs e)
    {
        if (_model is not { } model) return;
        if (model.IsRemoving) model.RemoveSelectedCommand.Cancel();
        else model.RefreshCommand.Cancel();
        CancelBatch.IsEnabled = false;
    }

    private void OnStoreLink(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: WindowsAppPresentation row } || row.Definition?.StorePage is not { } page) return;
        _localError = WindowsExternalNavigation.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })
            ? null : "Optional.LinkError";
        Synchronize();
    }

    private void OnHistory(object sender, RoutedEventArgs e)
    {
        var openHistory = _model?.OpenHistory;
        Window.GetWindow(this)?.Close();
        openHistory?.Invoke();
    }
}

internal sealed partial class WindowsAppPresentation(WindowsAppRow? row, OptionalAppDefinition? definition) : ObservableObject
{
    internal OptionalAppDefinition? Definition => definition;
    public bool Installed => row is not null;
    public bool Eligible => row?.CanRemove == true;
    internal bool CanSuggest => Eligible && definition?.CanSuggest == true;
    public int CategoryIndex => row is { IsMain: false } ? 3 : CanSuggest ? 1 : 2;
    public string Name => definition?.DisplayName ?? row!.Name;
    public string Family => row?.Family ?? definition!.Family;
    public string Identity => row?.FullName ?? Family;
    public string? PackageRoot => row?.InstallLocation;
    public string Publisher => row?.Publisher ?? "";
    public string Category => LocalizationService.Source(CategoryIndex switch
    {
        1 => "Optional.Suggested",
        2 => "Functional.AppxOtherApps",
        _ => "Functional.AppxComponents",
    });
    public string Summary => row is not null ? $"{TextOrDash(row.Version)} · {L("Optional.Appx")}" : L("Optional.State.NotInstalled");
    public FeatureStatus Classification => row is { IsMain: false } ? new(L("Functional.AppxComponent"), "Neutral")
        : new(L(definition?.CanSuggest == true ? "Optional.LowImpact" : definition is null
            ? "Functional.AppxApplication" : "Optional.ReviewImpact"), "Info");
    public FeatureStatus Protection => row is null ? new(L("Optional.State.NotInstalled"), "Neutral")
        : new(L(Eligible ? "Optional.State.Available" : "Optional.State.Protected"), Eligible ? "Success" : "Locked");
    public string? ProtectionReason => row?.ProtectionReason is { } reason ? LocalizationService.Source($"Functional.AppxReason.{reason}") : null;
    public string? Impact => definition?.Impact;
    public string Method => Eligible ? L("Optional.AppxMethod") : "";
    public Visibility StoreLinkVisibility => definition?.StorePage is null ? Visibility.Collapsed : Visibility.Visible;
    [ObservableProperty] private bool _isSelected;
    internal void NotifyLanguage() => OnPropertyChanged(string.Empty);
}
