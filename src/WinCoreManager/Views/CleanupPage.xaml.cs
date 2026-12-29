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
        var rows = (value as IEnumerable<object>)?.OfType<CleanupRow>().ToArray() ?? [];
        var sizes = rows.Select(row => row.Category.Bytes).OfType<long>().ToArray();
        if (sizes.Length == 0) return "—";
        var total = CleanupService.FormatBytes(sizes.Sum());
        return PresentationText.Translate(rows.All(row => row.IsComplete) ? total
            : LocalizationService.Source("Cleanup.AtLeast", total), LocalizationService.Current.Culture);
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
        Loaded += (_, _) =>
        {
            UpdateAnalysisSampling();
            // Voltar à página com a análise ainda aberta: o ícone retoma o estado real dela.
            WatchSpaceAnalysis((Window.GetWindow(this)?.OwnedWindows.OfType<DiskSpaceWindow>().FirstOrDefault()));
        };
        Unloaded += (_, _) =>
        {
            _analysisTimer.Stop();
            WatchSpaceAnalysis(null);
        };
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
        {
            var window = new DiskSpaceWindow(options) { Owner = owner };
            WatchSpaceAnalysis(window);
            window.Show();
        }
    }

    private DiskSpaceWindow? _space;

    // O ícone do cartão segue o estado da janela de análise (que o MotionGate já considera parte do aplicativo).
    // Assina só enquanto a página está carregada: nada fica preso à janela depois.
    private void WatchSpaceAnalysis(DiskSpaceWindow? window)
    {
        if (ReferenceEquals(_space, window)) return;
        if (_space is { } previous)
        {
            previous.Activity.PropertyChanged -= OnSpaceActivityChanged;
            previous.Closed -= OnSpaceClosed;
        }
        _space = window;
        if (window is not null)
        {
            window.Activity.PropertyChanged += OnSpaceActivityChanged;
            window.Closed += OnSpaceClosed;
        }
        DiskActivityIcon.Activity = window?.Activity.Value ?? ModuleActivity.Idle;
    }

    private void OnSpaceClosed(object? sender, EventArgs e) => WatchSpaceAnalysis(null);

    private void OnSpaceActivityChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) =>
        DiskActivityIcon.Activity = _space?.Activity.Value ?? ModuleActivity.Idle;
}

