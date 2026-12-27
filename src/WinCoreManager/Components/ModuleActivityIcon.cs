using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using WinCoreManager.Helpers;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Components;

/// <summary>
/// Ícone 3D de um módulo, compartilhado pelo cabeçalho e pela sidebar. Os movimentos usam as regras do
/// <see cref="MotionGate"/> e o <see cref="MotionLoop"/>, sem timers próprios. Temas sem efeitos usam o ícone 2D.
/// </summary>
public sealed class ModuleActivityIcon : Grid
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(ModuleIcon),
        typeof(ModuleActivityIcon), new PropertyMetadata(ModuleIcon.Cleanup, static (d, _) => ((ModuleActivityIcon)d).Build()));

    public static readonly DependencyProperty ActivityProperty = DependencyProperty.Register(nameof(Activity), typeof(ModuleActivity),
        typeof(ModuleActivityIcon), new PropertyMetadata(ModuleActivity.Idle,
            static (d, e) => ((ModuleActivityIcon)d).OnActivityChanged((ModuleActivity)e.NewValue)));

    public static readonly DependencyProperty FitToBoundsProperty = DependencyProperty.Register(nameof(FitToBounds), typeof(bool),
        typeof(ModuleActivityIcon), new PropertyMetadata(false, static (d, _) => ((ModuleActivityIcon)d).UpdateFit()));

    private readonly MotionGate _gate;
    private readonly MotionLoop _loop = new();
    // Camadas de arte: só elas recebem o ajuste de tamanho; o marcador de espera fica na escala original.
    private readonly Grid _stage = new() { IsHitTestVisible = false, RenderTransformOrigin = new Point(.5, .5) };
    private readonly Ellipse _marker = new()
    {
        Width = 6, Height = 6, Margin = new Thickness(0, 0, 1, 1), HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };
    private bool? _rich;
    private ModuleIcon? _builtKind;
    private TranslateTransform? _slide, _lid, _tiles;
    private RotateTransform? _spin;
    private UIElement? _glint, _waves;

    public ModuleActivityIcon()
    {
        RenderTransformOrigin = new Point(.5, .5);
        _marker.SetResourceReference(Shape.FillProperty, "AccentTextBrush");
        _gate = new MotionGate(this, Sync);
        Children.Add(_stage);
        SizeChanged += (_, _) => UpdateFit();
        Loaded += (_, _) => Build();
    }

    public ModuleIcon Kind { get => (ModuleIcon)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    /// <summary>Somente a sidebar usa: ajusta a arte para a mesma área visual dos ícones 2D. O cabeçalho mantém o quadro original.</summary>
    public bool FitToBounds { get => (bool)GetValue(FitToBoundsProperty); set => SetValue(FitToBoundsProperty, value); }

    public ModuleActivity Activity { get => (ModuleActivity)GetValue(ActivityProperty); set => SetValue(ActivityProperty, value); }

    private bool Working => Activity == ModuleActivity.Working;

    internal MotionLoopState LoopState => _loop.State;

    private void Build()
    {
        var rich = _gate.Rich;
        if (_rich == rich && _builtKind == Kind) return;
        _loop.Stop();
        _rich = rich;
        _builtKind = Kind;
        _stage.Children.Clear();
        if (!Children.Contains(_stage)) Children.Add(_stage);
        if (!Children.Contains(_marker)) Children.Add(_marker);
        _slide = _lid = _tiles = null;
        _spin = null;
        _glint = _waves = null;
        if (!rich)
        {
            var still = new Image { IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(still, BitmapScalingMode.HighQuality);
            still.SetResourceReference(Image.SourceProperty, StaticArtKey(Kind));
            _stage.Children.Add(still);
        }
        else AddLayers();
        UpdateFit();
        Sync();
    }

    private void AddLayers()
    {
        switch (Kind)
        {
            case ModuleIcon.Cleanup:
                // Manga e corpo se movem juntos; o brilho das estrelas é uma camada própria.
                var eraser = new Grid { IsHitTestVisible = false, RenderTransform = _slide = new TranslateTransform() };
                eraser.Children.Add(Layer("ModuleArt.cleanup.body"));
                eraser.Children.Add(Layer("ModuleArt.cleanup.sleeve"));
                _stage.Children.Add(eraser);
                _stage.Children.Add(_glint = Layer("ModuleArt.cleanup.sparkles"));
                break;
            case ModuleIcon.Uninstaller:
                _stage.Children.Add(Layer("ModuleArt.uninstaller.bin"));
                _stage.Children.Add(Layer("ModuleArt.uninstaller.lid", _lid = new TranslateTransform()));
                break;
            case ModuleIcon.Maintenance:
                _stage.Children.Add(Layer("ModuleArt.maintenance.wrench", _spin = new RotateTransform()));
                break;
            case ModuleIcon.Benchmark:
                // Mostrador do medidor (mesma face do TechGauge) sob o aro 3D dedicado; o aro cobre a borda do disco.
                var face = new Ellipse { Margin = new Thickness(2), IsHitTestVisible = false };
                face.SetResourceReference(Shape.FillProperty, "TechGaugeFaceBrush");
                _stage.Children.Add(face);
                _stage.Children.Add(Layer("ModuleArt.benchmark.gauge"));
                _stage.Children.Add(Layer("ModuleArt.benchmark.needle", _spin = new RotateTransform()));
                break;
            case ModuleIcon.Network:
                _stage.Children.Add(Layer("ModuleArt.network.router"));
                _stage.Children.Add(_waves = Layer("ModuleArt.network.waves"));
                break;
            case ModuleIcon.AppCenter:
                _stage.Children.Add(Layer("ModuleArt.apps.window"));
                _stage.Children.Add(Layer("ModuleArt.apps.tiles", _tiles = new TranslateTransform()));
                break;
            case ModuleIcon.Disk:
                // O prato gira em torno do próprio centro; o LED de leitura pulsa por cima. O repouso é a mesma montagem parada.
                _stage.Children.Add(Layer("ModuleArt.disk.body"));
                _stage.Children.Add(Layer("ModuleArt.disk.platter", _spin = new RotateTransform()));
                _stage.Children.Add(_glint = Layer("ModuleArt.disk.led"));
                break;
            case ModuleIcon.Gaming:
                // The whole controller rocks while the sticks move and the face buttons blink.
                var pad = new Grid { IsHitTestVisible = false, RenderTransformOrigin = new Point(.5, .5), RenderTransform = _spin = new RotateTransform() };
                pad.Children.Add(Layer("ModuleArt.gaming.pad"));
                pad.Children.Add(Layer("ModuleArt.gaming.sticks", _slide = _tiles = new TranslateTransform())); // X and Y of one transform
                pad.Children.Add(_glint = Layer("ModuleArt.gaming.buttons"));
                _stage.Children.Add(pad);
                break;
            case ModuleIcon.FixMyPc:
                // The lens goes over the screen while there is something to examine.
                _stage.Children.Add(Layer("ModuleArt.fixmypc.screen"));
                _stage.Children.Add(Layer("ModuleArt.fixmypc.lens", _slide = _tiles = new TranslateTransform())); // X and Y of one transform
                break;
        }
    }

    // Centro e maior lado da união das camadas de cada módulo (medidos nos PNGs de Assets/Visual, em fração do quadro).
    // Benchmark usa o aro inteiro, que já ocupa o quadro.
    private static (double Cx, double Cy, double Span) ArtBounds(ModuleIcon kind) => kind switch
    {
        ModuleIcon.Cleanup => (.529, .547, .828),
        ModuleIcon.Uninstaller => (.500, .531, .740),
        ModuleIcon.Maintenance => (.357, .646, .656),
        ModuleIcon.Benchmark => (.500, .500, .960),
        ModuleIcon.Network => (.500, .393, .719),
        ModuleIcon.Disk => (.500, .581, .896),
        ModuleIcon.Gaming => (.500, .500, .938),
        ModuleIcon.FixMyPc => (.497, .497, .944),
        _ => (.500, .521, .865),
    };

    // Os ícones 2D ocupam cerca de 0,96 do quadro; a arte 3D fica perto desse valor, com folga para o movimento.
    private const double FitTarget = .92;

    private void UpdateFit()
    {
        if (!FitToBounds || _rich != true || ActualWidth <= 0 || ActualHeight <= 0)
        {
            _stage.RenderTransform = Transform.Identity;
            return;
        }
        var (cx, cy, span) = ArtBounds(Kind);
        var scale = FitTarget / span;
        _stage.RenderTransform = new TransformGroup
        {
            Children = { new ScaleTransform(scale, scale), new TranslateTransform(-(cx - .5) * ActualWidth * scale, -(cy - .5) * ActualHeight * scale) },
        };
    }

    private static Image Layer(string key, Transform? transform = null)
    {
        var image = new Image { IsHitTestVisible = false, RenderTransformOrigin = new Point(.5, .5), RenderTransform = transform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        image.SetResourceReference(Image.SourceProperty, key);
        return image;
    }

    private static string StaticArtKey(ModuleIcon kind) => kind switch
    {
        ModuleIcon.Cleanup => "Art.cleanup",
        ModuleIcon.Uninstaller => "Art.uninstaller",
        ModuleIcon.Maintenance => "Art.maintenance",
        ModuleIcon.Benchmark => "Art.performance_settings",
        ModuleIcon.Network => "Art.network",
        ModuleIcon.Disk => "Art.storage",
        ModuleIcon.Gaming => "Art.gaming",
        ModuleIcon.FixMyPc => "Art.fixmypc",
        _ => "Art.central_apps",
    };

    private void Sync()
    {
        if (_rich != _gate.Rich) { Build(); return; }
        if (!_gate.Eligible)
        {
            _loop.Stop();
            Rest();
        }
        else if (!_gate.Allowed)
        {
            // Suspenso (benchmark) ou fora de vista: a medição fica estática; minimizar ou perder o foco congela o quadro.
            if (Motion.GetSuspended(this) || !Working) { _loop.Stop(); Rest(); }
            else _loop.Pause();
        }
        else if (Working) _loop.Run(Turn);
        UpdateMarker();
    }

    private void OnActivityChanged(ModuleActivity activity)
    {
        // Captura a posição animada antes de parar os relógios: a volta ao repouso parte daí.
        var resting = RestingTargets();
        var from = resting.Select(target => target.Target.GetValue(target.Property)).ToArray();
        _loop.Stop();
        if (!_gate.Allowed || activity is ModuleActivity.Idle or ModuleActivity.Waiting)
        {
            Rest();
        }
        else if (activity == ModuleActivity.Working)
        {
            Rest();
            _loop.Run(Turn);
        }
        else
        {
            Settle(resting, from, activity == ModuleActivity.Completed ? TimeSpan.FromMilliseconds(900) : TimeSpan.FromMilliseconds(250));
        }
        UpdateMarker();
    }

    private void UpdateMarker() =>
        _marker.Visibility = Activity == ModuleActivity.Waiting || (Working && !_gate.Allowed) ? Visibility.Visible : Visibility.Collapsed;

    private IEnumerable<(DependencyObject Target, DependencyProperty Property, double Final)> RestingTargets()
    {
        if (_slide is not null) yield return (_slide, TranslateTransform.XProperty, 0);
        if (_glint is not null) yield return (_glint, OpacityProperty, 1);
        if (_lid is not null) yield return (_lid, TranslateTransform.YProperty, 0);
        if (_tiles is not null) yield return (_tiles, TranslateTransform.YProperty, 0);
        if (_spin is not null) yield return (_spin, RotateTransform.AngleProperty, 0);
        if (_waves is not null) yield return (_waves, OpacityProperty, 1);
    }

    private void Rest()
    {
        foreach (var (target, property, rest) in RestingTargets())
        {
            ((IAnimatable)target).BeginAnimation(property, null);
            target.SetValue(property, rest);
        }
    }

    private void Settle(IEnumerable<(DependencyObject Target, DependencyProperty Property, double Final)> resting, object[] from, TimeSpan duration)
    {
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var list = resting.ToArray();
        for (var i = 0; i < list.Length; i++)
        {
            var (target, property, rest) = list[i];
            // A base recebe o repouso; a animação parte da posição anterior e termina nele.
            target.SetValue(property, rest);
            var animation = new DoubleAnimation((double)from[i], rest, duration)
            {
                EasingFunction = easing, FillBehavior = FillBehavior.Stop,
            };
            Timeline.SetDesiredFrameRate(animation, 30);
            ((IAnimatable)target).BeginAnimation(property, animation);
        }
    }

    private (IAnimatable, DependencyProperty, AnimationTimeline)[] Turn()
    {
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        return Kind switch
        {
            ModuleIcon.Cleanup => [
                (_slide!, TranslateTransform.XProperty, Pendulum(-2.5, 2.5, 1.6, ease)),
                (_glint!, OpacityProperty, Pendulum(.35, 1, 1.8, ease)),
            ],
            ModuleIcon.Uninstaller => [(_lid!, TranslateTransform.YProperty, Pendulum(0, -3, 1.4, ease))],
            ModuleIcon.Maintenance => [(_spin!, RotateTransform.AngleProperty, Pendulum(-8, 8, 1.2, ease))],
            ModuleIcon.Benchmark => [(_spin!, RotateTransform.AngleProperty, Pendulum(-45, 45, 1.8, ease))],
            ModuleIcon.Network => [(_waves!, OpacityProperty, Pendulum(.35, 1, 1.2, ease))],
            // Vai e volta contínuo (sem o salto do fim do ciclo) e com amplitude maior: os quadrados claros destacam o movimento.
            ModuleIcon.Disk => [
                (_spin!, RotateTransform.AngleProperty, new DoubleAnimation(0, 120, TimeSpan.FromSeconds(2.4))
                {
                    RepeatBehavior = RepeatBehavior.Forever, // 120° = uma volta do padrão de três setores: o ciclo fecha sem salto
                }),
                (_glint!, OpacityProperty, Pendulum(.35, 1, .7, ease)),
            ],
            // Different X and Y periods make the sticks trace curves, as in play.
            ModuleIcon.Gaming => [
                (_spin!, RotateTransform.AngleProperty, Pendulum(-7, 7, 1.1, ease)),
                (_slide!, TranslateTransform.XProperty, Pendulum(-1.2, 1.2, .45, ease)),
                (_tiles!, TranslateTransform.YProperty, Pendulum(-1.2, 1.2, .7, ease)),
                (_glint!, OpacityProperty, Pendulum(.3, 1, .5, ease)),
            ],
            ModuleIcon.FixMyPc => [
                (_slide!, TranslateTransform.XProperty, Pendulum(-7, 0, 1.3, ease)),
                (_tiles!, TranslateTransform.YProperty, Pendulum(-4, 0, .9, ease)),
            ],
            _ => [(_tiles!, TranslateTransform.YProperty, Pendulum(-2.5, 2.5, 1.2, ease))],
        };
    }

    private static DoubleAnimation Pendulum(double from, double to, double seconds, IEasingFunction ease) =>
        new(from, to, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease };
}
