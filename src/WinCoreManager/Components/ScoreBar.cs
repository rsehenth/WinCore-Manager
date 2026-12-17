using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinCoreManager.Components;

/// <summary>
/// Barra de resultado do Benchmark: cápsula com moldura e vidro pré-renderizados nas skins Claro e Escuro, plana nas demais.
/// <see cref="Fraction"/> NaN = sem medição (não ocupa espaço); 0 = medido zero (cápsula vazia); acima de 1 = fora da escala.
/// </summary>
public sealed class ScoreBar : FrameworkElement
{
    internal const double Capsule = 10, MarkOverhang = 3, Inset = 1.25;
    private const double MinimumFill = 3;

    public static readonly DependencyProperty FractionProperty = Register(nameof(Fraction), double.NaN, affectsMeasure: true);
    /// <summary>Posição (0..1) da referência sobre a barra. 0 = sem marca.</summary>
    public static readonly DependencyProperty ReferenceProperty = Register(nameof(Reference), 0d, affectsMeasure: true);
    /// <summary>Preenchimento neutro, para o grupo de E-cores.</summary>
    public static readonly DependencyProperty NeutralProperty = Register(nameof(Neutral), false);

    private static readonly DependencyProperty FillProperty = Register<Brush?>("Fill", null);
    private static readonly DependencyProperty NeutralFillProperty = Register<Brush?>("NeutralFill", null);
    private static readonly DependencyProperty TrackProperty = Register<Brush?>("Track", null);
    private static readonly DependencyProperty RimProperty = Register<Brush?>("Rim", null);
    private static readonly DependencyProperty GlowProperty = Register<Brush?>("Glow", null);
    private static readonly DependencyProperty OverflowProperty = Register<Brush?>("Overflow", null);
    private static readonly DependencyProperty MarkProperty = Register<Brush?>("Mark", null);
    private static readonly DependencyProperty FrameProperty = Register<ImageSource?>("Frame", null);
    private static readonly DependencyProperty GlassProperty = Register<ImageSource?>("Glass", null);

    // Três fatias por bitmap, criadas uma vez e compartilhadas por todas as barras.
    private static readonly ConditionalWeakTable<BitmapSource, ImageBrush[]> Slices = new();

    public ScoreBar()
    {
        SetResourceReference(FillProperty, "ScoreBarFillBrush");
        SetResourceReference(NeutralFillProperty, "ScoreBarNeutralFillBrush");
        SetResourceReference(TrackProperty, "ScoreBarTrackBrush");
        SetResourceReference(RimProperty, "ScoreBarRimBrush");
        SetResourceReference(GlowProperty, "ScoreBarGlowBrush");
        SetResourceReference(OverflowProperty, "ScoreBarOverflowBrush");
        SetResourceReference(MarkProperty, "TextPrimaryBrush");
        SetResourceReference(FrameProperty, "ScoreBarFrameImage");
        SetResourceReference(GlassProperty, "ScoreBarGlassImage");
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public double Reference { get => (double)GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }
    public bool Neutral { get => (bool)GetValue(NeutralProperty); set => SetValue(NeutralProperty, value); }

    private static DependencyProperty Register<T>(string name, T fallback, bool affectsMeasure = false) =>
        DependencyProperty.Register(name, typeof(T), typeof(ScoreBar), new FrameworkPropertyMetadata(fallback,
            FrameworkPropertyMetadataOptions.AffectsRender | (affectsMeasure ? FrameworkPropertyMetadataOptions.AffectsMeasure : 0)));

    /// <summary>Posição horizontal de uma fração. Preenchimento e marca de referência usam a mesma escala.</summary>
    internal static double Position(double width, double fraction) => Inset + (width - 2 * Inset) * Math.Clamp(fraction, 0, 1);

    protected override Size MeasureOverride(Size available) => double.IsFinite(Fraction)
        ? new Size(double.IsInfinity(available.Width) ? 0 : available.Width, Reference > 0 ? Capsule + 2 * MarkOverhang : Capsule)
        : new Size(0, 0);

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var fraction = Fraction;
        if (!double.IsFinite(fraction) || width < Capsule || ActualHeight <= 0) return;

        // Pincéis do Alto Contraste têm cores dinâmicas e não congelam: nada aqui chama Freeze neles.
        var outer = new Rect(0, (ActualHeight - Capsule) / 2, width, Capsule);
        dc.DrawRoundedRectangle((Brush?)GetValue(TrackProperty), null, outer, Capsule / 2, Capsule / 2);
        if (fraction > 0)
        {
            var inner = Rect.Inflate(outer, -Inset, -Inset);
            var end = Math.Max(Position(width, fraction), inner.Left + MinimumFill);
            // Começa antes do recorte: só a ponta direita fica com o canto curto, a esquerda segue a cápsula.
            var fill = new Rect(inner.Left - Capsule, inner.Top, end - inner.Left + Capsule, inner.Height);
            dc.PushClip(new RectangleGeometry(inner, inner.Height / 2, inner.Height / 2));
            dc.DrawRoundedRectangle((Brush?)GetValue(Neutral ? NeutralFillProperty : FillProperty), null, fill, 2, 2);
            dc.PushClip(new RectangleGeometry(fill, 2, 2));
            DrawSliced(dc, GetValue(GlassProperty), outer);
            if (fraction <= 1 && !Neutral)
            {
                var glow = Math.Min(Capsule, end - inner.Left);
                dc.DrawRectangle((Brush?)GetValue(GlowProperty), null, new Rect(end - glow, inner.Top, glow, inner.Height));
            }
            dc.Pop();
            if (fraction > 1) DrawOverflow(dc, inner);
            dc.Pop();
        }
        DrawSliced(dc, GetValue(FrameProperty), outer);
        if (GetValue(RimProperty) is Brush rim)
            dc.DrawRoundedRectangle(null, new Pen(rim, 1), Rect.Inflate(outer, -.5, -.5), Capsule / 2 - .5, Capsule / 2 - .5);
        if (Reference is > 0 and < 1)
            dc.DrawRectangle((Brush?)GetValue(MarkProperty), null, new Rect(Math.Round(Position(width, Reference)) - 1, 0, 2, ActualHeight));
    }

    private void DrawOverflow(DrawingContext dc, Rect inner)
    {
        var pen = new Pen((Brush?)GetValue(OverflowProperty), 1.5)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var chevron = new StreamGeometry();
        using (var path = chevron.Open())
        {
            var middle = inner.Top + inner.Height / 2;
            path.BeginFigure(new Point(inner.Right - 7, middle - 2.25), false, false);
            path.LineTo(new Point(inner.Right - 4.25, middle), true, true);
            path.LineTo(new Point(inner.Right - 7, middle + 2.25), true, true);
        }
        dc.DrawGeometry(null, pen, chevron);
    }

    private static void DrawSliced(DrawingContext dc, object? source, Rect target)
    {
        if (source is not BitmapSource image) return; // skins planas publicam um DrawingImage vazio
        var brushes = Slices.GetValue(image, static bitmap => [Slice(bitmap, 0, .125), Slice(bitmap, .375, .25), Slice(bitmap, .875, .125)]);
        var cap = target.Height / 2;
        var middle = target.Width - 2 * cap;
        dc.PushGuidelineSet(new GuidelineSet([target.Left, target.Left + cap, target.Right - cap, target.Right], [target.Top, target.Bottom]));
        dc.DrawRectangle(brushes[0], null, new Rect(target.Left, target.Top, cap, target.Height));
        if (middle > 0) dc.DrawRectangle(brushes[1], null, new Rect(target.Left + cap, target.Top, middle, target.Height));
        dc.DrawRectangle(brushes[2], null, new Rect(target.Right - cap, target.Top, cap, target.Height));
        dc.Pop();
    }

    private static ImageBrush Slice(BitmapSource image, double left, double width)
    {
        var brush = new ImageBrush(image) { Viewbox = new Rect(left, 0, width, 1) };
        if (brush.CanFreeze) brush.Freeze();
        return brush;
    }
}
