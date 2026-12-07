using System.Runtime.InteropServices;

// Informational UI owned by the helper. The transaction never waits for input or for its message loop.
internal sealed partial class UpdateStatusWindow : IDisposable
{
    private const uint Refresh = 0x8001;
    private const uint Stop = 0x8002;
    private readonly Thread _thread;
    private string _text;
    private uint _threadId;
    private int _closed;

    internal UpdateStatusWindow(string text)
    {
        _text = text;
        _thread = new Thread(Show) { IsBackground = true, Name = "WinCore update status" };
        _thread.Start();
    }

    internal void Report(string text)
    {
        Volatile.Write(ref _text, text);
        if (Volatile.Read(ref _threadId) is var id && id != 0) PostThreadMessageW(id, Refresh, 0, 0);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        if (Volatile.Read(ref _threadId) is var id && id != 0) PostThreadMessageW(id, Stop, 0, 0);
    }

    private void Show()
    {
        _ = PeekMessageW(out _, 0, 0, 0, 0); // Creates the message queue before publishing its address.
        Volatile.Write(ref _threadId, GetCurrentThreadId());
        try
        {
            if (Volatile.Read(ref _closed) != 0) return;
            const int width = 480, height = 104;
            if (!SystemParametersInfoW(0x0030, 0, out var area, 0)) return; // SPI_GETWORKAREA
            var window = CreateWindowExW(0x08000080, "STATIC", "WinCore Manager", 0x80C00000,
                area.Left + (area.Right - area.Left - width) / 2, area.Top + (area.Bottom - area.Top - height) / 2,
                width, height, 0, 0, 0, 0);
            if (window == 0) return;
            try
            {
                // WS_CHILD | WS_VISIBLE | SS_CENTER | SS_CENTERIMAGE
                var label = CreateWindowExW(0, "STATIC", Volatile.Read(ref _text), 0x50000201,
                    0, 0, width - 2, height - 28, window, 0, 0, 0);
                if (label == 0 || Volatile.Read(ref _closed) != 0) return;
                ShowWindow(window, 4); // SW_SHOWNOACTIVATE
                while (GetMessageW(out var message, 0, 0, 0) > 0 && Volatile.Read(ref _closed) == 0)
                {
                    if (message.Window == 0 && message.Id == Refresh) SetWindowTextW(label, Volatile.Read(ref _text));
                    else if (message.Window != 0) DispatchMessageW(in message);
                }
            }
            finally { DestroyWindow(window); }
        }
        finally { Volatile.Write(ref _threadId, 0); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle { internal int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        internal nint Window;
        internal uint Id;
        internal nuint WParam;
        internal nint LParam;
        internal uint Time;
        internal int X, Y;
        internal uint Private;
    }

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetCurrentThreadId();
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint CreateWindowExW(uint extended, string windowClass, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfoW(uint action, uint param, out Rectangle area, uint flags);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ShowWindow(nint window, int command);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DestroyWindow(nint window);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SetWindowTextW(nint window, string text);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int PeekMessageW(out Message message, nint window, uint min, uint max, uint remove);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetMessageW(out Message message, nint window, uint min, uint max);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint DispatchMessageW(in Message message);
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int PostThreadMessageW(uint thread, uint message, nuint wParam, nint lParam);
}
