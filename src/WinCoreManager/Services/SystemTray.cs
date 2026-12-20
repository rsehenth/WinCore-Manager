using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Services.Notifications;

namespace WinCoreManager.Services;

internal enum TrayCommand { Open = 1, ToggleWidget, Settings, Exit }
internal enum TrayNotificationIcon { Info, Warning, Error }
internal sealed record TrayNotificationRequest(string Title, string Body, TrayNotificationIcon Icon, bool Silent, string? OperationId);
internal sealed record TrayBalloonActivatedEventArgs(string? OperationId, bool IsAmbiguous);

internal interface ISystemTray : IDisposable
{
    bool TryRegister();
    void RequestBackgroundNotification();
    bool IsRegistered => false;
    bool TryShowNotification(TrayNotificationRequest request) => false;
    event Action<TrayBalloonActivatedEventArgs>? BalloonActivated { add { } remove { } }
}

/// <summary>Tracks active tray balloon identity so Shell callbacks never misattribute clicks.</summary>
internal sealed class TrayBalloonTracker
{
    private enum BalloonKind { None, BackgroundNotice, Operational }
    private BalloonKind _kind;
    private string? _operationId;
    private bool _ambiguous;

    internal void MarkBackgroundNotice()
    {
        _kind = BalloonKind.BackgroundNotice;
        _operationId = null;
        _ambiguous = false;
    }

    internal void MarkOperational(string? operationId)
    {
        var overlapping = _kind == BalloonKind.Operational &&
            !string.IsNullOrEmpty(_operationId) &&
            !string.Equals(_operationId, operationId, StringComparison.Ordinal);
        _kind = BalloonKind.Operational;
        _ambiguous = overlapping || string.IsNullOrEmpty(operationId);
        _operationId = _ambiguous ? null : operationId;
    }

    internal void Clear()
    {
        _kind = BalloonKind.None;
        _operationId = null;
        _ambiguous = false;
    }

    internal (bool IsBackgroundNotice, TrayBalloonActivatedEventArgs? OperationalClick) HandleClick()
    {
        var kind = _kind;
        var opId = _operationId;
        var ambiguous = _ambiguous;
        Clear();

        if (kind == BalloonKind.BackgroundNotice)
            return (true, null);

        if (kind == BalloonKind.Operational && !ambiguous && !string.IsNullOrEmpty(opId))
            return (false, new TrayBalloonActivatedEventArgs(opId, IsAmbiguous: false));

        // Delayed Action Center click after timeout or overlapping balloons: open panel safely.
        return (false, new TrayBalloonActivatedEventArgs(null, IsAmbiguous: true));
    }
}

internal sealed partial class SystemTray : ISystemTray
{
    private const uint Add = 0, Modify = 1, Delete = 2, SetFocus = 3, SetVersion = 4;
    private const uint Callback = 0x8001, IconId = 1;
    private const uint ContextMenu = 0x007B, LeftDoubleClick = 0x0203, RightButtonUp = 0x0205;
    private const uint KeySelect = 0x0401, BalloonHide = 0x0403, BalloonTimeout = 0x0404, BalloonClick = 0x0405;
    private const uint NiifInfo = 0x01, NiifWarning = 0x02, NiifError = 0x03, NiifNoSound = 0x10, NiifRespectQuietTime = 0x80;
    private readonly HwndSource _source;
    private readonly nint _icon;
    private readonly int _taskbarCreated;
    private readonly Func<bool> _widgetActive;
    private readonly Action<TrayCommand> _execute;
    private readonly Action _unavailable;
    private readonly Dictionary<TrayCommand, nint> _menuBitmaps = [];
    private readonly TrayBalloonTracker _balloon = new();
    private bool _registered, _version4, _requestedNotification, _disposed;

    public bool IsRegistered => _registered && !_disposed;
    public event Action<TrayBalloonActivatedEventArgs>? BalloonActivated;

    internal SystemTray(Window window, Func<bool> widgetActive, Action<TrayCommand> execute, Action unavailable)
    {
        _widgetActive = widgetActive;
        _execute = execute;
        _unavailable = unavailable;
        // A hidden top-level HWND receives TaskbarCreated broadcasts. A message-only HWND does not.
        _source = new(new HwndSourceParameters("WinCore Manager notification icon") { WindowStyle = unchecked((int)0x80000000) });
        _source.AddHook(HandleMessage);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        var main = new WindowInteropHelper(window).Handle;
        var icon = SendMessage(main, 0x007F, 0, 0); // WM_GETICON, ICON_SMALL
        if (icon == 0) icon = SendMessage(main, 0x007F, 1, 0);
        if (icon != 0) _icon = CopyIcon(icon);
    }

    public bool TryRegister()
    {
        if (_registered) return true;
        if (_disposed || _icon == 0) return false;
        var data = Data(0x01 | 0x02 | 0x04 | 0x80); // message, icon, tooltip, show standard tooltip
        data.CallbackMessage = Callback;
        data.Icon = _icon;
        data.Tip = "WinCore Manager";
        _registered = ShellNotify(Add, ref data);
        if (!_registered) return false;
        data = Data(0);
        data.Version = 4;
        _version4 = ShellNotify(SetVersion, ref data);
        return true;
    }

    public void RequestBackgroundNotification()
    {
        if (!_registered || _requestedNotification) return;
        _requestedNotification = true;
        var loc = LocalizationService.Current;
        var data = Data(0x10); // NIF_INFO
        data.Title = NotificationDeliveryPolicy.SanitizeForShell(loc["Tray.NotificationTitle"], NotificationDeliveryPolicy.MaxNativeTitleLength);
        data.Info = NotificationDeliveryPolicy.SanitizeForShell(loc["Tray.NotificationBody"], NotificationDeliveryPolicy.MaxNativeBodyLength);
        data.InfoFlags = NiifInfo | NiifRespectQuietTime;
        _balloon.MarkBackgroundNotice();
        // Acceptance by the Shell does not imply that Windows displayed the notification.
        if (!ShellNotify(Modify, ref data)) _balloon.Clear();
    }

    public bool TryShowNotification(TrayNotificationRequest request)
    {
        if (!_registered || _disposed) return false;
        var title = NotificationDeliveryPolicy.SanitizeForShell(request.Title, NotificationDeliveryPolicy.MaxNativeTitleLength);
        var body = NotificationDeliveryPolicy.SanitizeForShell(request.Body, NotificationDeliveryPolicy.MaxNativeBodyLength);
        if (body.Length == 0) return false;

        var data = Data(0x10); // NIF_INFO
        data.Title = title.Length > 0 ? title : "WinCore Manager";
        data.Info = body;
        var flags = request.Icon switch
        {
            TrayNotificationIcon.Warning => NiifWarning,
            TrayNotificationIcon.Error => NiifError,
            _ => NiifInfo,
        };
        flags |= NiifRespectQuietTime;
        if (request.Silent) flags |= NiifNoSound;
        data.InfoFlags = flags;

        _balloon.MarkOperational(request.OperationId);
        // Acceptance by the Shell does not imply that Windows displayed the notification.
        if (ShellNotify(Modify, ref data)) return true;
        _balloon.Clear();
        return false;
    }

    internal static string MenuLabel(TrayCommand command, bool widgetActive) => command switch
    {
        TrayCommand.Open => "Tray.Open",
        TrayCommand.ToggleWidget => widgetActive ? "Tray.DisableWidget" : "Tray.EnableWidget",
        TrayCommand.Settings => "Message.Settings",
        TrayCommand.Exit => "Tray.Exit",
        _ => throw new ArgumentOutOfRangeException(nameof(command))
    };

    private nint HandleMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (_registered && _taskbarCreated != 0 && message == _taskbarCreated)
        {
            _registered = false;
            _balloon.Clear();
            if (!TryRegister()) Queue(_unavailable);
        }
        if (message != Callback || !_registered) return 0;
        var callback = unchecked((uint)(long)lParam);
        if (_version4 ? callback >> 16 != IconId : wParam != IconId) return 0;
        var code = callback & 0xffff;
        if (code is BalloonHide or BalloonTimeout)
            _balloon.Clear();
        else if (code == BalloonClick)
        {
            var (isBackgroundNotice, operationalClick) = _balloon.HandleClick();
            if (isBackgroundNotice) Queue(() => _execute(TrayCommand.Open));
            else if (operationalClick is not null) Queue(() => BalloonActivated?.Invoke(operationalClick));
        }
        else if (code is LeftDoubleClick or KeySelect)
            Queue(() => _execute(TrayCommand.Open));
        else if (_version4 ? code == ContextMenu : code == RightButtonUp)
        {
            var coordinates = unchecked((int)(long)wParam);
            var anchor = new NativePoint { X = (short)coordinates, Y = (short)(coordinates >> 16) };
            if ((!_version4 || (anchor.X == -1 && anchor.Y == -1)) && !GetCursorPos(out anchor)) return 0;
            ShowMenu(hwnd, anchor);
        }
        handled = true;
        return 0;
    }

    private void Queue(Action action) => _source.Dispatcher.BeginInvoke(DispatcherPriority.Normal,
        new Action(() => { if (!_disposed) action(); }));

    private void ShowMenu(nint hwnd, NativePoint point)
    {
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        uint selected;
        try
        {
            var widgetActive = _widgetActive();
            foreach (var command in Enum.GetValues<TrayCommand>())
            {
                // The separator keeps the destructive command apart from the three navigation commands.
                if (command == TrayCommand.Exit && !AppendMenu(menu, 0x0800, 0, null)) return;
                if (!InsertItem(menu, command, LocalizationService.Current[MenuLabel(command, widgetActive)])) return;
            }
            _ = SetMenuDefaultItem(menu, (uint)TrayCommand.Open, 0); // bold: the same action as a double click
            _ = SetForegroundWindow(hwnd);
            selected = TrackPopupMenu(menu, 0x0100 | 0x0002, point.X, point.Y, 0, hwnd, 0);
            _ = PostMessage(hwnd, 0, 0, 0); // Let the notification-area menu dismiss correctly.
            var data = Data(0);
            if (_registered) _ = ShellNotify(SetFocus, ref data);
        }
        finally { _ = DestroyMenu(menu); }
        if (selected is >= (uint)TrayCommand.Open and <= (uint)TrayCommand.Exit)
            Queue(() => _execute((TrayCommand)selected));
    }

    private bool InsertItem(nint menu, TrayCommand command, string text)
    {
        var buffer = Marshal.StringToHGlobalUni(text);
        try
        {
            var bitmap = MenuBitmap(command);
            var item = new MenuItemInfo
            {
                Size = (uint)Marshal.SizeOf<MenuItemInfo>(), Mask = 0x02 | 0x40 | (bitmap != 0 ? 0x80u : 0), // ID | STRING | BITMAP
                Id = (uint)command, TypeData = buffer, Bitmap = bitmap
            };
            return InsertMenuItem(menu, 0xFFFFFFFF, true, ref item);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // Menu glyphs reuse the application's line icons in a mid-tone blue that reads on both the light and dark native menu.
    private nint MenuBitmap(TrayCommand command)
    {
        if (SystemParameters.HighContrast) return 0;
        if (_menuBitmaps.TryGetValue(command, out var cached)) return cached;
        nint bitmap = 0;
        try
        {
            var key = command switch
            {
                TrayCommand.Open => "Icon.Computer", TrayCommand.ToggleWidget => "Icon.Sensor",
                TrayCommand.Settings => "Icon.Settings", _ => "Icon.Power"
            };
            if (Application.Current?.TryFindResource(key) is Geometry geometry)
            {
                var size = Math.Max(16, GetSystemMetrics(49)); // SM_CXSMICON
                var brush = new SolidColorBrush(Color.FromRgb(0x2F, 0x8F, 0xE8));
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.PushTransform(new ScaleTransform(size / 26d, size / 26d));
                    context.PushTransform(new TranslateTransform(1, 1));
                    context.DrawGeometry(null, new Pen(brush, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, geometry);
                }
                var target = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                target.Render(visual);
                var info = new BitmapInfoHeader { Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(), Width = size, Height = -size, Planes = 1, BitCount = 32 };
                bitmap = CreateDIBSection(0, ref info, 0, out var bits, 0, 0);
                if (bitmap != 0 && bits != 0) target.CopyPixels(Int32Rect.Empty, bits, size * size * 4, size * 4);
                else if (bitmap != 0) { _ = DeleteObject(bitmap); bitmap = 0; }
            }
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            bitmap = 0; // The menu stays fully usable without glyphs.
        }
        _menuBitmaps[command] = bitmap;
        return bitmap;
    }

    private NotifyData Data(uint flags) => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyData>(), Window = _source.Handle, Id = IconId, Flags = flags
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_registered)
        {
            var data = Data(0);
            _ = ShellNotify(Delete, ref data);
            _registered = false;
        }
        try
        {
            _source.RemoveHook(HandleMessage);
            _source.Dispose();
        }
        finally
        {
            if (_icon != 0) _ = DestroyIcon(_icon);
            foreach (var bitmap in _menuBitmaps.Values)
                if (bitmap != 0) _ = DeleteObject(bitmap);
            _menuBitmaps.Clear();
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, CallbackMessage;
        internal nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
        internal uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
        internal uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string Title;
        internal uint InfoFlags;
        internal Guid Guid;
        internal nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { internal int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MenuItemInfo
    {
        internal uint Size, Mask, Type, State, Id;
        internal nint SubMenu, CheckedBitmap, UncheckedBitmap, ItemData, TypeData;
        internal uint Cch;
        internal nint Bitmap;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        internal uint Size;
        internal int Width, Height;
        internal ushort Planes, BitCount;
        internal uint Compression, ImageSize;
        internal int XPelsPerMeter, YPelsPerMeter;
        internal uint ColorsUsed, ColorsImportant;
    }

    [LibraryImport("user32.dll", EntryPoint = "InsertMenuItemW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InsertMenuItem(nint menu, uint position, [MarshalAs(UnmanagedType.Bool)] bool byPosition, ref MenuItemInfo item);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetMenuDefaultItem(nint menu, uint item, uint byPosition);
    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);
    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint hdc, ref BitmapInfoHeader info, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint handle);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotify(uint message, ref NotifyData data);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RegisterWindowMessage(string name);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, uint message, nint wParam, nint lParam);
    [LibraryImport("user32.dll")]
    private static partial nint CopyIcon(nint icon);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);
    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenu(nint menu, uint flags, nuint id, string? text);
    [LibraryImport("user32.dll")]
    private static partial uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint bounds);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);
}
