using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public class WindowsEventsTests
{
    [Fact]
    public void Filters_and_summary_use_separate_scopes_and_group_repetitions()
    {
        var now = DateTime.Now;
        var vm = new WindowsEventsViewModel();
        vm.SetResult(new WindowsEventsResult(new[] {
            new WindowsEvent("System", "Microsoft-Windows-Kernel-Power", 41, 2, now, "shutdown"),
            new WindowsEvent("System", "Microsoft-Windows-Kernel-Power", 41, 2, now.AddHours(-1), "shutdown"),
            new WindowsEvent("Application", "Example", 22, 3, now.AddDays(-2), "searchable detail"),
            new WindowsEvent("System", "Example", 23, 3, now.AddDays(-12), "older")
        }, Array.Empty<string>(), false));
        Assert.Equal(2, vm.Summary.Count);
        Assert.Equal(2, vm.Summary[0].Count);
        Assert.Equal(3, vm.Items.Count);
        vm.Search = "searchable";
        Assert.Single(vm.Items);
        Assert.Equal(22, vm.Items[0].Id);
        Assert.Equal(2, vm.Summary.Count);
        vm.Search = "23";
        vm.PeriodIndex = 2;
        Assert.Single(vm.Items);
        vm.SeverityIndex = 1;
        Assert.Empty(vm.Items);
    }

    [Fact]
    public void Kernel_power_explanation_requires_both_provider_and_id()
    {
        var known = new WindowsEventItem(new WindowsEvent("System", "Microsoft-Windows-Kernel-Power", 41, 2, DateTime.Now, "original"));
        var other = new WindowsEventItem(new WindowsEvent("System", "Other", 41, 2, DateTime.Now, "original"));
        Assert.NotEqual(known.Explanation, other.Explanation);
        Assert.Equal("original", known.Message);
        Assert.Contains("hardware", known.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Inaccessible_channel_does_not_show_empty_success()
    {
        var vm = new WindowsEventsViewModel();
        vm.SetResult(new WindowsEventsResult(Array.Empty<WindowsEvent>(), new[] { "System" }, true));
        Assert.Contains("System", vm.Status);
        Assert.Contains("500", vm.Status);
        Assert.DoesNotContain("Nenhum", vm.SummaryStatus);
    }
    [Fact]
    public void Visible_results_are_bounded_and_search_still_checks_all_collected_events()
    {
        var vm = new WindowsEventsViewModel();
        var events = Enumerable.Range(0, 150).Select(i => new WindowsEvent("System", "Example", i, 2, DateTime.Now, i == 149 ? "needle" : "other")).ToArray();
        vm.SetResult(new WindowsEventsResult(events, Array.Empty<string>(), false));
        Assert.Equal(100, vm.Items.Count);
        Assert.Contains("100", vm.Status);
        vm.Search = "needle";
        Assert.Single(vm.Items);
        Assert.Equal(149, vm.Items[0].Id);
    }

    [Fact]
    public async Task Native_reader_returns_bounded_results_without_elevation_requirement()
    {
        var result = await new WindowsEventsService().ReadAsync();
        Assert.True(result.Events.Count <= 2 * WindowsEventsService.LimitPerChannel);
        Assert.All(result.Events, e => Assert.Contains(e.Level, new byte[] { 1, 2, 3 }));
    }
}
