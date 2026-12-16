using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Scanner;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public class NetworkPresentationTests
{
    private static (NetworkViewModel Network, NetworkScannerViewModel Scanner) CreateNetwork()
    {
        var providers = new FakeAdapterProvider { Items = [NetworkTestData.Adapter()] };
        var neighbors = new FakeNeighborProvider();
        var ping = new FakePingProbe
        {
            Handler = (address, _, _) => Task.FromResult(address.ToString() == "192.168.1.1"
                ? new PingProbeResult(true, 4)
                : new PingProbeResult(false, null)),
        };
        var hostnames = new FakeHostnameResolver
        {
            Handler = (address, _) => Task.FromResult<string?>(address.ToString() == "192.168.1.1" ? "gateway.local" : null),
        };
        var discovery = NetworkTestData.Discovery(neighbors, ping, hostnames: hostnames);
        var scanner = new NetworkScannerViewModel(new NetworkAdapterCatalogService(providers), discovery, neighbors,
            new NetworkOperationGate(), NetworkTestData.Store());
        scanner.RangeText = "192.168.1.1";
        return (new NetworkViewModel(scanner), scanner);
    }

    [Fact]
    public Task Network_page_renders_in_all_themes_and_languages_with_accessible_controls_and_no_binding_errors() => WpfTestThread.Run(async () =>
    {
        var loc = LocalizationService.Current;
        var previousLanguage = loc.CultureName;
        var (network, scanner) = CreateNetwork();
        await scanner.StartScanCommand.ExecuteAsync(null);
        var errors = new List<string>();
        var listener = new BindingErrorListener(errors);
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        var page = new NetworkPage { DataContext = network };
        var window = new Window
        {
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Width = 1024, Height = 720,
            Content = page,
        };
        try
        {
            window.Show();
            window.UpdateLayout();

            var selector = Assert.IsType<ComboBox>(page.FindName("AdapterSelector"));
            var range = Assert.IsType<TextBox>(page.FindName("RangeBox"));
            var grid = Assert.IsType<DataGrid>(page.FindName("DeviceGrid"));
            var progress = Assert.IsType<ProgressBar>(page.FindName("ScanProgressBar"));
            var filter = Assert.IsType<ComboBox>(page.FindName("NetworkFilter"));
            var start = Assert.IsType<Button>(page.FindName("StartScanButton"));
            Assert.Equal(loc["Network.Accessibility.Adapters"], AutomationProperties.GetName(selector));
            Assert.Equal(loc["Network.Accessibility.Range"], AutomationProperties.GetName(range));
            Assert.Equal(loc["Network.Accessibility.Devices"], AutomationProperties.GetName(grid));
            Assert.Equal(loc["Network.Accessibility.Progress"], AutomationProperties.GetName(progress));
            Assert.Equal(loc["Network.Accessibility.Filters"], AutomationProperties.GetName(filter));
            Assert.Equal(loc["Network.Action.Start"], start.Content);
            var search = Assert.IsType<SearchField>(page.FindName("NetworkSearch"));
            Assert.Equal(loc["Network.Search.Placeholder"], search.Placeholder);
            Assert.Single(grid.Items);
            Assert.False(scanner.ShowEta);

            foreach (var language in new[] { LocalizationService.Portuguese, LocalizationService.English, LocalizationService.Spanish })
            {
                loc.Apply(language);
                foreach (var (theme, highContrast) in new[] { (AppTheme.Light, false), (AppTheme.Dark, false), (AppTheme.Light, true) })
                {
                    ThemeResources.Install(Application.Current.Resources, theme, highContrast: highContrast);
                    window.UpdateLayout();
                    Assert.Contains(loc["Network.Title"], Descendants<TextBlock>(page).Select(block => block.Text));
                    Assert.Contains(loc["Network.Action.Start"], Descendants<Button>(page).Select(button => button.Content?.ToString()));
                    Assert.Contains(scanner.Rows[0].StateText, Descendants<TextBlock>(page).Select(block => block.Text));
                    Assert.NotEmpty(Descendants<TextBlock>(page));
                }
            }

            Assert.DoesNotContain(errors, error => error.Contains("BindingExpression path error", StringComparison.Ordinal));
        }
        finally
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Off;
            window.Close();
            loc.Apply(previousLanguage);
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
    });

    [Fact]
    public Task History_window_lists_runs_and_refreshes_on_language_change() => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        var previous = loc.CultureName;
        var store = NetworkTestData.Store();
        store.Save(new NetworkScanRun
        {
            At = DateTimeOffset.Now,
            AdapterId = "eth",
            AdapterName = "Ethernet",
            AdapterAddress = "192.168.1.10",
            RangeText = "192.168.1.1-192.168.1.4",
            Outcome = ScanOutcome.Completed,
            TotalEvaluated = 4,
            DetectedCount = 2,
            InconclusiveCount = 1,
            NoResponseCount = 1,
        });
        var window = new NetworkHistoryWindow(store, null) { ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var grid = Assert.IsType<DataGrid>(window.FindName("HistoryGrid"));
            var row = Assert.Single(grid.Items.Cast<NetworkHistoryRow>());
            Assert.Equal(loc["Network.OutcomeLabel.Completed"], row.OutcomeText);
            Assert.Equal("192.168.1.1-192.168.1.4", row.RangeText);
            Assert.Equal(Visibility.Collapsed, Assert.IsType<TextBlock>(window.FindName("EmptyText")).Visibility);
            loc.Apply(LocalizationService.English);
            window.UpdateLayout();
            var english = Assert.Single(grid.Items.Cast<NetworkHistoryRow>());
            Assert.Equal("Completed", english.OutcomeText);
            Assert.Equal(loc["Network.History.Title"], window.Title);
            Assert.Equal(loc["Network.Action.ClearHistory"], Assert.IsType<Button>(window.FindName("ClearButton")).Content);
        }
        finally
        {
            window.Close();
            loc.Apply(previous);
        }
        return Task.CompletedTask;
    });

    [Fact]
    public void Navigation_item_is_translated_in_all_supported_languages()
    {
        var loc = LocalizationService.Current;
        var previous = loc.CultureName;
        try
        {
            loc.Apply(LocalizationService.Portuguese);
            Assert.Equal("Rede e Internet", loc["Navigation.NetworkInternet"]);
            loc.Apply(LocalizationService.English);
            Assert.Equal("Network & Internet", loc["Navigation.NetworkInternet"]);
            Assert.Equal("Network & Internet", PresentationText.Translate(
                LocalizationService.Source("Navigation.NetworkInternet"), loc.Culture));
            loc.Apply(LocalizationService.Spanish);
            Assert.Equal("Red e Internet", loc["Navigation.NetworkInternet"]);
            Assert.Equal("Red e Internet", PresentationText.Translate(
                LocalizationService.Source("Navigation.NetworkInternet"), loc.Culture));
        }
        finally
        {
            loc.Apply(previous);
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private sealed class BindingErrorListener(List<string> messages) : TraceListener
    {
        public override void Write(string? message)
        {
            if (!string.IsNullOrEmpty(message)) lock (messages) messages.Add(message);
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrEmpty(message)) lock (messages) messages.Add(message);
        }
    }
}
