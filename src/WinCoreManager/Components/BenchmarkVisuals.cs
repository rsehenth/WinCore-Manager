using System.Collections;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WinCoreManager.Components;

/// <summary>Anel de pontuação: arco de 270° aberto embaixo. Anima discretamente (respeita animações desativadas no Windows).</summary>
public sealed class ScoreRing : FrameworkElement
{
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(nameof(Fraction), typeof(double),
        typeof(ScoreRing), new FrameworkPropertyMetadata(0d, (d, e) => ((ScoreRing)d).Animate((double)e.NewValue)));
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(ScoreRing),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(ScoreRing),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(ScoreRing),
        new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double),
        typeof(ScoreRing), new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    private void Animate(double target)
    {
        target = Math.Clamp(double.IsFinite(target) ? target : 0, 0, 1);
        if (!SystemParameters.ClientAreaAnimation) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, target); return; }
        BeginAnimation(ShownProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(650))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness * 2) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = size / 2 - Thickness / 2;
        Draw(dc, center, radius, 1, Track);
        var shown = (double)GetValue(ShownProperty);
        if (shown > 0.002) Draw(dc, center, radius, shown, Fill);
    }

    private void Draw(DrawingContext dc, Point c, double r, double fraction, Brush brush)
    {
        const double start = 135, sweep = 270;
        var end = start + sweep * Math.Min(fraction, 0.9999);
        Point At(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var figure = new PathFigure { StartPoint = At(start), IsClosed = false };
        figure.Segments.Add(new ArcSegment(At(end), new Size(r, r), 0, end - start > 180, SweepDirection.Clockwise, true));
        var pen = new Pen(brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, pen, new PathGeometry([figure]));
    }
}

/// <summary>Barra horizontal de comparação (0..1). Fina, arredondada, sem texto próprio.</summary>
public sealed class MeterBar : FrameworkElement
{
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(nameof(Fraction), typeof(double),
        typeof(MeterBar), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Thickness = 6;

    // Sem valor comparável (fração 0), a barra não ocupa espaço: linhas informativas não mostram trilho vazio.
    protected override Size MeasureOverride(Size available) => Fraction > 0
        ? new Size(double.IsInfinity(available.Width) ? 0 : available.Width, Thickness) : new Size(0, 0);

    public double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var h = ActualHeight;
        var radius = h / 2;
        dc.DrawRoundedRectangle(Track, null, new Rect(0, 0, ActualWidth, h), radius, radius);
        var f = Math.Clamp(double.IsFinite(Fraction) ? Fraction : 0, 0, 1);
        if (f > 0) dc.DrawRoundedRectangle(Fill, null, new Rect(0, 0, Math.Max(h, ActualWidth * f), h), radius, radius);
    }
}

/// <summary>
/// Gráfico de linhas leve para séries numéricas (null = sem leitura, a linha é interrompida). Até duas séries com
/// escalas independentes; grade discreta; rótulos de mínimo e máximo opcionais.
/// </summary>
public sealed class LineChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = Series(nameof(Values));
    public static readonly DependencyProperty SecondValuesProperty = Series(nameof(SecondValues));
    public static readonly DependencyProperty StrokeProperty = BrushProperty(nameof(Stroke));
    public static readonly DependencyProperty SecondStrokeProperty = BrushProperty(nameof(SecondStroke));
    public static readonly DependencyProperty GridProperty = BrushProperty(nameof(Grid));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double),
        typeof(LineChart), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable? Values { get => (IEnumerable?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public IEnumerable? SecondValues { get => (IEnumerable?)GetValue(SecondValuesProperty); set => SetValue(SecondValuesProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? SecondStroke { get => (Brush?)GetValue(SecondStrokeProperty); set => SetValue(SecondStrokeProperty, value); }
    public Brush? Grid { get => (Brush?)GetValue(GridProperty); set => SetValue(GridProperty, value); }
    /// <summary>Topo fixo da escala (ex.: 100 para %). NaN = escala pelo maior valor.</summary>
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    private static DependencyProperty Series(string name) => DependencyProperty.Register(name, typeof(IEnumerable), typeof(LineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static DependencyProperty BrushProperty(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(LineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (Grid is { } grid)
        {
            var pen = new Pen(grid, 1);
            for (var i = 0; i <= 3; i++)
            {
                var y = Math.Round(4 + (h - 8) * i / 3) + .5;
                dc.DrawLine(pen, new Point(0, y), new Point(w, y));
            }
        }
        Plot(dc, Values, Stroke, w, h);
        Plot(dc, SecondValues, SecondStroke, w, h);
    }

    private void Plot(DrawingContext dc, IEnumerable? source, Brush? brush, double w, double h)
    {
        if (source is null || brush is null) return;
        var values = source.Cast<object?>().Select(v => v switch { double d when double.IsFinite(d) => (double?)d, int i => i, _ => null })
            .ToArray();
        if (values.Count(v => v is not null) < 2) return;
        var max = double.IsFinite(Maximum) ? Maximum : values.Max()!.Value * 1.1;
        if (max <= 0) max = 1;
        var step = w / Math.Max(1, values.Length - 1);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            var open = false;
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] is not { } v) { open = false; continue; }
                var point = new Point(i * step, 4 + (h - 8) * (1 - Math.Clamp(v / max, 0, 1)));
                if (!open) { g.BeginFigure(point, false, false); open = true; }
                else g.LineTo(point, true, true);
            }
        }
        geometry.Freeze();
        dc.DrawGeometry(null, new Pen(brush, 1.75) { LineJoin = PenLineJoin.Round }, geometry);
    }
}
