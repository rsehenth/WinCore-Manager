/*
 * Extração de ícones de programas — port de stellarhub/engine/removal/icons.py (StellarHub,
 * GPL-3.0, commit b06b84b5a55f82d1e78fdf18640dd835d957fe30) para a infraestrutura do WinCore.
 * Alterações: SHDefExtractIconW a 96 px (nítido em DPI alto) em vez de ExtractIconExW a 32 px; cache persistente em
 * disco com invalidação por mtime/tamanho e entrada negativa (como em icons.py get_icon);
 * nunca executa o arquivo — apenas lê recursos de ícone.
 */
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal static class RegisteredProgramIcon
{
    internal static Task<BitmapSource?> ReadAsync(string registration, CancellationToken token) =>
        Task.Run(() => Read(registration, token), token);

    internal static bool TryParse(string registration, out string path, out int index) =>
        TryParseReadable(registration, out path, out index, out var extensionless) && !extensionless;

    internal static bool TryParseReadable(string registration, out string path, out int index, out bool extensionless)
    {
        path = "";
        index = 0;
        extensionless = false;
        if (registration.Length is < 1 or > 1024 || registration.Any(char.IsControl)) return false;

        var value = Environment.ExpandEnvironmentVariables(registration.Trim());
        var comma = value.LastIndexOf(',');
        if (comma > 0 && int.TryParse(value.AsSpan(comma + 1).Trim(), CultureInfo.InvariantCulture, out var parsed))
        {
            value = value[..comma].TrimEnd();
            index = parsed;
        }

        if (value is ['"', .., '"']) value = value[1..^1];
        if (value.Contains('"') || !StartupPaths.TryLocalPath(value, out path)) return false;
        var extension = Path.GetExtension(path).ToUpperInvariant();
        if (extension is ".EXE" or ".ICO" or ".DLL" or ".CPL") return true;
        if (extension.Length == 0)
        {
            extensionless = true;
            return true;
        }
        return false;
    }

    internal static bool CanServeAsFallbackCandidate(string? registration)
    {
        if (string.IsNullOrWhiteSpace(registration) ||
            !TryParseReadable(registration, out var path, out _, out var extensionless)) return false;
        return !extensionless || (StartupPaths.IsSafeFile(path) && IsVerifiedBinaryIconContainer(path));
    }

    internal static BitmapSource? Read(string registration, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!TryParseReadable(registration, out var path, out var index, out var extensionless) ||
            !StartupPaths.IsSafeFile(path)) return null;
        var cached = ProgramIconCache.Decode(path, index, out var hit, out var negative);
        if (hit) return negative ? null : cached;
        if (extensionless && !IsVerifiedBinaryIconContainer(path)) return null;
        try
        {
            // Reading an icon resource does not execute the file — the shell renders these icons for
            // Explorer itself in every session, standard or elevated.
            var image = Extract(path, index);
            ProgramIconCache.Save(path, index, image);
            return image;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }

    internal static bool IsVerifiedBinaryIconContainer(string path)
    {
        try
        {
            using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
            Span<byte> header = stackalloc byte[4];
            if (stream.Length < 22 || stream.ReadAtLeast(header, 4, throwOnEndOfStream: false) < 4) return false;
            var isIco = header[0] == 0 && header[1] == 0 && header[2] == 1 && header[3] == 0 && stream.Length <= 16 * 1024 * 1024;
            var isPe = header[0] == (byte)'M' && header[1] == (byte)'Z' && stream.Length is >= 64 and <= 128 * 1024 * 1024;
            return isIco || isPe;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return false; }
    }

    internal static BitmapSource? Extract(string path, int index)
    {
        // 96 px: nítido em escalas de DPI altas; SHDefExtractIcon escolhe o recurso mais próximo
        // e escala — igual ao que o Explorador faz para exibições grandes.
        if (SHDefExtractIconW(path, index, 0, out var icon, 0, (96 & 0xFFFF) | (96 << 16)) != 0 || icon == 0) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally { _ = DestroyIcon(icon); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint SHDefExtractIconW(string file, int index, uint flags, out nint large, nint small, uint size);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);
}

/// <summary>Cache de ícones em disco, portado de icons.py: chave por caminho, índice, mtime e tamanho
/// (invalidação automática), arquivos vazios como entrada negativa, gravação atômica.</summary>
internal static class ProgramIconCache
{
    private static string? _directory;

    internal static void Initialize(string directory) => _directory = directory;

    /// <summary>hit=true devolve a imagem do cache; negative=true registra que o candidato não tem ícone.</summary>
    internal static BitmapSource? Decode(string path, int index, out bool hit, out bool negative)
    {
        hit = false;
        negative = false;
        var file = CachePath(path, index);
        if (file is null) return null;
        try
        {
            var data = File.ReadAllBytes(file);
            hit = true;
            negative = data.Length == 0;
            if (negative || data.Length > 512 * 1024) return null;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            using var stream = new MemoryStream(data, writable: false);
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is NotSupportedException or InvalidOperationException)
        { return null; }
    }

    internal static void Save(string path, int index, BitmapSource? image)
    {
        var file = CachePath(path, index);
        if (file is null) return;
        try
        {
            Directory.CreateDirectory(_directory!);
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            if (image is null)
            {
                File.WriteAllBytes(temp, []);
            }
            else
            {
                using var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                encoder.Save(stream);
            }
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is NotSupportedException or InvalidOperationException) { }
    }

    private static string? CachePath(string path, int index)
    {
        if (_directory is null) return null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            var key = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
                // "96" na chave invalida entradas antigas extraídas a 48 px.
                $"96|{path.ToUpperInvariant()}|{index}|{info.LastWriteTimeUtc.Ticks}|{info.Length}")));
            return Path.Combine(_directory, key + ".png");
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }
}
