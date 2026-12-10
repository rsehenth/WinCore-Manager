using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public sealed class CleanupAnalysisTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not CleanupAnalysisProgress progress) return "";

        string Text(string key) => LocalizationService.Resources.GetString(key, culture) ?? key;
        string Format(string key, params object[] args) => string.Format(culture, Text(key), args);
        string Duration(long seconds)
        {
            var time = TimeSpan.FromSeconds(seconds);
            return seconds < 3600 ? time.ToString(@"mm\:ss", culture)
                : (seconds / 3600).ToString(culture) + time.ToString(@"\:mm\:ss", culture);
        }

        if (progress.IsCancelling) return Format("Cleanup.AnalysisElapsed", Duration(progress.ElapsedSeconds));
        var phase = progress switch
        {
            { FirstCategoryKey: { } first, SecondCategoryKey: { } second } =>
                Format("Cleanup.AnalysisCategoryPair", Text(first), Text(second)),
            { FirstCategoryKey: { } first } => Format("Cleanup.AnalysisCategory", Text(first)),
            { IsFinalizing: true } => Text("Cleanup.AnalysisFinalizing"),
            _ => Text("Cleanup.AnalysisPreparing"),
        };
        var count = progress.Total > 0 ? " · " + Format("Cleanup.AnalysisCount", progress.Completed, progress.Total) : "";
        var elapsed = Format("Cleanup.AnalysisElapsed", Duration(progress.ElapsedSeconds));
        var eta = progress.RemainingSeconds is { } seconds ? Format("Cleanup.AnalysisEta", Duration(seconds)) : null;
        var detail = progress.FilesExamined + progress.DirectoriesExamined > 0
            ? Environment.NewLine + Format("Cleanup.AnalysisExamined", progress.FilesExamined, progress.DirectoriesExamined,
                progress.EligibleItems, StorageSize.Format((ulong)progress.IdentifiedBytes, culture))
            : "";
        return phase + count + detail + Environment.NewLine + (eta is null ? elapsed : elapsed + " · " + eta);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Soma dos tamanhos medidos de um grupo; sem nenhuma medida, "—".</summary>
public sealed class CleanupGroupSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var sizes = (value as IEnumerable<object>)?.OfType<CleanupRow>().Select(row => row.Category.Bytes).OfType<long>().ToArray();
        return sizes is { Length: > 0 }
            ? PresentationText.Translate(CleanupService.FormatBytes(sizes.Sum()), LocalizationService.Current.Culture)
            : "—";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public partial class CleanupPage : UserControl
{
    private readonly DispatcherTimer _analysisTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(500),
    };

    public CleanupPage()
    {
        InitializeComponent();
        _analysisTimer.Tick += (_, _) => SampleAnalysis();
        Loaded += (_, _) => UpdateAnalysisSampling();
        Unloaded += (_, _) => _analysisTimer.Stop();
        IsVisibleChanged += (_, _) => UpdateAnalysisSampling();
    }

    private void OnAnalysisVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        UpdateAnalysisSampling();

    private void UpdateAnalysisSampling()
    {
        if (!IsLoaded || CleanupAnalysisBar?.IsVisible != true)
        {
            _analysisTimer.Stop();
            return;
        }

        SampleAnalysis();
        _analysisTimer.Start();
    }

    private void SampleAnalysis() => (DataContext as CleanupViewModel)?.SampleAnalysis();

    private void OnAnalyzeSpace(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not { } owner)
            return;

        if (owner.OwnedWindows.OfType<DiskSpaceWindow>().FirstOrDefault() is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        var dialog = new DiskAnalysisDialog { Owner = owner };
        if (dialog.ShowDialog() == true && dialog.Options is { } options)
            new DiskSpaceWindow(options) { Owner = owner }.Show();
    }
}

