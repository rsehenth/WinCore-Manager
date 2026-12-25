using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.ViewModels;

public sealed partial class GamingBoostViewModel
{
    /// <summary>The section of the performance tab: measure, compare or bottlenecks.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMeasureSection), nameof(IsCompareSection), nameof(IsDiagnoseSection))]
    private int _performanceSection;

    public bool IsMeasureSection { get => PerformanceSection == MeasureSection; set { if (value) PerformanceSection = MeasureSection; } }
    public bool IsCompareSection { get => PerformanceSection == ComparisonSection; set { if (value) PerformanceSection = ComparisonSection; } }
    public bool IsDiagnoseSection { get => PerformanceSection == DiagnosisSection; set { if (value) PerformanceSection = DiagnosisSection; } }

    public bool ShowIdle => !HasActiveSession;

    private bool CanPlay(LibraryGameRow? row) => row is not null && !IsChanging && !NeedsRecovery && !IsInSession(row.Game);

    /// <summary>The main action of a game in the library: start its session and show it.</summary>
    [RelayCommand(CanExecute = nameof(CanPlay))]
    private void Play(LibraryGameRow row)
    {
        SelectedGame = row;
        Begin(launch: true);
        SelectedTab = 0;
    }

    [RelayCommand]
    private void ShowSection(string section)
    {
        SelectedTab = section switch { "Library" => LibraryTab, "Profiles" => ProfilesTab, "Overlay" => OverlayTab, "History" => HistoryTab, _ => PerformanceTab };
        if (SelectedTab == PerformanceTab)
            PerformanceSection = section switch { "Compare" => ComparisonSection, "Diagnose" => DiagnosisSection, _ => MeasureSection };
    }

    // The last stored result of the chosen game. Nothing is shown when there is none: no placeholder numbers.
    private CaptureRecord? LastResult => SelectedGame is { } game ? Performance.LastResult(game.Game.Id) : null;
    public bool HasLastResult => LastResult is not null;
    public bool HasNoLastResult => LastResult is null;
    public string LastFpsText => CaptureText.Fps(LastResult?.Metrics?.AverageFps);
    public string LastDetailText => LastResult is not { Metrics: { } metrics } result ? "" : string.Join(" · ", new[]
    {
        metrics.LowOnePercent is { } low ? $"{CaptureText.Text("GamingBoost.Metric.LowOnePercent")} {CaptureText.Fps(low)}" : "",
        CaptureText.When(result.Started), CaptureText.ProfileOf(result),
    }.Where(part => part.Length > 0));

    internal void RefreshOverview()
    {
        foreach (var name in new[] { nameof(ShowIdle), nameof(HasLastResult), nameof(HasNoLastResult), nameof(LastFpsText), nameof(LastDetailText), nameof(OverlayStateText), nameof(OverlayWarning) })
            OnPropertyChanged(name);
    }
}
