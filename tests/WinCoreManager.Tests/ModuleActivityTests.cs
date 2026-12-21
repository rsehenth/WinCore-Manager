using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Components;
using WinCoreManager.Helpers;
using WinCoreManager.Models;
using WinCoreManager.Services;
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

    [Fact]
    public Task Disk_icon_spins_only_during_real_analysis_and_stays_still_without_system_animations() => WpfTestThread.Run(async () =>
    {
        var (system, active) = (Motion.SystemAllows, Motion.IsWindowActive);
        Motion.SystemAllows = () => true;
        Motion.IsWindowActive = _ => true;
        var icon = new ModuleActivityIcon { Kind = ModuleIcon.Disk, Width = 56, Height = 56, FitToBounds = true };
        var window = new Window { Content = icon, Width = 120, Height = 120, ShowInTaskbar = false };
        try
        {
            window.Show();
            await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
            Assert.Equal(MotionLoopState.Stopped, icon.LoopState);

            icon.Activity = ModuleActivity.Working;
            Assert.Equal(MotionLoopState.Running, icon.LoopState);

            // Animações do Windows desligadas: o mesmo modelo fica parado, sem relógios.
            Motion.SystemAllows = () => false;
            MotionGate.Of(icon)!.Refresh();
            Assert.Equal(MotionLoopState.Stopped, icon.LoopState);
            Motion.SystemAllows = () => true;
            MotionGate.Of(icon)!.Refresh();
            Assert.Equal(MotionLoopState.Running, icon.LoopState);

            icon.Activity = ModuleActivity.Stopped;
            Assert.Equal(MotionLoopState.Stopped, icon.LoopState);
            icon.Activity = ModuleActivity.Working;
            icon.Activity = ModuleActivity.Completed;
            Assert.Equal(MotionLoopState.Stopped, icon.LoopState);
        }
        finally
        {
            window.Close();
            (Motion.SystemAllows, Motion.IsWindowActive) = (system, active);
        }
    });

    [Fact]
    public Task Switching_all_five_visual_themes_never_throws_and_preserves_3d_and_static_module_icons() => WpfTestThread.Run(async () =>
    {
        var kinds = Enum.GetValues<ModuleIcon>();
        var stack = new StackPanel();
        var icons = kinds.Select(kind => new ModuleActivityIcon { Kind = kind, Width = 24, Height = 24, FitToBounds = true }).ToArray();
        foreach (var icon in icons) stack.Children.Add(icon);
        var window = new Window { Content = stack, Width = 200, Height = 300, ShowInTaskbar = false, ShowActivated = false, Opacity = 0 };
        var sequence = new (AppTheme Theme, bool HighContrast, bool Rich)[]
        {
            (AppTheme.Dark, false, true),
            (AppTheme.Light, false, true),
            (AppTheme.FullBlack, false, false),
            (AppTheme.FullWhite, false, false),
            (AppTheme.Light, true, false),
            (AppTheme.Dark, false, true),
        };
        var previousSystemAllows = Motion.SystemAllows;
        try
        {
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, highContrast: false);
            window.Show();
            await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);

            // Verify with both normal animations and reduced motion (SystemAllows == false).
            foreach (var systemAllows in new[] { true, false })
            {
                Motion.SystemAllows = () => systemAllows;
                foreach (var (theme, hc, expectedRich) in sequence)
                {
                    ThemeResources.Install(Application.Current.Resources, theme, highContrast: hc);
                    window.UpdateLayout();
                    await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);

                    foreach (var icon in icons)
                    {
                        var images = FindImages(icon).ToArray();
                        Assert.NotEmpty(images);
                        foreach (var img in images)
                        {
                            var src = Assert.IsAssignableFrom<ImageSource>(img.Source);
                            var bmp = Assert.IsType<BitmapImage>(src);
                            Assert.NotNull(bmp.UriSource);
                            if (expectedRich)
                                Assert.Contains("/Assets/Visual/", bmp.UriSource!.OriginalString, StringComparison.OrdinalIgnoreCase);
                            else
                                Assert.Contains("/Assets/Icons/", bmp.UriSource!.OriginalString, StringComparison.OrdinalIgnoreCase);
                        }
                    }
                }
            }
        }
        finally
        {
            Motion.SystemAllows = previousSystemAllows;
            window.Close();
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, highContrast: false);
        }

        static IEnumerable<Image> FindImages(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is Image image) yield return image;
                foreach (var nested in FindImages(child)) yield return nested;
            }
        }
    });
}
