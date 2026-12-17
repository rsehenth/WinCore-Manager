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
            var loc = LocalizationService.Current;
            var calculating = loc["UpdateOperation.Progress.EtaCalculating"];
            window.Dispatcher.Invoke(() =>
            {
                // Before the first sample the horizontal bar is already horizontal and indeterminate.
                window.ShowUpdate(new(StartupUpdatePhase.Downloading, "1.2.4"));
                Assert.False(window.Loader.IsVisible);
                Assert.True(window.TransferProgress.IsVisible && window.TransferProgress.IsIndeterminate);
                Assert.True(window.TransferMetrics.IsVisible);
                Assert.False(window.TransferPercent.IsVisible);
                Assert.Equal("", window.TransferAmount.Text);
                Assert.Equal(loc.Format("Splash.Update.Speed", calculating), window.TransferRate.Text);
                Assert.Equal(loc.Format("Splash.Update.Eta", calculating), window.TransferEta.Text);

                // The downloader reports zero bytes against the known total before reading the stream.
                window.ShowUpdate(new(StartupUpdatePhase.Downloading, "1.2.4",
                    new UpdateTransfer(0, 20_000_000, TimeSpan.Zero)));
                Assert.False(window.TransferProgress.IsIndeterminate);
                Assert.Equal(0, window.TransferProgress.Value);
                Assert.Equal("0%", window.TransferPercent.Text);
                Assert.Equal("0 / 20 MB", window.TransferAmount.Text);
                Assert.Equal(loc.Format("Splash.Update.Speed", calculating), window.TransferRate.Text);

                // Progress percentage, amount, speed and ETA come from the measured sample only.
                var sample = new UpdateTransfer(30_000_000, 86_000_000, TimeSpan.FromSeconds(4.5));
                window.ShowUpdate(new(StartupUpdatePhase.Downloading, "1.2.4", sample));
                Assert.Equal(sample.Fraction, window.TransferProgress.Value, 6);
                Assert.Equal("35%", window.TransferPercent.Text);
                Assert.Equal("30 / 86 MB", window.TransferAmount.Text);
                Assert.Equal(loc.Format("Splash.Update.Speed", loc.Format("Splash.Update.RateMegabytes", 6.7)),
                    window.TransferRate.Text);
                Assert.Equal(loc.Format("Splash.Update.Eta", "00:09"), window.TransferEta.Text);
                Assert.Equal(loc.Format("Splash.Update.Versions", "1.2.3", "1.2.4"), window.Version.Text);

                // 100% is the end of the download, not of the installation: stale speed and ETA are removed.
                window.ShowUpdate(new(StartupUpdatePhase.Downloading, "1.2.4",
                    new UpdateTransfer(86_000_000, 86_000_000, TimeSpan.FromSeconds(13))));
                Assert.Equal("100%", window.TransferPercent.Text);
                Assert.Equal("86 / 86 MB", window.TransferAmount.Text);
                Assert.Equal("", window.TransferRate.Text);
                Assert.Equal("", window.TransferEta.Text);

                // Unknown total: indeterminate bar, amount and speed only; no invented ETA.
                window.ShowUpdate(new(StartupUpdatePhase.Downloading, "1.2.4",
                    new UpdateTransfer(30_000_000, 0, TimeSpan.FromSeconds(4.5))));
                Assert.True(window.TransferProgress.IsIndeterminate);
                Assert.False(window.TransferPercent.IsVisible);
                Assert.Equal("30 MB", window.TransferAmount.Text);
                Assert.Contains("MB/s", window.TransferRate.Text, StringComparison.Ordinal);
                Assert.Equal("", window.TransferEta.Text);

                window.ShowUpdate(new(StartupUpdatePhase.Verifying, "1.2.4"));
                Assert.False(window.TransferProgress.IsVisible);
                Assert.False(window.TransferDetails.IsVisible);
                Assert.False(window.TransferMetrics.IsVisible);
                Assert.False(window.TransferPercent.IsVisible);
                Assert.True(window.Loader.IsVisible);
                Assert.Equal(loc.Format("Splash.Update.Versions", "1.2.3", "1.2.4"), window.Version.Text);

                window.ShowUpdate(new(StartupUpdatePhase.Handoff, "1.2.4"));
                Assert.False(window.TransferProgress.IsVisible);
                Assert.True(window.Loader.IsVisible);
                Assert.Equal(loc.Format("Splash.Update.Handoff", "1.2.4"), window.StatusText);
                Assert.Equal(loc.Format("Splash.Update.Versions", "1.2.3", "1.2.4"), window.Version.Text);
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

    [Theory]
    [InlineData(AppTheme.Light, false)]
    [InlineData(AppTheme.Dark, false)]
    [InlineData(AppTheme.FullBlack, false)]
    [InlineData(AppTheme.FullWhite, false)]
    [InlineData(AppTheme.Light, true)]
    public Task Only_the_update_confirmation_uses_the_shared_primary_button(AppTheme theme, bool highContrast) => WpfTestThread.Run(() =>
    {
        var host = SplashHost.Start(() => Create(theme, highContrast));
        var window = host.Window!;
        try
        {
            window.Dispatcher.Invoke(() =>
            {
                var accept = window.AcceptUpdate;
                accept.ApplyTemplate();
                Assert.Same(accept.FindResource("PrimaryButtonTemplate"), accept.Template);
                Assert.Same(window.FindResource("PrimaryGradientBrush"), accept.Background);
                Assert.Same(window.FindResource("OnPrimaryBrush"), accept.Foreground);
                Assert.Null(window.DeferUpdate.Style);
                Assert.Null(window.CancelTransfer.Style);
                Assert.Null(window.TryFindResource("PrimaryButton"));
            });
        }
        finally { host.Close(); }
        Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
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
    [InlineData("Splash.Update.Speed")]
    public void SplashMessagesExistInBothLanguages(string key)
    {
        var portuguese = LocalizationService.Resources.GetString(key, LocalizationService.SourceCulture);
        var english = LocalizationService.Resources.GetString(key, System.Globalization.CultureInfo.GetCultureInfo(LocalizationService.English));
        Assert.False(string.IsNullOrWhiteSpace(portuguese));
        Assert.False(string.IsNullOrWhiteSpace(english));
        Assert.NotEqual(portuguese, english);
    }

    [Theory]
    [InlineData("Splash.Update.Eta")]
    [InlineData("Splash.Update.RateMegabytes")]
    [InlineData("Splash.Update.RateKilobytes")]
    public void SplashNumberFormatsExistInBothLanguages(string key)
    {
        var portuguese = LocalizationService.Resources.GetString(key, LocalizationService.SourceCulture);
        var english = LocalizationService.Resources.GetString(key, System.Globalization.CultureInfo.GetCultureInfo(LocalizationService.English));
        Assert.False(string.IsNullOrWhiteSpace(portuguese));
        Assert.False(string.IsNullOrWhiteSpace(english));
    }

}
