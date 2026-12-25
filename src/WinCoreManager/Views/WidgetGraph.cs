using System.Windows;
using System.Windows.Media;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Views;

/// <summary>
/// Sparkline of one <see cref="SampleHistory"/>. Values are plotted on a fixed scale; a missing reading breaks the
/// line (no interpolation across gaps) and a lone reading is drawn as a dot. Redraws only when asked to by the card.
/// </summary>
public sealed class WidgetGraph : FrameworkElement
{
    private const double Pad = 3;
    private static readonly DependencyProperty StrokeBrushProperty = DependencyProperty.Register(
        nameof(StrokeBrush), typeof(Brush), typeof(WidgetGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((WidgetGraph)d).ResetCache()));
    private static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(WidgetGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((WidgetGraph)d).ResetCache()));
    private Pen? _line, _grid;
    private Brush? _fill, _halo;
    private Brush StrokeBrush => (Brush)GetValue(StrokeBrushProperty);
    private Brush GridBrush => (Brush)GetValue(GridBrushProperty);
    internal SampleHistory? Series { get; set; }
    /// <summary>Only the line and its last point: the height of one line of text has no room for the scale.</summary>
    internal bool Bare { get; set; }
    public double Minimum { get; set; }
    public double Maximum { get; set; } = 100;

    public WidgetGraph()
    {
        SetResourceReference(GridBrushProperty, "TextSecondaryBrush");
        SetResourceReference(StrokeBrushProperty, "AccentTextBrush");
    }

    internal void UseStroke(string resourceKey) => SetResourceReference(StrokeBrushProperty, resourceKey);

    private void ResetCache() => _line = _grid = null;

    private void EnsureCache()
    {
        if (_line is not null && _grid is not null) return;
        var stroke = StrokeBrush;
        _line = new Pen(stroke, 1.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (_line.CanFreeze) _line.Freeze();
        // A translucent pen instead of PushOpacity: no offscreen opacity group per graph and frame.
        var gridBrush = GridBrush.CloneCurrentValue();
        gridBrush.Opacity = 0.35;
        if (gridBrush.CanFreeze) gridBrush.Freeze();
        _grid = new Pen(gridBrush, 0.75) { DashStyle = new DashStyle([2, 3], 0) };
        if (_grid.CanFreeze) _grid.Freeze();
        var color = (stroke as SolidColorBrush)?.Color ?? Colors.Gray;
        _fill = new LinearGradientBrush(Color.FromArgb(56, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
        if (_fill.CanFreeze) _fill.Freeze();
        _halo = new SolidColorBrush(Color.FromArgb(70, color.R, color.G, color.B));
        if (_halo.CanFreeze) _halo.Freeze();
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 2 * Pad || height <= 2 * Pad) return;
        EnsureCache();
        var top = Pad;
        var bottom = height - Pad;
        if (!Bare)
        {
            context.DrawLine(_grid!, new(0, top), new(width, top));
            context.DrawLine(_grid!, new(0, (top + bottom) / 2), new(width, (top + bottom) / 2));
            context.DrawLine(_grid!, new(0, bottom), new(width, bottom));
        }
        if (Series is not { Count: > 0 } series) return;
        var step = (width - 2 * Pad) / (SampleHistory.Capacity - 1);
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        Point? last = null;
        using (var lineContext = line.Open())
        using (var areaContext = area.Open())
        {
            var count = 0;
            Point first = default, prev = default;
            void Flush()
            {
                if (count == 1) context.DrawEllipse(StrokeBrush, null, first, 1.5, 1.5);
                else if (count > 1) areaContext.LineTo(new(prev.X, bottom), false, false);
                count = 0;
            }
            for (var i = 0; i < series.Count; i++)
            {
                if (series[i] is not { } value) { Flush(); continue; }
                var ratio = Math.Clamp((value - Minimum) / (Maximum - Minimum), 0, 1);
                var point = new Point(width - Pad - (series.Count - 1 - i) * step, bottom - ratio * (bottom - top));
                if (count == 0)
                {
                    first = point;
                }
                else if (count == 1)
                {
                    lineContext.BeginFigure(first, false, false);
                    lineContext.LineTo(point, true, true);
                    areaContext.BeginFigure(new(first.X, bottom), true, true);
                    areaContext.LineTo(first, false, false);
                    areaContext.LineTo(point, false, false);
                }
                else
                {
                    lineContext.LineTo(point, true, true);
                    areaContext.LineTo(point, false, false);
                }
                prev = point;
                count++;
                if (i == series.Count - 1) last = point;
            }
            Flush();
        }
        if (line.CanFreeze) line.Freeze();
        if (area.CanFreeze) area.Freeze();
        context.DrawGeometry(_fill, null, area);
        context.DrawGeometry(null, _line, line);
        if (last is { } latest)
        {
            if (!Bare) context.DrawEllipse(_halo, null, latest, 4.5, 4.5);
            context.DrawEllipse(StrokeBrush, null, latest, 2.25, 2.25);
        }
    }
}
