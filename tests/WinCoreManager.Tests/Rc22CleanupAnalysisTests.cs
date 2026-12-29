using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class CleanupTests
{
    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public void Advance(double seconds) => Interlocked.Add(ref _ticks, TimeSpan.FromSeconds(seconds).Ticks);
    }

    [Theory]
    [InlineData(12, 2)]
    [InlineData(2, 15)]
    [InlineData(12, 14)]
    public void Estimates_use_the_observed_phase_and_round_the_remaining_time(double temp, double parallel)
    {
        var clock = new ManualClock();
        var timings = new CleanupAnalysisTimings();
        for (var pass = 1; pass <= 3; pass++)
        {
            var scan = new CleanupAnalysis(clock, timings);
            Assert.True(scan.Read().IsIndeterminate);
            scan.SetTotal(3);
            scan.Enter(CleanupAnalysisPhase.UserTemp);
            scan.StartCategory("Temp");
            Assert.Null(scan.Read().RemainingSeconds);
            clock.Advance(2);
            if (temp > 2 && pass == 3)
            {
                var estimate = Assert.IsType<long>(scan.Read().RemainingSeconds);
                Assert.InRange(estimate - (temp - 2 + parallel + 0.2), 0, 5);
            }
            else Assert.Null(scan.Read().RemainingSeconds);
            clock.Advance(temp - 2);
            Assert.Null(scan.Read().RemainingSeconds);
            scan.EndCategory("Temp", false);
            scan.Enter(CleanupAnalysisPhase.Categories);
            scan.StartCategory("Slow");
            scan.StartCategory("Fast");
            Assert.Equal("Fast", scan.Read().SecondCategoryKey);
            clock.Advance(0.1);
            scan.EndCategory("Fast", false);
            var progress = scan.Read();
            Assert.Equal((2, 3, "Slow"), (progress.Value, progress.Maximum, progress.FirstCategoryKey));
            if (pass == 3)
            {
                var estimate = Assert.IsType<long>(progress.RemainingSeconds);
                Assert.InRange(estimate - (parallel + 0.1), 0, 5);
            }
            clock.Advance(parallel - 0.1);
            Assert.Null(scan.Read().RemainingSeconds);
            scan.EndCategory("Slow", false);
            scan.Enter(CleanupAnalysisPhase.Finalizing);
            Assert.True(scan.Read().IsIndeterminate);
            Assert.Equal(0, scan.Read().Value);
            clock.Advance(0.2);
            Assert.False(scan.Finish(false));
        }
    }

    [Fact]
    public void First_category_reports_examined_items_before_a_determinate_category_fraction_exists()
    {
        var scan = new CleanupAnalysis(new ManualClock(), new CleanupAnalysisTimings());
        scan.SetTotal(4);
        scan.Enter(CleanupAnalysisPhase.UserTemp);
        scan.StartCategory("Temp");
        scan.AddWork(48, 3, 17, 2192);
        var first = scan.Read();
        Assert.True(first.IsIndeterminate);
        Assert.Equal((0, 48L, 3L, 17L, 2192L),
            (first.Completed, first.FilesExamined, first.DirectoriesExamined, first.EligibleItems, first.IdentifiedBytes));
        scan.EndCategory("Temp", false);
        var next = scan.Read();
        Assert.False(next.IsIndeterminate);
        Assert.Equal((1, 4), (next.Value, next.Maximum));
        Assert.False(scan.Read(cancelling: true).ShowBar);
    }

    [Fact]
    public void Variable_costs_and_partial_results_invalidate_predictions()
    {
        var clock = new ManualClock();
        var timings = new CleanupAnalysisTimings();
        void Finish(double seconds, bool partial)
        {
            var scan = new CleanupAnalysis(clock, timings);
            scan.SetTotal(1);
            scan.Enter(CleanupAnalysisPhase.Categories);
            scan.StartCategory("Temp");
            clock.Advance(seconds);
            scan.EndCategory("Temp", partial);
            Assert.Equal(partial, scan.Finish(false));
        }

        Finish(4, false);
        Finish(21, false);
        Assert.Null(timings.Estimate(CleanupAnalysisPhase.Categories, TimeSpan.FromSeconds(2)));
        Finish(20, false);
        Assert.Equal(20, timings.Estimate(CleanupAnalysisPhase.Categories, TimeSpan.FromSeconds(2)));
        Finish(20, true);
        Assert.Null(timings.Estimate(CleanupAnalysisPhase.Categories, TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public Task Shell_reuses_analysis_across_navigation_and_refreshes_only_visible_progress() => WpfTestThread.Run(async () =>
    {
        using var fixture = new GatePlatform();
        var state = new WindowsFeaturesFixture();
        var clock = new ManualClock();
        var service = new CleanupService(fixture, state.Tools, new FakeHistoryService());
        var cleanup = new CleanupViewModel(service, state.Confirmation) { AnalysisClock = clock };
        var shell = StartupPresentationTests.CreateFixtureMain(cleanup: cleanup);
        var nav = shell.NavItems.Single(item => item.ViewModel == cleanup);
        var window = new MainWindow(shell) { Width = 1280, Height = 820, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        var notifications = 0;
        cleanup.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(cleanup.AnalysisProgress)) notifications++; };
        try
        {
            nav.IsSelected = true;
            var first = Assert.IsAssignableFrom<Task>(cleanup.RefreshCommand.ExecutionTask);
            Assert.True(cleanup.IsAnalyzing);
            Assert.True(cleanup.AnalysisProgress!.IsIndeterminate);
            await PumpLayout();
            var view = Assert.IsType<CleanupPage>(FindPage(window));
            // The desktop work area can cap the shell window at less than the two-column width.
            var layout = new CleanupPage { DataContext = cleanup };
            LayoutAt(layout, new Size(1280, 820));
            var volume = Assert.IsType<Border>(layout.FindName("WindowsVolumeCard"));
            var space = Assert.IsType<Border>(layout.FindName("AdvancedSpaceCard"));
            var sections = Assert.IsType<SplitPanel>(layout.FindName("CleanupSections"));
            var stack = Assert.IsType<WinCoreManager.Helpers.PageStack>(space.Parent);
            Assert.Equal(stack.Children.IndexOf(volume) + 1, stack.Children.IndexOf(space));
            Assert.Equal(stack.Children.IndexOf(space) + 1, stack.Children.IndexOf(sections));
            Assert.Single(stack.Children.OfType<Border>(), item => item.Name == "AdvancedSpaceCard");
            Assert.Equal(volume.ActualWidth, space.ActualWidth);
            var children = sections.Children;
            Assert.True(children[1].TranslatePoint(new Point(), sections).X > 0);
            LayoutAt(layout, new Size(840, 420));
            Assert.Equal(0, children[1].TranslatePoint(new Point(), sections).X);
            Assert.True(children[1].TranslatePoint(new Point(), sections).Y > 0);

            window.Width = 840;
            window.Height = 420;
            await PumpLayout();
            await fixture.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var bar = Assert.IsType<ProgressBar>(view.FindName("CleanupAnalysisBar"));
            bar.ApplyTemplate();
            // Pós-RC.22: a barra indeterminada da Limpeza é horizontal (marquee), não os três pontos do loader.
            var marquee = Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
            Assert.True(bar.IsIndeterminate);
            Assert.Equal(SystemParameters.ClientAreaAnimation, marquee.IsAnimating);
            Assert.Equal(LocalizationService.Current["Cleanup.AnalysisProgressName"], AutomationProperties.GetName(bar));
            LocalizationService.Current.Apply(LocalizationService.English);
            Assert.Equal("Cleanup analysis progress by category", AutomationProperties.GetName(bar));
            // RC.25 (9c3cd2c): without an estimate the status keeps the elapsed time and shows no ETA placeholder.
            var status = AutomationProperties.GetItemStatus(bar);
            Assert.Contains("Elapsed: ", status);
            Assert.DoesNotContain("Estimating time remaining...", status);
            Assert.DoesNotContain("Time remaining unavailable", status);

            shell.AboutNavItem.IsSelected = true;
            await PumpLayout();
            Assert.Equal(MotionLoopState.Stopped, marquee.LoopState);
            var hidden = notifications;
            clock.Advance(6);
            await Task.Delay(650);
            Assert.Equal(hidden, notifications);
            nav.IsSelected = true;
            await PumpLayout();
            Assert.Same(first, cleanup.RefreshCommand.ExecutionTask);
            Assert.Equal(1, fixture.Reads);
            Assert.True(cleanup.AnalysisProgress!.IsFinalizing);
            // RC.25 (9c3cd2c): still no estimate after 5 s, so only the elapsed time is shown.
            var finalizing = AutomationProperties.GetItemStatus(
                Assert.IsType<ProgressBar>(FindPage(window)!.FindName("CleanupAnalysisBar")));
            Assert.Contains("Elapsed: ", finalizing);
            Assert.DoesNotContain("Time remaining unavailable", finalizing);
            var visible = notifications;
            for (var sample = 0; sample < 100; sample++) cleanup.SampleAnalysis();
            Assert.Equal(visible, notifications);
            fixture.Release.Set();
            await first;
            Assert.Null(cleanup.AnalysisProgress);
            Assert.Contains("Cleanup.AnalysisNoCategories", cleanup.AnalysisResult.Keys);
            var completed = notifications;
            clock.Advance(6);
            await Task.Delay(650);
            Assert.Equal(completed, notifications);
            await cleanup.RefreshCommand.ExecuteAsync(null);
            Assert.Equal(2, fixture.Reads);
            Assert.Empty(state.Disk.Requested);
        }
        finally { fixture.Release.Set(); window.Close(); }
    });

    [Fact]
    public Task Partial_category_results_publish_atomically_and_keep_guarded_files() => WpfTestThread.Run(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("WinCore-CleanupProgress-");
        try
        {
            var safe = Path.Combine(directory.FullName, "safe");
            Directory.CreateDirectory(safe);
            var old = Path.Combine(safe, "old.tmp");
            var recent = Path.Combine(safe, "recent.tmp");
            File.WriteAllText(old, "fixture");
            File.WriteAllText(recent, "fixture");
            File.SetCreationTimeUtc(old, DateTime.UtcNow.AddDays(-8));
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-8));
            using var platform = new GatePlatform();
            var state = new WindowsFeaturesFixture();
            var service = new CleanupService(platform, state.Tools, new FakeHistoryService())
            {
                DirectFiles = new([new(CleanupFiles.UserTemp, safe, ".tmp", TimeSpan.FromDays(7), true),
                    new(CleanupFiles.UserReports, Path.GetPathRoot(safe)!, ".wer", TimeSpan.Zero, true)]),
            };
            var model = new CleanupViewModel(service, state.Confirmation);
            var scan = model.RefreshCommand.ExecuteAsync(null);
            try
            {
                await platform.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                model.SampleAnalysis();
                Assert.Equal(1, model.AnalysisProgress!.Completed);
                Assert.True(model.AnalysisProgress.IsIndeterminate);
                Assert.Empty(model.Categories);
                Assert.False(model.EmptyCommand.CanExecute(null));
            }
            finally { platform.Release.Set(); await scan; }
            Assert.Contains("Cleanup.AnalysisPartial", model.AnalysisResult.Keys);
            var pending = Assert.Single(model.DirectCategories, row => row.Category.Id == CleanupFiles.UserTemp);
            Assert.True(pending.Category.AnalysisPending);
            Assert.Null(pending.Category.Bytes);
            Assert.False(pending.Selectable);
            Assert.Empty(pending.PreviewPaths);
            Assert.True(model.AnalyzeUserTempCommand.CanExecute(null));

            await model.AnalyzeUserTempCommand.ExecuteAsync(null);
            var temp = Assert.Single(model.DirectCategories, row => row.Category.Id == CleanupFiles.UserTemp);
            Assert.False(temp.Category.AnalysisPending);
            Assert.Equal(old, Assert.Single(temp.PreviewPaths));
            Assert.True(File.Exists(recent));
            Assert.True(File.Exists(old));
            Assert.All(model.DirectCategories, row => Assert.False(row.IsSelected));
            Assert.Null(model.AnalysisProgress);
        }
        finally { directory.Delete(true); }
    });

    [Fact]
    public Task Canceling_the_on_demand_temp_scan_preserves_the_initial_inventory() => WpfTestThread.Run(async () =>
    {
        var state = new WindowsFeaturesFixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var calls = 0;
        var temp = new UserTempAccess(() =>
        {
            if (Interlocked.Increment(ref calls) == 2)
            {
                entered.SetResult();
                release.Wait(TimeSpan.FromSeconds(10));
            }
            return null;
        });
        var service = new CleanupService(new WindowsCleanupPlatform(), state.Tools, new FakeHistoryService())
        {
            DirectFiles = new([], userTemp: temp),
        };
        var model = new CleanupViewModel(service, state.Confirmation);
        await model.RefreshCommand.ExecuteAsync(null);
        var previous = model.Categories;
        var analysis = model.AnalyzeUserTempCommand.ExecuteAsync(null);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            model.CancelCommand.Execute(null);
            Assert.True(model.AnalysisProgress!.IsCancelling);
        }
        finally
        {
            release.Set();
            await analysis;
        }
        Assert.Same(previous, model.Categories);
        Assert.True(Assert.Single(model.DirectCategories).Category.AnalysisPending);
        Assert.Null(model.AnalysisProgress);
    });

    private static CleanupPage? FindPage(DependencyObject root)
    {
        if (root is CleanupPage view) return view;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindPage(VisualTreeHelper.GetChild(root, i)) is { } page) return page;
        return null;
    }

    private static void LayoutAt(FrameworkElement element, Size viewport)
    {
        element.Measure(viewport);
        element.Arrange(new Rect(viewport));
        element.UpdateLayout();
    }

    private static async Task PumpLayout() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    private sealed class GatePlatform : ICleanupPlatform, IDisposable
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new(false);
        public int Reads { get; private set; }
        public WindowsVolume ReadWindowsVolume() { Reads++; return new(@"D:\", "fixture", 2048, 1024); }
        public IReadOnlyList<CleanupCategory> ReadCatalog()
        {
            Entered.TrySetResult();
            if (!Release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return [];
        }
        public RecycleEstimate? QueryRecycleBin(string root) => null;
        public WindowsActionResult EmptyRecycleBin(string root, nint owner) => throw new InvalidOperationException();
        public void Dispose() => Release.Dispose();
    }
}
