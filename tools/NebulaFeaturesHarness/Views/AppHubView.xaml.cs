using System.Windows;
using System.Windows.Controls;

namespace NebulaFeatures.Views;

public partial class AppHubView : UserControl
{
    public static readonly DependencyProperty CardColumnsProperty =
        DependencyProperty.Register(nameof(CardColumns), typeof(int), typeof(AppHubView), new(2));

    public AppHubView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width);
    }

    public int CardColumns { get => (int)GetValue(CardColumnsProperty); set => SetValue(CardColumnsProperty, value); }

    /// <summary>Larguras da área de conteúdo (sem a sidebar): três colunas, duas, ou só os cartões com barra inferior.</summary>
    private void Arrange(double width)
    {
        var categories = width >= 1040;
        var panel = width >= 800;
        CategoryColumn.Width = new GridLength(categories ? 186 : 0);
        CategoryList.Visibility = categories ? Visibility.Visible : Visibility.Collapsed;
        CategoryCombo.Visibility = categories ? Visibility.Collapsed : Visibility.Visible;
        SelectionColumn.Width = new GridLength(panel ? (width >= 1280 ? 300 : 268) : 0);
        SelectionPanel.Visibility = panel ? Visibility.Visible : Visibility.Collapsed;
        SelectionBar.Visibility = panel ? Visibility.Collapsed : Visibility.Visible;
        var cards = width - 56 - (categories ? 198 : 0) - (panel ? 300 : 0);
        CardColumns = Math.Clamp((int)(cards / 230), 1, 4);
    }
}
