using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Etapa 1B: the Updates card must keep one clear hierarchy per phase (app + position, state, real percentage,
// bar, amount, speed, ETA, elapsed) and the consolidated results must stay readable in both languages and themes.
public sealed class PostRc23Etapa1bTests
{
    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, 840, 420)]
    [InlineData("en-US", AppTheme.Light, 840, 420)]
    [InlineData("pt-BR", AppTheme.Light, 1060, 620)]
    [InlineData("en-US", AppTheme.Dark, 1060, 620)]
    [InlineData("pt-BR", AppTheme.Dark, 1280, 820)]
    [InlineData("en-US", AppTheme.Light, 1280, 820)]
    public Task Update_card_separates_phases_and_reports_a_readable_layout(
        string language, AppTheme theme, double width, double height) => WpfTestThread.Run(async () =>
    {
        var previousLanguage = LocalizationService.Current.CultureName;
        var originalTheme = Application.Current.Resources.MergedDictionaries.OfType<ResourceDictionary>()
            .Any(d => d.Source?.OriginalString.Contains("Light", StringComparison.OrdinalIgnoreCase) == true)
            ? AppTheme.Light : AppTheme.Dark;
        var bindingErrors = new List<string>();
        var listener = new BindingErrorListener(bindingErrors);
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
            await WaitFor(() => service.Output is not null);
            var output = service.Output!;
            var downloadBar = Assert.IsType<ProgressBar>(page.FindName("UpdateDownloadProgress"));
            var progressPercent = Assert.IsType<TextBlock>(page.FindName("UpdateProgressPercentText"));
            var metrics = Assert.IsType<WrapPanel>(page.FindName("UpdateDownloadMetrics"));
            var elapsedMetric = Assert.IsType<TextBlock>(page.FindName("UpdateElapsedMetricText"));
            var elapsed = Assert.IsType<TextBlock>(page.FindName("UpdateElapsedText"));
            var queueBar = Assert.IsType<ProgressBar>(page.FindName("UpdateQueueProgress"));

            // Preparing/downloading without measurable frames: bar indeterminate, no invented percentage.
            output("Downloading https://example.invalid/etapa1b");
            await WaitFor(() => vm.ShowDownloadProgress && vm.DownloadIndeterminate);
            await Settle();
            Assert.True(downloadBar.IsIndeterminate && downloadBar.IsVisible);
            Assert.False(progressPercent.IsVisible);
            Assert.Equal(LocalizationService.Source("UpdateOperation.Downloading"), vm.OperationStatus);
            await CaptureAsync(page, "01-download-indeterminado", language, theme, width, height);

            // Measured download: percentage right-aligned above the bar, then amount, speed and ETA on one line.
            output("██▒ 85.4 MB / 203.1 MB");
            await WaitFor(() => !vm.DownloadIndeterminate);
            await Task.Delay(650);
            output("██▒ 90.0 MB / 203.1 MB");
            await Task.Delay(650);
            output("██▒ 96.0 MB / 203.1 MB");
            await WaitFor(() => vm.DownloadRate.Contains("/s", StringComparison.Ordinal));
            await Settle();
            window.UpdateLayout();
            Assert.True(progressPercent.IsVisible);
            Assert.EndsWith("%", progressPercent.Text, StringComparison.Ordinal);
            Assert.Equal(vm.DownloadPercentage, progressPercent.Text);
            Assert.True(progressPercent.TransformToAncestor(page).TransformBounds(new Rect(progressPercent.RenderSize)).Left >
                page.ActualWidth / 2);
            Assert.True(metrics.IsVisible);
            var groups = VisibleChildren(metrics).ToArray();
            Assert.Equal(4, groups.Length);
            Assert.All(groups, group => Assert.True(group.ActualWidth > 0 && group.ActualHeight > 0));
            AssertWithin(metrics, groups);
            AssertNoOverlap(groups);
            Assert.Matches(@"^\d+ / \d+ MiB$", vm.DownloadSize);
            Assert.Matches(@"^\d+:\d{2}(:\d{2})?$", vm.DownloadEta);
            Assert.Equal(vm.OperationElapsed, elapsedMetric.Text);
            Assert.True(queueBar.IsVisible && queueBar.Maximum == 2);
            await CaptureAsync(page, "02-download-determinado", language, theme, width, height);

            // Package verification: the download bar and its stale speed/ETA are gone.
            output("Successfully verified installer hash");
            await WaitFor(() => vm.OperationStatus == LocalizationService.Source("UpdateOperation.Progress.HashVerified"));
            await Settle();
            Assert.False(downloadBar.IsVisible);
            Assert.Equal(string.Empty, vm.DownloadRate);
            Assert.Equal(string.Empty, vm.DownloadEta);
            await CaptureAsync(page, "03-verificando-pacote", language, theme, width, height);

            // Installation: measurable percentage reuses the horizontal bar; no download metrics.
            output("Starting package install...");
            await WaitFor(() => vm.OperationStatus == LocalizationService.Source("UpdateOperation.Installing"));
            output("  █████████████  45%");
            await WaitFor(() => !vm.OperationIndeterminate && vm.OperationPercent == 45);
            await Settle();
            Assert.True(progressPercent.IsVisible);
            Assert.Equal("45%", progressPercent.Text);
            Assert.Equal("45%", vm.OperationPercentage);
            Assert.False(metrics.IsVisible);
            await CaptureAsync(page, "04-instalando", language, theme, width, height);

            // Confirmation: the installer ended, the queue still waits for the inventory.
            runGate.SetResult(new() { Observation = WinGetOperationFixture.Complete });
            await confirmationEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitFor(() => vm.OperationStatus == LocalizationService.Source("UpdateOperation.Confirming"));
            await Settle();
            Assert.False(downloadBar.IsVisible);
            Assert.False(progressPercent.IsVisible);
            Assert.True(elapsed.IsVisible);
            Assert.EndsWith(vm.OperationElapsed, elapsed.Text, StringComparison.Ordinal);
            Assert.Equal(string.Empty, vm.DownloadRate);
            Assert.Equal(string.Empty, vm.DownloadEta);
            await CaptureAsync(page, "05-confirmando", language, theme, width, height);

            confirmationGate.SetResult();
            await run.WaitAsync(TimeSpan.FromSeconds(10));
            var resultsTab = Assert.IsType<TabItem>(page.FindName("UpdateResultsTab"));
            await WaitFor(() => resultsTab.IsSelected);
            await Settle();
            window.UpdateLayout();

            var summary = Assert.IsType<WrapPanel>(page.FindName("UpdateResultsSummary"));
            Assert.True(summary.IsVisible);
            Assert.Equal(6, VisibleChildren(summary).Count());
            Assert.Equal((2, 2, 0, 0, 0, 0), (vm.BatchTotal, vm.BatchSucceeded, vm.BatchFailed,
                vm.BatchInconclusive, vm.BatchCancelled, vm.BatchNotStarted));
            Assert.Equal(2, vm.Results.Count);
            // The results area scrolls vertically; only horizontal overflow would truncate the counters.
            var resultsViewport = Ancestor<ScrollViewer>(summary);
            Assert.True(resultsViewport is null || summary.ActualWidth <= resultsViewport.ViewportWidth + 1,
                $"{summary.ActualWidth} wider than {resultsViewport?.ViewportWidth}");
            await CaptureAsync(page, "06-resultado", language, theme, width, height);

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

    private static T? Ancestor<T>(DependencyObject node) where T : DependencyObject
    {
        for (var parent = VisualTreeHelper.GetParent(node); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is T match) return match;
        return null;
    }

    private static IEnumerable<FrameworkElement> VisibleChildren(Panel panel) =>
        panel.Children.OfType<FrameworkElement>().Where(child => child.IsVisible);

    private static void AssertWithin(FrameworkElement container, IEnumerable<FrameworkElement> children)
    {
        var bounds = new Rect(container.RenderSize);
        foreach (var child in children)
        {
            var area = child.TransformToAncestor(container).TransformBounds(new Rect(child.RenderSize));
            Assert.True(area.Left >= -1 && area.Top >= -1 && area.Right <= bounds.Right + 1 && area.Bottom <= bounds.Bottom + 1,
                $"{child.Name}: {area} outside {bounds}");
        }
    }

    private static void AssertNoOverlap(IReadOnlyList<FrameworkElement> children)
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

    private static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static Task WaitFor(Func<bool> predicate) => WinGetCancellationTests.WaitUntilAsync(predicate);

    private static async Task CaptureAsync(FrameworkElement element, string name, string language, AppTheme theme,
        double width, double height)
    {
        var evidence = Environment.GetEnvironmentVariable("WINCORE_ETAPA1B_SCREENSHOTS");
        if (string.IsNullOrEmpty(evidence)) return;
        Directory.CreateDirectory(evidence);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        element.UpdateLayout();
        var frame = new DrawingVisual();
        using (var drawing = frame.RenderOpen())
        {
            var bounds = new Rect(element.RenderSize);
            drawing.DrawRectangle((Brush)element.FindResource("WindowBgBrush"), null, bounds);
            drawing.DrawRectangle(new VisualBrush(element), null, bounds);
        }
        var image = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        image.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(evidence, $"{name}-{language}-{theme}-{width}x{height}.png"));
        encoder.Save(file);
    }

    private sealed class BindingErrorListener(List<string> messages) : TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrEmpty(message)) messages.Add(message);
        }
    }
}

