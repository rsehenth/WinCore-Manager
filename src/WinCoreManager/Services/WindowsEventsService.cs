using System.Diagnostics.Eventing.Reader;

namespace WinCoreManager.Services;

internal sealed record WindowsEvent(string Channel, string Provider, int Id, byte Level, DateTime Time, string Message,
    IReadOnlyList<string>? Data = null, long? RecordId = null);
internal sealed record WindowsEventsResult(IReadOnlyList<WindowsEvent> Events, IReadOnlyList<string> Unavailable, bool Limited);

internal sealed class WindowsEventsService
{
    internal const int LimitPerChannel = 500;
    private WindowsEventsResult? _cached;
    private DateTime _cachedAt;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<WindowsEventsResult> ReadAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_cached is not null && DateTime.UtcNow - _cachedAt < TimeSpan.FromMinutes(5)) return _cached;
            var result = await Task.Run(Read);
            _cached = result;
            _cachedAt = DateTime.UtcNow;
            return result;
        }
        finally { _gate.Release(); }
    }

    // Campos estruturados identificam o aplicativo ou serviço sem depender do idioma da mensagem.
    private static IReadOnlyList<string> ReadData(EventRecord record)
    {
        try { return record.Properties.Take(16).Select(p => p.Value?.ToString() ?? "").ToArray(); }
        catch (EventLogException) { return []; }
    }

    private static WindowsEventsResult Read()
    {
        var events = new List<WindowsEvent>();
        var unavailable = new List<string>();
        var limited = false;
        foreach (var channel in new[] { "System", "Application" })
        {
            try
            {
                limited |= Query(channel, "*[System[(Level=1 or Level=2 or Level=3) and TimeCreated[timediff(@SystemTime) <= 2592000000]]]",
                    LimitPerChannel, describe: true, events, CancellationToken.None);
            }
            catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or System.Security.SecurityException)
            { unavailable.Add(channel); }
        }
        return new WindowsEventsResult(events.OrderByDescending(e => e.Time).ToArray(), unavailable, limited);
    }

    /// <summary>Newest events first, up to <paramref name="limit"/>; true when older ones were left out. The text of an event costs most
    /// of the time, so a caller that only needs the structured fields does not ask for it.</summary>
    internal static bool Query(string channel, string filter, int limit, bool describe, List<WindowsEvent> events, CancellationToken token)
    {
        var query = new EventLogQuery(channel, PathType.LogName, filter) { ReverseDirection = true };
        using var reader = new EventLogReader(query);
        for (var count = 0; count <= limit; count++)
        {
            token.ThrowIfCancellationRequested();
            using var record = reader.ReadEvent();
            if (record is null) break;
            if (count == limit) return true;
            var message = "";
            if (describe)
            {
                try { message = record.FormatDescription() ?? record.ToXml(); }
                catch (EventLogException) { message = record.ToXml(); }
            }
            events.Add(new WindowsEvent(channel, record.ProviderName ?? "", record.Id,
                record.Level ?? 0, record.TimeCreated ?? DateTime.MinValue, message, ReadData(record), record.RecordId));
        }
        return false;
    }
}
