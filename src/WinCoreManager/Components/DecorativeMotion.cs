using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WinCoreManager.Helpers;
using WinCoreManager.ViewModels;
using Path = System.Windows.Shapes.Path;

namespace WinCoreManager.Components;

internal static class VisualArt
{
    public static readonly Lazy<BitmapSource> Logo = new(() => Load("logo.png", 256));
    public static readonly Lazy<BitmapSource> LogoPlate = new(() => Load("Visual/logo-plate.png", 256));
    public static readonly Lazy<BitmapSource> LogoCore = new(() => Load("Visual/logo-core.png", 256));
    public static readonly Lazy<BitmapSource> Gear = new(() => Load("Visual/gear.png"));
    public static readonly Lazy<BitmapSource> UpdatesArrows = new(() => Load("Visual/updates-arrows.png"));

    public static Image Create(BitmapSource source)
    {
        var image = new Image { Source = source, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    private static BitmapSource Load(string path, int decodeWidth = 0)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri($"pack://application:,,,/WinCoreManager;component/Assets/{path}");
        bitmap.DecodePixelWidth = decodeWidth;
        bitmap.EndInit();
        bitmap.Freeze(); // Recurso local imutável, compartilhado inclusive com o dispatcher da Splash.
        return bitmap;
    }
}

/// <summary>Logo da Splash em camadas: escudo e W estáticos, engrenagem 3D girando, disco e chave originais por cima.</summary>
public sealed class AnimatedLogo : Grid
{
    // Posição da engrenagem no logo original de 512 px.
    private const double CenterX = 254.75 / 512, CenterY = 374.3 / 512, Side = 2 * 1.02 * 65 / 512;

    private readonly MotionGate _gate;
    private readonly MotionLoop _loop = new();
    private RotateTransform? _spin, _maskSpin;
    private bool? _layers;

    public AnimatedLogo()
    {
        _gate = new MotionGate(this, Sync);
        Loaded += (_, _) => Build();
    }

    internal MotionLoopState LoopState => _loop.State;

    private void Build()
    {
        var rich = _gate.Rich;
        var size = Math.Min(Width, Height);
        if (!double.IsFinite(size) || size <= 0 || _layers == rich) return;
        _loop.Stop();
        _layers = rich;
        Children.Clear();
        _spin = _maskSpin = null;
        if (!rich)
        {
            Children.Add(VisualArt.Create(VisualArt.Logo.Value));
            return;
        }
        Children.Add(VisualArt.Create(VisualArt.LogoPlate.Value));
        var gear = VisualArt.Create(VisualArt.Gear.Value);
        _spin = new RotateTransform();
        _maskSpin = new RotateTransform { CenterX = .5, CenterY = .5 };
        gear.RenderTransformOrigin = new Point(.5, .5);
        gear.RenderTransform = _spin;
        var tint = new Rectangle
        {
            Fill = new LinearGradientBrush(Color.FromArgb(0, 0x4F, 0xAE, 0xFF), Color.FromArgb(0x8C, 0x4F, 0xAE, 0xFF), 90),
            OpacityMask = new ImageBrush(gear.Source) { RelativeTransform = _maskSpin },
            IsHitTestVisible = false,
        };
        var canvas = new Canvas();
        foreach (var element in new FrameworkElement[] { gear, tint })
        {
            element.Width = element.Height = Side * size;
            Canvas.SetLeft(element, (CenterX - Side / 2) * size);
            Canvas.SetTop(element, (CenterY - Side / 2) * size);
            canvas.Children.Add(element);
        }
        Children.Add(canvas);
        Children.Add(VisualArt.Create(VisualArt.LogoCore.Value));
        Sync();
    }

    private void Sync()
    {
        if (IsLoaded && _layers != _gate.Rich) { Build(); return; }
        if (_spin is null || !_gate.Eligible) _loop.Stop();
        else if (!_gate.Allowed) _loop.Pause();
        else _loop.Run(() =>
        {
            var turn = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(9)) { RepeatBehavior = RepeatBehavior.Forever };
            return [(_spin, RotateTransform.AngleProperty, turn), (_maskSpin!, RotateTransform.AngleProperty, turn)];
        });
    }
}

/// <summary>Camadas atmosféricas sobre <c>Assets/Nebula/banner.png</c>, em coordenadas da arte (1133 x 240).</summary>
// Border por fora: um Viewbox sem filho deixa um nulo na árvore visual.
public sealed class BannerFx : Border
{
    private readonly MotionGate _gate;
    private readonly MotionLoop _loop = new();
    private Func<(IAnimatable, DependencyProperty, AnimationTimeline)[]>? _build;

    public BannerFx()
    {
        IsHitTestVisible = false;
        _gate = new MotionGate(this, Sync);
    }

    internal MotionLoopState LoopState => _loop.State;

    private void Sync()
    {
        if (!_gate.Eligible)
        {
            // Sem efeitos: nada além da arte original, e nenhuma árvore visual mantida.
            _loop.Stop();
            Child = null;
            _build = null;
            return;
        }
        // Opacidade 0 até o primeiro quadro animado: carregar com a janela inativa mostra só a arte.
        if (Child is null) Child = new Viewbox { Child = CreateLayers(), Opacity = 0 };
        if (_gate.Allowed) { Child.Opacity = 1; _loop.Run(_build!); }
        else _loop.Pause();
    }

    private Canvas CreateLayers()
    {
        var canvas = new Canvas { Width = 1133, Height = 240, ClipToBounds = true };
        var parts = new List<(IAnimatable, DependencyProperty, AnimationTimeline)>();

        var drift = new TranslateTransform();
        var fog = new Ellipse
        {
            Width = 460, Height = 130, Opacity = .16, RenderTransform = drift,
            Fill = new RadialGradientBrush(Color.FromRgb(0xBF, 0xEF, 0xFF), Color.FromArgb(0, 0xBF, 0xEF, 0xFF)),
        };
        Canvas.SetLeft(fog, 500);
        Canvas.SetTop(fog, 28);
        canvas.Children.Add(fog);
        parts.Add((drift, TranslateTransform.XProperty, new DoubleAnimation(-42, 42, TimeSpan.FromSeconds(7.5))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        }));

        Stream("M 330,176 C 470,128 600,204 740,160 S 900,136 1010,156", Color.FromRgb(0x38, 0xE0, 0xFF), 2.4, 11, 0);
        Stream("M 420,128 C 540,92 660,150 780,116 S 930,92 1060,110", Color.FromRgb(0x4A, 0xA3, 0xFF), 1.8, 13, 4);
        Stream("M 390,202 C 560,176 690,224 830,194 S 980,178 1070,190", Color.FromRgb(0x8B, 0xEF, 0xFF), 1.5, 15, 8);

        var orbit = new EllipseGeometry(new Point(953, 114), 150, 65) { Transform = new RotateTransform(-14, 953, 114) };
        var path = orbit.GetFlattenedPathGeometry();
        path.Freeze();
        var follow = new MatrixTransform();
        var glint = new Grid { Width = 120, Height = 22, RenderTransform = follow };
        glint.Children.Add(new Ellipse
        {
            Width = 120, Height = 12, Margin = new Thickness(-60, -6, 60, 6),
            Fill = new RadialGradientBrush(Color.FromArgb(0xE6, 0xCF, 0xF6, 0xFF), Color.FromArgb(0, 0x38, 0xC8, 0xFF)),
        });
        canvas.Children.Add(glint);
        parts.Add((follow, MatrixTransform.MatrixProperty, new MatrixAnimationUsingPath
        {
            PathGeometry = path, DoesRotateWithTangent = true, Duration = TimeSpan.FromSeconds(12), RepeatBehavior = RepeatBehavior.Forever,
        }));
        // Some ao passar por trás do escudo (metade superior da órbita).
        var depth = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(12), RepeatBehavior = RepeatBehavior.Forever };
        foreach (var (at, value) in new[] { (0d, .55), (.12, .8), (.25, .85), (.42, .7), (.55, .3), (.68, .06), (.82, .06), (.92, .3), (1d, .55) })
            depth.KeyFrames.Add(new LinearDoubleKeyFrame(value, KeyTime.FromPercent(at)));
        parts.Add((glint, UIElement.OpacityProperty, depth));

        var sweep = new TranslateTransform(-1.2, 0);
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 896,81 913,81 928,111 945,91 958,91 974,111 987,81 1006,81 981,136 965,136 951,111 937,136 921,136 Z"),
            Fill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(1, .35), RelativeTransform = sweep,
                GradientStops = { new(Colors.Transparent, .32), new(Color.FromArgb(0x78, 0xFF, 0xFF, 0xFF), .5), new(Colors.Transparent, .68) },
            },
        });
        var glide = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(14), RepeatBehavior = RepeatBehavior.Forever };
        glide.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1.2, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        glide.KeyFrames.Add(new LinearDoubleKeyFrame(-1.2, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2))));
        glide.KeyFrames.Add(new EasingDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(5.4)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        glide.KeyFrames.Add(new LinearDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(14))));
        parts.Add((sweep, TranslateTransform.XProperty, glide));

        // Lufadas de vento que cruzam o escudo pela frente, uma depois da outra, com respiro entre os ciclos.
        Gust("M 735,100 C 820,42 905,128 975,92 S 1070,34 1120,58", Color.FromRgb(0xBF, 0xF3, 0xFF), 0);
        Gust("M 715,158 C 805,98 895,184 965,146 S 1060,72 1115,98", Color.FromRgb(0x6F, 0xE4, 0xFF), 2.3);
        Gust("M 750,206 C 840,152 925,226 995,188 S 1080,128 1122,148", Color.FromRgb(0x9C, 0xD4, 0xFF), 4.6);

        _build = () => [.. parts];
        return canvas;

        void Gust(string data, Color color, double start)
        {
            var shift = new TranslateTransform(-1, 0);
            var geometry = Geometry.Parse(data);
            geometry.Freeze();
            // Halo largo e fraco por baixo, fio claro por cima; os dois andam com o mesmo deslocamento.
            foreach (var (thickness, alpha) in new[] { (13d, (byte)0x3A), (3.4, (byte)0xC8) })
            {
                var clear = Color.FromArgb(0, color.R, color.G, color.B);
                canvas.Children.Add(new Path
                {
                    Data = geometry, StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    Stroke = new LinearGradientBrush
                    {
                        StartPoint = new Point(0, .5), EndPoint = new Point(1, .5), RelativeTransform = shift,
                        GradientStops = { new(clear, .12), new(Color.FromArgb(alpha, color.R, color.G, color.B), .5), new(clear, .88) },
                    },
                });
            }
            var pass = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(9), RepeatBehavior = RepeatBehavior.Forever };
            pass.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            pass.KeyFrames.Add(new LinearDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(start))));
            pass.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(start + 3.8)), new SineEase { EasingMode = EasingMode.EaseInOut }));
            pass.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(9))));
            parts.Add((shift, TranslateTransform.XProperty, pass));
        }

        void Stream(string data, Color color, double thickness, double seconds, double phase)
        {
            var shift = new TranslateTransform(-1, 0);
            var clear = Color.FromArgb(0, color.R, color.G, color.B);
            canvas.Children.Add(new Path
            {
                Data = Geometry.Parse(data), StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Stroke = new LinearGradientBrush
                {
                    StartPoint = new Point(0, .5), EndPoint = new Point(1, .5), RelativeTransform = shift,
                    GradientStops = { new(clear, .15), new(Color.FromArgb(0xA0, color.R, color.G, color.B), .5), new(clear, .85) },
                },
            });
            parts.Add((shift, TranslateTransform.XProperty, new DoubleAnimation(-.9, .9, TimeSpan.FromSeconds(seconds))
            {
                RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(-phase),
            }));
        }
    }
}

/// <summary>Setas de Atualizações: uma imagem 3D girada pelo WPF conforme a operação real.</summary>
public sealed class UpdatesSpinner : Grid
{
    public static readonly DependencyProperty ActivityProperty = DependencyProperty.Register(nameof(Activity), typeof(UpdatesIconActivity),
        typeof(UpdatesSpinner), new PropertyMetadata(UpdatesIconActivity.Idle,
            static (d, e) => ((UpdatesSpinner)d).OnActivityChanged((UpdatesIconActivity)e.NewValue)));
    public static readonly DependencyProperty ShowStaticActivityProperty = DependencyProperty.Register(nameof(ShowStaticActivity), typeof(bool),
        typeof(UpdatesSpinner), new PropertyMetadata(false, static (d, _) => ((UpdatesSpinner)d).UpdateActivityMarker()));

    private readonly MotionGate _gate;
    private readonly MotionLoop _loop = new();
    private readonly RotateTransform _spin = new();
    private readonly Image _image = new() { IsHitTestVisible = false, RenderTransformOrigin = new Point(.5, .5) };
    private readonly Ellipse _activityMarker = new()
    {
        Width = 7,
        Height = 7,
        StrokeThickness = 1,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, 1, 1, 0),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };
    private bool? _rich;

    public UpdatesSpinner()
    {
        _image.RenderTransform = _spin;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        _activityMarker.SetResourceReference(Shape.FillProperty, "AccentTextBrush");
        _activityMarker.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
        Children.Add(_image);
        Children.Add(_activityMarker);
        _gate = new MotionGate(this, Sync);
        Loaded += (_, _) => Sync();
    }

    public UpdatesIconActivity Activity { get => (UpdatesIconActivity)GetValue(ActivityProperty); set => SetValue(ActivityProperty, value); }
    public bool ShowStaticActivity { get => (bool)GetValue(ShowStaticActivityProperty); set => SetValue(ShowStaticActivityProperty, value); }

    internal MotionLoopState LoopState => _loop.State;
    internal bool ActivityMarkerVisible => _activityMarker.Visibility == Visibility.Visible;

    private bool Spinning => Activity is UpdatesIconActivity.Checking or UpdatesIconActivity.Working;

    private void Sync()
    {
        if (_rich != _gate.Rich)
        {
            _rich = _gate.Rich;
            if (_gate.Rich) _image.Source = VisualArt.UpdatesArrows.Value;
            else _image.SetResourceReference(Image.SourceProperty, "Art.updates");
        }
        if (!_gate.Eligible)
        {
            _loop.Stop();
            Rest(0);
        }
        else if (!_gate.Allowed)
        {
            _loop.Pause();
            if (!Spinning) Rest(0);
        }
        else if (Spinning) _loop.Run(Turn);
        UpdateActivityMarker();
    }

    private void OnActivityChanged(UpdatesIconActivity activity)
    {
        var angle = _spin.Angle % 360;
        _loop.Stop();
        Rest(angle);
        if (!_gate.Allowed)
        {
            Rest(0);
            UpdateActivityMarker();
            return;
        }
        switch (activity)
        {
            case UpdatesIconActivity.Checking or UpdatesIconActivity.Working:
                _loop.Run(Turn);
                break;
            case UpdatesIconActivity.Completed:
                Settle(Math.Ceiling((angle + 90) / 180) * 180, TimeSpan.FromMilliseconds(950), new CubicEase { EasingMode = EasingMode.EaseOut });
                break;
            case UpdatesIconActivity.Stopped:
                Settle(angle + 14, TimeSpan.FromMilliseconds(220), new QuadraticEase { EasingMode = EasingMode.EaseOut });
                break;
            default:
                Rest(0);
                break;
        }
        UpdateActivityMarker();
    }

    private void UpdateActivityMarker() =>
        _activityMarker.Visibility = ShowStaticActivity && Spinning && !_gate.Allowed ? Visibility.Visible : Visibility.Collapsed;

    private void Rest(double angle)
    {
        _spin.BeginAnimation(RotateTransform.AngleProperty, null);
        _spin.Angle = angle;
    }

    private void Settle(double target, TimeSpan duration, IEasingFunction easing)
    {
        var from = _spin.Angle;
        _spin.Angle = target;
        var animation = new DoubleAnimation(from, target, duration) { EasingFunction = easing, FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(animation, 30);
        _spin.BeginAnimation(RotateTransform.AngleProperty, animation);
    }

    private (IAnimatable, DependencyProperty, AnimationTimeline)[] Turn()
    {
        var from = _spin.Angle;
        var seconds = Activity == UpdatesIconActivity.Checking ? 2.6 : 1.7;
        return [(_spin, RotateTransform.AngleProperty, new DoubleAnimation(from, from + 360, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever })];
    }
}

/// <summary>Glifo vinculável de uma linha em execução na tabela de Atualizações.</summary>
public sealed class UpdateStatusGlyph : TextBlock
{
    public static readonly DependencyProperty IsRunningProperty = DependencyProperty.Register(
        nameof(IsRunning), typeof(bool), typeof(UpdateStatusGlyph), new PropertyMetadata(false,
            static (target, _) => ((UpdateStatusGlyph)target).Sync()));

    private readonly MotionGate _gate;
    private readonly MotionLoop _loop = new();
    private readonly RotateTransform _spin = new();

    public UpdateStatusGlyph()
    {
        RenderTransformOrigin = new Point(.5, .5);
        RenderTransform = _spin;
        _gate = new MotionGate(this, Sync);
    }

    public bool IsRunning { get => (bool)GetValue(IsRunningProperty); set => SetValue(IsRunningProperty, value); }

    internal MotionLoopState LoopState => _loop.State;

    private void Sync()
    {
        if (!IsRunning || !_gate.Eligible) _loop.Stop();
        else if (!_gate.Allowed) _loop.Pause();
        else _loop.Run(() => [(_spin, RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.2)) { RepeatBehavior = RepeatBehavior.Forever })]);
    }
}
