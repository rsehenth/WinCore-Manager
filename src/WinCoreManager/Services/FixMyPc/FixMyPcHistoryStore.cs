using System.IO;
using System.Text.Json;

namespace WinCoreManager.Services.FixMyPc;

internal sealed record FixHistoryEntry(Guid Id, FixReport Report);

/// <summary>What was analyzed and done, in one file next to the other histories. It only knows <see cref="FixReport"/>, so nothing private can
/// get here, and nothing of a plan is kept: an old entry can be read and never run.</summary>
internal sealed class FixMyPcHistoryStore(string path)
{
    internal const int MaxEntries = 50;
    private const long MaxFileBytes = 16L << 20;
    private readonly Lock _lock = new();

    internal string Path => path;

    /// <summary>Newest first.</summary>
    internal IReadOnlyList<FixHistoryEntry> Load() { lock (_lock) return Read(); }

    /// <summary>Adds an entry, or replaces the one with the same id. The oldest ones leave when there are too many.</summary>
    internal void Save(FixHistoryEntry entry) { lock (_lock) Write([entry, .. Read().Where(old => old.Id != entry.Id)]); }

    internal void Delete(Guid id) { lock (_lock) Write([.. Read().Where(entry => entry.Id != id)]); }

    internal void Clear()
    {
        lock (_lock) { File.Delete(path); File.Delete(path + ".bad"); File.Delete(path + ".tmp"); }
    }

    private IReadOnlyList<FixHistoryEntry> Read()
    {
        if (!File.Exists(path)) return [];
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes) throw new JsonException("The history of FixMyPC is larger than it can be.");
            return [.. (JsonSerializer.Deserialize<FixHistoryEntry?[]>(File.ReadAllBytes(path), FixReport.Options) ?? []).OfType<FixHistoryEntry>()
                .OrderByDescending(entry => entry.Report.At).Take(MaxEntries)];
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            // The damaged file is kept aside, so the next save does not erase it.
            DiagnosticTrace.Operation("fixmypc.history", error, "history set aside");
            File.Move(path, path + ".bad", overwrite: true);
            return [];
        }
    }

    private void Write(IReadOnlyList<FixHistoryEntry> entries)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, entries.OrderByDescending(entry => entry.Report.At).Take(MaxEntries).ToArray(), FixReport.Options);
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }
}
