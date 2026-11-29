using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NebulaFeatures.Components;

/// <summary>
/// <c>Source</c> (ícone fornecido pelo serviço) vence; senão o ícone do arquivo em <c>FilePath</c>; senão iniciais de <c>Title</c>.
/// </summary>
public partial class AppIcon : UserControl
{
    public static readonly DependencyProperty TitleProperty = Register(nameof(Title), typeof(string));
    public static readonly DependencyProperty SourceProperty = Register(nameof(Source), typeof(ImageSource));
    public static readonly DependencyProperty FilePathProperty = Register(nameof(FilePath), typeof(string));

    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public AppIcon()
    {
        InitializeComponent();
        Show();
    }

    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string? FilePath { get => (string?)GetValue(FilePathProperty); set => SetValue(FilePathProperty, value); }

    private static DependencyProperty Register(string name, Type type) => DependencyProperty.Register(name, type, typeof(AppIcon),
        new PropertyMetadata(null, (d, _) => ((AppIcon)d).Show()));

    private void Show()
    {
        var image = Source ?? FromFile(FilePath);
        Picture.Source = image;
        Monogram.Text = image is null ? Initials(Title) : "";
    }

    public static string Initials(string? title)
    {
        var words = (title ?? "").Split([' ', '.', '-', '_', '('], StringSplitOptions.RemoveEmptyEntries)
            .Where(word => char.IsLetterOrDigit(word[0])).Take(2).ToArray();
        return words.Length == 0 ? "?" : string.Concat(words.Select(word => char.ToUpperInvariant(word[0])));
    }

    /// <summary>Só arquivos locais existentes: caminho UNC ou relativo não é consultado (evita acesso à rede).</summary>
    public static ImageSource? FromFile(string? path)
    {
        if (path is null || path.Length < 3 || path[1] != ':' || !char.IsAsciiLetter(path[0])) return null;
        if (Cache.TryGetValue(path, out var cached)) return cached;
        ImageSource? image = null;
        if (new DriveInfo(path[..1]).DriveType == DriveType.Fixed && File.Exists(path))
        {
            var info = new ShellFileInfo();
            const uint icon = 0x100, large = 0x0;
            if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), icon | large) != 0 && info.Icon != 0)
            {
                try
                {
                    image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    image.Freeze();
                }
                finally { DestroyIcon(info.Icon); }
            }
        }
        // shortcut: 32 px (suficiente até 100% no bloco de 28 DIP); use SHIL_EXTRALARGE quando o borrado em 200% incomodar.
        return Cache[path] = image;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(string path, uint attributes, ref ShellFileInfo info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
}
