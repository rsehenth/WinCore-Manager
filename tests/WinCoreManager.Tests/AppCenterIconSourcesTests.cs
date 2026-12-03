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
    // Sem logotipo real alcançável — ver docs/APPCENTER-EXPANSAO.md: vc-redist, directx e xna
    // são runtimes da Microsoft sem marca de produto publicada; epic e tor-browser só servem o
    // ícone via redirecionamento/bloqueio incompatíveis com o cliente; signal e github-cli não
    // têm variante oficial legível nos dois temas. Todos resolvem pelo ícone da instalação
    // identificada ou pelo fallback vetorial.
    private static readonly string[] DocumentedFallbacks =
        ["epic", "github-cli", "signal", "tor-browser", "vscodium", "xna"];

    [Fact]
    public void Catalog_ids_without_official_source_are_exactly_the_documented_fallbacks()
    {
        var catalog = EssentialAppCatalog.Apps.Select(app => app.Id).ToHashSet(StringComparer.Ordinal);
        var withoutSource = catalog.Except(AppCenterIcons.OfficialSources.Keys, StringComparer.Ordinal).Order().ToArray();
        Assert.Equal(DocumentedFallbacks.Order().ToArray(), withoutSource);
    }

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
    public void Real_logos_cover_at_least_65_of_the_72_catalog_apps()
    {
        // vscodium é incorporado e autorizado (MIT documentado); vc-redist e directx só têm a
        // marca genérica do editor no domínio oficial e não contam como logotipo real.
        var real = AppCenterIcons.OfficialSources.Keys
            .Except((string[])["vc-redist", "directx"], StringComparer.Ordinal).Append("vscodium").Count();
        Assert.Equal(72, EssentialAppCatalog.Apps.Count);
        Assert.True(real >= 65, $"esperava ≥65 logos reais; obtive {real}");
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
            await icons.CacheAllAsync(default);
            Assert.Equal(AppCenterIcons.OfficialSources.Count, handler.Requests);

            // Reabrir a Central (nova instância, cache persistido) não abre conexão alguma.
            var offline = new AppCenterIcons(store);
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
    public async Task Documented_fallbacks_stay_offline_without_network()
    {
        var root = Path.Combine(Path.GetTempPath(), "WinCore.IconSources." + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new IconHandler(HttpStatusCode.OK, Png64());
            using var http = new HttpClient(handler);
            var icons = new AppCenterIcons(new FunctionalStateStore(root), http);
            foreach (var id in DocumentedFallbacks.Except((string[])["vscodium"]))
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
