using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Benchmark;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>Experiência de uso do Benchmark. Tudo é fixture: nenhuma carga, rede ou navegador é iniciado.</summary>
[Collection(DriverLocalizationCollection.Name)]
public sealed class BenchmarkUxTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wincore-bench-ux", Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private BenchmarkViewModel Create(params BenchmarkRun[] runs)
    {
        var history = new BenchmarkHistory(Path.Combine(_dir, "benchmarks.json"));
        foreach (var run in runs) history.Save(run);
        var hardware = new HardwareFingerprint("CPU fixture", 6, 12, false, 16UL << 30, "GPU fixture", "Windows fixture");
        return new BenchmarkViewModel(history)
        {
            ReadHardwareSnapshot = () => new(hardware, [], hardware.Gpu, null),
            ReadDriveSnapshot = () => [new DiskTarget("C:", "Fixture", "NTFS", 1L << 40, 500L << 30, true)],
        };
    }

    private static BenchmarkRun DiskRun(int score) => new()
    {
        Kind = BenchmarkKind.Disk, Outcome = BenchmarkOutcome.Completed, At = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        Score = score, Disk = new DiskResult("C:", 1024, new Dictionary<string, DiskTestResult>(), score, 1, 0),
    };

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Visuals<T>(child)) yield return nested;
        }
    }

    /// <summary>O cursor que o WPF aplicaria sobre o elemento (o mesmo evento roteado do mouse, sem mover o mouse).</summary>
    private static Cursor? CursorOver(UIElement element)
    {
        var args = (QueryCursorEventArgs)Activator.CreateInstance(typeof(QueryCursorEventArgs),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [Mouse.PrimaryDevice, 0], null)!;
        args.RoutedEvent = Mouse.QueryCursorEvent;
        element.RaiseEvent(args);
        return args.Cursor;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Only_clickable_elements_use_the_hand_cursor(bool busy) => WpfTestThread.Run(async () =>
    {
        var vm = Create(DiskRun(1000));
        var page = new BenchmarkPage { DataContext = vm };
        var window = new Window { Content = page, Width = 1100, Height = 800, Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await vm.LoadCommand.ExecutionTask!;
            vm.IsBusy = busy;
            var tabs = Visuals<TabControl>(page).First();
            for (var index = 0; index < tabs.Items.Count; index++)
            {
                vm.SelectedTab = index;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                var content = (FrameworkElement)tabs.SelectedContent;
                var text = Visuals<TextBlock>(content).First(t => t.IsVisible && !Clickable(t, content));
                Assert.NotEqual(Cursors.Hand, CursorOver(text));
                Assert.NotEqual(Cursors.Hand, CursorOver(content));
                foreach (var button in Visuals<Button>(content).Where(b => b.IsVisible && b.IsEnabled))
                    Assert.Equal(Cursors.Hand, CursorOver(button));
                foreach (var item in Visuals<ListBoxItem>(content).Where(i => i.IsVisible && i.IsEnabled))
                    Assert.Equal(Cursors.Hand, CursorOver(item));
                Assert.Equal(Cursors.Hand, CursorOver((TabItem)tabs.Items[index]));
            }
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Full_benchmark_does_not_start_without_confirmation(bool withHandler)
    {
        var vm = Create();
        await vm.LoadCommand.ExecuteAsync(null);
        var asked = 0;
        var busy = false;
        vm.PropertyChanged += (_, e) => busy |= e.PropertyName == nameof(vm.IsBusy);
        if (withHandler) vm.ConfirmFull = () =>
        {
            asked++;
            // com a janela aberta, outro teste é recusado
            Assert.True(vm.Run(BenchmarkKind.Memory).IsCompleted);
            Assert.Equal(BenchmarkViewModel.L("Benchmark.Busy"), vm.Message);
            return false;
        };

        await vm.RunFullCommand.ExecuteAsync(null);
        await vm.RunFullCommand.ExecuteAsync(null); // o semáforo foi devolvido

        Assert.Equal(withHandler ? 2 : 0, asked);
        Assert.False(busy);
        Assert.Empty(vm.Runs);
    }

    [Fact]
    public async Task Confirmation_releases_the_full_benchmark()
    {
        var vm = Create();
        vm.DurationScale = 0.02;
        var order = new List<string>();
        vm.ConfirmFull = () => { order.Add("confirm"); return true; };
        // cancela assim que o teste começa: prova a sequência sem gerar carga
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(vm.IsBusy) || !vm.IsBusy) return;
            order.Add("busy");
            vm.CancelCommand.Execute(null);
        };

        await vm.RunFullCommand.ExecuteAsync(null);

        Assert.Equal(["confirm", "busy"], order);
        Assert.Equal(BenchmarkOutcome.Cancelled, Assert.Single(vm.Runs).Outcome);
    }

    [Theory]
    [InlineData("cancel", false)]
    [InlineData("start", true)]
    public Task Confirmation_dialog_only_accepts_the_start_button(string action, bool accepted) => WpfTestThread.Run(() =>
    {
        var dialog = new BenchmarkConfirmDialog(null, "C:") { Opacity = 0, ShowActivated = false };
        var steps = new List<string>();
        dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(() =>
        {
            steps = Visuals<TextBlock>((DependencyObject)dialog.FindName("Steps")).Select(t => t.Text).ToList();
            Click((Button)dialog.FindName(action == "start" ? "StartButton" : "CancelButton"));
        });
        var closedByAction = dialog.ShowDialog();

        Assert.Equal(accepted, closedByAction == true);
        var names = new[] { "Cpu", "Memory", "Disk", "Gpu" }.Select(id => BenchmarkViewModel.L("Benchmark.Component." + id));
        Assert.Equal(names, steps.Where((_, i) => i % 2 == 0));
        Assert.Contains("C:", steps[5]);
        return Task.CompletedTask;
    });

    private static void Click(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    [Fact]
    public Task Escape_is_registered_as_cancel_in_both_dialogs() => WpfTestThread.Run(async () =>
    {
        foreach (var dialog in new Window[] { new BenchmarkConfirmDialog(null, null), new BenchmarkGuideDialog(null, new Links(true)) })
        {
            var byEscape = true;
            dialog.Opacity = 0;
            dialog.Loaded += (_, _) =>
            {
                dialog.Dispatcher.BeginInvoke(() => AccessKeyManager.ProcessKey(PresentationSource.FromVisual(dialog), "\u001b", false));
                // rede de segurança: se Esc não fechar, o teste falha em vez de travar
                dialog.Dispatcher.BeginInvoke(() => { if (dialog.IsVisible) { byEscape = false; dialog.Close(); } }, DispatcherPriority.SystemIdle);
            };
            Assert.NotEqual(true, dialog.ShowDialog());
            Assert.True(byEscape);
        }
        await Task.CompletedTask;
    });

    private sealed class Links(bool succeed) : IExternalNavigation
    {
        public List<Uri> Opened { get; } = [];
        public bool OpenWeb(Uri uri) { Opened.Add(uri); return succeed; }
        public bool OpenFileLocation(string path) => false;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Methodology_button_opens_the_official_document(bool succeed) => WpfTestThread.Run(() =>
    {
        var links = new Links(succeed);
        var dialog = new BenchmarkGuideDialog(null, links) { Opacity = 0, ShowActivated = false };
        try
        {
            dialog.Show();
            Click((Button)dialog.FindName("LearnButton"));
            dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal("https://github.com/rsehenth/WinCore-Manager/blob/main/docs/BENCHMARK.md", Assert.Single(links.Opened).AbsoluteUri);
            Assert.Equal(succeed ? Visibility.Collapsed : Visibility.Visible, ((TextBlock)dialog.FindName("LinkError")).Visibility);
        }
        finally { dialog.Close(); }
        return Task.CompletedTask;
    });

    // As faixas escritas na janela explicativa são as do motor.
    [Theory]
    [InlineData(599, BenchmarkTier.Basic)]
    [InlineData(600, BenchmarkTier.Intermediate)]
    [InlineData(1499, BenchmarkTier.Intermediate)]
    [InlineData(1500, BenchmarkTier.HighPerformance)]
    [InlineData(2999, BenchmarkTier.HighPerformance)]
    [InlineData(3000, BenchmarkTier.Enthusiast)]
    public void Explained_rating_bands_match_the_engine(int score, BenchmarkTier tier) => Assert.Equal(tier, BenchmarkScoring.Tier(score));

    [Theory]
    [InlineData("pt-BR", "346%", "3,46 vezes", "Iniciar teste", "ainda está em calibração")]
    [InlineData("en-US", "346%", "3.46 times", "Start test", "still being calibrated")]
    public Task Reference_tooltip_follows_the_shown_value_and_language(string culture, string share, string factor, string start, string provisional) =>
        WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply(culture);
            var vm = Create(DiskRun(3459));
            var page = new BenchmarkPage { DataContext = vm };
            var window = new Window { Content = page, Width = 1100, Height = 800, Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                await vm.LoadCommand.ExecutionTask!;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();

                var disk = vm.Components.Single(c => c.Id == "disk");
                Assert.Contains(share, disk.Relative);
                Assert.Contains(share, disk.ReferenceTip);
                Assert.Contains(factor, disk.ReferenceTip);
                Assert.All(vm.Components.Where(c => c.Id != "disk"), c => Assert.Equal("", c.ReferenceTip));
                var icon = Assert.Single(Visuals<Button>(page), b => b.Name == "ReferenceInfo" && b.IsVisible);
                Assert.True(icon.Focusable && KeyboardNavigation.GetIsTabStop(icon));
                Assert.Equal(disk.ReferenceName, AutomationProperties.GetName(icon));
                Assert.Equal(disk.ReferenceTip, AutomationProperties.GetHelpText(icon));
                Assert.Equal(Cursors.Hand, CursorOver(icon));
                var tip = (ToolTip)icon.ToolTip;
                tip.PlacementTarget = icon;
                tip.IsOpen = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(disk.ReferenceTip, ((TextBlock)tip.Content).Text);
                tip.IsOpen = false;

                Assert.Equal(4, Visuals<Button>(page).Count(b => Equals(b.Content, start)));
                Assert.Contains(provisional, LocalizationService.Current["Benchmark.Provisional.Note"]);
                Assert.NotNull(vm.ConfirmFull); // a página liga a confirmação antes de qualquer teste
            }
            finally { window.Close(); }
        });

    [Theory]
    [InlineData(800, "80%")]
    [InlineData(1000, "100%")]
    public void Reference_tooltip_below_the_reference_does_not_claim_speed_up(int score, string share)
    {
        var tip = BenchmarkViewModel.ReferenceTip("memory", score, null);
        Assert.Contains(share, tip);
        Assert.DoesNotContain(" vezes", tip);
        Assert.DoesNotContain(" times", tip);
    }

    // Evidência visual opcional: só grava quando WINCORE_BENCHUX_SCREENSHOTS aponta uma pasta.
    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("pt-BR", AppTheme.Light)]
    [InlineData("en-US", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    public Task Dialogs_and_tooltip_render_in_every_language_and_theme(string culture, AppTheme theme) => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply(culture);
        ThemeResources.Install(Application.Current.Resources, theme);
        var tag = $"{culture}-{theme}";
        try
        {
            foreach (var (name, dialog) in new (string, Window)[]
                     { ("confirmacao", new BenchmarkConfirmDialog(null, "C:")), ("metodologia", new BenchmarkGuideDialog(null, new Links(true))) })
            {
                dialog.ShowActivated = false;
                dialog.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var content = (FrameworkElement)dialog.Content;
                Assert.True(content.ActualWidth > 0 && content.ActualHeight > 0 && dialog.ActualHeight <= dialog.MaxHeight);
                Capture(content, $"{tag}-{name}");
                var scroll = Visuals<ScrollViewer>(dialog).First();
                if (scroll.ScrollableHeight > 0) Capture((FrameworkElement)scroll.Content, $"{tag}-{name}-inteira");
                dialog.Close();
            }
            var tip = new ToolTip
            {
                Content = new TextBlock { Text = BenchmarkViewModel.ReferenceTip("cpu", 3459, null), TextWrapping = TextWrapping.Wrap, MaxWidth = 320 },
            };
            var anchor = new Border { Width = 10, Height = 10 };
            var host = new Window { Content = anchor, SizeToContent = SizeToContent.WidthAndHeight, ShowActivated = false, ShowInTaskbar = false };
            host.Show();
            tip.PlacementTarget = anchor;
            tip.IsOpen = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(tip.ActualHeight > 0);
            Capture(tip, $"{tag}-tooltip");
            tip.IsOpen = false;
            host.Close();
        }
        finally { ThemeResources.Install(Application.Current.Resources, AppTheme.Dark); }
    });

    private static void Capture(FrameworkElement element, string name)
    {
        if (Environment.GetEnvironmentVariable("WINCORE_BENCHUX_SCREENSHOTS") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var size = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle((Brush)Application.Current.FindResource("WindowBgBrush"), null, size);
            context.DrawRectangle(new VisualBrush(element), null, size);
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(file);
    }

    private static bool Clickable(DependencyObject element, DependencyObject root)
    {
        for (var node = element; node is not null && node != root; node = VisualTreeHelper.GetParent(node))
            if (node is System.Windows.Controls.Primitives.ButtonBase or ListBoxItem or ComboBox) return true;
        return false;
    }
}
