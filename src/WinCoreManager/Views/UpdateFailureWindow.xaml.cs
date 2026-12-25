using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class UpdateFailureWindow : Window
{
    private readonly Func<UpdatePackageResult, UpdateItemRow?> _retryableRow;
    private UpdatesViewModel? _updates;

    private UpdateFailureWindow(IReadOnlyList<UpdatePackageResult> attempts, Func<UpdatePackageResult, UpdateItemRow?> retryableRow)
    {
        InitializeComponent();
        _retryableRow = retryableRow;
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
        Loaded += (_, _) => CloseButton.Focus();
        if (attempts.Count > 1)
        {
            FailedAppsPanel.Visibility = Visibility.Visible;
            FailedAppsText.Text = LocalizationService.Current.Format("UpdatesDiagnostics.FailedCount", attempts.Count);
        }
        FailedApps.ItemsSource = attempts.Select(attempt => new UpdateFailureViewModel(attempt)).ToArray();
        FailedApps.SelectedIndex = 0;
    }

    /// <summary>Shows one window for all the attempts and returns the row the person asked to retry, if any.</summary>
    internal static UpdateItemRow? Open(Window owner, IReadOnlyList<UpdatePackageResult> attempts,
        Func<UpdatePackageResult, UpdateItemRow?> retryableRow, Button? opener = null, UpdatesViewModel? updates = null)
    {
        var dialog = new UpdateFailureWindow(attempts, retryableRow) { Owner = owner, _updates = updates };
        dialog.ShowActions();
        // The shared Settings view model keeps this check box, the Settings page and the saved file in step.
        if ((owner.DataContext as MainViewModel)?.Settings is { } settings) dialog.AlwaysShowCheckBox.DataContext = settings;
        else dialog.AlwaysShowCheckBox.Visibility = Visibility.Collapsed;
        try
        {
            return dialog.ShowDialog() == true && dialog.DataContext is UpdateFailureViewModel shown ? retryableRow(shown.Attempt) : null;
        }
        finally
        {
            if (opener?.IsVisible == true) opener.Focus();
        }
    }

    private void FailedAppChanged(object sender, SelectionChangedEventArgs args)
    {
        if (FailedApps.SelectedItem is not UpdateFailureViewModel shown) return;
        DataContext = shown;
        ShowActions();
    }

    private void ShowActions()
    {
        var row = DataContext is UpdateFailureViewModel shown && _updates?.IsIgnored(shown.Attempt) != true ? _retryableRow(shown.Attempt) : null;
        RetryButton.Visibility = row is null ? Visibility.Collapsed : Visibility.Visible;
        IgnoreVersionButton.Visibility = row is null || _updates is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void IgnoreVersionClick(object sender, RoutedEventArgs args)
    {
        if (_updates is null || DataContext is not UpdateFailureViewModel shown || _retryableRow(shown.Attempt) is not { } row) return;
        _updates.IgnoreVersionCommand.Execute(row);
        shown.Feedback = PresentationText.Translate(_updates.ListPreferenceMessage, LocalizationService.Current.Culture);
        ShowActions();
        if (!IgnoreVersionButton.IsVisible) CloseButton.Focus();
    }

    private void RetryClick(object sender, RoutedEventArgs args) => DialogResult = true;
}
