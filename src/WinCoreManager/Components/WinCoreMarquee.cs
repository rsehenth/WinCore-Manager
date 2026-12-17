using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using WinCoreManager.Helpers;

namespace WinCoreManager.Components;

/// <summary>
/// Barra de progresso do WinCore, determinada e indeterminada: cápsula com a moldura e o vidro pré-renderizados das barras
/// do Benchmark, plana nas skins minimalistas. Desenha o valor do <c>ProgressBar</c> que a hospeda e nunca avança além dele.
/// As animações seguem o <see cref="MotionGate"/>: pausam com a janela inativa e não deixam relógio depois de oculta.
/// </summary>
public sealed class WinCoreMarquee : FrameworkElement
{
    private static readonly TimeSpan Cycle = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan Glide = TimeSpan.FromMilliseconds(260);
    private const double Band = .34;

    /// <summary>Definida no ProgressBar: a operação foi cancelada.</summary>
    public static readonly DependencyProperty CanceledProperty = DependencyProperty.RegisterAttached(
        "Canceled", typeof(bool), typeof(WinCoreMarquee), new PropertyMetadata(false));
    public static bool GetCanceled(DependencyObject target) => (bool)target.GetValue(CanceledProperty);
    public static void SetCanceled(DependencyObject target, bool value) => target.SetValue(CanceledProperty, value);

    /// <summary>Definida no ProgressBar: a operação terminou com erro. Prevalece sobre cancelada.</summary>
    public static readonly DependencyProperty FailedProperty = DependencyProperty.RegisterAttached(
        "Failed", typeof(bool), typeof(WinCoreMarquee), new PropertyMetadata(false));
    public static bool GetFailed(DependencyObject target) => (bool)target.GetValue(FailedProperty);
    public static void SetFailed(DependencyObject target, bool value) => target.SetValue(FailedProperty, value);

    public static readonly DependencyProperty ValueProperty = Input(nameof(Value), 0d);
    public static readonly DependencyProperty MinimumProperty = Input(nameof(Minimum), 0d);
    public static readonly DependencyProperty MaximumProperty = Input(nameof(Maximum), 100d);
    public static readonly DependencyProperty IsIndeterminateProperty = Input(nameof(IsIndeterminate), false);
    public static readonly DependencyProperty IsCanceledProperty = Input(nameof(IsCanceled), false);
    public static readonly DependencyProperty IsFailedProperty = Input(nameof(IsFailed), false);

    /// <summary>Fração desenhada. O valor base é sempre o real; só a transição até ele é animada.</summary>
    private static readonly DependencyProperty ShownProperty = Paint("Shown", 0d);
    private static readonly DependencyProperty FillProperty = Paint<Brush?>("Fill", null);
    private static readonly DependencyProperty NeutralProperty = Paint<Brush?>("Neutral", null);
    private static readonly DependencyProperty SuccessProperty = Paint<Brush?>("Success", null);
    private static readonly DependencyProperty DangerProperty = Paint<Brush?>("Danger", null);
    private static readonly DependencyProperty TrackProperty = Paint<Brush?>("Track", null);
    private static readonly DependencyProperty RimProperty = Paint<Brush?>("Rim", null);
    private static readonly DependencyProperty GlowProperty = Paint<Brush?>("Glow", null);
    private static readonly DependencyProperty FrameProperty = Paint<ImageSource?>("Frame", null);
    private static readonly DependencyProperty GlassProperty = Paint<ImageSource?>("Glass", null);

    private static readonly ConditionalWeakTable<BitmapSource, ImageBrush[]> Slices = new();

    private readonly TranslateTransform _shift = new();
    private readonly MotionGate _gate;
    private bool _paused;

    public WinCoreMarquee()
    {
        IsHitTestVisible = false;
        SetResourceReference(FillProperty, "ScoreBarFillBrush");
        SetResourceReference(NeutralProperty, "ScoreBarNeutralFillBrush");
        SetResourceReference(SuccessProperty, "SuccessBrush");
        SetResourceReference(DangerProperty, "DangerBrush");
        SetResourceReference(TrackProperty, "ScoreBarTrackBrush");
        SetResourceReference(RimProperty, "ScoreBarRimBrush");
        SetResourceReference(GlowProperty, "ScoreBarGlowBrush");
        SetResourceReference(FrameProperty, "ScoreBarFrameImage");
        SetResourceReference(GlassProperty, "ScoreBarGlassImage");
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        _gate = new MotionGate(this, Sync);
        IsVisibleChanged += (_, _) => Sync();
    }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public bool IsIndeterminate { get => (bool)GetValue(IsIndeterminateProperty); set => SetValue(IsIndeterminateProperty, value); }
    public bool IsCanceled { get => (bool)GetValue(IsCanceledProperty); set => SetValue(IsCanceledProperty, value); }
    public bool IsFailed { get => (bool)GetValue(IsFailedProperty); set => SetValue(IsFailedProperty, value); }

    /// <summary>Relógio da faixa deslizante; nulo quando não há animação iniciada.</summary>
    internal AnimationClock? ShiftClock { get; private set; }

    internal bool IsAnimating => ShiftClock is not null && !_paused;

    internal double Fraction => Maximum > Minimum && double.IsFinite(Value)
        ? Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1) : 0;

    internal double ShownFraction => (double)GetValue(ShownProperty);

    internal bool IsCompleted => !IsIndeterminate && !IsCanceled && !IsFailed && Fraction >= 1;

    private static DependencyProperty Input<T>(string name, T fallback) =>
        DependencyProperty.Register(name, typeof(T), typeof(WinCoreMarquee), new FrameworkPropertyMetadata(fallback,
            FrameworkPropertyMetadataOptions.AffectsRender, static (target, _) => ((WinCoreMarquee)target).OnInputChanged()));

    private static DependencyProperty Paint<T>(string name, T fallback) =>
        DependencyProperty.Register(name, typeof(T), typeof(WinCoreMarquee),
            new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    private void OnInputChanged()
    {
        var from = ShownFraction;
        var target = Fraction;
        BeginAnimation(ShownProperty, null);
        SetValue(ShownProperty, target);
        // Recuos (nova operação) e a saída do indeterminado valem na hora; só o avanço desliza.
        if (_gate.Allowed && !IsIndeterminate && target > from)
        {
            var glide = new DoubleAnimation(from, target, Glide)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            };
            Timeline.SetDesiredFrameRate(glide, 30);
            BeginAnimation(ShownProperty, glide);
        }
        Sync();
    }

    private void Sync()
    {
        if (!_gate.Allowed) BeginAnimation(ShownProperty, null);

        var wanted = IsIndeterminate && !IsCanceled && !IsFailed && _gate.Eligible && IsVisible && ActualWidth > 0;
        if (!wanted)
        {
            StopSlide();
            return;
        }
        if (ShiftClock is null)
        {
            if (!_gate.Allowed) return;
            var (inner, band) = Geometry(new Size(ActualWidth, ActualHeight));
            var slide = new DoubleAnimation(-band, inner.Width, Cycle)
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Timeline.SetDesiredFrameRate(slide, 30);
            ShiftClock = slide.CreateClock();
            _shift.ApplyAnimationClock(TranslateTransform.XProperty, ShiftClock);
            _paused = false;
        }
        else if (_gate.Allowed == _paused)
        {
            if (_paused) ShiftClock.Controller!.Resume();
            else ShiftClock.Controller!.Pause();
            _paused = !_paused;
        }
    }

    private void StopSlide()
    {
        if (ShiftClock is null) return;
        ShiftClock.Controller!.Remove();
        _shift.ApplyAnimationClock(TranslateTransform.XProperty, null);
        ShiftClock = null;
        _paused = false;
    }

    private static (Rect Inner, double Band) Geometry(Size size)
    {
        var inset = size.Height / 8;
        var inner = new Rect(inset, inset, Math.Max(0, size.Width - 2 * inset), Math.Max(0, size.Height - 2 * inset));
        return (inner, Math.Max(inner.Height, inner.Width * Band));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        var (inner, band) = Geometry(sizeInfo.NewSize);
        _shift.X = Math.Max(0, (inner.Width - band) / 2); // posição da faixa quando não há animação
        if (sizeInfo.WidthChanged) StopSlide(); // o percurso é em pixels
        Sync();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var outer = new Rect(RenderSize);
        if (outer.Width < outer.Height || outer.Height <= 0) return;
        var radius = outer.Height / 2;
        var (inner, band) = Geometry(RenderSize);

        // Pincéis do Alto Contraste têm cores dinâmicas e não congelam: nada aqui chama Freeze neles.
        var fillBrush = (Brush?)GetValue(IsFailed ? DangerProperty : IsCanceled ? NeutralProperty : IsCompleted ? SuccessProperty : FillProperty);
        dc.DrawRoundedRectangle((Brush?)GetValue(TrackProperty), null, outer, radius, radius);

        var shown = ShownFraction;
        if (IsIndeterminate || shown > 0)
        {
            dc.PushClip(new RectangleGeometry(inner, inner.Height / 2, inner.Height / 2));
            Rect fill;
            if (IsIndeterminate)
            {
                dc.PushTransform(_shift);
                fill = new Rect(inner.Left, inner.Top, band, inner.Height);
            }
            else
            {
                // Abaixo de um diâmetro a ponta arredondada entra deslizando, recortada pela cápsula.
                var filled = inner.Width * shown;
                var width = Math.Max(filled, inner.Height);
                fill = new Rect(inner.Left + filled - width, inner.Top, width, inner.Height);
            }
            var fillRadius = inner.Height / 2;
            dc.DrawRoundedRectangle(fillBrush, null, fill, fillRadius, fillRadius);
            dc.PushClip(new RectangleGeometry(fill, fillRadius, fillRadius));
            DrawSliced(dc, GetValue(GlassProperty), IsIndeterminate ? Rect.Inflate(fill, inner.Top, inner.Top) : outer);
            if (!IsCanceled && !IsFailed)
            {
                var glow = Math.Min(outer.Height, fill.Width);
                dc.DrawRectangle((Brush?)GetValue(GlowProperty), null, new Rect(fill.Right - glow, inner.Top, glow, inner.Height));
            }
            dc.Pop();
            if (IsIndeterminate) dc.Pop();
            dc.Pop();
        }

        DrawSliced(dc, GetValue(FrameProperty), outer);
        if (GetValue(RimProperty) is Brush rim)
            dc.DrawRoundedRectangle(null, new Pen(rim, 1), Rect.Inflate(outer, -.5, -.5), radius - .5, radius - .5);
    }

    // Mesmo fatiamento da ScoreBar (pontas fixas, miolo esticado), sobre os mesmos três PNGs.
    private static void DrawSliced(DrawingContext dc, object? source, Rect target)
    {
        if (source is not BitmapSource image) return; // skins planas publicam um DrawingImage vazio
        var brushes = Slices.GetValue(image, static bitmap => [Slice(bitmap, 0, .125), Slice(bitmap, .375, .25), Slice(bitmap, .875, .125)]);
        var cap = Math.Min(target.Height / 2, target.Width / 2);
        var middle = target.Width - 2 * cap;
        dc.DrawRectangle(brushes[0], null, new Rect(target.Left, target.Top, cap, target.Height));
        if (middle > 0) dc.DrawRectangle(brushes[1], null, new Rect(target.Left + cap, target.Top, middle, target.Height));
        dc.DrawRectangle(brushes[2], null, new Rect(target.Right - cap, target.Top, cap, target.Height));
    }

    private static ImageBrush Slice(BitmapSource image, double left, double width)
    {
        var brush = new ImageBrush(image) { Viewbox = new Rect(left, 0, width, 1) };
        if (brush.CanFreeze) brush.Freeze();
        return brush;
    }
}
