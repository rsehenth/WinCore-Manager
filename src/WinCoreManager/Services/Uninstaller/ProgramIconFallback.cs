/*
 * Fallback de ícone genérico — port de stellarhub/engine/removal/icons.py (type_icon/_shell_png,
 * GPL-3.0, commit b06b84b5a55f82d1e78fdf18640dd835d957fe30): quando o executável de um programa
 * não tem ícone próprio (ferramentas de console, por exemplo), mostra o ícone de aplicativo que o
 * Explorador mostra para o tipo, em vez de monograma. Nunca executa o arquivo (SHGFI_USEFILEATTRIBUTES).
 */
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal static class ProgramIconFallback
{
    private static BitmapSource? _application;
    private static readonly object Gate = new();

    /// <summary>O ícone que o Explorador mostra para um aplicativo, uma única vez por sessão.</summary>
    internal static BitmapSource? ApplicationIcon()
    {
        if (_application is not null) return _application;
        lock (Gate)
        {
            if (_application is not null) return _application;
            var image = TypeIcon("x.exe");
            if (image is not null) _application = image;
            return image;
        }
    }

    private static BitmapSource? TypeIcon(string name)
    {
        try
        {
            if (SHGetFileInfoW(name, 0x80, out var info, (uint)Marshal.SizeOf<ShFileInfo>(),
                    0x4000 | 0x10) == 0) return null; // SHGFI_SYSICONINDEX | SHGFI_USEFILEATTRIBUTES
            var list = ImageList();
            if (list == 0) return null;
            var icon = ImageList_GetIcon(list, info.iIcon, 1); // ILD_TRANSPARENT
            if (icon == 0) return null;
            try
            {
                var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(48, 48));
                image.Freeze();
                return image;
            }
            finally { _ = DestroyIcon(icon); }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }

    private static nint _imageList;

    private static nint ImageList()
    {
        if (_imageList != 0) return _imageList;
        var interfaceId = SystemImageListId;
        if (SHGetImageList(2, ref interfaceId, out var list) != 0) return 0; // SHIL_EXTRALARGE
        _imageList = list;
        return _imageList;
    }

    private static readonly Guid SystemImageListId = new(0x46EB5926, 0x582E, 0x4017,
        0x9F, 0xDF, 0xE8, 0x99, 0x8D, 0xAA, 0x09, 0x50);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public nint hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SHGetFileInfoW(string path, uint attributes, out ShFileInfo info, uint size, uint flags);

    [DllImport("shell32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHGetImageList(int imageList, ref Guid interfaceId, out nint list);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint ImageList_GetIcon(nint list, int index, uint flags);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);
}
