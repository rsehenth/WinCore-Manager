using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class UpdateInterruptedPresentationTests
{
    private const string Prefix = "UpdatesDiagnostics.";

    [Fact]
    public Task Interrupted_status_is_clickable_accessible_and_keeps_failure_modal() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        var winget = new InterruptedWinGet();
        var vm = new UpdatesViewModel(winget, new FakeHistoryService());
        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        await vm.UpdateSelectedCommand.ExecuteAsync(null);

        var failed = Assert.Single(vm.Rows, row => row.Status == UpdateRowStatus.Failed);
        var interrupted = Assert.Single(vm.Rows, row => row.Status == UpdateRowStatus.Interrupted);
        Assert.True(failed.LastAttempt is { IsFailure: true });
        Assert.NotNull(interrupted.LastAttempt);
        Assert.False(interrupted.LastAttempt!.IsFailure);
        Assert.Equal(UpdateDiagnosticKind.ResultUndetermined, interrupted.LastAttempt.DiagnosticKind);
        Assert.True(interrupted.LastAttempt.HasDiagnosticDetails);
        Assert.True(interrupted.ShowInterruptedDetails);
        Assert.Equal(2, winget.Launches.Count);

        var page = new UpdatesPage { DataContext = vm };
        var owner = new Window
        {
            Content = page, Width = 1120, Height = 820, ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            Background = (Brush)Application.Current.FindResource("WindowBgBrush"),
        };
        try
        {
            owner.Show();
            await owner.Dispatcher.InvokeAsync(() => owner.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            await Capture(page, "after-updates-page");
            var grid = Assert.IsType<DataGrid>(page.FindName("PackagesGrid"));
            grid.ScrollIntoView(interrupted);
            grid.UpdateLayout();

            var opener = Assert.Single(Buttons(grid), button => button.Name == "interruptionButton" && button.IsVisible &&
                ReferenceEquals(button.DataContext, interrupted));
            Assert.Equal(interrupted.StatusText, opener.Content);
            Assert.Equal(interrupted.StatusText, AutomationProperties.GetName(opener));
            Assert.Equal(interrupted.StatusText, opener.ToolTip);
            Assert.Equal(LocalizationService.Current[Prefix + "InterruptionHelp"], AutomationProperties.GetHelpText(opener));
            Assert.Same(Cursors.Hand, opener.Cursor);
            Assert.True(opener.Focusable && opener.IsTabStop);
            Assert.DoesNotContain(Buttons(grid), button => button.Name == "failureButton" && button.IsVisible &&
                ReferenceEquals(button.DataContext, interrupted));

            var launchesBefore = winget.Launches.Count;
            var resultsBefore = vm.Results.Count;
            Exception? failure = null;
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = owner.Dispatcher.InvokeAsync(async () =>
            {
                var dialog = Application.Current.Windows.OfType<UpdateFailureWindow>().Single();
                try
                {
                    Assert.Same(owner, dialog.Owner);
                    var model = Assert.IsType<UpdateFailureViewModel>(dialog.DataContext);
                    Assert.False(model.IsFailure);
                    Assert.Equal(interrupted.Name, model.Name);
                    Assert.Equal(interrupted.InstalledVersion, model.Installed);
                    Assert.Equal(interrupted.AvailableVersion, model.Target);
                    Assert.Equal(LocalizationService.Current[Prefix + "Result.Undetermined"], model.Result);
                    Assert.Equal(LocalizationService.Current[Prefix + "Reason.Undetermined"], model.Reason);
                    Assert.Equal(LocalizationService.Current[Prefix + "Advice.Undetermined"], model.Recommendation);
                    Assert.NotEqual(LocalizationService.Current["Message.Failed"], model.Result);
                    var retry = Assert.IsType<Button>(dialog.FindName("RetryButton"));
                    Assert.Equal(Visibility.Collapsed, retry.Visibility);
                    var close = Assert.IsType<Button>(dialog.FindName("CloseButton"));
                    Assert.Same(close, FocusManager.GetFocusedElement(dialog));
                    dialog.UpdateLayout();
                    await Capture(dialog, "after-interrupted-modal");
                    var peer = new ButtonAutomationPeer(close);
                    Assert.IsAssignableFrom<IInvokeProvider>(peer.GetPattern(PatternInterface.Invoke)).Invoke();
                }
                catch (Exception ex) { failure = ex; dialog.Close(); }
                finally { closed.TrySetResult(); }
            }, DispatcherPriority.ApplicationIdle);

            opener.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await closed.Task;
            if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
            Assert.Same(opener, FocusManager.GetFocusedElement(owner));
            Assert.Equal(launchesBefore, winget.Launches.Count);
            Assert.Equal(resultsBefore, vm.Results.Count);
            Assert.False(vm.IsBusy);
            Assert.Equal(UpdateRowStatus.Interrupted, interrupted.Status);
            Assert.Equal(UpdateRowStatus.Failed, failed.Status);

            grid.ScrollIntoView(failed);
            grid.UpdateLayout();
            var failureOpener = Assert.Single(Buttons(grid), button => button.Name == "failureButton" && button.IsVisible &&
                ReferenceEquals(button.DataContext, failed));
            Assert.True(failureOpener.Focusable && failureOpener.IsTabStop);
            Exception? failureModal = null;
            var closedFailure = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = owner.Dispatcher.InvokeAsync(async () =>
            {
                var dialog = Application.Current.Windows.OfType<UpdateFailureWindow>().Single();
                try
                {
                    var model = Assert.IsType<UpdateFailureViewModel>(dialog.DataContext);
                    Assert.True(model.IsFailure);
                    Assert.Equal(LocalizationService.Current["Message.Failed"], model.Result);
                    Assert.Equal(LocalizationService.Current[Prefix + "Reason.NoInstaller"], model.Reason);
                    Assert.Equal(LocalizationService.Current[Prefix + "Advice.NoInstaller"], model.Recommendation);
                    Assert.Equal(Visibility.Visible, Assert.IsType<Button>(dialog.FindName("RetryButton")).Visibility);
                    dialog.UpdateLayout();
                    await Capture(dialog, "after-failure-modal");
                    AccessKeyManager.ProcessKey(PresentationSource.FromVisual(dialog), "\u001b", false);
                }
                catch (Exception ex) { failureModal = ex; dialog.Close(); }
                finally { closedFailure.TrySetResult(); }
            }, DispatcherPriority.ApplicationIdle);

            failureOpener.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await closedFailure.Task;
            if (failureModal is not null) ExceptionDispatchInfo.Capture(failureModal).Throw();
            Assert.Same(failureOpener, FocusManager.GetFocusedElement(owner));
            Assert.Equal(2, winget.Launches.Count);
        }
        finally { owner.Close(); }
    });

    [Fact]
    public Task Completed_unconfirmed_uses_non_failure_diagnostics_and_moves_on() => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply("pt-BR");
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        var settings = new TestSettings();
        var package = new WinGetPackage
        {
            Name = "Aplicativo atualizado", Id = "Fixture.Mismatch", InstalledVersion = "1.0",
            AvailableVersion = "2.0", Source = "winget",
        };
        var service = new WinGetOperationFixture(1)
        {
            Packages = [package],
            Version = _ => package.InstalledVersion,
            Run = (_, control, _) =>
            {
                control.RootIdentity = new(int.MaxValue, 1);
                return Task.FromResult(new ProcessRunResult
                {
                    ExitCode = 0, Observation = WinGetOperationFixture.Complete,
                });
            },
        };
        var history = new FakeHistoryService();
        var vm = new UpdatesViewModel(service, history, settings,
            new WinGetInterruptionStore(settings.DataDirectory, () => WinGetOperationTests.BootBefore))
        {
            ConfirmationDelays = [],
        };
        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        await vm.UpdateSelectedCommand.ExecuteAsync(null);

        var row = Assert.Single(vm.Rows);
        Assert.Equal(UpdateRowStatus.Interrupted, row.Status);
        Assert.NotNull(row.LastAttempt);
        Assert.False(row.LastAttempt!.IsFailure);
        Assert.Equal(UpdateDiagnosticKind.CompletedUnconfirmed, row.LastAttempt.DiagnosticKind);
        Assert.Equal(HistoryStatus.Interrupted, Assert.Single(history.Records).Status);
        Assert.False(vm.HasInterruptedUpdate);
        Assert.False(vm.BlocksPackageChanges);

        var page = new UpdatesPage { DataContext = vm };
        var owner = new Window
        {
            Content = page, Width = 1120, Height = 820, ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            Background = (Brush)Application.Current.FindResource("WindowBgBrush"),
        };
        try
        {
            owner.Show();
            await owner.Dispatcher.InvokeAsync(() => owner.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            await Capture(page, "after-updates-unconfirmed-page");
            var grid = Assert.IsType<DataGrid>(page.FindName("PackagesGrid"));
            grid.ScrollIntoView(row);
            grid.UpdateLayout();
            var opener = Assert.Single(Buttons(grid), button => button.Name == "interruptionButton" && button.IsVisible &&
                ReferenceEquals(button.DataContext, row));
            Exception? failure = null;
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = owner.Dispatcher.InvokeAsync(async () =>
            {
                var dialog = Application.Current.Windows.OfType<UpdateFailureWindow>().Single();
                try
                {
                    var model = Assert.IsType<UpdateFailureViewModel>(dialog.DataContext);
                    Assert.False(model.IsFailure);
                    Assert.Equal(LocalizationService.Current[Prefix + "Result.CompletedUnconfirmed"], model.Result);
                    Assert.Equal(LocalizationService.Current[Prefix + "Reason.CompletedUnconfirmed"], model.Reason);
                    Assert.Equal(LocalizationService.Current[Prefix + "Advice.CompletedUnconfirmed"], model.Recommendation);
                    Assert.Contains(LocalizationService.Current[Prefix + "ProcessCode"], model.TechnicalCodes);
                    Assert.Contains("0", model.TechnicalCodes);
                    var close = Assert.IsType<Button>(dialog.FindName("CloseButton"));
                    dialog.UpdateLayout();
                    await Capture(dialog, "after-completed-unconfirmed-modal");
                    var peer = new ButtonAutomationPeer(close);
                    Assert.IsAssignableFrom<IInvokeProvider>(peer.GetPattern(PatternInterface.Invoke)).Invoke();
                }
                catch (Exception ex) { failure = ex; dialog.Close(); }
                finally { closed.TrySetResult(); }
            }, DispatcherPriority.ApplicationIdle);
            opener.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await closed.Task;
            if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
            Assert.Single(service.Launched);
            Assert.Equal(UpdateRowStatus.Interrupted, row.Status);
        }
        finally { owner.Close(); }
    });

    [Fact]
    public void Classifier_separates_cancellation_unconfirmed_active_restart_and_undetermined()
    {
        var closedResult = new ProcessRunResult { ExitCode = 0, Observation = WinGetOperationFixture.Complete };
        var closed = WinGetAttemptDecision.Evaluate(closedResult, null, "2.0", verifyInventory: true, identityPersisted: true);
        Assert.True(closed.IsClosedUnconfirmed);
        Assert.Equal(UpdateDiagnosticKind.CompletedUnconfirmed,
            UpdateDiagnosticClassifier.ClassifyInterrupted(closed, closedResult, cancellationRequested: false));

        var cancelled = new WinGetAttemptDecision(WinGetAttemptStatus.Cancelled, true, false, WinGetPendingReason.Interrupted);
        Assert.Equal(UpdateDiagnosticKind.CancelledOrInterrupted,
            UpdateDiagnosticClassifier.ClassifyInterrupted(cancelled, new ProcessRunResult { ExitCode = 0 }, cancellationRequested: true));

        var interruptedResult = new ProcessRunResult { HasExitCode = false, Interrupted = true };
        var interrupted = new WinGetAttemptDecision(WinGetAttemptStatus.Inconclusive, true, false, WinGetPendingReason.Interrupted);
        Assert.Equal(UpdateDiagnosticKind.CancelledOrInterrupted,
            UpdateDiagnosticClassifier.ClassifyInterrupted(interrupted, interruptedResult, cancellationRequested: false));

        var active = new WinGetAttemptDecision(WinGetAttemptStatus.Succeeded, true, false, WinGetPendingReason.Active);
        Assert.Equal(UpdateDiagnosticKind.OperationActive,
            UpdateDiagnosticClassifier.ClassifyInterrupted(active, interruptedResult, cancellationRequested: false));

        var restart = new WinGetAttemptDecision(WinGetAttemptStatus.Inconclusive, true, true, WinGetPendingReason.RestartRequired);
        Assert.Equal(UpdateDiagnosticKind.RestartPending,
            UpdateDiagnosticClassifier.ClassifyInterrupted(restart, new ProcessRunResult { ExitCode = 3010 }, cancellationRequested: false));

        var undetermined = new WinGetAttemptDecision(WinGetAttemptStatus.Inconclusive, true, false, WinGetPendingReason.TerminationUnverified);
        Assert.Equal(UpdateDiagnosticKind.ResultUndetermined,
            UpdateDiagnosticClassifier.ClassifyInterrupted(undetermined, new ProcessRunResult { HasExitCode = false }, cancellationRequested: false));
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    [InlineData("es-ES")]
    public Task Interrupted_diagnostics_are_localized_and_use_evidence_based_recommendations(string language) =>
        WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply(language);
            var loc = LocalizationService.Current;
            var cases = new (UpdatePackageResult Attempt, string Result, string Reason, string Advice)[]
            {
                (Attempt(UpdateDiagnosticKind.CancelledOrInterrupted, cancellation: true),
                    Prefix + "Result.CancelledOrInterrupted", Prefix + "Reason.CancellationRequested", Prefix + "Advice.CancellationRequested"),
                (Attempt(UpdateDiagnosticKind.CancelledOrInterrupted),
                    Prefix + "Result.CancelledOrInterrupted", Prefix + "Reason.Interrupted", Prefix + "Advice.Interrupted"),
                (Attempt(UpdateDiagnosticKind.CompletedUnconfirmed, exitCode: 0),
                    Prefix + "Result.CompletedUnconfirmed", Prefix + "Reason.CompletedUnconfirmed", Prefix + "Advice.CompletedUnconfirmed"),
                (Attempt(UpdateDiagnosticKind.OperationActive),
                    Prefix + "Result.Undetermined", Prefix + "Reason.OperationActive", Prefix + "Advice.OperationActive"),
                (Attempt(UpdateDiagnosticKind.RestartPending),
                    Prefix + "Result.Undetermined", Prefix + "Reason.RestartPending", Prefix + "Advice.RestartPending"),
                (Attempt(UpdateDiagnosticKind.ResultUndetermined),
                    Prefix + "Result.Undetermined", Prefix + "Reason.Undetermined", Prefix + "Advice.Undetermined"),
            };
            foreach (var (attempt, result, reason, advice) in cases)
            {
                string? clipboard = null;
                var model = new UpdateFailureViewModel(attempt, value => clipboard = value);
                Assert.False(model.IsFailure);
                Assert.Equal(loc[result], model.Result);
                Assert.Equal(loc[reason], model.Reason);
                Assert.Equal(loc[advice], model.Recommendation);
                Assert.False(model.Result.Contains(Prefix, StringComparison.Ordinal));
                Assert.False(model.Reason.Contains(Prefix, StringComparison.Ordinal));
                Assert.False(model.Recommendation.Contains(Prefix, StringComparison.Ordinal));
                model.CopyDetailsCommand.Execute(null);
                Assert.NotNull(clipboard);
                Assert.Contains(model.Result, clipboard);
                Assert.Contains(model.Reason, clipboard);
                Assert.Contains(model.Recommendation, clipboard);
                Assert.DoesNotContain("private", clipboard);
                Assert.DoesNotContain("example.test", clipboard);
            }
            return Task.CompletedTask;
        });

    private static UpdatePackageResult Attempt(UpdateDiagnosticKind kind, bool cancellation = false, int? exitCode = null) =>
        new("Stirling PDF", "StirlingTools.StirlingPDF", "Interrompida", "Detalhe da operação",
            "C:\\Users\\fixture\\log.txt\nhttps://example.test/?token=private\npassword=private",
            "3.6.0", "3.6.1", exitCode) { DiagnosticKind = kind, CancellationRequested = cancellation };

    private static async Task Capture(FrameworkElement element, string name)
    {
        var directory = Environment.GetEnvironmentVariable("WINCORE_112_SCREENSHOTS");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        await Task.Delay(180);
        element.UpdateLayout();
        var bounds = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
        if (bounds.Width < 1 || bounds.Height < 1) return;
        var image = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height), 96, 96, PixelFormats.Pbgra32);
        var frame = new DrawingVisual();
        using (var drawing = frame.RenderOpen())
        {
            drawing.DrawRectangle((Brush)Application.Current.FindResource("WindowBgBrush"), null, bounds);
            drawing.DrawRectangle(new VisualBrush(element)
            {
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds,
            }, null, bounds);
        }
        image.Render(frame);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(directory, name + ".png"));
        png.Save(file);
    }

    private static IEnumerable<Button> Buttons(DependencyObject element)
    {
        if (element is Button button) yield return button;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
            foreach (var child in Buttons(VisualTreeHelper.GetChild(element, index))) yield return child;
    }

    private sealed class InterruptedWinGet : IWinGetService
    {
        public List<string> Launches { get; } = [];
        public string? ExecutablePath => null;
        public WinGetAvailability? LastDetection => null;
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetAvailability { IsInstalled = true });
        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetScanResult
            {
                Packages =
                [
                    new WinGetPackage { Name = "Aplicativo com falha", Id = "Fixture.Failure", InstalledVersion = "1.0", AvailableVersion = "2.0", Source = "winget" },
                    new WinGetPackage { Name = "Aplicativo com resultado incerto", Id = "Fixture.Uncertain", InstalledVersion = "3.6.0", AvailableVersion = "3.6.1", Source = "winget" },
                ],
            });
        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken)
        {
            Launches.Add(package.Id);
            return Task.FromResult(package.Id == "Fixture.Failure"
                ? new ProcessRunResult { ExitCode = unchecked((int)0x8A150010) }
                : new ProcessRunResult { HasExitCode = false });
        }
    }
}
