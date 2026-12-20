using System.Windows;

namespace WinCoreManager.Helpers;

/// <summary>Estado de apresentação do menu lateral, herdado pelos itens: o modelo de exibição só guarda a preferência.</summary>
public static class Sidebar
{
    public static readonly DependencyProperty IsCollapsedProperty = DependencyProperty.RegisterAttached(
        "IsCollapsed", typeof(bool), typeof(Sidebar),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static readonly DependencyProperty ShowFocusLayerProperty = DependencyProperty.RegisterAttached(
        "ShowFocusLayer", typeof(bool), typeof(Sidebar), new PropertyMetadata(false));

    public static bool GetIsCollapsed(DependencyObject element) => (bool)element.GetValue(IsCollapsedProperty);
    public static void SetIsCollapsed(DependencyObject element, bool value) => element.SetValue(IsCollapsedProperty, value);
    public static bool GetShowFocusLayer(DependencyObject element) => (bool)element.GetValue(ShowFocusLayerProperty);
    public static void SetShowFocusLayer(DependencyObject element, bool value) => element.SetValue(ShowFocusLayerProperty, value);
}
