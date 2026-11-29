using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WinCoreManager.Helpers;

internal static class ProgressMotion
{
    internal static readonly DependencyProperty AnimateProperty = DependencyProperty.RegisterAttached(
        "Animate", typeof(bool), typeof(ProgressMotion), new PropertyMetadata(false, Attach));

    public static bool GetAnimate(DependencyObject target) => (bool)target.GetValue(AnimateProperty);
    public static void SetAnimate(DependencyObject target, bool value) => target.SetValue(AnimateProperty, value);

    private static void Attach(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Border bar || args.NewValue is not true) return;
        bar.IsVisibleChanged += (_, _) => Update(bar);

        void OnPreferenceChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
                _ = bar.Dispatcher.InvokeAsync(() => Update(bar));
        }

        bar.Loaded += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged += OnPreferenceChanged;
            Update(bar);
        };
        bar.Unloaded += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= OnPreferenceChanged;
            Update(bar);
        };
    }

    private static void Update(Border bar)
    {
        if (bar.Background is not LinearGradientBrush source) return;
        if (!bar.IsLoaded || !bar.IsVisible || !SystemParameters.ClientAreaAnimation)
        {
            if (source.RelativeTransform is TranslateTransform { IsFrozen: false } previous)
                previous.BeginAnimation(TranslateTransform.XProperty, null);
            return;
        }

        var brush = source.Clone();
        var offset = new TranslateTransform();
        brush.RelativeTransform = offset;
        bar.SetCurrentValue(Border.BackgroundProperty, brush);
        offset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-0.7, 0.7, TimeSpan.FromSeconds(1.4))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        });
    }
}
