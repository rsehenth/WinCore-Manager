using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinCoreManager.Services.GamingBoost;

internal enum CaptureState { Inactive, Preparing, WaitingForFrames, Capturing, Finishing, Completed, Interrupted, Incomplete, Unavailable, Failed }
internal enum VSyncSetting { NotInformed, Off, On }

/// <summary>What only the user knows about the test. Nothing here is read from the game or written to it.</summary>
internal sealed record CaptureConditions
{
    public string Scenario { get; init; } = "";
    public string Resolution { get; init; } = "";
    public string GraphicsSettings { get; init; } = "";
    public double? FpsLimit { get; init; }
    [JsonConverter(typeof(JsonStringEnumConverter<VSyncSetting>))] public VSyncSetting VSync { get; init; }
}

/// <summary>One second of a capture: its frames and the state of the PC. Shares go from 0 to 100.</summary>
internal sealed record CaptureSecond
{
    public int Second { get; init; }
    public int Frames { get; init; }
    public double? FrameTime { get; init; }
    public double? LongestFrame { get; init; }
    public int Stutters { get; init; }
    /// <summary>Part of the frame time in which the graphics card worked for the game, and in which the game prepared the frame.</summary>
    public double? GpuShare { get; init; }
    public double? CpuShare { get; init; }
    public SystemReading? System { get; init; }
}

/// <summary>A finished capture as it is kept on this PC. An export leaves out the session and the library identifier.</summary>
internal sealed record CaptureRecord
{
    internal const int CurrentSchema = 1;
    public int Schema { get; init; } = CurrentSchema;
    public Guid Id { get; init; }
    public Guid Session { get; init; }
    public string GameId { get; init; } = "";
    public string Game { get; init; } = "";
    public string Profile { get; init; } = "";
    /// <summary>State of UnhobbleX in the game folder when the capture began, or null for a game it does not support.</summary>
    public string? UnhobbleX { get; init; }
    public DateTimeOffset Started { get; init; }
    [JsonConverter(typeof(JsonStringEnumConverter<CaptureState>))] public CaptureState State { get; init; }
    public string? ReasonKey { get; init; }
    public double? RequestedSeconds { get; init; }
    public CaptureConditions Conditions { get; init; } = new();
    public CaptureEnvironment Environment { get; init; } = new();
    public string Runtime { get; init; } = "";
    public string PresentMode { get; init; } = "";
    /// <summary>Most used sync interval: 0 is without vertical sync, 1 or more waits for that many refreshes.</summary>
    public int SyncInterval { get; init; }
    /// <summary>Other images the same process drew meanwhile. Their frames are not part of this result.</summary>
    public int OtherStreams { get; init; }
    public FrameMetrics? Metrics { get; init; }
    public IReadOnlyList<CaptureSecond> Seconds { get; init; } = [];
    public IReadOnlyList<DistributionBin> Distribution { get; init; } = [];
    /// <summary>False when the samples did not fit in the space for them. The results above are complete either way.</summary>
    public bool SamplesKept { get; init; }
}

/// <summary>A saved choice of captures. The result is computed again from them, so it always follows the captures that still exist.</summary>
internal sealed record ComparisonRecord(Guid Id, string GameId, string Game, DateTimeOffset At, IReadOnlyList<Guid> Before, IReadOnlyList<Guid> After);

/// <summary>
/// Captures on disk: one small JSON per capture, and its valid samples as compressed CSV while they fit in the budget. Nothing is
/// deleted automatically; the user deletes captures on the page.
/// </summary>
internal sealed class CaptureStore(string dataDirectory)
{
    internal const string FolderName = "gaming-captures";
    internal const long LargestRecord = 4 * 1024 * 1024;
    internal static string SampleHeader => "TimeSeconds,FrameTimeMs,DisplayedAfterMs,CpuBusyMs,GpuBusyMs,SyncInterval,AllowsTearing";
    internal string Folder { get; } = Path.Combine(dataDirectory, FolderName);
    /// <summary>Space for samples. A minute at 100 FPS takes about 0.1 MB.</summary>
    internal long SampleBudget { get; init; } = 200_000_000;
    private string ComparisonsPath => Path.Combine(Folder, "comparisons.json");

    /// <summary>Files that exist but could not be read, or were written by a later version. They are left alone.</summary>
    internal int Unreadable { get; private set; }

    internal IReadOnlyList<CaptureRecord> Load()
    {
        var records = new List<CaptureRecord>();
        var unreadable = 0;
        foreach (var file in Files("*.json"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out var id)) continue;
            // The file name is the identity: an edited file cannot stand for another capture.
            if (file.Length <= LargestRecord && Read<CaptureRecord>(file.FullName) is { Schema: CaptureRecord.CurrentSchema } record && record.Id == id && IsSound(record)) records.Add(record);
            else unreadable++;
        }
        Unreadable = unreadable;
        return [.. records.OrderByDescending(record => record.Started)];
    }

    // The file belongs to the user, who may have edited it. Values the page computes with must at least be possible.
    private static bool IsSound(CaptureRecord record) => record is { Conditions: not null, Environment: not null, Seconds: not null, Distribution: not null, Game: not null, GameId: not null, Profile: not null } &&
        record.Seconds.All(second => second is { Frames: >= 0 }) && (record.Metrics is not { } metrics || metrics is { Frames: > 0, Seconds: > 0, AverageFps: > 0 } && double.IsFinite(metrics.AverageFps));

    /// <summary>Writes the samples first and the record last, so a record never announces samples that are missing.</summary>
    internal CaptureRecord Save(CaptureRecord record, IReadOnlyList<FrameSample> frames)
    {
        Directory.CreateDirectory(Folder);
        var samples = SamplePath(record.Id);
        File.Delete(samples);
        var kept = false;
        var used = SampleBytes();
        if (frames.Count > 0 && used < SampleBudget)
        {
            WriteSamples(samples, frames);
            kept = used + new FileInfo(samples).Length <= SampleBudget;
            if (!kept) File.Delete(samples);
        }
        record = record with { SamplesKept = kept };
        GameFiles.WriteJson(RecordPath(record.Id), record);
        return record;
    }

    internal void Delete(Guid id)
    {
        File.Delete(RecordPath(id));
        File.Delete(SamplePath(id));
    }

    internal long SampleBytes() => Files("*.csv.gz").Sum(file => file.Length);

    internal Stream? OpenSamples(Guid id)
    {
        try { return new GZipStream(File.OpenRead(SamplePath(id)), CompressionMode.Decompress); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    internal IReadOnlyList<ComparisonRecord> Comparisons() => Read<ComparisonRecord[]>(ComparisonsPath)?.Where(item => item is { Before: not null, After: not null, GameId: not null }).ToArray() ?? [];

    internal void SaveComparisons(IReadOnlyList<ComparisonRecord> comparisons) => GameFiles.WriteJson(ComparisonsPath, comparisons);

    private string RecordPath(Guid id) => Path.Combine(Folder, $"{id:N}.json");
    private string SamplePath(Guid id) => Path.Combine(Folder, $"{id:N}.csv.gz");

    private IReadOnlyList<FileInfo> Files(string pattern)
    {
        try { return new DirectoryInfo(Folder).GetFiles(pattern); }
        catch (DirectoryNotFoundException) { return []; }
    }

    private static T? Read<T>(string path) where T : class
    {
        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(stream);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            DiagnosticTrace.Operation("gamingboost.capture.read", error, "capture file left alone");
            return null;
        }
    }

    private static void WriteSamples(string path, IReadOnlyList<FrameSample> frames)
    {
        using var writer = new StreamWriter(new GZipStream(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None), CompressionLevel.Fastest), new UTF8Encoding(false));
        writer.NewLine = "\r\n";
        writer.WriteLine(SampleHeader);
        Span<char> row = stackalloc char[256];
        foreach (var frame in frames)
        {
            // An empty field is a value PresentMon did not have.
            row.TryWrite(CultureInfo.InvariantCulture, $"{frame.Time:0.######},{frame.FrameTime:0.####},{Known(frame.DisplayedAfter)},{Known(frame.CpuBusy)},{Known(frame.GpuBusy)},{frame.SyncInterval},{(frame.AllowsTearing ? 1 : 0)}", out var length);
            writer.WriteLine(row[..length]);
        }
        static string Known(float value) => float.IsNaN(value) ? "" : value.ToString("0.####", CultureInfo.InvariantCulture);
    }
}
