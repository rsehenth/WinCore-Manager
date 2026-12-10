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

/// <summary>Posição, janela e capturas do monitor de eventos, somente com dados fictícios.</summary>
public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task Returning_to_dashboard_reads_recent_history_once() => WpfTestThread.Run(async () =>
    {
        var history = new DashboardHistoryCounter();
        var model = new ScreenFixture().CreateMain(history: history);
        var window = new MainWindow(model) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        try
        {
            window.Show();
            await Idle(window);
            model.AboutNavItem.IsSelected = true;
            await Idle(window);
            var before = history.Reads;

            model.NavItems.Single(item => ReferenceEquals(item.ViewModel, model.Dashboard)).IsSelected = true;
            await Idle(window);

            Assert.Single(Descendants<DashboardPage>(window));
            Assert.Equal(1, history.Reads - before);
        }
        finally { window.Close(); }
    });

    private sealed class DashboardHistoryCounter : IHistoryService
    {
        internal int Reads { get; private set; }

        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count)
        {
            Reads++;
            return Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        }

        public Task AddAsync(HistoryRecord record) => throw new NotSupportedException();
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) => throw new NotSupportedException();
        public Task<int> ClearAsync() => throw new NotSupportedException();
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => throw new NotSupportedException();
    }

    private static WindowsEventsResult SampleEvents()
    {
        var now = DateTime.Now;
        WindowsEvent App(int minutes) => new("Application", "Application Error", 1000, 2, now.AddMinutes(-minutes),
            "Nome do aplicativo com falha: ExemploEditor.exe (dados fictícios)",
            new[] { "ExemploEditor.exe", "1.0", "0", "exemplo.dll", "1.0", "0", "c0000005", "0", "0", "0", @"C:\Exemplo\ExemploEditor.exe" });
        return new WindowsEventsResult(new[]
        {
            new WindowsEvent("System", "Microsoft-Windows-Kernel-Power", 41, 1, now.AddHours(-3), "O sistema foi reiniciado sem ser desligado corretamente."),
            App(20), App(400), App(2000),
            new WindowsEvent("System", "Service Control Manager", 7031, 2, now.AddHours(-8), "O serviço Exemplo foi encerrado inesperadamente.", new[] { "Serviço de Exemplo" }),
            new WindowsEvent("System", "Microsoft-Windows-WHEA-Logger", 17, 3, now.AddDays(-1), "Ocorreu um erro de hardware corrigido."),
            new WindowsEvent("Application", "VBScriptDeprecationAlert", 4096, 3, now.AddDays(-2), "VBScript is deprecated. Process: exemplo.exe"),
            new WindowsEvent("Application", "FornecedorDeExemplo", 900, 2, now.AddDays(-3), string.Join(" ", Enumerable.Repeat("Mensagem longa fictícia.", 120))),
        }, Array.Empty<string>(), true);
    }

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, false)]
    [InlineData("pt-BR", AppTheme.Light, false)]
    [InlineData("en-US", AppTheme.Dark, false)]
    [InlineData("en-US", AppTheme.Light, false)]
    [InlineData("pt-BR", AppTheme.Dark, true)]
    [InlineData("pt-BR", AppTheme.Light, true)]
    [InlineData("en-US", AppTheme.Dark, true)]
    [InlineData("en-US", AppTheme.Light, true)]
    public Task Cards_sit_in_place_and_the_window_opens_filters_and_closes(string language, AppTheme theme, bool minimumSize) =>
        WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply(language);
            var previous = ThemeResources.Current;
            ThemeResources.Install(Application.Current.Resources, theme);
            var screens = new ScreenFixture { EventsResult = SampleEvents() };
            var vm = screens.CreateMain();
            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = 1280, Height = 900 };
            WindowsEventsWindow? modal = null;
            try
            {
                window.Show();
                var events = vm.Maintenance.WindowsEvents;
                await events.LoadAsync();
                vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Dashboard)).IsSelected = true;
                await Idle(window);

                var dashboard = Assert.Single(Descendants<DashboardPage>(window));
                var disks = Assert.Single(Descendants<DiskHealthCard>(dashboard));
                var card = Assert.IsType<Border>(dashboard.FindName("WindowsEventsCard"));
                Assert.Same(disks.Parent, card.Parent);
                var column = Assert.IsType<StackPanel>(card.Parent);
                Assert.Equal(column.Children.IndexOf(disks) + 1, column.Children.IndexOf(card));
                var summary = Assert.IsType<WindowsEventList>(dashboard.FindName("WindowsEventSummary"));
                Assert.Equal(6, summary.ItemsSource!.Cast<object>().Count());
                Assert.True(summary.ActualHeight <= 264.5);
                card.BringIntoView();
                await Idle(window);
                if (!minimumSize) Capture((FrameworkElement)window.Content, $"{language}-{theme}-painel");

                vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Maintenance)).IsSelected = true;
                await Idle(window);
                var maintenance = Assert.Single(Descendants<MaintenancePage>(window));
                var section = Assert.IsType<Border>(maintenance.FindName("WindowsEventsCard"));
                var page = Assert.IsType<StackPanel>(section.Parent);
                Assert.Equal(page.Children.Count - 1, page.Children.IndexOf(section));
                Assert.IsType<DiskHealthCard>(page.Children[page.Children.Count - 2]);
                var list = Assert.IsType<WindowsEventList>(maintenance.FindName("WindowsEventList"));
                Assert.True(list.ActualHeight <= 360.5);
                section.BringIntoView();
                await Idle(window);
                if (!minimumSize) Capture((FrameworkElement)window.Content, $"{language}-{theme}-manutencao");

                var key = events.Items.Single(item => item.Subject == "ExemploEditor.exe").GroupKey;
                var view = events.CreateView(1, key);
                modal = new WindowsEventsWindow(view) { Owner = window, ShowActivated = false, Opacity = 0 };
                if (minimumSize)
                {
                    modal.Width = modal.MinWidth;
                    modal.Height = modal.MinHeight;
                }
                var tag = $"{language}-{theme}-{(minimumSize ? "minimo" : "padrao")}";
                var closed = false;
                modal.Closed += (_, _) => closed = true;
                modal.Show();
                await Idle(modal);
                var rows = Assert.IsType<ListBox>(modal.FindName("EventList"));
                Assert.Equal(key, Assert.IsType<WindowsEventItem>(rows.SelectedItem).GroupKey);
                Assert.Equal(3, ((WindowsEventItem)rows.SelectedItem).Count);
                Assert.Equal("1", Assert.IsType<TextBlock>(modal.FindName("CriticalCountText")).Text);
                var save = Assert.IsType<Button>(modal.FindName("SaveButton"));
                Assert.True(save.IsEnabled);
                Assert.InRange(save.ActualHeight, 1, 64);
                Assert.True(rows.ActualHeight > 36);
                Assert.Equal(LocalizationService.Current["WindowsEvents.Save"],
                    Assert.IsType<TextBlock>(((StackPanel)save.Content).Children[1]).Text);
                var message = Assert.IsType<TextBox>(modal.FindName("OriginalMessage"));
                Assert.True(message.IsReadOnly);
                Assert.Contains("ExemploEditor.exe", message.Text);
                Capture((FrameworkElement)modal.Content, $"{tag}-janela");
                Assert.IsType<ScrollViewer>(modal.FindName("DetailsScroll")).ScrollToBottom();
                await Idle(modal);
                Capture((FrameworkElement)modal.Content, $"{tag}-janela-detalhes");

                Assert.IsType<ComboBox>(modal.FindName("SeverityFilter")).SelectedIndex = 1;
                await Idle(modal);
                Assert.Equal("Microsoft-Windows-Kernel-Power", Assert.IsType<WindowsEventItem>(Assert.Single(rows.Items.Cast<object>())).Provider);
                view.Search = "inexistente";
                await Idle(modal);
                Assert.Empty(rows.Items);
                Assert.False(Assert.IsType<Button>(modal.FindName("CopyButton")).IsEnabled);
                Assert.False(save.IsEnabled);
                Assert.Equal(6, events.Items.Count);
                Assert.Same(vm.Maintenance, vm.CurrentViewModel);
                modal.Close();
                Assert.True(closed);
                modal = null;
            }
            finally
            {
                modal?.Close();
                window.Close();
                ThemeResources.Install(Application.Current.Resources, previous);
            }
        });

    [Fact]
    public Task Maintenance_view_all_opens_the_shared_window_with_the_current_period() => WpfTestThread.Run(async () =>
    {
        var previous = LocalizationService.Current.CultureName;
        LocalizationService.Current.Apply("pt-BR");
        var screens = new ScreenFixture { EventsResult = SampleEvents() };
        var vm = screens.CreateMain();
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = 1280, Height = 900 };
        WindowsEventsWindow? modal = null;
        try
        {
            window.Show();
            vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Maintenance)).IsSelected = true;
            await Idle(window);
            var events = vm.Maintenance.WindowsEvents;
            await events.LoadAsync();
            events.PeriodIndex = 2;
            await Idle(window);

            var page = Assert.Single(Descendants<MaintenancePage>(window));
            var button = Assert.IsType<Button>(page.FindName("ViewAllEventsButton"));
            Assert.Equal(LocalizationService.Current["WindowsEvents.All"], button.Content);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                modal = Application.Current.Windows.OfType<WindowsEventsWindow>().LastOrDefault();
                modal?.Close();
            };
            timer.Start();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.NotNull(modal);
            var view = Assert.IsType<WindowsEventsViewModel>(modal.DataContext);
            Assert.Equal(2, view.PeriodIndex);
            Assert.Equal(events.Items.Count, view.Items.Count);
            Assert.Same(vm.Maintenance, vm.CurrentViewModel);
            Assert.True(page.IsVisible);
        }
        finally
        {
            modal?.Close();
            window.Close();
            LocalizationService.Current.Apply(previous);
        }
    });

    private static async Task Idle(Window window)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static void Capture(FrameworkElement element, string name)
    {
        if (Environment.GetEnvironmentVariable("WINCORE_EVENTS_REVIEW_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var margin = element.Margin;
        var size = new Rect(0, 0, element.ActualWidth + margin.Left + margin.Right, element.ActualHeight + margin.Top + margin.Bottom);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle((Brush)Application.Current.FindResource("WindowBgBrush"), null, size);
            context.DrawRectangle(new VisualBrush(element), null, new Rect(margin.Left, margin.Top, element.ActualWidth, element.ActualHeight));
        }
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(stream);
    }
}
