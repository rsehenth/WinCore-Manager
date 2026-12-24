using System.Globalization;
using System.Text;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.Tests;

/// <summary>Formulas, comparison and diagnosis on artificial samples with known results. Nothing here measures a real program.</summary>
public sealed class FrameMetricsTests
{
    internal const string Header = "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,TimeInQPC," +
        "MsBetweenSimulationStart,MsBetweenPresents,MsBetweenDisplayChange,MsInPresentAPI,MsRenderPresentLatency,MsUntilDisplayed,MsPCLatency,CPUStartQPC," +
        "MsBetweenAppStart,MsCPUBusy,MsCPUWait,MsGPULatency,MsGPUTime,MsGPUBusy,MsGPUWait,MsAnimationError,AnimationTime,MsFlipDelay";

    internal static string Line(int pid, long time, double frame, ulong swap = 0x10, string name = "game.exe", string displayed = "10.0", string cpu = "4.0", string gpu = "6.0") =>
        string.Create(CultureInfo.InvariantCulture, $"{name},{pid},0x{swap:X},DXGI,0,0,1,Hardware: Independent Flip,{time},NA,{frame},{displayed},0.1,5.0,12.0,NA,{time - 10},{frame},{cpu},0.1,1.0,7.0,{gpu},1.0,NA,NA,NA");

    private static List<FrameSample> Frames(params (int Count, float Ms)[] runs)
    {
        var frames = new List<FrameSample>();
        double time = 0;
        foreach (var (count, ms) in runs)
            for (var index = 0; index < count; index++) frames.Add(new(time += ms / 1000d, ms, ms, ms / 2, ms / 2, 0, false));
        return frames;
    }

    // ------------------------------------------------------------------ reading

    [Fact]
    public void Rows_are_read_by_name_and_only_for_the_measured_process()
    {
        var parser = new FrameParser(42, begin: 1000, frequency: 1000);
        (FrameStream Stream, FrameSample Frame)? Read(string line) => parser.Read(Encoding.UTF8.GetBytes(line));
        Assert.Null(Read(Header));
        Assert.Null(Read(Line(42, 999, 10))); // before the capture began
        Assert.Equal(0, Read(Line(42, 1000, 10))!.Value.Frame.Time);
        // The name of the program may have commas and any letters.
        Assert.Equal(new FrameSample(0.02, 20, float.NaN, 4, float.NaN, 0, true), Read(Line(42, 1020, 20, name: "Игра, часть 2, a.exe", displayed: "NA", gpu: "NA"))!.Value.Frame);
        Assert.Null(Read(Line(7, 1030, 10)));
        Assert.Null(Read(Line(42, 1030, 0, swap: 0x20))); // the first frame has nothing before it to measure from
        Assert.Null(Read("cut off,42"));
        Assert.NotNull(Read(Line(42, 1040, 10, swap: 0x20)));

        Assert.Equal([0x10ul, 0x20ul], parser.Streams.Keys.Order());
        Assert.Equal((2, 0, 1, 1, "Hardware: Independent Flip"), (parser.Streams[0x10].Frames.Count, parser.Streams[0x10].Invalid, parser.Streams[0x20].Frames.Count, parser.Streams[0x20].Invalid, parser.Streams[0x10].PresentMode));
        Assert.Equal((1, 1, false), (parser.Foreign, parser.Unreadable, parser.UnknownFormat));

        // A frame written after one that was presented later goes back to its place.
        Read(Line(42, 1060, 40));
        Read(Line(42, 1050, 0));
        Read(Line(42, 1040, 0));
        Read(Line(42, 1050, 0)); // twice the same moment
        Read(Line(42, 1070, 20)); // measured from 1050, before the frame of 1060 was known
        Read(Line(42, 1170, 10)); // a frame before this one never arrived
        var stream = parser.Streams[0x10];
        Assert.Equal([(0, 10), (0.02, 20), (0.04, 20), (0.05, 10), (0.06, 10), (0.07, 10), (0.17, 10)], stream.Frames.Select(frame => (frame.Time, Math.Round(frame.FrameTime, 3))));
        Assert.Equal((1, 7, 90), (stream.Invalid, stream.Live.Count, Math.Round(stream.Live.Milliseconds, 3)));
        Assert.Equal(1, FrameMetrics.From(stream.Frames, stream.Invalid)!.Gaps);
        Assert.Equal(90 / 7d, stream.RecentFrameTime(1)!.Value, 3);
        Assert.Null(stream.RecentFrameTime(3));

        parser = new(42, 0, 1000);
        Read("Application,ProcessID,Something");
        Assert.True(parser.UnknownFormat);
        Assert.Null(Read(Line(42, 1000, 10)));
    }

    [Fact]
    public void Live_numbers_follow_the_new_image_and_forget_old_frames()
    {
        var parser = new FrameParser(42, begin: 0, frequency: 1000);
        void Read(string line) => parser.Read(Encoding.UTF8.GetBytes(line));
        Read(Header + ",EtwEventsLost,EtwBuffersLost,OverflowedPresents");
        double now = 0;
        for (var time = 1; time <= 120_000; time += 10)
        {
            Read(Line(42, time, 10) + (time < 60_000 ? ",7,0,0" : ",9,1,0"));
            if (time % 1000 != 1) continue;
            now = parser.Streams[0x10].Frames[^1].Time;
            parser.Forget(5);
        }
        // Minutes of frames, seconds in memory, and the totals still count every frame.
        var stream = parser.Streams[0x10];
        Assert.InRange(stream.Frames.Count, 500, 1200);
        Assert.Equal((12_000, 100d, 0), (stream.Live.Count, Math.Round(stream.Live.AverageFps!.Value, 6), stream.Stutters));
        Assert.Equal(3, parser.LostEvents); // only what was lost after the first row

        // Alt+Tab or a new resolution: the game goes on in a new swap chain, which has far fewer frames than the old one.
        for (var time = 123_000; time <= 124_000; time += 10) Read(Line(42, time, 10, swap: 0x20) + ",9,1,0");
        Assert.Equal(0x20ul, parser.Shown(124)!.SwapChain);
        Assert.Equal(0x10ul, parser.Shown(now)!.SwapChain); // while both are drawn, the main image is the one with more frames
        for (var time = 124_010; time <= 131_000; time += 10) Read(Line(42, time, 10, swap: 0x20) + ",9,1,0");
        parser.Forget(5);
        Assert.Equal([0x20ul], parser.Streams.Keys);
    }

    [Fact]
    public void Stutters_counted_while_frames_are_forgotten_match_the_final_rule()
    {
        var frames = Frames([.. Enumerable.Range(0, 40).SelectMany(index => new[] { (97, 10f), (1, index % 2 == 0 ? 45f : 12f) })]);
        var stream = new FrameStream(1, "DXGI");
        foreach (var part in frames.Chunk(250))
        {
            stream.Frames.AddRange(part);
            stream.Forget(part[^1].Time - 2);
        }
        stream.Frames.AddRange(Enumerable.Repeat(frames[0], FrameMetrics.StutterReach));
        stream.CountStutters();
        Assert.True(stream.Frames.Count < 1000);
        Assert.Equal((20, 20), (FrameMetrics.Stutter(frames).Frames.Count(item => item), stream.Stutters));
    }

    [Fact]
    public void Lines_survive_any_split_of_the_stream()
    {
        var text = Encoding.UTF8.GetBytes("one\r\n#started\ntwo, ção\r\n" + new string('x', 70_000) + "\nthree\n");
        foreach (var size in new[] { 1, 3, 7, 4096, text.Length })
        {
            var seen = new List<string>();
            var rest = new MemoryStream();
            var lines = new FrameLines(line => { seen.Add(Encoding.UTF8.GetString(line)); return line.StartsWith("#"u8); }, bytes => rest.Write(bytes));
            foreach (var part in text.Chunk(size)) lines.Add(part);
            // The absurdly long line is dropped as a whole, unless it arrived in one piece.
            Assert.Equal(["one", "#started", "two, ção", "three"], seen.Where(line => line.Length < 70_000));
            Assert.StartsWith("one\r\ntwo, ção\r\n", Encoding.UTF8.GetString(rest.ToArray()));
            Assert.EndsWith("three\n", Encoding.UTF8.GetString(rest.ToArray()));
        }
    }

    // ------------------------------------------------------------------ formulas

    [Fact]
    public void Metrics_match_values_worked_out_by_hand()
    {
        // Ten times 99 frames of 10 ms and one of 50 ms: 1000 frames in 10.4 s.
        var frames = Frames([.. Enumerable.Range(0, 10).SelectMany(_ => new[] { (99, 10f), (1, 50f) })]);
        frames[5] = frames[5] with { DisplayedAfter = float.NaN };
        var metrics = FrameMetrics.From(frames, invalid: 3)!;
        Assert.Equal((1000, 3, 1, 0), (metrics.Frames, metrics.Invalid, metrics.NotDisplayed, metrics.Gaps));
        Assert.Equal(10.4, metrics.Seconds, 6);
        Assert.Equal(1000 / 10.4, metrics.AverageFps, 6); // the mean of instant FPS would be 99.2
        Assert.Equal(10.4, metrics.AverageFrameTime, 6);
        Assert.Equal(10, metrics.MedianFrameTime, 6);
        Assert.Equal(20, metrics.LowOnePercent!.Value, 6); // the slowest ten take 50 ms
        Assert.Equal(10.4, metrics.Percentile99, 6); // interpolated, and not the same thing as the 1% low
        Assert.Null(metrics.LowPointOnePercent);
        Assert.Null(metrics.Percentile999);
        Assert.Equal((50, 9), (metrics.LongestFrame, metrics.Stutters)); // the last one has no frames after it
        Assert.Equal(100d * 450 / 10400, metrics.StutterTime, 6);
        Assert.InRange(metrics.MinimumFps!.Value, 95, 97);
        Assert.Equal(1000, FrameMetrics.Distribution(frames, metrics).Sum(bin => bin.Frames));

        var live = new LiveFrames();
        foreach (var frame in frames) live.Add(frame.FrameTime);
        Assert.Equal(metrics.AverageFps, live.AverageFps!.Value, 6);
        Assert.Equal(metrics.LowOnePercent.Value, live.LowOnePercent!.Value, 6);
    }

    [Fact]
    public void Rare_frame_values_wait_for_enough_samples()
    {
        Assert.Null(FrameMetrics.From(Frames((1, 10f)), 0));
        Assert.Null(FrameMetrics.From(Frames((999, 10f)), 0)!.LowOnePercent);
        Assert.Null(FrameMetrics.From(Frames((9999, 10f)), 0)!.LowPointOnePercent);
        var enough = FrameMetrics.From(Frames((10_000, 10f)), 0)!;
        Assert.Equal((100, 100), (Math.Round(enough.LowOnePercent!.Value, 3), Math.Round(enough.LowPointOnePercent!.Value, 3)));
    }

    [Fact]
    public void Missing_data_is_recorded_and_a_lasting_change_is_not_a_stutter()
    {
        var frames = Frames((500, 10f), (500, 10f));
        for (var index = 500; index < 1000; index++) frames[index] = frames[index] with { Time = frames[index].Time + 3 };
        var metrics = FrameMetrics.From(frames, 0)!;
        Assert.Equal((1, 3d), (metrics.Gaps, Math.Round(metrics.GapSeconds, 3)));
        Assert.Equal(100, metrics.AverageFps, 3); // the hole is not counted as slow frames
        Assert.InRange(metrics.MinimumFps!.Value, 99, 101);

        // Half of the frame rate for good, as in a heavier scene.
        Assert.Equal(0, FrameMetrics.From(Frames((500, 10f), (500, 25f)), 0)!.Stutters);
        // One long pause is one slow frame, not a hole.
        var paused = FrameMetrics.From(Frames((500, 10f), (1, 800f), (500, 10f)), 0)!;
        Assert.Equal((0, 1, 800), (paused.Gaps, paused.Stutters, paused.LongestFrame));
    }

    // ------------------------------------------------------------------ comparison

    [Theory]
    [InlineData(nameof(ComparedMetric.AverageFps), new[] { 100d }, new[] { 110d }, nameof(ComparisonVerdict.ObservedImprovement))]
    [InlineData(nameof(ComparedMetric.AverageFps), new[] { 100d }, new[] { 101d }, nameof(ComparisonVerdict.Inconclusive))]
    [InlineData(nameof(ComparedMetric.Percentile99), new[] { 20d }, new[] { 30d }, nameof(ComparisonVerdict.ObservedRegression))] // more time per frame is worse
    [InlineData(nameof(ComparedMetric.Percentile99), new[] { 20d, 20.2, 19.9 }, new[] { 15d, 15.1, 15.2 }, nameof(ComparisonVerdict.Improvement))]
    [InlineData(nameof(ComparedMetric.AverageFps), new[] { 100d, 101, 99 }, new[] { 90d, 91, 89 }, nameof(ComparisonVerdict.Regression))]
    [InlineData(nameof(ComparedMetric.AverageFps), new[] { 100d, 120, 80 }, new[] { 110d, 130, 90 }, nameof(ComparisonVerdict.Inconclusive))] // varies more than it changes
    [InlineData(nameof(ComparedMetric.AverageFps), new[] { 100d, 100.2, 99.8 }, new[] { 100.3, 100.1, 100.2 }, nameof(ComparisonVerdict.NoRelevantChange))]
    [InlineData(nameof(ComparedMetric.StuttersPerMinute), new[] { 0d }, new[] { 6d }, nameof(ComparisonVerdict.ObservedRegression))]
    [InlineData(nameof(ComparedMetric.StuttersPerMinute), new[] { 0d }, new[] { 0.5 }, nameof(ComparisonVerdict.Inconclusive))]
    [InlineData(nameof(ComparedMetric.LowPointOnePercent), new[] { 60d }, new[] { double.NaN }, nameof(ComparisonVerdict.NotAvailable))]
    public void Verdict_follows_the_metric_and_the_variation(string metric, double[] before, double[] after, string expected)
    {
        var row = CaptureComparison.Row(Enum.Parse<ComparedMetric>(metric), [.. before.Select(value => (double?)value)], [.. after.Select(value => (double?)(double.IsNaN(value) ? null : value))]);
        Assert.Equal(expected, row.Verdict.ToString());
        if (before[0] == 0) Assert.Null(row.Percent); // no division by zero
    }

    [Fact]
    public void Comparison_lists_what_changed_and_what_nobody_informed()
    {
        var before = Capture(60);
        var after = Capture(30) with { Profile = "Quiet", UnhobbleX = nameof(GameState.Active), Conditions = new() { Scenario = "Benchmark" }, State = CaptureState.Interrupted };
        var result = CaptureComparison.Compare([before], [after]);
        Assert.Equal(["GamingBoost.Condition.Profile", "GamingBoost.Condition.UnhobbleX", "GamingBoost.Condition.Scenario"], result.Differences.Select(item => item.NameKey));
        Assert.Contains("GamingBoost.Condition.Resolution", result.MissingKeys);
        foreach (var warning in new[] { "Single", "Incomplete", "Duration" }) Assert.Contains("GamingBoost.Compare.Warning." + warning, result.WarningKeys);
        Assert.False(CaptureComparison.CanCompare([before], [before]));
        Assert.False(CaptureComparison.CanCompare([before], [after with { GameId = "other" }]));
        Assert.False(CaptureComparison.CanCompare([before], [after with { Metrics = null }]));
    }

    // ------------------------------------------------------------------ diagnosis

    private static CaptureRecord Capture(int seconds, Func<int, CaptureSecond>? second = null, float ms = 12.3f, double wave = 0) => new()
    {
        Id = Guid.NewGuid(), GameId = "game", Game = "Game", State = CaptureState.Completed, Environment = new() { GpuMemory = 8e9, RefreshRate = 144 },
        Metrics = FrameMetrics.From(Frames(((int)(seconds * 1000 / ms), ms)), 0),
        Seconds = [.. Enumerable.Range(0, seconds).Select(index => (second?.Invoke(index) ?? Second()) with { Second = index, Frames = (int)(1000 / ms), FrameTime = ms * (1 + wave * (index % 5)), LongestFrame = ms })],
    };

    private static CaptureSecond Second(double gpuShare = 85, double cpuShare = 60, int stutters = 0, SystemReading? system = null) =>
        new() { GpuShare = gpuShare, CpuShare = cpuShare, Stutters = stutters, System = system ?? Calm };

    private static readonly SystemReading Calm = new()
    {
        CpuLoad = 40, BusiestCore = 60, CpuClock = 4500, CpuTemperature = 60, GpuLoad = 80, GpuClock = 2500, GpuTemperature = 60, GpuMemoryUsed = 4e9,
        MemoryLoad = 50, MemoryAvailable = 16e9, MemoryLow = false, DiskActive = 2, GameFileRate = 0,
    };

    [Fact]
    public void Signals_that_agree_are_named_with_their_grade()
    {
        void Expect(FindingKind kind, FindingGrade grade, CaptureRecord capture)
        {
            var diagnosis = BottleneckAnalysis.Analyze(capture);
            Assert.Equal((kind, grade), (diagnosis.Findings[0].Kind, diagnosis.Findings[0].Grade));
            Assert.NotEmpty(diagnosis.Findings[0].Evidence);
        }
        Expect(FindingKind.GpuLimit, FindingGrade.Consistent, Capture(30, _ => Second(97, system: Calm with { GpuLoad = 98 })));
        Expect(FindingKind.CpuLimit, FindingGrade.Consistent, Capture(30, _ => Second(55, 97, system: Calm with { GameThread = 99 }), wave: 0.03));
        Expect(FindingKind.CpuLimit, FindingGrade.Indications, Capture(30, _ => Second(55, 97, system: Calm with { GameThread = 99 }))); // so steady that a limiter may be spinning
        Expect(FindingKind.CpuLimit, FindingGrade.Indications, Capture(30, _ => Second(55, 97, system: Calm with { BusiestCore = 99 }), wave: 0.03)); // of any program
        Expect(FindingKind.MemoryPressure, FindingGrade.Consistent, Capture(30, index => Second(stutters: index % 2, system: Calm with { MemoryLow = true, MemoryLoad = 97, MemoryAvailable = 4e8 })));
        Expect(FindingKind.VideoMemoryPressure, FindingGrade.Indications, Capture(30, index => Second(stutters: index % 2, system: Calm with { GpuMemoryUsed = 7.9e9 })));
        Expect(FindingKind.ThermalLimit, FindingGrade.Indications, Capture(60, index => Second(system: index < 30 ? Calm : Calm with { GpuTemperature = 88, GpuClock = 1900 })));
        Expect(FindingKind.StorageStutter, FindingGrade.Consistent, Capture(60, index => index % 5 == 0 ? Second(stutters: 2, system: Calm with { DiskActive = 95 }) : Second()));
        Expect(FindingKind.FrameRateCap, FindingGrade.Consistent, Capture(30, _ => Second(50), ms: 16.6667f) with { Conditions = new() { FpsLimit = 60 } });
        Expect(FindingKind.FrameRateCap, FindingGrade.Consistent, Capture(30, _ => Second(50), ms: 13.8889f) with { SyncInterval = 2 }); // every second refresh of 144 Hz
        Expect(FindingKind.FrameRateCap, FindingGrade.Indications, Capture(30, _ => Second(50), ms: 16.6667f));
    }

    [Fact]
    public void One_high_reading_is_never_a_bottleneck()
    {
        static FindingKind[] Kinds(CaptureRecord capture) => [.. BottleneckAnalysis.Analyze(capture).Findings.Select(finding => finding.Kind)];
        Assert.Equal([FindingKind.Inconclusive], Kinds(Capture(30, _ => Second(60, system: Calm with { GpuLoad = 99 })))); // another program may use the card
        Assert.Equal([FindingKind.Inconclusive], Kinds(Capture(30, _ => Second(60, 50, system: Calm with { CpuLoad = 100, BusiestCore = 100 }))));
        Assert.Equal([FindingKind.Inconclusive], Kinds(Capture(30, _ => Second(55, 97, system: Calm with { GameThread = 40, BusiestCore = 100 })))); // the full processor is not the game
        Assert.Equal([FindingKind.Inconclusive], Kinds(Capture(30, _ => Second(20, 30)))); // low use of the card alone does not accuse the processor
        Assert.Equal([FindingKind.Inconclusive], Kinds(Capture(30, _ => Second(system: Calm with { GpuMemoryUsed = 8e9 }))));
        Assert.Equal([FindingKind.Inconclusive], Kinds(Capture(30, _ => Second(system: Calm with { GpuTemperature = 92 }))));
        Assert.Equal([FindingKind.Inconclusive], Kinds(Capture(60, index => Second(stutters: index % 5 == 0 ? 1 : 0, system: Calm with { DiskActive = 95 })))); // busy all the time
        // A steady frame rate with a full card is not a cap.
        Assert.Equal([FindingKind.GpuLimit], Kinds(Capture(30, _ => Second(98), ms: 16.6667f)));
    }

    [Fact]
    public void Short_captures_and_missing_sensors_are_said()
    {
        // The hardware services repeat the nominal clock on many processors, which would hide every fall of the clock.
        var now = DateTimeOffset.Now;
        Assert.Null(SystemReading.From(new(now, 40, 3600, null, null, null, null, null, null), new(), now).CpuClock);

        var brief = BottleneckAnalysis.Analyze(Capture(10));
        Assert.Equal((FindingKind.Inconclusive, FindingGrade.InsufficientData), (brief.Findings[0].Kind, brief.Findings[0].Grade));

        var blind = BottleneckAnalysis.Analyze(Capture(30, _ => new()));
        Assert.Equal(FindingKind.Inconclusive, Assert.Single(blind.Findings).Kind);
        Assert.Equal([FindingKind.GpuLimit, FindingKind.CpuLimit, FindingKind.MemoryPressure, FindingKind.VideoMemoryPressure, FindingKind.ThermalLimit, FindingKind.StorageStutter], blind.NotAssessed);
        Assert.Contains("GamingBoost.Diagnosis.Caution.Sensors", blind.CautionKeys);
    }
}
