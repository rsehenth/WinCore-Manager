using System.Buffers.Binary;
using System.IO;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal static class PackagedProgramIcon
{
    internal static Task<BitmapSource?> ReadAsync(string location, CancellationToken token) =>
        Task.Run(() => Read(location, token), token);

    private static BitmapSource? Read(string location, CancellationToken token)
    {
        if (!StartupPaths.TryLocalPath(location, out var root) || !StartupPaths.IsSafeDirectory(root)) return null;
        try
        {
            var manifest = Path.Combine(root, "AppxManifest.xml");
            if (!StartupPaths.IsSafeFile(manifest)) return null;
            using var rootPin = new WindowsStartupFileMove.DirectoryPins();
            rootPin.Pin(root);
            var document = LoadManifest(manifest);
            var logo = document.Descendants().FirstOrDefault(node => node.Name.LocalName == "VisualElements")
                ?.Attribute("Square44x44Logo")?.Value
                ?? document.Descendants().FirstOrDefault(node => node.Name.LocalName == "Logo")?.Value;
            if (string.IsNullOrWhiteSpace(logo) || Path.IsPathRooted(logo) ||
                !Path.GetExtension(logo).Equals(".png", StringComparison.OrdinalIgnoreCase)) return null;
            var folderRoot = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
            var imagePath = Path.GetFullPath(Path.Combine(folderRoot, logo));
            if (!imagePath.StartsWith(folderRoot, StringComparison.OrdinalIgnoreCase) ||
                !StartupPaths.TryLocalPath(imagePath, out imagePath)) return null;
            var folder = Path.GetDirectoryName(imagePath)!;
            if (!StartupPaths.IsSafeDirectory(folder)) return null;
            using var imagePin = new WindowsStartupFileMove.DirectoryPins();
            imagePin.Pin(folder);
            var stem = Path.GetFileNameWithoutExtension(imagePath);
            foreach (var candidate in new[] { imagePath, Path.Combine(folder, stem + ".targetsize-48.png"),
                Path.Combine(folder, stem + ".scale-100.png"), Path.Combine(folder, stem + ".scale-200.png") })
            {
                token.ThrowIfCancellationRequested();
                if (!StartupPaths.IsSafeFile(candidate)) continue;
                if (Environment.IsPrivilegedProcess && !MachineUninstallPolicy.IsProtectedImagePath(candidate)) continue;
                var bitmap = ReadPng(candidate);
                if (bitmap is not null) return bitmap;
            }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is XmlException or FormatException or NotSupportedException) { }
        return null;
    }

    // Callers validate and pin the package folder first.
    internal static XDocument LoadManifest(string manifest)
    {
        using var manifestStream = WindowsStartupFileMove.OpenVerifiedFileForRead(manifest);
        using var xml = XmlReader.Create(manifestStream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 1024 * 1024,
        });
        return XDocument.Load(xml);
    }

    private static BitmapSource? ReadPng(string path)
    {
        using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
        Span<byte> header = stackalloc byte[24];
        if (stream.Length is < 24 or > 512 * 1024 || stream.ReadAtLeast(header, header.Length, false) != header.Length ||
            !header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) || !header[12..16].SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(header[16..20]) is 0 or > 512 ||
            BinaryPrimitives.ReadUInt32BigEndian(header[20..24]) is 0 or > 512) return null;
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 64;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
