using System.Windows.Controls;

namespace WinCoreManager.Views;

public partial class PrivacyView : UserControl
{
    public PrivacyView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => FitTabs(e.NewSize.Width);
    }

    private bool? _narrow;
    private double _lastNarrowWidth;

    /// <summary>
    /// Long labels do not fit one narrow row and the default TabPanel would reorder rows on selection,
    /// so each label wraps inside its own tab. Only the visible privacy tabs share the width.
    /// </summary>
    private void FitTabs(double width)
    {
        var narrow = width < 800;
        if (_narrow == narrow && (!narrow || Math.Abs(width - _lastNarrowWidth) < 1)) return;
        _narrow = narrow;
        _lastNarrowWidth = width;
        var padding = narrow ? new System.Windows.Thickness(6, 7, 6, 7) : new System.Windows.Thickness(16, 9, 16, 9);
        var tabs = Tabs.Items.OfType<TabItem>().Where(tab => tab.Header is TextBlock && tab.Visibility == System.Windows.Visibility.Visible).ToArray();
        var maxWidth = narrow ? Math.Max(60, (width - 56) / Math.Max(1, tabs.Length) - 18) : double.PositiveInfinity;
        foreach (var tab in tabs)
        {
            tab.Padding = padding;
            ((TextBlock)tab.Header).MaxWidth = maxWidth;
        }
    }
}
