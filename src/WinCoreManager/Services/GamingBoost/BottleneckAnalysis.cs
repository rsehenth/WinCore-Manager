namespace WinCoreManager.Services.GamingBoost;

internal enum FindingKind { GpuLimit, CpuLimit, MemoryPressure, VideoMemoryPressure, ThermalLimit, StorageStutter, FrameRateCap, Inconclusive }
/// <summary>How much the signals agree. There is no percentage, because none could be justified.</summary>
internal enum FindingGrade { Consistent, Indications, InsufficientData }

/// <summary>One measured fact, as a text key and its numbers. The page and the report write it in the display language.</summary>
internal sealed record Evidence(string Key, params double[] Values);
internal sealed record Finding(FindingKind Kind, FindingGrade Grade, IReadOnlyList<Evidence> Evidence, int FromSecond, int ToSecond);
/// <summary>NotAssessed: what could not be looked at because a sensor or a value was missing.</summary>
internal sealed record Diagnosis(IReadOnlyList<Finding> Findings, IReadOnlyList<FindingKind> NotAssessed, IReadOnlyList<string> CautionKeys);

/// <summary>
/// Looks for what may have limited a capture. Every conclusion needs signals that agree over most of the capture; a single high
/// reading is never enough. The rules and limits are in docs/GAMING-BOOST.md.
/// </summary>
internal static class BottleneckAnalysis
{
    internal const int FewestSeconds = 20;
    internal const int FewestFrames = 1000;
    private const double Most = 0.7;
    private static readonly double[] CommonLimits = [24, 30, 40, 45, 48, 50, 60, 72, 75, 90, 100, 120, 144, 160, 165, 170, 175, 180, 200, 240, 280, 300, 360, 480];

    internal static Diagnosis Analyze(CaptureRecord capture)
    {
        var seconds = capture.Seconds.Where(second => second.Frames > 0 && second.FrameTime > 0).ToArray();
        // The first and the last second are usually incomplete.
        if (seconds.Length > 2) seconds = seconds[1..^1];
        if (capture.Metrics is not { } metrics || seconds.Length < FewestSeconds || metrics.Frames < FewestFrames)
            return new([new(FindingKind.Inconclusive, FindingGrade.InsufficientData, [new("Short", capture.Metrics?.Seconds ?? 0, capture.Metrics?.Frames ?? 0, FewestSeconds, FewestFrames)], 0, seconds.LastOrDefault()?.Second ?? 0)],
                [], []);

        var found = new List<Finding>();
        var skipped = new List<FindingKind>();
        void Add(FindingKind kind, Finding? finding, bool assessed)
        {
            if (finding is not null) found.Add(finding);
            else if (!assessed) skipped.Add(kind);
        }
        var fps = 1000 / metrics.MedianFrameTime;
        var steady = seconds.Where(second => Math.Abs(1000 / second.FrameTime!.Value - fps) <= 0.03 * fps).ToArray();
        var cap = Cap(capture, fps, steady, seconds);
        Add(FindingKind.FrameRateCap, cap, true);
        Add(FindingKind.GpuLimit, Gpu(seconds, cap is not null), Has(seconds, second => second.GpuShare));
        Add(FindingKind.CpuLimit, Cpu(seconds, cap is not null, steady.Length >= 0.9 * seconds.Length), Has(seconds, second => second.GpuShare) && Has(seconds, Processor));
        Add(FindingKind.MemoryPressure, Memory(seconds), seconds.Any(second => second.System is { MemoryLow: not null } or { MemoryAvailable: not null }));
        Add(FindingKind.VideoMemoryPressure, VideoMemory(seconds, capture.Environment.GpuMemory), capture.Environment.GpuMemory > 0 && Has(seconds, second => second.System?.GpuMemoryUsed));
        Add(FindingKind.ThermalLimit, Thermal(seconds), Has(seconds, second => second.System?.GpuTemperature) && Has(seconds, second => second.System?.GpuClock) ||
            Has(seconds, second => second.System?.CpuTemperature) && Has(seconds, second => second.System?.CpuClock));
        Add(FindingKind.StorageStutter, Storage(seconds), Has(seconds, second => second.System?.DiskActive));
        if (found.Count == 0) found.Add(new(FindingKind.Inconclusive, FindingGrade.InsufficientData, Overview(seconds), seconds[0].Second, seconds[^1].Second));

        var cautions = new List<string>();
        var rates = seconds.Select(second => (double)second.Frames).Order().ToArray();
        if (rates[(int)(0.95 * (rates.Length - 1))] > 2 * Math.Max(1, rates[(int)(0.05 * (rates.Length - 1))])) cautions.Add("GamingBoost.Diagnosis.Caution.Scenes");
        if (capture.State != CaptureState.Completed) cautions.Add("GamingBoost.Diagnosis.Caution.Incomplete");
        if (capture.OtherStreams > 0) cautions.Add("GamingBoost.Diagnosis.Caution.Streams");
        if (skipped.Count > 0) cautions.Add("GamingBoost.Diagnosis.Caution.Sensors");
        return new([.. found.OrderBy(finding => finding.Grade)], skipped, cautions);
    }

    // A frame rate that a limiter holds is steady in every second and leaves the graphics card idle for part of each frame.
    private static Finding? Cap(CaptureRecord capture, double fps, CaptureSecond[] steady, CaptureSecond[] seconds)
    {
        bool Near(double limit) => Math.Abs(fps - limit) <= Math.Max(0.6, limit * 0.015);
        if (steady.Length < Most * seconds.Length) return null;
        if (Median(seconds, second => second.GpuShare) is > 90) return null;
        var evidence = new List<Evidence> { new("Steady", fps, Share(steady, seconds)) };
        if (Median(seconds, second => second.GpuShare) is { } share) evidence.Add(new("GpuShare", share));
        if (capture.Conditions.FpsLimit is { } limit && Near(limit)) return Found(FindingGrade.Consistent, new("InformedLimit", limit));
        // Vertical sync shows a frame every refresh, every second refresh, and so on.
        if (capture.SyncInterval > 0 && capture.Environment.RefreshRate is { } refresh &&
            Enumerable.Range(1, 4).Select(step => refresh / step).FirstOrDefault(Near) is > 0 and var synchronized) return Found(FindingGrade.Consistent, new("VSync", synchronized, refresh));
        if (CommonLimits.Append(capture.Environment.RefreshRate ?? 0).FirstOrDefault(Near) is > 0 and var common) return Found(FindingGrade.Indications, new("CommonLimit", common));
        return null;

        Finding Found(FindingGrade grade, Evidence reason) => new(FindingKind.FrameRateCap, grade, [.. evidence, reason], steady[0].Second, steady[^1].Second);
    }

    private static Finding? Gpu(CaptureSecond[] seconds, bool capped)
    {
        // The share says that the card worked on this game for the whole frame. The load alone would include every other program.
        var busy = seconds.Where(second => second.GpuShare >= 90).ToArray();
        if (capped || busy.Length < Most * seconds.Length) return null;
        var load = Median(busy, second => second.System?.GpuLoad);
        var evidence = new List<Evidence> { new("GpuShare", Median(busy, second => second.GpuShare)!.Value), new("Interval", Share(busy, seconds)) };
        if (load is { } value) evidence.Add(new("GpuLoad", value));
        if (Median(busy, second => second.System?.BusiestCore) is { } core) evidence.Add(new("BusiestCore", core));
        return new(FindingKind.GpuLimit, load >= 85 ? FindingGrade.Consistent : FindingGrade.Indications, evidence, busy[0].Second, busy[^1].Second);
    }

    /// <summary>The busiest thread of the game says it best. Where Windows does not tell, the busiest processor has to do, whatever keeps it busy.</summary>
    private static double? Processor(CaptureSecond second) => second.System?.GameThread ?? second.System?.BusiestCore;

    private static Finding? Cpu(CaptureSecond[] seconds, bool capped, bool steady)
    {
        // A card that waits is not enough: the game has to be preparing frames nonstop and one of its threads has to fill a processor.
        var waiting = seconds.Where(second => second.GpuShare < 80 && second.CpuShare >= 85 && Processor(second) >= 85).ToArray();
        if (capped || waiting.Length < Most * seconds.Length) return null;
        var thread = Median(waiting, second => second.System?.GameThread);
        var evidence = new List<Evidence> { new("GpuShare", Median(waiting, second => second.GpuShare)!.Value), new("CpuShare", Median(waiting, second => second.CpuShare)!.Value) };
        if (thread is { } busy) evidence.Add(new("GameThread", busy));
        if (Median(waiting, second => second.System?.BusiestCore) is { } core) evidence.Add(new("BusiestCore", core));
        evidence.Add(new("Interval", Share(waiting, seconds)));
        if (Median(waiting, second => second.System?.CpuLoad) is { } load) evidence.Add(new("CpuLoad", load));
        // A limiter that waits in a loop keeps a thread just as busy. It gives itself away by a frame rate that never moves.
        return new(FindingKind.CpuLimit, thread >= 95 && !steady ? FindingGrade.Consistent : FindingGrade.Indications, evidence, waiting[0].Second, waiting[^1].Second);
    }

    private static Finding? Memory(CaptureSecond[] seconds)
    {
        var low = seconds.Where(second => second.System?.MemoryLow == true).ToArray();
        var tight = seconds.Where(second => second.System is { MemoryLoad: >= 93, MemoryAvailable: < 1.5 * 1024 * 1024 * 1024 }).ToArray();
        var pressed = low.Length > 0 ? low : tight;
        if (pressed.Length < 0.2 * seconds.Length) return null;
        var evidence = new List<Evidence> { low.Length > 0 ? new("WindowsLowMemory", Share(low, seconds)) : new("Interval", Share(tight, seconds)) };
        if (Median(pressed, second => second.System?.MemoryLoad) is { } load) evidence.Add(new("MemoryLoad", load));
        if (Median(pressed, second => second.System?.MemoryAvailable) is { } available) evidence.Add(new("MemoryAvailable", available));
        var stutters = pressed.Sum(second => second.Stutters);
        if (stutters > 0) evidence.Add(new("StuttersThen", stutters));
        return new(FindingKind.MemoryPressure, low.Length > 0 && stutters >= 5 ? FindingGrade.Consistent : FindingGrade.Indications, evidence, pressed[0].Second, pressed[^1].Second);
    }

    // Full video memory is normal: games keep there whatever fits. Without the traffic between both memories, a shortage stays an indication.
    private static Finding? VideoMemory(CaptureSecond[] seconds, double? total)
    {
        if (total is not > 0) return null;
        var full = seconds.Where(second => second.System?.GpuMemoryUsed >= 0.95 * total).ToArray();
        var stutters = full.Sum(second => second.Stutters);
        if (full.Length < 0.3 * seconds.Length || stutters < 5) return null;
        return new(FindingKind.VideoMemoryPressure, FindingGrade.Indications,
            [new("VideoMemory", Median(full, second => second.System?.GpuMemoryUsed)!.Value, total.Value), new("Interval", Share(full, seconds)), new("StuttersThen", stutters)], full[0].Second, full[^1].Second);
    }

    // Heat only counts together with a clock that falls while the load stays. The sensors do not say why a clock fell, so this never goes beyond indications.
    private static Finding? Thermal(CaptureSecond[] seconds)
    {
        return Part("Gpu", 83, second => second.System?.GpuTemperature, second => second.System?.GpuClock, second => second.System?.GpuLoad) ??
            Part("Cpu", 95, second => second.System?.CpuTemperature, second => second.System?.CpuClock, second => second.System?.BusiestCore);

        Finding? Part(string part, double hot, Func<CaptureSecond, double?> temperature, Func<CaptureSecond, double?> clock, Func<CaptureSecond, double?> load)
        {
            var loaded = seconds.Where(second => temperature(second) is not null && clock(second) > 0 && load(second) >= 80).ToArray();
            if (loaded.Length < FewestSeconds) return null;
            var reference = loaded.Select(second => clock(second)!.Value).Order().ToArray()[(int)(0.9 * (loaded.Length - 1))];
            var slowed = loaded.Where(second => temperature(second) >= hot && clock(second) <= 0.9 * reference).ToArray();
            if (slowed.Length < Math.Max(5, 0.2 * loaded.Length)) return null;
            return new(FindingKind.ThermalLimit, FindingGrade.Indications,
                [new(part + "Hot", Median(slowed, temperature)!.Value), new(part + "Slowed", reference, Median(slowed, clock)!.Value), new("Interval", Share(slowed, seconds))], slowed[0].Second, slowed[^1].Second);
        }
    }

    private static Finding? Storage(CaptureSecond[] seconds)
    {
        var known = seconds.Where(second => second.System?.DiskActive is not null).ToArray();
        var stuttered = known.Where(second => second.Stutters > 0).ToArray();
        var calm = known.Length - stuttered.Length;
        if (stuttered.Length < 5 || calm < 10) return null;
        static bool Busy(CaptureSecond second) => second.System!.DiskActive >= 70 || second.System.GameFileRate >= 50 * 1024 * 1024;
        var together = stuttered.Where(Busy).ToArray();
        var share = 100d * together.Length / stuttered.Length;
        var otherwise = 100d * known.Count(second => second.Stutters == 0 && Busy(second)) / calm;
        if (share < 50 || share < 2 * otherwise) return null;
        return new(FindingKind.StorageStutter, stuttered.Length >= 10 && share >= 70 && share >= 3 * otherwise ? FindingGrade.Consistent : FindingGrade.Indications,
            [new("StorageTogether", share, otherwise), new("StutterSeconds", stuttered.Length), new("DiskActive", Median(together, second => second.System!.DiskActive)!.Value)], together[0].Second, together[^1].Second);
    }

    private static IReadOnlyList<Evidence> Overview(CaptureSecond[] seconds)
    {
        var evidence = new List<Evidence>();
        if (Median(seconds, second => second.GpuShare) is { } gpu) evidence.Add(new("GpuShare", gpu));
        if (Median(seconds, second => second.CpuShare) is { } cpu) evidence.Add(new("CpuShare", cpu));
        if (Median(seconds, second => second.System?.GameThread) is { } thread) evidence.Add(new("GameThread", thread));
        if (Median(seconds, second => second.System?.BusiestCore) is { } core) evidence.Add(new("BusiestCore", core));
        return evidence;
    }

    private static bool Has(CaptureSecond[] seconds, Func<CaptureSecond, double?> read) => seconds.Count(second => read(second) is not null) >= Most * seconds.Length;

    private static double Share(CaptureSecond[] part, CaptureSecond[] all) => 100d * part.Length / all.Length;

    private static double? Median(CaptureSecond[] seconds, Func<CaptureSecond, double?> read)
    {
        var values = seconds.Select(read).OfType<double>().Order().ToArray();
        return values.Length == 0 ? null : (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
    }
}
