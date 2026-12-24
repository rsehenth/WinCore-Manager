using WinCoreManager.Localization;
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
        Assert.Equal(2, vm.Items.Count);
        Assert.Equal(2, vm.ErrorCount);
        Assert.Equal(1, vm.WarningCount);
        vm.Search = "searchable";
        Assert.Single(vm.Items);
        Assert.Equal(22, vm.Items[0].Id);
        Assert.Equal(2, vm.Summary.Count);
        vm.Search = "23";
        vm.PeriodIndex = 2;
        Assert.Single(vm.Items);
        vm.SeverityIndex = 2;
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
    private static WindowsEvent Crash(string app, int minutes = 0, string path = "C:\\Apps\\") => new("Application", "Application Error", 1000, 2,
        DateTime.Now.AddMinutes(-minutes), $"Faulting application name: {app}",
        new[] { app, "1.0", "0", "module.dll", "1.0", "0", "c0000005", "0", "0", "0", path + app });

    [Fact]
    public void Repetitions_group_by_application_and_never_mix_different_ones()
    {
        var vm = new WindowsEventsViewModel();
        vm.SetResult(new WindowsEventsResult(new[] { Crash("alpha.exe", 1), Crash("alpha.exe", 90), Crash("beta.exe", 5),
            Crash("alpha.exe", 3, "D:\\Other\\") }, Array.Empty<string>(), false));
        Assert.Equal(3, vm.Items.Count);
        var alpha = vm.Items[0];
        Assert.Equal("alpha.exe", alpha.Subject);
        Assert.Equal(2, alpha.Count);
        Assert.True(alpha.FirstTime < alpha.Time);
        Assert.Equal(EventImpact.Attention, alpha.Impact);
        Assert.Contains("c0000005", alpha.Facts);
        vm.SortIndex = 2;
        Assert.Equal(2, vm.Items[0].Count);
        vm.Search = "beta.exe";
        Assert.Equal("beta.exe", Assert.Single(vm.Items).Subject);
    }

    [Fact]
    public void Unknown_events_stay_generic_and_distinct_messages_stay_apart()
    {
        var now = DateTime.Now;
        var vm = new WindowsEventsViewModel();
        vm.SetResult(new WindowsEventsResult(new[] {
            new WindowsEvent("Application", "Vendor", 7, 2, now, "Process 12345 failed"),
            new WindowsEvent("Application", "Vendor", 7, 2, now.AddMinutes(-1), "Process 67890 failed"),
            new WindowsEvent("Application", "Vendor", 7, 2, now, "Database unreachable"),
            // mesmo ID de um evento catalogado, outro provedor e outro canal
            new WindowsEvent("Application", "disk", 7, 3, now, new string('x', 20000)),
        }, Array.Empty<string>(), false));
        Assert.Equal(3, vm.Items.Count);
        Assert.All(vm.Items, item => { Assert.Null(item.Guidance); Assert.Null(item.Subject); Assert.Contains(item.Provider, item.Title); });
        Assert.Contains(vm.Items, item => item.Message.Length == 20000 && item.ToClipboardText().EndsWith(item.Message));
        vm.ChannelIndex = 1;
        Assert.Empty(vm.Items);
    }

    [Fact]
    public void Every_catalog_entry_has_text_in_both_languages()
    {
        var keys = new[] { "KernelPower", "AppCrash", "AppHang", "DotNetCrash", "ServiceStartFailed", "ServiceDependency", "ServiceTimeout",
            "ServiceError", "ServiceStopped", "FirewallRule", "ShadowCopyDeleted", "ShadowCopyAborted", "HardwareCorrected", "HardwareFatal",
            "UpdateFailed", "DiskBadBlock", "DiskController", "DiskPaging", "DiskRetry", "NtfsCorrupt", "StorageReset", "VbScriptDeprecation" };
        foreach (var culture in new[] { "pt-BR", "en-US" })
            foreach (var key in keys)
                foreach (var part in new[] { "Title", "What", "Impact", "Guidance" })
                    Assert.NotNull(LocalizationService.Resources.GetString($"WindowsEvents.Cat.{key}.{part}",
                        System.Globalization.CultureInfo.GetCultureInfo(culture)));
        var dotnet = new WindowsEventItem(new WindowsEvent("Application", ".NET Runtime", 1026, 2, DateTime.Now,
            "Application: tool.exe\r\nDescription: unhandled exception"));
        Assert.Equal("tool.exe", dotnet.Subject);
    }

    [Fact]
    public void Search_checks_the_message_of_every_occurrence_in_a_group()
    {
        var vm = new WindowsEventsViewModel();
        var older = Crash("alpha.exe", 30) with { Message = "older detail needle-xyz" };
        vm.SetResult(new WindowsEventsResult(new[] { Crash("alpha.exe"), older, Crash("beta.exe") }, Array.Empty<string>(), false));
        vm.Search = "needle-xyz";
        var found = Assert.Single(vm.Items);
        Assert.Equal("alpha.exe", found.Subject);
        Assert.Equal(2, found.Count);
        Assert.DoesNotContain("needle-xyz", found.Message);
    }

    [Fact]
    public void Events_without_a_registered_description_group_by_their_data_not_by_xml()
    {
        static WindowsEvent Raw(int minutes, string process) => new("Application", "VBScriptDeprecationAlert", 4096, 3,
            DateTime.Now.AddMinutes(-minutes), $"<Event xmlns='x'><TimeCreated SystemTime='{minutes:00}:00'/></Event>", new[] { process });
        var vm = new WindowsEventsViewModel();
        vm.SetResult(new WindowsEventsResult(new[] { Raw(1, "a.exe"), Raw(16, "a.exe"), Raw(31, "b.exe") }, Array.Empty<string>(), false));
        Assert.Equal(new[] { 2, 1 }, vm.Items.Select(item => item.Count));
    }

    [Fact]
    public Task Language_change_relabels_items_without_rebuilding_the_bound_lists() => WpfTestThread.Run(() =>
    {
        var previous = LocalizationService.Current.CultureName;
        LocalizationService.Current.Apply("pt-BR");
        try
        {
            var vm = new WindowsEventsViewModel();
            vm.SetResult(new WindowsEventsResult(new[] { Crash("alpha.exe") }, Array.Empty<string>(), false));
            var item = vm.Items[0];
            var title = item.Title;
            var changes = 0;
            vm.Items.CollectionChanged += (_, _) => changes++;
            vm.Summary.CollectionChanged += (_, _) => changes++;
            LocalizationService.Current.Apply("en-US");
            Assert.Equal(0, changes);
            Assert.NotEqual(title, item.Title);
            Assert.Contains("Occurrences", vm.PeriodSummary);
        }
        finally { LocalizationService.Current.Apply(previous); }
        return Task.CompletedTask;
    });

    [Fact]
    public async Task A_view_reuses_the_collection_and_read_failures_are_reported()
    {
        var reads = 0;
        var source = new WindowsEventsViewModel(() => { reads++; return Task.FromResult(new WindowsEventsResult(
            new[] { Crash("alpha.exe"), Crash("beta.exe", 5) }, Array.Empty<string>(), false)); });
        await source.LoadAsync();
        var key = source.Items[1].GroupKey;
        var view = source.CreateView(1, key);
        Assert.Equal(1, reads);
        Assert.Equal("beta.exe", view.Selected!.Subject);
        view.Search = "alpha";
        Assert.Equal("alpha.exe", view.Selected!.Subject);
        Assert.Equal(2, source.Items.Count);

        var failing = new WindowsEventsViewModel(() => Task.FromException<WindowsEventsResult>(new UnauthorizedAccessException()));
        await failing.LoadAsync();
        Assert.Empty(failing.Items);
        Assert.Contains("System", failing.Status);
    }
    [Fact]
    public async Task Native_reader_returns_bounded_results_without_elevation_requirement()
    {
        var result = await new WindowsEventsService().ReadAsync();
        Assert.True(result.Events.Count <= 2 * WindowsEventsService.LimitPerChannel);
        Assert.All(result.Events, e => Assert.Contains(e.Level, new byte[] { 1, 2, 3 }));
    }
}
