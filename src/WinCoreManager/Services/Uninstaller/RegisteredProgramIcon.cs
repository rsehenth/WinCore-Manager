using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal static class RegisteredProgramIcon
{
    internal static Task<BitmapSource?> ReadAsync(string registration, CancellationToken token) =>
        Task.Run(() => Read(registration, token), token);

    internal static bool TryParse(string registration, out string path, out int index)
    {
        path = "";
        index = 0;
        if (registration.Length is < 1 or > 1024 || registration.Any(char.IsControl)) return false;

        var value = Environment.ExpandEnvironmentVariables(registration.Trim());
        var comma = value.LastIndexOf(',');
        if (comma > 0 && int.TryParse(value.AsSpan(comma + 1).Trim(), System.Globalization.CultureInfo.InvariantCulture, out var parsed))
        {
            value = value[..comma].TrimEnd();
            index = parsed;
        }

        if (value is ['"', .., '"']) value = value[1..^1];
        if (value.Contains('"') || !StartupPaths.TryLocalPath(value, out path)) return false;
        return Path.GetExtension(path).ToUpperInvariant() is ".EXE" or ".ICO";
    }

    private static BitmapSource? Read(string registration, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!TryParse(registration, out var path, out var index) || !StartupPaths.IsSafeFile(path)) return null;
        try
        {
            if (Environment.IsPrivilegedProcess && !MachineUninstallPolicy.IsProtectedImagePath(path)) return null;
            using var pins = new WindowsStartupFileMove.DirectoryPins();
            pins.Pin(Path.GetDirectoryName(path)!);
            using var file = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
            if (ExtractIconExW(path, index, out var icon, 0, 1) != 1 || icon == 0) return null;
            try
            {
                var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
                image.Freeze();
                return image;
            }
            finally { _ = DestroyIcon(icon); }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint ExtractIconExW(string file, int index, out nint large, nint small, uint count);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);
}
