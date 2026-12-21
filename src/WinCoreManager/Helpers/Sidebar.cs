using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace WinCoreManager.Helpers;

/// <summary>Estado de apresentação do menu lateral, herdado pelos itens: o modelo de exibição só guarda a preferência.</summary>
public static class Sidebar
{
    public static readonly DependencyProperty IsCollapsedProperty = DependencyProperty.RegisterAttached(
        "IsCollapsed", typeof(bool), typeof(Sidebar),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static readonly DependencyProperty ShowFocusLayerProperty = DependencyProperty.RegisterAttached(
        "ShowFocusLayer", typeof(bool), typeof(Sidebar), new PropertyMetadata(false));

    /// <summary>True only while an opted-in item holds focus that did not come from a mouse, pen or touch press.</summary>
    public static readonly DependencyProperty IsFocusCueVisibleProperty = DependencyProperty.RegisterAttached(
        "IsFocusCueVisible", typeof(bool), typeof(Sidebar), new PropertyMetadata(false));

    private static readonly DependencyProperty PointerPressedProperty = DependencyProperty.RegisterAttached(
        "PointerPressed", typeof(bool), typeof(Sidebar), new PropertyMetadata(false));

    static Sidebar()
    {
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(OnPointerDown), true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewStylusDownEvent, new StylusDownEventHandler(OnPointerDown), true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewTouchDownEvent, new EventHandler<TouchEventArgs>(OnPointerDown), true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocus), true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocus), true);
    }

    public static bool GetIsCollapsed(DependencyObject element) => (bool)element.GetValue(IsCollapsedProperty);
    public static void SetIsCollapsed(DependencyObject element, bool value) => element.SetValue(IsCollapsedProperty, value);
    public static bool GetShowFocusLayer(DependencyObject element) => (bool)element.GetValue(ShowFocusLayerProperty);
    public static void SetShowFocusLayer(DependencyObject element, bool value) => element.SetValue(ShowFocusLayerProperty, value);
    public static bool GetIsFocusCueVisible(DependencyObject element) => (bool)element.GetValue(IsFocusCueVisibleProperty);

    // A press (even one cancelled by dragging away) hides the cue; it returns on the next keyboard focus change.
    private static void OnPointerDown(object? sender, EventArgs e)
    {
        if (sender is not DependencyObject item || !GetShowFocusLayer(item)) return;
        item.SetValue(PointerPressedProperty, true);
        item.SetValue(IsFocusCueVisibleProperty, false);
    }

    private static void OnFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not UIElement item || !ReferenceEquals(e.OriginalSource, item) || !GetShowFocusLayer(item)) return;
        var pointer = (bool)item.GetValue(PointerPressedProperty);
        item.SetValue(PointerPressedProperty, false);
        item.SetValue(IsFocusCueVisibleProperty, e.RoutedEvent == UIElement.GotKeyboardFocusEvent && !pointer &&
            InputManager.Current.MostRecentInputDevice is not (MouseDevice or StylusDevice or TouchDevice));
    }
}
