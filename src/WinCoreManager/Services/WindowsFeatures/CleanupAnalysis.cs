namespace WinCoreManager.Services.WindowsFeatures;

internal enum CleanupAnalysisPhase { Preparing, UserTemp, Resolving, Categories, Finalizing }

public sealed record CleanupAnalysisProgress(int Completed, int Total, string? FirstCategoryKey,
    string? SecondCategoryKey, long ElapsedSeconds, long? RemainingSeconds, bool IsCancelling, bool IsFinalizing,
    long FilesExamined = 0, long DirectoriesExamined = 0, long EligibleItems = 0, long IdentifiedBytes = 0)
{
    public bool ShowBar => !IsCancelling;
    public bool IsIndeterminate => Completed == 0 || Completed >= Total || IsFinalizing;
    public int Maximum => Math.Max(1, Total);
    public int Value => IsIndeterminate ? 0 : Completed;
}

// Workers publish batches. The visible view samples independently of enumeration.
internal sealed class CleanupAnalysis(TimeProvider clock, CleanupAnalysisTimings timings,
    Action<string, TimeSpan>? categoryMeasured = null)
{
    private readonly long _started = clock.GetTimestamp();
    private readonly object _sync = new();
    private readonly TimeSpan[] _durations = new TimeSpan[(int)CleanupAnalysisPhase.Finalizing + 1];
    private CleanupAnalysisPhase _phase;
    private TimeSpan _phaseStarted;
    private string? _first;
    private string? _second;
    private long _firstStarted, _secondStarted;
    private int _completed;
    private int _total;
    private bool _partial;
    private long _filesExamined;
    private long _directoriesExamined;
    private long _eligibleItems;
    private long _identifiedBytes;

    internal void AddWork(long files, long directories, long eligible, long bytes)
    {
        lock (_sync)
        {
            _filesExamined += files;
            _directoriesExamined += directories;
            _eligibleItems += eligible;
            _identifiedBytes += bytes;
        }
    }

    internal void SetTotal(int total)
    {
        lock (_sync) _total = total;
    }

    internal void Enter(CleanupAnalysisPhase phase)
    {
        lock (_sync)
        {
            var elapsed = clock.GetElapsedTime(_started);
            _durations[(int)_phase] = elapsed - _phaseStarted;
            _phaseStarted = elapsed;
            _phase = phase;
        }
    }

    internal void StartCategory(string nameKey)
    {
        lock (_sync)
        {
            if (_first is null) (_first, _firstStarted) = (nameKey, categoryMeasured is null ? 0 : clock.GetTimestamp());
            else (_second, _secondStarted) = (nameKey, categoryMeasured is null ? 0 : clock.GetTimestamp());
        }
    }

    internal void EndCategory(string nameKey, bool partial)
    {
        long started;
        lock (_sync)
        {
            started = _first == nameKey ? _firstStarted : _secondStarted;
            if (_first == nameKey) (_first, _second, _firstStarted) = (_second, null, _secondStarted);
            else _second = null;
            _partial |= partial;
            _completed++;
        }
        if (categoryMeasured is not null) categoryMeasured(nameKey, clock.GetElapsedTime(started));
    }

    internal CleanupAnalysisProgress Read(bool cancelling = false)
    {
        lock (_sync)
        {
            var elapsed = clock.GetElapsedTime(_started);
            return new(_completed, _total, _first, _second, (long)elapsed.TotalSeconds,
                cancelling || _partial || _total == 0 || elapsed < TimeSpan.FromSeconds(2)
                    ? null : timings.Estimate(_phase, elapsed - _phaseStarted),
                cancelling, _phase == CleanupAnalysisPhase.Finalizing, _filesExamined, _directoriesExamined, _eligibleItems, _identifiedBytes);
        }
    }

    internal bool Finish(bool partial)
    {
        var incomplete = partial || _partial;
        _durations[(int)_phase] = clock.GetElapsedTime(_started) - _phaseStarted;
        timings.Record(!incomplete && _total > 0 ? _durations : null);
        return incomplete;
    }
}

// Keep two successful runs in memory. Wall-clock phases account for the serial Temp scan
// and parallel category work without treating categories or individual files as equal units.
internal sealed class CleanupAnalysisTimings
{
    private TimeSpan[]? _previous;
    private TimeSpan[]? _latest;

    internal void Record(TimeSpan[]? durations)
    {
        _previous = durations is null ? null : _latest;
        _latest = durations;
    }

    internal long? Estimate(CleanupAnalysisPhase phase, TimeSpan spent)
    {
        if (_previous is null || _latest is null) return null;
        double remaining = 0;
        for (var index = (int)phase; index < _latest.Length; index++)
        {
            var first = _previous[index].TotalSeconds;
            var second = _latest[index].TotalSeconds;
            var mean = (first + second) / 2;
            if (Math.Abs(first - second) > Math.Max(0.5, mean * 0.35)) return null;
            remaining += mean;
            if (index == (int)phase && spent.TotalSeconds >= mean) return null;
        }
        remaining -= spent.TotalSeconds;
        return remaining > 0 ? (long)Math.Ceiling(remaining / 5) * 5 : null;
    }
}
