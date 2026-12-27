using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Views;

/// <summary>
/// What the monitoring widget draws, without its window: the same element is the preview in Settings. It only shows the
/// readings it is given and starts no collection of its own.
/// </summary>
internal partial class WidgetBody : UserControl
{
    public static readonly DependencyProperty LookProperty = DependencyProperty.Register(nameof(Look), typeof(WidgetLook), typeof(WidgetBody),
        new PropertyMetadata(null, (body, _) => ((WidgetBody)body).Build()));

    private sealed record Part(WidgetItems Item, WidgetCardSpec Spec, SampleHistory Load, SampleHistory? Temperature);

    private readonly List<Action<LocalizationService>> _updates = [];
    private Part[] _parts = [];

    public WidgetBody()
    {
        InitializeComponent();
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, (_, _) =>
        {
            // The language can change on any thread; the texts belong to the one of this element.
            if (CheckAccess()) Render();
            else if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(Render);
        }, nameof(LocalizationService.Culture));
    }

    public WidgetLook? Look { get => (WidgetLook?)GetValue(LookProperty); set => SetValue(LookProperty, value); }

    /// <summary>Invented readings until the window hands over the real ones.</summary>
    internal WidgetTelemetry Telemetry { get; set; } = WidgetTelemetry.Sample();

    /// <summary>Opacity of the surface behind the readings. Text and graphs stay fully opaque so legibility holds at 55%.</summary>
    internal double SurfaceOpacity => Backdrop.Opacity;

    private void Build()
    {
        if (Look is not { } look) return;
        Backdrop.Opacity = look.Opacity / 100d;
        Root.LayoutTransform = look.Size == 100 ? Transform.Identity : new ScaleTransform(look.Size / 100d, look.Size / 100d);
        // Display mode snaps letters to whole pixels before the scale and would blur them.
        TextOptions.SetTextFormattingMode(this, look.Size == 100 ? TextFormattingMode.Display : TextFormattingMode.Ideal);
        var compact = look.Layout == WidgetLayout.Compact;
        Brand.Visibility = Footer.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Root.Width = compact ? double.NaN : 336;

        var heat = look.Items.HasFlag(WidgetItems.Temperature);
        _parts = new Part[]
        {
            new(WidgetItems.Cpu, new("Widget.Cpu", "Icon.Cpu", look.Brush("WidgetCpuBrush"), "Widget.Usage", -30, 125), Telemetry.CpuLoad, heat ? Telemetry.CpuTemperature : null),
            new(WidgetItems.Gpu, new("Widget.Gpu", "Icon.Gpu", look.Brush("WidgetGpuBrush"), "Widget.Usage", 0, 150), Telemetry.GpuLoad, heat ? Telemetry.GpuTemperature : null),
            new(WidgetItems.Ram, new("Widget.Ram", "Icon.Ram", look.Brush("WidgetRamBrush"), "Widget.Usage"), Telemetry.RamLoad, null),
            new(WidgetItems.Volume, new("Widget.WindowsVolume", "Icon.Disk", look.Brush("WidgetDiskBrush"), "Widget.Occupied"), Telemetry.VolumeLoad, null),
        }.Where(part => look.Items.HasFlag(part.Item)).ToArray();
        _updates.Clear();
        var graphs = look.Items.HasFlag(WidgetItems.Graphs);
        Face.Content = look.Layout switch
        {
            WidgetLayout.Compact => Lines(graphs, beside: true),
            WidgetLayout.Orbit => Orbit(graphs),
            _ => Cards(graphs),
        };
        Render();
    }

    internal void Render()
    {
        var loc = LocalizationService.Current;
        foreach (var update in _updates) update(loc);
        var active = _parts.Any(part => part.Load.Current.HasValue);
        WidgetCard.SetText(StatusText, loc[active ? "Widget.StatusActive" : "Widget.StatusIdle"]);
        var dot = active ? "SuccessBrush" : "WarningBrush";
        if (ReferenceEquals(StatusDot.Tag, dot)) return;
        StatusDot.Tag = dot;
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, dot);
    }

    private StackPanel Cards(bool graphs)
    {
        var panel = new StackPanel();
        foreach (var part in _parts)
        {
            var card = new WidgetCard(part.Spec, part.Load, part.Temperature, graphs);
            panel.Children.Add(card.Content);
            _updates.Add(loc => Describe(card, part.Item, loc));
        }
        return panel;
    }

    private void Describe(WidgetCard card, WidgetItems item, LocalizationService loc)
    {
        string Bytes(ulong bytes) => HardwareReading.FormatBytes(bytes, loc.Culture);
        string Ram(ulong bytes) => StorageSize.FormatMemory(bytes, loc.Culture);
        if (item == WidgetItems.Cpu) card.Update(loc, Telemetry.CpuName is { } cpu ? PresentationText.Translate(cpu, loc.Culture) : null);
        else if (item == WidgetItems.Gpu) card.Update(loc, Telemetry.GpuName is { } gpu ? PresentationText.Translate(gpu, loc.Culture) : loc["Widget.NoGpuTelemetry"]);
        else if (item == WidgetItems.Ram && Telemetry.Memory is { } memory)
            card.Update(loc, null, loc.Format("Widget.UsedSlashTotal", Ram(memory.Total - memory.Available), Ram(memory.Total)), null,
                loc.Format("Widget.UsedTotal", Ram(memory.Total - memory.Available), Ram(memory.Total)));
        else if (item == WidgetItems.Volume && Telemetry.Volume is { } volume)
            card.Update(loc, loc.Format("Widget.VolumeUsedTotal", Bytes((ulong)volume.Used), Bytes((ulong)volume.Total)),
                loc.Format("Widget.FreeSpace", Bytes((ulong)volume.Free)), DriveLabel(volume.Root));
        else card.Update(loc, null, null, item == WidgetItems.Volume ? DriveLabel(Telemetry.VolumeName) : null);
    }

    /// <summary>The rings from the outside in, in the order of the list beside them.</summary>
    private Grid Orbit(bool graphs)
    {
        const double size = 132;
        var rings = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Margin = new(2, 0, 16, 0) };
        for (var index = 0; index < _parts.Length; index++)
        {
            var ring = new WidgetRing(_parts[index].Load, _parts[index].Spec.BrushKey) { Margin = new(3 + index * 12) };
            rings.Children.Add(ring);
            _updates.Add(_ => ring.Refresh());
        }
        var first = _parts[0];
        // Four rings leave a small hole.
        var center = new WidgetCard.Metric(first.Spec, first.Load, 0, 100, "%", valueSize: _parts.Length > 3 ? 15 : 20, unitSize: 10);
        center.Value.MinWidth = 0;
        center.Value.HorizontalAlignment = HorizontalAlignment.Center;
        center.Caption.HorizontalAlignment = HorizontalAlignment.Center;
        center.Caption.FontSize = 10;
        rings.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { center.Value, center.Caption } });
        _updates.Add(loc =>
        {
            center.Update(loc, Title(first.Item, loc), loc[first.Spec.TypeKey]);
            WidgetCard.SetText(center.Caption, Title(first.Item, loc));
        });

        var list = Lines(graphs, beside: false);
        Grid.SetColumn(list, 1);
        return new Grid { ColumnDefinitions = { new() { Width = GridLength.Auto }, new() }, Children = { rings, list }, Margin = new(0, 2, 0, 4) };
    }

    /// <summary>One line per component. Every width is fixed: a changing number must not move or resize the widget.</summary>
    private Grid Lines(bool graphs, bool beside)
    {
        var heat = _parts.Any(part => part.Temperature is not null);
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        foreach (var width in new[] { new GridLength(22), beside ? new GridLength(62) : new GridLength(1, GridUnitType.Star), new GridLength(46), new GridLength(heat ? 48 : 0), new GridLength(beside && graphs ? 66 : 0) })
            grid.ColumnDefinitions.Add(new() { Width = width });
        foreach (var part in _parts)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new() { Height = new(beside ? 24 : 22) });
            var icon = new System.Windows.Shapes.Path
            {
                Stretch = Stretch.Uniform, Width = 14, Height = 14, StrokeThickness = 1.5, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, Data = Application.Current?.TryFindResource(part.Spec.IconKey) as Geometry,
            };
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, part.Spec.BrushKey);
            var name = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var load = new WidgetCard.Metric(part.Spec, part.Load, 0, 100, "%", valueSize: 14, unitSize: 11);
            Put(icon, 0);
            Put(name, 1);
            Put(load.Value, 2);
            _updates.Add(loc =>
            {
                WidgetCard.SetText(name, Title(part.Item, loc));
                load.Update(loc, Title(part.Item, loc), loc[part.Spec.TypeKey]);
            });
            if (part.Temperature is { } series)
            {
                var temperature = new WidgetCard.Metric(part.Spec, series, part.Spec.TemperatureMinimum, part.Spec.TemperatureMaximum, "°C", valueSize: 12, unitSize: 10);
                Put(temperature.Value, 3);
                _updates.Add(loc => temperature.Update(loc, Title(part.Item, loc), loc["Widget.Temperature"]));
            }
            if (!graphs) continue;
            load.Graph.Bare = true;
            load.Graph.Height = beside ? 16 : 18;
            if (beside) load.Graph.Margin = new(10, 0, 0, 0);
            else
            {
                grid.RowDefinitions.Add(new() { Height = new(24) });
                Grid.SetColumnSpan(load.Graph, 4);
            }
            Put(load.Graph, beside ? 4 : 0, beside ? 0 : 1);

            void Put(UIElement element, int column, int below = 0)
            {
                Grid.SetRow(element, row + below);
                Grid.SetColumn(element, column);
                grid.Children.Add(element);
            }
        }
        return grid;
    }

    /// <summary>The volume by its letter: "Windows volume" does not fit a line.</summary>
    private string Title(WidgetItems item, LocalizationService loc) => item switch
    {
        WidgetItems.Cpu => loc["Widget.Cpu"],
        WidgetItems.Gpu => loc["Widget.Gpu"],
        WidgetItems.Ram => loc["Widget.Ram"],
        _ => loc.Format("Widget.VolumeShort", DriveLabel(Telemetry.VolumeName) ?? "").Trim(),
    };

    private static string? DriveLabel(string? root) => string.IsNullOrWhiteSpace(root) ? null : root.TrimEnd('\\');
}
