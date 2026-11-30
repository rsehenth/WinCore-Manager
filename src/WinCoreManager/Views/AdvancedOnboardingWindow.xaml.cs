using System.Windows;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;

namespace WinCoreManager.Views;

internal sealed partial class AdvancedOnboardingWindow : Window
{
    private readonly Func<Task> _activate;

    // Closing the dialog never abandons this task: the caller awaits it and reports the result.
    internal Task? Activation { get; private set; }

    public AdvancedOnboardingWindow(Window owner, string setupPlanKey, Func<Task> activate, bool canConfigure)
    {
        InitializeComponent();
        Owner = owner;
        _activate = activate;
        SetupPlan.DataContext = new LocalizedMessages(setupPlanKey);
        EnableAdvanced.Visibility = canConfigure ? Visibility.Visible : Visibility.Collapsed;
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
    }

    private async void Activate(object sender, RoutedEventArgs e)
    {
        if (Activation is not null) return;
        ContinueLimited.IsEnabled = EnableAdvanced.IsEnabled = false;
        SetupPlan.DataContext = new LocalizedMessages("Advanced.ActivatingDetails");
        Activation = _activate();
        await Activation;
        if (IsVisible) DialogResult = true;
    }
}
