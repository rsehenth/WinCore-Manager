using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Xml.Linq;

namespace WinCoreManager.Components;

/// <summary>
/// Símbolo vetorial do WinCore Manager, lido dos SVGs de <c>Assets/Symbols</c> (única fonte do desenho).
/// <see cref="Kind"/> é o nome de um estado ("healthy", "failure"...) ou de um assunto, com selo opcional da
/// natureza da operação ("drive+inspect", "files+repair", "folder+remove"). As cores vêm dos tokens do tema.
/// </summary>
public class WcSymbol : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(WcSymbol),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender,
            static (target, _) => ((WcSymbol)target).ApplyTone()));

    public static readonly DependencyProperty AccentKeyProperty = DependencyProperty.Register(
        nameof(AccentKey), typeof(string), typeof(WcSymbol),
        new PropertyMetadata(null, static (target, _) => ((WcSymbol)target).ApplyTone()));

    private static readonly DependencyProperty InkProperty = Paint("Ink");
    private static readonly DependencyProperty PlateProperty = Paint("Plate");
    private static readonly DependencyProperty SurfaceProperty = Paint("Surface");

    private static readonly Brush Fold = Frozen(new SolidColorBrush(Color.FromArgb(0x29, 0, 0, 0)));
    private static readonly ConcurrentDictionary<string, Layer[]> Cache = new();
    private static readonly Transform SubjectInset = Frozen(new ScaleTransform(.82, .82, 2.5, 2.5));

    static WcSymbol()
    {
        // Padrões de metadados (não valores locais) para que estilos e o XAML possam redimensionar.
        WidthProperty.OverrideMetadata(typeof(WcSymbol), new FrameworkPropertyMetadata(16d));
        HeightProperty.OverrideMetadata(typeof(WcSymbol), new FrameworkPropertyMetadata(16d));
        VerticalAlignmentProperty.OverrideMetadata(typeof(WcSymbol), new FrameworkPropertyMetadata(VerticalAlignment.Center));
    }

    public WcSymbol()
    {
        SetResourceReference(SurfaceProperty, "CardBgBrush");
    }

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    /// <summary>Token de cor do traço quando o símbolo acompanha a cor de um cartão; a placa fica neutra.</summary>
    public string? AccentKey { get => (string?)GetValue(AccentKeyProperty); set => SetValue(AccentKeyProperty, value); }

    /// <summary>Tom semântico do símbolo: o selo manda no assunto; estados têm tom próprio.</summary>
    internal static string ToneOf(string kind) => kind.Split('+') switch
    {
        [.., "repair"] => "warning",
        [.., "remove" or "fail"] => "danger",
        [.., "inspect" or "restore"] => "accent",
        ["healthy" or "success"] => "success",
        ["attention" or "partial"] => "warning",
        ["failure"] => "danger",
        ["cancelled" or "unavailable" or "locked" or "queued"] => "neutral",
        _ => "accent",
    };

    private void ApplyTone()
    {
        var (ink, plate) = ToneOf(Kind ?? "") switch
        {
            "success" => ("SuccessBrush", "SuccessSubtleBrush"),
            "warning" => ("WarningBrush", "WarningSubtleBrush"),
            "danger" => ("DangerTextBrush", "DangerSubtleBrush"),
            "neutral" => ("TextSecondaryBrush", "SubtleBgBrush"),
            _ => ("AccentTextBrush", "AccentSubtleBrush"),
        };
        if (AccentKey is { } accent) (ink, plate) = (accent, "SubtleBgBrush");
        SetResourceReference(InkProperty, ink);
        SetResourceReference(PlateProperty, plate);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(Kind)) return;
        var ink = (Brush?)GetValue(InkProperty);
        var surface = (Brush?)GetValue(SurfaceProperty);
        dc.PushTransform(new ScaleTransform(ActualWidth / 24, ActualHeight / 24));
        var parts = Kind.Split('+');
        for (var part = 0; part < parts.Length; part++)
            foreach (var layer in Load(part == 0 ? parts[0] : "badge-" + parts[part]))
            {
                var fill = layer.Role switch
                {
                    "solid" => ink,
                    "facet" => Fold,
                    "plate" => (Brush?)GetValue(PlateProperty),
                    "gap" or "cut" => surface,
                    _ => null,
                };
                var stroke = layer.Role switch { "line" => ink, "mark" => surface, _ => null };
                var pen = stroke is null ? null : new Pen(stroke, layer.Width)
                {
                    StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
                };
                // Com selo, o desenho do assunto recua para o canto superior esquerdo e continua legível.
                var inset = part == 0 && parts.Length > 1 && layer.Role == "line";
                if (inset) dc.PushTransform(SubjectInset);
                dc.DrawGeometry(fill, pen, layer.Shape);
                if (inset) dc.Pop();
            }
        dc.Pop();
    }

    // Decorativo para o leitor de tela: o estado sempre vem escrito ao lado.
    protected override AutomationPeer? OnCreateAutomationPeer() => null;

    internal static Layer[] Load(string name) => Cache.GetOrAdd(name, static key =>
    {
        using var stream = typeof(WcSymbol).Assembly.GetManifestResourceStream($"WinCoreManager.Symbols.{key}.svg")
            ?? throw new InvalidOperationException($"Unknown symbol '{key}'.");
        return XDocument.Load(stream).Root!.Elements().Select(element =>
        {
            var shape = Geometry.Parse((string)element.Attribute("d")!);
            shape.Freeze();
            return new Layer((string)element.Attribute("class")!, shape,
                double.Parse((string?)element.Attribute("stroke-width") ?? "0", CultureInfo.InvariantCulture));
        }).ToArray();
    });

    internal sealed record Layer(string Role, Geometry Shape, double Width);

    private static DependencyProperty Paint(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(WcSymbol), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static T Frozen<T>(T value) where T : Freezable
    {
        value.Freeze();
        return value;
    }
}
