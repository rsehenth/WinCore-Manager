using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WinCoreManager.Components;

/// <summary>
/// Barra indeterminada horizontal do WinCore: uma faixa deslizante sobre a trilha, em vez dos três pontos do
/// <see cref="WinCoreLoader"/>. A faixa é pintada com o próprio pincel de progresso do tema, então acompanha Dark e Light.
/// Anima só enquanto está visível e com as animações do Windows ligadas; fora disso fica estática e sem relógios ativos.
/// </summary>
public sealed class WinCoreMarquee : Border
{
    private static readonly Duration Cycle = TimeSpan.FromMilliseconds(1400);

    /// <summary>Fração da largura ocupada pela faixa, do início ao fim do ciclo.</summary>
    private const double BandStart = 0.10;
    private const double BandEnd = 0.34;

    private readonly TranslateTransform _shift = new();

    private static readonly DependencyProperty RichProperty = DependencyProperty.Register(
        "Rich", typeof(bool), typeof(WinCoreMarquee), new PropertyMetadata(true,
            static (target, _) => ((WinCoreMarquee)target).Update()));

    public WinCoreMarquee()
    {
        CornerRadius = new CornerRadius(4);
        ClipToBounds = true;
        IsHitTestVisible = false;
        SetResourceReference(BackgroundProperty, "ProgressFillBrush");
        OpacityMask = CreateMask(_shift);

        SetResourceReference(RichProperty, "RichVisuals");
        IsVisibleChanged += (_, _) => Update();
        Loaded += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
            SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
            Update();
        };
        Unloaded += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
            Update();
        };
    }

    /// <summary>Relógio da faixa deslizante; nulo quando não há animação em curso.</summary>
    internal AnimationClock? ShiftClock { get; private set; }

    internal bool IsAnimating => ShiftClock is not null;

    private void OnSystemParameterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
            Dispatcher.BeginInvoke(Update);
    }

    private void Update()
    {
        var animate = IsLoaded && IsVisible && (bool)GetValue(RichProperty) &&
            SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        if (animate == IsAnimating) return;
        if (animate)
        {
            ShiftClock = CreateSlide().CreateClock();
            _shift.ApplyAnimationClock(TranslateTransform.XProperty, ShiftClock);
        }
        else
        {
            ShiftClock!.Controller!.Remove();
            _shift.ApplyAnimationClock(TranslateTransform.XProperty, null);
            ShiftClock = null;
            _shift.X = 0;
        }
    }

    /// <summary>
    /// Máscara periódica de largura 1: a faixa atravessa a barra e o ciclo recomeça sem salto ao deslocar exatamente
    /// uma largura. O deslocamento é relativo à área da barra, então não depende da largura em pixels.
    /// </summary>
    private static LinearGradientBrush CreateMask(TranslateTransform shift) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(1, 0),
        MappingMode = BrushMappingMode.RelativeToBoundingBox,
        SpreadMethod = GradientSpreadMethod.Repeat,
        RelativeTransform = shift,
        GradientStops =
        {
            new GradientStop(Colors.Transparent, 0),
            new GradientStop(Colors.Transparent, BandStart),
            new GradientStop(Colors.Black, BandStart),
            new GradientStop(Colors.Black, BandEnd),
            new GradientStop(Colors.Transparent, BandEnd),
            new GradientStop(Colors.Transparent, 1),
        },
    };

    private static DoubleAnimation CreateSlide()
    {
        var slide = new DoubleAnimation(0, 1, Cycle) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(slide, 30);
        return slide;
    }
}
