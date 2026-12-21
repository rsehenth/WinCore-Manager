using System.IO;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.DiskSpace;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class DiskSpacePresentationTests
{
    [Fact]
    public void Map_scale_is_deterministic_for_equal_zero_single_and_extreme_sizes()
    {
        var scale = new DiskMapScale(1, 1024);
        long[] sizes = [1024, 160, 50, 16, 4, 1];
        Assert.Equal(Enumerable.Range(0, 6), sizes.Select(scale.Band));
        Assert.Equal(scale.Band(32), new DiskMapScale(1, 1024).Band(32));
        Assert.Equal(5, scale.Band(0));
        Assert.Equal(0, new DiskMapScale(7, 7).Band(7));
        Assert.Equal(0, new DiskMapScale(1, long.MaxValue).Band(long.MaxValue));
        Assert.Equal(5, new DiskMapScale(long.MaxValue - 2, long.MaxValue).Band(long.MaxValue - 2));
        Assert.InRange(new DiskMapScale(long.MaxValue - 2, long.MaxValue).Band(long.MaxValue - 1), 1, 4);

        var root = new DiskDirectory(@"C:\", null);
        root.Add("zero");
        var empty = DiskSpaceLayout.Items(root, [new(root, "empty.txt", 0, 0, 0)]);
        var bounds = new Rect(0, 0, 100, 100);
        Assert.Empty(empty);
        Assert.Empty(DiskSpaceLayout.Arrange(empty, bounds));
        Assert.Equal(0, DiskSpaceLayout.Arrange([new(null, null, 0)], bounds)[0].Width);
        Assert.Equal(bounds, Assert.Single(DiskSpaceLayout.Arrange([new(null, null, 1)], bounds)));

        var cells = DiskSpaceLayout.Arrange([new(null, null, long.MaxValue), new(null, null, 2), new(null, null, 1)], bounds);
        Assert.True(cells[2].Width * cells[2].Height > 0);
        Assert.Equal(2, cells[1].Width * cells[1].Height / (cells[2].Width * cells[2].Height), 10);
    }

    [Fact]
    public void Map_preserves_proportions_and_groups_remaining_bytes()
    {
        var root = new DiskDirectory(@"C:\", null) { LogicalBytes = 1000 };
        for (var i = 0; i < 40; i++)
            root.Add($"folder-{i:00}").LogicalBytes = 20;
        DiskFile[] ranking = [new(root, "large.zip", 100, 96, 0), new(root, "small.txt", 20, 20, 0)];
        var items = DiskSpaceLayout.Items(root, ranking);
        Assert.Equal(DiskSpaceLayout.MapLimit, items.Length);
        Assert.Equal(1000, items.Sum(item => item.Bytes));
        Assert.Equal(300, Assert.Single(items, item => item.Target is null).Bytes);
        var area = new Rect(0, 0, 600, 300);
        var bounds = DiskSpaceLayout.Arrange(items, area);
        for (var i = 0; i < bounds.Length; i++)
        {
            Assert.True(area.Contains(bounds[i]));
            Assert.Equal(items[i].Bytes * 180, bounds[i].Width * bounds[i].Height, 4);
            for (var j = 0; j < i; j++)
            {
                var intersection = Rect.Intersect(bounds[i], bounds[j]);
                Assert.True(intersection.IsEmpty || intersection.Width * intersection.Height < 0.00001);
            }
        }
        Assert.Equal("large.zip", Assert.Single(DiskSpaceLayout.FilterFiles(ranking, "LARGE", ".ZIP")).Name);
    }

    [Theory]
    [InlineData(AppTheme.Dark, "pt-BR", 960)]
    [InlineData(AppTheme.Light, "en-US", 610)]
    public Task Window_browses_folders_filters_ranks_and_routes_actions(AppTheme theme, string language, int width) =>
        WpfTestThread.Run(async () =>
        {
            var previousTheme = ThemeResources.Current;
            ThemeResources.Install(Application.Current.Resources, theme);
            LocalizationService.Current.Apply(language);
            var drive = new DiskVolume(@"C:\", "Fixture", "fixed", 10_000, 2_000);
            var opened = (DiskDirectory?)null;
            var openedFile = (DiskFile?)null;
            var copied = "";
            var scans = 0;
            var window = new DiskSpaceWindow(() => [drive], (selected, _, _) =>
            {
                Interlocked.Increment(ref scans);
                return Result(selected);
            }, (_, folder, file) =>
            {
                opened = folder;
                openedFile = file;
                return true;
            }, path => copied = path)
            {
                Width = width,
                Height = 550,
            };

            try
            {
                window.Show();
                await Until(() => Control<Button>(window, "StartButton").IsEnabled);
                Assert.Equal(0, Volatile.Read(ref scans));
                Assert.Equal(drive, Control<ComboBox>(window, "VolumePicker").SelectedItem);
                Assert.Equal(language == "en-US" ? "Advanced Space Analysis" : "Análise Avançada de Espaço", window.Title);
                Click(window, "StartButton");
                await Until(() => Control<Grid>(window, "ResultArea").IsVisible);

                var map = Control<Canvas>(window, "SpaceMap");
                var folderTile = map.Children.OfType<Button>().First();
                var tooltip = Assert.IsType<TextBlock>(folderTile.ToolTip).Text;
                Assert.Contains(@"C:\Projects", tooltip);
                Assert.Contains(LocalizationService.Current["DiskSpace.Folder"], tooltip);
                Assert.Contains("Projects", AutomationProperties.GetName(folderTile));
                Assert.Equal(80, Control<ProgressBar>(window, "VolumeBar").Value);
                var legend = Control<StackPanel>(window, "MapLegend").Children.OfType<Border>().ToArray();
                var keys = DiskMapScale.BrushKeys.ToArray();
                Assert.Equal(6, legend.Length);
                Assert.Equal(keys.Select(key => ColorOf(window.FindResource(key))), legend.Select(item => ColorOf(item.Background)));
                Assert.Equal(ColorOf(legend[0].Background), ColorOf(folderTile.Background));
                Assert.Equal(ColorOf(legend[^1].Background), ColorOf(map.Children.OfType<Button>().Last().Background));
                Assert.All(legend, item => Assert.True(Contrast(ColorOf(item.Background), ColorOf(folderTile.Foreground)) >= 4.5));
                var used = Control<TextBlock>(window, "UsedText");
                var capacity = Control<TextBlock>(window, "TotalText");
                var free = Control<TextBlock>(window, "FreeText");
                Assert.Equal(ColorOf(capacity.Foreground), ColorOf(free.Foreground));
                Assert.NotEqual(ColorOf(capacity.Foreground), ColorOf(used.Foreground));
                Assert.True(Contrast(ColorOf(used.Foreground), ColorOf(window.FindResource("CardBgBrush"))) >= 4.5);

                folderTile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(@"C:\Projects", Control<TextBlock>(window, "CurrentPath").Text);
                Assert.Equal(@"C:\Projects", Control<TextBlock>(window, "SelectionText").Text);
                Assert.True(Control<Button>(window, "UpButton").IsEnabled);
                var rankedTile = Assert.Single(map.Children.OfType<Button>(), button => ((DiskMapItem)button.Tag).File is not null);
                Assert.Contains(LocalizationService.Current["DiskSpace.FilesKey"], Assert.IsType<TextBlock>(rankedTile.ToolTip).Text);
                var otherFolder = map.Children.OfType<Button>().Last();
                var fileIcon = IconData(rankedTile);
                Assert.NotEqual(fileIcon, IconData(otherFolder));
                rankedTile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(@"C:\Projects\movie.zip", Control<TextBlock>(window, "SelectionText").Text);
                Assert.Equal(new Thickness(3), rankedTile.BorderThickness);
                Click(window, "UpButton");
                Assert.Equal(@"C:\", Control<TextBlock>(window, "CurrentPath").Text);
                var tabs = Control<TabControl>(window, "ResultTabs");
                tabs.SelectedIndex = 1;
                window.UpdateLayout();
                Assert.Equal(2, Control<DataGrid>(window, "FolderGrid").Items.Count);
                Assert.NotNull(Control<TreeView>(window, "FolderTree").SelectedItem);
                var root = Assert.IsType<TreeViewItem>(Control<TreeView>(window, "FolderTree").ItemContainerGenerator.ContainerFromIndex(0));
                var branch = Assert.IsType<TreeViewItem>(root.ItemContainerGenerator.ContainerFromIndex(0));
                branch.IsExpanded = true;
                Assert.Single(branch.Items);
                branch.IsSelected = true;
                Assert.Equal(@"C:\Projects", Control<TextBlock>(window, "CurrentPath").Text);

                tabs.SelectedIndex = 2;
                var files = Control<DataGrid>(window, "FileGrid");
                Assert.Equal(100, files.Items.Count);
                Click(window, "MoreFilesButton");
                Assert.Equal(115, files.Items.Count);
                Control<TextBox>(window, "NameFilter").Text = "movie";
                Control<TextBox>(window, "ExtensionFilter").Text = ".ZIP";
                Assert.Single(files.Items);
                files.SelectedIndex = 0;
                Click(window, "CopyButton");
                Click(window, "ExplorerButton");
                Assert.Equal(@"C:\Projects\movie.zip", copied);
                Assert.Equal("Projects", opened?.Name);
                Assert.Equal("movie.zip", openedFile?.Name);
                Assert.Equal(1, Volatile.Read(ref scans));
            }
            finally
            {
                window.Close();
                ThemeResources.Install(Application.Current.Resources, previousTheme);
            }
        });

    [Theory]
    [InlineData(AppTheme.Dark, "pt-BR", 480, 400)]
    [InlineData(AppTheme.Light, "en-US", 1040, 738)]
    public Task Eta_is_localized_and_resets_on_scope_change_completion_cancellation_and_failure(
        AppTheme theme, string language, int width, int height) => WpfTestThread.Run(async () =>
    {
        var previousTheme = ThemeResources.Current;
        ThemeResources.Install(Application.Current.Resources, theme);
        LocalizationService.Current.Apply(language);
        var first = new DiskScanTarget(new(@"C:\", "First", "fixture-c", 10_000, 2_000));
        var second = new DiskScanTarget(new(@"D:\", "Second", "fixture-d", 10_000, 2_000));
        var runs = Channel.CreateUnbounded<ScanRun>();
        var window = new DiskSpaceWindow(new([first, second], true, false), (_, report, token) =>
        {
            var completion = new TaskCompletionSource<DiskAnalysisResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            runs.Writer.TryWrite(new(report, completion));
            return completion.Task.WaitAsync(token).GetAwaiter().GetResult();
        }) { Width = width, Height = height, ShowActivated = false };
        var eta = Control<TextBlock>(window, "EtaText");
        var value = Control<System.Windows.Documents.Run>(window, "EtaValue");
        var english = language == "en-US";
        var calculating = english ? "Calculating estimate..." : "Calculando estimativa...";
        var unavailable = english ? "Estimate unavailable" : "Estimativa indisponível";
        var start = Control<Button>(window, "RefreshButton");
        try
        {
            window.Show();
            var run = await NextRun();
            Assert.True(eta.IsVisible);
            Assert.Equal(english ? "Estimated time remaining" : "Tempo restante estimado", ((System.Windows.Documents.Run)eta.Inlines.FirstInline).Text);
            Assert.Equal(calculating, value.Text);
            window.UpdateLayout();
            Assert.True(eta.ActualWidth > 0 && eta.ActualHeight > 0);
            Assert.IsType<string>(eta.ToolTip);

            run.Progress(Progress(first, 1, 5));
            await Until(() => value.Text == unavailable);
            run.Progress(Progress(second, 2, 6));
            await Until(() => value.Text == calculating);
            SupplyWork(run, second, 2, 6);
            await Until(() => value.Text == "00:00:08");
            run.Completion.SetResult(new([Result(first.Volume), Result(second.Volume)], [], true, null, TimeSpan.FromSeconds(9)));
            await Until(() => start.IsEnabled);
            Assert.False(eta.IsVisible);
            window.UpdateLayout();
            var picker = Control<ComboBox>(window, "VolumePicker");
            var viewport = Control<ScrollViewer>(window, "OverviewScroll");
            var header = Control<Border>(window, "AnalysisControls");
            Assert.True(viewport.ViewportHeight > 52,
                $"Viewport: {viewport.ViewportHeight}, control panel: {header.ActualHeight}, picker: {picker.ActualWidth}.");
            picker.SelectedIndex = 1;
            Assert.Equal(second.Volume, picker.SelectedItem);
            Assert.Empty(value.Text);

            Click(window, "RefreshButton");
            run = await NextRun();
            Assert.Equal(calculating, value.Text);
            SupplyWork(run, second, 2, 1);
            await Until(() => value.Text == "00:00:08");
            Click(window, "CancelButton");
            Assert.False(eta.IsVisible);
            run.Progress(Progress(second, 2, 4, new(30, 100)));
            await Until(() => start.IsEnabled);
            Assert.Empty(value.Text);
            Assert.Equal(LocalizationService.Current["DiskSpace.Cancelled"], Control<TextBlock>(window, "StatusText").Text);

            Click(window, "RefreshButton");
            run = await NextRun();
            Assert.Equal(calculating, value.Text);
            SupplyWork(run, second, 2, 1);
            await Until(() => value.Text == "00:00:08");
            run.Completion.SetException(new IOException("Synthetic scan failure."));
            await Until(() => start.IsEnabled);
            Assert.False(eta.IsVisible);
            Assert.Empty(value.Text);
            Assert.Equal(LocalizationService.Current["DiskSpace.Unavailable"], Control<TextBlock>(window, "StatusText").Text);
        }
        finally
        {
            window.Close();
            ThemeResources.Install(Application.Current.Resources, previousTheme);
        }

        Task<ScanRun> NextRun() => runs.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        static void SupplyWork(ScanRun run, DiskScanTarget target, int number, int offset)
        {
            for (var i = 0; i <= 2; i++)
                run.Progress(Progress(target, number, offset + i, new(i * 10, 100)));
        }

        static DiskAnalysisProgress Progress(DiskScanTarget target, int number, int elapsed, DiskEtaWork? work = null) =>
            new(target, number, 2, 10, 1, 100, TimeSpan.FromSeconds(elapsed), [], []) { EtaWork = work };
    });

    [Fact]
    public Task Close_waits_until_cancelled_scan_releases_the_worker() => WpfTestThread.Run(async () =>
    {
        var drive = new DiskVolume(@"C:\", "Fixture", "fixed", null, null);
        using var started = new ManualResetEventSlim();
        using var cancelled = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var window = new DiskSpaceWindow(() => [drive], (_, progress, token) =>
        {
            progress?.Invoke(new(21, 2, 0, 0, 0, 0, 0, 12, 4, TimeSpan.FromSeconds(1)));
            started.Set();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(6));
            cancelled.Set();
            release.Wait(TimeSpan.FromSeconds(6));
            token.ThrowIfCancellationRequested();
            return Result(drive);
        });
        window.Show();
        try
        {
            await Until(() => Control<Button>(window, "StartButton").IsEnabled);
            Click(window, "StartButton");
            await Until(() => started.IsSet && Control<TextBlock>(window, "StatusText").Text.Contains("21"));
            Assert.True(Control<ProgressBar>(window, "ScanProgress").IsVisible);
            Assert.False(Control<ComboBox>(window, "VolumePicker").IsEnabled);
            Click(window, "CancelButton");
            await Until(() => cancelled.IsSet);
            window.Close();
            Assert.True(window.IsVisible);
            release.Set();
            await Until(() => !window.IsVisible);
        }
        finally
        {
            release.Set();
            if (window.IsVisible)
                window.Close();
        }
    });

    [Fact]
    public Task Cleanup_button_opens_configuration_without_starting_a_scan() => WpfTestThread.Run(() =>
    {
        LocalizationService.Current.Apply("pt-BR");
        var page = new CleanupPage();
        var owner = new Window { Content = page, Width = 780, Height = 600, ShowInTaskbar = false };
        owner.Show();
        try
        {
            var button = Assert.IsType<Button>(page.FindName("AnalyzeSpaceButton"));
            Assert.Equal("Análise Avançada de Espaço", AutomationProperties.GetName(button));
            DiskAnalysisDialog? shown = null;
            owner.Dispatcher.BeginInvoke(new Action(() =>
            {
                shown = owner.OwnedWindows.OfType<DiskAnalysisDialog>().SingleOrDefault();
                shown?.Close();
            }));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.NotNull(shown);
            Assert.Null(shown.Options);
            Assert.Empty(owner.OwnedWindows.OfType<DiskSpaceWindow>());
        }
        finally { owner.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task Card_icon_follows_the_real_analysis_through_navigation_cancel_and_completion() => WpfTestThread.Run(async () =>
    {
        var target = new DiskScanTarget(new(@"C:\", "First", "fixture-c", 10_000, 2_000));
        var runs = Channel.CreateUnbounded<ScanRun>();
        using var release = new ManualResetEventSlim();
        var page = new CleanupPage();
        var owner = new Window { Content = page, Width = 780, Height = 600, ShowInTaskbar = false, ShowActivated = false };
        owner.Show();
        var icon = Assert.IsType<ModuleActivityIcon>(page.FindName("DiskActivityIcon"));
        var window = new DiskSpaceWindow(new([target], true, false), (_, report, token) =>
        {
            var completion = new TaskCompletionSource<DiskAnalysisResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            runs.Writer.TryWrite(new(report, completion));
            try { return completion.Task.WaitAsync(token).GetAwaiter().GetResult(); }
            finally { if (token.IsCancellationRequested) release.Wait(TimeSpan.FromSeconds(6)); } // o worker demora a soltar
        }) { Owner = owner, ShowActivated = false };
        try
        {
            Assert.Equal(ModuleActivity.Idle, icon.Activity);
            window.Show();
            var run = await runs.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            await Until(() => window.Activity.Value == ModuleActivity.Working);

            // Voltar à página com a análise ainda aberta: o ícone relê o estado real.
            owner.Content = null;
            owner.Content = page;
            await Until(() => icon.Activity == ModuleActivity.Working);

            // Pedir cancelamento não encerra a atividade: ela termina quando o worker termina.
            Click(window, "CancelButton");
            await Until(() => !Control<Button>(window, "CancelButton").IsEnabled);
            Assert.Equal(ModuleActivity.Working, icon.Activity);
            release.Set();
            await Until(() => icon.Activity == ModuleActivity.Stopped);

            Click(window, "RefreshButton");
            run = await runs.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            await Until(() => icon.Activity == ModuleActivity.Working);
            run.Completion.SetResult(new([Result(target.Volume)], [], true, null, TimeSpan.FromSeconds(1)));
            await Until(() => icon.Activity == ModuleActivity.Completed);

            window.Close();
            Assert.Equal(ModuleActivity.Idle, icon.Activity);
        }
        finally
        {
            release.Set();
            if (window.IsVisible)
                window.Close();
            owner.Close();
        }
    });

    private static DiskScanResult Result(DiskVolume drive)
    {
        var root = new DiskDirectory(drive.Root, null) { LogicalBytes = 1000, FileCount = 115 };
        var projects = root.Add("Projects");
        projects.LogicalBytes = 840;
        projects.DirectBytes = 700;
        projects.Add("Archive").LogicalBytes = 140;
        root.Add("Other folder").LogicalBytes = 160;
        var files = new[] { new DiskFile(projects, "movie.zip", 700, 640, 0) }
            .Concat(Enumerable.Range(0, 114).Select(index => new DiskFile(root, $"sample{index:000}.txt", 0, 0, index))).ToArray();
        return new(drive, root, files, new(115, 4, 0, 0, 0, 0, 0, 1000, 900, TimeSpan.FromSeconds(3)));
    }

    private static T Control<T>(Window window, string name) => Assert.IsType<T>(window.FindName(name));

    private sealed record ScanRun(Action<DiskAnalysisProgress> Progress, TaskCompletionSource<DiskAnalysisResult> Completion);

    private static Geometry IconData(Button tile) =>
        Assert.IsType<System.Windows.Shapes.Path>(((DockPanel)((StackPanel)tile.Content).Children[0]).Children[0]).Data;

    private static Color ColorOf(object brush) => Assert.IsType<SolidColorBrush>(brush).Color;

    private static double Contrast(Color first, Color second)
    {
        var left = Luminance(first);
        var right = Luminance(second);
        return (Math.Max(left, right) + 0.05) / (Math.Min(left, right) + 0.05);

        static double Luminance(Color color) => 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        static double Linear(byte value)
        {
            var normalized = value / 255d;
            return normalized <= 0.04045 ? normalized / 12.92 : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }
    }

    private static void Click(Window window, string name) =>
        Control<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(20);

        Assert.True(condition());
    }
}
