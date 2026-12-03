using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Services.Functional;

internal sealed class AppCenterIcons(FunctionalStateStore store, HttpClient? client = null)
{
    private const int MaximumBytes = 192 * 1024;
    private static readonly HttpClient DefaultClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.None,
    })
    {
        Timeout = TimeSpan.FromSeconds(20),
        // Alguns CDNs oficiais recusam requisições sem User-Agent.
        DefaultRequestHeaders = { UserAgent = { new("WinCoreManager", GitHubReleases.InstalledVersion.ToString()) } },
    };

    private static readonly IReadOnlyDictionary<string, string> Sources = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // Ícones apenas de domínios oficiais de cada editor, com cache persistente de 7 dias e
        // cache negativo: nenhuma imagem é baixada arbitrariamente a cada abertura.
        ["desktop8"] = "https://dotnet.microsoft.com/favicon.ico",
        ["desktop10"] = "https://dotnet.microsoft.com/favicon.ico",
        ["desktop11"] = "https://dotnet.microsoft.com/favicon.ico",
        ["vc-redist"] = "https://learn.microsoft.com/favicon.ico",
        ["directx"] = "https://www.microsoft.com/favicon.ico",
        ["framework35"] = "https://dotnet.microsoft.com/favicon.ico",
        ["klite"] = "https://www.codecguide.com/mpc_logo.png",
        ["git"] = "https://git-scm.com/images/logos/downloads/Git-Icon-1788C.png",
        ["vscode"] = "https://raw.githubusercontent.com/microsoft/vscode/main/resources/win32/code.ico",
        ["nodejs"] = "https://nodejs.org/static/images/favicons/favicon.png",
        ["windirstat"] = "https://windirstat.net/favicon.ico",
        ["winrar"] = "https://www.win-rar.com/favicon.ico",
        ["python"] = "https://www.python.org/static/favicon.ico",
        ["java"] = "https://www.java.com/favicon.ico",
        ["kiro"] = "https://kiro.dev/favicon.ico",
        ["opencode"] = "https://opencode.ai/favicon.ico",
        ["qoder"] = "https://img.alicdn.com/imgextra/i4/O1CN01QkSxiCocd3D0prc8_!!6000000008124-2-tps-412-412.png",
        ["commandcode"] = "https://commandcode.ai/favicon.ico",
        ["stirling"] = "https://raw.githubusercontent.com/Stirling-Tools/Stirling-PDF/v3.5.0/app/core/src/main/resources/static/favicon-32x32.png",
        ["tracedraw"] = "https://raw.githubusercontent.com/tracedraw/tracedraw/v0.54.0/assets/icon/tracedraw.ico",
        ["misterdownload"] = "https://raw.githubusercontent.com/anefzaoui/misterdownloadmanager/v0.5.2/website/favicon.ico",
        ["artcraft"] = "https://raw.githubusercontent.com/storytold/artcraft/17ae36bca601a3617dfabb6f54bd7d7806955a15/crates/desktop/artcraft/icons/128x128.png",
        ["recordly"] = "https://raw.githubusercontent.com/webadderallorg/Recordly/5c705051908abbf1cd639535421640607afe6cb7/icons/icons/png/128x128.png",
        ["nextgenup"] = "https://raw.githubusercontent.com/riponcm/nextgenUp/a0d370eeab147f065a23e25ca70e644e11564dc0/src-tauri/icons/128x128.png",
        ["arroxy"] = "https://raw.githubusercontent.com/antonio-orionus/Arroxy/6df64a067f063c53a25c8deaca02e1345ffb1f87/flatpak/icons/128x128.png",
        ["vc-aio"] = "https://www.techpowerup.com/favicon.ico",
        ["nvidia"] = "https://www.nvidia.com/favicon.ico",
        ["amd"] = "https://avatars.githubusercontent.com/u/430818?v=4&s=64",
        ["orca"] = "https://orca.dev/favicon.ico?favicon.0b_4r1oldigkv.ico",
        ["freebuff"] = "https://freebuff.com/favicon/favicon-32x32.ico?v=2026-11-15",
    };

    private sealed record IconCache(DateTimeOffset ReadAt, int Width, int Height, byte[] Pixels);
    private sealed record Entry(DateTimeOffset Expires, BitmapSource? Source);
    private static readonly ConcurrentDictionary<(bool Package, string Path, string ApplicationId), Entry> LocalCache = new();
    private static readonly SemaphoreSlim LocalLoads = new(4);
    private readonly HttpClient _client = client ?? DefaultClient;
    private readonly ConcurrentDictionary<string, Entry> _cache = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _downloads = new(4);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _iconGates = new(StringComparer.Ordinal);

    // Cadeia de exibição única — port de icons.py get_icon/_candidates ampliada: catálogo →
    // DisplayIcon/registro → ícone do produto MSI → executável do próprio programa (raiz e
    // subpastas da instalação) → executável do comando de desinstalação → manifesto Appx →
    // correlação com o launcher da entrada de inicialização → ícone genérico apenas quando havia
    // um candidato oficial de ícone e ele falhou.
    internal static async Task<BitmapSource?> ReadForDisplayAsync(Func<CancellationToken, Task<BitmapSource?>>? catalog,
        string? registration, string? productIcon, string? uninstallerPath,
        string? launcherPath, string? launcherArguments,
        string? packageRoot, string? packageApplicationId,
        string? installLocation, string? title, CancellationToken token)
    {
        if (catalog is not null && await catalog(token).ConfigureAwait(false) is { } known) return known;
        var (installFolderIcon, hadInstallCandidate) =
            await ReadInstalledFolderIconAsync(installLocation, title, token).ConfigureAwait(false);
        return await ReadLocalAsync(registration, false, null, token).ConfigureAwait(false) ??
            await ReadLocalAsync(productIcon, false, null, token).ConfigureAwait(false) ??
            installFolderIcon ??
            await ReadLocalAsync(uninstallerPath, false, null, token).ConfigureAwait(false) ??
            await ReadLocalAsync(packageRoot, true, packageApplicationId, token).ConfigureAwait(false) ??
            // Correlação de launcher apenas quando há launcher: cadeias de programa (desinstalador
            // e inventário) passam launcherPath nulo e não reentram em ForStartupAsync — o
            // fallback pelo inventário dentro de ForStartupAsync devolve à cadeia de programa, e
            // reentrar aqui seria recursão infinita (stack overflow no Desinstalador).
            (launcherPath is { Length: > 0 }
                ? await ProgramIconService.ForStartupAsync(launcherPath, launcherArguments, title, token)
                    .ConfigureAwait(false)
                : null) ??
            // Ícone genérico de aplicativo (o mesmo que o Explorador mostra para o tipo) quando havia
            // um candidato oficial de ícone — DisplayIcon, produto, desinstalador ou executável do
            // próprio programa — e ele não trouxe recurso de ícone (port de icons.py type_icon).
            (RegisteredProgramIcon.TryParse(registration ?? "", out _, out _) ||
                RegisteredProgramIcon.TryParse(productIcon ?? "", out _, out _) ||
                RegisteredProgramIcon.TryParse(uninstallerPath ?? "", out _, out _) ||
                hadInstallCandidate
                ? await Task.Run(ProgramIconFallback.ApplicationIcon, token).ConfigureAwait(false) : null);
    }

    private static async Task<(BitmapSource? Icon, bool HadCandidate)> ReadInstalledFolderIconAsync(
        string? location, string? title, CancellationToken token)
    {
        if (location is not { Length: > 0 }) return (null, false);
        var executable = await Task.Run(() => ProgramIconSource.BestExecutable(location, title), token).ConfigureAwait(false) ??
            await Task.Run(() => ProgramIconSource.FindExecutableNear(location, title, token), token).ConfigureAwait(false);
        if (executable is null) return (null, false);
        return (await ReadLocalAsync(executable, false, null, token).ConfigureAwait(false), true);
    }

    private static async Task<BitmapSource?> ReadLocalAsync(string? path, bool package, string? applicationId,
        CancellationToken token)
    {
        if (path is not { Length: > 0 and <= 1024 }) return null;
        var key = (package, path, applicationId ?? "");
        if (LocalCache.TryGetValue(key, out var saved) && saved.Expires > DateTimeOffset.UtcNow) return saved.Source;
        await LocalLoads.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (LocalCache.TryGetValue(key, out saved) && saved.Expires > DateTimeOffset.UtcNow) return saved.Source;
            var source = await (package ? PackagedProgramIcon.ReadAsync(path, applicationId, token)
                : RegisteredProgramIcon.ReadAsync(path, token)).ConfigureAwait(false);
            if (LocalCache.Count >= 512) LocalCache.Clear();
            LocalCache[key] = new(DateTimeOffset.UtcNow.AddMinutes(source is null ? 1 : 15), source);
            return source;
        }
        finally { LocalLoads.Release(); }
    }

    // A Central de Apps usa apenas recursos incorporados ou cache já existente: abrir a página não baixa ícones.
    internal async Task<BitmapSource?> ReadOfflineAsync(string id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (id == "vscodium")
        {
            if (_cache.TryGetValue(id, out var local) && local.Source is not null) return local.Source;
            var icon = await Task.Run(() =>
            {
                using var stream = typeof(AppCenterIcons).Assembly.GetManifestResourceStream(
                    "WinCoreManager.Assets.AppCenter.vscodium.ico");
                if (stream is null || stream.Length > MaximumBytes) return null;
                using var data = new MemoryStream();
                stream.CopyTo(data);
                return Decode(data.ToArray(), ico: true);
            }, token).ConfigureAwait(false);
            if (icon is not null) _cache[id] = new(DateTimeOffset.MaxValue, icon);
            return icon;
        }
        if (!Sources.ContainsKey(id)) return null;
        if (_cache.TryGetValue(id, out var existing) && existing.Expires > DateTimeOffset.UtcNow) return existing.Source;
        var saved = await Task.Run(() => ReadSaved(id, DateTimeOffset.UtcNow), token).ConfigureAwait(false);
        _cache[id] = new(DateTimeOffset.UtcNow.Add(saved is null ? TimeSpan.FromMinutes(15) : TimeSpan.FromDays(7)), saved);
        return saved;
    }

    internal async Task<BitmapSource?> ReadAsync(string id, CancellationToken token)
    {
        if (!Sources.TryGetValue(id, out var url)) return null;
        if (_cache.TryGetValue(id, out var existing) && existing.Expires > DateTimeOffset.UtcNow) return existing.Source;
        var gate = _iconGates.GetOrAdd(id, static _ => new(1));
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (_cache.TryGetValue(id, out existing) && existing.Expires > now) return existing.Source;
            var saved = await Task.Run(() => ReadSaved(id, now), token);
            if (saved is not null)
            {
                _cache[id] = new(now.AddDays(7), saved);
                return saved;
            }

            await _downloads.WaitAsync(token).ConfigureAwait(false);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaximumBytes)
                    return Remember(null);
                await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
                using var body = new MemoryStream();
                var buffer = new byte[8192];
                int count;
                while ((count = await stream.ReadAsync(buffer, deadline.Token)) > 0)
                {
                    if (body.Length + count > MaximumBytes) return Remember(null);
                    body.Write(buffer, 0, count);
                }
                var bytes = body.ToArray();
                var image = await Task.Run(() => Decode(bytes, new Uri(url).AbsolutePath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)), token);
                if (image is not null)
                {
                    try { await Task.Run(() => Save(id, now, image), token); }
                    catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
                    { Trace.TraceWarning("App icon cache write failed for {0} ({1:X8}).", id, ex.HResult); }
                }
                return Remember(image);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Remember(null); }
            catch (Exception ex) when (ex is HttpRequestException or IOException) { return Remember(null); }
            finally { _downloads.Release(); }
        }
        finally { gate.Release(); }

        BitmapSource? Remember(BitmapSource? source)
        {
            _cache[id] = new(DateTimeOffset.UtcNow.Add(source is null ? TimeSpan.FromMinutes(15) : TimeSpan.FromDays(7)), source);
            return source;
        }
    }

    private void Save(string id, DateTimeOffset now, BitmapSource icon)
    {
        var stride = icon.PixelWidth * 4;
        var pixels = new byte[stride * icon.PixelHeight];
        icon.CopyPixels(pixels, stride, 0);
        using var held = store.Lock();
        store.Save(id, new IconCache(now, icon.PixelWidth, icon.PixelHeight, pixels), replace: true);
    }

    private BitmapSource? ReadSaved(string id, DateTimeOffset now)
    {
        try
        {
            var entry = store.Read<IconCache>(id);
            if (entry is not { Width: > 0 and <= 64, Height: > 0 and <= 64, Pixels: { } pixels } ||
                entry.ReadAt > now || now - entry.ReadAt >= TimeSpan.FromDays(7) || pixels.Length != entry.Width * entry.Height * 4)
                return null;
            var image = BitmapSource.Create(entry.Width, entry.Height, 96, 96, PixelFormats.Bgra32, null, pixels, entry.Width * 4);
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException) { return null; }
    }

    private static BitmapSource? Decode(byte[] bytes, bool ico)
    {
        if (!ValidHeader(bytes, ico)) return null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            BitmapDecoder decoder = ico
                ? new IconBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
                : new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var icon = decoder.Frames.Where(frame => frame.PixelWidth is > 0 and <= 1024 && frame.PixelHeight is > 0 and <= 1024)
                .OrderBy(frame => Math.Abs(frame.PixelWidth - 64)).FirstOrDefault();
            if (icon is null) return null;
            var factor = 64d / Math.Max(icon.PixelWidth, icon.PixelHeight);
            BitmapSource image = factor < 1 ? new TransformedBitmap(icon, new ScaleTransform(factor, factor)) : icon;
            if (image.Format != PixelFormats.Bgra32) image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is FileFormatException or NotSupportedException or ArgumentException or IOException
            or System.Runtime.InteropServices.COMException)
        { return null; }
    }

    private static bool ValidHeader(ReadOnlySpan<byte> data, bool ico)
    {
        if (!ico)
            return data.Length >= 24 && data[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
                data.Slice(12, 4).SequenceEqual("IHDR"u8) &&
                BinaryPrimitives.ReadUInt32BigEndian(data[16..]) is > 0 and <= 1024 &&
                BinaryPrimitives.ReadUInt32BigEndian(data[20..]) is > 0 and <= 1024;

        if (data.Length < 22 || !data[..4].SequenceEqual(new byte[] { 0, 0, 1, 0 })) return false;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        if (count is < 1 or > 16 || data.Length < 6 + count * 16) return false;
        for (var i = 0; i < count; i++)
        {
            var entry = data[(6 + i * 16)..];
            var size = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if (offset < 6 + count * 16 || size < 16 || (ulong)offset + size > (ulong)data.Length) return false;
            var payload = data.Slice((int)offset, (int)size);
            if (payload[0] == 137)
            {
                if (!ValidHeader(payload, ico: false)) return false;
            }
            else if (payload.Length < 40 || BinaryPrimitives.ReadUInt32LittleEndian(payload) != 40 ||
                BinaryPrimitives.ReadInt32LittleEndian(payload[4..]) is < 1 or > 256 ||
                BinaryPrimitives.ReadInt32LittleEndian(payload[8..]) is < 1 or > 512) return false;
        }
        return true;
    }
}
