using System.Windows.Input;
using System.Windows.Threading;
using WinCoreManager.Services.ProcessMonitor;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>The overlay on screen. It draws what it is given and measures nothing.</summary>
internal interface IOverlayWindow : IDisposable
{
    /// <param name="game">A window of the game, to follow its monitor; zero keeps the last one.</param>
    void Show(OverlaySettings settings, OverlayContent content, nint game);
    void Hide();
    /// <summary>Lets the user move the overlay. Done receives the new settings, or null when the user gave up.</summary>
    void Edit(OverlaySettings settings, OverlayContent content, Action<OverlaySettings?> done);
}

/// <summary>What the overlay needs from Windows: who is in front, and one global shortcut while a session runs.</summary>
internal interface IOverlayDesktop
{
    (nint Window, int Process) Foreground { get; }
    /// <summary>False when another program already owns the shortcut.</summary>
    bool Register(string gesture, Action pressed);
    void Unregister();
}

/// <summary>
/// Shows the overlay of the running session from the live telemetry. It measures nothing itself and keeps no
/// history. Without a session there is no window, timer or shortcut.
/// </summary>
internal sealed class OverlayController(IGameTelemetry telemetry, Func<IOverlayWindow> createWindow, IOverlayDesktop desktop) : IDisposable
{
    internal const string DefaultHotkey = "Ctrl+Shift+O";

    private IOverlayWindow? _window;
    private DispatcherTimer? _timer;
    private OverlaySettings _settings = OverlaySettings.For(OverlayPreset.Performance);
    private ProcessIdentity? _measured;
    private bool _editing;

    internal Func<GameSession, OverlaySettings> SettingsOf { get; init; } = _ => OverlaySettings.For(OverlayPreset.Performance);
    /// <summary>The shortcut; empty registers none.</summary>
    internal Func<string> Hotkey { get; init; } = () => DefaultHotkey;
    /// <summary>Asks for live monitoring, for users who chose it for every session.</summary>
    internal Action<GameSession> Measure { get; init; } = _ => { };
    /// <summary>Whether a game that restarted may be measured again without Windows asking for approval in the middle of it.</summary>
    internal Func<bool> MayMeasureAgain { get; init; } = () => false;
    internal Func<string, string> Text { get; init; } = key => key;
    internal event Action? Changed;

    internal GameSession? Session { get; private set; }
    /// <summary>The user wants to see it. It still hides while another program is in front.</summary>
    internal bool Requested { get; private set; }
    internal bool HotkeyTaken { get; private set; }
    internal bool IsOnScreen { get; private set; }

    /// <summary>Called whenever sessions change, with the running one or null.</summary>
    internal void Follow(GameSession? session)
    {
        if (session?.Id != Session?.Id)
        {
            End();
            Session = session;
            if (session is null) return;
            _settings = SettingsOf(session);
            Requested = _settings.ShowInSession;
            _measured = null;
            Listen();
        }
        if (Session is { State: SessionState.Running, Process: { } game } running && _settings.MeasureInSession &&
            _measured != game.Id && (_measured is null || MayMeasureAgain()))
        {
            _measured = game.Id;
            Measure(running);
        }
        Tick();
    }

    internal void Toggle()
    {
        if (Session is null) return;
        Requested = !Requested;
        Tick();
        Changed?.Invoke();
    }

    /// <summary>The user changed the overlay while a session runs.</summary>
    internal void Refresh()
    {
        if (Session is not { } session) return;
        _settings = SettingsOf(session);
        Listen();
        Tick();
    }

    internal void Tick()
    {
        if (_editing) return;
        if (Session is not { } session || !Requested)
        {
            Conceal();
            StopTimer();
            return;
        }
        StartTimer();
        var (front, process) = desktop.Foreground;
        var inGame = session.Process is { } game && game.Id.Pid == process;
        if (_settings.OnlyOverGame && !inGame)
        {
            Conceal();
            return;
        }
        (_window ??= createWindow()).Show(_settings, Content(session), inGame ? front : 0);
        SetOnScreen(true);
    }

    private OverlayContent Content(GameSession session)
    {
        var now = telemetry.Latest is { } latest && latest.Session == session.Id ? latest : null;
        var note = now?.State switch
        {
            CaptureState.Capturing => "",
            CaptureState.Preparing or CaptureState.WaitingForFrames => Text("GamingBoost.Overlay.Waiting"),
            _ => Text("GamingBoost.Overlay.NoCapture"),
        };
        return OverlayContent.From(_settings, now, DateTimeOffset.Now - session.Started, note);
    }

    /// <summary>Unlocks the overlay to be dragged. Without a session it shows illustrative numbers, labelled as such.</summary>
    internal void Position(OverlaySettings settings, Action<OverlaySettings> save)
    {
        _editing = true;
        var content = OverlayContent.Sample(settings, Text("GamingBoost.Overlay.EditHint"));
        (_window ??= createWindow()).Edit(settings, content, moved =>
        {
            _editing = false;
            if (moved is not null) save(moved);
            Conceal();
            Refresh();
        });
    }

    /// <summary>
    /// Asks Windows whether the shortcut is free, by taking it for an instant. Outside a game nothing stays registered, so this is
    /// the only moment a conflict can be shown while the user is choosing.
    /// </summary>
    internal bool IsFree(string gesture)
    {
        desktop.Unregister();
        var free = desktop.Register(gesture, Toggle);
        desktop.Unregister();
        if (Session is not null) Listen();
        return free;
    }

    private void Listen()
    {
        desktop.Unregister();
        var gesture = Hotkey();
        HotkeyTaken = gesture.Length > 0 && !desktop.Register(gesture, Toggle);
        Changed?.Invoke();
    }

    private void Conceal()
    {
        if (IsOnScreen) _window?.Hide();
        SetOnScreen(false);
    }

    private void SetOnScreen(bool value)
    {
        if (IsOnScreen == value) return;
        IsOnScreen = value;
        Changed?.Invoke();
    }

    private void StartTimer()
    {
        _timer ??= new(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher.CurrentDispatcher) { IsEnabled = false };
        _timer.Start();
    }

    private void StopTimer() => _timer?.Stop();

    private void End()
    {
        StopTimer();
        if (Session is not null) desktop.Unregister();
        // Before the window goes: closing it while the user positions it answers the edit, which must find no session to go on with.
        Session = null;
        (var window, _window) = (_window, null);
        window?.Dispose();
        _editing = false;
        IsOnScreen = false;
        Requested = false;
        HotkeyTaken = false;
        Changed?.Invoke();
    }

    public void Dispose() => End();

    /// <summary>"Ctrl+Shift+O". A plain letter is refused: it would be taken away from the game and every program.</summary>
    internal static bool TryParseHotkey(string gesture, out uint modifiers, out uint virtualKey)
    {
        modifiers = virtualKey = 0;
        var parts = gesture.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        foreach (var part in parts[..^1])
        {
            var modifier = part switch { "Alt" => 1u, "Ctrl" => 2u, "Shift" => 4u, "Win" => 8u, _ => 0u };
            if (modifier == 0) return false;
            modifiers |= modifier;
        }
        if (!Enum.TryParse<Key>(parts[^1], out var key) || !Enum.IsDefined(key)) return false;
        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        return virtualKey != 0 && ((modifiers & ~4u) != 0 || key is >= Key.F1 and <= Key.F24);
    }

    /// <summary>Accepted, but taken from every program while a game is followed: the user should know before relying on it.</summary>
    internal static bool IsCommon(string gesture) => gesture is "Ctrl+C" or "Ctrl+V" or "Ctrl+X" or "Ctrl+Z" or "Ctrl+Y" or "Ctrl+A" or "Ctrl+S" or "Ctrl+F" or
        "Alt+F4" or "Alt+Return" or "F1" or "F5" or "F11" or "F12" or "Ctrl+Shift+Escape";

    internal static ScreenPosition Place(OverlaySettings settings, ScreenArea monitor, int width, int height, double dpiScale)
    {
        var margin = (int)Math.Round(settings.Margin * dpiScale);
        var (left, center, right) = (monitor.Left + margin, monitor.Left + (monitor.Width - width) / 2, monitor.Right - width - margin);
        var (top, bottom) = (monitor.Top + margin, monitor.Bottom - height - margin);
        var position = settings.Anchor switch
        {
            OverlayAnchor.TopCenter => new ScreenPosition(center, top),
            OverlayAnchor.TopRight => new(right, top),
            OverlayAnchor.BottomLeft => new(left, bottom),
            OverlayAnchor.BottomCenter => new(center, bottom),
            OverlayAnchor.BottomRight => new(right, bottom),
            OverlayAnchor.Custom => new(monitor.Left + (int)Math.Round(settings.X * Math.Max(0, monitor.Width - width)),
                monitor.Top + (int)Math.Round(settings.Y * Math.Max(0, monitor.Height - height))),
            _ => new(left, top),
        };
        // A monitor that is gone or a smaller resolution never leaves it off screen.
        return WindowPlacement.Clamp(position, monitor, width, height);
    }

    /// <summary>The share of the free space a dragged overlay sits at.</summary>
    internal static (double X, double Y) Fraction(ScreenPosition position, ScreenArea monitor, int width, int height) =>
        (Share(position.X - monitor.Left, monitor.Width - width), Share(position.Y - monitor.Top, monitor.Height - height));

    private static double Share(int offset, int room) => room <= 0 ? 0 : Math.Clamp((double)offset / room, 0, 1);
}
