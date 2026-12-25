using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Views;

/// <summary>Static description of one monitoring card: what it is called, which icon/brush it uses and the temperature scale.</summary>
internal sealed record WidgetCardSpec(string TitleKey, string IconKey, string BrushKey, string TypeKey,
    double TemperatureMinimum = 0, double TemperatureMaximum = 100);

/// <summary>
/// One card of the monitoring Widget. All elements are created once; updates only touch text and brushes whose
/// content changed and redraw a graph only when its series revision moved.
/// </summary>
internal sealed class WidgetCard
{
    private readonly WidgetCardSpec _spec;
    private readonly TextBlock _title = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _subtitle = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new(0, 1, 0, 0) };
    private readonly TextBlock _history = new() { FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _detail = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly Metric _load;
    private readonly Metric? _temperature;
    private CultureInfo? _historyCulture;
    internal Grid Content { get; }
    internal TextBlock LoadValue => _load.Value;
    internal TextBlock? TemperatureValue => _temperature?.Value;

    internal WidgetCard(WidgetCardSpec spec, SampleHistory load, SampleHistory? temperature, bool graphs = true)
    {
        _spec = spec;
        var surface = new Border { CornerRadius = new(12), BorderThickness = new(1), Opacity = 0.72 };
        surface.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        surface.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        var stack = new StackPanel { Margin = new(12, 9, 12, 9) };
        Content = new Grid { Margin = new(0, 0, 0, 8), Children = { surface, stack } };

        var header = new Grid();
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new());
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var plate = new Border { Width = 28, Height = 28, CornerRadius = new(8), Margin = new(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Top };
        plate.SetResourceReference(Border.BackgroundProperty, "SubtleBgBrush");
        var icon = new System.Windows.Shapes.Path
        {
            Stretch = Stretch.Uniform, Width = 16, Height = 16, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        if (Application.Current?.TryFindResource(spec.IconKey) is Geometry geometry) icon.Data = geometry;
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, spec.BrushKey);
        plate.Child = icon;
        _subtitle.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _subtitle } };
        _load = new Metric(spec, load, 0, 100, "%", valueSize: 22, unitSize: 13);
        Grid.SetColumn(names, 1);
        Grid.SetColumn(_load.Value, 2);
        header.Children.Add(plate);
        header.Children.Add(names);
        header.Children.Add(_load.Value);
        stack.Children.Add(header);

        _load.Graph.Height = 34;
        _load.Graph.Margin = new(0, 8, 0, 0);
        stack.Children.Add(_load.Graph);

        _history.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        _detail.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var caption = new Grid { Margin = new(0, 4, 0, 0), Children = { _history, _detail } };
        stack.Children.Add(caption);
        if (!graphs) _load.Graph.Visibility = _history.Visibility = Visibility.Collapsed;

        if (temperature is null) return;
        _temperature = new Metric(spec, temperature, spec.TemperatureMinimum, spec.TemperatureMaximum, "°C", valueSize: 14, unitSize: 11);
        var strip = new Grid { Margin = new(0, 6, 0, 0) };
        strip.ColumnDefinitions.Add(new() { Width = new GridLength(108) });
        strip.ColumnDefinitions.Add(new());
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _temperature.Caption, _temperature.Value } };
        _temperature.Value.HorizontalAlignment = HorizontalAlignment.Left;
        _temperature.Graph.Height = 24;
        var plot = new StackPanel { Children = { _temperature.Graph, _temperature.Scale } };
        Grid.SetColumn(plot, 1);
        strip.Children.Add(label);
        strip.Children.Add(plot);
        stack.Children.Add(strip);
        if (!graphs) plot.Visibility = Visibility.Collapsed;
    }

    internal void Update(LocalizationService loc, string? subtitle, string? detail = null, string? titleSuffix = null, string? detailToolTip = null)
    {
        var title = loc[_spec.TitleKey];
        var shownTitle = string.IsNullOrEmpty(titleSuffix) ? title : $"{title} · {titleSuffix}";
        SetText(_title, shownTitle);
        _subtitle.Visibility = string.IsNullOrWhiteSpace(subtitle) ? Visibility.Collapsed : Visibility.Visible;
        SetText(_subtitle, subtitle ?? "");
        _detail.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
        SetText(_detail, detail ?? "");
        if (!Equals(_detail.ToolTip, detailToolTip)) _detail.ToolTip = detailToolTip;
        _load.Update(loc, shownTitle, loc[_spec.TypeKey]);
        _temperature?.Update(loc, shownTitle, loc["Widget.Temperature"]);
        // The history caption carries the (fixed) scale of the utilisation chart so it never depends on colour alone.
        if (!Equals(_historyCulture, loc.Culture))
        {
            _historyCulture = loc.Culture;
            SetText(_history, $"{loc["Widget.History"]} · {_load.ScaleText(loc.Culture)}");
        }
    }

    /// <summary>True when the utilisation series currently holds a fresh reading.</summary>
    internal bool HasReading => _load.HasValue;

    internal static void SetText(TextBlock block, string value)
    {
        if (block.Text != value) block.Text = value;
    }

    /// <summary>A value (number plus unit) with its sparkline. Re-renders only when the series or the culture changed.</summary>
    internal sealed class Metric
    {
        private readonly WidgetCardSpec _spec;
        private readonly SampleHistory _series;
        private readonly string _unit;
        private readonly Run _number, _symbol;
        private readonly double _minimum, _maximum;
        private CultureInfo? _culture;
        private string? _lastTitle;
        private int _revision = -1;
        private bool? _available;
        internal TextBlock Value { get; }
        internal TextBlock Caption { get; } = new() { FontSize = 11 };
        internal TextBlock Scale { get; } = new() { FontSize = 9, HorizontalAlignment = HorizontalAlignment.Right };
        internal WidgetGraph Graph { get; }
        internal bool HasValue => _series.Current.HasValue;

        internal Metric(WidgetCardSpec spec, SampleHistory series, double minimum, double maximum, string unit, double valueSize, double unitSize)
        {
            _spec = spec;
            _series = series;
            _unit = unit;
            _minimum = minimum;
            _maximum = maximum;
            _number = new Run { FontSize = valueSize, FontWeight = FontWeights.SemiBold };
            _symbol = new Run { FontSize = unitSize, FontWeight = FontWeights.SemiBold };
            Value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = valueSize > 16 ? 76 : 0 };
            Value.Inlines.Add(_number);
            Value.Inlines.Add(_symbol);
            Typography.SetNumeralAlignment(Value, FontNumeralAlignment.Tabular);
            Graph = new WidgetGraph { Minimum = minimum, Maximum = maximum, Series = series };
            Graph.UseStroke(spec.BrushKey);
            Caption.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Scale.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        }

        internal string ScaleText(CultureInfo culture) => string.Create(culture, $"{_minimum:0}–{_maximum:0} {_unit}");

        internal void Update(LocalizationService loc, string title, string type)
        {
            var metaChanged = !Equals(_culture, loc.Culture) || _lastTitle != title;
            if (_revision == _series.Revision && !metaChanged) return;
            var current = _series.Current;
            var available = current.HasValue;
            var text = available ? string.Create(loc.Culture, $"{Math.Round(current!.Value):0}") : "—";
            if (_available != available)
            {
                _available = available;
                _number.SetResourceReference(TextElement.ForegroundProperty, available ? _spec.BrushKey : "TextMutedBrush");
                _symbol.SetResourceReference(TextElement.ForegroundProperty, available ? _spec.BrushKey : "TextMutedBrush");
            }
            if (_number.Text != text) _number.Text = text;
            var symbol = !available ? "" : _unit == "°C" ? " °C" : _unit;
            if (_symbol.Text != symbol) _symbol.Text = symbol;
            var spoken = available ? $"{text} {_unit}" : loc["Widget.Unavailable"];
            AutomationProperties.SetName(Value, $"{title} · {type} · {spoken}");
            var valueTip = available ? null : loc["Widget.Unavailable"];
            if (!Equals(Value.ToolTip, valueTip)) Value.ToolTip = valueTip;
            if (metaChanged)
            {
                var scale = ScaleText(loc.Culture);
                SetText(Caption, type);
                SetText(Scale, scale);
                AutomationProperties.SetName(Graph, $"{title} · {type} · {scale}");
                Graph.ToolTip = $"{type} · {scale}";
                _lastTitle = title;
                _culture = loc.Culture;
            }
            Graph.InvalidateVisual();
            _revision = _series.Revision;
        }
    }
}
