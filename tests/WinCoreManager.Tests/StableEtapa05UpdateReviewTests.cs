using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class Updates14BTests
{
    private static WinGetPackage ReviewPackage(string name, string id, string installed, string available, string source = "winget") => new()
    {
        Name = name,
        Id = id,
        InstalledVersion = installed,
        AvailableVersion = available,
        Source = source,
    };

    [Fact]
    public async Task Long_identifiers_unknown_versions_and_many_apps_wrap_scroll_and_keep_buttons_accessible()
    {
        await WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply("pt-BR");
            var packages = new List<WinGetPackage>
            {
                ReviewPackage(
                    "Aplicativo Corporativo com Nome Muito Extenso Para Testar Quebra de Linha Sem Cortes",
                    "Enterprise.Organization.Very.Long.Package.Identifier.WithoutSpaces.ComponentName",
                    "Unknown",
                    "2026.12.14.999999-rc.1+build.42"),
            };
            for (var i = 2; i <= 24; i++)
            {
                packages.Add(ReviewPackage($"App Ferramenta {i}", $"Vendor.AppTool{i}", $"1.0.{i}", $"2.0.{i}"));
            }

            var vm = new UpdateBatchReviewViewModel(packages);
            var window = new UpdateBatchReviewWindow(vm)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                Opacity = 0,
                MaxHeight = 420,
                Width = 380,
            };
            try
            {
                window.Show();
                window.UpdateLayout();

                Assert.True(window.ActualWidth <= SystemParameters.WorkArea.Width + 0.5);
                Assert.True(window.ActualHeight <= SystemParameters.WorkArea.Height + 0.5);
                Assert.True(window.ActualHeight <= 420.5);

                var scroll = Assert.IsType<ScrollViewer>(window.FindName("PackagesScroll"));
                Assert.True(scroll.ScrollableHeight > 0, "Expected vertical scrolling for long list.");
                Assert.True(scroll.Focusable, "Scrollable list should become keyboard-focusable.");

                var cancel = Assert.IsType<Button>(window.FindName("CancelButton"));
                var confirm = Assert.IsType<Button>(window.FindName("ConfirmButton"));
                Assert.True(cancel.IsVisible && cancel.IsEnabled && cancel.IsCancel && cancel.IsDefault);
                Assert.True(confirm.IsVisible && confirm.IsEnabled && !confirm.IsDefault);

                var contentRoot = (FrameworkElement)window.Content;
                var viewport = new Rect(new Point(0, 0), contentRoot.RenderSize);
                Assert.True(viewport.Contains(ReviewBounds(cancel, contentRoot)), "CancelButton must remain inside window viewport.");
                Assert.True(viewport.Contains(ReviewBounds(confirm, contentRoot)), "ConfirmButton must remain inside window viewport.");

                var list = Assert.IsType<ItemsControl>(window.FindName("PackagesList"));
                var firstRoot = ReviewItemRoots(list).First();
                var textBlocks = ReviewDescendants<TextBlock>(firstRoot).Where(tb => tb.Inlines.Count > 1).ToArray();
                foreach (var tb in textBlocks)
                {
                    Assert.Equal(TextWrapping.Wrap, tb.TextWrapping);
                    var bounds = ReviewBounds(tb, scroll);
                    Assert.True(bounds.Right <= scroll.ViewportWidth + 1,
                        $"Wrapped text overflows viewport: right={bounds.Right}, viewport={scroll.ViewportWidth}");
                }
                Assert.Equal("Desconhecida", textBlocks[1].Inlines.OfType<Run>().First().Text);
            }
            finally
            {
                window.Close();
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Updates_command_opens_real_review_window_preserves_selection_and_runs_exact_packages_in_order()
    {
        await WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply("pt-BR");
            var launched = new List<string>();
            var service = new ReviewRecordingWinGet(launched);
            var settings = new TestSettings();
            var history = new FakeHistoryService();
            var store = WinGetOperationTests.ReviewStore(settings, () => WinGetOperationTests.BootBefore);
            var vm = new UpdatesViewModel(service, history, settings, store)
            {
                ReviewBatch = UpdatesViewModel.ShowBatchReview,
            };
            await vm.LoadCommand.ExecuteAsync(null);
            vm.Rows[0].IsSelected = true;
            vm.Rows[2].IsSelected = true;

            var page = new UpdatesPage { DataContext = vm };
            var owner = new Window
            {
                Content = page,
                Width = 1000,
                Height = 700,
                ShowInTaskbar = false,
                ShowActivated = true,
            };
            var previousMain = Application.Current.MainWindow;
            Application.Current.MainWindow = owner;
            try
            {
                owner.Show();
                await owner.Dispatcher.InvokeAsync(() => owner.UpdateLayout(), DispatcherPriority.ApplicationIdle);
                var reviewButton = Assert.IsType<Button>(page.FindName("ReviewUpdatesButton"));
                reviewButton.Focus();
                Assert.Same(reviewButton, FocusManager.GetFocusedElement(owner));

                // 1) Cancel via Esc keeps selection and launches nothing.
                Exception? modalFailure = null;
                _ = owner.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = Application.Current.Windows.OfType<UpdateBatchReviewWindow>().Single();
                    try
                    {
                        Assert.Same(owner, dialog.Owner);
                        var cancel = Assert.IsType<Button>(dialog.FindName("CancelButton"));
                        Assert.Same(cancel, FocusManager.GetFocusedElement(dialog));
                        var list = Assert.IsType<ItemsControl>(dialog.FindName("PackagesList"));
                        Assert.Equal(["Vendor.One", "Vendor.Three"],
                            list.Items.Cast<UpdateBatchReviewItem>().Select(item => item.Id));
                        AccessKeyManager.ProcessKey(PresentationSource.FromVisual(dialog), "\u001b", false);
                    }
                    catch (Exception ex)
                    {
                        modalFailure = ex;
                        dialog.Close();
                    }
                }, DispatcherPriority.ApplicationIdle);

                await vm.UpdateSelectedCommand.ExecuteAsync(null);
                if (modalFailure is not null) throw modalFailure;
                Assert.Empty(launched);
                Assert.True(vm.Rows[0].IsSelected);
                Assert.False(vm.Rows[1].IsSelected);
                Assert.True(vm.Rows[2].IsSelected);
                Assert.Equal(LocalizationService.Current["UpdateOperation.ReviewCancelled"], vm.StatusText);
                Assert.Same(reviewButton, FocusManager.GetFocusedElement(owner));
                Assert.True(vm.RefreshCommand.CanExecute(null));
                Assert.True(vm.UpdateSelectedCommand.CanExecute(null));

                // 2) Confirm via ConfirmButton executes exact packages in exact order.
                _ = owner.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = Application.Current.Windows.OfType<UpdateBatchReviewWindow>().Single();
                    var confirm = Assert.IsType<Button>(dialog.FindName("ConfirmButton"));
                    var peer = new ButtonAutomationPeer(confirm);
                    ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                }, DispatcherPriority.ApplicationIdle);

                await vm.UpdateSelectedCommand.ExecuteAsync(null);
                Assert.Equal(["Vendor.One", "Vendor.Three"], launched);
                Assert.Equal([UpdateRowStatus.Success, UpdateRowStatus.Idle, UpdateRowStatus.Success],
                    vm.Rows.Select(row => row.Status));
                Assert.True(vm.RefreshCommand.CanExecute(null));
                Assert.False(vm.CancelUpdateCommand.CanExecute(null));
            }
            finally
            {
                Application.Current.MainWindow = previousMain;
                owner.Close();
            }
        });
    }

    private sealed class ReviewRecordingWinGet(List<string> launched) : IWinGetService
    {
        public string? ExecutablePath => null;
        public WinGetAvailability? LastDetection { get; private set; }

        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default)
        {
            LastDetection = new WinGetAvailability { IsInstalled = true, Version = "1.12.0" };
            return Task.FromResult(LastDetection);
        }

        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetScanResult
            {
                Packages =
                [
                    ReviewPackage("App One", "Vendor.One", "1.0", "2.0"),
                    ReviewPackage("App Two", "Vendor.Two", "1.0", "2.0"),
                    ReviewPackage("App Three", "Vendor.Three", "3.0", "4.0"),
                ],
            });

        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken)
        {
            launched.Add(package.Id);
            return Task.FromResult(new ProcessRunResult { ExitCode = 0 });
        }
    }

    private static List<FrameworkElement> ReviewItemRoots(ItemsControl control)
    {
        var list = new List<FrameworkElement>();
        for (var i = 0; i < control.Items.Count; i++)
        {
            if (control.ItemContainerGenerator.ContainerFromIndex(i) is ContentPresenter presenter &&
                VisualTreeHelper.GetChildrenCount(presenter) > 0 &&
                VisualTreeHelper.GetChild(presenter, 0) is FrameworkElement root)
            {
                list.Add(root);
            }
        }
        return list;
    }

    private static Rect ReviewBounds(FrameworkElement element, UIElement ancestor) =>
        new(element.TranslatePoint(new Point(0, 0), ancestor), element.RenderSize);

    private static IEnumerable<T> ReviewDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in ReviewDescendants<T>(child)) yield return nested;
        }
    }
}
