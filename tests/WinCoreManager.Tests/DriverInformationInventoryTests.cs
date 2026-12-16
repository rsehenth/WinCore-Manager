using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using System.Windows;
using System.Windows.Controls;
using System.Globalization;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

[Collection(DriverLocalizationCollection.Name)]
public sealed class DriverInformationInventoryTests
{
    [Fact]
    public void Join_uses_instance_id_and_never_infers_missing_driver_from_absent_binding()
    {
        var devices = new Dictionary<string, DriverSetupApi.Device>(StringComparer.OrdinalIgnoreCase)
        {
            ["one"] = new("Same name", "", "Net", true),
            ["two"] = new("Same name", "", "Net", true),
            ["three"] = new("Absent", "", "Net", false),
        };
        var entities = new Dictionary<string, DriverEntity>(StringComparer.OrdinalIgnoreCase)
        {
            ["ONE"] = new("Device maker", "Error", 28, "Net"),
            ["two"] = new("Other maker", "OK", 0, "Net"),
            ["three"] = new(null, null, 28, null),
        };
        var bindings = new Dictionary<string, DriverBinding>(StringComparer.OrdinalIgnoreCase)
        {
            ["TWO"] = new("Driver provider", "1.0", new DateTime(2001, 1, 1), "oem1.inf", null, null),
        };
        var result = DriverInformationInventory.Join(devices, entities, bindings, true, CancellationToken.None);
        Assert.True(result.Partial);
        Assert.True(result.Devices[0].MissingDriver);
        Assert.False(result.Devices[1].MissingDriver);
        Assert.False(result.Devices[2].MissingDriver);
        Assert.Equal("Device maker", result.Devices[0].Manufacturer);
        Assert.Null(result.Devices[0].Provider);
        Assert.Equal("Other maker", result.Devices[1].Manufacturer);
        Assert.Equal("Driver provider", result.Devices[1].Provider);
        Assert.Null(result.Devices[1].IsSigned);
        Assert.Equal(2001, result.Devices[1].Date?.Year);
    }

    [Fact]
    public void Disabled_device_is_not_reported_as_problem_or_missing_driver()
    {
        var device = new DriverInformationDevice("Device", null, null, true, null, 22, null, null, null, null, null, null);
        Assert.False(device.HasProblem);
        Assert.False(device.MissingDriver);
    }

    [Fact]
    public void Join_honors_cancellation()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var devices = new Dictionary<string, DriverSetupApi.Device> { ["one"] = new("Device", "", null, true) };
        Assert.Throws<OperationCanceledException>(() => DriverInformationInventory.Join(devices,
            new Dictionary<string, DriverEntity>(), new Dictionary<string, DriverBinding>(), false, cancel.Token));
    }

    [Fact]
    public void Failed_query_keeps_partial_results_and_cancellation_is_not_swallowed()
    {
        var values = new List<string>();
        Assert.False(DriverInformationInventory.TryRead("fixture.wmi", () =>
        {
            values.Add("first");
            throw new InvalidOperationException("fixture failure");
        }));
        Assert.Equal(["first"], values);
        Assert.Throws<OperationCanceledException>(() => DriverInformationInventory.TryRead("fixture.wmi", () =>
            throw new OperationCanceledException()));
    }

    [Theory]
    [InlineData("pt-BR", "Informações de Drivers", "Atualizar lista")]
    [InlineData("en-US", "Driver Information", "Refresh list")]
    [InlineData("es-ES", "Información de controladores", "Actualizar lista")]
    public void Driver_labels_are_available_in_all_supported_languages(string language, string title, string refresh)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        Assert.Equal(title, LocalizationService.Resources.GetString("DriverInfo.Title", culture));
        Assert.Equal(refresh, LocalizationService.Resources.GetString("DriverInfo.Refresh", culture));
    }

    [Fact]
    public async Task Refresh_loads_on_demand_and_filters_by_category_state_and_search()
    {
        var reads = 0;
        var rows = new[]
        {
            new DriverInformationDevice("Alpha", "Net", "Maker A", true, "Error", 28, null, null, null, null, null, null),
            new DriverInformationDevice("Beta", "Audio", "Maker B", true, "OK", 0, "Provider", "1", null, null, true, "Signer"),
        };
        var vm = new DriverInformationViewModel(_ => { reads++; return Task.FromResult(new DriverInformationResult(rows, false)); });
        Assert.Equal(0, reads);
        await vm.OpenAsync();
        await vm.OpenAsync();
        Assert.Equal(1, reads);
        Assert.Equal(2, vm.Total);
        Assert.Equal(1, vm.MissingCount);
        vm.Category = "Net";
        vm.StateFilter = 2;
        vm.Search = "Maker A";
        Assert.Single(vm.Devices.Cast<object>());
        vm.Search = "Beta";
        Assert.Empty(vm.Devices.Cast<object>());
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, reads);
    }

    [Fact]
    public void Csv_escapes_formulas_and_quotes_without_device_instance_identifiers()
    {
        var row = new DriverInformationDevice("=SUM(1,2)", "Net", " \"Maker\"", true, null, 0,
            "+Provider", "1", null, null, null, null);
        Assert.Equal("=SUM(1,2)", row.ToString());
        var csv = DriverInformationReport.Render([row], true);
        Assert.Contains("\"'=SUM(1,2)\"", csv);
        Assert.Contains("\"'+Provider\"", csv);
        Assert.Contains("\" \"\"Maker\"\"\"", csv);
    }

    [Fact]
    public Task Hardware_page_switches_to_driver_tab_without_refreshing_other_inventory() => WpfTestThread.Run(async () =>
    {
        var reads = 0;
        var driver = new DriverInformationViewModel(_ =>
        {
            reads++;
            return Task.FromResult(new DriverInformationResult([new("Fixture", "Net", "Maker", true, "OK", 0,
                "Provider", "1", null, null, true, "Signer")], false));
        });
        var vm = new HardwareViewModel(new HardwareTestInventory(), new HardwareTestScheduler()) { Drivers = driver };
        var page = new HardwarePage { DataContext = vm };
        var window = new Window { Content = page, Width = 1000, Height = 800, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        try
        {
            window.Show();
            Assert.True(vm.ShowOverview);
            await vm.ShowDriversViewCommand.ExecuteAsync(null);
            window.UpdateLayout();
            Assert.Equal(1, reads);
            Assert.True(vm.ShowDriversTab);
            Assert.False(vm.ShowDetails);
            Assert.True(Assert.IsType<RadioButton>(page.FindName("DriverInfoTab")).IsChecked);
            Assert.Single(Assert.IsType<DataGrid>(page.FindName("DriverInfoGrid")).Items);
            vm.ShowOverviewViewCommand.Execute(null);
            Assert.True(vm.ShowOverview);
            Assert.False(vm.ShowDriversTab);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Retired_updater_is_absent_from_navigation_and_application_assembly() => WpfTestThread.Run(() =>
    {
        var main = StartupPresentationTests.CreateFixtureMain();
        Assert.DoesNotContain(main.NavItems, item => item.Glyph == "Art.driver_updater");
        var types = typeof(HardwareViewModel).Assembly.GetTypes().Select(type => type.Name).ToArray();
        Assert.DoesNotContain("DriversViewModel", types);
        Assert.DoesNotContain("DriverInstallExecutor", types);
        Assert.DoesNotContain("WindowsDriverPlatform", types);
        Assert.NotNull(main.Hardware.Drivers);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Changing_language_from_another_thread_does_not_refresh_wpf_view_off_dispatcher() => WpfTestThread.Run(async () =>
    {
        var vm = new DriverInformationViewModel(_ => Task.FromResult(new DriverInformationResult([], false)));
        await vm.OpenAsync();
        await Task.Run(() => vm.OnLanguageChanged(null, new System.ComponentModel.PropertyChangedEventArgs(nameof(LocalizationService.Culture))));
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert.Empty(vm.Devices.Cast<object>());
    });

    [Fact]
    public Task First_read_on_opening_the_tab_can_be_cancelled() => WpfTestThread.Run(async () =>
    {
        var started = new TaskCompletionSource();
        var vm = new DriverInformationViewModel(async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return new DriverInformationResult([], false);
        });

        var opening = vm.OpenAsync();
        await started.Task;
        Assert.True(vm.RefreshCancelCommand.CanExecute(null));
        vm.RefreshCancelCommand.Execute(null);
        await opening.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsReading);
        Assert.Equal(LocalizationService.Current["Message.ScanCanceled"], vm.Status);
    });

    [Theory]
    [InlineData("pt-BR", "Informações de Drivers")]
    [InlineData("en-US", "Driver Information")]
    [InlineData("es-ES", "Información de controladores")]
    public Task Driver_tab_is_named_and_usable_in_supported_themes(string language, string title) => WpfTestThread.Run(async () =>
    {
        try
        {
            LocalizationService.Current.Apply(language);
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                ThemeResources.Install(Application.Current.Resources, theme);
                var drivers = new DriverInformationViewModel(_ => Task.FromResult(new DriverInformationResult([], true)));
                var vm = new HardwareViewModel(new HardwareTestInventory(), new HardwareTestScheduler()) { Drivers = drivers };
                var page = new HardwarePage { DataContext = vm };
                var window = new Window { Content = page, Width = 1000, Height = 800, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
                try
                {
                    window.Show();
                    await vm.ShowDriversViewCommand.ExecuteAsync(null);
                    window.UpdateLayout();
                    var tab = Assert.IsType<RadioButton>(page.FindName("DriverInfoTab"));
                    Assert.Equal(title, tab.Content);
                    Assert.True(tab.Focusable);
                    Assert.True(drivers.Partial);
                    var grid = Assert.IsType<DataGrid>(page.FindName("DriverInfoGrid"));
                    Assert.True(grid.IsReadOnly && grid.EnableRowVirtualization && grid.CanUserSortColumns);
                }
                finally { window.Close(); }
            }
        }
        finally { ThemeResources.Install(Application.Current.Resources, AppTheme.Dark); LocalizationService.Current.Apply("pt-BR"); }
    });
}
