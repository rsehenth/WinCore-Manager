using System.Windows.Controls;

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
    public SensorPanel() => InitializeComponent();
}
