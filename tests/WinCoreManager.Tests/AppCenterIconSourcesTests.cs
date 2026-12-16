using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Tests;

// Contratos das fontes oficiais de ícones da Central de Apps: cada aplicativo do catálogo tem
// um recurso do próprio editor (mesmo domínio da página oficial) ou está declarado aqui como
// fallback documentado. Cobrir um novo app sem fonte oficial é decisão explícita, nunca acidental.
public sealed class AppCenterIconSourcesTests
{
    // Aplicativos sem fonte remota usam arte local ou o recurso próprio do VSCodium.
    private static readonly string[] WithoutRemoteSource =
        ["adwcleaner", "directx", "epic", "github-cli", "klite", "marktext", "rufus", "ventoy", "signal", "tor-browser", "vc-aio", "soulseek", "vscode", "vscodium", "xna",
         "desktop8", "desktop10", "desktop11", "docker", "nvidia", "openbot", "python", "qoder", "windirstat"];

    [Fact]
    public void Catalog_ids_without_official_source_are_exactly_the_documented_fallbacks()
    {
        var catalog = EssentialAppCatalog.Apps.Select(app => app.Id).ToHashSet(StringComparer.Ordinal);
        var withoutSource = catalog.Except(AppCenterIcons.OfficialSources.Keys, StringComparer.Ordinal).Order().ToArray();
        Assert.Equal(WithoutRemoteSource.Order().ToArray(), withoutSource);
    }

    [Fact]
    public Task Apps_without_remote_source_have_local_art() => WpfTestThread.Run(() =>
    {
        foreach (var id in WithoutRemoteSource.Except((string[])["vscodium"]).Except(AppCenterLocalLogoAssetsTests.WithoutArtIds))
            Assert.NotNull(EssentialApp.BundledArt(id));
        return Task.CompletedTask;
    });

    [Fact]
    public void Official_sources_stay_inside_the_catalog_and_are_direct_https_icon_files()
    {
        var catalog = EssentialAppCatalog.Apps.Select(app => app.Id).ToHashSet(StringComparer.Ordinal);
        Assert.Subset(catalog, AppCenterIcons.OfficialSources.Keys.ToHashSet());
        // CDNs oficiais que servem o arquivo sem extensão no caminho: avatar da conta da AMD
        // no GitHub e logos de produtos publicados nos metadados da Microsoft Store.
        var extensionlessHosts = new[] { "avatars.githubusercontent.com", "store-images.s-microsoft.com" };
        foreach (var (id, url) in AppCenterIcons.OfficialSources)
        {
            var uri = new Uri(url);
            Assert.True(Uri.TryCreate(url, UriKind.Absolute, out _) && uri.Scheme == Uri.UriSchemeHttps, url);
            Assert.Equal("", uri.Fragment);
            // O cliente não segue redirecionamentos: a URL precisa servir o arquivo direto.
            Assert.True(uri.AbsolutePath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ||
                uri.AbsolutePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                extensionlessHosts.Contains(uri.Host), url);
        }
    }

    [Fact]
    public void Remote_service_layer_covers_54_of_the_77_catalog_apps()
    {
        // Camada de serviço (fontes remotas + VSCodium), sem contar a arte local da interface.
        var real = AppCenterIcons.OfficialSources.Keys.Append("vscodium").Distinct(StringComparer.Ordinal).Count();
        Assert.Equal(77, EssentialAppCatalog.Apps.Count);
        Assert.Equal(54, real);
    }

    [Fact]
    public void Remote_local_and_vscodium_art_cover_the_catalog()
    {
        // A união das fontes locais e remotas cobre todo o catálogo.
        var remote = AppCenterIcons.OfficialSources.Keys.ToArray();
        var local = AppCenterLocalLogoAssetsTests.LocalLogoIds;
        var withoutArt = AppCenterLocalLogoAssetsTests.WithoutArtIds;
        Assert.Equal(53, remote.Length);
        Assert.Equal(49, local.Length);
        Assert.Equal(8, withoutArt.Length);
        Assert.Equal(34, remote.Intersect(local, StringComparer.Ordinal).Count());
        Assert.Equal(EssentialAppCatalog.Apps.Select(app => app.Id)
                .Order(StringComparer.Ordinal),
            remote.Union(local).Union(withoutArt).Append("vscodium").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Refresh_downloads_each_official_icon_once_and_navigation_stays_offline()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.IconSources." + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new IconHandler(HttpStatusCode.OK, Png64());
            using var http = new HttpClient(handler);
            var store = new FunctionalStateStore(root);
            var icons = new AppCenterIcons(store, http);
            foreach (var id in AppCenterIcons.OfficialSources.Keys)
                Assert.Null(await icons.ReadOfflineAsync(id, default));
            Assert.Equal(0, handler.Requests);
            await icons.CacheAllAsync(default);
            Assert.Equal(AppCenterIcons.OfficialSources.Count, handler.Requests);

            // Reabrir a Central (nova instância, cache persistido) não abre conexão alguma.
            var offline = new AppCenterIcons(new FunctionalStateStore(root), http);
            foreach (var app in EssentialAppCatalog.Apps.Where(app => AppCenterIcons.OfficialSources.ContainsKey(app.Id)))
                Assert.NotNull(await offline.ReadOfflineAsync(app.Id, default));
            Assert.Equal(AppCenterIcons.OfficialSources.Count, handler.Requests);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public Task Refresh_only_downloads_remote_icons_without_readable_bundled_art() => WpfTestThread.Run(async () =>
    {
        var root = Directory.CreateTempSubdirectory("WinCore.IconSources.").FullName;
        try
        {
            using var handler = new IconHandler(HttpStatusCode.OK, Png64());
            using var http = new HttpClient(handler);
            var icons = new AppCenterIcons(new FunctionalStateStore(root), http);
            var bundled = EssentialAppCatalog.Apps.Where(app => EssentialApp.BundledArt(app.Id) is not null)
                .Select(app => app.Id).ToHashSet(StringComparer.Ordinal);
            Assert.Equal(50, bundled.Count);
            Assert.NotNull(await icons.ReadOfflineAsync("vscodium", default));
            Assert.Equal(35, AppCenterIcons.OfficialSources.Keys.Count(bundled.Contains));

            await icons.CacheAllAsync(default, id => EssentialApp.BundledArt(id) is not null);

            Assert.Equal(18, handler.Requests);
            foreach (var id in AppCenterIcons.OfficialSources.Keys.Where(id => !bundled.Contains(id)))
                Assert.NotNull(await icons.ReadOfflineAsync(id, default));
            Assert.Equal(18, handler.Requests);
        }
        finally { Directory.Delete(root, recursive: true); }
    });

    [Fact]
    public async Task Offline_instance_never_downloads_during_refresh_or_navigation()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.IconSources." + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new IconHandler(HttpStatusCode.OK, Png64());
            using var http = new HttpClient(handler);
            var icons = new AppCenterIcons(new FunctionalStateStore(root));
            await icons.CacheAllAsync(default);
            foreach (var app in EssentialAppCatalog.Apps) await icons.ReadOfflineAsync(app.Id, default);
            Assert.Equal(0, handler.Requests);
            // O recurso incorporado autorizado continua disponível sem rede.
            Assert.NotNull(await icons.ReadOfflineAsync("vscodium", default));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Apps_without_remote_source_never_use_the_network()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.IconSources." + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new IconHandler(HttpStatusCode.OK, Png64());
            using var http = new HttpClient(handler);
            var icons = new AppCenterIcons(new FunctionalStateStore(root), http);
            foreach (var id in WithoutRemoteSource.Except((string[])["vscodium"]))
                Assert.Null(await icons.ReadOfflineAsync(id, default));
            Assert.Equal(0, handler.Requests);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Icon_format_is_detected_by_content_not_by_url_extension()
    {
        // WhatsApp publica PNG em URL .ico: escolher o decodificador pela extensão reprovava
        // o ícone; a assinatura validada dos bytes decide.
        var root = Path.Combine(Path.GetTempPath(), "WinCore.IconSources." + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new IconHandler(HttpStatusCode.OK, Png64());
            using var http = new HttpClient(handler);
            var icons = new AppCenterIcons(new FunctionalStateStore(root), http);
            var icon = await icons.ReadAsync("whatsapp", default);
            Assert.NotNull(icon);
            Assert.Equal(64, icon!.PixelWidth);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invalid_or_oversized_icons_are_not_persisted(bool oversized)
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.IconSources." + Guid.NewGuid().ToString("N"));
        try
        {
            var body = oversized ? new byte[192 * 1024 + 1] : Png64()[..24];
            using var handler = new IconHandler(HttpStatusCode.OK, body);
            using var http = new HttpClient(handler);
            var icons = new AppCenterIcons(new FunctionalStateStore(root), http);
            Assert.Null(await icons.ReadAsync("whatsapp", default));
            Assert.Null(await icons.ReadAsync("whatsapp", default));
            Assert.Equal(1, handler.Requests);
            var reopened = new AppCenterIcons(new FunctionalStateStore(root));
            Assert.Null(await reopened.ReadOfflineAsync("whatsapp", default));
            Assert.False(File.Exists(Path.Combine(root, "whatsapp.json")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static byte[] Png64()
    {
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(64, 64, 96, 96,
            PixelFormats.Bgra32, null, new byte[64 * 64 * 4], 64 * 4)));
        encoder.Save(png);
        return png.ToArray();
    }

    private sealed class IconHandler(HttpStatusCode status, byte[] body) : HttpMessageHandler
    {
        private int _requests;

        public int Requests => _requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref _requests);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
        }
    }
}
