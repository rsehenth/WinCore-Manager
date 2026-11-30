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
    public static readonly DependencyProperty StrokeProperty = Register(nameof(Stroke), typeof(Brush), null);
    public static readonly DependencyProperty TrackProperty = Register(nameof(Track), typeof(Brush), null);

    private static DependencyProperty Register(string name, Type type, object? fallback) => DependencyProperty.Register(
        name, type, typeof(ArcGauge), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    protected override void OnRender(DrawingContext context)
    {
        var radius = (Math.Min(ActualWidth, ActualHeight) - Halo) / 2;
        if (radius <= 0) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        Draw(context, center, radius, Sweep, Track, Thickness);
        if (double.IsNaN(Value) || Value <= 0) return;
        var filled = Sweep * Math.Min(Value, 100) / 100;
        if (!SystemParameters.HighContrast)
        {
            context.PushOpacity(0.16);
            Draw(context, center, radius, filled, Stroke, Halo);
            context.Pop();
        }
        Draw(context, center, radius, filled, Stroke, Thickness);
    }

    private static void Draw(DrawingContext context, Point center, double radius, double degrees, Brush? brush, double thickness)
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
        context.DrawGeometry(null, new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geometry);
    }
}
