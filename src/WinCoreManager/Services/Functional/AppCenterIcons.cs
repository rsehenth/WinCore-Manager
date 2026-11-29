using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Functional;

internal sealed class AppCenterIcons(FunctionalStateStore store, HttpClient? client = null)
{
    private const int MaximumBytes = 192 * 1024;
    private static readonly HttpClient DefaultClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.None,
    }) { Timeout = TimeSpan.FromSeconds(12) };

    private static readonly IReadOnlyDictionary<string, string> Sources = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["desktop8"] = "https://dotnet.microsoft.com/favicon.ico",
        ["desktop10"] = "https://dotnet.microsoft.com/favicon.ico",
        ["klite"] = "https://www.codecguide.com/mpc_logo.png",
        ["git"] = "https://git-scm.com/images/logos/downloads/Git-Icon-1788C.png",
        ["vscode"] = "https://raw.githubusercontent.com/microsoft/vscode/main/resources/win32/code.ico",
        ["nodejs"] = "https://nodejs.org/static/images/favicons/favicon.png",
        ["windirstat"] = "https://windirstat.net/favicon.ico",
        ["winrar"] = "https://www.win-rar.com/favicon.ico",
    };

    private sealed record IconCache(DateTimeOffset ReadAt, int Width, int Height, byte[] Pixels);
    private sealed record Entry(DateTimeOffset Expires, BitmapSource? Source);
    private readonly HttpClient _client = client ?? DefaultClient;
    private readonly ConcurrentDictionary<string, Entry> _cache = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1);

    internal async Task<BitmapSource?> ReadAsync(string id, CancellationToken token)
    {
        if (!Sources.TryGetValue(id, out var url)) return null;
        if (_cache.TryGetValue(id, out var existing) && existing.Expires > DateTimeOffset.UtcNow) return existing.Source;
        await _gate.WaitAsync(token);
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
                var image = await Task.Run(() => Decode(bytes, url.EndsWith(".ico", StringComparison.Ordinal)), token);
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
        }
        finally { _gate.Release(); }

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
