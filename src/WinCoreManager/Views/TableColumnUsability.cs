using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WinCoreManager.Views;

public static class TableColumnUsability
{
    public static readonly DependencyProperty EnableProperty = DependencyProperty.RegisterAttached(
        "Enable", typeof(bool), typeof(TableColumnUsability), new PropertyMetadata(false, OnEnableChanged));

    public static bool GetEnable(DependencyObject element) => (bool)element.GetValue(EnableProperty);

    public static void SetEnable(DependencyObject element, bool value) => element.SetValue(EnableProperty, value);

    private static void OnEnableChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not DataGrid grid) return;
        grid.PreviewMouseLeftButtonDown -= OnPreviewMouseLeftButtonDown;
        if (args.NewValue is not true) return;
        grid.CanUserResizeColumns = true;
        grid.CanUserResizeRows = false;
        grid.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs args)
    {
        if (sender is not DataGrid grid || args.ClickCount != 2 || args.OriginalSource is not DependencyObject source) return;
        var header = FindAncestorOrSelf<DataGridColumnHeader>(source);
        if (header?.Column is not { } column) return;

        var thumb = FindAncestorOrSelf<Thumb>(source);
        DataGridColumn? target;
        if (thumb is not null)
        {
            if (thumb.Name == "PART_LeftHeaderGripper")
                target = PreviousColumn(grid, column);
            else if (thumb.Name == "PART_RightHeaderGripper")
                target = column;
            else
                return;
        }
        else
        {
            var position = args.GetPosition(header);
            var nearLeft = position.X <= 8;
            var nearRight = position.X >= header.ActualWidth - 8;
            if (!nearLeft && !nearRight) return;
            target = nearLeft ? PreviousColumn(grid, column) : column;
        }

        if (target is null || !target.CanUserResize || target.Visibility != Visibility.Visible) return;
        AutoFit(grid, target);
        args.Handled = true;
    }

    private static DataGridColumn? PreviousColumn(DataGrid grid, DataGridColumn column)
    {
        var index = grid.Columns.IndexOf(column);
        for (var current = index - 1; current >= 0; current--)
        {
            if (grid.Columns[current].Visibility == Visibility.Visible) return grid.Columns[current];
        }
        return column;
    }

    internal static void AutoFit(DataGrid grid, DataGridColumn column)
    {
        var previous = column.Width;
        column.Width = DataGridLength.Auto;
        grid.UpdateLayout();
        var measured = column.ActualWidth;
        if (!double.IsFinite(measured) || measured <= 0)
        {
            column.Width = previous;
            return;
        }
        var cap = Math.Max(column.MinWidth, Math.Min(640, grid.ActualWidth > 0 ? grid.ActualWidth : 640));
        column.Width = new DataGridLength(Math.Clamp(measured, column.MinWidth, cap));
    }

    private static T? FindAncestorOrSelf<T>(DependencyObject node) where T : DependencyObject
    {
        for (DependencyObject? current = node; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is T match) return match;
        }
        return null;
    }
}
