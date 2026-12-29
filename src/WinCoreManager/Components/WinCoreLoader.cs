using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace WinCoreManager.Components;

public enum LoaderVariant
{
    Small,
    Medium,
    Large,
    Splash,
}

/// <summary>
/// Carregamento indeterminado do WinCore: três pontos que pulsam em onda. Anima só enquanto está visível, com a janela
/// não minimizada e as animações do Windows ligadas; fora disso fica estático e sem relógios ativos.
/// </summary>
public sealed class WinCoreLoader : StackPanel
{
    private static readonly ParallelTimeline Pulses = CreatePulses();

    /// <summary>Herdada: definir no ProgressBar escolhe o tamanho do carregador dentro do template.</summary>
    public static readonly DependencyProperty VariantProperty = DependencyProperty.RegisterAttached(
        "Variant", typeof(LoaderVariant), typeof(WinCoreLoader),
        new FrameworkPropertyMetadata(LoaderVariant.Medium, FrameworkPropertyMetadataOptions.Inherits,
            static (target, _) => (target as WinCoreLoader)?.Resize()));

    public static LoaderVariant GetVariant(DependencyObject target) => (LoaderVariant)target.GetValue(VariantProperty);
    public static void SetVariant(DependencyObject target, LoaderVariant value) => target.SetValue(VariantProperty, value);

    private static readonly DependencyProperty RichProperty = DependencyProperty.Register(
        "Rich", typeof(bool), typeof(WinCoreLoader), new PropertyMetadata(true,
            static (target, _) => ((WinCoreLoader)target).Update()));

    private Window? _window;

    public WinCoreLoader()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        for (var i = 0; i < 3; i++)
        {
            var dot = new Ellipse
            {
                // Degradê estático para manter os três pontos legíveis sem animação.
                Opacity = 0.5 + i * 0.25,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(),
            };
            dot.SetResourceReference(Shape.FillProperty, "ProgressFillBrush");
            Children.Add(dot);
        }

        Resize();
        SetResourceReference(RichProperty, "RichVisuals");
        IsVisibleChanged += (_, _) => Update();
        Loaded += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
            SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
            Track(Window.GetWindow(this));
            Update();
        };
        Unloaded += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
            Track(null);
            Update();
        };
    }

    // IsVisible stays true in a minimized window, so the window state has to be followed too.
    private void Track(Window? window)
    {
        if (_window is not null) _window.StateChanged -= OnWindowStateChanged;
        _window = window;
        if (_window is not null) _window.StateChanged += OnWindowStateChanged;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => Update();

    internal ClockGroup? PulseClock { get; private set; }
    internal bool IsAnimating => PulseClock is not null;

    private void Resize()
    {
        var size = GetVariant(this) switch
        {
            LoaderVariant.Small => 5d,
            LoaderVariant.Large => 12d,
            LoaderVariant.Splash => 11d,
            _ => 8d,
        };
        foreach (Ellipse dot in Children)
        {
            dot.Width = dot.Height = size;
            dot.Margin = new Thickness(size * 0.28, 1, size * 0.28, 1);
        }
    }

    private void OnSystemParameterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
            Dispatcher.BeginInvoke(Update);
    }

    private void Update()
    {
        var animate = IsLoaded && IsVisible && _window?.WindowState != WindowState.Minimized && (bool)GetValue(RichProperty) &&
            SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        if (animate == IsAnimating) return;
        if (animate)
            PulseClock = (ClockGroup)Pulses.CreateClock();
        else
        {
            PulseClock!.Controller!.Remove();
            PulseClock = null;
        }
        for (var i = 0; i < Children.Count; i++)
        {
            var dot = (Ellipse)Children[i];
            var scale = (ScaleTransform)dot.RenderTransform;
            var fade = (AnimationClock?)PulseClock?.Children[i * 2];
            var grow = (AnimationClock?)PulseClock?.Children[i * 2 + 1];
            dot.ApplyAnimationClock(OpacityProperty, fade);
            scale.ApplyAnimationClock(ScaleTransform.ScaleXProperty, grow);
            scale.ApplyAnimationClock(ScaleTransform.ScaleYProperty, grow);
        }
    }

    private static ParallelTimeline CreatePulses()
    {
        var pulses = new ParallelTimeline();
        for (var i = 0; i < 3; i++)
        {
            pulses.Children.Add(Pulse(0.35, 1, i));
            pulses.Children.Add(Pulse(0.65, 1.05, i));
        }
        Timeline.SetDesiredFrameRate(pulses, 30);
        pulses.Freeze();
        return pulses;
    }

    private static DoubleAnimation Pulse(double from, double to, int index)
    {
        var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(480))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = TimeSpan.FromMilliseconds(160 * index),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        return animation;
    }
}
