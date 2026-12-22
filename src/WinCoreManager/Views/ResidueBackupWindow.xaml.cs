using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.Localization;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class ResidueBackupWindow : Window
{
    private readonly ResidueBackupViewModel _viewModel;

    internal ResidueBackupWindow(ResidueBackupViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        SourceInitialized += (_, _) => Helpers.WindowEffects.Apply(this);
        Loaded += async (_, _) => await _viewModel.LoadAsync();
    }

    public static void Show(Window owner)
    {
        var inventory = App.Services.GetRequiredService<ResidueBackupInventory>();
        var viewModel = new ResidueBackupViewModel(inventory, App.Services.GetRequiredService<Services.Sounds.ISoundService>())
        {
            Notifications = App.Services.GetService<Services.Notifications.IOperationNotificationService>(),
        };
        var window = new ResidueBackupWindow(viewModel) { Owner = owner };
        viewModel.ConfirmDiscard = (count, bytes, recoverable) => Task.FromResult(LocalizedDialog.Confirm(window,
            LocalizationService.Source("Uninstaller.Backup.DiscardConfirmTitle"),
            LocalizationService.Source("Uninstaller.Backup.DiscardConfirmBody", count,
                StorageSize.Format(bytes, LocalizationService.Current.Culture), recoverable), symbol: "archive+remove"));
        window.ShowDialog();
    }
}
