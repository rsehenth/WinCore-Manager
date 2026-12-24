using System.Buffers.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>
/// One frame the game presented. Times are milliseconds as PresentMon measured them; NaN means that PresentMon had no value.
/// Time is the moment of the Present call in seconds since the capture began.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct FrameSample(double Time, float FrameTime, float DisplayedAfter, float CpuBusy, float GpuBusy, sbyte SyncInterval, bool AllowsTearing)
{
    /// <summary>The frame reached the screen. Frames replaced by a newer one before the refresh did not.</summary>
    internal bool WasDisplayed => !float.IsNaN(DisplayedAfter);
}

/// <summary>The frames of one swap chain, which is one image the process draws. They are never mixed with those of another.</summary>
internal sealed class FrameStream(ulong swapChain, string runtime)
{
    internal ulong SwapChain { get; } = swapChain;
    internal string Runtime { get; } = runtime;
    /// <summary>How Windows shows the image, from the latest frame.</summary>
    internal string PresentMode { get; set; } = "";
    internal List<FrameSample> Frames { get; } = [];
    /// <summary>Rows without a usable frame time. They are counted, never estimated.</summary>
    internal int Invalid { get; set; }
    internal LiveFrames Live { get; } = new();
    /// <summary>Stutters found so far, with the rule of the final result.</summary>
    internal int Stutters { get; private set; }
    private int _judged;

    // The rule looks 30 frames both ways, so only new frames with all their neighbours are judged: constant work per call.
    internal void CountStutters()
    {
        var until = Frames.Count - FrameMetrics.StutterReach;
        if (until <= _judged) return;
        var from = Math.Max(0, _judged - FrameMetrics.StutterReach);
        var stutters = FrameMetrics.Stutter(Frames.GetRange(from, Frames.Count - from)).Frames;
        for (var index = _judged - from; index < until - from; index++) if (stutters[index]) Stutters++;
        _judged = until;
    }

    /// <summary>Drops frames from before the given moment, except those the stutter rule still needs. In larger steps, so each frame moves rarely.</summary>
    internal void Forget(double before)
    {
        CountStutters();
        var old = Math.Min(Frames.FindIndex(frame => frame.Time >= before) is >= 0 and var index ? index : Frames.Count, _judged - FrameMetrics.StutterReach);
        if (old < 500) return;
        Frames.RemoveRange(0, old);
        _judged -= old;
    }

    /// <summary>Mean frame time of the latest second of frames, or null when none arrived in the last two seconds.</summary>
    internal double? RecentFrameTime(double now)
    {
        if (Frames.Count == 0 || Frames[^1].Time < now - 2) return null;
        double sum = 0;
        var count = 0;
        for (var index = Frames.Count - 1; index >= 0 && Frames[index].Time >= Frames[^1].Time - 1; index--, count++) sum += Frames[index].FrameTime;
        return sum / count;
    }
}

/// <summary>
/// Reads the PresentMon 2.6.1 CSV. Columns are found by name in the header and counted from the end of each row, because the first
/// one is the program name and may contain commas or be damaged by the encoding of the helper.
/// </summary>
internal sealed class FrameParser(int pid, long begin, long frequency)
{
    internal const int MostStreams = 16;
    private static readonly string[] Names =
        ["ProcessID", "SwapChainAddress", "PresentRuntime", "SyncInterval", "AllowsTearing", "PresentMode", "TimeInQPC", "MsBetweenPresents", "MsBetweenDisplayChange", "MsCPUBusy", "MsGPUBusy"];
    private int[]? _fromEnd;
    private readonly Range[] _fields = new Range[96];

    internal Dictionary<ulong, FrameStream> Streams { get; } = [];
    /// <summary>The header did not have the columns this version writes, so nothing can be read.</summary>
    internal bool UnknownFormat { get; private set; }
    internal int Unreadable { get; private set; }
    /// <summary>Frames of another process. The helper is asked for one process only, so this stays at zero.</summary>
    internal int Foreign { get; private set; }
    internal long? FirstFrame { get; private set; }
    /// <summary>Frame events Windows or PresentMon lost since the first row this parser saw. PresentMon refreshes the numbers once per second.</summary>
    internal long LostEvents { get; private set; }
    private static readonly string[] LossNames = ["EtwEventsLost", "EtwBuffersLost", "OverflowedPresents"];
    private int[] _losses = [];
    private long? _lostBefore;

    /// <summary>The image to show: the one with the most frames among those still drawn. A swap chain the game replaced does not hide the new one.</summary>
    internal FrameStream? Shown(double now)
    {
        FrameStream? shown = null;
        var fresh = false;
        foreach (var stream in Streams.Values)
        {
            var drawn = stream.Frames.Count > 0 && stream.Frames[^1].Time >= now - 2;
            if (shown is null || (drawn, stream.Live.Count).CompareTo((fresh, shown.Live.Count)) > 0) (shown, fresh) = (stream, drawn);
        }
        return shown;
    }

    /// <summary>For live numbers that go on for hours: keeps the latest seconds of each image and drops images that are no longer drawn.</summary>
    internal void Forget(double seconds)
    {
        if (Streams.Count == 0) return;
        var latest = Streams.Values.Max(stream => stream.Frames.Count > 0 ? stream.Frames[^1].Time : double.NegativeInfinity);
        foreach (var (swap, stream) in Streams)
        {
            if (stream.Frames.Count == 0 || stream.Frames[^1].Time < latest - 2 * seconds) Streams.Remove(swap);
            else stream.Forget(latest - seconds);
        }
    }

    /// <summary>The frame that was added, or null when the row was a header, unusable or from before the capture began.</summary>
    internal (FrameStream Stream, FrameSample Frame)? Read(ReadOnlySpan<byte> line)
    {
        if (line.IsEmpty || UnknownFormat) return null;
        if (_fromEnd is null) { ReadHeader(line); return null; }
        var count = 0;
        for (var rest = line.Length; ; )
        {
            var comma = line[..rest].LastIndexOf((byte)',');
            if (count == _fields.Length) break;
            _fields[count++] = (comma + 1)..rest;
            if (comma < 0) break;
            rest = comma;
        }
        if (_fromEnd[0] >= count || !Whole(line, 0, out var owner) || !Swap(line, 1, out var swap) || !Whole(line, 6, out var time)) { Unreadable++; return null; }
        if (owner != pid) { Foreign++; return null; }
        if (_losses.Length > 0)
        {
            long lost = 0;
            foreach (var column in _losses) if (Utf8Parser.TryParse(line[_fields[column]], out long value, out _)) lost += value;
            LostEvents = lost - (_lostBefore ??= lost);
        }
        if (time < begin) return null;
        if (!Streams.TryGetValue(swap, out var stream))
        {
            if (Streams.Count == MostStreams) { Unreadable++; return null; }
            Streams.Add(swap, stream = new(swap, Encoding.ASCII.GetString(Field(line, 2))));
        }
        var frame = Milliseconds(line, 7);
        var frames = stream.Frames;
        var place = frames.Count;
        var moment = (time - (FirstFrame ?? time)) / (double)frequency;
        while (place > 0 && frames[place - 1].Time >= moment) place--;
        // PresentMon writes frames that never reached the screen late, in groups and even backwards, and then computes their frame time
        // and that of their neighbours from the wrong frame. The moments of the Present calls are right, so the distance to the frame
        // before it decides. Only a frame time shorter than that distance is kept: it means that a frame in between is missing.
        var late = place < frames.Count;
        if (place > 0) frame = Math.Min(!late && frame > 0 ? frame : float.MaxValue, (float)(1000 * (moment - frames[place - 1].Time)));
        if (late && (place == 0 || frames[place].Time == moment)) frame = float.NaN;
        if (!(frame > 0) || !float.IsFinite(frame)) { stream.Invalid++; return null; }
        FirstFrame ??= time;
        var mode = Field(line, 5);
        if (!Ascii.Equals(mode, stream.PresentMode)) stream.PresentMode = Encoding.ASCII.GetString(mode);
        var sample = new FrameSample(moment, frame, Milliseconds(line, 8), late ? float.NaN : Milliseconds(line, 9), late ? float.NaN : Milliseconds(line, 10),
            (sbyte)(Whole(line, 3, out var interval) ? Math.Clamp(interval, 0, 100) : 0), Whole(line, 4, out var tearing) && tearing == 1);
        if (late)
        {
            var next = frames[place];
            stream.Live.Remove(next.FrameTime);
            frames[place] = next with { FrameTime = Math.Min(next.FrameTime, (float)(1000 * (next.Time - moment))), CpuBusy = float.NaN, GpuBusy = float.NaN };
            stream.Live.Add(frames[place].FrameTime);
        }
        frames.Insert(place, sample);
        stream.Live.Add(frame);
        return (stream, sample);
    }

    private void ReadHeader(ReadOnlySpan<byte> line)
    {
        var columns = Encoding.ASCII.GetString(line).Split(',');
        var positions = Names.Select(name => Array.IndexOf(columns, name)).ToArray();
        if (positions.Contains(-1) || columns.Length > _fields.Length) UnknownFormat = true;
        else _fromEnd = positions.Select(position => columns.Length - 1 - position).ToArray();
        _losses = [.. LossNames.Select(name => Array.IndexOf(columns, name)).Where(position => position >= 0).Select(position => columns.Length - 1 - position)];
    }

    private ReadOnlySpan<byte> Field(ReadOnlySpan<byte> line, int name) => line[_fields[_fromEnd![name]]];
    private bool Whole(ReadOnlySpan<byte> line, int name, out long value)
    {
        var field = Field(line, name);
        return Utf8Parser.TryParse(field, out value, out var used) && used == field.Length;
    }
    private bool Swap(ReadOnlySpan<byte> line, int name, out ulong value)
    {
        var field = Field(line, name);
        value = 0;
        return field.StartsWith("0x"u8) && ulong.TryParse(field[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }
    private float Milliseconds(ReadOnlySpan<byte> line, int name)
    {
        var field = Field(line, name);
        return Utf8Parser.TryParse(field, out double value, out var used) && used == field.Length ? (float)value : float.NaN;
    }
}

/// <summary>What the screen shows while a capture runs. Constant memory and constant work per frame; the final result is computed from every frame.</summary>
internal sealed class LiveFrames
{
    private const double BucketMs = 0.1;
    private readonly int[] _counts = new int[5000]; // 0.1 ms steps up to 500 ms; the last one holds everything longer.
    private readonly double[] _sums = new double[5000];

    internal int Count { get; private set; }
    internal double Milliseconds { get; private set; }

    internal void Add(float frameTime) => Change(frameTime, 1);
    internal void Remove(float frameTime) => Change(frameTime, -1);

    private void Change(float frameTime, int sign)
    {
        var bucket = Math.Min((int)(frameTime / BucketMs), _counts.Length - 1);
        Count += sign;
        Milliseconds += sign * frameTime;
        _counts[bucket] += sign;
        _sums[bucket] += sign * frameTime;
    }

    internal double? AverageFps => Count > 0 ? 1000 * Count / Milliseconds : null;

    internal double? LowOnePercent => Low(0.01);
    internal double? LowPointOnePercent => Low(0.001);

    // Read from the steps: exact for whole steps, within 0.1 ms for the one where the slowest share begins.
    private double? Low(double share)
    {
        if (FrameMetrics.TailCount(Count, share) is not { } total) return null;
        double sum = 0;
        var left = total;
        for (var bucket = _counts.Length - 1; left > 0; bucket--)
        {
            if (_counts[bucket] == 0) continue;
            var taken = Math.Min(left, _counts[bucket]);
            sum += _sums[bucket] / _counts[bucket] * taken;
            left -= taken;
        }
        return 1000 * total / sum;
    }
}

/// <summary>
/// The result of one stream. Every average comes from counts and times, never from averaging FPS values. The formulas are in
/// docs/GAMING-BOOST.md and every capture uses the same ones. Null means that the capture is too short for the value.
/// </summary>
internal sealed record FrameMetrics
{
    /// <summary>Raised when a formula changes, so results of different versions are not compared unnoticed.</summary>
    internal const int CurrentMethod = 1;
    private const int SmallestTail = 10;
    internal const int StutterReach = 30;

    public int Method { get; init; } = CurrentMethod;
    public int Frames { get; init; }
    /// <summary>Sum of the frame times, in seconds.</summary>
    public double Seconds { get; init; }
    public double AverageFps { get; init; }
    public double AverageFrameTime { get; init; }
    public double MedianFrameTime { get; init; }
    public double Percentile95 { get; init; }
    public double Percentile99 { get; init; }
    public double? Percentile999 { get; init; }
    public double? LowOnePercent { get; init; }
    public double? LowPointOnePercent { get; init; }
    /// <summary>Frames in the worst and in the best whole second. Null when the capture has no whole second.</summary>
    public double? MinimumFps { get; init; }
    public double? MaximumFps { get; init; }
    public double LongestFrame { get; init; }
    /// <summary>Mean change from one frame time to the next, in milliseconds.</summary>
    public double Pacing { get; init; }
    public int Stutters { get; init; }
    public double StuttersPerMinute { get; init; }
    /// <summary>Share of the time spent in stutter frames, from 0 to 100.</summary>
    public double StutterTime { get; init; }
    /// <summary>Frames per second that reached the screen, and how many never did.</summary>
    public double? DisplayedFps { get; init; }
    public int NotDisplayed { get; init; }
    public int Invalid { get; init; }
    /// <summary>Moments without data between two frames, and their length in seconds. They are not part of any value above.</summary>
    public int Gaps { get; init; }
    public double GapSeconds { get; init; }

    /// <summary>How many frames the slowest share has, or null when they are too few for a stable value.</summary>
    internal static int? TailCount(int frames, double share) => (int)Math.Ceiling(frames * share - 1e-9) is var tail && frames * share >= SmallestTail ? tail : null;

    internal static FrameMetrics? From(IReadOnlyList<FrameSample> frames, int invalid, CancellationToken cancellation = default)
    {
        if (frames.Count < 2) return null;
        var sorted = new float[frames.Count];
        double total = 0, change = 0, gapTime = 0, displayedTime = 0;
        int displayed = 0, gaps = 0;
        for (var index = 0; index < sorted.Length; index++)
        {
            var frame = frames[index];
            sorted[index] = frame.FrameTime;
            total += frame.FrameTime;
            if (frame.WasDisplayed) { displayed++; displayedTime += frame.DisplayedAfter; }
            if (index == 0) continue;
            change += Math.Abs(frame.FrameTime - frames[index - 1].FrameTime);
            if (Gap(frames[index - 1], frame) is { } gap) { gaps++; gapTime += gap; }
        }
        cancellation.ThrowIfCancellationRequested();
        Array.Sort(sorted);
        var (stutters, stutterTime) = Stutter(frames);
        cancellation.ThrowIfCancellationRequested();
        var windows = FramesPerSecond(frames);
        return new()
        {
            Frames = sorted.Length,
            Seconds = total / 1000,
            AverageFps = 1000 * sorted.Length / total,
            AverageFrameTime = total / sorted.Length,
            MedianFrameTime = Percentile(sorted, 0.5),
            Percentile95 = Percentile(sorted, 0.95),
            Percentile99 = Percentile(sorted, 0.99),
            Percentile999 = TailCount(sorted.Length, 0.001) is null ? null : Percentile(sorted, 0.999),
            LowOnePercent = Low(sorted, 0.01),
            LowPointOnePercent = Low(sorted, 0.001),
            MinimumFps = windows.Count > 0 ? windows.Min() : null,
            MaximumFps = windows.Count > 0 ? windows.Max() : null,
            LongestFrame = sorted[^1],
            Pacing = change / (sorted.Length - 1),
            Stutters = stutters.Count(item => item),
            StuttersPerMinute = stutters.Count(item => item) / (total / 60000),
            StutterTime = 100 * stutterTime / total,
            DisplayedFps = displayedTime > 0 ? 1000 * displayed / displayedTime : null,
            NotDisplayed = sorted.Length - displayed,
            Invalid = invalid,
            Gaps = gaps,
            GapSeconds = gapTime,
        };
    }

    /// <summary>Seconds without data between two frames: the time that passed and the frame time do not match. Null when they do.</summary>
    internal static double? Gap(FrameSample before, FrameSample after)
    {
        var missing = after.Time - before.Time - after.FrameTime / 1000d;
        return missing > Math.Max(0.05, after.FrameTime / 1000d) ? missing : null;
    }

    /// <summary>The value below which a share of the sorted frame times lies, with linear interpolation between neighbours.</summary>
    internal static double Percentile(ReadOnlySpan<float> sorted, double share)
    {
        var position = share * (sorted.Length - 1);
        var below = (int)position;
        return below + 1 < sorted.Length ? sorted[below] + (position - below) * (sorted[below + 1] - (double)sorted[below]) : sorted[below];
    }

    /// <summary>FPS of the slowest share: 1000 divided by the mean of the slowest frame times. This is not a percentile.</summary>
    internal static double? Low(ReadOnlySpan<float> sorted, double share)
    {
        if (TailCount(sorted.Length, share) is not { } tail) return null;
        double sum = 0;
        foreach (var time in sorted[^tail..]) sum += time;
        return 1000 * tail / sum;
    }

    /// <summary>
    /// A stutter lasts at least twice the median of the frames around it (30 before, 30 after), and 4 ms longer than it. Looking both
    /// ways keeps a lasting change of frame rate, such as a heavier scene, from counting as stutters.
    /// </summary>
    internal static (bool[] Frames, double Milliseconds) Stutter(IReadOnlyList<FrameSample> frames)
    {
        var found = new bool[frames.Count];
        double time = 0;
        var window = new List<float>(2 * StutterReach + 2); // sorted
        for (var next = 0; next < frames.Count; next++)
        {
            var added = frames[next].FrameTime;
            var place = window.BinarySearch(added);
            window.Insert(place < 0 ? ~place : place, added);
            if (window.Count > 2 * StutterReach + 1) window.RemoveAt(window.BinarySearch(frames[next - 2 * StutterReach - 1].FrameTime));
            if (window.Count <= 2 * StutterReach) continue;
            var (index, median) = (next - StutterReach, window[StutterReach]);
            var frame = frames[index].FrameTime;
            if (frame >= 2 * median && frame >= median + 4) { found[index] = true; time += frame; }
        }
        return (found, time);
    }

    /// <summary>Frames in each whole second between the first and the last frame. Seconds that touch a moment without data are left out.</summary>
    private static List<int> FramesPerSecond(IReadOnlyList<FrameSample> frames)
    {
        var start = frames[0].Time;
        var counts = new int[(int)(frames[^1].Time - start)];
        var broken = new bool[counts.Length];
        for (var index = 1; index < frames.Count; index++)
        {
            var second = (int)(frames[index].Time - start);
            if (second < counts.Length) counts[second]++;
            if (Gap(frames[index - 1], frames[index]) is null) continue;
            for (var missing = (int)(frames[index - 1].Time - start); missing <= second && missing < counts.Length; missing++) broken[missing] = true;
        }
        return [.. counts.Where((_, second) => !broken[second])];
    }

    /// <summary>How many frames took each length, in up to <paramref name="bins"/> equal steps; the last one also holds everything longer.</summary>
    internal static IReadOnlyList<DistributionBin> Distribution(IReadOnlyList<FrameSample> frames, FrameMetrics metrics, int bins = 40)
    {
        // The scale ends a little after the slowest 1%, so one long pause does not squeeze every other frame into the first step.
        var step = new[] { 0.25, 0.5, 1, 2, 2.5, 5, 10, 25, 50, 100 }.FirstOrDefault(size => size * bins >= metrics.Percentile99 * 1.25, 250);
        var counts = new int[bins];
        foreach (var frame in frames) counts[Math.Min((int)(frame.FrameTime / step), bins - 1)]++;
        var last = Array.FindLastIndex(counts, count => count > 0);
        return [.. counts.Take(last + 1).Select((count, index) => new DistributionBin(index * step, index == bins - 1 ? null : (index + 1) * step, count))];
    }
}

/// <summary>Frames that took from From to To milliseconds; To is null for the step that has no end.</summary>
internal sealed record DistributionBin(double From, double? To, int Frames);
