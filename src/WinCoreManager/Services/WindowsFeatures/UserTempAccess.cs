using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.WindowsFeatures;

internal sealed record UserTempLocation(string Sid, string Path)
{
    internal IReadOnlyList<string> ProtectedFolders { get; init; } = [];

    internal bool Protects(string path) => ProtectedFolders.Any(root =>
        string.Equals(System.IO.Path.TrimEndingDirectorySeparator(root), path, StringComparison.OrdinalIgnoreCase)
        || StartupPaths.IsWithin(path, root));
}

internal sealed class UserTempAccess(Func<UserTempLocation?>? fixture = null)
{
    private static readonly Guid LocalAppData = new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");
    private static readonly Guid[] ProtectedFolders =
    [
        new("374DE290-123F-4565-9164-39C4925E467B"), // Downloads
        new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), // Desktop
        new("FDD39AD0-238F-46AF-ADB4-6C85480369C7"), // Documents
        new("33E28130-4E1E-4676-835A-98395C3BC3BB"), // Pictures
        new("4BD8D571-6D19-48D3-BE97-422220080E43"), // Music
        new("18989B1D-99B5-455B-841C-AB7C74E4DDFC"), // Videos
        new("A52BBA46-E9E1-435F-B3D9-28DAA648C0F6"), // OneDrive
    ];

    internal T Run<T>(Func<UserTempLocation?, T> action)
    {
        if (fixture is not null) return action(fixture());

        SafeAccessTokenHandle? token = null;
        UserTempLocation? location = null;
        try
        {
            const uint access = 0x0002 | 0x0004 | 0x0008; // TOKEN_DUPLICATE | TOKEN_IMPERSONATE | TOKEN_QUERY
            token = WindowsSessionCapabilities.OpenDesktopToken(access);
            using var identity = new WindowsIdentity(token.DangerousGetHandle());
            if (Resolve(identity.User?.Value, ReadKnownFolder(LocalAppData, token)) is { } resolved)
            {
                location = resolved with
                {
                    ProtectedFolders = ProtectedFolders.Select(folder => ReadKnownFolder(folder, token))
                        .OfType<string>().ToArray(),
                };
            }
        }
        catch (Exception ex) when (Unavailable(ex)) { }

        using (token)
        {
            if (location is null || token is null) return action(null);
            var started = false;
            try
            {
                return WindowsIdentity.RunImpersonated(token, () =>
                {
                    started = true;
                    return action(location);
                });
            }
            catch (Exception ex) when (!started && Unavailable(ex)) { return action(null); }
        }
    }

    internal static UserTempLocation? Resolve(string? sid, string? localAppData) =>
        !string.IsNullOrEmpty(sid) && StartupPaths.TryLocalPath(localAppData, out var local)
            && string.Equals(Path.TrimEndingDirectorySeparator(localAppData!), Path.TrimEndingDirectorySeparator(local),
                StringComparison.OrdinalIgnoreCase)
            ? new(sid, Path.Combine(local, "Temp")) : null;

    private static bool Unavailable(Exception ex) =>
        StartupErrors.Expected(ex) || ex is InvalidOperationException or EntryPointNotFoundException;

    private static string? ReadKnownFolder(Guid folder, SafeAccessTokenHandle token)
    {
        const uint dontVerify = 0x4000;
        var result = SHGetKnownFolderPath(in folder, dontVerify, token, out var path);
        try { return result >= 0 ? Marshal.PtrToStringUni(path) : null; }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHGetKnownFolderPath(in Guid folder, uint flags, SafeAccessTokenHandle token, out nint path);
}
