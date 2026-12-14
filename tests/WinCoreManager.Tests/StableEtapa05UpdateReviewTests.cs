using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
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

public sealed class StableEtapa05UpdateReviewTests
{
    private static WinGetPackage Package(string name, string id, string installed, string available, string source = "winget") => new()
    {
        Name = name,
        Id = id,
        InstalledVersion = installed,
        AvailableVersion = available,
        Source = source,
    };

    [Fact]
    public async Task Single_selected_app_omits_numbering_and_trailing_separator()
    {
        await WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply("pt-BR");
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
            var package = Package("Waves Central", "WavesAudio.WavesCentral", "1.6.7.2", "17.1.8.349178");
            var vm = new UpdateBatchReviewViewModel([package]);
            var window = new UpdateBatchReviewWindow(vm)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                Opacity = 0,
            };
            try
            {
                window.Show();
                window.UpdateLayout();

                Assert.Equal(1, vm.SelectedCount);
                Assert.False(vm.ShowNumbers);
                Assert.Equal("Revisar atualizações (1)", window.Title);
                var heading = Assert.IsType<TextBlock>(window.FindName("ReviewHeading"));
                Assert.Equal("Revisar atualizações (1)", heading.Text);

                var list = Assert.IsType<ItemsControl>(window.FindName("PackagesList"));
                var containers = ItemRoots(list);
                var root = Assert.Single(containers);
                var indexBlock = Descendants<TextBlock>(root).First();
                Assert.Equal(Visibility.Collapsed, indexBlock.Visibility);

                var lines = Descendants<TextBlock>(root).Where(tb => tb.Inlines.Count > 1).ToArray();
                Assert.Equal(2, lines.Length);

                var firstLine = lines[0].Inlines.OfType<Run>().ToArray();
                Assert.Equal("Waves Central", firstLine[0].Text);
                Assert.Equal(FontWeights.Bold, firstLine[0].FontWeight);
                Assert.Equal(" (", firstLine[1].Text);
                Assert.Equal("WavesAudio.WavesCentral", firstLine[2].Text);
                Assert.Equal(FontWeights.Normal, firstLine[2].FontWeight);
                Assert.Equal(")", firstLine[3].Text);

                var secondLine = lines[1].Inlines.OfType<Run>().ToArray();
                Assert.Equal("1.6.7.2", secondLine[0].Text);
                Assert.Equal(FontWeights.Normal, secondLine[0].FontWeight);
                Assert.Equal(" \u2192 ", secondLine[1].Text);
                Assert.Equal("17.1.8.349178", secondLine[2].Text);
                Assert.Equal(FontWeights.Bold, secondLine[2].FontWeight);
                Assert.Equal(BrushColor("AccentTextBrush"), ((SolidColorBrush)secondLine[2].Foreground).Color);

                var separator = Descendants<Border>(root).Single();
                Assert.Equal(Visibility.Collapsed, separator.Visibility);

                Assert.DoesNotContain(Descendants<TextBlock>(window), tb =>
                    tb.Text.Contains("winget", StringComparison.OrdinalIgnoreCase) ||
                    tb.Inlines.OfType<Run>().Any(r => r.Text.Contains("winget", StringComparison.OrdinalIgnoreCase)));
            }
            finally
            {
                window.Close();
                ThemeResources.Install(Application.Current.Resources, AppTheme.Light);
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Multiple_selected_apps_show_sequential_numbers_hierarchy_accent_and_internal_separators_only()
    {
        await WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply("pt-BR");
            ThemeResources.Install(Application.Current.Resources, AppTheme.Light);
            WinGetPackage[] packages =
            [
                Package("Waves Central", "WavesAudio.WavesCentral", "1.6.7.2", "17.1.8.349178"),
                Package("Photoshop", "Adobe.Photoshop", "1.8", "1.9"),
                Package("Stirling PDF", "StirlingTools.StirlingPDF", "3.6.0", "3.6.1"),
            ];
            var vm = new UpdateBatchReviewViewModel(packages);
            var window = new UpdateBatchReviewWindow(vm)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                Opacity = 0,
            };
            try
            {
                window.Show();
                window.UpdateLayout();

                Assert.Equal(3, vm.SelectedCount);
                Assert.True(vm.ShowNumbers);
                Assert.Equal("Revisar atualizações (3)", window.Title);

                var list = Assert.IsType<ItemsControl>(window.FindName("PackagesList"));
                var roots = ItemRoots(list);
                Assert.Equal(3, roots.Count);

                for (var i = 0; i < roots.Count; i++)
                {
                    var root = roots[i];
                    var numberBlock = Descendants<TextBlock>(root).First();
                    Assert.Equal(Visibility.Visible, numberBlock.Visibility);
                    Assert.Equal($"{i + 1}.", numberBlock.Text);

                    var lines = Descendants<TextBlock>(root).Where(tb => tb.Inlines.Count > 1).ToArray();
                    Assert.Equal(2, lines.Length);

                    var nameAndId = lines[0].Inlines.OfType<Run>().ToArray();
                    Assert.Equal(packages[i].Name, nameAndId[0].Text);
                    Assert.Equal(FontWeights.Bold, nameAndId[0].FontWeight);
                    Assert.Equal(packages[i].Id, nameAndId[2].Text);
                    Assert.Equal(FontWeights.Normal, nameAndId[2].FontWeight);

                    var versions = lines[1].Inlines.OfType<Run>().ToArray();
                    Assert.Equal(packages[i].InstalledVersion, versions[0].Text);
                    Assert.Equal(FontWeights.Normal, versions[0].FontWeight);
                    Assert.Equal(packages[i].AvailableVersion, versions[2].Text);
                    Assert.Equal(FontWeights.Bold, versions[2].FontWeight);
                    Assert.Equal(BrushColor("AccentTextBrush"), ((SolidColorBrush)versions[2].Foreground).Color);

                    var separator = Descendants<Border>(root).Single();
                    Assert.Equal(i < roots.Count - 1 ? Visibility.Visible : Visibility.Collapsed, separator.Visibility);
                }

                Assert.DoesNotContain(Descendants<TextBlock>(window), tb =>
                    tb.Inlines.OfType<Run>().Any(r => r.Text.Contains("(winget", StringComparison.OrdinalIgnoreCase)));
            }
            finally
            {
                window.Close();
                ThemeResources.Install(Application.Current.Resources, AppTheme.Light);
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Long_identifiers_unknown_versions_and_many_apps_wrap_scroll_and_keep_buttons_accessible()
    {
        await WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply("pt-BR");
            var packages = new List<WinGetPackage>
            {
                Package(
                    "Aplicativo Corporativo com Nome Muito Extenso Para Testar Quebra de Linha Sem Cortes",
                    "Enterprise.Organization.Very.Long.Package.Identifier.WithoutSpaces.ComponentName",
                    "Unknown",
                    "2026.12.14.999999-rc.1+build.42"),
            };
            for (var i = 2; i <= 24; i++)
            {
                packages.Add(Package($"App Ferramenta {i}", $"Vendor.AppTool{i}", $"1.0.{i}", $"2.0.{i}"));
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
                Assert.True(viewport.Contains(Bounds(cancel, contentRoot)), "CancelButton must remain inside window viewport.");
                Assert.True(viewport.Contains(Bounds(confirm, contentRoot)), "ConfirmButton must remain inside window viewport.");

                var list = Assert.IsType<ItemsControl>(window.FindName("PackagesList"));
                var firstRoot = ItemRoots(list).First();
                var textBlocks = Descendants<TextBlock>(firstRoot).Where(tb => tb.Inlines.Count > 1).ToArray();
                foreach (var tb in textBlocks)
                {
                    Assert.Equal(TextWrapping.Wrap, tb.TextWrapping);
                    var bounds = Bounds(tb, scroll);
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

    [Theory]
    [InlineData("pt-BR", "Revisar atualizações (2)", "Iniciar atualizações", "Cancelar", "Desconhecida")]
    [InlineData("en-US", "Review updates (2)", "Start updates", "Cancel", "Unknown")]
    [InlineData("es-ES", "Revisar actualizaciones (2)", "Iniciar actualizaciones", "Cancelar", "Desconocido")]
    public async Task Window_localizes_title_buttons_and_unknown_versions_across_all_three_languages(
        string language, string expectedTitle, string expectedConfirm, string expectedCancel, string expectedUnknown)
    {
        await WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply(language);
            WinGetPackage[] packages =
            [
                Package("Battle.net", "Blizzard.BattleNet", "Unknown", "2.40.0"),
                Package("Git", "Git.Git", "2.47.0", "2.47.1"),
            ];
            var vm = new UpdateBatchReviewViewModel(packages);
            var window = new UpdateBatchReviewWindow(vm)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                Opacity = 0,
            };
            try
            {
                window.Show();
                window.UpdateLayout();

                Assert.Equal(expectedTitle, window.Title);
                Assert.Equal(expectedTitle, Assert.IsType<TextBlock>(window.FindName("ReviewHeading")).Text);
                Assert.Equal(expectedConfirm, Assert.IsType<Button>(window.FindName("ConfirmButton")).Content);
                Assert.Equal(expectedCancel, Assert.IsType<Button>(window.FindName("CancelButton")).Content);
                Assert.Equal(expectedUnknown, vm.Items[0].InstalledVersion);
                Assert.Equal("2.40.0", vm.Items[0].AvailableVersion);
                Assert.Equal(expectedTitle, AutomationProperties.GetName(Assert.IsType<ScrollViewer>(window.FindName("PackagesScroll"))));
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
            var service = new RecordingWinGet(launched);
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

    [Fact]
    public async Task Window_renders_non_blank_across_themes_and_render_scales()
    {
        await WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply("pt-BR");
            WinGetPackage[] packages =
            [
                Package("Waves Central", "WavesAudio.WavesCentral", "1.6.7.2", "17.1.8.349178"),
                Package("Photoshop", "Adobe.Photoshop", "1.8", "1.9"),
            ];
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                ThemeResources.Install(Application.Current.Resources, theme);
                var window = new UpdateBatchReviewWindow(new UpdateBatchReviewViewModel(packages))
                {
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    Opacity = 0,
                };
                try
                {
                    window.Show();
                    window.UpdateLayout();
                    var root = (FrameworkElement)window.Content;
                    foreach (var scale in new[] { 1.0, 1.25, 1.5 })
                    {
                        var width = Math.Max(1, (int)Math.Ceiling(root.ActualWidth * scale));
                        var height = Math.Max(1, (int)Math.Ceiling(root.ActualHeight * scale));
                        var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                        var visual = new DrawingVisual();
                        using (var drawing = visual.RenderOpen())
                        {
                            drawing.DrawRectangle((Brush)Application.Current.FindResource("WindowBgBrush"), null,
                                new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                            drawing.DrawRectangle(new VisualBrush(root)
                            {
                                ViewboxUnits = BrushMappingMode.Absolute,
                                Viewbox = new Rect(0, 0, root.ActualWidth, root.ActualHeight),
                            }, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                        }
                        bitmap.Render(visual);
                        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
                        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
                        Assert.Contains(Enumerable.Range(0, pixels.Length / 4), idx => pixels[idx * 4 + 3] != 0);
                    }
                }
                finally { window.Close(); }
            }
            ThemeResources.Install(Application.Current.Resources, AppTheme.Light);
            return Task.CompletedTask;
        });
    }

    private sealed class RecordingWinGet(List<string> launched) : IWinGetService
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
                    Package("App One", "Vendor.One", "1.0", "2.0"),
                    Package("App Two", "Vendor.Two", "1.0", "2.0"),
                    Package("App Three", "Vendor.Three", "3.0", "4.0"),
                ],
            });

        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken)
        {
            launched.Add(package.Id);
            return Task.FromResult(new ProcessRunResult { ExitCode = 0 });
        }
    }

    private static List<FrameworkElement> ItemRoots(ItemsControl control)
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

    private static Color BrushColor(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;

    private static Rect Bounds(FrameworkElement element, UIElement ancestor) =>
        new(element.TranslatePoint(new Point(0, 0), ancestor), element.RenderSize);

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
