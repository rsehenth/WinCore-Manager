using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Helpers;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

/// <summary>1.1.1: barras de carregamento e progresso em cápsula.</summary>
public sealed class ProgressCapsuleTests
{
    [Theory]
    [InlineData(0, 100, 0)]
    [InlineData(50, 100, .5)]
    [InlineData(100, 100, 1)]
    [InlineData(.5, 1, .5)]
    [InlineData(3, 12, .25)]
    [InlineData(0, 0, 0)]
    public Task ProgressCapsule_draws_the_real_value(double value, double maximum, double fraction) => WpfTestThread.Run(async () =>
    {
        using var host = new Host(new ProgressBar { Maximum = maximum, Value = value });
        await host.SettleAsync();
        Assert.Equal(value, host.Bar.Value);
        Assert.Equal(fraction, host.Capsule.Fraction, 9);
        Assert.Equal(fraction, host.Capsule.ShownFraction, 9);
    });

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(100)]
    public Task ProgressCapsule_painted_fill_ends_at_the_value(double value) => WpfTestThread.Run(async () =>
    {
        using var host = new Host(new ProgressBar { Width = 408, Height = 32, Value = value }, AppTheme.FullBlack, system: false);
        await host.SettleAsync();
        var image = new RenderTargetBitmap(408, 32, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush(host.Capsule), null, new Rect(0, 0, 408, 32));
        image.Render(visual);
        Color At(int x)
        {
            var pixel = new byte[4];
            image.CopyPixels(new Int32Rect(x, 16, 1, 1), pixel, 4, 0);
            return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        }
        var track = ((SolidColorBrush)Application.Current.FindResource("ScoreBarTrackBrush")).Color;
        var end = 4 + (int)(4 * value); // recuo de 4 px e 400 px úteis
        if (value < 100) Assert.Equal(track, At(end + 24));
        if (value > 0) Assert.NotEqual(track, At(end - 24));
    });

    [Fact]
    public Task ProgressCapsule_glide_never_passes_the_real_value_and_setbacks_are_immediate() => WpfTestThread.Run(async () =>
    {
        using var host = new Host(new ProgressBar { Value = 20 });
        await host.SettleAsync();
        await Task.Delay(450);
        host.Bar.Value = 70;
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(40);
            Assert.InRange(host.Capsule.ShownFraction, .2, .7);
        }
        Assert.Equal(.7, host.Capsule.ShownFraction, 9);
        host.Bar.Value = 10;
        Assert.Equal(.1, host.Capsule.ShownFraction, 9);
        Assert.False(host.Capsule.HasAnimatedProperties);
    });

    [Fact]
    public Task ProgressCapsule_indeterminate_slides_and_stops_when_the_operation_ends() => WpfTestThread.Run(async () =>
    {
        using var host = new Host(new ProgressBar { IsIndeterminate = true });
        await host.SettleAsync();
        Assert.True(host.Capsule.IsAnimating);
        host.Bar.IsIndeterminate = false;
        host.Bar.Value = 100;
        Assert.Null(host.Capsule.ShiftClock);
        host.Bar.IsIndeterminate = true;
        Assert.True(host.Capsule.IsAnimating);
        host.Bar.Visibility = Visibility.Collapsed;
        await host.SettleAsync();
        Assert.Null(host.Capsule.ShiftClock);
    });

    [Theory]
    [InlineData(true, false, "ScoreBarNeutralFillBrush")]
    [InlineData(false, true, "DangerBrush")]
    [InlineData(true, true, "DangerBrush")]
    public Task ProgressCapsule_cancel_and_error_stop_the_animation_and_change_the_fill(bool canceled, bool failed, string brush) => WpfTestThread.Run(async () =>
    {
        using var host = new Host(new ProgressBar { IsIndeterminate = true });
        await host.SettleAsync();
        WinCoreMarquee.SetCanceled(host.Bar, canceled);
        WinCoreMarquee.SetFailed(host.Bar, failed);
        await host.SettleAsync();
        Assert.Null(host.Capsule.ShiftClock);
        Assert.False(host.Capsule.IsCompleted);
        Assert.Contains(Application.Current.FindResource(brush), Brushes(VisualTreeHelper.GetDrawing(host.Capsule)));
    });

    [Fact]
    public Task ProgressCapsule_completed_uses_the_success_fill_only_at_the_maximum() => WpfTestThread.Run(async () =>
    {
        using var host = new Host(new ProgressBar { Value = 99 }, system: false);
        await host.SettleAsync();
        var success = Application.Current.FindResource("SuccessBrush");
        Assert.DoesNotContain(success, Brushes(VisualTreeHelper.GetDrawing(host.Capsule)));
        host.Bar.Value = 100;
        await host.SettleAsync();
        Assert.True(host.Capsule.IsCompleted);
        Assert.Contains(success, Brushes(VisualTreeHelper.GetDrawing(host.Capsule)));
    });

    [Fact]
    public Task ProgressCapsule_pauses_while_inactive_minimized_or_benchmarking() => WpfTestThread.Run(async () =>
    {
        using var host = new Host(new ProgressBar { IsIndeterminate = true });
        await host.SettleAsync();
        Assert.True(host.Capsule.IsAnimating);

        host.Active = false;
        MotionGate.Of(host.Capsule)!.Refresh();
        Assert.False(host.Capsule.IsAnimating);
        host.Active = true;
        MotionGate.Of(host.Capsule)!.Refresh();
        Assert.True(host.Capsule.IsAnimating);

        host.Window.WindowState = WindowState.Minimized;
        await host.SettleAsync();
        Assert.False(host.Capsule.IsAnimating);
        host.Window.WindowState = WindowState.Normal;
        await host.SettleAsync();
        Assert.True(host.Capsule.IsAnimating);

        Motion.SetSuspended(host.Window, true);
        Assert.False(host.Capsule.IsAnimating);
        host.Bar.IsIndeterminate = false;
        host.Bar.Value = 80;
        Assert.False(host.Capsule.HasAnimatedProperties);
        Assert.Equal(.8, host.Capsule.ShownFraction, 9);
    });

    [Fact]
    public Task ProgressCapsule_stays_static_when_windows_animations_are_off() => WpfTestThread.Run(async () =>
    {
        using var host = new Host(new ProgressBar { IsIndeterminate = true }, system: false);
        await host.SettleAsync();
        Assert.Null(host.Capsule.ShiftClock);
    });

    [Theory]
    [InlineData(AppTheme.Light, false, true)]
    [InlineData(AppTheme.Dark, false, true)]
    [InlineData(AppTheme.FullBlack, false, false)]
    [InlineData(AppTheme.FullWhite, false, false)]
    [InlineData(AppTheme.Dark, true, false)]
    public Task ProgressCapsule_follows_a_live_theme_switch(AppTheme theme, bool contrast, bool threeDimensional) => WpfTestThread.Run(async () =>
    {
        using var host = new Host(new ProgressBar { Value = 50 }, theme == AppTheme.Dark ? AppTheme.FullWhite : AppTheme.Dark);
        await host.SettleAsync();
        ThemeResources.Install(Application.Current.Resources, theme, contrast);
        await host.SettleAsync();
        var brushes = Brushes(VisualTreeHelper.GetDrawing(host.Capsule)).ToArray();
        Assert.Contains(Application.Current.FindResource("ScoreBarTrackBrush"), brushes);
        Assert.Equal(threeDimensional, brushes.Any(brush => brush is ImageBrush));
    });

    [Fact]
    public Task ProgressCapsule_keeps_the_accessible_range_value() => WpfTestThread.Run(async () =>
    {
        using var host = new Host(new ProgressBar { Value = 37 });
        await host.SettleAsync();
        var range = (IRangeValueProvider)UIElementAutomationPeer.CreatePeerForElement(host.Bar).GetPattern(PatternInterface.RangeValue);
        Assert.Equal(37, range.Value);
        Assert.Equal(100, range.Maximum);
    });

    private static IEnumerable<Brush?> Brushes(Drawing? drawing) => drawing switch
    {
        DrawingGroup group => group.Children.SelectMany(Brushes),
        GeometryDrawing geometry => [geometry.Brush],
        _ => [],
    };

    private sealed class Host : IDisposable
    {
        private readonly Func<bool> _system = Motion.SystemAllows;
        private readonly Func<Window, bool> _active = Motion.IsWindowActive;
        public bool Active = true;
        public ProgressBar Bar { get; }
        public Window Window { get; }
        public WinCoreMarquee Capsule => (WinCoreMarquee)Bar.Template.FindName("marquee", Bar);

        public Host(ProgressBar bar, AppTheme theme = AppTheme.Dark, bool system = true)
        {
            ThemeResources.Install(Application.Current.Resources, theme);
            Motion.SystemAllows = () => system;
            Motion.IsWindowActive = _ => Active;
            Bar = bar;
            Window = new Window { Content = bar, Width = 520, Height = 160, ShowActivated = false, ShowInTaskbar = false };
            Window.Show();
            Window.UpdateLayout();
        }

        public async Task SettleAsync()
        {
            Window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Window.UpdateLayout();
        }

        public void Dispose()
        {
            Window.Close();
            Motion.SystemAllows = _system;
            Motion.IsWindowActive = _active;
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
    }
}
