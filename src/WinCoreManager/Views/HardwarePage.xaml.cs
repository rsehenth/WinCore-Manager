using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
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

    private void OnClearDriverCategory(object sender, RoutedEventArgs e)
    {
        if (DataContext is HardwareViewModel vm) vm.Drivers.Category = null;
    }

    private void OnDriverDeviceManager(object sender, RoutedEventArgs e)
    {
        if (DataContext is not HardwareViewModel vm) return;
        var result = vm.WindowsTools.Open(WindowsTool.DeviceManager);
        if (!result.Success)
            vm.Drivers.Status = result.Message;
    }

    private void OnDriverWindowsUpdate(object sender, RoutedEventArgs e)
    {
        if (!WindowsExternalNavigation.Start(new ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true }) && DataContext is HardwareViewModel vm)
            vm.Drivers.Status = LocalizationService.Current["DriverInfo.OpenFailed"];
    }

    private void OnCopyDriver(object sender, RoutedEventArgs e)
    {
        if (DataContext is not HardwareViewModel { Drivers.Selected: { } item } vm) return;
        try { Clipboard.SetText(DriverInformationReport.Render([item], false)); vm.Drivers.Status = LocalizationService.Current["Hardware.Copied"]; }
        catch (System.Runtime.InteropServices.ExternalException) { vm.Drivers.Status = LocalizationService.Current["Hardware.CopyFailed"]; }
    }

    private async void OnExportDrivers(object sender, RoutedEventArgs e)
    {
        if (DataContext is not HardwareViewModel vm) return;
        var extension = ReferenceEquals(sender, ExportDriverCsv) ? "csv" : "txt";
        var dialog = new SaveFileDialog { FileName = "WinCoreManager-Drivers." + extension, Filter = extension == "csv" ? "CSV (*.csv)|*.csv" : "Text (*.txt)|*.txt", AddExtension = true, OverwritePrompt = true };
        var overwrite = false;
        dialog.FileOk += (_, _) => overwrite = File.Exists(dialog.FileName);
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var content = DriverInformationReport.Render(vm.Drivers.Devices.Cast<DriverInformationDevice>().ToArray(), extension == "csv");
            await HardwareReport.SaveAsync(new(dialog.FileName, overwrite), content);
            vm.Drivers.Status = LocalizationService.Current["Hardware.ReportSaved"];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        { vm.Drivers.Status = LocalizationService.Current["Hardware.ReportWriteFailed"]; }
    }

    private void OnHeaderSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        var compact = e.NewSize.Width < 680;
        Grid.SetColumnSpan(HardwareHeading, compact ? 2 : 1);
        Grid.SetRow(HardwareActions, compact ? 1 : 0);
        Grid.SetColumn(HardwareActions, compact ? 0 : 1);
        Grid.SetColumnSpan(HardwareActions, compact ? 2 : 1);
        HardwareActions.Margin = compact ? new Thickness(0, 8, 0, 0) : new Thickness(14, 0, 0, 0);
    }

    private async void OnSaveReport(object sender, RoutedEventArgs e)
    {
        if (DataContext is HardwareViewModel vm)
            await vm.ExportAsync(PickReportPath);
    }

    internal static SaveFileDialog CreateReportDialog(string filename, string filter) => new()
    {
        FileName = filename,
        Filter = filter,
        DefaultExt = ".txt",
        AddExtension = true,
        OverwritePrompt = true,
        CheckPathExists = true
    };

    private HardwareReportTarget? PickReportPath(string filename, string filter)
    {
        var dialog = CreateReportDialog(filename, filter);
        var overwrite = false;
        dialog.FileOk += (_, _) => overwrite = File.Exists(dialog.FileName);
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? new(dialog.FileName, overwrite) : null;
    }

    private void OnOpenSensors(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this)?.DataContext is MainViewModel viewModel)
            viewModel.OpenSensors();
    }

    // The page is recreated on every visit, so a hidden full list built up front would slow every open (~110 ms measured).
    private void OnFullListVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && sender is ItemsControl { ItemsSource: null } list)
            list.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(HardwareViewModel.FullListSections)));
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
