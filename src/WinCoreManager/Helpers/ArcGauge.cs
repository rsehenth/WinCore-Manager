using System.Windows;
using System.Windows.Media;

namespace WinCoreManager.Helpers;

/// <summary>Arco de medidor (270°). Sem leitura (NaN) mostra só a trilha. Não anima nem usa efeitos.</summary>
public sealed class ArcGauge : FrameworkElement
{
    private const double Sweep = 270;
    private const double Thickness = 7;
    private const double Halo = 13; // brilho discreto: o mesmo arco, mais largo e quase transparente

    public static readonly DependencyProperty ValueProperty = Register(nameof(Value), typeof(double), double.NaN);
    public static readonly DependencyProperty StrokeProperty = Register(nameof(Stroke), typeof(Brush), null, InvalidatePens);
    public static readonly DependencyProperty TrackProperty = Register(nameof(Track), typeof(Brush), null, InvalidatePens);

    private Pen? _trackPen, _strokePen, _haloPen;
    private StreamGeometry? _trackGeometry;
    private Size _trackSize;

    private static DependencyProperty Register(string name, Type type, object? fallback, PropertyChangedCallback? changed = null) => DependencyProperty.Register(
        name, type, typeof(ArcGauge), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender, changed));

    private static void InvalidatePens(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var gauge = (ArcGauge)target;
        gauge._trackPen = gauge._strokePen = gauge._haloPen = null;
    }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    private void EnsurePens()
    {
        if (_trackPen is null && Track is { } track)
            _trackPen = CreatePen(track, Thickness);
        if (_strokePen is null && Stroke is { } stroke)
        {
            _strokePen = CreatePen(stroke, Thickness);
            var haloBrush = stroke.CloneCurrentValue();
            haloBrush.Opacity = 0.16;
            // Pincéis da paleta de Alto Contraste usam recursos dinâmicos (cores do sistema) e não podem ser congelados.
            if (haloBrush.CanFreeze) haloBrush.Freeze();
            _haloPen = CreatePen(haloBrush, Halo);
        }
    }

    internal static Pen CreatePen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (pen.CanFreeze) pen.Freeze();
        return pen;
    }

    protected override void OnRender(DrawingContext context)
    {
        var radius = (Math.Min(ActualWidth, ActualHeight) - Halo) / 2;
        if (radius <= 0) return;
        EnsurePens();
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var size = new Size(ActualWidth, ActualHeight);
        if (_trackGeometry is null || _trackSize != size)
        {
            _trackGeometry = CreateArc(center, radius, Sweep);
            _trackSize = size;
        }
        if (_trackPen is not null) context.DrawGeometry(null, _trackPen, _trackGeometry);
        if (double.IsNaN(Value) || Value <= 0 || _strokePen is null) return;
        var filled = Sweep * Math.Min(Value, 100) / 100;
        var arc = filled >= Sweep ? _trackGeometry : CreateArc(center, radius, filled);
        if (!SystemParameters.HighContrast && _haloPen is not null)
            context.DrawGeometry(null, _haloPen, arc);
        context.DrawGeometry(null, _strokePen, arc);
    }

    private static StreamGeometry CreateArc(Point center, double radius, double degrees)
    {
        const double start = 135; // abre embaixo
        Point At(double angle) => new(center.X + radius * Math.Cos(angle * Math.PI / 180), center.Y + radius * Math.Sin(angle * Math.PI / 180));
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(At(start), false, false);
            path.ArcTo(At(start + degrees), new Size(radius, radius), 0, degrees > 180, SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
