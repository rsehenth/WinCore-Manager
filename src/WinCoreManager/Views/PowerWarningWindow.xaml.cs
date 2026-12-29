using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using WinCoreManager.Helpers;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

/// <summary>The last chance to cancel a power action. Closing it in any way cancels; it closes by itself when the warning ends.</summary>
internal partial class PowerWarningWindow : Window
{
    private readonly PowerScheduleViewModel _schedule;

    internal PowerWarningWindow(PowerScheduleViewModel schedule)
    {
        InitializeComponent();
        DataContext = _schedule = schedule;
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
        // Focus stays on the window and not on the button: a key that was meant for another program does not cancel by accident.
        ContentRendered += (_, _) => { Activate(); Focus(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        schedule.PropertyChanged += OnScheduleChanged;
        Closed += (_, _) =>
        {
            schedule.PropertyChanged -= OnScheduleChanged;
            if (schedule.IsWarning) schedule.Cancel();
        };
    }

    private void OnScheduleChanged(object? sender, PropertyChangedEventArgs e) { if (!_schedule.IsWarning) Close(); }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
