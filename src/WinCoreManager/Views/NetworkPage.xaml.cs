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

    private NetworkViewModel? _network;
    private NetworkScannerViewModel? _scanner;
    private DnsBenchmarkViewModel? _dns;
    private NetworkDiagnosticViewModel? _diagnostics;

    private NetworkViewModel? Network => _network ?? DataContext as NetworkViewModel;
    private NetworkScannerViewModel? Scanner => _scanner ?? Network?.Scanner;
    private DnsBenchmarkViewModel? Dns => _dns ?? Network?.DnsBenchmark;
    private NetworkDiagnosticViewModel? Diagnostics => _diagnostics ?? Network?.Diagnostics;

    private void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not NetworkViewModel network) return;
        if (_network is not null && !ReferenceEquals(_network, network)) Detach();
        _network = network;
        _scanner = network.Scanner;
        _dns = network.DnsBenchmark;
        _diagnostics = network.Diagnostics;

        if (_scanner is { } scanner)
        {
            scanner.PickSavePath = PickSavePath;
            scanner.CopyText = CopyText;
            scanner.Confirm = ConfirmAction;
            scanner.LaunchUri = LaunchUri;
            PropertyChangedEventManager.AddHandler(scanner, OnScannerPropertyChanged, nameof(NetworkScannerViewModel.CheckCommonPorts));
            UpdateScannerColumns(scanner.CheckCommonPorts);
        }
        if (_dns is { } dns)
        {
            dns.PickSavePath = PickSavePath;
            dns.CopyText = CopyText;
            dns.Confirm = ConfirmAction;
            dns.OpenCandidateSelector = OpenCandidateSelector;
            dns.OpenHistory = OpenDnsHistory;
            dns.ShowAllProviders = OpenDnsAllProviders;
            PropertyChangedEventManager.AddHandler(dns, OnDnsPropertyChanged, nameof(DnsBenchmarkViewModel.ShowAdvancedColumns));
            UpdateDnsAdvancedColumns(dns.ShowAdvancedColumns);
        }
        if (_diagnostics is { } diagnostics)
        {
            diagnostics.PickSavePath = PickSavePath;
            diagnostics.CopyText = CopyText;
            diagnostics.Confirm = ConfirmAction;
            diagnostics.LaunchUri = LaunchUri;
            diagnostics.OpenHistory = OpenDiagnosticHistory;
        }
    }

    private void OnPageUnloaded(object sender, RoutedEventArgs e) => Detach();

    private void Detach()
    {
        // Use the references captured on load: WPF replaces DataContext before Unloaded fires.
        if (_scanner is { } scanner)
        {
            if (scanner.PickSavePath == PickSavePath) scanner.PickSavePath = null;
            if (scanner.CopyText == CopyText) scanner.CopyText = null;
            if (scanner.Confirm == ConfirmAction) scanner.Confirm = null;
            if (scanner.LaunchUri == LaunchUri) scanner.LaunchUri = null;
            PropertyChangedEventManager.RemoveHandler(scanner, OnScannerPropertyChanged, nameof(NetworkScannerViewModel.CheckCommonPorts));
        }
        if (_dns is { } dns)
        {
            if (dns.PickSavePath == PickSavePath) dns.PickSavePath = null;
            if (dns.CopyText == CopyText) dns.CopyText = null;
            if (dns.Confirm == ConfirmAction) dns.Confirm = null;
            if (dns.OpenCandidateSelector == OpenCandidateSelector) dns.OpenCandidateSelector = null;
            if (dns.OpenHistory == OpenDnsHistory) dns.OpenHistory = null;
            if (dns.ShowAllProviders == OpenDnsAllProviders) dns.ShowAllProviders = null;
            PropertyChangedEventManager.RemoveHandler(dns, OnDnsPropertyChanged, nameof(DnsBenchmarkViewModel.ShowAdvancedColumns));
        }
        if (_diagnostics is { } diagnostics)
        {
            if (diagnostics.PickSavePath == PickSavePath) diagnostics.PickSavePath = null;
            if (diagnostics.CopyText == CopyText) diagnostics.CopyText = null;
            if (diagnostics.Confirm == ConfirmAction) diagnostics.Confirm = null;
            if (diagnostics.LaunchUri == LaunchUri) diagnostics.LaunchUri = null;
            if (diagnostics.OpenHistory == OpenDiagnosticHistory) diagnostics.OpenHistory = null;
        }
        _network = null;
        _scanner = null;
        _dns = null;
        _diagnostics = null;
    }

    private void OnScannerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Scanner is { } scanner) UpdateScannerColumns(scanner.CheckCommonPorts);
    }

    // Services stay in the row details; the column only appears when ports are checked.
    private void UpdateScannerColumns(bool commonPorts) =>
        ColServices.Visibility = commonPorts ? Visibility.Visible : Visibility.Collapsed;

    // In a narrow window the MAC moves out of the way; it stays in the row details, the menu and the exports.
    private void OnDeviceGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) ColMac.Visibility = e.NewSize.Width >= 960 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnDnsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Dns is { } dns)
            UpdateDnsAdvancedColumns(dns.ShowAdvancedColumns);
    }

    private void UpdateDnsAdvancedColumns(bool show)
    {
        var visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ColFiltering.Visibility = visibility;
        ColP95.Visibility = visibility;
        ColJitter.Visibility = visibility;
        ColDnssec.Visibility = visibility;
        ColNxDomain.Visibility = visibility;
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

    private void OpenCandidateSelector()
    {
        if (Dns is not { } dns) return;
        new DnsCandidateSelectionWindow(dns, Window.GetWindow(this)).ShowDialog();
    }

    private void OpenDnsHistory()
    {
        if (Dns is not { } dns) return;
        new DnsHistoryWindow(dns.HistoryStore, dns, Window.GetWindow(this)).ShowDialog();
    }

    private void OpenDnsAllProviders()
    {
        if (Dns is not { CurrentResult: not null } dns) return;
        new DnsAllProvidersWindow(dns, Window.GetWindow(this)).ShowDialog();
    }

    private void OpenDiagnosticHistory()
    {
        if (Diagnostics is not { } diagnostics) return;
        new NetworkDiagnosticHistoryWindow(diagnostics.HistoryStore, diagnostics, Window.GetWindow(this)).ShowDialog();
    }

    private void OnHistoryClick(object sender, RoutedEventArgs e)
    {
        if (Network is not { } network) return;
        if (network.SelectedTab == 1 && network.DnsBenchmark is { } dns)
            new DnsHistoryWindow(dns.HistoryStore, dns, Window.GetWindow(this)).ShowDialog();
        else if (network.SelectedTab == 2 && network.Diagnostics is { } diagnostics)
            new NetworkDiagnosticHistoryWindow(diagnostics.HistoryStore, diagnostics, Window.GetWindow(this)).ShowDialog();
        else
            new NetworkHistoryWindow(network.Scanner.HistoryStore, Window.GetWindow(this)).ShowDialog();
    }

    // A tabela fica dentro de uma página rolável: no fim do próprio curso, a roda volta para a página.
    private void OnNestedGridWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        var grid = (DataGrid)sender;
        if (FindScrollViewer(grid) is { } inner &&
            (e.Delta > 0 ? inner.VerticalOffset > 0 : inner.VerticalOffset < inner.ScrollableHeight)) return;
        e.Handled = true;
        (System.Windows.Media.VisualTreeHelper.GetParent(grid) as UIElement)?.RaiseEvent(
            new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer || (viewer = FindScrollViewer(child)!) is not null) return viewer;
        }
        return null;
    }

    private void OnDeviceSorting(object sender, DataGridSortingEventArgs e)
    {
        if (Scanner is not { } scanner || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        scanner.SortBy(e.Column.SortMemberPath);
        e.Handled = true;
        foreach (var column in DeviceGrid.Columns) column.SortDirection = null;
        e.Column.SortDirection = scanner.SortAscending ? ListSortDirection.Ascending : ListSortDirection.Descending;
    }

    private void OnDnsSorting(object sender, DataGridSortingEventArgs e)
    {
        if (Dns is not { } dns || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        dns.SortBy(e.Column.SortMemberPath);
        e.Handled = true;
        foreach (var column in DnsResultsGrid.Columns) column.SortDirection = null;
        e.Column.SortDirection = dns.SortAscending ? ListSortDirection.Ascending : ListSortDirection.Descending;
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

    private void OnDnsContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (DnsResultsGrid.ContextMenu is not { } menu) return;
        var row = DnsResultsGrid.SelectedItem as DnsCandidateRow;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.IsEnabled = item.Name switch
            {
                "DnsCopyIpMenu" => row is not null,
                "DnsCopyEndpointMenu" => row?.HasEndpoint == true,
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

    private void OnDnsCopyIpClick(object sender, RoutedEventArgs e) =>
        Dns?.CopyRowIpCommand.Execute(DnsResultsGrid.SelectedItem as DnsCandidateRow);

    private void OnDnsCopyEndpointClick(object sender, RoutedEventArgs e) =>
        Dns?.CopyRowEndpointCommand.Execute(DnsResultsGrid.SelectedItem as DnsCandidateRow);
}
