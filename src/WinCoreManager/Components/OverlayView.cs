using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WinCoreManager.Localization;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.Components;

/// <summary>
/// Draws the performance overlay: the same element in the game window, the editor preview and the preset
/// thumbnails. One drawing pass, no child elements, no animation; it redraws only when the content changes. What does not
/// change with the numbers (brushes, labels, units, reserved widths) is made once per settings, resolution and language.
/// </summary>
public sealed class OverlayView : FrameworkElement
{
    public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(nameof(Settings), typeof(OverlaySettings), typeof(OverlayView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ContentProperty = DependencyProperty.Register(nameof(Content), typeof(OverlayContent), typeof(OverlayView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly FontFamily Font = new("Segoe UI Variable Display, Segoe UI");
    private static readonly OverlayMetric[] FrameStats = [OverlayMetric.AverageFps, OverlayMetric.LowOne, OverlayMetric.LowPointOne, OverlayMetric.FrameTime, OverlayMetric.Stutters];

    public OverlaySettings? Settings { get => (OverlaySettings?)GetValue(SettingsProperty); set => SetValue(SettingsProperty, value); }
    public OverlayContent? Content { get => (OverlayContent?)GetValue(ContentProperty); set => SetValue(ContentProperty, value); }

    private Painter? _painter;
    private Layout? _layout;

    protected override Size MeasureOverride(Size availableSize) => Arranged()?.Size ?? default;

    protected override void OnRender(DrawingContext context) => Arranged()?.Draw(context);

    /// <summary>A part of the overlay: its size, and how to draw it at a corner with the width it was given.</summary>
    private readonly record struct Block(double Width, double Height, Action<DrawingContext, Point, double> Draw);

    /// <summary>The layout of the current content. Measuring makes it and drawing uses the same one.</summary>
    private Layout? Arranged()
    {
        if (Settings is not { } settings || Content is not { } content || content.Items.Count == 0 && content.Note.Length == 0) return _layout = null;
        var (dpi, culture) = (VisualTreeHelper.GetDpi(this).PixelsPerDip, LocalizationService.Current.Culture);
        if (_painter?.Fits(settings, dpi, culture) != true) (_painter, _layout) = (new(settings, dpi, culture), null);
        return _layout?.Content == content ? _layout : _layout = new(_painter!, settings, content);
    }

    private sealed class Layout
    {
        private readonly Painter _painter;
        private readonly List<Block> _blocks;
        private readonly double _between, _padding, _width, _height;
        private readonly bool _horizontal;
        internal OverlayContent Content { get; }
        internal Size Size { get; }

        internal Layout(Painter painter, OverlaySettings settings, OverlayContent content)
        {
            (_painter, Content, _horizontal) = (painter, content, settings.Horizontal);
            _blocks = settings.Preset switch
            {
                OverlayPreset.Minimal => content.Items.Select(painter.Inline).ToList(),
                OverlayPreset.Competitive => content.Items.Select(painter.Stacked).ToList(),
                OverlayPreset.Hardware => painter.Grouped(content.Items),
                _ => painter.Panel(content.Items),
            };
            if (content.Note.Length > 0) _blocks.Add(painter.Note(content.Note));

            var gap = settings.Spacing * painter.Density;
            _padding = settings.FontSize * 0.75 * painter.Density;
            _between = _horizontal ? gap * 2 : gap;
            _width = _horizontal ? _blocks.Sum(block => block.Width) + _between * (_blocks.Count - 1) : _blocks.Max(block => block.Width);
            _height = _horizontal ? _blocks.Max(block => block.Height) : _blocks.Sum(block => block.Height) + _between * (_blocks.Count - 1);
            Size = new(Math.Ceiling(_width + _padding * 2), Math.Ceiling(_height + _padding * 2));
        }

        internal void Draw(DrawingContext context)
        {
            _painter.Background(context, Size);
            var corner = new Point(_padding, _padding);
            foreach (var block in _blocks)
            {
                // Blocks in a row are centred on each other; blocks in a column share the width.
                var at = _horizontal ? new Point(corner.X, _padding + (_height - block.Height) / 2) : corner;
                block.Draw(context, at, _horizontal ? block.Width : _width);
                corner = _horizontal ? new(corner.X + block.Width + _between, corner.Y) : new(corner.X, corner.Y + block.Height + _between);
            }
        }
    }

    private sealed class Painter(OverlaySettings settings, double pixelsPerDip, CultureInfo culture)
    {
        private readonly Dictionary<(string, double, Brush, FontWeight), FormattedText> _fixed = [];
        internal double Density { get; } = settings.Density switch { OverlayDensity.Compact => 0.75, OverlayDensity.Comfortable => 1.3, _ => 1.0 };
        private readonly double _em = settings.FontSize;
        private readonly Brush _text = Solid(settings.Text, 1);
        private readonly Brush _dim = Solid(settings.Text, 0.68);
        private readonly Brush _accent = Solid(settings.Accent, 1);
        private readonly Brush _track = Solid(settings.Text, 0.14);
        private readonly Brush _background = Solid(settings.Background, settings.Opacity);
        private readonly Pen _graph = Line(settings.Graph, 1, 1.5), _glow = Line(settings.Graph, 0.25, 5), _baseline = Line(settings.Text, 0.14, 1);
        private bool Neon => settings.Preset == OverlayPreset.Neon;
        private double ColumnWidth => _em * (settings.Horizontal ? 10 : 17);

        private static SolidColorBrush Solid(string color, double opacity)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) { Opacity = opacity };
            brush.Freeze();
            return brush;
        }

        private static Pen Line(string color, double opacity, double thickness)
        {
            var pen = new Pen(Solid(color, opacity), thickness) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            return pen;
        }

        internal bool Fits(OverlaySettings other, double dpi, CultureInfo language) => ReferenceEquals(other, settings) && dpi == pixelsPerDip && ReferenceEquals(language, culture);

        /// <summary>A text that is the same at every update: a label, a unit or the widest value. There are only a few of them.</summary>
        private FormattedText Fixed(string text, double size, Brush brush, FontWeight? weight = null)
        {
            var key = (text, size, brush, weight ?? FontWeights.Normal);
            return _fixed.TryGetValue(key, out var made) ? made : _fixed[key] = Text(text, size, brush, weight);
        }

        private FormattedText Text(string text, double size, Brush brush, FontWeight? weight = null) => new(text, culture,
            FlowDirection.LeftToRight, new Typeface(Font, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, brush, pixelsPerDip);

        private static string Label(OverlayMetric metric) => LocalizationService.Current[$"GamingBoost.Overlay.Label.{metric}"];
        private string Unit(OverlayItem item) => settings.Units ? item.Unit : "";

        /// <summary>Room for the widest value of a metric, so numbers changing never move the layout.</summary>
        private static string Widest(OverlayMetric metric) => metric switch
        {
            OverlayMetric.VideoMemory or OverlayMetric.Memory => "88.8 / 88",
            OverlayMetric.SessionTime => "8:88:88",
            OverlayMetric.FrameTime or OverlayMetric.FrameTimeGraph => "88.8",
            OverlayMetric.CpuClock or OverlayMetric.GpuClock => "8888",
            _ => "888",
        };

        internal void Background(DrawingContext context, Size size)
        {
            var area = new Rect(size);
            var corner = settings.Corner;
            context.DrawRoundedRectangle(_background, null, area, corner, corner);
            if (settings.Border <= 0) return;
            // The neon glow is three still strokes: no effect, no animation.
            if (Neon)
                foreach (var (thickness, opacity) in new[] { (settings.Border * 5, 0.08), (settings.Border * 3, 0.16) })
                    Stroke(context, area, corner, new Pen(Solid(settings.Accent, opacity), thickness));
            Stroke(context, area, corner, new Pen(Solid(settings.Accent, Neon ? 0.9 : 0.35), settings.Border));

            static void Stroke(DrawingContext context, Rect area, double corner, Pen pen)
            {
                var inset = Rect.Inflate(area, -pen.Thickness / 2, -pen.Thickness / 2);
                context.DrawRoundedRectangle(null, pen, inset, Math.Max(0, corner - pen.Thickness / 2), Math.Max(0, corner - pen.Thickness / 2));
            }
        }

        /// <summary>"CPU 46%" in one line, for the minimal preset.</summary>
        internal Block Inline(OverlayItem item)
        {
            if (item.Series is not null) return Graph(item);
            var label = item.Metric == OverlayMetric.Fps ? null : Fixed(Label(item.Metric), _em * 0.85, _dim);
            var reserve = Fixed(Widest(item.Metric), _em, _text, FontWeights.SemiBold).WidthIncludingTrailingWhitespace;
            var unit = Fixed(Unit(item), _em * 0.75, _dim);
            var value = Text(item.Value, _em, item.Metric == OverlayMetric.Fps ? _accent : _text, FontWeights.SemiBold);
            var lead = label is null ? 0 : label.Width + _em * 0.35;
            var trail = unit.Width > 0 ? unit.Width + _em * 0.15 : 0;
            return new(lead + reserve + trail, value.Height, (context, at, _) =>
            {
                if (label is not null) context.DrawText(label, new(at.X, at.Y + value.Baseline - label.Baseline));
                context.DrawText(value, new(at.X + lead + reserve - value.Width, at.Y));
                context.DrawText(unit, new(at.X + lead + reserve + _em * 0.15, at.Y + value.Baseline - unit.Baseline));
            });
        }

        /// <summary>A small caption over a big number, for the competitive preset.</summary>
        internal Block Stacked(OverlayItem item)
        {
            if (item.Series is not null) return Graph(item);
            var first = item.Metric == OverlayMetric.Fps;
            return Number(item, first ? _em * 2.1 : _em * 1.45, first ? _accent : _text, settings.Titles);
        }

        private Block Number(OverlayItem item, double size, Brush brush, bool captioned)
        {
            var caption = captioned ? Fixed(Label(item.Metric).ToUpper(culture), _em * 0.68, _dim, FontWeights.SemiBold) : null;
            var value = Text(item.Value, size, brush, FontWeights.Bold);
            var unit = Fixed(Unit(item), _em * 0.75, _dim);
            var reserve = Fixed(Widest(item.Metric), size, brush, FontWeights.Bold).Width;
            var trail = unit.Width > 0 ? unit.Width + _em * 0.2 : 0;
            var top = caption?.Height ?? 0;
            return new(Math.Max(reserve + trail, caption?.Width ?? 0), top + value.Height, (context, at, _) =>
            {
                if (caption is not null) context.DrawText(caption, at);
                context.DrawText(value, new(at.X, at.Y + top - (caption is null ? 0 : _em * 0.15)));
                context.DrawText(unit, new(at.X + value.Width + _em * 0.2, at.Y + top + value.Baseline - unit.Baseline - (caption is null ? 0 : _em * 0.15)));
            });
        }

        /// <summary>Name on the left, value on the right and, when the metric has a ceiling, a bar under them.</summary>
        private Block Row(OverlayItem item, string label)
        {
            var name = Fixed(label, _em * 0.9, _dim);
            var value = Text(item.Value, _em, _text, FontWeights.SemiBold);
            var unit = Fixed(Unit(item), _em * 0.75, _dim);
            var bar = settings.Bars && item.Fill is not null ? _em * 0.28 : 0;
            var width = Math.Max(ColumnWidth, name.Width + Fixed(Widest(item.Metric), _em, _text).Width + _em * 2.5);
            return new(width, value.Height + (bar > 0 ? bar + _em * 0.15 : 0), (context, at, room) =>
            {
                context.DrawText(name, new(at.X, at.Y + value.Baseline - name.Baseline));
                var right = at.X + room - (unit.Width > 0 ? unit.Width + _em * 0.2 : 0);
                context.DrawText(value, new(right - value.Width, at.Y));
                context.DrawText(unit, new(right + _em * 0.2, at.Y + value.Baseline - unit.Baseline));
                if (bar <= 0) return;
                var track = new Rect(at.X, at.Y + value.Height + _em * 0.1, room, bar);
                context.DrawRoundedRectangle(_track, null, track, bar / 2, bar / 2);
                var share = Math.Clamp(item.Fill!.Value, 0, 1);
                if (share > 0) context.DrawRoundedRectangle(_accent, null, new Rect(track.X, track.Y, Math.Max(bar, room * share), bar), bar / 2, bar / 2);
            });
        }

        private Block Graph(OverlayItem item)
        {
            var caption = settings.Titles ? Fixed(Label(item.Metric).ToUpper(culture), _em * 0.68, _dim, FontWeights.SemiBold) : null;
            var value = Text($"{item.Value} {Unit(item)}".TrimEnd(), _em * 0.8, _dim);
            var top = caption?.Height ?? 0;
            var height = _em * 2.6 * Density;
            var values = item.Series!;
            return new(ColumnWidth, top + height, (context, at, room) =>
            {
                if (caption is not null)
                {
                    context.DrawText(caption, at);
                    context.DrawText(value, new(at.X + room - value.Width, at.Y + caption.Baseline - value.Baseline));
                }
                var area = new Rect(at.X, at.Y + top, room, height);
                context.DrawLine(_baseline, area.BottomLeft, area.BottomRight);
                var line = Line(values, area, item.Metric == OverlayMetric.FrameTimeGraph ? 20 : 30);
                if (line is null) return;
                if (Neon) context.DrawGeometry(null, _glow, line);
                context.DrawGeometry(null, _graph, line);
            });
        }

        private static StreamGeometry? Line(IReadOnlyList<double> values, Rect area, double floor)
        {
            var ceiling = floor;
            foreach (var value in values)
                if (value > ceiling) ceiling = value;
            ceiling *= 1.1;
            var geometry = new StreamGeometry();
            var drawn = false;
            using (var pen = geometry.Open())
            {
                // The first 30 s grow in from the right; after that the whole history (two minutes) shares the width.
                var step = area.Width / Math.Max(values.Count - 1, 119);
                var open = false;
                for (var index = 0; index < values.Count; index++)
                {
                    if (!double.IsFinite(values[index])) { open = false; continue; }
                    var point = new Point(area.Right - (values.Count - 1 - index) * step, area.Bottom - values[index] / ceiling * area.Height);
                    if (open) { pen.LineTo(point, true, true); drawn = true; }
                    else pen.BeginFigure(point, false, false);
                    open = true;
                }
            }
            if (!drawn) return null;
            geometry.Freeze();
            return geometry;
        }

        /// <summary>Big FPS, the other frame figures side by side, then graphs and rows.</summary>
        internal List<Block> Panel(IReadOnlyList<OverlayItem> items)
        {
            var blocks = new List<Block>();
            var stats = new List<OverlayItem>();
            foreach (var item in items)
            {
                if (FrameStats.Contains(item.Metric)) { stats.Add(item); continue; }
                Flush();
                blocks.Add(item.Metric == OverlayMetric.Fps ? Number(item, _em * 2.7, _accent, settings.Titles)
                    : item.Series is not null ? Graph(item) : Row(item, Label(item.Metric)));
            }
            Flush();
            return blocks;

            void Flush()
            {
                for (var index = 0; index < stats.Count; index += 3) blocks.Add(Side([.. stats.Skip(index).Take(3).Select(item => Number(item, _em * 1.1, _text, true))]));
                stats.Clear();
            }
        }

        private Block Side(Block[] cells)
        {
            var widest = cells.Max(cell => cell.Width) + _em;
            return new(Math.Max(ColumnWidth, widest * 3), cells.Max(cell => cell.Height), (context, at, room) =>
            {
                for (var index = 0; index < cells.Length; index++) cells[index].Draw(context, new(at.X + room / 3 * index, at.Y), room / 3);
            });
        }

        /// <summary>One section per component, for the hardware preset.</summary>
        internal List<Block> Grouped(IReadOnlyList<OverlayItem> items)
        {
            var blocks = new List<Block>();
            foreach (var group in items.GroupBy(item => Group(item.Metric)))
            {
                var rows = group.Select(item => item.Series is not null ? Graph(item) : Row(item, Part(item.Metric))).ToList();
                if (settings.Titles)
                {
                    var title = Fixed(LocalizationService.Current[$"GamingBoost.Overlay.Group.{group.Key}"].ToUpper(culture), _em * 0.72, _accent, FontWeights.Bold);
                    rows.Insert(0, new(title.Width, title.Height, (context, at, _) => context.DrawText(title, at)));
                }
                var inner = settings.Spacing * Density * 0.5;
                blocks.Add(new(rows.Max(row => row.Width), rows.Sum(row => row.Height) + inner * (rows.Count - 1), (context, at, room) =>
                {
                    foreach (var row in rows)
                    {
                        row.Draw(context, at, room);
                        at.Y += row.Height + inner;
                    }
                }));
            }
            return blocks;

            static string Group(OverlayMetric metric) => metric switch
            {
                OverlayMetric.CpuUsage or OverlayMetric.CpuClock or OverlayMetric.CpuTemperature => "Cpu",
                OverlayMetric.GpuUsage or OverlayMetric.GpuClock or OverlayMetric.GpuTemperature or OverlayMetric.GpuPower or OverlayMetric.VideoMemory => "Gpu",
                OverlayMetric.Memory => "Memory",
                OverlayMetric.Disk => "Storage",
                OverlayMetric.SessionTime => "Session",
                _ => "Frames",
            };

            // Inside a section the component is already named.
            string Part(OverlayMetric metric) => !settings.Titles ? Label(metric) : metric switch
            {
                OverlayMetric.CpuUsage or OverlayMetric.GpuUsage => LocalizationService.Current["GamingBoost.Overlay.Part.Usage"],
                OverlayMetric.CpuClock or OverlayMetric.GpuClock => LocalizationService.Current["GamingBoost.Overlay.Part.Clock"],
                OverlayMetric.CpuTemperature or OverlayMetric.GpuTemperature => LocalizationService.Current["GamingBoost.Overlay.Part.Temperature"],
                OverlayMetric.GpuPower => LocalizationService.Current["GamingBoost.Overlay.Part.Power"],
                _ => Label(metric),
            };
        }

        internal Block Note(string note)
        {
            var text = Text(note, Math.Max(9, _em * 0.72), _dim);
            text.MaxTextWidth = _em * 18;
            return new(text.Width, text.Height, (context, at, _) => context.DrawText(text, at));
        }
    }
}
