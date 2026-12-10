using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>
/// Etapa 2 pós-RC.24 — a Limpeza mostra o tempo restante apenas quando o mecanismo
/// existente entrega uma estimativa válida. Sem estimativa, a linha do tempo decorrido
/// fica sozinha, sem mensagem substituta e sem separador órfão.
/// </summary>
public sealed class PostRc24Etapa2CleanupTests
{
    private static string Text(string key, CultureInfo culture) =>
        LocalizationService.Resources.GetString(key, culture) ?? key;

    private static string Format(string key, CultureInfo culture, params object[] args) =>
        string.Format(culture, Text(key, culture), args);

    private static string Render(CleanupAnalysisProgress progress, CultureInfo culture) =>
        (string)new CleanupAnalysisTextConverter().Convert(progress, typeof(string), null!, culture)!;

    private static string Elapsed(CultureInfo culture, string value) =>
        Format("Cleanup.AnalysisElapsed", culture, value);

    private static CleanupAnalysisProgress Progress(long elapsed, long? remaining, bool cancelling = false,
        bool finalizing = false, int completed = 0, int total = 15) =>
        new(completed, total, null, null, elapsed, remaining, cancelling, finalizing,
            2038, 16746, 1860, 718_274_560);

    private static void AssertEtaHidden(string text, CultureInfo culture)
    {
        Assert.DoesNotContain(Text("Cleanup.AnalysisEstimating", culture), text);
        Assert.DoesNotContain(Text("Cleanup.AnalysisEtaUnknown", culture), text);
        var last = text.Split(Environment.NewLine)[^1];
        Assert.DoesNotContain("·", last);
        Assert.StartsWith(Text("Cleanup.AnalysisElapsed", culture).Split('{')[0], last, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Analysis_started_without_estimate_shows_only_elapsed(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var text = Render(Progress(1, null), culture);
        Assert.Equal(Elapsed(culture, "00:01"), text.Split(Environment.NewLine)[^1]);
        AssertEtaHidden(text, culture);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Estimating_state_is_not_presented(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var text = Render(Progress(3, null), culture);
        Assert.Contains(Elapsed(culture, "00:03"), text);
        AssertEtaHidden(text, culture);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Valid_estimate_stays_on_the_elapsed_line(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var text = Render(Progress(8, 125), culture);
        var eta = Format("Cleanup.AnalysisEta", culture, "02:05");
        Assert.Equal($"{Elapsed(culture, "00:08")} · {eta}", text.Split(Environment.NewLine)[^1]);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Unavailable_estimate_is_hidden(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var text = Render(Progress(10, null), culture);
        Assert.Contains(Elapsed(culture, "00:10"), text);
        AssertEtaHidden(text, culture);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Previously_valid_estimate_is_hidden_when_it_becomes_unavailable(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var valid = Progress(10, 125);
        var unavailable = valid with { RemainingSeconds = null };
        Assert.Contains(Format("Cleanup.AnalysisEta", culture, "02:05"), Render(valid, culture));
        AssertEtaHidden(Render(unavailable, culture), culture);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Cancellation_shows_only_elapsed(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var text = Render(Progress(10, 125, cancelling: true), culture);
        Assert.Equal(Elapsed(culture, "00:10"), text);
        AssertEtaHidden(text, culture);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Completed_analysis_does_not_show_eta(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var text = Render(Progress(20, null, finalizing: true, completed: 15), culture);
        Assert.Contains(Text("Cleanup.AnalysisFinalizing", culture), text);
        Assert.Contains(Elapsed(culture, "00:20"), text);
        AssertEtaHidden(text, culture);
    }

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public void Restarted_analysis_does_not_reuse_a_previous_estimate(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var firstRun = Progress(20, 125, finalizing: true, completed: 15);
        var secondRun = Progress(0, null);
        Assert.Contains(Format("Cleanup.AnalysisEta", culture, "02:05"), Render(firstRun, culture));
        var text = Render(secondRun, culture);
        Assert.Contains(Elapsed(culture, "00:00"), text);
        AssertEtaHidden(text, culture);
    }

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("pt-BR", AppTheme.Light)]
    [InlineData("en-US", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    public Task Cleanup_page_hides_missing_eta_and_keeps_the_progress_context(string language, AppTheme theme) =>
        WpfTestThread.Run(async () =>
        {
            var previousLanguage = LocalizationService.Current.CultureName;
            var previousTheme = ThemeResources.Current;
            try
            {
                LocalizationService.Current.Apply(language);
                ThemeResources.Install(Application.Current.Resources, theme);
                var culture = CultureInfo.GetCultureInfo(language);
                var model = new WindowsFeaturesFixture().CleanupPage;
                var page = new CleanupPage { DataContext = model };
                var window = new Window
                {
                    Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
                };
                try
                {
                    window.Show();
                    model.IsBusy = true;
                    model.IsAnalyzing = true;
                    model.AnalysisProgress = Progress(10, null);
                    await Pump();
                    window.UpdateLayout();

                    var details = Assert.IsType<TextBlock>(page.FindName("CleanupAnalysisDetails"));
                    Assert.Contains(Elapsed(culture, "00:10"), details.Text);
                    AssertEtaHidden(details.Text, culture);
                    Assert.True(Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar")).IsVisible);
                    var cancel = Assert.IsType<Button>(page.FindName("CancelCleanupAnalysis"));
                    Assert.True(cancel.IsVisible && cancel.IsEnabled);
                    Capture(page, $"{language}-{theme}-sem-eta");

                    model.AnalysisProgress = Progress(10, 125);
                    await Pump();
                    window.UpdateLayout();
                    Assert.Contains(Format("Cleanup.AnalysisEta", culture, "02:05"), details.Text);
                    Capture(page, $"{language}-{theme}-eta-valida");

                    model.AnalysisProgress = Progress(10, null);
                    await Pump();
                    window.UpdateLayout();
                    AssertEtaHidden(details.Text, culture);
                    Capture(page, $"{language}-{theme}-eta-removida");
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                LocalizationService.Current.Apply(previousLanguage);
                ThemeResources.Install(Application.Current.Resources, previousTheme);
            }
        });

    private static async Task Pump() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    private static void Capture(FrameworkElement element, string name)
    {
        if (Environment.GetEnvironmentVariable("WINCORE_CLEANUP_REVIEW_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var margin = element.Margin;
        var size = new Rect(0, 0, element.ActualWidth + margin.Left + margin.Right,
            element.ActualHeight + margin.Top + margin.Bottom);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle((Brush)Application.Current.FindResource("WindowBgBrush"), null, size);
            context.DrawRectangle(new VisualBrush(element), null,
                new Rect(margin.Left, margin.Top, element.ActualWidth, element.ActualHeight));
        }
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(stream);
    }
}
