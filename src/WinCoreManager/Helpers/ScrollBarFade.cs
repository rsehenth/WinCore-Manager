using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WinCoreManager.Helpers;

/// <summary>
/// Scrollbar discreta: quase invisível parada, cheia com o ponteiro sobre a área rolável ou arrastando, e um pulso que
/// se apaga sozinho quando a posição muda (roda, teclado, trackpad). Sem timers: o próprio relógio da animação espera.
/// A barra continua presente, clicável e acessível; só a opacidade muda.
/// </summary>
internal static class ScrollBarFade
{
    internal const double IdleOpacity = 0.28;

    internal static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ScrollBarFade), new PropertyMetadata(false, Attach));

    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    private static readonly DependencyProperty RichProperty = DependencyProperty.RegisterAttached(
        "Rich", typeof(bool), typeof(ScrollBarFade), new PropertyMetadata(true,
            static (target, _) =>
            {
                if (target is ScrollBar { IsLoaded: true } bar) Settle(bar, bar.IsMouseOver);
            }));

    private static void Attach(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not ScrollBar bar || args.NewValue is not true) return;
        bar.SetResourceReference(RichProperty, "RichVisuals");
        FrameworkElement? owner = null;
        void Enter(object sender, MouseEventArgs e) => Settle(bar, true);
        void Leave(object sender, MouseEventArgs e) => Settle(bar, bar.IsMouseCaptureWithin);

        bar.Loaded += (_, _) =>
        {
            owner = bar.TemplatedParent as ScrollViewer ?? (FrameworkElement)bar;
            owner.MouseEnter += Enter;
            owner.MouseLeave += Leave;
            // A página nova já mostra a barra parada; sem o fade de 1,1 s em cada ScrollBar carregada.
            if (owner.IsMouseOver || !Animates(bar)) Settle(bar, owner.IsMouseOver);
            else bar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(IdleOpacity, TimeSpan.Zero));
        };
        bar.Unloaded += (_, _) =>
        {
            if (owner is null) return;
            owner.MouseEnter -= Enter;
            owner.MouseLeave -= Leave;
            owner = null;
            bar.BeginAnimation(UIElement.OpacityProperty, null);
        };
        bar.IsMouseCaptureWithinChanged += (_, _) => Settle(bar, bar.IsMouseCaptureWithin || owner?.IsMouseOver == true);
        bar.ValueChanged += (_, _) =>
        {
            if (owner is null || owner.IsMouseOver || bar.IsMouseCaptureWithin || !Animates(bar)) return;
            Fade(bar, from: 1, hold: 900, to: IdleOpacity, duration: 500);
        };
    }

    /// <summary>Sem animações no Windows ou no alto contraste a barra fica sempre cheia.</summary>
    private static bool Animates(ScrollBar bar) =>
        (bool)bar.GetValue(RichProperty) && !Motion.GetSuspended(bar) &&
        SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    private static void Settle(ScrollBar bar, bool active)
    {
        if (!Animates(bar))
        {
            bar.BeginAnimation(UIElement.OpacityProperty, null);
            bar.Opacity = 1;
            return;
        }

        if (active) Fade(bar, bar.Opacity, hold: 0, to: 1, duration: 120);
        else Fade(bar, bar.Opacity, hold: 500, to: IdleOpacity, duration: 600);
    }

    private static void Fade(ScrollBar bar, double from, int hold, double to, int duration)
    {
        // A espera usa BeginTime: um relógio ativo com valor constante faz o WPF renderizar quadros que o compositor não
        // apresenta (NOPRESENT), e esse ciclo adia o trabalho Input/Background da Dispatcher por até 500 ms.
        bar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(from, TimeSpan.Zero));
        bar.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(duration)) { BeginTime = TimeSpan.FromMilliseconds(hold) },
            HandoffBehavior.Compose);
    }
}
