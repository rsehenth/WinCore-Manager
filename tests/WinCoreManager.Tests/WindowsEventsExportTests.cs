using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public class WindowsEventsExportTests
{
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo(LocalizationService.Portuguese);
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo(LocalizationService.English);

    private static WindowsEvent Crash(string app, DateTime time, string message, long? recordId = null) =>
        new("Application", "Application Error", 1000, 2, time, message,
            new[] { app, "1.0", "0", "module.dll", "1.0", "0", "c0000005", "0", "0", "0", @"C:\Apps\" + app }, recordId);

    private static WindowsEventsViewModel View(params WindowsEvent[] events)
    {
        var model = new WindowsEventsViewModel();
        model.SetResult(new WindowsEventsResult(events, Array.Empty<string>(), false));
        return model;
    }

    [Fact]
    public void Report_expands_grouped_occurrences_and_counts_the_exported_set()
    {
        var now = DateTime.Now;
        var model = View(
            Crash("alpha.exe", now.AddMinutes(-5), "first message", 33),
            Crash("alpha.exe", now.AddMinutes(-50), "second message", 32),
            new WindowsEvent("System", "Microsoft-Windows-Kernel-Power", 41, 1, now.AddHours(-2), "power message"));

        var report = model.PrepareExportReport(now, Portuguese)();

        Assert.Contains("Total de eventos: 3", report);
        Assert.Contains("Grupos: 2", report);
        Assert.Contains("EVENTO 0001", report);
        Assert.Contains("EVENTO 0003", report);
        Assert.DoesNotContain("EVENTO 0004", report);
        Assert.Contains("first message", report);
        Assert.Contains("second message", report);
        Assert.Contains("Identificador do registro: 33", report);
        Assert.Contains("Gravidade: Crítico", report);
        Assert.True(report.IndexOf("first message", StringComparison.Ordinal) <
                    report.IndexOf("second message", StringComparison.Ordinal));
    }

    [Fact]
    public void Period_filter_excludes_occurrences_outside_the_selected_window()
    {
        var now = DateTime.Now;
        var model = View(
            Crash("recent.exe", now.AddHours(-2), "recent"),
            Crash("week.exe", now.AddDays(-3), "within week"),
            Crash("old.exe", now.AddDays(-10), "older than week"));

        Assert.Contains("within week", model.PrepareExportReport(now, Portuguese)());
        Assert.DoesNotContain("older than week", model.PrepareExportReport(now, Portuguese)());

        model.PeriodIndex = 0;
        var day = model.PrepareExportReport(now, Portuguese)();
        Assert.Contains("recent", day);
        Assert.DoesNotContain("within week", day);

        model.PeriodIndex = 2;
        Assert.Contains("older than week", model.PrepareExportReport(now, Portuguese)());
    }

    [Fact]
    public void Combined_severity_channel_and_search_filters_apply_to_the_export()
    {
        var now = DateTime.Now;
        var model = View(
            new WindowsEvent("System", "Vendor", 7, 2, now, "needle system"),
            new WindowsEvent("Application", "Vendor", 8, 2, now, "needle application"),
            new WindowsEvent("System", "Vendor", 9, 3, now, "needle warning"),
            new WindowsEvent("System", "Vendor", 10, 2, now, "unrelated"));

        model.SeverityIndex = 2;
        model.ChannelIndex = 1;
        model.Search = "needle";
        var report = model.PrepareExportReport(now, Portuguese)();

        Assert.Contains("Total de eventos: 1", report);
        Assert.Contains("needle system", report);
        Assert.DoesNotContain("needle application", report);
        Assert.DoesNotContain("needle warning", report);
        Assert.DoesNotContain("unrelated", report);
        Assert.Contains("Erro: 1", report);
        Assert.Contains("Aviso: 0", report);
    }

    [Fact]
    public void Multiline_messages_and_special_characters_are_kept_verbatim()
    {
        var now = DateTime.Now;
        const string message = "Ação concluída — çãõ\r\nCaminho: C:\\Pasta\\Arquivo.txt\r\nFim.";
        var model = View(new WindowsEvent("Application", "Vendor", 7, 2, now, message));
        var report = model.PrepareExportReport(now, Portuguese)();
        Assert.Contains(message, report);
    }

    [Fact]
    public void Events_without_a_message_are_identified_in_the_report()
    {
        var now = DateTime.Now;
        var model = View(new WindowsEvent("Application", "Vendor", 7, 2, now, ""));
        var report = model.PrepareExportReport(now, Portuguese)();
        Assert.Contains("Mensagem original:", report);
        Assert.Contains("(sem mensagem registrada)", report);
    }

    [Fact]
    public void Collection_limits_and_unavailable_channels_are_declared()
    {
        var model = new WindowsEventsViewModel();
        model.SetResult(new WindowsEventsResult(new[] { Crash("alpha.exe", DateTime.Now, "message") },
            new[] { "System" }, true));
        var report = model.PrepareExportReport(DateTime.Now, Portuguese)();
        Assert.Contains("Canais inacessíveis: System.", report);
        Assert.Contains("500", report);
        Assert.DoesNotContain("Nenhuma limitação informada", report);
    }

    [Fact]
    public void Empty_export_states_there_are_no_matching_events()
    {
        var model = View();
        var report = model.PrepareExportReport(DateTime.Now, Portuguese)();
        Assert.Contains("Total de eventos: 0", report);
        Assert.Contains("Nenhum evento corresponde aos filtros.", report);
        Assert.DoesNotContain("EVENTO 0001", report);
        Assert.False(model.CanExport);
    }

    [Fact]
    public void Export_state_follows_availability_and_blocks_concurrent_saves()
    {
        var model = View(Crash("alpha.exe", DateTime.Now, "message"));
        Assert.True(model.CanExport);
        model.IsExporting = true;
        Assert.False(model.CanExport);
        model.IsExporting = false;
        Assert.True(model.CanExport);
        model.Search = "missing";
        Assert.False(model.CanExport);
    }

    [Fact]
    public void Suggested_name_uses_the_local_timestamp()
    {
        var name = WindowsEventsReport.SuggestedFileName(new DateTime(2026, 12, 4, 10, 30, 5));
        Assert.Equal("WinCore-Eventos-Windows-2026-12-04-103005.txt", name);
        Assert.Matches(new Regex(@"\AWinCore-Eventos-Windows-\d{4}-\d{2}-\d{2}-\d{6}\.txt\z"), name);
    }

    [Fact]
    public async Task Written_file_is_utf8_with_bom_and_round_trips_the_text()
    {
        var now = DateTime.Now;
        var model = View(new WindowsEvent("Application", "Vendor", 7, 2, now, "Ação — acentuação e símbolos: ① ✓"));
        var report = model.PrepareExportReport(now, Portuguese)();
        var path = Path.Combine(Path.GetTempPath(), $"wincore-events-{Guid.NewGuid():N}.txt");
        try
        {
            await WindowsEventsReport.WriteAsync(path, report);
            var bytes = await File.ReadAllBytesAsync(path);
            Assert.True(bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            Assert.Contains("Ação — acentuação e símbolos: ① ✓", await File.ReadAllTextAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Writing_to_an_unavailable_destination_reports_an_io_error()
    {
        var path = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}", "events.txt");
        await Assert.ThrowsAnyAsync<IOException>(() => WindowsEventsReport.WriteAsync(path, "text"));
    }

    [Fact]
    public void English_language_produces_an_english_report()
    {
        var model = View(Crash("alpha.exe", DateTime.Now, "message"));
        var report = model.PrepareExportReport(DateTime.Now, English)();
        Assert.Contains("WINCORE MANAGER — EVENT REPORT", report);
        Assert.Contains("Total events: 1", report);
        Assert.Contains("Original message:", report);
        Assert.Contains("Application", report);
    }

    [Fact]
    public Task Event_interpretation_uses_the_report_language() => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        var previous = loc.CultureName;
        try
        {
            loc.Apply(LocalizationService.Portuguese);
            var now = DateTime.Now;
            var model = View(new WindowsEvent("Application", "Vendor", 7, 2, now, "message"));
            var displayedTitle = model.Items[0].Title;
            var report = model.PrepareExportReport(now, English)();

            Assert.DoesNotContain(displayedTitle, report);
            loc.Apply(LocalizationService.English);
            Assert.Contains(model.Items[0].Title, report);
        }
        finally
        {
            loc.Apply(previous);
        }
        return Task.CompletedTask;
    });

    [Fact]
    public void Report_keeps_the_visible_selection_when_filters_change_during_the_save()
    {
        var now = DateTime.Now;
        var model = View(
            Crash("alpha.exe", now, "first message"),
            Crash("beta.exe", now, "second message"));
        model.Search = "alpha";
        var buildReport = model.PrepareExportReport(now, English);

        model.Search = "beta";
        var report = buildReport();

        Assert.Contains("first message", report);
        Assert.DoesNotContain("second message", report);
        Assert.Contains("Search: alpha", report);
    }
}
