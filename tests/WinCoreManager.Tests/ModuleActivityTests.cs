using System.Windows;
using WinCoreManager.Components;
using WinCoreManager.Helpers;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>Estado compartilhado dos indicadores 3D: transições reais, cancelamento e suspensão de movimento.</summary>
public sealed class ModuleActivityTests
{
    [Fact]
    public void Tracker_keeps_cancelled_runs_out_of_completed()
    {
        var tracker = new ModuleActivityTracker(ModuleIcon.Cleanup);
        Assert.Equal(ModuleActivity.Idle, tracker.Value);

        tracker.Begin();
        Assert.Equal(ModuleActivity.Working, tracker.Value);
        tracker.Wait();
        Assert.Equal(ModuleActivity.Waiting, tracker.Value);
        tracker.Begin();
        tracker.End(completed: false);
        Assert.Equal(ModuleActivity.Stopped, tracker.Value);
        tracker.Begin();
        tracker.End(completed: true);
        Assert.Equal(ModuleActivity.Completed, tracker.Value);
    }

    [Fact]
    public void Run_state_ends_as_stopped_when_cancelled_and_restarts_cleanly()
    {
        var run = new ModuleActivityRun(ModuleIcon.Network);
        run.Sync(running: true);
        run.RequestCancel();
        Assert.Equal(ModuleActivity.Working, run.Tracker.Value);
        run.Sync(running: false);
        Assert.Equal(ModuleActivity.Stopped, run.Tracker.Value);

        run.Sync(running: true);
        Assert.Equal(ModuleActivity.Working, run.Tracker.Value);
        run.Sync(running: false);
        Assert.Equal(ModuleActivity.Completed, run.Tracker.Value);
    }

    [Fact]
    public void Cleanup_follows_real_work_and_a_cancel_request_is_not_completion()
    {
        var state = new WindowsFeaturesFixture();
        var cleanup = new CleanupViewModel(new CleanupService(state.Disk, state.Tools, new FakeHistoryService()), state.Confirmation);
        Assert.Equal(ModuleActivity.Idle, cleanup.Activity.Value);

        cleanup.IsAnalyzing = true;
        Assert.Equal(ModuleActivity.Working, cleanup.Activity.Value);
        cleanup.IsAnalyzing = false;
        Assert.Equal(ModuleActivity.Completed, cleanup.Activity.Value);

        cleanup.IsBusy = true;
        cleanup.CancelCommand.Execute(null);
        Assert.Equal(ModuleActivity.Working, cleanup.Activity.Value);
        cleanup.IsBusy = false;
        Assert.Equal(ModuleActivity.Stopped, cleanup.Activity.Value);
    }

    [Fact]
    public Task Module_icon_animates_only_while_working_and_is_static_when_motion_is_suspended() => WpfTestThread.Run(async () =>
    {
        var (system, active) = (Motion.SystemAllows, Motion.IsWindowActive);
        Motion.SystemAllows = () => true;
        Motion.IsWindowActive = _ => true;
        var icon = new ModuleActivityIcon { Kind = ModuleIcon.Benchmark, Width = 48, Height = 48 };
        var window = new Window { Content = icon, Width = 120, Height = 120, ShowInTaskbar = false };
        try
        {
            window.Show();
            await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);

            icon.Activity = ModuleActivity.Idle;
            Assert.Equal(MotionLoopState.Stopped, icon.LoopState);

            icon.Activity = ModuleActivity.Working;
            Assert.Equal(MotionLoopState.Running, icon.LoopState);

            // Benchmark: suspensão herdada pela janela. A medição fica com indicação estática, sem relógios.
            Motion.SetSuspended(window, true);
            Assert.Equal(MotionLoopState.Stopped, icon.LoopState);
            Motion.SetSuspended(window, false);
            Assert.Equal(MotionLoopState.Running, icon.LoopState);

            // Espera por autorização nunca anima; o estado final é um movimento único de retorno.
            icon.Activity = ModuleActivity.Waiting;
            Assert.Equal(MotionLoopState.Stopped, icon.LoopState);
            icon.Activity = ModuleActivity.Completed;
            Assert.Equal(MotionLoopState.Stopped, icon.LoopState);
        }
        finally
        {
            window.Close();
            (Motion.SystemAllows, Motion.IsWindowActive) = (system, active);
        }
    });
}
