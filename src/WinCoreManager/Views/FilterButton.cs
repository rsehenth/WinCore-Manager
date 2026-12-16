using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WinCoreManager.Views;

/// <summary>
/// A quick-filter button that keeps the Button look but reads as one option of a group: screen readers
/// announce the visible label and count, whether it is the selected filter and whether it is available.
/// </summary>
public sealed class FilterButton : Button
{
    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.Register(
        nameof(IsSelected), typeof(bool), typeof(FilterButton), new PropertyMetadata(false, OnIsSelectedChanged));

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static void OnIsSelectedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (UIElementAutomationPeer.FromElement((FilterButton)d) is Peer peer)
            peer.RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, e.OldValue, e.NewValue);
    }

    private sealed class Peer(FilterButton owner) : ButtonAutomationPeer(owner), ISelectionItemProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.RadioButton;

        // A radio-style option is activated through Select, not Invoke.
        public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
        {
            PatternInterface.SelectionItem => this,
            PatternInterface.Invoke => null,
            _ => base.GetPattern(patternInterface),
        };

        // Label and count as shown, e.g. "With problems, 2"; the visible text is already localized.
        protected override string GetNameCore()
        {
            var explicitName = AutomationProperties.GetName(owner);
            if (!string.IsNullOrWhiteSpace(explicitName)) return explicitName;
            var parts = new List<string>();
            Collect(owner.Content, parts);
            return parts.Count > 0 ? string.Join(", ", parts) : base.GetNameCore();
        }

        private static void Collect(object? node, List<string> parts)
        {
            switch (node)
            {
                case string text when !string.IsNullOrWhiteSpace(text):
                    parts.Add(text.Trim());
                    break;
                case TextBlock block when !string.IsNullOrWhiteSpace(block.Text):
                    parts.Add(block.Text.Trim());
                    break;
                case DependencyObject element:
                    foreach (var child in LogicalTreeHelper.GetChildren(element)) Collect(child, parts);
                    break;
            }
        }

        bool ISelectionItemProvider.IsSelected => owner.IsSelected;
        IRawElementProviderSimple? ISelectionItemProvider.SelectionContainer => null;

        void ISelectionItemProvider.Select()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            // Posted like WPF's own Invoke, so the automation caller is never held by the command.
            owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, owner.OnClick);
        }

        void ISelectionItemProvider.AddToSelection() => throw new InvalidOperationException();
        void ISelectionItemProvider.RemoveFromSelection() => throw new InvalidOperationException();
    }
}
