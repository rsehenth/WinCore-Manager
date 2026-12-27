using WinCoreManager.Services.Tools;

namespace WinCoreManager.Tests;

/// <summary>The computer of these tests is invented: nothing here reaches the power functions of Windows.</summary>
public sealed class PowerScheduleTests
{
    [Fact]
    public async Task It_warns_before_acting_runs_once_and_lets_the_computer_sleep_again()
    {
        var pc = new FakePower();
        var plan = new PowerSchedule(pc, () => false);
        Assert.True(plan.Start(PowerAction.ShutDown, TimeSpan.FromMinutes(5)));
        Assert.False(plan.Start(PowerAction.Lock, TimeSpan.FromMinutes(5)));
        Assert.True(pc.Awake);
        await Pass(plan, pc, 239);
        Assert.Equal(PowerStage.Waiting, plan.Stage);
        await Pass(plan, pc, 1);
        Assert.Equal((PowerStage.Warning, 60), (plan.Stage, (int)plan.Remaining.TotalSeconds));
        await Pass(plan, pc, 59);
        Assert.Empty(pc.Ran);
        await Pass(plan, pc, 1);
        Assert.Equal([PowerAction.ShutDown], pc.Ran);
        Assert.Equal((PowerStage.Idle, PowerEnd.Requested, false), (plan.Stage, plan.End, pc.Awake));
        await Pass(plan, pc, 10);
        Assert.Single(pc.Ran);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(270)]
    public async Task Cancelling_before_or_during_the_warning_runs_nothing(int seconds)
    {
        var pc = new FakePower();
        var plan = new PowerSchedule(pc, () => false);
        plan.Start(PowerAction.Restart, TimeSpan.FromMinutes(5));
        await Pass(plan, pc, seconds);
        plan.Cancel();
        await Pass(plan, pc, 600);
        Assert.Empty(pc.Ran);
        Assert.Equal((PowerEnd.Cancelled, false), (plan.End, pc.Awake));
    }

    [Fact]
    public async Task What_the_computer_slept_through_is_never_run_late()
    {
        foreach (var warned in new[] { false, true })
        {
            var pc = new FakePower();
            var plan = new PowerSchedule(pc, () => false);
            plan.Start(PowerAction.ShutDown, TimeSpan.FromMinutes(5));
            await Pass(plan, pc, warned ? 250 : 10);
            pc.Sleep(TimeSpan.FromHours(3));
            await plan.Tick();
            Assert.Empty(pc.Ran);
            Assert.Equal(PowerEnd.Missed, plan.End);
        }
    }

    [Fact]
    public async Task A_change_of_the_clock_moves_a_time_of_day_and_not_a_duration()
    {
        var pc = new FakePower();
        var duration = new PowerSchedule(pc, () => false);
        duration.Start(PowerAction.Lock, TimeSpan.FromMinutes(10));
        pc.UtcNow += TimeSpan.FromHours(5);
        await duration.Tick();
        Assert.Equal((PowerStage.Waiting, 10), (duration.Stage, (int)duration.Remaining.TotalMinutes));

        // 12:00 UTC in the fixture.
        var time = new PowerSchedule(pc, () => false);
        pc.UtcNow = FakePower.Noon;
        Assert.True(time.Start(PowerAction.Lock, new TimeOnly(13, 0)));
        pc.UtcNow -= TimeSpan.FromHours(1);
        await time.Tick();
        Assert.Equal(120, (int)time.Remaining.TotalMinutes);
        pc.UtcNow += TimeSpan.FromHours(4);
        await time.Tick();
        Assert.Equal(PowerEnd.Missed, time.End);
        Assert.Empty(pc.Ran);
    }

    [Fact]
    public async Task An_operation_in_progress_holds_the_action_which_warns_again_afterwards()
    {
        var pc = new FakePower();
        var busy = true;
        var plan = new PowerSchedule(pc, () => busy);
        plan.Start(PowerAction.ShutDown, TimeSpan.FromMinutes(1));
        await Pass(plan, pc, 60);
        Assert.Equal(PowerStage.Postponed, plan.Stage);
        await Pass(plan, pc, 300);
        busy = false;
        await Pass(plan, pc, 1);
        Assert.Equal((PowerStage.Warning, 60), (plan.Stage, (int)plan.Remaining.TotalSeconds));
        Assert.Empty(pc.Ran);

        busy = true;
        await Pass(plan, pc, 60);
        await Pass(plan, pc, (int)PowerSchedule.LongestPostponement.TotalSeconds);
        Assert.Equal(PowerEnd.StillBusy, plan.End);
        Assert.Empty(pc.Ran);

        // Locking interrupts nothing, so it does not wait.
        plan.Start(PowerAction.Lock, TimeSpan.FromMinutes(1));
        await Pass(plan, pc, 60);
        Assert.Equal([PowerAction.Lock], pc.Ran);
    }

    [Fact]
    public async Task Only_what_the_computer_can_do_is_accepted_and_a_refusal_of_windows_is_kept()
    {
        var pc = new FakePower { Unsupported = PowerAction.Sleep, Answer = 5 };
        var plan = new PowerSchedule(pc, () => false);
        Assert.False(plan.Start(PowerAction.Sleep, TimeSpan.FromMinutes(5)));
        Assert.False(plan.Start(PowerAction.ShutDown, TimeSpan.FromSeconds(59)));
        Assert.False(plan.Start(PowerAction.ShutDown, TimeSpan.FromHours(25)));
        Assert.False(pc.Awake);
        plan.Start(PowerAction.SignOut, TimeSpan.FromMinutes(1));
        await Pass(plan, pc, 60);
        Assert.Equal((PowerEnd.Failed, 5, false), (plan.End, plan.Error, pc.Awake));
    }

    [Fact]
    public void A_time_of_day_is_the_next_one_that_exists()
    {
        // The clock goes from 02:00 to 03:00 on March 8 and from 02:00 to 01:00 on November 1.
        var zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(-5), "", "", "", [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1, 2, 0, 0), 3, 8), TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1, 2, 0, 0), 11, 1))]);
        DateTimeOffset Utc(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, TimeSpan.Zero);
        Assert.Equal(Utc(6, 11, 3), PowerSchedule.Next(new(23, 0), Utc(6, 10, 12), zone));
        Assert.Equal(Utc(6, 11, 11, 30), PowerSchedule.Next(new(7, 30), Utc(6, 10, 12), zone));
        Assert.Null(PowerSchedule.Next(new(2, 30), Utc(3, 8, 5), zone));
        Assert.Equal(Utc(11, 1, 5, 30), PowerSchedule.Next(new(1, 30), Utc(11, 1, 5), zone));
        Assert.Equal(Utc(11, 1, 6, 30), PowerSchedule.Next(new(1, 30), Utc(11, 1, 6), zone));
    }

    [Fact]
    public void Windows_is_never_asked_to_force_programs_to_close()
    {
        const uint force = 0x4 | 0x10; // EWX_FORCE and EWX_FORCEIFHUNG
        Assert.All(Enum.GetValues<PowerAction>(), action => Assert.Equal(0u, WindowsPowerSystem.ExitFlags(action) & force));
    }

    private static async Task Pass(PowerSchedule plan, FakePower pc, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            pc.Sleep(TimeSpan.FromSeconds(1));
            await plan.Tick();
        }
    }
}

internal sealed class FakePower : IPowerSystem
{
    internal static readonly DateTimeOffset Noon = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
    public DateTimeOffset UtcNow { get; set; } = Noon;
    public long Ticks { get; private set; } = 1000;
    public TimeZoneInfo Zone => TimeZoneInfo.Utc;
    internal PowerAction? Unsupported { get; init; }
    internal int Answer { get; init; }
    internal bool Awake { get; private set; }
    internal List<PowerAction> Ran { get; } = [];

    internal void Sleep(TimeSpan time) { Ticks += (long)time.TotalMilliseconds; UtcNow += time; }
    public PowerSupport Support(PowerAction action) => action == Unsupported ? PowerSupport.NotSupported : PowerSupport.Available;
    public int Run(PowerAction action) { Ran.Add(action); return Answer; }
    public void KeepAwake(bool on) => Awake = on;
}
