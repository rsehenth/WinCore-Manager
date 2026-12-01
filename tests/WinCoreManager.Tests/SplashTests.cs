using System.Windows;
using System.Windows.Media;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public class SplashTests
{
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

    [Fact]
    public void TheBootSplashAlwaysLastsAtLeastThreeSeconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), App.SplashMinimumDuration);
        var now = DateTime.UtcNow;

        // Abertura recém-iniciada: a splash fica aberta até completar o mínimo...
        var remaining = App.SplashRemaining(now.Ticks, now.AddMilliseconds(50), immediate: false);
        Assert.True(remaining > TimeSpan.Zero);
        Assert.True(remaining <= App.SplashMinimumDuration);

        // ...e PCs lentos não esperam mais do que o carregamento real exigir.
        Assert.Equal(TimeSpan.Zero,
            App.SplashRemaining(now.AddSeconds(-3.5).Ticks, now, immediate: false));

        // Caminhos de erro e encerramento revelam na hora, sem esperar o mínimo.
        Assert.Equal(TimeSpan.Zero, App.SplashRemaining(now.Ticks, now, immediate: true));
        Assert.Equal(TimeSpan.Zero, App.SplashRemaining(0, now, immediate: false));
    }
}
