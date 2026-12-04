namespace WinCoreManager.Services.DiskSpace;

internal readonly record struct DiskEtaWork(double Completed, double Total);

internal enum DiskEtaState { Calculating, Unavailable, Available }

internal readonly record struct DiskEta(DiskEtaState State, TimeSpan Remaining = default);

internal sealed class DiskSpaceEta
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan InitialPeriod = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(3);
    private DiskEtaWork? sample;
    private TimeSpan sampleAt;
    private TimeSpan observedAt;
    private double previousRate;
    private double smoothedRate;
    private bool drained;

    public void Observe(TimeSpan elapsed, DiskEtaWork? work)
    {
        if (elapsed < observedAt)
            return;

        observedAt = elapsed;
        if (work is not { Completed: >= 0, Total: > 0 } current
            || !double.IsFinite(current.Total) || current.Completed > current.Total)
        {
            Baseline(elapsed, null);
            drained = false;
            return;
        }

        drained = current.Completed == current.Total;
        if (drained || sample is not { } prior || current.Total != prior.Total
            || current.Completed < prior.Completed || elapsed - sampleAt >= StaleAfter)
        {
            Baseline(elapsed, current);
            return;
        }

        var interval = elapsed - sampleAt;
        if (interval < SampleInterval || current.Completed == prior.Completed)
            return;

        var rate = (current.Completed - prior.Completed) / interval.TotalSeconds;
        var consistent = previousRate > 0 && rate / previousRate is >= 0.25 and <= 4;
        smoothedRate = consistent
            ? (smoothedRate > 0 ? smoothedRate : previousRate) * 0.7 + rate * 0.3
            : 0;
        previousRate = rate;
        sample = current;
        sampleAt = elapsed;
    }

    public DiskEta At(TimeSpan elapsed)
    {
        if (drained || sample.HasValue && elapsed - sampleAt >= StaleAfter)
            return new(DiskEtaState.Unavailable);

        if (smoothedRate <= 0 || sample is not { } current)
            return new(elapsed < InitialPeriod ? DiskEtaState.Calculating : DiskEtaState.Unavailable);

        var seconds = Math.Ceiling((current.Total - current.Completed) / smoothedRate);
        if (!double.IsFinite(seconds) || seconds <= 0 || seconds >= TimeSpan.MaxValue.TotalSeconds)
            return new(DiskEtaState.Unavailable);

        return new(DiskEtaState.Available, TimeSpan.FromSeconds(seconds));
    }

    private void Baseline(TimeSpan elapsed, DiskEtaWork? work)
    {
        sample = work;
        sampleAt = elapsed;
        previousRate = smoothedRate = 0;
    }
}
