using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Etapa 2: the splash keeps one row for the download amount, speed and ETA below the horizontal bar, with
// the real percentage beside the state. Only measured values are shown; 100% ends the download, not the install.
public sealed class PostRc23Etapa2Tests
{
    private const string Installed = "1.0.0-rc.22";
    private const string Target = "1.0.0-rc.23";

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    [InlineData("pt-BR", AppTheme.Light)]
    [InlineData("en-US", AppTheme.Dark)]
    public Task Splash_organizes_download_metrics_in_a_stable_row(string language, AppTheme theme) =>
        WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply(language);
            var host = SplashHost.Start(() => new SplashWindow(theme, "tagline", Installed, "first")
            {
                ShowActivated = false, Opacity = 0,
            });
            try
            {
                var window = host.Window!;
                window.Dispatcher.Invoke(() =>
                {
                    var loc = LocalizationService.Current;
                    var content = (FrameworkElement)window.Content;
                    var calculating = loc["UpdateOperation.Progress.EtaCalculating"];
                    var versions = loc.Format("Splash.Update.Versions", Installed, Target);

                    window.ShowUpdate(new(StartupUpdatePhase.Downloading, Target,
                        new UpdateTransfer(0, 86_000_000, TimeSpan.Zero)));
                    Layout();
                    Assert.Equal(loc["Splash.Update.Downloading"], window.StatusText);
                    Assert.Equal(versions, window.Version.Text);
                    Assert.True(window.TransferProgress.IsVisible && !window.TransferProgress.IsIndeterminate);
                    Assert.Equal(0, window.TransferProgress.Value);
                    Assert.True(window.TransferPercent.IsVisible);
                    Assert.Equal("0%", window.TransferPercent.Text);
                    Assert.Equal("0 / 86 MB", window.TransferAmount.Text);
                    Assert.Equal(loc.Format("Splash.Update.Speed", calculating), window.TransferRate.Text);
                    Assert.Equal(loc.Format("Splash.Update.Eta", calculating), window.TransferEta.Text);
                    AssertDownloadLayout(content);
                    Capture(content, "01-download-zero", language, theme);

                    window.ShowUpdate(new(StartupUpdatePhase.Downloading, Target,
                        new UpdateTransfer(30_000_000, 86_000_000, TimeSpan.FromSeconds(4.5))));
                    Layout();
                    Assert.Equal(sampleFraction(30, 86), window.TransferProgress.Value, 6);
                    Assert.Equal("35%", window.TransferPercent.Text);
                    Assert.Equal("30 / 86 MB", window.TransferAmount.Text);
                    Assert.Contains("6", window.TransferRate.Text, StringComparison.Ordinal);
                    Assert.Contains("MB/s", window.TransferRate.Text, StringComparison.Ordinal);
                    Assert.Matches(@"ETA: \d{2}:\d{2}", window.TransferEta.Text);
                    Assert.Equal(versions, window.Version.Text);
                    AssertDownloadLayout(content);
                    Capture(content, "02-download-progress", language, theme);

                    window.ShowUpdate(new(StartupUpdatePhase.Downloading, Target,
                        new UpdateTransfer(86_000_000, 86_000_000, TimeSpan.FromSeconds(13))));
                    Layout();
                    Assert.Equal("100%", window.TransferPercent.Text);
                    Assert.Equal("86 / 86 MB", window.TransferAmount.Text);
                    Assert.Equal("", window.TransferRate.Text);
                    Assert.Equal("", window.TransferEta.Text);
                    Assert.True(window.TransferMetrics.IsVisible);
                    Capture(content, "03-download-complete", language, theme);

                    window.ShowUpdate(new(StartupUpdatePhase.Downloading, Target,
                        new UpdateTransfer(30_000_000, 0, TimeSpan.FromSeconds(4.5))));
                    Layout();
                    Assert.True(window.TransferProgress.IsIndeterminate);
                    Assert.False(window.TransferPercent.IsVisible);
                    Assert.Equal("30 MB", window.TransferAmount.Text);
                    Assert.Contains("MB/s", window.TransferRate.Text, StringComparison.Ordinal);
                    Assert.Equal("", window.TransferEta.Text);
                    AssertDownloadLayout(content, percentVisible: false, etaVisible: false);
                    Capture(content, "04-download-unknown-total", language, theme);

                    window.ShowUpdate(new(StartupUpdatePhase.Downloading, Target));
                    Layout();
                    Assert.True(window.TransferProgress.IsIndeterminate);
                    Assert.False(window.TransferPercent.IsVisible);
                    Assert.Equal("", window.TransferAmount.Text);
                    Assert.Equal(loc.Format("Splash.Update.Speed", calculating), window.TransferRate.Text);
                    Assert.Equal(loc.Format("Splash.Update.Eta", calculating), window.TransferEta.Text);
                    AssertDownloadLayout(content, percentVisible: false, amountVisible: false);
                    Capture(content, "05-download-measuring", language, theme);

                    window.ShowUpdate(new(StartupUpdatePhase.Verifying, Target));
                    Layout();
                    Assert.Equal(loc["Splash.Update.Verifying"], window.StatusText);
                    Assert.True(window.Loader.IsVisible);
                    Assert.False(window.TransferProgress.IsVisible);
                    Assert.False(window.TransferMetrics.IsVisible);
                    Assert.False(window.TransferPercent.IsVisible);
                    Assert.Equal(versions, window.Version.Text);
                    Capture(content, "06-verifying", language, theme);

                    window.ShowUpdate(new(StartupUpdatePhase.Handoff, Target));
                    Layout();
                    Assert.Equal(loc.Format("Splash.Update.Handoff", Target), window.StatusText);
                    Assert.False(window.TransferProgress.IsVisible);
                    Assert.False(window.TransferMetrics.IsVisible);
                    Assert.Equal(versions, window.Version.Text);
                    Capture(content, "07-handoff", language, theme);

                    window.ShowComponents(new(true, .4));
                    Layout();
                    Assert.True(window.TransferProgress.IsVisible && !window.TransferProgress.IsIndeterminate);
                    Assert.False(window.TransferPercent.IsVisible);
                    Assert.False(window.TransferMetrics.IsVisible);
                    Assert.Equal(loc["Splash.Components.WinGet"], window.TransferDetails.Text);
                    Capture(content, "08-components-progress", language, theme);

                    // Returning to the download restores the measured row without stale component text.
                    window.ShowUpdate(new(StartupUpdatePhase.Downloading, Target,
                        new UpdateTransfer(30_000_000, 86_000_000, TimeSpan.FromSeconds(4.5))));
                    Layout();
                    Assert.True(window.TransferMetrics.IsVisible);
                    Assert.False(window.TransferDetails.IsVisible);
                    Assert.Equal("35%", window.TransferPercent.Text);
                    AssertDownloadLayout(content);

                    void Layout() => window.UpdateLayout();

                    double sampleFraction(long downloaded, long total) => (double)downloaded / total;

                    void AssertDownloadLayout(FrameworkElement root, bool percentVisible = true,
                        bool amountVisible = true, bool etaVisible = true)
                    {
                        var area = new Rect(root.RenderSize);
                        var status = Bounds(root, window.Status);
                        var percent = Bounds(root, window.TransferPercent);
                        var bar = Bounds(root, window.TransferProgress);
                        var amount = Bounds(root, window.TransferAmount);
                        var rate = Bounds(root, window.TransferRate);
                        var eta = Bounds(root, window.TransferEta);
                        var metrics = Bounds(root, window.TransferMetrics);
                        var version = Bounds(root, window.Version);

                        foreach (var (name, bounds) in new (string, Rect)[]
                                 {
                                     ("status", status), ("percent", percent), ("bar", bar), ("metrics", metrics),
                                     ("amount", amount), ("rate", rate), ("eta", eta), ("version", version),
                                 })
                        {
                            Assert.True(bounds.Left >= area.Left - 1 && bounds.Top >= area.Top - 1 &&
                                bounds.Right <= area.Right + 1 && bounds.Bottom <= area.Bottom + 1,
                                $"{name} {bounds} outside {area}");
                        }

                        if (percentVisible)
                        {
                            Assert.True(percent.Left > area.Left + area.Width / 2, $"percent {percent} not right-aligned");
                            Assert.True(percent.Left >= status.Right - 1, $"percent {percent} overlaps status {status}");
                        }

                        Assert.True(bar.Top >= status.Bottom - 1, $"bar {bar} above status {status}");
                        Assert.True(metrics.Top >= bar.Bottom - 1, $"metrics {metrics} above bar {bar}");
                        Assert.True(version.Top >= metrics.Bottom - 1, $"version {version} above metrics {metrics}");
                        Assert.True(rate.Height > 0, $"rate {rate} has no height");
                        if (amountVisible)
                        {
                            Assert.True(amount.Right <= rate.Left + 1, $"amount {amount} overlaps rate {rate}");
                            Assert.True(amount.Height > 0, $"amount {amount} has no height");
                        }
                        if (etaVisible)
                        {
                            Assert.True(rate.Right <= eta.Left + 1, $"rate {rate} overlaps eta {eta}");
                            Assert.True(eta.Height > 0, $"eta {eta} has no height");
                            Assert.True(Math.Abs(rate.Top - eta.Top) <= 1, $"rate {rate} and eta {eta} not on one row");
                        }
                        if (amountVisible)
                        {
                            Assert.True(Math.Abs(amount.Top - rate.Top) <= 1, $"amount {amount} and rate {rate} not on one row");
                        }
                    }
                });
            }
            finally { host.Close(); }

            Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
            return Task.CompletedTask;
        });

    private static Rect Bounds(FrameworkElement root, FrameworkElement element) =>
        element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));

    private static void Capture(FrameworkElement content, string name, string language, AppTheme theme)
    {
        var folder = Environment.GetEnvironmentVariable("WINCORE_ETAPA2_SCREENSHOTS");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        content.UpdateLayout();
        var width = Math.Max(1, (int)Math.Ceiling(content.ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(content.ActualHeight));
        var frame = new DrawingVisual();
        using (var drawing = frame.RenderOpen())
        {
            drawing.DrawRectangle((Brush)content.FindResource("WindowBgBrush"), null, new Rect(0, 0, width, height));
            drawing.DrawRectangle(new VisualBrush(content), null, new Rect(0, 0, width, height));
        }
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(folder, $"{name}-{language}-{theme}.png"));
        encoder.Save(file);
    }
}
