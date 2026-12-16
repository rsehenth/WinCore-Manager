using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

// Recursos locais da Central de Apps. O inventário histórico consta em docs/APPCENTER-ICONES-LOCAIS.md.
public sealed class AppCenterLocalLogoAssetsTests
{
    internal static readonly string[] LocalLogoIds =
    [
        "7zip", "adwcleaner", "amd", "aspnet10", "brave", "directx", "ea", "epic", "firefox", "freebuff", "github-cli",
        "gog", "inkscape", "java", "librewolf", "marktext", "mediahuman", "misterdownload", "notepad-plus-plus", "opera",
        "peazip", "postman", "signal", "slack", "teams", "teamspeak", "telegram", "thunderbird", "tor-browser",
        "tracedraw", "ubisoft", "uv", "viber", "virtualbox", "vivaldi", "vscode", "whatsapp",
        "xbox", "xna", "zen", "zoom", "framework35", "klite", "vc-aio", "soulseek", "opera-gx", "rufus", "ventoy",
        "desktop8", "desktop10", "desktop11", "docker", "nvidia", "openbot", "python", "qoder", "windirstat",
    ];

    // Dependem só da fonte remota oficial: em instalação limpa sem rede continuam no fallback vetorial.
    private static readonly string[] RemoteOnlyIds =
    [
        "arroxy", "artcraft", "battlenet", "chrome", "commandcode", "discord", "edge",
        "git", "kiro", "nextgenup", "nodejs", "obs", "opencode", "orca",
        "recordly", "steam", "webview2", "winrar",
    ];

    // IDs sem arte incorporada e sem fonte remota.
    private static readonly string[] WithoutArtIds = [];

    private const string ResourceRoot = "pack://application:,,,/WinCoreManager;component/Assets/";

    private static string LogoPath(string id) =>
        Path.Combine(BenchmarkScoringTests.RepoRoot(), "src", "WinCoreManager", "Assets", "AppLogos", id + ".png");

    [Fact]
    public void Xaml_declares_exactly_the_expected_art_keys_once_with_existing_files()
    {
        var x = (XNamespace)"http://schemas.microsoft.com/winfx/2006/xaml";
        var xaml = XDocument.Load(Path.Combine(BenchmarkScoringTests.RepoRoot(), "src", "WinCoreManager", "Themes", "Icons.xaml"));
        var art = xaml.Descendants()
            .Select(element => (Key: (string?)element.Attribute(x + "Key"), Uri: (string?)element.Attribute("UriSource")))
            .Where(entry => entry.Key?.StartsWith("Art.app.", StringComparison.Ordinal) == true)
            .ToArray();

        var expected = LocalLogoIds.ToDictionary(id => "Art.app." + id, id => $"{ResourceRoot}AppLogos/{id}.png");
        // Stirling conserva a arte anterior.
        expected["Art.app.stirling"] = ResourceRoot + "Icons/stirling_pdf.png";

        Assert.Equal(art.Length, art.Select(entry => entry.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(expected.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value)),
            art.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => (entry.Key!, entry.Uri!)));
        var folder = Path.GetDirectoryName(LogoPath("7zip"))!;
        Assert.Equal(LocalLogoIds.Select(id => id + ".png").Order(StringComparer.Ordinal),
            Directory.GetFiles(folder).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_logo_is_a_bounded_png_under_the_size_target()
    {
        foreach (var id in LocalLogoIds)
        {
            using var stream = File.OpenRead(LogoPath(id));
            var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            Assert.True(frame.PixelWidth <= (id == "opera-gx" ? 1280 : id is "rufus" or "ventoy" ? 512 : 256) && frame.PixelHeight <= (id == "opera-gx" ? 1280 : id is "rufus" or "ventoy" ? 512 : 256) && frame.PixelWidth > 0 && frame.PixelHeight > 0, id);
            var pixelsFrame = frame.Format == PixelFormats.Bgra32 ? (BitmapSource)frame : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                // Arte opaca de origem (banners .NET e quadrado NVIDIA): transparência não se aplica.
            if (id is not ("opera" or "uv" or "vc-aio" or "klite" or "framework35" or "soulseek" or "desktop8" or "desktop10" or "desktop11" or "nvidia"))
            {
                var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
                pixelsFrame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
                var alpha = Enumerable.Range(0, frame.PixelWidth * frame.PixelHeight).Select(i => pixels[i * 4 + 3]).ToArray();
                Assert.True(alpha.Any(value => value < 255) && alpha.Any(value => value == 255), id);
            }

            Assert.True(new FileInfo(LogoPath(id)).Length < (id == "ventoy" ? 256 : 200) * 1024, id);
        }
    }

    [Fact]
    public void Coverage_includes_embedded_and_remote_only_apps()
    {
        var catalog = EssentialAppCatalog.Apps.Select(app => app.Id).ToHashSet(StringComparer.Ordinal);
        var embedded = LocalLogoIds.Concat(["stirling", "vscodium"]).ToArray();
        Assert.Equal(57, LocalLogoIds.Distinct(StringComparer.Ordinal).Count());
        Assert.Subset(catalog, LocalLogoIds.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(59, embedded.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(RemoteOnlyIds.Concat(WithoutArtIds).Order(StringComparer.Ordinal),
            catalog.Except(embedded).Order(StringComparer.Ordinal));
        Assert.Subset(AppCenterIcons.OfficialSources.Keys.ToHashSet(StringComparer.Ordinal), RemoteOnlyIds.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(77, AppCenterIcons.OfficialSources.Keys.Concat(LocalLogoIds).Append("vscodium")
            .Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public Task Compiled_logos_load_from_the_assembly_and_resolve_without_network_cache_or_installation() =>
        WpfTestThread.Run(async () =>
        {
            // Sem inventário e sem serviço de ícones: só a arte incorporada pode responder.
            var model = new EssentialsViewModel(new EssentialNavigation(_ => false));
            foreach (var id in LocalLogoIds)
            {
                var uri = new Uri($"{ResourceRoot}AppLogos/{id}.png");
                var resource = Application.GetResourceStream(uri);
                Assert.True(resource is not null, id);
                using (resource!.Stream)
                using (var data = new MemoryStream())
                {
                    resource.Stream.CopyTo(data);
                    Assert.True(File.ReadAllBytes(LogoPath(id)).AsSpan().SequenceEqual(data.ToArray()), id);
                }

                var art = Assert.IsType<BitmapImage>(EssentialApp.BundledArt(id));
                Assert.Equal(uri, art.UriSource);
                // O recurso mantém o PNG original para o pacote e decodifica a resolução usada nos cartões.
                Assert.True(art.PixelWidth == 128 && art.PixelHeight > 0, id);
                Assert.Same(art, await model.LoadAppIconAsync(id, default));
                // A cadeia da Central pode consultar a arte fora da thread de interface.
                Assert.True(await Task.Run(() => EssentialApp.BundledArt(id) is { IsFrozen: true }), id);
            }

            foreach (var id in RemoteOnlyIds.Concat(WithoutArtIds).Append("vscodium"))
            {
                Assert.Null(EssentialApp.BundledArt(id));
                Assert.Null(await model.LoadAppIconAsync(id, default));
            }
        });
}
