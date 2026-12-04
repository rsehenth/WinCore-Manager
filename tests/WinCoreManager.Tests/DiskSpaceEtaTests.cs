using WinCoreManager.Services.DiskSpace;

namespace WinCoreManager.Tests;

public sealed class DiskSpaceEtaTests
{
    [Fact]
    public void Waits_for_enough_work_and_rate_samples()
    {
        var eta = new DiskSpaceEta();
        Assert.Equal(DiskEtaState.Calculating, eta.At(Seconds(0)).State);
        eta.Observe(Seconds(0), new(0, 100));
        eta.Observe(Seconds(1), new(10, 100));
        Assert.Equal(DiskEtaState.Calculating, eta.At(Seconds(1)).State);
        eta.Observe(Seconds(2), new(20, 100));
        Assert.Equal(new DiskEta(DiskEtaState.Available, Seconds(8)), eta.At(Seconds(2)));
    }

    [Fact]
    public void Smooths_rate_changes_and_recovers_after_stalling()
    {
        var eta = new DiskSpaceEta();
        eta.Observe(Seconds(0), new(0, 200));
        eta.Observe(Seconds(1), new(10, 200));
        eta.Observe(Seconds(2), new(20, 200));
        eta.Observe(Seconds(3), new(40, 200));
        Assert.InRange(eta.At(Seconds(3)).Remaining.TotalSeconds, 9, 15);
        Assert.Equal(DiskEtaState.Available, eta.At(Seconds(4)).State);
        eta.Observe(Seconds(5), new(40, 200));
        Assert.Equal(DiskEtaState.Unavailable, eta.At(Seconds(6)).State);
        eta.Observe(Seconds(7), new(50, 200));
        Assert.Equal(DiskEtaState.Unavailable, eta.At(Seconds(7)).State);
        eta.Observe(Seconds(8), new(60, 200));
        eta.Observe(Seconds(9), new(70, 200));
        Assert.Equal(DiskEtaState.Available, eta.At(Seconds(9)).State);
    }

    [Fact]
    public void Discards_unstable_rates_and_a_changed_budget()
    {
        var eta = new DiskSpaceEta();
        eta.Observe(Seconds(0), new(0, 200));
        eta.Observe(Seconds(1), new(10, 200));
        eta.Observe(Seconds(2), new(20, 200));
        eta.Observe(Seconds(3), new(100, 200));
        Assert.Equal(DiskEtaState.Calculating, eta.At(Seconds(3)).State);
        eta.Observe(Seconds(4), new(180, 240));
        Assert.Equal(DiskEtaState.Calculating, eta.At(Seconds(4)).State);
        eta.Observe(Seconds(5), null);
        Assert.Equal(DiskEtaState.Unavailable, eta.At(Seconds(5)).State);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 100)]
    [InlineData(101, 100)]
    [InlineData(double.NaN, 100)]
    [InlineData(10, double.PositiveInfinity)]
    public void Invalid_work_never_produces_a_duration(double completed, double total)
    {
        var eta = new DiskSpaceEta();
        eta.Observe(Seconds(0), new(completed, total));
        eta.Observe(Seconds(2), new(completed, total));
        Assert.Equal(DiskEtaState.Unavailable, eta.At(Seconds(5)).State);
    }

    [Fact]
    public void Extreme_and_finished_work_never_display_invalid_or_zero_times()
    {
        var eta = new DiskSpaceEta();
        eta.Observe(Seconds(0), new(0, double.MaxValue));
        eta.Observe(Seconds(1), new(1, double.MaxValue));
        eta.Observe(Seconds(2), new(2, double.MaxValue));
        Assert.Equal(DiskEtaState.Unavailable, eta.At(Seconds(2)).State);

        var fresh = new DiskSpaceEta();
        fresh.Observe(Seconds(0), new(0, 201));
        fresh.Observe(Seconds(1), new(100, 201));
        fresh.Observe(Seconds(2), new(200, 201));
        Assert.Equal(Seconds(1), fresh.At(Seconds(2)).Remaining);
        fresh.Observe(Seconds(3), new(201, 201));
        Assert.Equal(DiskEtaState.Unavailable, fresh.At(Seconds(3)).State);
    }

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
}
