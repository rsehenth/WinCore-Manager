using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WinCoreManager.Helpers;

namespace WinCoreManager.Components;

/// <summary>
/// Medidor com aro pré-renderizado, segmentos vetoriais e ponteiro orbital, usado no Painel e na pontuação do Benchmark.
/// A cor é sempre <see cref="Stroke"/>; a cápsula inferior tem cor de texto própria. Em Alto Contraste é desenhado plano.
/// </summary>
public sealed class TechGauge : Grid
{
    public static readonly DependencyProperty ValueProperty = Register(nameof(Value), double.NaN, OnReadingChanged);
    public static readonly DependencyProperty MaximumProperty = Register(nameof(Maximum), 100d, OnReadingChanged);
    public static readonly DependencyProperty HasReadingProperty = Register(nameof(HasReading), true, OnReadingChanged);
    public static readonly DependencyProperty StrokeProperty = Register<Brush?>(nameof(Stroke), null, OnLookChanged);
    public static readonly DependencyProperty ReferenceProperty = Register(nameof(Reference), 0d, OnLookChanged);
    public static readonly DependencyProperty HollowProperty = Register(nameof(Hollow), false, OnLookChanged);
    public static readonly DependencyProperty TextProperty = Register(nameof(Text), "", OnTextChanged);
    public static readonly DependencyProperty LabelProperty = Register(nameof(Label), "", OnTextChanged);
    public static readonly DependencyProperty CapsuleTextProperty = Register(nameof(CapsuleText), "", OnTextChanged);
    public static readonly DependencyProperty CapsuleForegroundProperty = Register<Brush?>(nameof(CapsuleForeground), null, OnTextChanged);

    private static readonly DependencyProperty ShownProperty = Register("Shown", 0d, static (d, _) => ((TechGauge)d).OnShownChanged());
    private static readonly DependencyProperty FaceProperty = Register<Brush?>("Face", null, OnLookChanged);
    private static readonly DependencyProperty TrackProperty = Register<Brush?>("Track", null, OnLookChanged);
    private static readonly DependencyProperty InkProperty = Register<Brush?>("Ink", null, OnLookChanged);
    private static readonly DependencyProperty RichProperty = Register("Rich", true, OnLookChanged);

    private readonly MotionGate _gate;
    private readonly Dial _dial;
    private readonly Image _bezel = Art();
    private readonly Image _needle = Art();
    private readonly RotateTransform _rotation = new(135);
    private readonly TextBlock _value = new() { FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _label = new() { HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _center = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _capsuleText = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private AnimationClock? _clock;

    public TechGauge()
    {
        _bezel.SetResourceReference(Image.SourceProperty, "TechGaugeBezelImage");
        _needle.SetResourceReference(Image.SourceProperty, "TechGaugeNeedleImage");
        _needle.RenderTransformOrigin = new Point(.5, .5);
        _needle.RenderTransform = _rotation;
        _value.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        Typography.SetNumeralAlignment(_value, FontNumeralAlignment.Tabular);
        Typography.SetNumeralAlignment(_capsuleText, FontNumeralAlignment.Tabular);
        _center.Children.Add(_value);
        _center.Children.Add(_label);
        CapsuleElement = new Border
        {
            Child = _capsuleText, BorderThickness = new Thickness(1.25), Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        };
        CapsuleElement.SetResourceReference(Border.BackgroundProperty, "InsetBgBrush");
        _dial = new Dial(this);
        SetResourceReference(FaceProperty, "TechGaugeFaceBrush");
        SetResourceReference(TrackProperty, "ProgressTrackBrush");
        SetResourceReference(InkProperty, "TextPrimaryBrush");
        SetResourceReference(RichProperty, "RichVisuals");
        Children.Add(_bezel);
        Children.Add(_dial);
        Children.Add(_needle);
        Children.Add(_center);
        Children.Add(CapsuleElement);
        _gate = new MotionGate(this, () => { if (!_gate!.Allowed) Snap(); });
        SizeChanged += (_, e) => Scale(Math.Min(e.NewSize.Width, e.NewSize.Height));
        Update(animate: false);
        UpdateLook();
    }

    /// <summary>NaN = sem leitura: estado neutro, sem ponteiro.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public bool HasReading { get => (bool)GetValue(HasReadingProperty); set => SetValue(HasReadingProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    /// <summary>Posição (0..1 do arco) da pontuação de referência. 0 = sem marca.</summary>
    public double Reference { get => (double)GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }
    /// <summary>Segmentos vazados: pontuação estimada, para não se confundir com uma medida.</summary>
    public bool Hollow { get => (bool)GetValue(HollowProperty); set => SetValue(HollowProperty, value); }
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string CapsuleText { get => (string)GetValue(CapsuleTextProperty); set => SetValue(CapsuleTextProperty, value); }
    public Brush? CapsuleForeground { get => (Brush?)GetValue(CapsuleForegroundProperty); set => SetValue(CapsuleForegroundProperty, value); }

    internal Border CapsuleElement { get; }
    internal bool IsAnimating => _clock is not null;
    internal double ShownFraction => (double)GetValue(ShownProperty);

    private bool Reading => HasReading && double.IsFinite(Value);
    private double Target => Reading && Maximum > 0 ? Math.Clamp(Value / Maximum, 0, 1) : 0;

    private static DependencyProperty Register<T>(string name, T fallback, PropertyChangedCallback changed) =>
        DependencyProperty.Register(name, typeof(T), typeof(TechGauge), new PropertyMetadata(fallback, changed));

    private static Image Art()
    {
        var image = new Image { IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    private static void OnReadingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TechGauge)d).Update(animate: true);
    private static void OnLookChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TechGauge)d).UpdateLook();
    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TechGauge)d).UpdateText();

    private void Update(bool animate)
    {
        var from = ShownFraction;
        var target = Target;
        // O valor-base é sempre o real; a animação só o alcança e solta o relógio ao terminar (FillBehavior.Stop).
        Snap();
        SetValue(ShownProperty, target);
        if (animate && _gate.Allowed && Reading && Math.Abs(from - target) > .0005)
        {
            var move = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(700))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            };
            Timeline.SetDesiredFrameRate(move, 30);
            _clock = move.CreateClock();
            _clock.Completed += OnMotionCompleted;
            ApplyAnimationClock(ShownProperty, _clock);
        }
        _needle.Visibility = Reading && (bool)GetValue(RichProperty) ? Visibility.Visible : Visibility.Hidden;
        _dial.InvalidateVisual();
    }

    private void OnMotionCompleted(object? sender, EventArgs e) => Snap();

    private void Snap()
    {
        if (_clock is not { } clock) return;
        _clock = null;
        clock.Completed -= OnMotionCompleted;
        ApplyAnimationClock(ShownProperty, null);
        clock.Controller!.Remove();
    }

    private void OnShownChanged()
    {
        _rotation.Angle = 135 + 270 * ShownFraction;
        _dial.InvalidateVisual();
    }

    private void UpdateText()
    {
        _value.Text = Text;
        _label.Text = Label;
        _capsuleText.Text = CapsuleText;
        if (CapsuleForeground is { } brush) _capsuleText.Foreground = brush;
        else _capsuleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        CapsuleElement.Visibility = string.IsNullOrEmpty(CapsuleText) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateLook()
    {
        var rich = (bool)GetValue(RichProperty);
        _bezel.Visibility = rich ? Visibility.Visible : Visibility.Hidden;
        _needle.Visibility = Reading && rich ? Visibility.Visible : Visibility.Hidden;
        CapsuleElement.BorderBrush = Stroke;
        _dial.Invalidate();
    }

    private void Scale(double size)
    {
        if (size <= 0) return;
        _value.FontSize = size * (Maximum <= 1 ? .2 : .19);
        _label.FontSize = _capsuleText.FontSize = Math.Max(10.5, size * .082);
        _label.MaxWidth = size * .56;
        _center.Margin = new Thickness(0, -size * .06, 0, 0);
        CapsuleElement.CornerRadius = new CornerRadius(size);
        CapsuleElement.Padding = new Thickness(size * .055, 0, size * .055, 1);
        CapsuleElement.Height = Math.Max(19, size * .145);
        CapsuleElement.Margin = new Thickness(0, 0, 0, size * .115);
    }

    private sealed class Dial(TechGauge owner) : FrameworkElement
    {
        private const int Count = 30;
        private readonly Geometry[] _segments = new Geometry[Count];
        private readonly Geometry?[] _fills = new Geometry[Count + 1];
        private Size _size;
        private Pen? _outline, _hollow, _mark, _pointer, _rim;

        public void Invalidate()
        {
            _outline = _hollow = _mark = _pointer = _rim = null;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var r = Math.Min(ActualWidth, ActualHeight) / 2;
            if (r <= 0) return;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            if (_size != RenderSize)
            {
                _size = RenderSize;
                Array.Clear(_fills);
                for (var i = 0; i < Count; i++) _segments[i] = BuildSegments(i, 1);
            }

            // Pincéis do Alto Contraste têm cores dinâmicas e não congelam: nada aqui chama Freeze neles.
            var rich = (bool)owner.GetValue(RichProperty);
            var ink = (Brush?)owner.GetValue(InkProperty);
            var face = (Brush?)owner.GetValue(FaceProperty);
            var stroke = owner.Stroke;
            if (rich) dc.DrawEllipse(face, null, c, r * .89, r * .89);
            else dc.DrawEllipse(face, _rim ??= new Pen(ink, 1.5), c, r - 1, r - 1);

            var track = rich ? (Brush?)owner.GetValue(TrackProperty) : null;
            var outline = rich ? null : _outline ??= new Pen(ink, .75);
            var reading = owner.Reading;
            var shown = owner.ShownFraction;
            dc.DrawGeometry(track, outline, FullSegments(Count));
            if (reading && stroke is not null)
            {
                var filled = shown * Count;
                var complete = (int)filled;
                if (complete > 0) DrawFill(dc, FullSegments(complete), stroke, rich);

                var partial = filled - complete;
                if (complete < Count && partial > .01)
                {
                    dc.PushOpacity(partial);
                    DrawFill(dc, _segments[complete], stroke, rich);
                    dc.Pop();
                }
            }

            if (owner.Reference is > 0 and < 1)
            {
                var angle = 135 + 270 * owner.Reference;
                dc.DrawLine(_mark ??= new Pen(ink, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                    At(c, r * .655, angle), At(c, r * .875, angle));
            }
            if (!rich && reading)
            {
                var angle = 135 + 270 * shown;
                dc.DrawLine(_pointer ??= new Pen(ink, 2.5) { EndLineCap = PenLineCap.Triangle }, At(c, r * .59, angle), At(c, r * .96, angle));
            }
        }

        // Um caminho serializado por faixa evita remontar os dados de um GeometryGroup a cada quadro.
        private Geometry FullSegments(int count) => _fills[count] ??= BuildSegments(0, count);

        private void DrawFill(DrawingContext dc, Geometry geometry, Brush stroke, bool rich)
        {
            if (!owner.Hollow)
            {
                dc.DrawGeometry(stroke, null, geometry);
                return;
            }
            if (rich)
            {
                dc.PushOpacity(.28);
                dc.DrawGeometry(stroke, null, geometry);
                dc.Pop();
            }
            dc.DrawGeometry(null, _hollow ??= new Pen(stroke, 1.2), geometry);
        }

        private static Point At(Point c, double r, double degrees) =>
            new(c.X + r * Math.Cos(degrees * Math.PI / 180), c.Y + r * Math.Sin(degrees * Math.PI / 180));

        private Geometry BuildSegments(int first, int count)
        {
            var center = new Point(_size.Width / 2, _size.Height / 2);
            var radius = Math.Min(_size.Width, _size.Height) / 2;
            var inner = radius * .705;
            var outer = radius * .835;
            const double step = 270.0 / Count, gap = 2.6;
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                for (var i = first; i < first + count; i++)
                {
                    var from = 135 + i * step + gap / 2;
                    var to = 135 + (i + 1) * step - gap / 2;
                    path.BeginFigure(At(center, outer, from), true, true);
                    path.ArcTo(At(center, outer, to), new Size(outer, outer), 0, false, SweepDirection.Clockwise, true, false);
                    path.LineTo(At(center, inner, to), true, false);
                    path.ArcTo(At(center, inner, from), new Size(inner, inner), 0, false, SweepDirection.Counterclockwise, true, false);
                }
            }
            geometry.Freeze();
            return geometry;
        }
    }
}
