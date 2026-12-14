using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

internal partial class UpdateBatchReviewWindow : Window
{
    private readonly UpdateBatchReviewViewModel _viewModel;

    internal UpdateBatchReviewWindow(UpdateBatchReviewViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        ApplyWorkAreaBounds();
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    internal static bool Show(Window? owner, IReadOnlyList<WinGetPackage> packages)
    {
        if (packages.Count == 0) return false;
        if (owner is MainWindow mainWindow) mainWindow.RevealForInteraction();
        var previousFocus = owner is not null ? FocusManager.GetFocusedElement(owner) : null;
        var dialog = new UpdateBatchReviewWindow(new UpdateBatchReviewViewModel(packages));
        if (owner?.IsVisible == true)
        {
            dialog.Owner = owner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        try
        {
            return dialog.ShowDialog() == true;
        }
        finally
        {
            if (previousFocus is UIElement { IsVisible: true, IsEnabled: true } element)
                element.Focus();
        }
    }

    private void ApplyWorkAreaBounds()
    {
        var workArea = SystemParameters.WorkArea;
        MaxWidth = workArea.Width;
        MaxHeight = workArea.Height;
        Width = Math.Min(540, Math.Max(MinWidth, workArea.Width));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LocalizationService.Current.PropertyChanged += OnLocalizationChanged;
        CancelButton.Focus();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        LocalizationService.Current.PropertyChanged -= OnLocalizationChanged;
    }

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(LocalizationService.Culture) or "Item[]")
            _viewModel.RefreshLocalization();
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
