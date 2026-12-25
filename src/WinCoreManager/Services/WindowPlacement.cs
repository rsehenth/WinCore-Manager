using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WinCoreManager.Services;

internal readonly record struct ScreenPosition(int X, int Y);
/// <summary>A monitor: its whole area in physical pixels, its device name and whether it is the primary one.</summary>
internal sealed record ScreenDescription(string Name, ScreenArea Area, bool Primary);
internal readonly record struct ScreenArea(int Left, int Top, int Right, int Bottom)
{
    internal int Width => Right - Left;
    internal int Height => Bottom - Top;
}

internal static partial class WindowPlacement
{
    private const uint Nearest = 2;
    private const uint MoveWithoutActivation = 0x0001 | 0x0004 | 0x0010;
    private const int SwRestore = 9;
    private const uint FlashTray = 0x00000002;
    private const uint FlashTimerNoForeground = 0x0000000C;

    internal static void RestoreWindow(Window window, WindowState fallbackState)
    {
        if (window.WindowState != WindowState.Minimized) return;
        var handle = Handle(window);
        if (handle != 0 && IsIconic(handle))
        {
            _ = ShowWindow(handle, SwRestore);
            if (window.WindowState != WindowState.Minimized) return;
        }
        window.WindowState = fallbackState == WindowState.Minimized ? WindowState.Normal : fallbackState;
    }

    internal static void BringToForeground(Window window)
    {
        window.Activate();
        var handle = Handle(window);
        if (handle == 0) return;
        _ = SetForegroundWindow(handle);
        if (GetForegroundWindow() != handle && IsWindowVisible(handle))
        {
            var flash = new FlashInfo
            {
                Size = (uint)Marshal.SizeOf<FlashInfo>(),
                Window = handle,
                Flags = FlashTray | FlashTimerNoForeground,
                Count = 0,
                Timeout = 0,
            };
            _ = FlashWindowEx(ref flash);
        }
    }

    internal static ScreenPosition Clamp(ScreenPosition position, ScreenArea area, int width, int height) =>
        new(Math.Clamp(position.X, area.Left, Math.Max(area.Left, area.Right - width)),
            Math.Clamp(position.Y, area.Top, Math.Max(area.Top, area.Bottom - height)));

    internal static ScreenPosition? Current(Window window) =>
        GetWindowRect(Handle(window), out var rectangle) ? new(rectangle.Left, rectangle.Top) : null;

    internal static void PlaceWidget(Window window, ScreenPosition? position)
    {
        var handle = Handle(window);
        if (!GetWindowRect(handle, out var rectangle)) return;
        var monitor = position is { } location
            ? MonitorFromPoint(location, Nearest)
            : MonitorFromPoint(default, 1);
        if (!TryGetMonitor(monitor, out var info)) return;
        var area = info.Work;
        var requested = position ?? new(area.Right - rectangle.Width - 16, area.Bottom - rectangle.Height - 16);
        Move(handle, Clamp(requested, area, rectangle.Width, rectangle.Height));
    }

    internal static ScreenArea? WorkArea(Window window) =>
        TryGetMonitor(MonitorFromWindow(Handle(window), Nearest), out var info) ? info.Work : null;

    internal static void CenterInWorkArea(Window window)
    {
        var handle = Handle(window);
        if (!GetWindowRect(handle, out var rectangle) || WorkArea(window) is not { } area) return;
        Move(handle, Clamp(new(area.Left + (area.Width - rectangle.Width) / 2, area.Top + (area.Height - rectangle.Height) / 2),
            area, rectangle.Width, rectangle.Height));
    }

    internal static void EnsureCaptionReachable(Window window)
    {
        if (window.WindowState != WindowState.Normal) return;
        var handle = Handle(window);
        if (!GetWindowRect(handle, out var rectangle)) return;
        var caption = new ScreenArea(rectangle.Left + 16, rectangle.Top + 8,
            Math.Min(rectangle.Left + 160, rectangle.Right), rectangle.Top + 28);
        if (MonitorFromRect(in caption, 0) != 0) return;
        if (TryGetMonitor(MonitorFromWindow(handle, Nearest), out var info))
            Move(handle, Clamp(new(rectangle.Left, rectangle.Top), info.Work, rectangle.Width, rectangle.Height));
    }

    internal static bool ForegroundIsFullscreen(Window widget)
    {
        var foreground = GetForegroundWindow();
        if (foreground == 0 || foreground == Handle(widget) || foreground == GetShellWindow()) return false;
        var monitor = MonitorFromWindow(foreground, Nearest);
        if (monitor != MonitorFromWindow(Handle(widget), Nearest)) return false;
        if (!TryGetMonitor(monitor, out var info) || !GetWindowRect(foreground, out var rectangle)) return false;
        var bounds = info.Monitor;
        return rectangle.Left <= bounds.Left && rectangle.Top <= bounds.Top &&
            rectangle.Right >= bounds.Right && rectangle.Bottom >= bounds.Bottom;
    }

    internal static unsafe IReadOnlyList<ScreenDescription> Monitors()
    {
        var found = new List<ScreenDescription>();
        _ = EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            if (Describe(monitor) is { } screen) found.Add(screen);
            return true;
        }, 0);
        return found;
    }

    /// <summary>The monitor of a window, or the primary one.</summary>
    internal static ScreenDescription MonitorOf(nint window) =>
        Describe(window == 0 ? MonitorFromPoint(default, 1) : MonitorFromWindow(window, Nearest)) ??
        new("", new(0, 0, (int)SystemParameters.PrimaryScreenWidth, (int)SystemParameters.PrimaryScreenHeight), true);

    internal static ScreenArea? Bounds(nint window) => GetWindowRect(window, out var rectangle) ? rectangle : null;

    internal static void KeepOnTop(nint window) => _ = SetWindowPos(window, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);

    private static unsafe ScreenDescription? Describe(nint monitor)
    {
        var info = new MonitorInfoEx { Size = (uint)sizeof(MonitorInfoEx) };
        return monitor != 0 && GetMonitorInfoEx(monitor, ref info) ? new(new string(info.Device), info.Monitor, (info.Flags & 1) != 0) : null;
    }

    private static nint Handle(Window window) => new WindowInteropHelper(window).Handle;

    private static bool TryGetMonitor(nint monitor, out MonitorInfo info)
    {
        info = new() { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        return monitor != 0 && GetMonitorInfo(monitor, ref info);
    }

    internal static void Move(nint window, ScreenPosition position) =>
        _ = SetWindowPos(window, 0, position.X, position.Y, 0, 0, MoveWithoutActivation);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { internal uint Size; internal ScreenArea Monitor, Work; internal uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct MonitorInfoEx
    {
        internal uint Size;
        internal ScreenArea Monitor, Work;
        internal uint Flags;
        internal fixed char Device[32];
    }

    private delegate bool MonitorFound(nint monitor, nint context, nint area, nint data);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(nint context, nint clip, MonitorFound found, nint data);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoEx(nint monitor, ref MonitorInfoEx info);

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        internal uint Size;
        internal nint Window;
        internal uint Flags;
        internal uint Count;
        internal uint Timeout;
    }

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(ScreenPosition point, uint flags);
    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint flags);
    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromRect(in ScreenArea rectangle, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out ScreenArea rectangle);
    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")]
    private static partial nint GetShellWindow();
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(ref FlashInfo info);
}
