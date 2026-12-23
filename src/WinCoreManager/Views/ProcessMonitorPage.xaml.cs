using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public sealed class ProcessGroupSummary : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [string name, IReadOnlyDictionary<string, string> summaries] ? summaries.GetValueOrDefault(name, "") : "";

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class ProcessMonitorPage : UserControl
{
    private readonly Dictionary<ProcessIdentity, ProcessTreeNode> _nodes = [];
    private readonly ObservableCollection<ProcessTreeNode> _roots = [];
    private ProcessMonitorViewModel? _model;
    private ProcessChartWindow? _chartWindow;
    private bool _settingGroup;

    public ProcessMonitorPage()
    {
        InitializeComponent();
        foreach (var (column, key) in new (DataGridColumn, string)[]
        {
            (NameColumn, "Name"), (ExeColumn, "Executable"), (PidColumn, "Pid"), (CpuColumn, "Cpu"), (RamColumn, "ProcessMemory"),
            (GpuColumn, "Gpu"), (IoColumn, "Io"), (StateColumn, "State"), (ProtectionColumn, "ProtectionLabel")
        }) BindingOperations.SetBinding(column, DataGridColumn.HeaderProperty,
            new Binding("[ProcessMonitor." + key + "]") { Source = LocalizationService.Current });
        Tree.ItemsSource = _roots;
        Table.LoadingRow += (_, e) =>
        {
            if (e.Row.Item is ProcessRow row) _model?.PrioritizeIcon(row);
        };
        HeaderGrid.SizeChanged += (_, _) => ArrangeHeader(remeasure: false);
        StatePill.SizeChanged += (_, _) => ArrangeHeader(remeasure: true);
        MonitorCount.SizeChanged += (_, _) => ArrangeHeader(remeasure: true);
        PauseToggle.SizeChanged += (_, _) => ArrangeHeader(remeasure: true);
        ProcessesGrid.SizeChanged += (_, e) => ArrangeDetails(e.NewSize);
        ActionCard.SizeChanged += (_, _) => ArrangeDetails(ProcessesGrid.RenderSize);
    }

    private bool? _headerBelow;
    private double _titleWidth, _controlsWidth;

    /// <summary>
    /// The title has priority. When the state pill (its text changes with state and language) and the controls do not fit
    /// beside it, they move to a second line instead of overlapping or clipping the title.
    /// </summary>
    private void ArrangeHeader(bool remeasure)
    {
        if (HeaderGrid.ActualWidth <= 0) return;
        if (remeasure || _titleWidth <= 0 || _controlsWidth <= 0)
        {
            var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
            HeaderTitle.Measure(unbounded);
            HeaderControls.Measure(unbounded);
            // Margins are excluded: they differ between the two placements, and a decision that depends on the current placement
            // would flip on every pass and never settle.
            _titleWidth = HeaderTitle.DesiredSize.Width;
            _controlsWidth = HeaderControls.DesiredSize.Width - HeaderControls.Margin.Left - HeaderControls.Margin.Right;
        }
        var below = _titleWidth + _controlsWidth + 36 > HeaderGrid.ActualWidth;
        if (_headerBelow == below) return;
        _headerBelow = below;
        Grid.SetRow(HeaderControls, below ? 1 : 0);
        Grid.SetColumn(HeaderControls, below ? 0 : 1);
        Grid.SetColumnSpan(HeaderControls, below ? 2 : 1);
        HeaderControls.HorizontalAlignment = below ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        HeaderControls.Margin = below ? new(0, 6, 0, 0) : new(12, 0, 0, 0);
    }

    private const double WideDetails = 1100, SidePanel = 380;
    private bool _wide;
    private double _detailsMaxHeight = -1;

    /// <summary>
    /// With room, actions and details sit in a side panel next to the list; otherwise they sit under it. The list keeps its
    /// own row so its virtualization is unaffected, and the action buttons are visible in both arrangements.
    /// </summary>
    private void ArrangeDetails(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        var wide = size.Width >= WideDetails;
        if (wide != _wide || SideColumn.Width.Value != (wide ? SidePanel : 0))
        {
            _wide = wide;
            SideColumn.Width = new(wide ? SidePanel : 0);
            Grid.SetColumn(DetailsHost, wide ? 1 : 0);
            Grid.SetRow(DetailsHost, wide ? 0 : 2);
            Grid.SetRowSpan(DetailsHost, wide ? 3 : 1);
            DetailsHost.Margin = wide ? new(8, 0, 0, 0) : new(0, 4, 0, 0);
            if (wide) DetailsPanel.IsExpanded = true;
        }
        // The table keeps at least ~110 px. Whatever is left (beside the list: the full height) is the details scroller's limit,
        // so expanded details scroll inside the page instead of pushing the list or the actions out of view.
        var used = wide ? ActionCard.ActualHeight + 40 : Toolbar.ActualHeight + ActionCard.ActualHeight + 40 + 110;
        var maxHeight = Math.Clamp(Math.Min(size.Height - used, size.Height * (wide ? 1 : 0.42)), 60, 520);
        if (Math.Abs(maxHeight - _detailsMaxHeight) < 0.5) return;
        _detailsMaxHeight = maxHeight;
        DetailsPanel.Tag = maxHeight;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_model is not null || DataContext is not ProcessMonitorViewModel model) return;
        _model = model;
        model.TopologyChanged += UpdateTree;
        model.PropertyChanged += OnMonitorPropertyChanged;
        LocalizationService.Current.PropertyChanged += LanguageChanged;
        DetailsPanel.IsExpanded = model.DetailsExpanded;
        foreach (var column in Table.Columns)
        {
            column.Visibility = model.HiddenColumns.Contains(Table.Columns.IndexOf(column)) ? Visibility.Collapsed : Visibility.Visible;
            column.SortDirection = null;
            foreach (var sort in model.Rows.SortDescriptions)
                if (sort.PropertyName == column.SortMemberPath) column.SortDirection = sort.Direction;
        }
        UpdateGpuColumn();
        UpdateTree();
        Dispatcher.BeginInvoke(() =>
        {
            if (FindScroll(Table) is { } scroll)
            {
                scroll.ScrollToVerticalOffset(model.ListOffset);
                scroll.ScrollToHorizontalOffset(model.ListHorizontalOffset);
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _chartWindow?.Close();
        if (_model is not { } model) return;
        model.DetailsExpanded = DetailsPanel.IsExpanded;
        if (FindScroll(Table) is { } scroll)
        {
            model.ListOffset = scroll.VerticalOffset;
            model.ListHorizontalOffset = scroll.HorizontalOffset;
        }
        model.TopologyChanged -= UpdateTree;
        model.PropertyChanged -= OnMonitorPropertyChanged;
        LocalizationService.Current.PropertyChanged -= LanguageChanged;
        foreach (var node in _nodes.Values) node.Dispose();
        _nodes.Clear();
        _roots.Clear();
        _model = null;
    }

    private void OpenChartFromCard(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ProcessMetric { HasPercentScale: true } metric }) Open(metric);
    }

    private void OpenChart(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ProcessMetric metric }) Open(metric);
    }

    private void Open(ProcessMetric metric)
    {
        if (_model is not { } monitor || Window.GetWindow(this) is not { } owner) return;
        _chartWindow?.Close();
        var window = new ProcessChartWindow(metric, monitor) { Owner = owner };
        _chartWindow = window;
        window.Closed += (_, _) => { if (ReferenceEquals(_chartWindow, window)) _chartWindow = null; };
        window.Show();
    }

    private void OnMonitorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProcessMonitorViewModel.HasProcessGpu)) UpdateGpuColumn();
    }

    private void UpdateGpuColumn()
    {
        GpuColumn.Visibility = _model is { HasProcessGpu: true } model &&
            !model.HiddenColumns.Contains(Table.Columns.IndexOf(GpuColumn)) ? Visibility.Visible : Visibility.Collapsed;
    }

    private static ScrollViewer? FindScroll(DependencyObject control)
    {
        if (control is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(control); i++)
            if (FindScroll(VisualTreeHelper.GetChild(control, i)) is { } child) return child;
        return null;
    }

    private void LanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LocalizationService.Culture)) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(RefreshLanguage));
            return;
        }

        RefreshLanguage();
    }

    private void RefreshLanguage()
    {
        if (_model is not { } model) return;
        Filters.Items.Refresh();
        Layouts.Items.Refresh();
        model.RefreshLanguage();
        ArrangeHeader(remeasure: true);
    }

    private void UpdateTree()
    {
        if (_model is not { } model) return;
        Table.Visibility = model.Layout == 2 ? Visibility.Collapsed : Visibility.Visible;
        Tree.Visibility = model.Layout == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (model.Layout != 2) return;
        var rows = new Dictionary<int, ProcessRow>();
        foreach (var row in model.CurrentRows) rows.TryAdd(row.Pid, row);
        var visible = new HashSet<ProcessIdentity>();
        foreach (var row in rows.Values.Where(model.Matches))
        {
            var current = row;
            while (visible.Add(current.Sample.Id) && rows.TryGetValue(current.Sample.ParentPid, out var parent) &&
                ProcessHierarchy.IsChild(parent.Sample, current.Sample)) current = parent;
        }
        var parents = new Dictionary<ProcessIdentity, List<ProcessTreeNode>>();
        var roots = new List<ProcessTreeNode>();
        foreach (var row in rows.Values.Where(row => visible.Contains(row.Sample.Id)).OrderBy(row => row.Executable, StringComparer.OrdinalIgnoreCase))
        {
            if (!_nodes.TryGetValue(row.Sample.Id, out var node))
                _nodes[row.Sample.Id] = node = new(row, model.ExpandedNodes);
            if (rows.TryGetValue(row.Sample.ParentPid, out var parent) && ProcessHierarchy.IsChild(parent.Sample, row.Sample))
            {
                if (!parents.TryGetValue(parent.Sample.Id, out var children)) parents.Add(parent.Sample.Id, children = []);
                children.Add(node);
                node.SetRoot(false);
            }
            else
            {
                roots.Add(node);
                node.SetRoot(true);
            }
        }
        foreach (var pair in _nodes)
            Reconcile(pair.Value.Children, parents.GetValueOrDefault(pair.Key) ?? EmptyNodes);
        Reconcile(_roots, roots);
        foreach (var id in _nodes.Keys.Where(id => !visible.Contains(id)).ToArray())
        {
            _nodes[id].Dispose();
            _nodes.Remove(id);
        }
        model.ExpandedNodes.IntersectWith(rows.Values.Select(row => row.Sample.Id));
    }

    private static readonly List<ProcessTreeNode> EmptyNodes = [];

    private static void Reconcile(ObservableCollection<ProcessTreeNode> collection, List<ProcessTreeNode> expected)
    {
        if (collection.Count == 0 && expected.Count == 0) return;
        if (collection.Count == expected.Count)
        {
            var same = true;
            for (var i = 0; i < expected.Count; i++)
                if (!ReferenceEquals(collection[i], expected[i])) { same = false; break; }
            if (same) return;
        }
        var remaining = expected.ToHashSet();
        for (var i = collection.Count - 1; i >= 0; i--)
            if (!remaining.Contains(collection[i])) collection.RemoveAt(i);
        var present = collection.ToHashSet();
        for (var i = 0; i < expected.Count; i++)
            if (present.Add(expected[i])) collection.Insert(Math.Min(i, collection.Count), expected[i]);
    }

    private void GroupLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander { DataContext: CollectionViewGroup { Name: string name } } expander || _model is null) return;
        _settingGroup = true;
        expander.IsExpanded = !_model.CollapsedGroups.Contains(name);
        _settingGroup = false;
    }

    private void GroupChanged(object sender, RoutedEventArgs e)
    {
        if (_settingGroup || sender is not Expander { DataContext: CollectionViewGroup { Name: string name } } expander ||
            !ReferenceEquals(sender, e.Source) || _model is not { } model) return;
        if (expander.IsExpanded) model.CollapsedGroups.Remove(name);
        else if (model.CollapsedGroups.Count < 4096) model.CollapsedGroups.Add(name);
    }

    private void ChooseColumns(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || _model is not { } model) return;
        var menu = new ContextMenu { PlacementTarget = button };
        foreach (var column in Table.Columns)
        {
            if (column == GpuColumn && !model.HasProcessGpu) continue;
            var index = Table.Columns.IndexOf(column);
            var item = new MenuItem { Header = column.Header, IsCheckable = true, IsChecked = column.Visibility == Visibility.Visible,
                IsEnabled = index is not (0 or 2), StaysOpenOnClick = true };
            item.Click += (_, _) =>
            {
                column.Visibility = item.IsChecked ? Visibility.Visible : Visibility.Collapsed;
                if (item.IsChecked) model.HiddenColumns.Remove(index);
                else model.HiddenColumns.Add(index);
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void OpenInsight(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ProcessHighlight { Row: { } row } } || _model is not { } model) return;
        model.Filter = 0;
        model.Search = "";
        model.Layout = 0;
        model.Tab = 1;
        model.Selected = row;
        DetailsPanel.IsExpanded = true;
        Dispatcher.BeginInvoke(() => Table.ScrollIntoView(row), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void SelectNode(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_model is not { } model || e.NewValue is not ProcessTreeNode node) return;
        model.Selected = node.Row;
        DetailsPanel.IsExpanded = true;
    }

    private void OpenDetails(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Table, e.OriginalSource as DependencyObject) is DataGridRow) ShowDetails();
    }

    private void TableKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ShowDetails(); e.Handled = true; }
    }

    private void ShowDetails()
    {
        if (_model?.Selected is not null) DetailsPanel.IsExpanded = true;
    }

    private void Refresh(object sender, RoutedEventArgs e) => _model?.Refresh();
    private void OpenSensors(object sender, RoutedEventArgs e) => _model?.OpenSensors?.Invoke();
    private async void CloseApp(object sender, RoutedEventArgs e) => await RunAction(ProcessAction.Close);
    private async void EndProcess(object sender, RoutedEventArgs e) => await RunAction(ProcessAction.Terminate);
    private async void EndTree(object sender, RoutedEventArgs e) => await RunAction(ProcessAction.Tree);

    private Task RunAction(ProcessAction action) => _model?.ActAsync(action, (key, message) =>
        LocalizedDialog.Confirm(Window.GetWindow(this), LocalizationService.Current[key], message, key, symbol: "app+remove")) ?? Task.CompletedTask;
}

internal sealed partial class ProcessTreeNode : ObservableObject, IDisposable
{
    private readonly HashSet<ProcessIdentity> _expansion;
    private bool _root = true;
    public ProcessRow Row { get; }
    public ObservableCollection<ProcessTreeNode> Children { get; } = [];
    public string Label => $"{Row.DisplayName} · PID {Row.Pid} · CPU {Row.CpuText} · {Row.RamText}";
    public bool HasChildren => Children.Count > 0;
    /// <summary>Real parent/child relationship only: the tree never implies that a logical app group may be ended together.</summary>
    public string Role => LocalizationService.Current[HasChildren && _root ? "ProcessMonitor.Tree.Parent" :
        !_root ? "ProcessMonitor.Tree.Child" : "ProcessMonitor.Tree.Single"] +
        (HasChildren ? " · " + LocalizationService.Current.Format("ProcessMonitor.Tree.Children", Children.Count) : "");
    public string RoleShort => LocalizationService.Current[HasChildren && _root ? "ProcessMonitor.Tree.Parent" :
        !_root ? "ProcessMonitor.Tree.Child" : "ProcessMonitor.Tree.Single"];
    public string RoleTip => Role;
    [ObservableProperty] private bool _expanded;

    internal ProcessTreeNode(ProcessRow row, HashSet<ProcessIdentity> expansion)
    {
        Row = row;
        _expansion = expansion;
        _expanded = expansion.Contains(row.Sample.Id);
        Row.PropertyChanged += RowChanged;
        Children.CollectionChanged += (_, _) => Roles();
    }

    internal void SetRoot(bool root)
    {
        if (_root == root) return;
        _root = root;
        Roles();
    }

    private void Roles()
    {
        OnPropertyChanged(nameof(HasChildren));
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(RoleShort));
        OnPropertyChanged(nameof(RoleTip));
    }

    partial void OnExpandedChanged(bool value)
    {
        if (value) _expansion.Add(Row.Sample.Id);
        else _expansion.Remove(Row.Sample.Id);
    }

    private void RowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProcessRow.CpuText) or nameof(ProcessRow.RamText) or "") OnPropertyChanged(nameof(Label));
    }

    public void Dispose() => Row.PropertyChanged -= RowChanged;
}
