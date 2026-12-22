using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Helpers;

/// <summary>
/// Medidor segmentado desenhado num único elemento. Temas com arte usam as células do Sculta; os demais, os pincéis
/// do tema. A transição roda só quando o valor muda e as regras de animação permitem.
/// </summary>
public sealed class SegmentBar : FrameworkElement
{
    private const double CellWidth = 7, Gap = 3;

    private static DependencyProperty Draw<T>(string name, T fallback = default!) => DependencyProperty.Register(name, typeof(T),
        typeof(SegmentBar), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ReadingProperty = DependencyProperty.Register(nameof(Reading), typeof(HardwareReading),
        typeof(SegmentBar), new PropertyMetadata(null, static (target, _) => ((SegmentBar)target).Apply()));
    private static readonly DependencyProperty ShownProperty = Draw<double>("Shown");
    private static readonly DependencyProperty LitImageProperty = Draw<ImageSource?>("LitImage");
    private static readonly DependencyProperty OffImageProperty = Draw<ImageSource?>("OffImage");
    private static readonly DependencyProperty LitBrushProperty = Draw<Brush?>("LitBrush");
    private static readonly DependencyProperty OffBrushProperty = Draw<Brush?>("OffBrush");
    private int _cells;
    private string _tone = "";

    public SegmentBar() => Visibility = Visibility.Collapsed;

    /// <summary>
    /// Uso em % ocupa a largura toda; temperatura classificada acende uma das quatro faixas do próprio sensor, sem
    /// escala inventada. As demais leituras não têm medidor.
    /// </summary>
    public HardwareReading? Reading { get => (HardwareReading?)GetValue(ReadingProperty); set => SetValue(ReadingProperty, value); }

    /// <summary>Preenchimento de 0 a 100.</summary>
    internal double Value { get; private set; }

    private void Apply()
    {
        var percent = Reading?.Percentage;
        var level = percent is null ? Reading?.ThermalState?.Level ?? ThermalLevel.Unknown : ThermalLevel.Unknown;
        if (percent is null && level == ThermalLevel.Unknown)
        {
            Visibility = Visibility.Collapsed;
            return;
        }
        var tone = level switch { ThermalLevel.Elevated => "warn", ThermalLevel.Critical => "crit", _ => "lit" };
        if (tone != _tone)
        {
            _tone = tone;
            SetResourceReference(LitImageProperty, "SensorSegment." + tone);
            SetResourceReference(OffImageProperty, "SensorSegment.off");
            SetResourceReference(LitBrushProperty, tone switch { "warn" => "WarningBrush", "crit" => "DangerBrush", _ => "ProgressFillBrush" });
            SetResourceReference(OffBrushProperty, "ProgressTrackBrush");
        }
        _cells = percent is null ? 4 : 0;
        Height = percent is null ? 8 : 14;
        Visibility = Visibility.Visible;
        MoveTo(percent ?? (int)level * 25);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>Para o leitor de tela continua sendo um medidor de 0 a 100, como a barra de progresso que substitui.</summary>
    private sealed class Peer(SegmentBar owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;
        protected override string GetClassNameCore() => nameof(SegmentBar);
        public override object? GetPattern(PatternInterface pattern) =>
            pattern == PatternInterface.RangeValue && ((SegmentBar)Owner).Reading?.Percentage is not null ? this : base.GetPattern(pattern);
        public double Value => ((SegmentBar)Owner).Value;
        public double Minimum => 0;
        public double Maximum => 100;
        public double SmallChange => 0;
        public double LargeChange => 0;
        public bool IsReadOnly => true;
        public void SetValue(double value) => throw new InvalidOperationException();
    }

    private void MoveTo(double value)
    {
        var target = Value = double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 0;
        var from = (double)GetValue(ShownProperty);
        SetValue(ShownProperty, target);
        if (from == target) return;
        // Sem relógio pendente: a animação termina em FillBehavior.Stop sobre o valor final já gravado.
        // Temas estáticos (sem as células do Sculta) não animam.
        if (GetValue(LitImageProperty) is null || !IsLoaded || !IsVisible || Motion.GetSuspended(this) || !Motion.SystemAllows() ||
            Window.GetWindow(this) is not { } window || window.WindowState == WindowState.Minimized ||
            !Motion.IsWindowActive(window))
        {
            BeginAnimation(ShownProperty, null);
            return;
        }
        var animation = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(250))
        {
            EasingFunction = new QuadraticEase(), FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, 30);
        BeginAnimation(ShownProperty, animation);
    }

    protected override void OnRender(DrawingContext context)
    {
        var (width, height) = (ActualWidth, ActualHeight);
        if (width <= 0 || height <= 0) return;
        var (lit, off) = ((ImageSource?)GetValue(LitImageProperty), (ImageSource?)GetValue(OffImageProperty));
        var (litBrush, offBrush) = ((Brush?)GetValue(LitBrushProperty), (Brush?)GetValue(OffBrushProperty));
        var cells = _cells > 0 ? _cells : Math.Max(1, (int)((width + Gap) / (CellWidth + Gap)));
        var cell = Math.Max(1, (width - Gap * (cells - 1)) / cells);
        var filled = (double)GetValue(ShownProperty) / 100 * cells;
        for (var i = 0; i < cells; i++)
        {
            var area = new Rect(i * (cell + Gap), 0, cell, height);
            Paint(context, off, offBrush, area);
            var share = Math.Clamp(filled - i, 0, 1);
            if (share <= 0) continue;
            context.PushOpacity(share);
            Paint(context, lit, litBrush, area);
            context.Pop();
        }
    }

    private static void Paint(DrawingContext context, ImageSource? image, Brush? brush, Rect area)
    {
        if (image is not null) context.DrawImage(image, area);
        else context.DrawRoundedRectangle(brush, null, area, 1.5, 1.5);
    }
}

/// <summary>Arte por tema a partir de uma chave vinda dos dados; acompanha a troca de tema.</summary>
public static class ThemeArt
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached("Key", typeof(string),
        typeof(ThemeArt), new PropertyMetadata(null, static (target, e) => Show((Image)target, e.NewValue as string)));
    public static string? GetKey(DependencyObject target) => (string?)target.GetValue(KeyProperty);
    public static void SetKey(DependencyObject target, string? value) => target.SetValue(KeyProperty, value);

    /// <summary>Unidade da leitura: só temperatura, rotação e potência têm modelo no ladrilho.</summary>
    public static readonly DependencyProperty UnitProperty = DependencyProperty.RegisterAttached("Unit", typeof(string),
        typeof(ThemeArt), new PropertyMetadata(null, static (target, _) => ForUnit(target)));
    public static string? GetUnit(DependencyObject target) => (string?)target.GetValue(UnitProperty);
    public static void SetUnit(DependencyObject target, string? value) => target.SetValue(UnitProperty, value);

    /// <summary>Herdada: listas compactas (núcleos) dispensam o modelo.</summary>
    public static readonly DependencyProperty CompactProperty = DependencyProperty.RegisterAttached("Compact", typeof(bool),
        typeof(ThemeArt), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, static (target, _) => ForUnit(target)));
    public static bool GetCompact(DependencyObject target) => (bool)target.GetValue(CompactProperty);
    public static void SetCompact(DependencyObject target, bool value) => target.SetValue(CompactProperty, value);

    private static void ForUnit(DependencyObject target)
    {
        if (target is not Image image || GetUnit(image) is not { } unit) return;
        Show(image, GetCompact(image) ? null : unit switch
        {
            "°C" => "SensorArt.thermo", "RPM" => "SensorArt.fan", "W" => "SensorArt.power", _ => null
        });
    }

    private static void Show(Image image, string? key)
    {
        if (key is null) image.ClearValue(Image.SourceProperty);
        else image.SetResourceReference(Image.SourceProperty, key);
    }
}

/// <summary>
/// Separa o valor da unidade, para a unidade aparecer menor. Estados sem número ficam inteiros. Dois textos simples:
/// trechos (Inlines) num só bloco custavam ~30 ms a mais por abertura da página.
/// </summary>
public static class ReadingValue
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string),
        typeof(ReadingValue), new PropertyMetadata(null, static (target, e) =>
        {
            var (number, unit) = Split(e.NewValue as string ?? "");
            ((TextBlock)target).Text = number;
            target.SetValue(UnitProperty, unit);
        }));
    public static string? GetText(DependencyObject target) => (string?)target.GetValue(TextProperty);
    public static void SetText(DependencyObject target, string? value) => target.SetValue(TextProperty, value);

    public static readonly DependencyProperty UnitProperty = DependencyProperty.RegisterAttached("Unit", typeof(string),
        typeof(ReadingValue), new PropertyMetadata(""));
    public static string GetUnit(DependencyObject target) => (string)target.GetValue(UnitProperty);
    public static void SetUnit(DependencyObject target, string value) => target.SetValue(UnitProperty, value);

    internal static (string Number, string Unit) Split(string text)
    {
        var space = text.LastIndexOf(' ');
        return space > 0 && char.IsDigit(text[0]) && text.Length - space <= 6 && !char.IsDigit(text[space + 1])
            ? (text[..space], text[(space + 1)..]) : (text, "");
    }
}
