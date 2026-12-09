using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;

namespace WinCoreManager.Views;

/// <summary>One close confirmation for every running operation; it follows the live state while open.</summary>
internal partial class ShutdownDialog : Window
{
    private readonly Func<ShutdownPlan> _collect;
    private readonly Func<bool>? _canBackground;
    private readonly DispatcherTimer _refresh;
    private string _signature = string.Empty;

    internal ShutdownDialog(Window? owner, Func<ShutdownPlan> collect, Func<bool>? canBackground = null)
    {
        InitializeComponent();
        if (owner?.IsVisible == true) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _collect = collect;
        _canBackground = canBackground;
        if (_canBackground is not null)
        {
            BackgroundIntroduction.Visibility = Visibility.Visible;
            Width = Math.Min(660, SystemParameters.WorkArea.Width);
        }
        Plan = collect();
        Render();
        // Lives only while the dialog is open: operations end or start while the person decides.
        _refresh = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Refresh(), Dispatcher);
        Loaded += (_, _) => { _refresh.Start(); FocusKeep(); };
        Closed += (_, _) => _refresh.Stop();
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
    }

    internal ShutdownPlan Plan { get; private set; }
    internal string? Selected { get; private set; }
    internal bool AlwaysCloseSelected => Selected == ShutdownPlan.Close && AlwaysClose.IsChecked == true;

    internal static (string? Action, bool AlwaysClose) AskWindow(Window owner, Func<ShutdownPlan> collect, Func<bool> canBackground)
    {
        var dialog = new ShutdownDialog(owner, collect, canBackground);
        dialog.ShowDialog();
        return (dialog.Selected, dialog.AlwaysCloseSelected);
    }

    internal static string? Ask(Window owner, Func<ShutdownPlan> collect, Func<bool>? canBackground = null)
    {
        var dialog = new ShutdownDialog(owner, collect, canBackground);
        dialog.ShowDialog();
        return dialog.Selected;
    }

    internal void Refresh()
    {
        Plan = _collect();
        Render();
    }

    /// <summary>Accepts an action only if the state at this moment still offers it.</summary>
    internal void Choose(string action)
    {
        if (action == ShutdownPlan.Keep)
        {
            Selected = action;
            DialogResult = false;
            return;
        }
        Refresh();
        if (action == ShutdownPlan.RunInBackground ? _canBackground?.Invoke() != true : !Plan.Actions.Contains(action))
            return;
        Selected = action;
        DialogResult = true;
    }

    private void Render()
    {
        var canBackground = _canBackground?.Invoke() == true;
        var signature = _canBackground is null ? Plan.Signature : Plan.Signature + canBackground;
        if (signature == _signature) return;
        _signature = signature;
        var loc = LocalizationService.Current;
        Header.Text = Plan.Header;
        Header.Visibility = Plan.Operations.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        OperationList.ItemsSource = Plan.Operations;
        ListScroll.Visibility = Header.Visibility;
        AutomationProperties.SetName(OperationList, Plan.Header);
        var notes = Plan.Notes;
        if (_canBackground is not null && !canBackground) notes = [.. notes, loc["Tray.BackgroundBlocked"]];
        else if (canBackground && Plan.RequiresConfirmation)
            notes = [.. notes, loc[Plan.OffersCloseWithoutWaiting ? "UpdateOperation.BackgroundAfterCancellation" : "Tray.BackgroundContinues"]];
        NoteList.ItemsSource = notes;
        Question.Text = Plan.Question;
        Question.Visibility = _canBackground is null || Plan.RequiresConfirmation ? Visibility.Visible : Visibility.Collapsed;
        AlwaysClose.Visibility = _canBackground is not null && !Plan.RequiresConfirmation ? Visibility.Visible : Visibility.Collapsed;
        if (Plan.RequiresConfirmation) AlwaysClose.IsChecked = false;
        var keepFocused = Actions.IsKeyboardFocusWithin;
        Actions.Children.Clear();
        var actions = _canBackground is null ? Plan.Actions.Skip(1).Append(ShutdownPlan.Keep)
            : new[] { ShutdownPlan.RunInBackground, Plan.PrimaryAction ?? ShutdownPlan.Close,
                Plan.OffersCloseWithoutWaiting ? ShutdownPlan.CloseWithoutWaiting : null, ShutdownPlan.Keep }.OfType<string>();
        foreach (var action in actions)
        {
            var label = Plan.OffersCloseWithoutWaiting && action == Plan.PrimaryAction ? "UpdateOperation.WaitAndExit"
                : _canBackground is null ? action : action == ShutdownPlan.Keep ? "Common.Cancel"
                : action == (Plan.PrimaryAction ?? ShutdownPlan.Close) ? "Tray.ExitCompletely" : action;
            var button = new Button
            {
                Content = loc[label],
                Tag = action,
                IsEnabled = action == ShutdownPlan.RunInBackground ? canBackground : Plan.Actions.Contains(action),
                Margin = new Thickness(10, 0, 0, 5),
                MinWidth = _canBackground is null ? 0 : 118,
                IsCancel = action == ShutdownPlan.Keep,
                IsDefault = action == ShutdownPlan.Keep,
            };
            if (_canBackground is not null)
            {
                // Content stays the localized text; only its presentation gains the icon and hierarchy.
                button.ContentTemplate = (DataTemplate)FindResource(action == ShutdownPlan.Keep ? "ActionCancel"
                    : action == ShutdownPlan.RunInBackground ? "ActionBackground" : "ActionExit");
                if (action == ShutdownPlan.RunInBackground) button.Style = (Style)FindResource("PrimaryButton");
                AutomationProperties.SetName(button, loc[label]);
            }
            button.Click += (_, _) => Choose(action);
            Actions.Children.Add(button);
        }
        if (keepFocused) FocusKeep();
    }

    private void FocusKeep() => Actions.Children.OfType<Button>().LastOrDefault()?.Focus();
}
