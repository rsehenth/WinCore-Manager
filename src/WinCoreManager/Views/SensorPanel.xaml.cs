using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

/// <summary>Identificador do grupo de sensores → ícone do componente.</summary>
public sealed class SensorIconConverter : System.Windows.Data.IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        var id = value as string ?? "";
        var key = id.StartsWith("cpu/", StringComparison.Ordinal) ? "Art.sensor_cpu"
            : id.StartsWith("board/", StringComparison.Ordinal) ? "Art.motherboard_firmware"
            : id == "ram" ? "Art.sensor_memory"
            : id.StartsWith("disk/", StringComparison.Ordinal) ? "Art.storage" : "Art.sensor_gpu";
        return System.Windows.Application.Current?.TryFindResource(key);
    }

    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class SensorPanel : UserControl
{
    public SensorPanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is SensorPanelViewModel { DiskHealthRequested: true } model)
            {
                model.DiskHealthRequested = false;
                ShowDiskHealth();
            }
        };
    }

    private void OnShowDiskHealth(object sender, RoutedEventArgs e) => ShowDiskHealth();

    private async void ShowDiskHealth()
    {
        // Sem os cartões carregados a página ainda é curta demais para rolar até o título da seção.
        if (App.Services?.GetService<DiskHealthViewModel>() is { } disks)
            await disks.LoadAsync(false);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        if (SensorScroll.Content is UIElement content && DiskSection.IsDescendantOf(content))
            SensorScroll.ScrollToVerticalOffset(DiskSection.TranslatePoint(default, content).Y);
        DiskSection.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
}
