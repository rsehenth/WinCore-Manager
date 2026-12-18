using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class AppCenter2WorkflowTests
{
    private sealed class HistoryProbe : IAppWinGet, IEssentialInstallationService
    {
        public Task<EssentialDetection> DetectAppAsync(string id, CancellationToken token) =>
            Task.FromResult(new EssentialDetection(EssentialState.NotInstalled));
        public Task<EssentialDetection> DetectAppAsync(WinGetPackage package, CancellationToken token) =>
            Task.FromResult(new EssentialDetection(EssentialState.NotInstalled));
        public Task<IReadOnlyDictionary<string, EssentialDetection>> DetectAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyDictionary<string, EssentialDetection>>(new Dictionary<string, EssentialDetection>());
        public Task<ProcessRunResult> InstallAppAsync(string id, Action<string, double?> stage,
            WinGetProcessControl control, CancellationToken token) => throw new NotSupportedException();
        public Task<ProcessRunResult> InstallAppAsync(WinGetPackage package, Action<string, double?> stage,
            WinGetProcessControl control, CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class RecordingHistory : IHistoryService
    {
        public List<HistoryRecord> Records { get; } = [];
        public int Queries { get; private set; }
        public int Writes { get; private set; }

        public Task AddAsync(HistoryRecord record)
        {
            Writes++;
            Records.Add(record);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter)
        {
            Queries++;
            return Task.FromResult<IReadOnlyList<HistoryRecord>>(Records
                .Where(record => filter.Type is null || record.Type == filter.Type)
                .ToArray());
        }

        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count)
        {
            Queries++;
            return Task.FromResult<IReadOnlyList<HistoryRecord>>(Records.TakeLast(count).ToArray());
        }

        public Task<int> ClearAsync()
        {
            Writes++;
            return Task.FromResult(0);
        }

        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff)
        {
            Writes++;
            return Task.FromResult(0);
        }
    }

    private static EssentialsViewModel CreateHistoryModel(RecordingHistory history)
    {
        var settings = new TestSettings();
        Directory.CreateDirectory(settings.DataDirectory);
        var store = new FunctionalStateStore(settings.DataDirectory);
        var probe = new HistoryProbe();
        return new EssentialsViewModel(new EssentialNavigation(_ => false), probe,
            new AppCenter(probe, history), new AppKitStore(store), null!);
    }

    private static HistoryRecord HistoryRecordSample(string name, HistoryStatus status, int index = 0) => new()
    {
        Type = HistoryType.AppInstall,
        Target = $"{name}.Package",
        Details = name,
        Status = status,
        Message = status == HistoryStatus.Success ? "Installed" : "Failed",
        VersionTo = "1.0",
        ExitCode = status == HistoryStatus.Success ? 0 : 1,
        Timestamp = new DateTimeOffset(2026, 12, 14, 10, index, 0, TimeSpan.FromHours(-3)),
    };

    private static string EmptyMessage() => LocalizationService.Current["AppHub.HistoryEmpty"];

    private static TextBlock HistoryEmptyText(DependencyObject root) =>
        HistoryDescendants<TextBlock>(root).Single(text => text.Text == EmptyMessage());

    private static HeaderedContentControl EmptyPanel(AppHubView page) =>
        HistoryDescendants<HeaderedContentControl>(page).Single(control => control.Header is TextBlock text && text.Text == EmptyMessage());

    private static Border HistoryCard(AppHubView page) =>
        (Border)VisualTreeHelper.GetParent(HistoryDescendants<DataGrid>(page).Single());

    private static void ShowHistory(AppHubPresentation hub, Window window)
    {
        hub.SelectedTab = 3;
        window.UpdateLayout();
    }

    [Fact]
    public async Task Empty_history_shows_the_full_message_without_the_data_grid_overlay()
    {
        await WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply("pt-BR");
            var model = CreateHistoryModel(new RecordingHistory());
            var hub = model.AppHub!;
            var page = new AppHubView { DataContext = hub };
            var window = new Window { Content = page, Width = 1080, Height = 720, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                ShowHistory(hub, window);

                var panel = EmptyPanel(page);
                var text = HistoryEmptyText(page);
                var card = HistoryCard(page);
                var grid = HistoryDescendants<DataGrid>(page).Single(item => ReferenceEquals(item.ItemsSource, hub.History));
                Assert.True(hub.IsHistoryEmpty);
                Assert.True(panel.IsVisible);
                Assert.True(text.IsVisible);
                Assert.False(card.IsVisible);
                Assert.False(grid.IsVisible);
                Assert.Empty(grid.Items);
                Assert.Equal(EmptyMessage(), text.Text);
                Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
                Assert.Equal(TextAlignment.Center, text.TextAlignment);
                Assert.Equal(TextTrimming.None, text.TextTrimming);

                var panelBounds = HistoryBounds(panel, page);
                var textBounds = HistoryBounds(text, page);
                var pageBounds = new Rect(new Point(0, 0), page.RenderSize);
                Assert.True(text.RenderSize.Width > 0 && text.RenderSize.Height > 0);
                Assert.True(textBounds.Left >= panelBounds.Left - 0.5 && textBounds.Right <= panelBounds.Right + 0.5,
                    $"Message overflows the empty panel horizontally: text={textBounds}, panel={panelBounds}");
                Assert.True(textBounds.Top >= panelBounds.Top - 0.5 && textBounds.Bottom <= panelBounds.Bottom + 0.5,
                    $"Message overflows the empty panel vertically: text={textBounds}, panel={panelBounds}");
                Assert.True(pageBounds.Contains(textBounds), $"Message is outside the page: text={textBounds}, page={pageBounds}");
            }
            finally { window.Close(); }
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(4)]
    public async Task Filled_history_shows_the_data_grid_and_keeps_all_existing_records(int count)
    {
        await WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply("pt-BR");
            var history = new RecordingHistory();
            for (var index = 0; index < count; index++)
                history.Records.Add(HistoryRecordSample($"Fixture App {index + 1}", index % 2 == 0 ? HistoryStatus.Success : HistoryStatus.Failure, index));
            var model = CreateHistoryModel(history);
            await model.OpenAppCenterCommand.ExecuteAsync(null);
            var hub = model.AppHub!;
            var page = new AppHubView { DataContext = hub };
            var window = new Window { Content = page, Width = 1080, Height = 720, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                ShowHistory(hub, window);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();

                var panel = EmptyPanel(page);
                var card = HistoryCard(page);
                var grid = HistoryDescendants<DataGrid>(page).Single();
                Assert.False(hub.IsHistoryEmpty);
                Assert.Equal(count, hub.History.Count);
                Assert.False(panel.IsVisible);
                Assert.True(card.IsVisible);
                Assert.True(grid.IsVisible);
                Assert.Equal(count, grid.Items.Count);
                Assert.Contains(HistoryDescendants<TextBlock>(grid), text => text.IsVisible && text.Text == history.Records[0].Details);
                Assert.Equal(count, history.Records.Count);
                Assert.Equal(0, history.Writes);
                Assert.Equal(history.Records.Count, model.AppInstallationHistory.Count);
                for (var index = 0; index < count; index++)
                {
                    Assert.Equal(history.Records[index].Target, hub.History[index].Record.Target);
                    Assert.Equal(history.Records[index].Details, hub.History[index].Record.Details);
                    Assert.Equal(history.Records[index].Status, hub.History[index].Record.Status);
                }
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Empty_history_does_not_modify_existing_history_records()
    {
        await WpfTestThread.Run(async () =>
        {
            var history = new RecordingHistory();
            var model = CreateHistoryModel(history);
            await model.OpenAppCenterCommand.ExecuteAsync(null);
            var before = history.Records.ToArray();
            var hub = model.AppHub!;
            var page = new AppHubView { DataContext = hub };
            var window = new Window { Content = page, Width = 900, Height = 600, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                ShowHistory(hub, window);
                Assert.True(HiddenOrEmpty(page));
                hub.SelectedTab = 0;
                window.UpdateLayout();
                hub.SelectedTab = 3;
                window.UpdateLayout();
                Assert.Equal(before.Length, history.Records.Count);
                Assert.Equal(0, history.Writes);
                Assert.Equal(before, history.Records);
                Assert.Empty(model.AppInstallationHistory);
            }
            finally { window.Close(); }
        });
    }

    private static bool HiddenOrEmpty(AppHubView page) =>
        !HistoryCard(page).IsVisible && EmptyPanel(page).IsVisible;

    private static Rect HistoryBounds(FrameworkElement element, UIElement ancestor)
    {
        var point = element.TranslatePoint(new Point(0, 0), ancestor);
        return new Rect(point, element.RenderSize);
    }

    private static IEnumerable<T> HistoryDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in HistoryDescendants<T>(child)) yield return nested;
        }
    }
}
