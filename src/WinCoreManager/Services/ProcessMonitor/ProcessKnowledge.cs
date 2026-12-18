using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services.ProcessMonitor;

internal enum SignatureState { Unavailable, Verified, NoEmbeddedSignature, NotVerified }
internal enum Identification { Insufficient, Unidentified, Metadata, Incompatible, Windows, Application, WinCore }

internal sealed record ProcessProfile(string Name, string Kind, string Publisher, string Company, string[] Locations,
    string Reference, bool Interactive = false);

internal static class ProcessKnowledge
{
    internal const int Version = 1;
    private const string Windows = "https://learn.microsoft.com/windows/";
    private static readonly string WindowsPath = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly string[] ProgramRoots = new[] {
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }
        .OfType<string>().Where(path => Path.IsPathFullyQualified(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static readonly Dictionary<string, ProcessProfile> Profiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["explorer.exe"] = System("File Explorer", "Explorer", "explorer.exe"),
        ["svchost.exe"] = System("Service Host", "Service", @"System32\svchost.exe"),
        ["services.exe"] = System("Service Control Manager", "Service", @"System32\services.exe"),
        ["lsass.exe"] = System("Local Security Authority", "Security", @"System32\lsass.exe"),
        ["dwm.exe"] = System("Desktop Window Manager", "Driver", @"System32\dwm.exe"),
        ["wuauclt.exe"] = System("Windows Update", "Update", @"System32\wuauclt.exe"),
        ["TiWorker.exe"] = System("Windows Update", "Update", @"WinSxS\"),
        ["MsMpEng.exe"] = App("Microsoft Defender", "Defender", "Microsoft Corporation", @"Windows Defender\MsMpEng.exe",
            Windows, false, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows Defender\Platform\")),
        ["chrome.exe"] = App("Google Chrome", "Browser", "Google LLC", @"Google\Chrome\Application\chrome.exe", "https://support.google.com/chrome/"),
        ["brave.exe"] = App("Brave", "Browser", "Brave Software, Inc.", @"BraveSoftware\Brave-Browser\Application\brave.exe",
            "https://brave.com/", alternate: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"BraveSoftware\Brave-Browser\Application\brave.exe")),
        ["msedge.exe"] = App("Microsoft Edge", "Browser", "Microsoft Corporation", @"Microsoft\Edge\Application\msedge.exe", "https://support.microsoft.com/microsoft-edge"),
        ["firefox.exe"] = App("Mozilla Firefox", "Browser", "Mozilla Corporation", @"Mozilla Firefox\firefox.exe", "https://support.mozilla.org/products/firefox"),
        ["Teams.exe"] = App("Microsoft Teams", "Communication", "Microsoft Corporation", @"WindowsApps\", "https://support.microsoft.com/teams", false),
        ["Zoom.exe"] = App("Zoom Workplace", "Communication", "Zoom Communications, Inc.", @"Zoom\bin\Zoom.exe", "https://support.zoom.com/"),
        ["steam.exe"] = App("Steam", "Steam", "Valve Corp.", @"Steam\steam.exe", "https://help.steampowered.com/", false),
        ["steamwebhelper.exe"] = App("Steam WebHelper", "Steam", "Valve Corp.", @"Steam\bin\", "https://help.steampowered.com/", false),
        ["OneDrive.exe"] = App("Microsoft OneDrive", "Sync", "Microsoft Corporation", @"Microsoft OneDrive\OneDrive.exe", "https://support.microsoft.com/onedrive", false),
        ["NVIDIA Share.exe"] = App("NVIDIA Share", "Driver", "NVIDIA Corporation", @"NVIDIA Corporation\", "https://www.nvidia.com/drivers/", false),
    };

    private static ProcessProfile System(string name, string kind, string path) =>
        new(name, kind, "Microsoft Windows", "Microsoft Corporation", [Path.Combine(WindowsPath, path)], Windows);

    private static ProcessProfile App(string name, string kind, string publisher, string path, string reference,
        bool interactive = true, string? alternate = null) =>
        new(name, kind, publisher, publisher, ProgramRoots.Select(root => Path.Combine(root, path))
            .Concat(alternate is null ? [] : new[] { alternate }).ToArray(), reference, interactive);

    internal static ProcessProfile? Find(string executable) => Profiles.GetValueOrDefault(executable);

    internal static bool MatchesPath(ProcessProfile profile, string? path) => path is not null &&
        profile.Locations.Any(location => location.EndsWith('\\')
            ? path.StartsWith(location, StringComparison.OrdinalIgnoreCase)
            : path.Equals(location, StringComparison.OrdinalIgnoreCase));

    internal static bool HasExpectedDesktopPublisher(string executable, FileMetadata metadata) =>
        Find(executable) is not { Interactive: true } profile ||
        metadata.Signature == SignatureState.Verified && MatchesPublisher(profile, executable, metadata);

    private static bool MatchesPublisher(ProcessProfile profile, string executable, FileMetadata metadata) =>
        string.Equals(metadata.Publisher, profile.Publisher, StringComparison.OrdinalIgnoreCase) &&
        (string.Equals(metadata.Company, profile.Company, StringComparison.OrdinalIgnoreCase) ||
         executable.Equals("brave.exe", StringComparison.OrdinalIgnoreCase) &&
         string.Equals(metadata.Company, "Brave Software Inc.", StringComparison.OrdinalIgnoreCase));

    private static readonly string WindowsApps = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");

    internal static bool InDirectory(string path, string directory) =>
        path.StartsWith(directory + "\\", StringComparison.OrdinalIgnoreCase);

    internal static bool IsDefaultWindowsAppsPath(string path) => InDirectory(path, WindowsApps);

    internal static bool IsRegisteredWindowsAppsImage(string path, string? packageDirectory) =>
        packageDirectory is not null && IsDefaultWindowsAppsPath(packageDirectory) &&
        string.Equals(Path.GetDirectoryName(packageDirectory), WindowsApps, StringComparison.OrdinalIgnoreCase) &&
        InDirectory(path, packageDirectory);

    internal static bool IsWindowsPath(string? path) => path?.StartsWith(WindowsPath + "\\", StringComparison.OrdinalIgnoreCase) == true;

    internal static Identification Identify(string executable, string? path, FileMetadata? metadata)
    {
        if (path is null) return Identification.Insufficient;
        if (Environment.ProcessPath is { } own && path.Equals(own, StringComparison.OrdinalIgnoreCase)) return Identification.WinCore;
        var profile = Find(executable);
        if (profile is null) return metadata?.Description is not null || metadata?.Company is not null
            ? Identification.Metadata : Identification.Unidentified;
        if (!MatchesPath(profile, path) || metadata?.Signature == SignatureState.NotVerified)
            return Identification.Incompatible;
        if (metadata is not { Signature: SignatureState.Verified }) return Identification.Insufficient;
        if (!MatchesPublisher(profile, executable, metadata)) return Identification.Incompatible;
        return IsWindowsPath(path) ? Identification.Windows : Identification.Application;
    }
}

internal readonly record struct ProcessImageStamp(uint Volume, ulong FileIndex, ulong LastWrite, ulong Size, ulong Creation = 0);

internal sealed record FileMetadata(string? Description, string? Company, string? Publisher, SignatureState Signature, ImageSource? Icon)
{
    internal string? Product { get; init; }
    internal ProcessImageStamp Stamp { get; init; }
}

internal sealed class ProcessMetadata
{
    private const int Capacity = 96;
    private readonly Dictionary<CacheKey, FileMetadata> _cache = [];
    internal const int DefaultIconCapacity = 192;
    private readonly int _iconCapacity;
    private readonly Func<string, ImageSource?> _readIcon;
    private readonly Dictionary<ImageKey, LinkedListNode<(ImageKey Key, ImageSource? Icon)>> _icons = [];
    private readonly LinkedList<(ImageKey Key, ImageSource? Icon)> _iconOrder = [];
    private readonly record struct ImageKey(string Path, uint Drive, ulong File, ulong Written, ulong Size);

    internal ProcessMetadata(int iconCapacity = DefaultIconCapacity, Func<string, ImageSource?>? readIcon = null)
    {
        _iconCapacity = iconCapacity;
        _readIcon = readIcon ?? ReadIcon;
    }

    internal ImageSource? ReadProcessIcon(string path, CancellationToken token)
    {
        using var image = LocalImage.Open(path, token);
        if (image is null || !GetFileInformationByHandle(image.File, out var info)) return null;
        var key = new ImageKey(path.ToUpperInvariant(), info.Volume, Pair(info.IndexHigh, info.IndexLow),
            Pair(info.WriteHigh, info.WriteLow), Pair(info.SizeHigh, info.SizeLow));
        lock (_icons)
        {
            if (_icons.TryGetValue(key, out var hit))
            {
                if (!ReferenceEquals(hit, _iconOrder.First))
                {
                    _iconOrder.Remove(hit);
                    _iconOrder.AddFirst(hit);
                }
                return hit.Value.Icon;
            }
        }
        token.ThrowIfCancellationRequested();
        var icon = _readIcon(path);
        lock (_icons)
        {
            if (_icons.TryGetValue(key, out var existing))
            {
                if (!ReferenceEquals(existing, _iconOrder.First))
                {
                    _iconOrder.Remove(existing);
                    _iconOrder.AddFirst(existing);
                }
                return existing.Value.Icon;
            }
            if (_icons.Count >= _iconCapacity && _iconOrder.Last is { } oldest)
            {
                _iconOrder.RemoveLast();
                _icons.Remove(oldest.Value.Key);
            }
            var node = _iconOrder.AddFirst((key, icon));
            _icons[key] = node;
        }
        return icon;
    }
    private readonly record struct CacheKey(ProcessIdentity Id, string Path, uint Drive, ulong File, ulong Written, ulong Size);

    internal FileMetadata? Read(ProcessIdentity id, string? path, CancellationToken token, LocalImage? held = null)
    {
        if (path is null) return null;
        try
        {
            using var local = held is null ? LocalImage.Open(path, token) : null;
            var image = held ?? local;
            if (image is null || !GetFileInformationByHandle(image.File, out var info)) return null;
            var key = new CacheKey(id, path, info.Volume, Pair(info.IndexHigh, info.IndexLow),
                Pair(info.WriteHigh, info.WriteLow), Pair(info.SizeHigh, info.SizeLow));
            var created = Pair(info.CreationHigh, info.CreationLow);
            if (held is not null && (key.File == 0 || key.Size == 0 ||
                Math.Max(created, key.Written) > (ulong)id.Created)) return null;
            if (held is null)
                lock (_cache)
                    if (_cache.TryGetValue(key, out var cached)) return cached;
            token.ThrowIfCancellationRequested();
            var signature = held is null || ProcessKnowledge.Find(Path.GetFileName(path)) is { Interactive: true }
                ? Verify(path, image.File)
                : (State: SignatureState.Unavailable, Publisher: (string?)null);
            token.ThrowIfCancellationRequested();
            var version = FileVersionInfo.GetVersionInfo(path);
            var data = new FileMetadata(Clean(version.FileDescription), Clean(version.CompanyName), signature.Publisher,
                signature.State, null)
            {
                Product = Clean(version.ProductName),
                Stamp = new(key.Drive, key.File, key.Written, key.Size, created),
            };
            if (held is null)
                lock (_cache)
                {
                    if (_cache.Count >= Capacity) _cache.Remove(_cache.Keys.First());
                    _cache[key] = data;
                }
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.Cryptography.CryptographicException
            or System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null :
        new string(value.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).Take(180).ToArray()).Trim();

    internal sealed class LocalImage : IDisposable
    {
        private readonly List<SafeFileHandle> _handles = [];
        internal SafeFileHandle File => _handles[^1];

        internal static LocalImage? Open(string path, CancellationToken token, string? packageDirectory = null)
        {
            if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
                path.AsSpan(2).Contains(':') || path.Contains('/')) return null;
            var image = new LocalImage();
            var keep = false;
            try
            {
                if (!Path.GetFullPath(path).Equals(path, StringComparison.OrdinalIgnoreCase)) return null;
                var root = Path.GetPathRoot(path)!;
                if (new DriveInfo(root).DriveType != DriveType.Fixed) return null;
                var current = root;
                var segments = path[root.Length..].Split('\\');
                if (segments.Length > 64 || !image.Pin(current, isFile: false, out _)) return null;
                var registeredPackage = ProcessKnowledge.IsRegisteredWindowsAppsImage(path, packageDirectory);
                for (var index = 0; index < segments.Length; index++)
                {
                    token.ThrowIfCancellationRequested();
                    current = Path.Combine(current, segments[index]);
                    // The default WindowsApps container is OS-managed and can deny even
                    // attribute reads. Start pinning again at the registered package directory.
                    // The normalized final path must still match the process image.
                    if (!image.Pin(current, isFile: index == segments.Length - 1, out var accessDenied) &&
                        !(accessDenied && registeredPackage && string.Equals(Path.GetDirectoryName(packageDirectory),
                            current, StringComparison.OrdinalIgnoreCase))) return null;
                }
                keep = SamePath(image.File, path);
                return keep ? image : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
            finally { if (!keep) image.Dispose(); }
        }

        private bool Pin(string path, bool isFile, out bool accessDenied)
        {
            // Open each already anchored component without following a reparse point. While pinned
            // its path cannot be replaced and handles with write access cannot mutate its reparse data.
            // FILE_LIST_DIRECTORY makes the directory's handle participate in Windows sharing checks.
            const uint listDirectoryAndReadAttributes = 0x81, genericRead = 0x80000000;
            const uint shareRead = 1, openExisting = 3, directoryAndOpenReparsePoint = 0x02200000;
            var handle = CreateFile(@"\\?\" + path, isFile ? genericRead : listDirectoryAndReadAttributes,
                shareRead, 0, openExisting, directoryAndOpenReparsePoint, 0);
            accessDenied = handle.IsInvalid && Marshal.GetLastWin32Error() == 5;
            _handles.Add(handle);
            return !handle.IsInvalid && GetFileInformationByHandle(handle, out var info) &&
                (info.Attributes & (uint)(FileAttributes.ReparsePoint | FileAttributes.Offline)) == 0 &&
                ((info.Attributes & (uint)FileAttributes.Directory) != 0) != isFile;
        }

        public void Dispose()
        {
            for (var index = _handles.Count - 1; index >= 0; index--) _handles[index].Dispose();
        }
    }

    private static bool SamePath(SafeFileHandle file, string path)
    {
        var output = ArrayPool<char>.Shared.Rent(32768);
        try
        {
            var length = GetFinalPathNameByHandle(file, output, (uint)output.Length, 0);
            return length is > 4 and < 32768 && new string(output, 0, (int)length).Equals(@"\\?\" + path, StringComparison.OrdinalIgnoreCase);
        }
        finally { ArrayPool<char>.Shared.Return(output); }
    }

    private static ImageSource? ReadIcon(string path)
    {
        if (ExtractIconEx(path, 0, 0, out var icon, 1) == 0 || icon == 0) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16));
            image.Freeze();
            return image;
        }
        finally { DestroyIcon(icon); }
    }

    private static (SignatureState State, string? Publisher) Verify(string path, SafeFileHandle file)
    {
        var fileInfo = new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = path, File = file.DangerousGetHandle() };
        var data = new TrustData
        {
            Size = (uint)Marshal.SizeOf<TrustData>(), Ui = 2, Choice = 1, StateAction = 1, Flags = 0x1000,
            File = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>())
        };
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        Marshal.StructureToPtr(fileInfo, data.File, false);
        try
        {
            var status = WinVerifyTrust(new nint(-1), ref action, ref data);
            if (status != 0)
                return (unchecked((uint)status) == 0x800b0100 ? SignatureState.NoEmbeddedSignature : SignatureState.NotVerified, null);
            var provider = WTHelperProvDataFromStateData(data.State);
            var signer = provider == 0 ? 0 : WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            var cert = signer == 0 ? 0 : WTHelperGetProvCertFromChain(signer, 0);
            if (cert == 0) return (SignatureState.Unavailable, null);
            var context = Marshal.PtrToStructure<ProviderCertificate>(cert).Context;
            if (context == 0) return (SignatureState.Unavailable, null);
#pragma warning disable SYSLIB0057 // Windows provider returns a certificate context, not encoded certificate bytes.
            using var certificate = new X509Certificate2(context);
#pragma warning restore SYSLIB0057
            return (SignatureState.Verified, certificate.GetNameInfo(X509NameType.SimpleName, false));
        }
        finally
        {
            data.StateAction = 2;
            WinVerifyTrust(new nint(-1), ref action, ref data);
            Marshal.DestroyStructure<TrustFile>(data.File);
            Marshal.FreeHGlobal(data.File);
        }
    }

    private static ulong Pair(uint high, uint low) => ((ulong)high << 32) | low;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        internal uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh,
            Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TrustFile { internal uint Size; internal string Path; internal nint File, KnownSubject; }
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        internal uint Size;
        internal nint Policy, Sip;
        internal uint Ui, Revocation, Choice;
        internal nint File;
        internal uint StateAction;
        internal nint State, Url;
        internal uint Flags, Context;
        internal nint SignatureSettings;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProviderCertificate { internal uint Size; internal nint Context; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint size, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string path, int index, nint large, out nint small, int count);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint window, ref Guid action, ref TrustData data);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperProvDataFromStateData(nint state);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvSignerFromChain(nint provider, uint signer, bool counterSigner, uint counter);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvCertFromChain(nint signer, uint index);
}
