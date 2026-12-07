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
    /// Cinco rótulos longos não cabem em uma linha estreita, e o TabPanel reordenaria as linhas ao selecionar.
    /// Em vez disso, cada rótulo quebra dentro da própria aba.
    /// </summary>
    private void FitTabs(double width)
    {
        var narrow = width < 800;
        if (_narrow == narrow && (!narrow || Math.Abs(width - _lastNarrowWidth) < 1)) return;
        _narrow = narrow;
        _lastNarrowWidth = width;
        var padding = narrow ? new System.Windows.Thickness(6, 7, 6, 7) : new System.Windows.Thickness(16, 9, 16, 9);
        var maxWidth = narrow ? Math.Max(60, (width - 56) / Tabs.Items.Count - 18) : double.PositiveInfinity;
        foreach (TabItem tab in Tabs.Items)
        {
            tab.Padding = padding;
            ((TextBlock)tab.Header).MaxWidth = maxWidth;
        }
    }
}
