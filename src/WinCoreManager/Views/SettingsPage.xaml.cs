using System.Windows;
using System.Windows.Controls;

namespace WinCoreManager.Views;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
    }

    private void OpenWelcomeBoard(object sender, RoutedEventArgs e) => WelcomeBoardWindow.Open(Window.GetWindow(this));

    private void OpenWhatsNew(object sender, RoutedEventArgs e) =>
        WhatsNewWindow.Open(Window.GetWindow(this), (DataContext as ViewModels.SettingsViewModel)?.UpdatedFromVersion);
}
