using System.Buffers.Binary;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

/*
 * Ícone de pacotes AppX/MSIX lido do manifesto e dos assets do pacote, somente leitura.
 * Resolve a aplicação específica (Application Id) — nunca o primeiro VisualElements de um
 * manifesto com várias aplicações — e escolhe a variante física do logo entre scale-*,
 * targetsize-*, altform-* e contrast-*, que nem sempre existe com o nome declarado.
 * Não altera permissões da pasta WindowsApps: apenas lê arquivos de pastas de pacote conhecidas.
 */
internal static partial class PackagedProgramIcon
{
    internal static Task<BitmapSource?> ReadAsync(string location, CancellationToken token) =>
        ReadAsync(location, applicationId: null, packageFamilyName: null, darkTheme: ThemeResources.Current == AppTheme.Dark, token);

    internal static Task<BitmapSource?> ReadAsync(string location, string? applicationId, CancellationToken token) =>
        ReadAsync(location, applicationId, packageFamilyName: null, darkTheme: ThemeResources.Current == AppTheme.Dark, token);

    internal static Task<BitmapSource?> ReadAsync(string location, string? applicationId, string? packageFamilyName,
        bool darkTheme, CancellationToken token) =>
        Task.Run(() => Read(location, applicationId, packageFamilyName, darkTheme, token), token);

    private static BitmapSource? Read(string location, string? applicationId, string? packageFamilyName,
        bool darkTheme, CancellationToken token)
    {
        if (!StartupPaths.TryLocalPath(location, out var root) || !StartupPaths.IsSafeDirectory(root)) return null;
        try
        {
            var manifest = Path.Combine(root, "AppxManifest.xml");
            if (!StartupPaths.IsSafeFile(manifest)) return null;
            // Pastas de pacote em C:\Program Files\WindowsApps não abrem handle de diretório para
            // usuários comuns (nem de leitura de atributos): o pin é best-effort aqui. A operação é
            // somente leitura e o OpenVerifiedFileForRead revalida o arquivo na abertura.
            using var rootPin = TryPin(root);
            var document = LoadManifest(manifest);
            foreach (var relative in LogoCandidates(document, applicationId))
            {
                token.ThrowIfCancellationRequested();
                var image = ReadLogo(root, relative, darkTheme, token);
                if (image is not null) return image;
            }

            // Pacotes com AllowExternalContent (ex.: Copilot/OfficeHub) ou recursos em PRI podem
            // ter o ícone resolvido apenas pelo shell via shell:AppsFolder\<AUMID>.
            token.ThrowIfCancellationRequested();
            var family = WindowsAppIcon.ValidPackageFamilyName(packageFamilyName)
                ? packageFamilyName
                : DerivePackageFamilyName(document, root);
            var resolvedAppId = SelectedApplicationId(document, applicationId);
            if (family is not null && resolvedAppId is not null)
                return WindowsAppIcon.TryReadAumid(family, resolvedAppId);
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is XmlException or FormatException or NotSupportedException) { }
        return null;
    }

    internal static string? SelectedApplicationId(XDocument document, string? applicationId)
    {
        var visual = document.Descendants().Where(node => node.Name.LocalName == "Application")
            .Select(app => (Id: (string?)app.Attribute("Id"),
                Elements: app.Elements().FirstOrDefault(node => node.Name.LocalName == "VisualElements")))
            .Where(app => app.Elements is not null && app.Id is { Length: > 0 })
            .ToArray();
        if (visual.Length == 0) return null;
        if (applicationId is { Length: > 0 } id)
            return visual.FirstOrDefault(app => string.Equals(app.Id, id, StringComparison.OrdinalIgnoreCase)).Id;
        if (visual.Length == 1) return visual[0].Id;
        var primary = visual.Where(app => !string.Equals(
            (string?)app.Elements!.Attribute("AppListEntry"), "none", StringComparison.OrdinalIgnoreCase)).ToArray();
        return primary.Length == 1 ? primary[0].Id : null;
    }

    private static string? DerivePackageFamilyName(XDocument document, string root)
    {
        var identityName = document.Descendants().FirstOrDefault(node => node.Name.LocalName == "Identity")?.Attribute("Name")?.Value;
        if (string.IsNullOrWhiteSpace(identityName)) return null;
        var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
        var underscore = folderName.LastIndexOf('_');
        if (underscore < 0 || folderName.Length - underscore - 1 != 13) return null;
        var candidate = $"{identityName}_{folderName[(underscore + 1)..]}";
        return WindowsAppIcon.ValidPackageFamilyName(candidate) ? candidate : null;
    }

    private static IDisposable? TryPin(string path)
    {
        try
        {
            var pin = new WindowsStartupFileMove.DirectoryPins();
            pin.Pin(path);
            return pin;
        }
        // Somente a negação de acesso da raiz WindowsApps (ACL do TrustedInstaller) abre mão do
        // pin: a leitura é somente leitura e o OpenVerifiedFileForRead revalida o arquivo na
        // abertura. Qualquer outra falha do pin — reparse point detectado em um pai, caminho
        // inválido — continua reproando a leitura, preservando a proteção original.
        catch (Exception ex) when (ex is UnauthorizedAccessException ||
            ex is System.ComponentModel.Win32Exception { NativeErrorCode: 5 })
        {
            return null;
        }
    }

    /// <summary>Logos declarados em ordem de preferência: Square44x44 e Square150x150 da aplicação
    /// selecionada, depois o logo do pacote. Aplicações sem VisualElements não são consideradas;
    /// várias aplicações visuais sem um Application Id conhecido não resolvem por adivinhação.</summary>
    internal static IEnumerable<string> LogoCandidates(XDocument document, string? applicationId)
    {
        var visual = document.Descendants().Where(node => node.Name.LocalName == "Application")
            .Select(app => (Id: (string?)app.Attribute("Id"),
                Elements: app.Elements().FirstOrDefault(node => node.Name.LocalName == "VisualElements")))
            .Where(app => app.Elements is not null)
            .ToArray();
        if (visual.Length > 0)
        {
            var selected = applicationId is { Length: > 0 } id
                ? visual.FirstOrDefault(app => string.Equals(app.Id, id, StringComparison.OrdinalIgnoreCase))
                : visual.Length == 1 ? visual[0]
                : visual.Where(app => !string.Equals(
                    (string?)app.Elements!.Attribute("AppListEntry"), "none", StringComparison.OrdinalIgnoreCase))
                    .ToArray() is [var singlePrimary] ? singlePrimary : default;
            if (selected.Elements is { } elements)
            {
                foreach (var logo in new[] { "Square44x44Logo", "Square150x150Logo" })
                    if (elements.Attribute(logo)?.Value is { Length: > 0 } value)
                        yield return value;
            }
        }
        if (document.Descendants().FirstOrDefault(node => node.Name.LocalName == "Logo")?.Value is { Length: > 0 } packageLogo)
            yield return packageLogo;
    }

    /// <summary>Lê a variante mais adequada do logo declarado. O nome no manifesto é a base do
    /// recurso — o arquivo físico pode ser base.png, base.scale-200.png, base.targetsize-48.png etc.</summary>
    private static BitmapSource? ReadLogo(string root, string declared, bool darkTheme, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(declared) || declared.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) ||
            Path.IsPathRooted(declared)) return null;
        var folderRoot = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        var basePath = Path.GetFullPath(Path.Combine(folderRoot, declared.Replace('/', '\\')));
        if (!basePath.StartsWith(folderRoot, StringComparison.OrdinalIgnoreCase) ||
            !StartupPaths.TryLocalPath(basePath, out basePath)) return null;
        var folder = Path.GetDirectoryName(basePath);
        if (folder is null || !StartupPaths.IsSafeDirectory(folder)) return null;
        using var imagePin = TryPin(folder);
        foreach (var candidate in Variants(folder, ResourceBaseName(Path.GetFileNameWithoutExtension(basePath)), darkTheme))
        {
            token.ThrowIfCancellationRequested();
            if (!StartupPaths.IsSafeFile(candidate)) continue;
            var bitmap = ReadPng(candidate);
            if (bitmap is not null) return bitmap;
        }
        return null;
    }

    /// <summary>Variantes existentes do recurso, da melhor para a pior: 200% de escala, tamanho
    /// alvo próximo à exibição, base sem qualificador; altform-unplated/lightunplated conforme o
    /// tema e variantes de contraste/idioma por último.</summary>
    internal static IReadOnlyList<string> Variants(string folder, string baseName, bool darkTheme = true)
    {
        List<(string Path, int Score)> found = [];
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, baseName + ".*"))
            {
                if (found.Count >= 128) break;
                var qualifiers = ResourceQualifiers(Path.GetFileNameWithoutExtension(file));
                found.Add((file, qualifiers is { Length: > 0 } ? VariantScore(qualifiers, darkTheme) : 54));
            }
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return []; }
        return [.. found.OrderByDescending(item => item.Score).ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Path)];
    }

    /// <summary>Base do recurso: remove qualificadores declarados no próprio nome do manifesto
    /// (ex.: "Logo.targetsize-24.png" declara o mesmo recurso que "Logo.png").</summary>
    internal static string ResourceBaseName(string name)
    {
        var match = Qualified().Match(name);
        return match.Success ? match.Groups["base"].Value : name;
    }

    private static string[]? ResourceQualifiers(string name)
    {
        var match = Qualified().Match(name);
        return match.Success ? match.Groups["q"].Value.Split('_') : null;
    }

    [GeneratedRegex(@"^(?<base>.+?)\.(?<q>(?:scale|targetsize|contrast|altform|lang)-[A-Za-z0-9-]+(?:_(?:scale|targetsize|contrast|altform|lang)-[A-Za-z0-9-]+)*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Qualified();

    private static int VariantScore(string[] qualifiers, bool darkTheme)
    {
        var score = 0;
        foreach (var qualifier in qualifiers)
        {
            var stem = qualifier;
            string? value = null;
            var dash = qualifier.IndexOf('-');
            if (dash > 0) { stem = qualifier[..dash]; value = qualifier[(dash + 1)..]; }
            score += stem.ToLowerInvariant() switch
            {
                "scale" => value switch { "200" => 60, "100" => 55, "125" or "150" => 52, "400" => 40, _ => 30 },
                "targetsize" => int.TryParse(value, out var size) && size is >= 48 and <= 96 ? 58
                    : size is > 96 and <= 256 ? 50 : 35,
                "altform" => value?.ToLowerInvariant() switch
                {
                    "unplated" => darkTheme ? 10 : -10,
                    "lightunplated" or "darkunplated" => darkTheme ? -10 : 10,
                    _ => 0,
                },
                "contrast" => -50,
                "lang" => -25,
                _ => 0,
            };
        }
        return score;
    }

    // Callers validate and pin the package folder first.
    internal static XDocument LoadManifest(string manifest)
    {
        using var manifestStream = WindowsStartupFileMove.OpenVerifiedFileForRead(manifest);
        using var xml = XmlReader.Create(manifestStream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 1024 * 1024,
        });
        return XDocument.Load(xml);
    }

    private static BitmapSource? ReadPng(string path)
    {
        using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(path);
        Span<byte> header = stackalloc byte[24];
        if (stream.Length is < 24 or > 1024 * 1024 || stream.ReadAtLeast(header, header.Length, false) != header.Length ||
            !header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) || !header[12..16].SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(header[16..20]) is 0 or > 1024 ||
            BinaryPrimitives.ReadUInt32BigEndian(header[20..24]) is 0 or > 1024) return null;
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 96;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
