using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class WindowsEventList : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(nameof(ItemsSource), typeof(IEnumerable), typeof(WindowsEventList));

    public WindowsEventList() => InitializeComponent();

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>Resumo do Painel: sempre sete dias, independente do filtro da Manutenção.</summary>
    public bool IsSummary { get; set; }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (DataContext is WindowsEventsViewModel model && sender is Button { DataContext: WindowsEventItem item } &&
            Window.GetWindow(this) is { } owner)
            WindowsEventsWindow.Open(owner, model, IsSummary ? 1 : model.PeriodIndex, item.GroupKey);
    }

    // A rolagem interna não pode prender a roda do mouse: no limite, a página volta a rolar.
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (List.Template.FindName("Scroll", List) is not ScrollViewer scroll) return;
        if (e.Delta > 0 ? scroll.VerticalOffset > 0 : scroll.VerticalOffset < scroll.ScrollableHeight) return;
        e.Handled = true;
        RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }
}
