using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Etapa 1B: the Updates card must keep one clear hierarchy per phase (app + position, state, real percentage,
// bar, amount, speed, ETA, elapsed) and the consolidated results must stay readable.
public sealed partial class Updates14BTests
{
    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, 1280, 820)]
    public Task Update_card_separates_phases_and_reports_a_readable_layout(
        string language, AppTheme theme, double width, double height) => WpfTestThread.Run(async () =>
    {
        var previousLanguage = LocalizationService.Current.CultureName;
        var originalTheme = Application.Current.Resources.MergedDictionaries.OfType<ResourceDictionary>()
            .Any(d => d.Source?.OriginalString.Contains("Light", StringComparison.OrdinalIgnoreCase) == true)
            ? AppTheme.Light : AppTheme.Dark;
        var bindingErrors = new List<string>();
        var listener = new Etapa1bBindingErrorListener(bindingErrors);
        ThemeResources.Install(Application.Current.Resources, theme);
        LocalizationService.Current.Apply(language);
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

        var service = new WinGetOperationFixture(2) { Version = _ => "2.0" };
        var vm = new UpdatesViewModel(service, new FakeHistoryService());
        var page = new UpdatesPage { DataContext = vm };
        var window = new Window
        {
            Content = page, Width = width, Height = height, ShowInTaskbar = false, Opacity = 0,
        };
        var runGate = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirmationGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirmationEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var versionReads = 0;
        service.Run = (_, control, _) =>
        {
            control.State = WinGetControlState.Running;
            return runGate.Task;
        };
        service.BeforeVersion = () =>
        {
            if (Interlocked.Increment(ref versionReads) == 1)
            {
                confirmationEntered.TrySetResult();
                return confirmationGate.Task;
            }
            return Task.CompletedTask;
        };

        try
        {
            window.Show();
            await vm.LoadCommand.ExecutionTask!;
            vm.AllSelected = true;
            var run = vm.UpdateSelectedCommand.ExecuteAsync(null);
            await Etapa1bWaitFor(() => service.Output is not null);
            var output = service.Output!;
            var downloadBar = Assert.IsType<ProgressBar>(page.FindName("UpdateDownloadProgress"));
            var progressPercent = Assert.IsType<TextBlock>(page.FindName("UpdateProgressPercentText"));
            var metrics = Assert.IsType<WrapPanel>(page.FindName("UpdateDownloadMetrics"));
            var elapsedMetric = Assert.IsType<TextBlock>(page.FindName("UpdateElapsedMetricText"));
            var elapsed = Assert.IsType<TextBlock>(page.FindName("UpdateElapsedText"));
            var queueBar = Assert.IsType<ProgressBar>(page.FindName("UpdateQueueProgress"));

            // Preparing/downloading without measurable frames: bar indeterminate, no invented percentage.
            output("Downloading https://example.invalid/etapa1b");
            await Etapa1bWaitFor(() => vm.ShowDownloadProgress && vm.DownloadIndeterminate);
            await Etapa1bSettle();
            Assert.True(downloadBar.IsIndeterminate && downloadBar.IsVisible);
            Assert.False(progressPercent.IsVisible);
            Assert.Equal(LocalizationService.Source("UpdateOperation.Downloading"), vm.OperationStatus);

            // Measured download: percentage right-aligned above the bar, then amount, speed and ETA on one line.
            output("██▒ 85.4 MB / 203.1 MB");
            await Etapa1bWaitFor(() => !vm.DownloadIndeterminate);
            await Task.Delay(650);
            output("██▒ 90.0 MB / 203.1 MB");
            await Task.Delay(650);
            output("██▒ 96.0 MB / 203.1 MB");
            await Etapa1bWaitFor(() => vm.DownloadRate.Contains("/s", StringComparison.Ordinal));
            await Etapa1bSettle();
            window.UpdateLayout();
            Assert.True(progressPercent.IsVisible);
            Assert.EndsWith("%", progressPercent.Text, StringComparison.Ordinal);
            Assert.Equal(vm.DownloadPercentage, progressPercent.Text);
            Assert.True(progressPercent.TransformToAncestor(page).TransformBounds(new Rect(progressPercent.RenderSize)).Left >
                page.ActualWidth / 2);
            Assert.True(metrics.IsVisible);
            var groups = Etapa1bVisibleChildren(metrics).ToArray();
            Assert.Equal(4, groups.Length);
            Assert.All(groups, group => Assert.True(group.ActualWidth > 0 && group.ActualHeight > 0));
            Etapa1bAssertWithin(metrics, groups);
            Etapa1bAssertNoOverlap(groups);
            Assert.Equal("100 / 213 MB", vm.DownloadSize);
            Assert.Matches(@"^\d+:\d{2}(:\d{2})?$", vm.DownloadEta);
            Assert.Equal(vm.OperationElapsed, elapsedMetric.Text);
            Assert.True(queueBar.IsVisible && queueBar.Maximum == 2);

            // Package verification: the download bar and its stale speed/ETA are gone.
            output("Successfully verified installer hash");
            await Etapa1bWaitFor(() => vm.OperationStatus == LocalizationService.Source("UpdateOperation.Progress.HashVerified"));
            await Etapa1bSettle();
            Assert.False(downloadBar.IsVisible);
            Assert.Equal(string.Empty, vm.DownloadRate);
            Assert.Equal(string.Empty, vm.DownloadEta);

            // Installation: measurable percentage reuses the horizontal bar; no download metrics.
            output("Starting package install...");
            await Etapa1bWaitFor(() => vm.OperationStatus == LocalizationService.Source("UpdateOperation.Installing"));
            output("  █████████████  45%");
            await Etapa1bWaitFor(() => !vm.OperationIndeterminate && vm.OperationPercent == 45);
            await Etapa1bSettle();
            Assert.True(progressPercent.IsVisible);
            Assert.Equal("45%", progressPercent.Text);
            Assert.Equal("45%", vm.OperationPercentage);
            Assert.False(metrics.IsVisible);

            // Confirmation: the installer ended, the queue still waits for the inventory.
            runGate.SetResult(new() { Observation = WinGetOperationFixture.Complete });
            await confirmationEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Etapa1bWaitFor(() => vm.OperationStatus == LocalizationService.Source("UpdateOperation.Confirming"));
            await Etapa1bSettle();
            Assert.False(downloadBar.IsVisible);
            Assert.False(progressPercent.IsVisible);
            Assert.True(elapsed.IsVisible);
            Assert.EndsWith(vm.OperationElapsed, elapsed.Text, StringComparison.Ordinal);
            Assert.Equal(string.Empty, vm.DownloadRate);
            Assert.Equal(string.Empty, vm.DownloadEta);

            confirmationGate.SetResult();
            await run.WaitAsync(TimeSpan.FromSeconds(10));
            var resultsTab = Assert.IsType<TabItem>(page.FindName("UpdateResultsTab"));
            await Etapa1bWaitFor(() => resultsTab.IsSelected);
            await Etapa1bSettle();
            window.UpdateLayout();

            var summary = Assert.IsType<WrapPanel>(page.FindName("UpdateResultsSummary"));
            Assert.True(summary.IsVisible);
            Assert.Equal(6, Etapa1bVisibleChildren(summary).Count());
            Assert.Equal((2, 2, 0, 0, 0, 0), (vm.BatchTotal, vm.BatchSucceeded, vm.BatchFailed,
                vm.BatchInconclusive, vm.BatchCancelled, vm.BatchNotStarted));
            Assert.Equal(2, vm.Results.Count);
            var resultsViewport = Etapa1bAncestor<ScrollViewer>(summary);
            Assert.True(resultsViewport is null || summary.ActualWidth <= resultsViewport.ViewportWidth + 1,
                $"{summary.ActualWidth} wider than {resultsViewport?.ViewportWidth}");

            Assert.DoesNotContain(bindingErrors, error => error.Contains("BindingExpression path error", StringComparison.Ordinal));
        }
        finally
        {
            runGate.TrySetResult(new() { Cancelled = true, StartFailed = true });
            confirmationGate.TrySetResult();
            PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
            window.Close();
            LocalizationService.Current.Apply(previousLanguage);
            ThemeResources.Install(Application.Current.Resources, originalTheme);
        }
    });

    private static T? Etapa1bAncestor<T>(DependencyObject node) where T : DependencyObject
    {
        for (var parent = VisualTreeHelper.GetParent(node); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is T match) return match;
        return null;
    }

    private static IEnumerable<FrameworkElement> Etapa1bVisibleChildren(Panel panel) =>
        panel.Children.OfType<FrameworkElement>().Where(child => child.IsVisible);

    private static void Etapa1bAssertWithin(FrameworkElement container, IEnumerable<FrameworkElement> children)
    {
        var bounds = new Rect(container.RenderSize);
        foreach (var child in children)
        {
            var area = child.TransformToAncestor(container).TransformBounds(new Rect(child.RenderSize));
            Assert.True(area.Left >= -1 && area.Top >= -1 && area.Right <= bounds.Right + 1 && area.Bottom <= bounds.Bottom + 1,
                $"{child.Name}: {area} outside {bounds}");
        }
    }

    private static void Etapa1bAssertNoOverlap(IReadOnlyList<FrameworkElement> children)
    {
        for (var index = 1; index < children.Count; index++)
        {
            var parent = (Visual)children[index].Parent;
            var previous = children[index - 1].TransformToAncestor(parent)
                .TransformBounds(new Rect(children[index - 1].RenderSize));
            var current = children[index].TransformToAncestor(parent)
                .TransformBounds(new Rect(children[index].RenderSize));
            Assert.True(previous.Right <= current.Left + 1 || previous.Bottom <= current.Top + 1 ||
                current.Right <= previous.Left + 1 || current.Bottom <= previous.Top + 1,
                $"{children[index - 1].Name} overlaps {children[index].Name}");
        }
    }

    private static async Task Etapa1bSettle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static Task Etapa1bWaitFor(Func<bool> predicate) => WinGetCancellationTests.WaitUntilAsync(predicate);

    private sealed class Etapa1bBindingErrorListener(List<string> messages) : TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrEmpty(message)) messages.Add(message);
        }
    }
}

