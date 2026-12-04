using System.Windows;
using System.Windows.Media;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public class SplashTests
{
    [Fact]
    public Task Splash_stays_visible_for_at_least_2400_ms_when_loading_is_fast() => WpfTestThread.Run(async () =>
    {
        var host = SplashHost.Start(() => Create(highContrast: true));
        try
        {
            var ready = host.WaitUntilReadyAsync(Task.CompletedTask);
            Assert.False(ready.IsCompleted);
            await ready;
            Assert.True(host.VisibleElapsed >= TimeSpan.FromMilliseconds(2400));
        }
        finally { host.Close(); }
        Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
    });

    [Fact]
    public Task Splash_waits_for_minimum_time_and_background_initialization() => WpfTestThread.Run(async () =>
    {
        var host = SplashHost.Start(() => Create(highContrast: true));
        var initialization = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var ready = host.WaitUntilReadyAsync(initialization.Task);
            await Task.Delay(2500);
            Assert.False(ready.IsCompleted);
            initialization.SetResult();
            await ready;
            Assert.True(started.Elapsed >= TimeSpan.FromMilliseconds(2400));
        }
        finally { host.Close(); }
        Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Uncloak_never_recreates_a_handle_after_early_close(bool handleCreated) => WpfTestThread.Run(() =>
    {
        var window = new Window { ShowActivated = false, ShowInTaskbar = false };
        if (handleCreated) _ = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        window.Close();
        Assert.False(WinCoreManager.Helpers.WindowEffects.SetCloaked(window, false));
        return Task.CompletedTask;
    });

    private static SplashWindow Create(AppTheme theme = AppTheme.Dark, bool highContrast = false) =>
        new(theme, "tagline", "1.2.3", "first", highContrast) { ShowActivated = false, Opacity = 0 };

    [Theory]
    [InlineData(AppTheme.Dark, "#FFF1F6FF")]
    [InlineData(AppTheme.Light, "#FF0F1F36")]
    public Task SplashUsesTheSavedSkinWithoutTouchingTheApplication(AppTheme theme, string text) => WpfTestThread.Run(() =>
    {
        var main = Application.Current.MainWindow;
        var host = SplashHost.Start(() => Create(theme));
        var window = host.Window!;
        try
        {
            Assert.NotEqual(window.Dispatcher, Application.Current.Dispatcher);
            var color = window.Dispatcher.Invoke(() =>
                ((SolidColorBrush)window.FindResource("TextPrimaryBrush")).Color.ToString());
            Assert.Equal(text, color);
            Assert.False(window.Dispatcher.Invoke(() => window.ShowInTaskbar));
            Assert.Same(main, Application.Current.MainWindow);
            Assert.DoesNotContain(window, Application.Current.Windows.Cast<Window>());
        }
        finally
        {
            host.Close();
        }

        Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task SplashKeepsRunningWhileTheApplicationThreadIsBusyAndClosesOnce() => WpfTestThread.Run(() =>
    {
        var host = SplashHost.Start(() => Create(highContrast: true));
        var window = host.Window!;
        host.Report("second");
        // A thread do aplicativo fica bloqueada aqui; a da splash precisa continuar atendendo.
        string? seen = null;
        var processed = new ManualResetEventSlim();
        window.Dispatcher.BeginInvoke(() =>
        {
            seen = window.StatusText;
            processed.Set();
        });
        Assert.True(processed.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal("second", seen);

        host.BringToFront();
        host.Close();
        host.Close();
        Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
        host.Report("after exit");
        host.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task AFailingSplashNeverBlocksStartup() => WpfTestThread.Run(() =>
    {
        var host = SplashHost.Start(() => throw new InvalidOperationException("broken splash"));
        Assert.Null(host.Window);
        host.Report("ignored");
        host.BringToFront();
        host.Close();
        Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("Splash.Services")]
    [InlineData("Splash.Interface")]
    [InlineData("Splash.Dashboard")]
    [InlineData("Splash.Ready")]
    public void SplashMessagesExistInBothLanguages(string key)
    {
        var portuguese = LocalizationService.Resources.GetString(key, LocalizationService.SourceCulture);
        var english = LocalizationService.Resources.GetString(key, System.Globalization.CultureInfo.GetCultureInfo(LocalizationService.English));
        Assert.False(string.IsNullOrWhiteSpace(portuguese));
        Assert.False(string.IsNullOrWhiteSpace(english));
        Assert.NotEqual(portuguese, english);
    }

}
