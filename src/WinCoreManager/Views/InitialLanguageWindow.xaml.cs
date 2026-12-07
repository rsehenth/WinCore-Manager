using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using WinCoreManager.Localization;

namespace WinCoreManager.Views;

public partial class InitialLanguageWindow : Window
{
    private readonly Func<string, bool> _trySave;

    internal InitialLanguageWindow(Func<string, bool> trySave)
    {
        _trySave = trySave;
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        MaxWidth = workArea.Width;
        MaxHeight = workArea.Height;
        ContentRendered += (_, _) => EnglishOption.Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        base.OnPreviewKeyDown(e);
    }

    private void ConfirmLanguage(object sender, RoutedEventArgs e)
    {
        if (!ContinueButton.IsEnabled) return;
        var language = EnglishOption.IsChecked == true ? LocalizationService.English : LocalizationService.Portuguese;
        if (_trySave(language))
        {
            DialogResult = true;
            return;
        }

        SaveError.Visibility = Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(SaveError)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
