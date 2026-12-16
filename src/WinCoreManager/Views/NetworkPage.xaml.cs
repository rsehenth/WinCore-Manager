using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class NetworkPage : UserControl
{
    public NetworkPage() => InitializeComponent();

    private NetworkScannerViewModel? Scanner => (DataContext as NetworkViewModel)?.Scanner;

    private void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        if (Scanner is not { } scanner) return;
        scanner.PickSavePath = PickSavePath;
        scanner.CopyText = CopyText;
        scanner.Confirm = ConfirmAction;
        scanner.LaunchUri = LaunchUri;
    }

    private void OnPageUnloaded(object sender, RoutedEventArgs e)
    {
        if (Scanner is not { } scanner) return;
        if (scanner.PickSavePath == PickSavePath) scanner.PickSavePath = null;
        if (scanner.CopyText == CopyText) scanner.CopyText = null;
        if (scanner.Confirm == ConfirmAction) scanner.Confirm = null;
        if (scanner.LaunchUri == LaunchUri) scanner.LaunchUri = null;
    }

    private string? PickSavePath(string name, string filter)
    {
        var dialog = new SaveFileDialog
        {
            FileName = name,
            Filter = filter,
            DefaultExt = Path.GetExtension(name),
            AddExtension = true,
            OverwritePrompt = true,
            CheckPathExists = true,
        };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    private static bool CopyText(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    private bool ConfirmAction(string title, string message) =>
        LocalizedDialog.Confirm(Window.GetWindow(this), title, message);

    private static bool LaunchUri(Uri uri)
    {
        if (uri.Scheme is not ("http" or "https")) return false;
        return WindowsExternalNavigation.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    private void OnHistoryClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not NetworkViewModel { Scanner: { } scanner }) return;
        new NetworkHistoryWindow(scanner.HistoryStore, Window.GetWindow(this)).ShowDialog();
    }

    private void OnDeviceSorting(object sender, DataGridSortingEventArgs e)
    {
        if (Scanner is not { } scanner || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        scanner.SortBy(e.Column.SortMemberPath);
        e.Handled = true;
        foreach (var column in DeviceGrid.Columns) column.SortDirection = null;
        e.Column.SortDirection = scanner.SortAscending ? ListSortDirection.Ascending : ListSortDirection.Descending;
    }

    private void OnDeviceContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (DeviceGrid.ContextMenu is not { } menu) return;
        var row = DeviceGrid.SelectedItem as NetworkHostRow;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.IsEnabled = item.Name switch
            {
                "CopyIpMenu" => row is not null,
                "CopyHostnameMenu" => row?.Result.Hostname is { Length: > 0 },
                "CopyMacMenu" => row?.Result.MacAddress is { Length: > 0 },
                "OpenWebMenu" => row?.CanOpenWeb == true,
                _ => item.IsEnabled,
            };
        }
    }

    private void OnCopyIpClick(object sender, RoutedEventArgs e) =>
        Scanner?.CopyIpCommand.Execute(DeviceGrid.SelectedItem as NetworkHostRow);

    private void OnCopyHostnameClick(object sender, RoutedEventArgs e) =>
        Scanner?.CopyHostnameCommand.Execute(DeviceGrid.SelectedItem as NetworkHostRow);

    private void OnCopyMacClick(object sender, RoutedEventArgs e) =>
        Scanner?.CopyMacCommand.Execute(DeviceGrid.SelectedItem as NetworkHostRow);

    private void OnOpenWebClick(object sender, RoutedEventArgs e) =>
        Scanner?.OpenWeb(DeviceGrid.SelectedItem as NetworkHostRow);
}
