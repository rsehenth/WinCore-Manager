using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Services.Functional;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class AppCenterExpansionIconTests
{
    [Fact]
    public void Installed_icon_requires_one_exact_name_and_never_a_prefix_match()
    {
        var opera = new InstalledProgram { Name = "Opera" };
        var gx = new InstalledProgram { Name = "Opera GX" };
        Assert.Same(opera, EssentialsViewModel.ExactIconMatch("opera", [opera, gx]));
        Assert.Same(gx, EssentialsViewModel.ExactIconMatch("Opera GX", [opera, gx]));
        Assert.Null(EssentialsViewModel.ExactIconMatch("Opera Browser", [opera, gx]));
        Assert.Null(EssentialsViewModel.ExactIconMatch("Opera", [opera, new() { Name = "OPERA" }]));
    }

    [Fact]
    public async Task Vscodium_icon_is_loaded_from_embedded_resource_without_network()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.ExpansionIcon." + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new IconHandler(HttpStatusCode.NotFound, []);
            using var http = new HttpClient(handler);
            var store = new FunctionalStateStore(root);
            var icons = new AppCenterIcons(store, http);

            var icon = await icons.ReadOfflineAsync("vscodium", default);
            Assert.NotNull(icon);
            Assert.True(icon.IsFrozen);
            Assert.Equal(64, icon.PixelWidth);
            Assert.Same(icon, await icons.ReadOfflineAsync("vscodium", default));
            Assert.NotNull(await new AppCenterIcons(store, http).ReadOfflineAsync("vscodium", default));
            Assert.Equal(0, handler.Requests);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Remote_cache_layer_miss_allows_fallback_without_network()
    {
        // Isola o cache remoto (ReadOfflineAsync); a arte local da interface é outra camada.
        var root = Path.Combine(Path.GetTempPath(), "WinCore.ExpansionIcon." + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new IconHandler(HttpStatusCode.NotFound, []);
            using var http = new HttpClient(handler);
            var icons = new AppCenterIcons(new FunctionalStateStore(root), http);
            Assert.Null(await icons.ReadOfflineAsync("chrome", default));
            Assert.Null(await AppCenterIcons.ReadForDisplayAsync(
                token => icons.ReadOfflineAsync("chrome", token), null, null, null,
                null, null, null, null, null, null, default));
            Assert.Equal(0, handler.Requests);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Existing_cached_icon_is_available_offline_without_network()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.ExpansionIcon." + Guid.NewGuid().ToString("N"));
        try
        {
            using var png = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(64, 64, 96, 96,
                PixelFormats.Bgra32, null, new byte[64 * 64 * 4], 64 * 4)));
            encoder.Save(png);
            using var handler = new IconHandler(HttpStatusCode.OK, png.ToArray());
            using var http = new HttpClient(handler);
            var store = new FunctionalStateStore(root);
            Assert.NotNull(await new AppCenterIcons(store, http).ReadAsync("git", default));
            Assert.Equal(1, handler.Requests);
            var offline = new AppCenterIcons(store, http);
            var cached = await offline.ReadOfflineAsync("git", default);
            Assert.NotNull(cached);
            Assert.Same(cached, await offline.ReadOfflineAsync("git", default));
            Assert.Equal(1, handler.Requests);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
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
