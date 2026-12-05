using System.Windows;
using System.Windows.Controls;

namespace WinCoreManager.Views;

public partial class AppHubView : UserControl
{
    private readonly Thickness _pagePadding;

    public static readonly DependencyProperty CardColumnsProperty =
        DependencyProperty.Register(nameof(CardColumns), typeof(int), typeof(AppHubView), new(2));

    public AppHubView()
    {
        InitializeComponent();
        _pagePadding = PageLayout.Margin;
        SizeChanged += (_, e) => Arrange(e.NewSize);
    }

    public int CardColumns { get => (int)GetValue(CardColumnsProperty); set => SetValue(CardColumnsProperty, value); }

    /// <summary>Larguras da área de conteúdo (sem a sidebar): três colunas, duas, ou só os cartões com barra inferior.</summary>
    private void Arrange(Size size)
    {
        var width = size.Width;
        var shortWindow = size.Height < 500;
        PageLayout.Margin = shortWindow ? new Thickness(_pagePadding.Left, 8, _pagePadding.Right, 8) : _pagePadding;
        PageHeading.Margin = new(0, 0, 0, shortWindow ? 4 : 12);
        PageDescription.Visibility = shortWindow ? Visibility.Collapsed : Visibility.Visible;
        SelectionBar.Padding = shortWindow ? new(12, 4, 12, 4) : new(12, 8, 12, 8);
        FilterScroll.HorizontalScrollBarVisibility = shortWindow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;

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
