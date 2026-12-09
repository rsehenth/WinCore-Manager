using System.Windows;
using System.Windows.Media;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public class SplashTests
{
    [Fact]
    public Task Splash_uses_byte_progress_only_for_the_download_and_stops_on_close() => WpfTestThread.Run(() =>
    {
        var host = SplashHost.Start(() => Create(highContrast: true));
        try
        {
            var window = host.Window!;
            window.Dispatcher.Invoke(() =>
            {
                window.ShowUpdate(new(StartupUpdatePhase.Downloading, "1.2.4"));
                Assert.True(window.Loader.IsVisible);
                Assert.False(window.TransferProgress.IsVisible);
                window.ShowUpdate(new(StartupUpdatePhase.Downloading, "1.2.4", new UpdateTransfer(15, 20, TimeSpan.FromSeconds(2))));
                Assert.False(window.Loader.IsVisible);
                Assert.True(window.TransferProgress.IsVisible);
                Assert.Equal(.75, window.TransferProgress.Value);
                Assert.Contains("bytes", window.TransferDetails.Text);
                window.ShowUpdate(new(StartupUpdatePhase.Downloading, "1.2.4", new UpdateTransfer(9999, 10000, TimeSpan.FromSeconds(2))));
                Assert.StartsWith(LocalizationService.Current.Format("Splash.Update.Transfer", 9999L, 10000L, .999),
                    window.TransferDetails.Text, StringComparison.Ordinal);
                window.ShowUpdate(new(StartupUpdatePhase.Verifying, "1.2.4"));
                Assert.False(window.TransferProgress.IsVisible);
                Assert.False(window.TransferDetails.IsVisible);
                Assert.True(window.Loader.IsVisible);
            });
        }
        finally { host.Close(); }
        Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Component_progress_switches_from_indeterminate_to_measured_and_preserves_portable_updater() =>
        WpfTestThread.Run(() =>
        {
            var host = SplashHost.Start(() => Create());
            try
            {
                var window = host.Window!;
                window.Dispatcher.Invoke(() =>
                {
                    window.ShowComponents(new(false));
                    Assert.True(window.TransferProgress.IsVisible && window.TransferProgress.IsIndeterminate);
                    window.TransferProgress.ApplyTemplate();
                    Assert.IsType<WinCoreMarquee>(window.TransferProgress.Template.FindName("marquee", window.TransferProgress));
                    Assert.Equal(Visibility.Visible, Assert.IsType<System.Windows.Controls.Border>(
                        window.TransferProgress.Template.FindName("PART_Track", window.TransferProgress)).Visibility);
                    Assert.False(window.TransferDetails.IsVisible);
                    window.ShowComponents(new(true, .4));
                    Assert.True(window.TransferProgress.IsVisible && !window.TransferProgress.IsIndeterminate);
                    Assert.Equal(.4, window.TransferProgress.Value);
                    Assert.Equal(LocalizationService.Current["Splash.Components.WinGet"], window.TransferDetails.Text);
                    window.ShowComponents(new(true));
                    Assert.True(window.TransferProgress.IsIndeterminate);
                    window.ShowUpdate(new(StartupUpdatePhase.Verifying, "1.2.4"));
                    Assert.False(window.TransferProgress.IsVisible || window.TransferProgress.IsIndeterminate);
                    Assert.True(window.Loader.IsVisible);
                });
            }
            finally { host.Close(); }
            Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
            return Task.CompletedTask;
        });

    [Fact]
    public Task Closing_the_splash_during_a_startup_update_defers_it() => WpfTestThread.Run(() =>
    {
        var deferred = 0;
        var host = SplashHost.Start(() => new SplashWindow(AppTheme.Dark, "tagline", "1.2.3", "first", true)
        {
            ShowActivated = false, Opacity = 0, CancelStartupUpdate = () => Interlocked.Increment(ref deferred),
        });
        var window = host.Window!;
        // Alt+F4 reaches the borderless splash as WM_CLOSE; the user must not lose the deferral with it.
        window.Dispatcher.Invoke(() =>
        {
            window.ShowUpdate(new(StartupUpdatePhase.Downloading, "1.2.4"));
            Assert.Null(window.FindName("Defer"));
            window.Close();
        });
        Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, Volatile.Read(ref deferred));
        return Task.CompletedTask;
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
        host.Close();
        Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("Splash.Services")]
    [InlineData("Splash.Interface")]
    [InlineData("Splash.Dashboard")]
    [InlineData("Splash.Ready")]
    [InlineData("Splash.Components.Checking")]
    [InlineData("Splash.Components.Updating")]
    [InlineData("Splash.Components.WinGet")]
    public void SplashMessagesExistInBothLanguages(string key)
    {
        var portuguese = LocalizationService.Resources.GetString(key, LocalizationService.SourceCulture);
        var english = LocalizationService.Resources.GetString(key, System.Globalization.CultureInfo.GetCultureInfo(LocalizationService.English));
        Assert.False(string.IsNullOrWhiteSpace(portuguese));
        Assert.False(string.IsNullOrWhiteSpace(english));
        Assert.NotEqual(portuguese, english);
    }

}
