using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using WinCoreManager.Localization;

namespace WinCoreManager.Views;

public partial class InitialLanguageWindow : Window
{
    private readonly Func<string, bool> _trySave;

    internal InitialLanguageWindow(Func<string, bool> trySave, string? systemLanguage = null)
    {
        _trySave = trySave;
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        MaxWidth = workArea.Width;
        MaxHeight = workArea.Height;
        var preferred = PreferredOption(systemLanguage);
        if (preferred is not null)
        {
            preferred.IsChecked = true;
        }
        ContentRendered += (_, _) => (preferred ?? EnglishOption).Focus();
    }

    private RadioButton? PreferredOption(string? language)
    {
        var name = language?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        if (LocalizationService.IsLanguage(name, "es"))
        {
            return SpanishOption;
        }

        if (LocalizationService.IsLanguage(name, "en"))
        {
            return EnglishOption;
        }

        return LocalizationService.IsLanguage(name, "pt") ? PortugueseOption : null;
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
        var language = SpanishOption.IsChecked == true ? LocalizationService.Spanish :
            EnglishOption.IsChecked == true ? LocalizationService.English : LocalizationService.Portuguese;
        if (_trySave(language))
        {
            DialogResult = true;
            return;
        }

        SaveError.Visibility = Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(SaveError)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
