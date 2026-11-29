using System.Windows.Controls;

namespace WinCoreManager.Views;

public partial class PrivacyView : UserControl
{
    public PrivacyView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => FitTabs(e.NewSize.Width);
    }

    /// <summary>
    /// Cinco rótulos longos não cabem em uma linha estreita, e o TabPanel reordenaria as linhas ao selecionar.
    /// Em vez disso, cada rótulo quebra dentro da própria aba.
    /// </summary>
    private void FitTabs(double width)
    {
        var narrow = width < 800;
        foreach (TabItem tab in Tabs.Items)
        {
            tab.Padding = narrow ? new(6, 7, 6, 7) : new(16, 9, 16, 9);
            ((TextBlock)tab.Header).MaxWidth = narrow ? Math.Max(60, (width - 56) / Tabs.Items.Count - 18) : double.PositiveInfinity;
        }
    }
}
