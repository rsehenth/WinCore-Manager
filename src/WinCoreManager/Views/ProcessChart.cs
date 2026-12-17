using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Views;

/// <summary>
/// Fixed 0–100 % line chart for the Process Monitor. The newest sample is on the right. A missing sample breaks the line
/// (nothing is interpolated across a gap) and a lone sample is drawn as a dot. Colours come from theme resources by key,
/// so a theme switch repaints it; it never animates and only redraws when its values change.
/// </summary>
public sealed class ProcessChart : FrameworkElement
{
    private const double Pad = 4, ScaleWidth = 34;
    private static readonly Typeface ScaleTypeface = new("Segoe UI");

    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(IReadOnlyList<double?>),
        typeof(ProcessChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((ProcessChart)d).Hover = -1));
    public static readonly DependencyProperty CapacityProperty = DependencyProperty.Register(nameof(Capacity), typeof(int),
        typeof(ProcessChart), new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ShowScaleProperty = DependencyProperty.Register(nameof(ShowScale), typeof(bool),
        typeof(ProcessChart), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeKeyProperty = DependencyProperty.Register(nameof(StrokeKey), typeof(string),
        typeof(ProcessChart), new PropertyMetadata("AccentBrush", (d, e) => ((ProcessChart)d).UseResources((string)e.NewValue)));

    private static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register("LineBrush", typeof(Brush),
        typeof(ProcessChart), new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((ProcessChart)d).ResetCache()));
    private static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register("GridBrush", typeof(Brush),
        typeof(ProcessChart), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((ProcessChart)d).ResetCache()));
    private static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register("LabelBrush", typeof(Brush),
        typeof(ProcessChart), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((ProcessChart)d).ResetCache()));

    private Pen? _line, _grid;
    private Brush? _fill, _halo;
    private Brush? _cachedLabelBrush;
    private CultureInfo? _cachedCulture;
    private double _cachedDpi;
    private double _cachedScaleSize;
    private FormattedText? _label100, _label50, _label0;
    private int _hover = -1;

    public IReadOnlyList<double?>? Values
    {
        get => (IReadOnlyList<double?>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public int Capacity
    {
        get => (int)GetValue(CapacityProperty);
        set => SetValue(CapacityProperty, value);
    }

    public bool ShowScale
    {
        get => (bool)GetValue(ShowScaleProperty);
        set => SetValue(ShowScaleProperty, value);
    }

    public string StrokeKey
    {
        get => (string)GetValue(StrokeKeyProperty);
        set => SetValue(StrokeKeyProperty, value);
    }

    private int Hover { get => _hover; set => _hover = value; }

    public ProcessChart()
    {
        SetResourceReference(GridBrushProperty, "TextSecondaryBrush");
        SetResourceReference(LabelBrushProperty, "TextMutedBrush");
        UseResources("AccentBrush");
        SnapsToDevicePixels = true;
    }

    private void UseResources(string key) => SetResourceReference(LineBrushProperty, key);

    private void ResetCache()
    {
        _line = _grid = null;
        _cachedLabelBrush = null;
        _label100 = _label50 = _label0 = null;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    /// <summary>Points that can be joined by a line: runs of consecutive measured samples. A gap always ends the run.</summary>
    internal static List<(int Start, int Length)> Runs(IReadOnlyList<double?> values)
    {
        var runs = new List<(int, int)>();
        int? start = null;
        for (var i = 0; i <= values.Count; i++)
        {
            var present = i < values.Count && values[i] is >= 0 and <= 100;
            if (present && start is null) start = i;
            else if (!present && start is { } begin)
            {
                runs.Add((begin, i - begin));
                start = null;
            }
        }
        return runs;
    }

    private (double Left, double Right, double Top, double Bottom) Plot() =>
        (ShowScale ? ScaleWidth : Pad, ActualWidth - Pad, Pad, ActualHeight - Pad);

    private double XOf(int index, int count, double left, double right)
    {
        var step = (right - left) / Math.Max(1, Capacity - 1);
        return right - (count - 1 - index) * step;
    }

    private void EnsureCache()
    {
        if (_line is not null && _grid is not null) return;
        var stroke = (Brush)GetValue(LineBrushProperty);
        _line = new Pen(stroke, 1.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (_line.CanFreeze) _line.Freeze();
        var gridBrush = ((Brush)GetValue(GridBrushProperty)).CloneCurrentValue();
        gridBrush.Opacity = SystemParameters.HighContrast ? 1 : 0.3;
        if (gridBrush.CanFreeze) gridBrush.Freeze();
        _grid = new Pen(gridBrush, 0.75) { DashStyle = new DashStyle([2, 3], 0) };
        if (_grid.CanFreeze) _grid.Freeze();
        var color = (stroke as SolidColorBrush)?.Color ?? Colors.Gray;
        _fill = SystemParameters.HighContrast ? Brushes.Transparent : ThemeResources.Current is AppTheme.FullBlack or AppTheme.FullWhite
            ? new SolidColorBrush(Color.FromArgb(35, color.R, color.G, color.B))
            : new LinearGradientBrush(Color.FromArgb(52, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
        if (_fill.CanFreeze) _fill.Freeze();
        _halo = new SolidColorBrush(Color.FromArgb(70, color.R, color.G, color.B));
        if (_halo.CanFreeze) _halo.Freeze();
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        if (ActualHeight <= 2 * Pad || ActualWidth <= 2 * Pad) return;
        EnsureCache();
        var (left, right, top, bottom) = Plot();
        if (right <= left) return;
        var mid = (top + bottom) / 2;
        context.DrawLine(_grid!, new(left, top), new(right, top));
        context.DrawLine(_grid!, new(left, mid), new(right, mid));
        context.DrawLine(_grid!, new(left, bottom), new(right, bottom));
        if (ShowScale && ActualHeight >= 40)
        {
            EnsureScaleLabels();
            DrawScaleLabel(context, _label100!, top);
            DrawScaleLabel(context, _label50!, mid);
            DrawScaleLabel(context, _label0!, bottom);
        }
        if (Values is not { Count: > 0 } values || !values.Any(value => value is >= 0 and <= 100))
        {
            if (ShowScale) Label(context, LocalizationService.Current["ProcessMonitor.NoData"], mid, right - Pad, true);
            return;
        }
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        var lineBrush = (Brush)GetValue(LineBrushProperty);
        var span = bottom - top;
        using (var lineContext = line.Open())
        using (var areaContext = area.Open())
        {
            int? start = null;
            for (var i = 0; i <= values.Count; i++)
            {
                var present = i < values.Count && values[i] is >= 0 and <= 100;
                if (present && start is null) start = i;
                else if (!present && start is { } begin)
                {
                    var length = i - begin;
                    var firstPoint = new Point(XOf(begin, values.Count, left, right), bottom - values[begin]!.Value / 100 * span);
                    if (length == 1)
                    {
                        context.DrawEllipse(lineBrush, null, firstPoint, 1.75, 1.75);
                    }
                    else
                    {
                        lineContext.BeginFigure(firstPoint, false, false);
                        areaContext.BeginFigure(new(firstPoint.X, bottom), true, true);
                        areaContext.LineTo(firstPoint, false, false);
                        Point lastPoint = firstPoint;
                        for (var j = begin + 1; j < i; j++)
                        {
                            lastPoint = new Point(XOf(j, values.Count, left, right), bottom - values[j]!.Value / 100 * span);
                            lineContext.LineTo(lastPoint, true, true);
                            areaContext.LineTo(lastPoint, false, false);
                        }
                        areaContext.LineTo(new(lastPoint.X, bottom), false, false);
                    }
                    start = null;
                }
            }
        }
        if (line.CanFreeze) line.Freeze();
        if (area.CanFreeze) area.Freeze();
        context.DrawGeometry(_fill, null, area);
        context.DrawGeometry(null, _line, line);
        var marker = Hover >= 0 && Hover < values.Count && values[Hover] is not null ? Hover : values.Count - 1;
        if (values[marker] is >= 0 and <= 100 and { } current)
        {
            var point = new Point(XOf(marker, values.Count, left, right), bottom - current / 100 * span);
            context.DrawEllipse(_halo, null, point, 4.5, 4.5);
            context.DrawEllipse(lineBrush, null, point, 2.25, 2.25);
        }
    }

    private void EnsureScaleLabels()
    {
        var brush = (Brush)GetValue(LabelBrushProperty);
        var culture = LocalizationService.Current.Culture;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var size = ActualHeight >= 120 ? 12 : 9;
        if (_label100 is not null && ReferenceEquals(_cachedLabelBrush, brush) && Equals(_cachedCulture, culture) && _cachedDpi == dpi && _cachedScaleSize == size) return;
        _cachedLabelBrush = brush;
        _cachedCulture = culture;
        _cachedDpi = dpi;
        _cachedScaleSize = size;
        _label100 = new FormattedText("100%", culture, FlowDirection.LeftToRight, ScaleTypeface, size, brush, dpi);
        _label50 = new FormattedText("50%", culture, FlowDirection.LeftToRight, ScaleTypeface, size, brush, dpi);
        _label0 = new FormattedText("0%", culture, FlowDirection.LeftToRight, ScaleTypeface, size, brush, dpi);
    }

    private void DrawScaleLabel(DrawingContext context, FormattedText formatted, double y) =>
        context.DrawText(formatted, new(Math.Max(0, ScaleWidth - 6 - formatted.Width),
            Math.Clamp(y - formatted.Height / 2, 0, ActualHeight - formatted.Height)));

    private void Label(DrawingContext context, string text, double y, double? rightEdge = null, bool center = false)
    {
        var formatted = new FormattedText(text, LocalizationService.Current.Culture, FlowDirection.LeftToRight,
            ScaleTypeface, 9, (Brush)GetValue(LabelBrushProperty), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var x = rightEdge is { } edge ? edge - formatted.Width : ScaleWidth - 6 - formatted.Width;
        if (center) x = (ActualWidth - formatted.Width) / 2;
        context.DrawText(formatted, new(Math.Max(0, x), Math.Clamp(y - formatted.Height / 2, 0, ActualHeight - formatted.Height)));
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Values is not { Count: > 0 } values || ActualWidth <= 0) return;
        var (left, right, _, _) = Plot();
        var best = -1;
        var distance = double.MaxValue;
        var x = e.GetPosition(this).X;
        for (var i = 0; i < values.Count; i++)
        {
            var gap = Math.Abs(XOf(i, values.Count, left, right) - x);
            if (gap < distance) { distance = gap; best = i; }
        }
        if (best == _hover) return;
        Hover = best;
        var age = values.Count - 1 - best;
        var value = values[best];
        ToolTip = value is >= 0 and <= 100 and { } number
            ? number.ToString("0.0", LocalizationService.Current.Culture) + "% · " + (age == 0
                ? LocalizationService.Current["ProcessMonitor.LatestSample"]
                : LocalizationService.Current.Format("ProcessMonitor.SamplesAgo", age))
            : LocalizationService.Current["ProcessMonitor.NoSample"];
        InvalidateVisual();
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover < 0) return;
        Hover = -1;
        InvalidateVisual();
    }
}

/// <summary>Resolves a theme brush by key for any element, as a dynamic resource reference so theme switches repaint it.</summary>
public static class Accent
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached("Key", typeof(string), typeof(Accent),
        new PropertyMetadata(null, Changed));

    public static string? GetKey(DependencyObject element) => (string?)element.GetValue(KeyProperty);
    public static void SetKey(DependencyObject element, string? value) => element.SetValue(KeyProperty, value);

    private static void Changed(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not string key || element is not FrameworkElement target) return;
        switch (target)
        {
            case ProcessChart chart: chart.StrokeKey = key; break;
            case System.Windows.Shapes.Shape shape: shape.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, key); break;
            case TextBlock text: text.SetResourceReference(TextBlock.ForegroundProperty, key); break;
            case Control control: control.SetResourceReference(Control.ForegroundProperty, key); break;
        }
    }
}
