using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using WinCoreManager.Helpers;

namespace WinCoreManager.Components;

/// <summary>The scene of FixMyPC: a computer and, in front of it, the lens that examines it. The lens only moves while an analysis runs,
/// with the rules of <see cref="MotionGate"/>; hidden, minimized or without effects it stays still.</summary>
public sealed class FixMyPcScene : Grid
{
    public static readonly DependencyProperty IsWorkingProperty = DependencyProperty.Register(nameof(IsWorking), typeof(bool), typeof(FixMyPcScene),
        new PropertyMetadata(false, static (target, _) => ((FixMyPcScene)target).Sync()));

    private readonly TranslateTransform _lens = new();
    private readonly MotionLoop _loop = new();
    private readonly MotionGate _gate;

    public FixMyPcScene()
    {
        IsHitTestVisible = false;
        Children.Add(Layer("fixmypc-back"));
        Children.Add(Layer("fixmypc-front"));
        var lens = Layer("fixmypc-hero");
        lens.RenderTransform = _lens;
        Children.Add(lens);
        _gate = new(this, Sync);
    }

    public bool IsWorking { get => (bool)GetValue(IsWorkingProperty); set => SetValue(IsWorkingProperty, value); }
    internal MotionLoopState LoopState => _loop.State;

    private void Sync()
    {
        if (!IsWorking || !_gate.Eligible) _loop.Stop();
        else if (_gate.Allowed) _loop.Run(Turn);
        else _loop.Pause();
    }

    private (IAnimatable, DependencyProperty, AnimationTimeline)[] Turn() =>
        [(_lens, TranslateTransform.XProperty, Swing(-46, 2.2)), (_lens, TranslateTransform.YProperty, Swing(-16, 1.5))];

    private static DoubleAnimation Swing(double to, double seconds) =>
        new(0, to, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };

    private static Image Layer(string name)
    {
        var image = new Image { Source = new BitmapImage(new Uri($"pack://application:,,,/WinCoreManager;component/Assets/Visual/{name}.png")) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }
}
