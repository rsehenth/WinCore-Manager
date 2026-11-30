using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;

namespace VisualHarness;

// Sonda dos cartões curados da Central de Apps: mapa WinGet verificado e carregamento real
// do ícone oficial de cada aplicativo recomendado (com cache persistente isolado da sonda).
internal static partial class Program
{
    private static int ProbeCuratedAppCenter(string path)
    {
        Directory.CreateDirectory(path);
        var icons = new AppCenterIcons(new FunctionalStateStore(Path.Combine(path, "icon-store")));
        var detected = new EssentialInstallationService().DetectAsync(CancellationToken.None).GetAwaiter().GetResult();
        var rows = new List<object>(EssentialAppCatalog.Apps.Count);
        foreach (var app in EssentialAppCatalog.Apps)
        {
            var package = AppCenterCatalog.PackageFor(app.Id);
            ImageSource? icon = null;
            string? iconError = null;
            try { icon = icons.ReadAsync(app.Id, CancellationToken.None).GetAwaiter().GetResult(); }
            catch (Exception ex) { iconError = ex.GetType().Name; }
            var bitmap = icon as BitmapSource;
            rows.Add(new
            {
                app.Id, app.ProductName,
                PackageId = package?.Id, Source = package?.Source,
                Installable = package is not null,
                LocalInventory = detected.GetValueOrDefault(app.Id)?.State.ToString(),
                IconLoaded = bitmap is not null,
                bitmap?.PixelWidth, bitmap?.PixelHeight, iconError,
            });
        }
        var file = Path.Combine(path, "appcenter-curated.json");
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(rows,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Apps: {rows.Count}; installable: {rows.Count(r => (bool)(r.GetType().GetProperty("Installable")!.GetValue(r)!))}; " +
            $"icons: {rows.Count(r => (bool)(r.GetType().GetProperty("IconLoaded")!.GetValue(r)!))}");
        Console.WriteLine($"Evidence: {file}");
        return 0;
    }
}
