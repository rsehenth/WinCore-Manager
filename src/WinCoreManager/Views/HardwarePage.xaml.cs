using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

/// <summary>Título (recurso de origem) da seção de inventário → ícone.</summary>
public sealed class HardwareIconConverter : IValueConverter
{
    private static readonly (string Title, string Icon)[] Icons =
    [
        ("Message.OperatingSystem", "Art.system_os"), ("Message.Processor", "Art.processor"),
        ("Message.GraphicsCard", "Art.gpu"), ("Message.MemoryRAM", "Art.memory_ram"), ("Message.Storage", "Art.storage"),
        ("Message.MotherboardAndFirmware", "Art.motherboard_firmware"), ("Hardware.Motherboard", "Art.motherboard_firmware"),
        ("Hardware.Firmware", "Art.motherboard_firmware"), ("Message.Displays", "Art.monitors"),
        ("Message.Network", "Art.network"), ("Message.Audio", "Art.audio"), ("Message.Battery", "Art.battery"),
    ];

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = Icons.FirstOrDefault(item => Equals(value, LocalizationService.Source(item.Title))).Icon ?? "Art.my_computer";
        return Application.Current?.TryFindResource(key);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public partial class HardwarePage : UserControl
{
    public HardwarePage() => InitializeComponent();

    private void OnOpenSensors(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this)?.DataContext is MainViewModel viewModel)
            viewModel.OpenSensors();
    }

    private void OnCopySection(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: HardwareSection section, Parent: StackPanel panel }) return;
        var loc = LocalizationService.Current;
        var lines = new List<string> { section.ToString() };
        if (section.Status is { } status) lines.Add(PresentationText.Translate(status, loc.Culture));
        foreach (var device in section.Devices) AddDevice(device, lines);
        var feedback = panel.Children.OfType<TextBlock>().FirstOrDefault();
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, lines));
            if (feedback is not null) feedback.Text = loc["Hardware.Copied"];
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            if (feedback is not null) feedback.Text = loc["Hardware.CopyFailed"];
        }
    }

    private static void AddDevice(HardwareDevice device, List<string> lines)
    {
        lines.Add(device.LocalizeName ? PresentationText.Translate(device.Name, LocalizationService.Current.Culture) : device.Name);
        lines.AddRange(device.Fields.Select(field => field.ToString()));
        foreach (var child in device.Children ?? []) AddDevice(child, lines);
    }
}
