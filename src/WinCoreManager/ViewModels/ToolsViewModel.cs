using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WinCoreManager.ViewModels;

internal enum ToolsTab { Overview, Files, Power }

/// <summary>The page that gathers the small utilities. Opening it reads nothing and starts nothing.</summary>
public sealed partial class ToolsViewModel : ViewModelBase
{
    internal ToolsViewModel(FileUnlockViewModel files, PowerScheduleViewModel power)
    {
        (Files, Power) = (files, power);
        power.PropertyChanged += (_, _) => OnPropertyChanged(nameof(ShowSchedule));
    }

    public FileUnlockViewModel Files { get; }
    public PowerScheduleViewModel Power { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowSchedule))] private int _selectedTab;

    /// <summary>The tab of the scheduler already shows it.</summary>
    public bool ShowSchedule => Power.IsActive && SelectedTab != (int)ToolsTab.Power;

    [RelayCommand] private void OpenFiles() => SelectedTab = (int)ToolsTab.Files;
    [RelayCommand] private void OpenPower() => SelectedTab = (int)ToolsTab.Power;
}
