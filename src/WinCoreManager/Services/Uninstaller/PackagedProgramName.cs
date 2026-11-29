using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

// Official name from the package manifest, resolved by Windows when it is an ms-resource reference.
// Null keeps the technical identity; nothing here invents a commercial name.
internal static class PackagedProgramName
{
    private const string Resource = "ms-resource:";

    internal static string? Read(string? location, string fullName)
    {
        if (location is null || !StartupPaths.TryLocalPath(location, out var root) || !StartupPaths.IsSafeDirectory(root)) return null;
        try
        {
            var manifest = Path.Combine(root, "AppxManifest.xml");
            if (!StartupPaths.IsSafeFile(manifest)) return null;
            using var rootPin = new WindowsStartupFileMove.DirectoryPins();
            rootPin.Pin(root);
            var value = PackagedProgramIcon.LoadManifest(manifest).Descendants()
                .FirstOrDefault(node => node.Name.LocalName == "Properties")?.Elements()
                .FirstOrDefault(node => node.Name.LocalName == "DisplayName")?.Value.Trim();
            if (string.IsNullOrEmpty(value)) return null;
            if (!value.StartsWith(Resource, StringComparison.OrdinalIgnoreCase)) return Clean(value);
            foreach (var uri in ResourceUris(fullName.Split('_')[0], value[Resource.Length..]))
                if (Clean(Resolve($"@{{{fullName}?{uri}}}")) is { } name) return name;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is XmlException or FormatException or NotSupportedException) { }
        return null;
    }

    internal static IEnumerable<string> ResourceUris(string package, string key)
    {
        if (key.StartsWith("//", StringComparison.Ordinal)) yield return Resource + key;
        else if (key.StartsWith('/')) yield return $"{Resource}//{package}{key}";
        else
        {
            yield return $"{Resource}//{package}/{(key.Contains('/') ? "" : "resources/")}{key}";
            yield return $"{Resource}//{package}/{(key.Contains('/') ? "resources/" : "")}{key}";
        }
    }

    internal static string? Clean(string? value)
    {
        value = value?.Trim();
        return value is { Length: > 0 and <= 120 } && !value.Any(char.IsControl) &&
            !value.StartsWith(Resource, StringComparison.OrdinalIgnoreCase) && !value.StartsWith("@{", StringComparison.Ordinal)
            ? value : null;
    }

    private static string? Resolve(string source)
    {
        var buffer = new StringBuilder(512);
        return SHLoadIndirectString(source, buffer, buffer.Capacity, IntPtr.Zero) == 0 ? buffer.ToString() : null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHLoadIndirectString(string source, StringBuilder output, int size, IntPtr reserved);
}
