using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WinCoreManager.Services;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.Components;

/// <summary>
/// The overlay: an ordinary transparent, topmost window that never takes focus and lets every click through. Nothing is
/// injected into the game, so a program that owns the whole screen (exclusive full screen) can cover it.
/// </summary>
internal sealed partial class OverlayWindow : Window, IOverlayWindow
{
    private const int ExtendedStyle = -20;
    private const nint ClickThrough = 0x00000020, ToolWindow = 0x00000080, NoActivate = 0x08000000;

    private static readonly Brush Grip = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0));
    private readonly OverlayView _view = new();
    private readonly ScaleTransform _scale = new();
    private readonly Border _frame;
    private OverlaySettings _settings = OverlaySettings.For(OverlayPreset.Performance);
    private nint _game;
    private ScreenArea _area;
    private Action<OverlaySettings?>? _done;
    private string _editMonitor = "";

    internal OverlayWindow()
    {
        Title = "WinCore Manager Overlay";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        _frame = new() { Child = _view, LayoutTransform = _scale, BorderThickness = default };
        Content = _frame;
        SourceInitialized += (_, _) => ApplyStyles();
        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
    }

    private nint Handle => new WindowInteropHelper(this).Handle;
    private bool Editing => _done is not null;

    public void Show(OverlaySettings settings, OverlayContent content, nint game)
    {
        var moved = !settings.Equals(_settings) || game != 0 && game != _game;
        Draw(settings, content);
        if (game != 0) _game = game;
        if (!IsVisible)
        {
            Show();
            moved = true;
        }
        // A changed resolution, a removed monitor or a game moved to another one all show up as a different area.
        if (moved || Target().Area != _area) Place();
        // A borderless game may raise itself; asking again costs one call and takes no focus.
        WindowPlacement.KeepOnTop(Handle);
    }

    void IOverlayWindow.Hide() => Hide();

    public void Edit(OverlaySettings settings, OverlayContent content, Action<OverlaySettings?> done)
    {
        Finish(save: false);
        _done = done;
        Draw(settings, content);
        _frame.BorderThickness = new(2);
        _frame.BorderBrush = Brushes.White;
        // A look without a panel has nothing to grab between the letters.
        _frame.Background = Grip;
        Cursor = Cursors.SizeAll;
        Show();
        ApplyStyles();
        UpdateLayout();
        Place();
        _editMonitor = WindowPlacement.MonitorOf(Handle).Name;
        Activate();
        Focus();
    }

    public void Dispose()
    {
        Finish(save: false);
        Close();
    }

    private void Draw(OverlaySettings settings, OverlayContent content)
    {
        _settings = settings;
        _scale.ScaleX = _scale.ScaleY = settings.Scale;
        // WPF compares these by reference; an unchanged reading must not redraw.
        if (!settings.Equals(_view.Settings)) _view.Settings = settings;
        if (!content.Equals(_view.Content)) _view.Content = content;
    }

    private ScreenDescription Target() =>
        (_settings.Monitor.Length > 0 ? WindowPlacement.Monitors().FirstOrDefault(candidate => candidate.Name == _settings.Monitor) : null)
        ?? WindowPlacement.MonitorOf(_game);

    private void Place()
    {
        if (!IsVisible || Editing && Mouse.LeftButton == MouseButtonState.Pressed) return;
        var handle = Handle;
        if (WindowPlacement.Bounds(handle) is not { } size) return;
        _area = Target().Area;
        WindowPlacement.Move(handle, OverlayController.Place(_settings, _area, size.Width, size.Height, VisualTreeHelper.GetDpi(this).DpiScaleX));
    }

    private void ApplyStyles()
    {
        var handle = Handle;
        var style = GetWindowLongPtr(handle, ExtendedStyle) | ToolWindow;
        style = Editing ? style & ~(ClickThrough | NoActivate) : style | ClickThrough | NoActivate;
        _ = SetWindowLongPtr(handle, ExtendedStyle, style);
    }

    private void Finish(bool save)
    {
        if (_done is not { } done) return;
        _done = null;
        OverlaySettings? result = null;
        if (save && WindowPlacement.Bounds(Handle) is { } bounds)
        {
            var monitor = WindowPlacement.MonitorOf(Handle);
            var (x, y) = OverlayController.Fraction(new(bounds.Left, bounds.Top), monitor.Area, bounds.Width, bounds.Height);
            // Dragged to another monitor: remember it. Otherwise the choice (follow the game or a monitor) stays.
            result = _settings with { Anchor = OverlayAnchor.Custom, X = x, Y = y, Monitor = monitor.Name == _editMonitor ? _settings.Monitor : monitor.Name };
            _settings = result;
        }
        _frame.BorderThickness = default;
        _frame.Background = null;
        Cursor = null;
        ApplyStyles();
        done(result);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!Editing) return;
        if (e.ClickCount == 2) Finish(save: true);
        else DragMove();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Editing) return;
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 20 : 2;
        var (x, y) = e.Key switch { Key.Left => (-step, 0), Key.Right => (step, 0), Key.Up => (0, -step), Key.Down => (0, step), _ => (0, 0) };
        if (e.Key is Key.Enter or Key.Escape) Finish(save: e.Key == Key.Enter);
        else if ((x, y) != (0, 0) && WindowPlacement.Bounds(Handle) is { } bounds)
            WindowPlacement.Move(Handle, new(bounds.Left + x, bounds.Top + y));
        else return;
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        Finish(save: false);
        base.OnClosed(e);
    }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint window, int index, nint value);
}

/// <summary>Foreground window and one global shortcut, both through documented calls. No hook reads the keyboard.</summary>
internal sealed partial class OverlayDesktop : IOverlayDesktop, IDisposable
{
    private const int HotkeyMessage = 0x0312, Id = 1;
    private const uint NoRepeat = 0x4000;
    private HwndSource? _source;
    private Action? _pressed;

    public (nint Window, int Process) Foreground
    {
        get
        {
            var window = GetForegroundWindow();
            if (window == 0) return default;
            _ = GetWindowThreadProcessId(window, out var process);
            return (window, (int)process);
        }
    }

    public bool Register(string gesture, Action pressed)
    {
        Unregister();
        if (!OverlayController.TryParseHotkey(gesture, out var modifiers, out var key)) return false;
        if (_source is null)
        {
            _source = new(new HwndSourceParameters("WinCore overlay shortcut") { ParentWindow = -3 }); // message-only
            _source.AddHook(Listen);
        }
        _pressed = pressed;
        return RegisterHotKey(_source.Handle, Id, modifiers | NoRepeat, key);
    }

    public void Unregister()
    {
        if (_source is not null) _ = UnregisterHotKey(_source.Handle, Id);
        _pressed = null;
    }

    private nint Listen(nint window, int message, nint parameter, nint data, ref bool handled)
    {
        if (message == HotkeyMessage && parameter == Id)
        {
            _pressed?.Invoke();
            handled = true;
        }
        return 0;
    }

    public void Dispose()
    {
        Unregister();
        _source?.Dispose();
        _source = null;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint window, int id);
}
