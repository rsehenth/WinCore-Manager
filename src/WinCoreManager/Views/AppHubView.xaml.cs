using System.Windows;
using System.Windows.Controls;

namespace WinCoreManager.Views;

public partial class AppHubView : UserControl
{
    private readonly Thickness _pagePadding;

    public static readonly DependencyProperty CardColumnsProperty =
        DependencyProperty.Register(nameof(CardColumns), typeof(int), typeof(AppHubView), new(2));

    public static readonly DependencyProperty WideCardsProperty =
        DependencyProperty.Register(nameof(WideCards), typeof(bool), typeof(AppHubView), new(false));

    public AppHubView()
    {
        InitializeComponent();
        _pagePadding = PageLayout.Margin;
        SizeChanged += (_, e) => Arrange(e.NewSize);
    }

    public int CardColumns { get => (int)GetValue(CardColumnsProperty); set => SetValue(CardColumnsProperty, value); }

    /// <summary>Identity, description and state side by side in each catalog card, when there is width for the three.</summary>
    public bool WideCards { get => (bool)GetValue(WideCardsProperty); set => SetValue(WideCardsProperty, value); }

    /// <summary>Larguras da área de conteúdo (sem a sidebar): categorias e catálogo, com a seleção lateral ou inferior.</summary>
    private void Arrange(Size size)
    {
        var width = size.Width;
        var shortWindow = size.Height < 500;
        PageLayout.Margin = shortWindow ? new Thickness(_pagePadding.Left, 8, _pagePadding.Right, 8) : _pagePadding;
        PageHeading.Margin = new(0, 0, 0, shortWindow ? 4 : 12);
        PageDescription.Visibility = shortWindow ? Visibility.Collapsed : Visibility.Visible;
        SelectionBar.Padding = shortWindow ? new(12, 4, 12, 4) : new(12, 8, 12, 8);
        CatalogSearch.Width = width < 800 ? 166 : 240;
        FilterScroll.HorizontalScrollBarVisibility = shortWindow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;

        var categories = width < 800 ? 154 : 186;
        var panel = width >= 1000;
        var selection = panel ? (width >= 1280 ? 300 : 268) : 0;
        CategoryColumn.Width = new GridLength(categories);
        SelectionColumn.Width = new GridLength(selection);
        SelectionPanel.Visibility = panel ? Visibility.Visible : Visibility.Collapsed;
        SelectionBar.Visibility = panel ? Visibility.Collapsed : Visibility.Visible;
        var cards = width - 56 - categories - selection;
        CardColumns = Math.Clamp((int)(cards / 230), 1, 4);
        WideCards = cards >= 1000;
    }
}
