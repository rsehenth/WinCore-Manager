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
    private string? _pendingConfirmationAction;

    internal ShutdownDialog(Window? owner, Func<ShutdownPlan> collect, Func<bool>? canBackground = null)
    {
        InitializeComponent();
        if (owner?.IsVisible == true) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _collect = collect;
        _canBackground = canBackground;
        if (_canBackground is not null) BackgroundIntroduction.Visibility = Visibility.Visible;
        // Height follows the content (operations come and go while open), never beyond the screen.
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 48);
        Plan = collect();
        Render();
        // Lives only while the dialog is open: operations end or start while the person decides.
        _refresh = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Refresh(), Dispatcher);
        Loaded += (_, _) => { _refresh.Start(); FocusKeep(); };
        Closed += (_, _) => _refresh.Stop();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape && _pendingConfirmationAction is not null)
            {
                _pendingConfirmationAction = null;
                Render();
                FocusKeep();
                e.Handled = true;
            }
        };
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
    }

    internal ShutdownPlan Plan { get; private set; }
    internal string? Selected { get; private set; }
    internal bool IsConfirmingCancellation => _pendingConfirmationAction is not null;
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
        if (_pendingConfirmationAction is not null && !Plan.Actions.Contains(_pendingConfirmationAction))
            _pendingConfirmationAction = null;
        Render();
    }

    /// <summary>Handles an interactive button click; requests explicit confirmation before cancelling active operations.</summary>
    internal void ClickAction(string action)
    {
        if (action is ShutdownPlan.CancelAndClose or ShutdownPlan.CloseWithoutWaiting && _pendingConfirmationAction is null)
        {
            Refresh();
            if (!Plan.Actions.Contains(action)) return;
            _pendingConfirmationAction = action;
            Render();
            FocusKeep();
            return;
        }
        Choose(action);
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
        var confirming = _pendingConfirmationAction is not null;
        var signature = (_canBackground is null ? Plan.Signature : Plan.Signature + canBackground) + "|confirm:" + (_pendingConfirmationAction ?? "");
        if (signature == _signature) return;
        _signature = signature;
        var loc = LocalizationService.Current;

        if (_canBackground is not null)
            BackgroundIntroduction.Visibility = confirming ? Visibility.Collapsed : Visibility.Visible;
        ConfirmIntroduction.Visibility = confirming ? Visibility.Visible : Visibility.Collapsed;

        Header.Text = Plan.Header;
        Header.Visibility = !confirming && Plan.Operations.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        OperationList.ItemsSource = Plan.Operations;
        ListScroll.Visibility = Plan.Operations.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(OperationList, confirming ? loc["Shutdown.ConfirmCancelTitle"] : Plan.Header);

        var notes = Plan.Notes;
        if (!confirming)
        {
            if (_canBackground is not null && !canBackground) notes = [.. notes, loc["Tray.BackgroundBlocked"]];
            else if (canBackground && Plan.RequiresConfirmation)
                notes = [.. notes, loc[Plan.OffersCloseWithoutWaiting ? "UpdateOperation.BackgroundAfterCancellation" : "Tray.BackgroundContinues"]];
        }
        NoteList.ItemsSource = notes;

        Question.Text = confirming ? loc["Shutdown.ConfirmCancelQuestion"] : Plan.Question;
        Question.Visibility = confirming || _canBackground is null || Plan.RequiresConfirmation ? Visibility.Visible : Visibility.Collapsed;
        AlwaysClose.Visibility = !confirming && _canBackground is not null && !Plan.RequiresConfirmation ? Visibility.Visible : Visibility.Collapsed;
        if (confirming || Plan.RequiresConfirmation) AlwaysClose.IsChecked = false;

        var keepFocused = Actions.IsKeyboardFocusWithin;
        Actions.Children.Clear();

        if (confirming)
        {
            var pending = _pendingConfirmationAction!;
            var confirmButton = new Button
            {
                Content = loc["Shutdown.ConfirmCancelAction"],
                Tag = pending,
                IsEnabled = Plan.Actions.Contains(pending),
                Margin = Spacing(0),
                MinWidth = ActionMinWidth,
                ContentTemplate = (DataTemplate)FindResource("ActionExit"),
            };
            AutomationProperties.SetName(confirmButton, loc["Shutdown.ConfirmCancelAction"]);
            confirmButton.Click += (_, _) => Choose(pending);
            Actions.Children.Add(confirmButton);

            var backButton = new Button
            {
                Content = loc["Shutdown.Back"],
                Margin = Spacing(1),
                MinWidth = ActionMinWidth,
                IsDefault = true,
                ContentTemplate = (DataTemplate)FindResource("ActionCancel"),
            };
            AutomationProperties.SetName(backButton, loc["Shutdown.Back"]);
            backButton.Click += (_, _) =>
            {
                _pendingConfirmationAction = null;
                Render();
                FocusKeep();
            };
            Actions.Children.Add(backButton);
            FitWidth();
            if (keepFocused) FocusKeep();
            return;
        }

        var actions = _canBackground is null ? Plan.Actions.Skip(1).Append(ShutdownPlan.Keep)
            : new[] { ShutdownPlan.RunInBackground, Plan.PrimaryAction ?? ShutdownPlan.Close,
                Plan.OffersCloseWithoutWaiting ? ShutdownPlan.CloseWithoutWaiting : null, ShutdownPlan.Keep }.OfType<string>();
        foreach (var action in actions)
        {
            var label = Plan.OffersCloseWithoutWaiting && action == Plan.PrimaryAction ? "UpdateOperation.WaitAndExit"
                : _canBackground is null ? action
                : action == ShutdownPlan.Keep ? "Shutdown.Back"
                : action == ShutdownPlan.RunInBackground ? "Shutdown.Background"
                : action == ShutdownPlan.CancelAndClose ? "Shutdown.CancelOperationsAndClose"
                : action == (Plan.PrimaryAction ?? ShutdownPlan.Close) ? "Tray.ExitCompletely"
                : action;
            var button = new Button
            {
                Content = loc[label],
                Tag = action,
                IsEnabled = action == ShutdownPlan.RunInBackground ? canBackground : Plan.Actions.Contains(action),
                Margin = Spacing(Actions.Children.Count),
                MinWidth = _canBackground is null ? 0 : ActionMinWidth,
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
                // The short label keeps its full meaning for assistive technology.
                if (label is "Shutdown.Background" or "Shutdown.Back")
                    AutomationProperties.SetHelpText(button, loc[label == "Shutdown.Back" ? "Shutdown.ReturnToApp" : ShutdownPlan.RunInBackground]);
            }
            button.Click += (_, _) => ClickAction(action);
            Actions.Children.Add(button);
        }
        FitWidth();
        if (keepFocused) FocusKeep();
    }

    private const double ActionMinWidth = 104;

    // Same gap between buttons; the top margin separates rows only if a very narrow screen wraps them.
    private static Thickness Spacing(int index) => new(index == 0 ? 0 : 8, 6, 0, 0);

    // The content takes the width its row of actions needs (labels differ by language and state), never
    // narrower than the minimum nor wider than the screen, where the row wraps instead of clipping.
    // It only grows while open, so switching to the shorter confirmation row does not make the window jump.
    private void FitWidth()
    {
        Actions.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var available = Math.Max(MinWidth, SystemParameters.WorkArea.Width - 96) - Root.Margin.Left - Root.Margin.Right;
        var width = Math.Min(Math.Max(Actions.DesiredSize.Width, MinWidth - Root.Margin.Left - Root.Margin.Right), available);
        Root.Width = double.IsNaN(Root.Width) ? width : Math.Max(Root.Width, width);
    }

    private void FocusKeep() => Actions.Children.OfType<Button>().LastOrDefault()?.Focus();
}
