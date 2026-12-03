using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Tests;

public sealed class AppCenterExpansionIconTests
{
    [Fact]
    public async Task Vscodium_icon_is_decoded_and_reused_from_memory_and_disk()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.ExpansionIcon." + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new IconHandler(HttpStatusCode.OK, IconBytes());
            using var http = new HttpClient(handler);
            var store = new FunctionalStateStore(root);
            var icons = new AppCenterIcons(store, http);

            var icon = await icons.ReadAsync("vscodium", default);
            Assert.NotNull(icon);
            Assert.True(icon.IsFrozen);
            Assert.Equal(64, icon.PixelWidth);
            Assert.Same(icon, await icons.ReadAsync("vscodium", default));
            Assert.NotNull(await new AppCenterIcons(store, http).ReadAsync("vscodium", default));
            Assert.Equal(1, handler.Requests);
            Assert.Equal("raw.githubusercontent.com", handler.LastUri?.Host);
            Assert.EndsWith("/src/stable/resources/win32/code.ico", handler.LastUri?.AbsolutePath);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Missing_icon_uses_negative_cache_and_allows_fallback()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.ExpansionIcon." + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new IconHandler(HttpStatusCode.NotFound, []);
            using var http = new HttpClient(handler);
            var icons = new AppCenterIcons(new FunctionalStateStore(root), http);
            Assert.Null(await icons.ReadAsync("vscodium", default));
            Assert.Null(await icons.ReadAsync("vscodium", default));
            Assert.Equal(1, handler.Requests);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static byte[] IconBytes()
    {
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(64, 64, 96, 96,
            PixelFormats.Bgra32, null, new byte[64 * 64 * 4], 64 * 4)));
        encoder.Save(png);
        var pixels = png.ToArray();
        using var ico = new MemoryStream();
        using var writer = new BinaryWriter(ico);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)1);
        writer.Write((byte)64);
        writer.Write((byte)64);
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(pixels.Length);
        writer.Write(22);
        writer.Write(pixels);
        return ico.ToArray();
    }

    private sealed class IconHandler(HttpStatusCode status, byte[] body) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public Uri? LastUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            LastUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
        }
    }
}
