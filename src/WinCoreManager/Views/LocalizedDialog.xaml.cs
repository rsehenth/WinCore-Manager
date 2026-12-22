using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;

namespace WinCoreManager.Views;

internal partial class LocalizedDialog : Window
{
    private LocalizedDialog(Window? owner, string title, string message, string acceptKey, bool confirmation, string? dismissKey = null)
    {
        InitializeComponent();
        if (owner is MainWindow mainWindow) mainWindow.RevealForInteraction();
        if (owner?.IsVisible == true)
        {
            Owner = owner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        DialogTitle = title;
        Message = message;
        DataContext = this;
        CancelButton.Visibility = confirmation ? Visibility.Visible : Visibility.Collapsed;
        if (dismissKey is not null) CancelButton.Content = LocalizationService.Current[dismissKey];
        AcceptButton.IsDefault = !confirmation;
        BindingOperations.SetBinding(AcceptButton, ContentControl.ContentProperty, new Binding($"[{acceptKey}]")
        {
            Source = LocalizationService.Current,
            Mode = BindingMode.OneWay,
        });
        Glyph.Kind = confirmation ? "question" : "info";
        MaxHeight = Math.Min(640, SystemParameters.WorkArea.Height - 32);
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
    }

    public string DialogTitle { get; }
    public string Message { get; }

    public static bool Confirm(Window? owner, string title, string message, string acceptKey = "Common.Confirm", string? dismissKey = null, string? symbol = null) =>
        CreateConfirmation(owner, title, message, acceptKey, dismissKey, symbol).ShowDialog() == true;

    internal static LocalizedDialog CreateConfirmation(Window? owner, string title, string message, string acceptKey, string? dismissKey = null, string? symbol = null)
    {
        var dialog = new LocalizedDialog(owner, title, message, acceptKey, true, dismissKey);
        if (symbol is not null) dialog.Glyph.Kind = symbol;
        return dialog;
    }

    internal static LocalizedDialog CreateAdministratorConfirmation(Window? owner, bool offerPreference)
    {
        var loc = LocalizationService.Current;
        var dialog = CreateConfirmation(owner, loc["Administrator.Restart"], loc["Administrator.RestartPrompt"],
            "Administrator.Restart", "Common.Cancel", "shield");
        dialog.AdministratorStartupOption.Visibility = offerPreference ? Visibility.Visible : Visibility.Collapsed;
        return dialog;
    }

    internal bool RememberAdministratorStartup =>
        AdministratorStartupOption.Visibility == Visibility.Visible && RememberAdministratorOption.IsChecked == true;

    public static void Inform(Window? owner, string title, string message, string? symbol = null)
    {
        var dialog = new LocalizedDialog(owner, title, message, "Common.OK", false);
        if (symbol is not null) dialog.Glyph.Kind = symbol;
        dialog.ShowDialog();
    }

    public static string? Choose(Window owner, string title, string message, string dismissKey, IReadOnlyList<string> choices)
    {
        var dialog = new LocalizedDialog(owner, title, message, "Common.OK", true);
        dialog.AcceptButton.Visibility = Visibility.Collapsed;
        dialog.CancelButton.Content = LocalizationService.Current[dismissKey];
        string? selected = null;
        foreach (var key in choices)
        {
            var button = new Button { Content = LocalizationService.Current[key], Margin = new Thickness(0, 0, 8, 5) };
            button.Click += (_, _) => { selected = key; dialog.DialogResult = true; };
            dialog.Actions.Children.Add(button);
        }
        dialog.ShowDialog();
        return selected;
    }

    private void Accept(object sender, RoutedEventArgs e) => DialogResult = true;
}
