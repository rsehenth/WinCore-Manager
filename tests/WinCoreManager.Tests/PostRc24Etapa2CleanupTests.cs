using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class CleanupTests
{
    private static string EtaText(string key, CultureInfo culture) =>
        LocalizationService.Resources.GetString(key, culture) ?? key;

    private static string EtaFormat(string key, CultureInfo culture, params object[] args) =>
        string.Format(culture, EtaText(key, culture), args);

    private static string RenderEta(CleanupAnalysisProgress progress, CultureInfo culture) =>
        (string)new CleanupAnalysisTextConverter().Convert(progress, typeof(string), null!, culture)!;

    private static string ElapsedLabel(CultureInfo culture, string value) =>
        EtaFormat("Cleanup.AnalysisElapsed", culture, value);

    private static CleanupAnalysisProgress EtaProgress(long elapsed, long? remaining, bool cancelling = false,
        bool finalizing = false, int completed = 0, int total = 15) =>
        new(completed, total, null, null, elapsed, remaining, cancelling, finalizing,
            2038, 16746, 1860, 718_274_560);

    private static void AssertEtaHidden(string text, CultureInfo culture)
    {
        Assert.DoesNotContain(EtaText("Cleanup.AnalysisEstimating", culture), text);
        Assert.DoesNotContain(EtaText("Cleanup.AnalysisEtaUnknown", culture), text);
        var last = text.Split(Environment.NewLine)[^1];
        Assert.DoesNotContain("·", last);
        Assert.StartsWith(EtaText("Cleanup.AnalysisElapsed", culture).Split('{')[0], last, StringComparison.Ordinal);
    }

    [Fact]
    public void Analysis_started_without_estimate_shows_only_elapsed()
    {
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        var text = RenderEta(EtaProgress(1, null), culture);
        Assert.Equal(ElapsedLabel(culture, "00:01"), text.Split(Environment.NewLine)[^1]);
        AssertEtaHidden(text, culture);
    }

    [Fact]
    public void Valid_estimate_stays_on_the_elapsed_line()
    {
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        var text = RenderEta(EtaProgress(8, 125), culture);
        var eta = EtaFormat("Cleanup.AnalysisEta", culture, "02:05");
        Assert.Equal($"{ElapsedLabel(culture, "00:08")} · {eta}", text.Split(Environment.NewLine)[^1]);
    }

    [Fact]
    public void Previously_valid_estimate_is_hidden_when_it_becomes_unavailable()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        var valid = EtaProgress(10, 125);
        var unavailable = valid with { RemainingSeconds = null };
        Assert.Contains(EtaFormat("Cleanup.AnalysisEta", culture, "02:05"), RenderEta(valid, culture));
        AssertEtaHidden(RenderEta(unavailable, culture), culture);
    }

    [Fact]
    public void Cancellation_shows_only_elapsed()
    {
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        var text = RenderEta(EtaProgress(10, 125, cancelling: true), culture);
        Assert.Equal(ElapsedLabel(culture, "00:10"), text);
        AssertEtaHidden(text, culture);
    }

    [Fact]
    public void Completed_and_restarted_analysis_do_not_show_or_reuse_eta()
    {
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        var completed = RenderEta(EtaProgress(20, null, finalizing: true, completed: 15), culture);
        Assert.Contains(EtaText("Cleanup.AnalysisFinalizing", culture), completed);
        Assert.Contains(ElapsedLabel(culture, "00:20"), completed);
        AssertEtaHidden(completed, culture);

        var restarted = RenderEta(EtaProgress(0, null), culture);
        Assert.Contains(ElapsedLabel(culture, "00:00"), restarted);
        AssertEtaHidden(restarted, culture);
    }

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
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
                    model.AnalysisProgress = EtaProgress(10, null);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();

                    var details = Assert.IsType<TextBlock>(page.FindName("CleanupAnalysisDetails"));
                    Assert.Contains(ElapsedLabel(culture, "00:10"), details.Text);
                    AssertEtaHidden(details.Text, culture);
                    Assert.True(Assert.IsType<ProgressBar>(page.FindName("CleanupAnalysisBar")).IsVisible);
                    var cancel = Assert.IsType<Button>(page.FindName("CancelCleanupAnalysis"));
                    Assert.True(cancel.IsVisible && cancel.IsEnabled);

                    model.AnalysisProgress = EtaProgress(10, 125);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    Assert.Contains(EtaFormat("Cleanup.AnalysisEta", culture, "02:05"), details.Text);

                    model.AnalysisProgress = EtaProgress(10, null);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    AssertEtaHidden(details.Text, culture);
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
}
