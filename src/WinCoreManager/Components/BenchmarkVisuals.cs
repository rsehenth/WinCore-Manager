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

    public static readonly DependencyProperty ReferenceProperty = DependencyProperty.Register(nameof(Reference), typeof(double),
        typeof(ScoreRing), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(nameof(Mark), typeof(Brush), typeof(ScoreRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Posição (0..1 do arco) da pontuação de referência. 0 = sem marca.</summary>
    public double Reference { get => (double)GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }
    public Brush? Mark { get => (Brush?)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }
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
        if (Reference is > 0 and < 1 && Mark is { } mark)
        {
            var angle = (135 + 270 * Reference) * Math.PI / 180;
            Point On(double r) => new(center.X + r * Math.Cos(angle), center.Y + r * Math.Sin(angle));
            dc.DrawLine(new Pen(mark, 2), On(radius - Thickness / 2 - 3), On(radius + Thickness / 2));
        }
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

    public static readonly DependencyProperty ReferenceProperty = DependencyProperty.Register(nameof(Reference), typeof(double),
        typeof(MeterBar), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(nameof(Mark), typeof(Brush), typeof(MeterBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Posição (0..1) da referência sobre a barra. 0 = sem marca.</summary>
    public double Reference { get => (double)GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }
    public Brush? Mark { get => (Brush?)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }

    // Sem valor comparável (fração 0), a barra não ocupa espaço: linhas informativas não mostram trilho vazio.
    protected override Size MeasureOverride(Size available) => Fraction > 0
        ? new Size(double.IsInfinity(available.Width) ? 0 : available.Width, Reference > 0 ? Thickness + 6 : Thickness) : new Size(0, 0);

    public double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualHeight <= 0) return;
        var top = (ActualHeight - Thickness) / 2;
        var radius = Thickness / 2;
        dc.DrawRoundedRectangle(Track, null, new Rect(0, top, ActualWidth, Thickness), radius, radius);
        var f = Math.Clamp(double.IsFinite(Fraction) ? Fraction : 0, 0, 1);
        if (f > 0) dc.DrawRoundedRectangle(Fill, null, new Rect(0, top, Math.Max(Thickness, ActualWidth * f), Thickness), radius, radius);
        if (Reference is > 0 and < 1 && Mark is { } mark)
            dc.DrawRectangle(mark, null, new Rect(Math.Round(ActualWidth * Reference) - 1, 0, 2, ActualHeight));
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

    public static readonly DependencyProperty LabelProperty = BrushProperty(nameof(Label));
    public static readonly DependencyProperty LimitProperty = DependencyProperty.Register(nameof(Limit), typeof(double),
        typeof(LineChart), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LimitStrokeProperty = BrushProperty(nameof(LimitStroke));

    /// <summary>Cor dos rótulos de escala (topo e zero). Sem ela, o gráfico não escreve texto.</summary>
    public Brush? Label { get => (Brush?)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    /// <summary>Linha tracejada de limite (ex.: temperatura de parada). NaN = sem linha.</summary>
    public double Limit { get => (double)GetValue(LimitProperty); set => SetValue(LimitProperty, value); }
    public Brush? LimitStroke { get => (Brush?)GetValue(LimitStrokeProperty); set => SetValue(LimitStrokeProperty, value); }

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
        if (w < 40 || h < 20) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        double[] first = Numbers(Values), second = Numbers(SecondValues);
        var peak = first.Concat(second).Where(double.IsFinite).DefaultIfEmpty(0).Max();
        var top = double.IsFinite(Maximum) ? Maximum : Ceiling(peak);
        var left = Label is null ? 0d : 44d;
        var plot = new Rect(left, 7, w - left - 6, h - 14);
        if (Grid is { } grid)
        {
            var pen = new Pen(grid, 1);
            for (var i = 0; i <= 3; i++)
            {
                var y = Math.Round(plot.Top + plot.Height * i / 3) + .5;
                dc.DrawLine(pen, new Point(plot.Left, y), new Point(plot.Right, y));
            }
        }
        if (Label is { } label && peak > 0)
        {
            Text(dc, top.ToString("N0", Localization.LocalizationService.Current.Culture), label, left - 6, plot.Top);
            Text(dc, "0", label, left - 6, plot.Bottom);
        }
        if (double.IsFinite(Limit) && Limit <= top && LimitStroke is { } limit)
        {
            var y = Math.Round(plot.Bottom - plot.Height * Limit / top) + .5;
            dc.DrawLine(new Pen(limit, 1) { DashStyle = DashStyles.Dash }, new Point(plot.Left, y), new Point(plot.Right, y));
        }
        Plot(dc, first, Stroke, plot, top);
        Plot(dc, second, SecondStroke, plot, top);
    }

    private static double[] Numbers(IEnumerable? source) => source?.Cast<object?>()
        .Select(v => v switch { double d when double.IsFinite(d) => d, int i => i, _ => double.NaN }).ToArray() ?? [];

    /// <summary>Topo "redondo" da escala: o primeiro de 1, 2, 2,5, 5 ou 10 × 10ⁿ que cobre o maior valor.</summary>
    internal static double Ceiling(double peak)
    {
        if (!(peak > 0)) return 1;
        var unit = Math.Pow(10, Math.Floor(Math.Log10(peak)));
        return new[] { 1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 }.Select(m => m * unit).First(v => v >= peak);
    }

    private void Text(DrawingContext dc, string text, Brush brush, double right, double middle)
    {
        var formatted = new FormattedText(text, Localization.LocalizationService.Current.Culture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI Variable Text"), 11, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(formatted, new Point(Math.Max(0, right - formatted.Width), middle - formatted.Height / 2));
    }

    private void Plot(DrawingContext dc, double[] values, Brush? brush, Rect plot, double top)
    {
        var count = values.Count(double.IsFinite);
        if (brush is null || count == 0) return;
        var step = values.Length > 1 ? plot.Width / (values.Length - 1) : 0;
        Point At(int i) => new(values.Length > 1 ? plot.Left + i * step : plot.Left + plot.Width / 2,
            plot.Bottom - plot.Height * Math.Clamp(values[i] / top, 0, 1));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            var open = false;
            for (var i = 0; i < values.Length; i++)
            {
                if (!double.IsFinite(values[i])) { open = false; continue; }
                if (!open) { g.BeginFigure(At(i), false, false); open = true; }
                else g.LineTo(At(i), true, true);
            }
        }
        geometry.Freeze();
        dc.DrawGeometry(null, new Pen(brush, 2) { LineJoin = PenLineJoin.Round }, geometry);
        // poucas medições (histórico): cada uma é um ponto visível; séries densas ficam só com a linha
        if (count > 40) return;
        for (var i = 0; i < values.Length; i++)
            if (double.IsFinite(values[i])) dc.DrawEllipse(brush, null, At(i), 4, 4);
    }
}

/// <summary>Colunas de largura igual que se redistribuem conforme o espaço: cartões e indicadores sem larguras fixas.</summary>
public sealed class TileGrid : System.Windows.Controls.Panel
{
    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(nameof(MinColumnWidth), typeof(double),
        typeof(TileGrid), new FrameworkPropertyMetadata(220d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(nameof(MaxColumns), typeof(int),
        typeof(TileGrid), new FrameworkPropertyMetadata(4, FrameworkPropertyMetadataOptions.AffectsMeasure));
    private const double Gap = 12;

    public double MinColumnWidth { get => (double)GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    internal static int Columns(double width, double minimum, int maximum, int items) => items <= 0 ? 1
        : Math.Clamp((int)((width + Gap) / (minimum + Gap)), 1, Math.Max(1, Math.Min(maximum, items)));

    protected override Size MeasureOverride(Size available) => Layout(available.Width, false);
    protected override Size ArrangeOverride(Size final) { Layout(final.Width, true); return final; }

    private Size Layout(double width, bool arrange)
    {
        var items = InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToArray();
        if (double.IsInfinity(width)) width = items.Length * (MinColumnWidth + Gap);
        var columns = Columns(width, MinColumnWidth, MaxColumns, items.Length);
        var column = Math.Max(0, (width - Gap * (columns - 1)) / columns);
        double y = 0;
        for (var start = 0; start < items.Length; start += columns)
        {
            var row = items.Skip(start).Take(columns).ToArray();
            if (!arrange) foreach (var item in row) item.Measure(new Size(column, double.PositiveInfinity));
            var height = row.Max(item => item.DesiredSize.Height);
            if (arrange) for (var i = 0; i < row.Length; i++) row[i].Arrange(new Rect(i * (column + Gap), y, column, height));
            y += height + Gap;
        }
        return new Size(width, Math.Max(0, y - Gap));
    }
}
