using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WinCoreManager.Helpers;

/// <summary>Regra única das animações decorativas. Ver <see cref="MotionGate"/>.</summary>
public static class Motion
{
    /// <summary>Herdada: a janela principal a liga enquanto um benchmark executa.</summary>
    public static readonly DependencyProperty SuspendedProperty = DependencyProperty.RegisterAttached(
        "Suspended", typeof(bool), typeof(Motion),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits,
            static (target, _) => MotionGate.Of(target)?.Refresh()));
    public static bool GetSuspended(DependencyObject target) => (bool)target.GetValue(SuspendedProperty);
    public static void SetSuspended(DependencyObject target, bool value) => target.SetValue(SuspendedProperty, value);

    internal static Func<bool> SystemAllows = static () =>
        SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast &&
        RenderOptions.ProcessRenderMode != RenderMode.SoftwareOnly && RenderCapability.Tier >> 16 >= 2;
    // Janela principal ativa ou uma janela dela ativa: a análise de espaço roda em janela própria e a principal,
    // ainda visível, fica inativa enquanto o usuário a acompanha. Minimizar ou sair do aplicativo continua pausando.
    internal static Func<Window, bool> IsWindowActive = static window =>
        window.IsActive || window.OwnedWindows.OfType<Window>().Any(static owned => owned.IsActive);
}

/// <summary>
/// Decide se um elemento pode animar agora: carregado, visível, janela ativa e não minimizada, sem benchmark em curso,
/// animações do Windows ligadas, aceleração gráfica disponível e tema com efeitos (fora de Alto Contraste).
/// Só assina eventos enquanto o elemento está na árvore.
/// </summary>
internal sealed class MotionGate
{
    private static readonly DependencyProperty GateProperty = DependencyProperty.RegisterAttached(
        "Gate", typeof(MotionGate), typeof(MotionGate));
    private static readonly DependencyProperty RichProperty = DependencyProperty.RegisterAttached(
        "Rich", typeof(object), typeof(MotionGate), new PropertyMetadata(null, static (target, _) => Of(target)?.Refresh()));

    private readonly FrameworkElement _owner;
    private readonly Action _changed;
    private Window? _window;
    private Application? _app;
    private bool _attached;
    private bool? _lastRich;

    public MotionGate(FrameworkElement owner, Action changed)
    {
        _owner = owner;
        _changed = changed;
        owner.SetValue(GateProperty, this);
        owner.SetResourceReference(RichProperty, "RichVisuals");
        owner.Loaded += (_, _) => Attach();
        owner.Unloaded += (_, _) => Detach();
        owner.IsVisibleChanged += (_, _) => Refresh();
    }

    [ThreadStatic] private static int _attachedCount; // por dispatcher: a Splash roda em thread própria
    internal static int AttachedCount => _attachedCount;

    internal static MotionGate? Of(DependencyObject target) => (MotionGate?)target.GetValue(GateProperty);

    /// <summary>Pode animar agora.</summary>
    public bool Allowed { get; private set; }

    /// <summary>Na árvore e com efeitos permitidos; quando só <see cref="Allowed"/> cai, o efeito pausa no quadro atual.</summary>
    public bool Eligible { get; private set; }

    /// <summary>Tema com arte 3D (Claro e Escuro). Falso em Alto Contraste.</summary>
    public bool Rich => _owner.GetValue(RichProperty) is not false;

    public void Refresh()
    {
        var rich = Rich;
        var eligible = _attached && rich && Motion.SystemAllows();
        var allowed = eligible && _owner.IsVisible && !Motion.GetSuspended(_owner) &&
            _window is { } window && window.WindowState != WindowState.Minimized && Motion.IsWindowActive(window);
        if (allowed == Allowed && eligible == Eligible && (!_attached || _lastRich == rich)) return;
        (Allowed, Eligible) = (allowed, eligible);
        if (_attached) _lastRich = rich;
        _changed();
    }

    private void Attach()
    {
        if (_attached) return;
        _attached = true;
        _attachedCount++;
        _window = Window.GetWindow(_owner);
        if (_window is not null)
        {
            _window.Activated += OnWindowChanged;
            _window.Deactivated += OnActivationHandoff;
            _window.StateChanged += OnWindowChanged;
            _window.Closed += OnWindowClosed;
        }
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
        RenderCapability.TierChanged += OnTierChanged;
        // Sair do aplicativo estando numa janela dele (ex.: a análise) não desativa a principal: só o aplicativo avisa.
        if (Application.Current is { } app && app.Dispatcher == _owner.Dispatcher)
        {
            _app = app;
            app.Activated += OnActivationHandoff;
            app.Deactivated += OnActivationHandoff;
        }
        Refresh();
    }

    private void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _attachedCount--;
        if (_window is not null)
        {
            _window.Activated -= OnWindowChanged;
            _window.Deactivated -= OnActivationHandoff;
            _window.StateChanged -= OnWindowChanged;
            _window.Closed -= OnWindowClosed;
            _window = null;
        }
        SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
        RenderCapability.TierChanged -= OnTierChanged;
        if (_app is not null)
        {
            _app.Activated -= OnActivationHandoff;
            _app.Deactivated -= OnActivationHandoff;
            _app = null;
        }
        Refresh();
    }

    private void OnWindowChanged(object? sender, EventArgs e) => Refresh();

    // Ao trocar de janela do aplicativo, a nova ainda não está ativa quando a anterior desativa: reavaliar depois.
    private void OnActivationHandoff(object? sender, EventArgs e) =>
        _owner.Dispatcher.BeginInvoke(Refresh, System.Windows.Threading.DispatcherPriority.Background);
    private void OnWindowClosed(object? sender, EventArgs e) => Detach();
    private void OnTierChanged(object? sender, EventArgs e) => _owner.Dispatcher.BeginInvoke(Refresh);

    private void OnSystemParameterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
            _owner.Dispatcher.BeginInvoke(Refresh);
    }
}

internal enum MotionLoopState { Stopped, Running, Paused }

/// <summary>Um grupo de relógios de animação: começa, pausa no quadro atual, retoma e é removido por inteiro.</summary>
internal sealed class MotionLoop
{
    private ClockGroup? _clock;
    private (IAnimatable Target, DependencyProperty Property)[] _targets = [];
    private object[] _bases = [];
    private TimeSpan _position;

    public MotionLoopState State { get; private set; }
    internal bool Ticking => _clock is { CurrentState: not ClockState.Stopped };

    public void Run(Func<(IAnimatable Target, DependencyProperty Property, AnimationTimeline Animation)[]> build)
    {
        if (State == MotionLoopState.Running) return;
        if (State == MotionLoopState.Paused)
        {
            _clock!.Controller!.Begin();
            _clock.Controller.SeekAlignedToLastTick(_position, TimeSeekOrigin.BeginTime);
            Restore();
            State = MotionLoopState.Running;
            return;
        }
        var parts = build();
        var group = new ParallelTimeline();
        Timeline.SetDesiredFrameRate(group, 30);
        foreach (var part in parts) group.Children.Add(part.Animation);
        _clock = (ClockGroup)group.CreateClock();
        _targets = parts.Select(part => (part.Target, part.Property)).ToArray();
        for (var i = 0; i < _targets.Length; i++)
            _targets[i].Target.ApplyAnimationClock(_targets[i].Property, (AnimationClock)_clock.Children[i]);
        State = MotionLoopState.Running;
    }

    public void Pause()
    {
        if (State != MotionLoopState.Running) return;
        // WPF keeps requesting frames for a paused clock, even with the window minimized (about 3% of a core).
        // Hold the current frame as a local value and stop the clock; Run continues from the same position.
        _position = _clock!.CurrentTime ?? TimeSpan.Zero;
        _bases = new object[_targets.Length];
        for (var i = 0; i < _targets.Length; i++)
        {
            var (target, property) = ((DependencyObject)_targets[i].Target, _targets[i].Property);
            _bases[i] = target.ReadLocalValue(property);
            target.SetValue(property, target.GetValue(property));
        }
        _clock.Controller!.Stop();
        State = MotionLoopState.Paused;
    }

    private void Restore()
    {
        for (var i = 0; i < _bases.Length; i++) ((DependencyObject)_targets[i].Target).SetValue(_targets[i].Property, _bases[i]);
        _bases = [];
    }

    public void Stop()
    {
        if (_clock is null) return;
        Restore();
        foreach (var (target, property) in _targets) target.ApplyAnimationClock(property, null);
        _clock.Controller!.Remove();
        (_clock, _targets) = (null, []);
        State = MotionLoopState.Stopped;
    }
}
