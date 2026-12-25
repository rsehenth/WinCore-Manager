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
        private readonly OverlayPreset _preset;
        private readonly List<Block> _blocks;
        private readonly double _between, _padding, _width, _height;
        private readonly bool _horizontal;
        internal OverlayContent Content { get; }
        internal Size Size { get; }

        internal Layout(Painter painter, OverlaySettings settings, OverlayContent content)
        {
            (_painter, Content, _horizontal, _preset) = (painter, content, settings.Horizontal, settings.Preset);
            _blocks = settings.Preset switch
            {
                OverlayPreset.Minimal => content.Items.Select(painter.Inline).ToList(),
                OverlayPreset.Competitive => content.Items.Select(painter.Stacked).ToList(),
                OverlayPreset.Hardware => painter.Grouped(content.Items),
                OverlayPreset.Strip => content.Items.Select(painter.Cell).ToList(),
                OverlayPreset.Glass => painter.Glass(content.Items),
                OverlayPreset.Precision => painter.Precision(content.Items),
                OverlayPreset.Modular => painter.Modules(content.Items),
                OverlayPreset.Compact => painter.Corner(content.Items),
                OverlayPreset.Text => painter.Lines(content.Items),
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
                // The strip separates its cells with hairlines.
                if (_preset == OverlayPreset.Strip && _horizontal && corner.X > _padding) _painter.Separator(context, corner.X - _between / 2, _padding, _height);
                corner = _horizontal ? new(corner.X + block.Width + _between, corner.Y) : new(corner.X, corner.Y + block.Height + _between);
            }
        }
    }

    private sealed class Painter(OverlaySettings settings, double pixelsPerDip, CultureInfo culture)
    {
        private readonly Dictionary<(string, double, Brush, FontWeight), FormattedText> _fixed = [];
        private readonly FontFamily _font = new(settings.Font.Length == 0 ? "Segoe UI Variable Display, Segoe UI" : settings.Font + ", Segoe UI");
        internal double Density { get; } = settings.Density switch { OverlayDensity.Compact => 0.75, OverlayDensity.Comfortable => 1.3, _ => 1.0 };
        private readonly double _em = settings.FontSize;
        private readonly Brush _text = Solid(settings.Text, settings.Discreet ? 0.72 : 1);
        private readonly Brush _dim = Solid(settings.Text, settings.Discreet ? 0.55 : 0.68);
        private readonly Brush _accent = settings.Discreet ? Solid(settings.Text, 0.72) : Solid(settings.Accent, 1);
        private readonly Brush _track = Solid(settings.Text, 0.14);
        private readonly Brush _background = Solid(settings.Background, settings.Opacity);
        private readonly Pen? _outline = settings.Outline ? Line(settings.Background, settings.Discreet ? 0.55 : 0.85, Math.Max(2, settings.FontSize * 0.2)) : null;
        private readonly Pen _graph = settings.Discreet ? Line(settings.Text, 0.6, 1.5) : Line(settings.Graph, 1, 1.5), _glow = Line(settings.Graph, 0.25, 5), _baseline = Line(settings.Text, 0.14, 1);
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
            FlowDirection.LeftToRight, new Typeface(_font, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, brush, pixelsPerDip);

        private void Write(DrawingContext context, FormattedText text, Point at)
        {
            if (_outline is not null) context.DrawGeometry(null, _outline, text.BuildGeometry(at));
            context.DrawText(text, at);
        }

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

        private static readonly Brush Sheen = Frozen(new LinearGradientBrush(Color.FromArgb(46, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90));

        private static Brush Frozen(Brush brush)
        {
            brush.Freeze();
            return brush;
        }

        internal void Separator(DrawingContext context, double x, double top, double height) =>
            context.DrawLine(_baseline, new(x, top), new(x, top + height));

        internal void Background(DrawingContext context, Size size)
        {
            var area = new Rect(size);
            var corner = settings.Corner;
            // Each module of the grid has its own background.
            if (settings.Preset == OverlayPreset.Modular) return;
            context.DrawRoundedRectangle(_background, null, area, corner, corner);
            switch (settings.Preset)
            {
                case OverlayPreset.Glass:
                    context.DrawRoundedRectangle(Sheen, settings.Border > 0 ? new Pen(Solid(settings.Text, 0.28), settings.Border) : null,
                        Rect.Inflate(area, -settings.Border / 2, -settings.Border / 2), corner, corner);
                    return;
                case OverlayPreset.Strip:
                    context.DrawRectangle(_accent, null, new Rect(corner, size.Height - 2, Math.Max(0, size.Width - corner * 2), 2));
                    break;
                case OverlayPreset.Precision:
                    if (settings.Border <= 0) return;
                    context.DrawRoundedRectangle(null, _baseline, area, corner, corner);
                    var (pen, length) = (new Pen(_accent, settings.Border * 2), _em * 0.9);
                    foreach (var (x, y, dx, dy) in new[] { (1.0, 1.0, 1, 1), (size.Width - 1, 1.0, -1, 1), (1.0, size.Height - 1, 1, -1), (size.Width - 1, size.Height - 1, -1, -1) })
                    {
                        context.DrawLine(pen, new(x, y), new(x + dx * length, y));
                        context.DrawLine(pen, new(x, y), new(x, y + dy * length));
                    }
                    return;
            }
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
                if (label is not null) Write(context, label, new(at.X, at.Y + value.Baseline - label.Baseline));
                Write(context, value, new(at.X + lead + reserve - value.Width, at.Y));
                Write(context, unit, new(at.X + lead + reserve + _em * 0.15, at.Y + value.Baseline - unit.Baseline));
            });
        }

        /// <summary>A label beside a large value: one cell of the horizontal strip.</summary>
        internal Block Cell(OverlayItem item)
        {
            if (item.Series is not null) return Graph(item);
            var first = item.Metric == OverlayMetric.Fps;
            var label = first || !settings.Titles ? null : Fixed(Label(item.Metric).ToUpper(culture), _em * 0.68, _dim, FontWeights.SemiBold);
            var value = Text(item.Value, _em * 1.15, first ? _accent : _text, FontWeights.Bold);
            var unit = Fixed(Unit(item), _em * 0.7, _dim);
            var reserve = Fixed(Widest(item.Metric), _em * 1.15, _text, FontWeights.Bold).Width;
            var lead = label is null ? 0 : label.Width + _em * 0.45;
            var trail = unit.Width > 0 ? unit.Width + _em * 0.2 : 0;
            return new(lead + reserve + trail, value.Height, (context, at, _) =>
            {
                if (label is not null) Write(context, label, new(at.X, at.Y + value.Baseline - label.Baseline));
                Write(context, value, new(at.X + lead, at.Y));
                Write(context, unit, new(at.X + lead + value.Width + _em * 0.2, at.Y + value.Baseline - unit.Baseline));
            });
        }

        /// <summary>Cells of the same size in rows.</summary>
        private static Block Matrix(IReadOnlyList<Block> cells, int columns, double gap)
        {
            if (cells.Count == 0) return new(0, 0, (_, _, _) => { });
            var (width, height) = (cells.Max(cell => cell.Width), cells.Max(cell => cell.Height));
            columns = Math.Clamp(columns, 1, cells.Count);
            var rows = (cells.Count + columns - 1) / columns;
            return new(width * columns + gap * (columns - 1), height * rows + gap * (rows - 1), (context, at, room) =>
            {
                var each = (room - gap * (columns - 1)) / columns;
                for (var index = 0; index < cells.Count; index++)
                    cells[index].Draw(context, new(at.X + (each + gap) * (index % columns), at.Y + (height + gap) * (index / columns)), each);
            });
        }

        /// <summary>One large number in the middle and the rest in two quiet columns, for the glass preset.</summary>
        internal List<Block> Glass(IReadOnlyList<OverlayItem> items)
        {
            var blocks = new List<Block>();
            var hero = items.FirstOrDefault(item => item.Metric == OverlayMetric.Fps);
            if (hero is not null)
            {
                var value = Text(hero.Value, _em * 3.4, _text, FontWeights.Light);
                var unit = Fixed(Unit(hero), _em * 0.85, _accent, FontWeights.SemiBold);
                var width = Math.Max(Fixed("888", _em * 3.4, _text, FontWeights.Light).Width, unit.Width) + _em;
                blocks.Add(new(width, value.Height + unit.Height * 0.8, (context, at, room) =>
                {
                    Write(context, value, new(at.X + (room - value.Width) / 2, at.Y - _em * 0.3));
                    Write(context, unit, new(at.X + (room - unit.Width) / 2, at.Y + value.Height - _em * 0.55));
                }));
            }
            blocks.AddRange(items.Where(item => item.Series is not null).Select(Graph));
            var cells = items.Where(item => item != hero && item.Series is null).Select(item => Number(item, _em * 1.15, _text, settings.Titles)).ToList();
            if (cells.Count > 0) blocks.Add(Matrix(cells, settings.Horizontal ? cells.Count : 2, _em * 1.4));
            return blocks;
        }

        /// <summary>The frame time first and the statistics as a ruled table, for the precision preset.</summary>
        internal List<Block> Precision(IReadOnlyList<OverlayItem> items)
        {
            var blocks = items.Where(item => item.Series is not null).Select(Graph).ToList();
            var rows = items.Where(item => item.Series is null).Select(item =>
            {
                var row = Row(item, Label(item.Metric), _em * 10);
                return new Block(row.Width, row.Height + _em * 0.3, (context, at, room) =>
                {
                    row.Draw(context, at, room);
                    var y = at.Y + row.Height + _em * 0.2;
                    context.DrawLine(_baseline, new(at.X, y), new(at.X + room, y));
                });
            }).ToList();
            if (rows.Count > 0) blocks.Add(Matrix(rows, settings.Horizontal ? rows.Count : 2, _em));
            return blocks;
        }

        /// <summary>One small tile per metric, for the modular preset.</summary>
        internal List<Block> Modules(IReadOnlyList<OverlayItem> items)
        {
            var pad = _em * 0.55 * Density;
            var gap = settings.Spacing * Density;
            var edge = settings.Border > 0 ? new Pen(Solid(settings.Accent, 0.55), settings.Border) : null;
            Block Tile(Block inner, double? fill, double minimum) => new(Math.Max(minimum, inner.Width) + pad * 2,
                inner.Height + pad * 2 + (settings.Bars && fill is not null ? _em * 0.4 : 0), (context, at, room) =>
            {
                var height = inner.Height + pad * 2 + (settings.Bars && fill is not null ? _em * 0.4 : 0);
                context.DrawRoundedRectangle(_background, edge, new Rect(at.X, at.Y, room, height), settings.Corner, settings.Corner);
                inner.Draw(context, new(at.X + pad, at.Y + pad), room - pad * 2);
                if (!settings.Bars || fill is not { } share) return;
                var track = new Rect(at.X + pad, at.Y + height - pad * 0.8, room - pad * 2, _em * 0.22);
                context.DrawRoundedRectangle(_track, null, track, 1.5, 1.5);
                context.DrawRoundedRectangle(_accent, null, new Rect(track.X, track.Y, track.Width * Math.Clamp(share, 0, 1), track.Height), 1.5, 1.5);
            });

            var tiles = items.Where(item => item.Series is null)
                .Select(item => Tile(Number(item, _em * 1.45, item.Metric == OverlayMetric.Fps ? _accent : _text, settings.Titles), item.Fill, _em * 5)).ToList();
            var blocks = new List<Block>();
            if (tiles.Count > 0) blocks.Add(Matrix(tiles, settings.Horizontal ? tiles.Count : 3, gap));
            blocks.AddRange(items.Where(item => item.Series is not null).Select(item => Tile(Graph(item), null, 0)));
            return blocks;
        }

        /// <summary>A large FPS with the essentials beside it, for the compact corner preset.</summary>
        internal List<Block> Corner(IReadOnlyList<OverlayItem> items)
        {
            var hero = items.FirstOrDefault(item => item.Metric == OverlayMetric.Fps);
            var others = items.Where(item => item != hero).Select(Inline).ToList();
            var blocks = new List<Block>();
            if (hero is not null)
            {
                var value = Text(hero.Value, _em * 2.4, _accent, FontWeights.Bold);
                var unit = Fixed(Unit(hero), _em * 0.7, _dim);
                var width = Math.Max(Fixed("888", _em * 2.4, _accent, FontWeights.Bold).Width, unit.Width) + _em * 0.7;
                blocks.Add(new(width, value.Height + unit.Height * 0.6, (context, at, _) =>
                {
                    context.DrawRoundedRectangle(_accent, null, new Rect(at.X, at.Y + _em * 0.3, _em * 0.2, value.Height + unit.Height * 0.6 - _em * 0.6), 1, 1);
                    Write(context, value, new(at.X + _em * 0.6, at.Y));
                    Write(context, unit, new(at.X + _em * 0.6, at.Y + value.Height - _em * 0.4));
                }));
            }
            if (others.Count > 0)
            {
                var column = Matrix(others, settings.Horizontal ? others.Count : 1, settings.Spacing * Density);
                if (hero is null || settings.Horizontal) blocks.Add(column);
                else
                {
                    var head = blocks[0];
                    blocks[0] = new(head.Width + column.Width + _em * 0.8, Math.Max(head.Height, column.Height), (context, at, room) =>
                    {
                        head.Draw(context, at, head.Width);
                        column.Draw(context, new(at.X + head.Width + _em * 0.8, at.Y + Math.Max(0, (head.Height - column.Height) / 2)), column.Width);
                    });
                }
            }
            return blocks;
        }

        /// <summary>
        /// Text and nothing else: one line per component, its name first and its readings in columns. The frame rate leads with a
        /// larger line. Horizontal puts the same lines side by side.
        /// </summary>
        internal List<Block> Lines(IReadOnlyList<OverlayItem> items)
        {
            var lines = items.Where(item => item.Series is null).GroupBy(item => Group(item.Metric)).Select(group =>
            {
                var size = group.Key == "Frames" ? _em * 1.3 : _em;
                var named = group.Any(item => item.Metric == OverlayMetric.Fps) ? "FPS"
                    : group.Key is "Memory" or "Storage" or "Session" ? Label(group.First().Metric) : LocalizationService.Current[$"GamingBoost.Overlay.Group.{group.Key}"];
                return (Name: settings.Titles ? Fixed(named.ToUpper(culture), size * 0.86, _accent, FontWeights.Bold) : null,
                    Cells: group.Select(item => Reading(item, size)).ToArray());
            }).ToList();
            var gap = _em * 0.9 * Density;
            var lead = lines.Max(line => line.Name?.Width + gap) ?? 0;
            // Columns line up between lines, except in one row, where each line keeps its own width.
            var columns = Enumerable.Range(0, lines.Select(line => line.Cells.Length).DefaultIfEmpty().Max()).Select(index => lines.Max(line => index < line.Cells.Length ? line.Cells[index].Width : 0)).ToArray();
            var blocks = lines.Select(line =>
            {
                var start = settings.Horizontal ? line.Name?.Width + _em * 0.5 ?? 0 : lead;
                double Room(int index) => settings.Horizontal ? line.Cells[index].Width : columns[index];
                var width = start + Enumerable.Range(0, line.Cells.Length).Sum(Room) + gap * (line.Cells.Length - 1);
                var height = line.Cells.Max(cell => cell.Height);
                return new Block(width, height, (context, at, _) =>
                {
                    if (line.Name is { } name) Write(context, name, new(at.X, at.Y + (height - name.Height) / 2));
                    var x = at.X + start;
                    for (var index = 0; index < line.Cells.Length; index++)
                    {
                        line.Cells[index].Draw(context, new(x, at.Y), Room(index));
                        x += Room(index) + gap;
                    }
                });
            }).ToList();
            blocks.AddRange(items.Where(item => item.Series is not null).Select(Graph));
            return blocks;
        }

        /// <summary>A value with its unit, and a short name only when the unit alone would not say what it is.</summary>
        private Block Reading(OverlayItem item, double size)
        {
            var named = item.Metric is OverlayMetric.AverageFps or OverlayMetric.LowOne or OverlayMetric.LowPointOne or OverlayMetric.Stutters or OverlayMetric.VideoMemory ||
                !settings.Units && item.Metric is not (OverlayMetric.Fps or OverlayMetric.Memory or OverlayMetric.Disk or OverlayMetric.SessionTime);
            var name = named ? Fixed(Label(item.Metric), size * 0.72, _dim) : null;
            var value = Text(item.Value, size, _text, FontWeights.SemiBold);
            // The line already starts with "FPS".
            var unit = Fixed(item.Unit == "FPS" ? "" : Unit(item), size * 0.72, _dim);
            var reserve = Fixed(Widest(item.Metric), size, _text, FontWeights.SemiBold).Width;
            var before = name is null ? 0 : name.Width + size * 0.3;
            return new(before + reserve + (unit.Width > 0 ? unit.Width + size * 0.18 : 0), value.Height, (context, at, _) =>
            {
                if (name is not null) Write(context, name, new(at.X, at.Y + value.Baseline - name.Baseline));
                Write(context, value, new(at.X + before + reserve - value.Width, at.Y));
                Write(context, unit, new(at.X + before + reserve + size * 0.18, at.Y + value.Baseline - unit.Baseline));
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
                if (caption is not null) Write(context, caption, at);
                Write(context, value, new(at.X, at.Y + top - (caption is null ? 0 : _em * 0.15)));
                Write(context, unit, new(at.X + value.Width + _em * 0.2, at.Y + top + value.Baseline - unit.Baseline - (caption is null ? 0 : _em * 0.15)));
            });
        }

        /// <summary>Name on the left, value on the right and, when the metric has a ceiling, a bar under them.</summary>
        private Block Row(OverlayItem item, string label, double? minimum = null)
        {
            var name = Fixed(label, _em * 0.9, _dim);
            var value = Text(item.Value, _em, _text, FontWeights.SemiBold);
            var unit = Fixed(Unit(item), _em * 0.75, _dim);
            var bar = settings.Bars && item.Fill is not null ? _em * 0.28 : 0;
            var width = Math.Max(minimum ?? ColumnWidth, name.Width + Fixed(Widest(item.Metric), _em, _text).Width + _em * 2.5);
            return new(width, value.Height + (bar > 0 ? bar + _em * 0.15 : 0), (context, at, room) =>
            {
                Write(context, name, new(at.X, at.Y + value.Baseline - name.Baseline));
                var right = at.X + room - (unit.Width > 0 ? unit.Width + _em * 0.2 : 0);
                Write(context, value, new(right - value.Width, at.Y));
                Write(context, unit, new(right + _em * 0.2, at.Y + value.Baseline - unit.Baseline));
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
                    Write(context, caption, at);
                    Write(context, value, new(at.X + room - value.Width, at.Y + caption.Baseline - value.Baseline));
                }
                var area = new Rect(at.X, at.Y + top, room, height);
                context.DrawLine(_baseline, area.BottomLeft, area.BottomRight);
                if (settings.Preset == OverlayPreset.Precision)
                {
                    context.DrawLine(_baseline, area.TopLeft, area.TopRight);
                    context.DrawLine(_baseline, new(area.Left, area.Top + height / 2), new(area.Right, area.Top + height / 2));
                }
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
                    rows.Insert(0, new(title.Width, title.Height, (context, at, _) => Write(context, title, at)));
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

        private static string Group(OverlayMetric metric) => metric switch
        {
            OverlayMetric.CpuUsage or OverlayMetric.CpuClock or OverlayMetric.CpuTemperature => "Cpu",
            OverlayMetric.GpuUsage or OverlayMetric.GpuClock or OverlayMetric.GpuTemperature or OverlayMetric.GpuPower or OverlayMetric.VideoMemory => "Gpu",
            OverlayMetric.Memory => "Memory",
            OverlayMetric.Disk => "Storage",
            OverlayMetric.SessionTime => "Session",
            _ => "Frames",
        };

        internal Block Note(string note)
        {
            var text = Text(note, Math.Max(9, _em * 0.72), _dim);
            text.MaxTextWidth = _em * 18;
            return new(text.Width, text.Height, (context, at, _) => Write(context, text, at));
        }
    }
}
