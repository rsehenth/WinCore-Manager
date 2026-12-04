using System.Globalization;
using System.IO;
using System.Text;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Services;

internal sealed record WindowsEventsExportFilters(string Period, string Severity, string Channel, string Search);

/// <summary>Relatório em texto das ocorrências já coletadas; nunca consulta nem altera o Windows.</summary>
internal static class WindowsEventsReport
{
    private const string Separator = "=====================================";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: true);

    internal static string SuggestedFileName(DateTime exportedAt) =>
        $"WinCore-Eventos-Windows-{exportedAt:yyyy-MM-dd-HHmmss}.txt";

    internal static Task WriteAsync(string path, string content) =>
        File.WriteAllTextAsync(path, content, Utf8);

    internal static string Build(IReadOnlyList<WindowsEventItem> groups, WindowsEventsExportFilters filters,
        IReadOnlyList<string> unavailable, bool limited, string version, DateTime exportedAt, CultureInfo culture)
    {
        var events = groups.SelectMany(group =>
            {
                var title = group.GetTitle(culture);
                return group.Occurrences.Select(value => (Event: value, Title: title));
            })
            .OrderByDescending(candidate => candidate.Event.Time)
            .ThenByDescending(candidate => candidate.Event.RecordId ?? 0)
            .ToArray();

        var text = new StringBuilder();
        text.AppendLine(Text(culture, "WindowsEvents.ExportTitle"));
        text.AppendLine(Separator);
        text.AppendLine();
        text.AppendLine(Format(culture, "WindowsEvents.ExportDate", Moment(exportedAt, culture)));
        text.AppendLine(Format(culture, "WindowsEvents.ExportVersion", version));
        text.AppendLine(Format(culture, "WindowsEvents.ExportPeriod", filters.Period));
        text.AppendLine(Format(culture, "WindowsEvents.ExportSeverity", filters.Severity));
        text.AppendLine(Format(culture, "WindowsEvents.ExportChannel", filters.Channel));
        text.AppendLine(Format(culture, "WindowsEvents.ExportSearch", filters.Search));
        text.AppendLine(Format(culture, "WindowsEvents.ExportTotal", events.Length.ToString(culture)));
        text.AppendLine(Format(culture, "WindowsEvents.ExportGroups", groups.Count.ToString(culture)));
        text.AppendLine(Format(culture, "WindowsEvents.ExportLimitations", Limitations(culture, unavailable, limited)));
        text.AppendLine();
        text.AppendLine(Text(culture, "WindowsEvents.ExportPrivacy"));
        text.AppendLine();

        if (events.Length == 0)
        {
            text.AppendLine(Text(culture, "WindowsEvents.ExportNoEvents"));
            return text.ToString();
        }

        text.AppendLine(Separator);
        text.AppendLine(Text(culture, "WindowsEvents.ExportSummary"));
        text.AppendLine(Separator);
        text.AppendLine();
        text.AppendLine(Text(culture, "WindowsEvents.ExportBySeverity"));
        foreach (var level in new byte[] { 1, 2, 3, 0 })
            text.AppendLine($"{Text(culture, WindowsEventItem.SeverityKey(level))}: " +
                events.Count(candidate => SeverityLevel(candidate.Event.Level) == level).ToString(culture));
        text.AppendLine();
        text.AppendLine(Text(culture, "WindowsEvents.ExportByChannel"));
        foreach (var channel in events.GroupBy(candidate => candidate.Event.Channel).OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
            text.AppendLine($"{channel.Key}: {channel.Count().ToString(culture)}");
        text.AppendLine();

        for (var index = 0; index < events.Length; index++)
            AppendEvent(text, culture, events[index].Event, events[index].Title, index + 1);

        return text.ToString();
    }

    private static void AppendEvent(StringBuilder text, CultureInfo culture, WindowsEvent value, string title, int number)
    {
        text.AppendLine(Separator);
        text.AppendLine(Format(culture, "WindowsEvents.ExportEvent", number.ToString("0000", culture)));
        text.AppendLine(Separator);
        text.AppendLine();
        text.AppendLine(Format(culture, "WindowsEvents.ExportWhen", Moment(value.Time, culture)));
        text.AppendLine(Format(culture, "WindowsEvents.ExportSeverity", Text(culture, WindowsEventItem.SeverityKey(value.Level))));
        text.AppendLine(Format(culture, "WindowsEvents.ExportChannel", value.Channel));
        text.AppendLine(Format(culture, "WindowsEvents.ExportProvider", value.Provider));
        text.AppendLine(Format(culture, "WindowsEvents.ExportEventId", value.Id.ToString(culture)));
        if (value.RecordId is { } recordId)
            text.AppendLine(Format(culture, "WindowsEvents.ExportRecordId", recordId.ToString(culture)));
        text.AppendLine();
        text.AppendLine(Text(culture, "WindowsEvents.ExportInterpretation"));
        text.AppendLine(title);
        text.AppendLine();
        text.AppendLine(Text(culture, "WindowsEvents.ExportOriginalMessage"));
        text.AppendLine(string.IsNullOrWhiteSpace(value.Message) ? Text(culture, "WindowsEvents.ExportNoMessage") : value.Message);
        text.AppendLine();
    }

    private static string Limitations(CultureInfo culture, IReadOnlyList<string> unavailable, bool limited)
    {
        var limitations = new List<string>();
        if (unavailable.Count > 0)
            limitations.Add(Format(culture, "WindowsEvents.ExportUnavailable", string.Join(", ", unavailable)));
        if (limited) limitations.Add(Text(culture, "WindowsEvents.Limited"));
        return limitations.Count == 0 ? Text(culture, "WindowsEvents.ExportNoLimitations") : string.Join(" ", limitations);
    }

    private static string Moment(DateTime value, CultureInfo culture) =>
        value.ToString($"{culture.DateTimeFormat.ShortDatePattern} HH:mm:ss", culture);

    private static byte SeverityLevel(byte level) => level is 1 or 2 or 3 ? level : (byte)0;

    private static string Text(CultureInfo culture, string key) =>
        LocalizationService.Resources.GetString(key, culture) ?? key;

    private static string Format(CultureInfo culture, string key, params object?[] arguments) =>
        string.Format(culture, Text(culture, key), arguments);
}
