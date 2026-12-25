using System.Windows;
using System.Windows.Media;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Views;

/// <summary>One open ring of the Orbit layout: the track, and the current share of it. Without a reading only the track is drawn.</summary>
internal sealed class WidgetRing : FrameworkElement
{
    private const double Thickness = 8, Start = 135, Sweep = 270;
    private static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(WidgetRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(WidgetRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private readonly SampleHistory _series;
    private int _drawn = -1;
    private Brush Stroke => (Brush)GetValue(StrokeProperty);
    private Brush Track => (Brush)GetValue(TrackProperty);

    internal WidgetRing(SampleHistory series, string brush)
    {
        _series = series;
        SetResourceReference(StrokeProperty, brush);
        SetResourceReference(TrackProperty, "ProgressTrackBrush");
    }

    internal void Refresh()
    {
        if (_drawn != _series.Revision) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        _drawn = _series.Revision;
        var radius = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (radius <= 0) return;
        Draw(Track, Thickness, 1);
        if (_series.Current is not { } value) return;
        var share = Math.Clamp(value / 100, 0.005, 1);
        if (Stroke is SolidColorBrush { Color: var color })
            Draw(new SolidColorBrush(Color.FromArgb(48, color.R, color.G, color.B)), Thickness + 5, share);
        Draw(Stroke, Thickness, share);

        void Draw(Brush brush, double thickness, double part)
        {
            var arc = new StreamGeometry();
            using (var figure = arc.Open())
            {
                figure.BeginFigure(At(Start), false, false);
                figure.ArcTo(At(Start + Sweep * part), new(radius, radius), 0, Sweep * part > 180, SweepDirection.Clockwise, true, false);
            }
            arc.Freeze();
            context.DrawGeometry(null, new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
        }

        Point At(double angle) => new(ActualWidth / 2 + radius * Math.Cos(angle * Math.PI / 180), ActualHeight / 2 + radius * Math.Sin(angle * Math.PI / 180));
    }
}
