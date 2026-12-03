using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

// Medição da cobertura de ícones da Central de Apps com a mesma cadeia do produto:
// instalação identificada → recurso incorporado → cache local validado → fonte remota oficial
// (somente no Atualizar) → fallback vetorial. Ative com WINCORE_PROBE_FUNCTIONAL_READS=1
// (o CI padrão permanece sem rede/sistema). Os TSVs ficam em %TEMP% para diagnóstico.
public sealed class AppCenterIconCoverageProbeTests
{
    private static bool Enabled => Environment.GetEnvironmentVariable("WINCORE_PROBE_FUNCTIONAL_READS") == "1";

    [Fact]
    public async Task Clean_installation_with_network_resolves_official_icons()
    {
        if (!Enabled) return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var root = Path.Combine(Path.GetTempPath(), "WinCore.IconProbe." + Guid.NewGuid().ToString("N"));
        try
        {
            var icons = AppCenterIcons.CreateOnline(new FunctionalStateStore(root));
            await icons.CacheAllAsync(deadline.Token);
            var (report, real) = await Measure(icons, deadline.Token, reportInstalled: false);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "wincore-appcenter-icon-coverage-clean.tsv"), report.ToString());
            Assert.True(real >= 65, $"esperava ≥65 de 72 logos reais em instalação limpa com rede; obtive {real}");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Clean_installation_offline_shows_only_the_embedded_icon()
    {
        if (!Enabled) return;
        var root = Path.Combine(Path.GetTempPath(), "WinCore.IconProbe." + Guid.NewGuid().ToString("N"));
        try
        {
            // Loja vazia e sem rede: navegação offline resolve apenas o recurso incorporado
            // autorizado; todo o resto permanece no fallback vetorial, sem nenhuma conexão.
            var icons = new AppCenterIcons(new FunctionalStateStore(root));
            var resolved = new List<string>();
            foreach (var app in EssentialAppCatalog.Apps)
                if (await icons.ReadOfflineAsync(app.Id, default) is not null) resolved.Add(app.Id);
            File.WriteAllLines(Path.Combine(Path.GetTempPath(), "wincore-appcenter-icon-coverage-offline.tsv"),
                ["id", .. resolved]);
            Assert.Equal(["vscodium"], resolved);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Machine_with_installed_apps_resolves_icons_from_installations_first()
    {
        if (!Enabled) return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var root = Path.Combine(Path.GetTempPath(), "WinCore.IconProbe." + Guid.NewGuid().ToString("N"));
        try
        {
            var icons = AppCenterIcons.CreateOnline(new FunctionalStateStore(root));
            await icons.CacheAllAsync(deadline.Token);
            var inventory = new RegistryProgramScanner(new WindowsUninstallRegistryView());
            var programs = await inventory.GetInstalledProgramsAsync(deadline.Token);
            var report = new StringBuilder("estado\torigem\ticone\tid\tnome").AppendLine();
            var real = 0;
            foreach (var app in EssentialAppCatalog.Apps)
            {
                deadline.Token.ThrowIfCancellationRequested();
                var origin = "instalado";
                BitmapSource? icon = null;
                if (EssentialsViewModel.ExactIconMatch(app.ProductName, programs) is { } match)
                {
                    try { icon = await ProgramIconService.ForProgramAsync(match, deadline.Token); }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { icon = null; }
                }
                if (icon is null)
                {
                    icon = await icons.ReadOfflineAsync(app.Id, deadline.Token);
                    origin = icon is null ? "fallback"
                        : app.Id is "vc-redist" or "directx" ? "generico-editor"
                        : app.Id == "vscodium" ? "incorporado" : "remoto-oficial";
                }
                if (icon is not null && origin is not "generico-editor" and not "fallback") real++;
                report.Append(icon is null ? "fallback" : "icone").Append('\t').Append(origin).Append('\t')
                    .Append(icon is null ? "" : $"{icon.PixelWidth}x{icon.PixelHeight}").Append('\t')
                    .Append(app.Id).Append('\t').Append(app.ProductName).AppendLine();
            }
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "wincore-appcenter-icon-coverage-installed.tsv"), report.ToString());
            Assert.True(real >= 65, $"esperava ≥65 de 72 logos reais com apps instalados; obtive {real}");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<(StringBuilder Report, int Real)> Measure(AppCenterIcons icons, CancellationToken token,
        bool reportInstalled)
    {
        var report = new StringBuilder("estado\torigem\ticone\tid\tnome").AppendLine();
        var real = 0;
        foreach (var app in EssentialAppCatalog.Apps)
        {
            token.ThrowIfCancellationRequested();
            var icon = await icons.ReadOfflineAsync(app.Id, token);
            var origin = icon is null ? "fallback"
                : app.Id is "vc-redist" or "directx" ? "generico-editor"
                : app.Id == "vscodium" ? "incorporado" : "remoto-oficial";
            if (icon is not null && origin is not "generico-editor" and not "fallback") real++;
            report.Append(icon is null ? "fallback" : "icone").Append('\t').Append(origin).Append('\t')
                .Append(icon is null ? "" : $"{icon.PixelWidth}x{icon.PixelHeight}").Append('\t')
                .Append(app.Id).Append('\t').Append(app.ProductName).AppendLine();
        }
        return (report, real);
    }
}
