using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal static class WindowsAppIcon
{
    internal static Task<BitmapSource?> ReadAsync(WindowsAppRow row, CancellationToken token) =>
        IsPackageApplication(row.Family, row.IconIdentity)
            ? Task.Run(() => Read(row.IconIdentity!), token)
            : Task.FromResult<BitmapSource?>(null);

    internal static bool IsPackageApplication(string family, string? identity)
    {
        if (OptionalWindowsApps.Find(family) is null || identity is null ||
            !identity.StartsWith(family + "!", StringComparison.OrdinalIgnoreCase)) return false;
        var id = identity.AsSpan(family.Length + 1);
        if (id.Length is 0 or > 64) return false;
        foreach (var ch in id)
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '.') return false;
        return true;
    }

    private static BitmapSource? Read(string identity)
    {
        const uint multithreaded = 0;
        const uint iconOnly = 0x4;
        var initialized = CoInitializeEx(0, multithreaded);
        if (initialized < 0) return null;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + identity, 0, in iid, out var factory) < 0 ||
                factory is null) return null;
            try
            {
                if (factory.GetImage(new(64, 64), iconOnly, out var handle) < 0 || handle == 0) return null;
                try
                {
                    var bitmap = Imaging.CreateBitmapSourceFromHBitmap(handle, 0, Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    bitmap.Freeze();
                    return bitmap;
                }
                finally { _ = DeleteObject(handle); }
            }
            finally { _ = Marshal.ReleaseComObject(factory); }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is COMException or NotSupportedException)
        {
            return null;
        }
        finally { CoUninitialize(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct ImageSize(int Width, int Height);

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(ImageSize size, uint flags, out nint bitmap);
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHCreateItemFromParsingName(string parsingName, nint binding, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? factory);

    [DllImport("ole32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoInitializeEx(nint reserved, uint apartment);

    [DllImport("ole32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CoUninitialize();

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint handle);
}
