using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;
using WinCoreManager;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace VisualHarness;

/*
 * Auditoria somente leitura dos ícones (--icon-audit 1 --out <pasta>), executada sobre as linhas
 * reais das ViewModels — exatamente a mesma cadeia e o mesmo inventário que a interface apresenta:
 * Desinstalador (inventário técnico completo, com marcação de componente técnico), Inicializar
 * (Run 32/64, pastas, tarefas agendadas e Store tasks) e pacotes AppX registrados do usuário
 * (todas as classes, base idêntica em qualquer máquina e em execuções anteriores/depois).
 * Registra a fonte de cada ícone e o motivo dos monogramas. Não executa, instala ou altera nada.
 */
internal static partial class Program
{
    private sealed record Tally(int Found, int WithIcon, int Monogram, int Visible = -1, int VisibleWithIcon = -1);

    internal static async Task RunIconAuditAsync(MainWindow window, MainViewModel vm, string output)
    {
        Directory.CreateDirectory(output);
        var token = CancellationToken.None;

        var startupItem = vm.NavItems.Single(item => item.ViewModel is StartupViewModel);
        startupItem.IsSelected = true;
        if (vm.Startup.RefreshCommand.ExecutionTask is not { } startupScan)
        {
            vm.Startup.RefreshCommand.Execute(null);
            startupScan = vm.Startup.RefreshCommand.ExecutionTask;
        }
        if (startupScan is not null) await startupScan;
        await Settle(400);
        var startup = AuditStartupRows(Path.Combine(output, "audit-startup.tsv"), vm.Startup.Rows, token);

        var uninstallerItem = vm.NavItems.Single(item => item.ViewModel is UninstallersViewModel);
        uninstallerItem.IsSelected = true;
        var load = vm.Uninstallers.LoadCommand;
        if (load.ExecutionTask is not { } uninstallScan)
        {
            load.Execute(null);
            uninstallScan = load.ExecutionTask;
        }
        if (uninstallScan is not null) await uninstallScan;
        await Settle(400);
        var programs = AuditProgramRows(Path.Combine(output, "audit-programs.tsv"), vm.Uninstallers.Rows, token);

        var packages = AuditPackages(Path.Combine(output, "audit-packages.tsv"), token);

        var summary = new StringBuilder();
        summary.AppendLine($"desinstalador\t{programs.Found}\t{programs.WithIcon}\t{programs.Monogram}\t" +
            $"visiveis={programs.Visible}\tvisiveis-com-icone={programs.VisibleWithIcon}");
        summary.AppendLine($"inicializar\t{startup.Found}\t{startup.WithIcon}\t{startup.Monogram}");
        summary.AppendLine($"appx\t{packages.Found}\t{packages.WithIcon}\t{packages.Monogram}");
        File.WriteAllText(Path.Combine(output, "audit-summary.tsv"), summary.ToString());
        Console.WriteLine(summary.ToString());
        await Settle(200);
    }

    private static Tally AuditStartupRows(string file, IReadOnlyList<StartupRow> rows, CancellationToken token)
    {
        var lines = new List<string> { "estado\tnome\torigem\tfonte\tmotivo\tcomando" };
        var withIcon = 0;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            var icon = AsyncSafe(() => AppCenterIcons.ReadForDisplayAsync(null, row.IconRegistration, null, null,
                row.IconLauncher, row.IconArguments, row.PackageIconRoot, row.PackageApplicationId,
                null, row.Name, token));
            var fonte = "";
            var motivo = "";
            if (icon is not null)
            {
                fonte = row.IconRegistration is { Length: > 0 } &&
                        SyncSafe(() => RegisteredProgramIcon.ReadAsync(row.IconRegistration, token).GetAwaiter().GetResult()) is not null
                    ? "AlvoDireto"
                    : row.PackageIconRoot is { Length: > 0 } &&
                      SyncSafe(() => PackagedProgramIcon.ReadAsync(row.PackageIconRoot, row.PackageApplicationId, token).GetAwaiter().GetResult()) is not null
                        ? "Pacote"
                        : "Correlacao";
                withIcon++;
            }
            else
            {
                motivo = row.IconRegistration is { Length: > 0 } || row.PackageIconRoot is { Length: > 0 }
                    ? "candidato-sem-recurso-de-icone"
                    : row.IconLauncher is { Length: > 0 }
                        ? "aplicativo-nao-identificado-proximo-ao-launcher"
                        : "sem-fonte-de-icone";
            }
            lines.Add($"{(icon is null ? "monograma" : "icone")}\t{row.Name}\t{row.Source}\t{fonte}\t{motivo}\t{row.Entry.OriginalCommand ?? row.Location}");
        }
        File.WriteAllLines(file, lines);
        return new Tally(rows.Count, withIcon, rows.Count - withIcon);
    }

    private static Tally AuditProgramRows(string file, IReadOnlyList<UninstallerItemRow> rows, CancellationToken token)
    {
        var lines = new List<string> { "estado\tnome\ttipo\ttecnico\tfonte\tmotivo\tdisplayicon\tproducticon\tinstalllocation" };
        var withIcon = 0;
        var visible = 0;
        var visibleWithIcon = 0;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            var icon = AsyncSafe(() => AppCenterIcons.ReadForDisplayAsync(null, row.RegisteredIcon, row.ProductIcon,
                row.UninstallerIcon, null, null, row.PackageIconRoot, null, row.ProgramInstallLocation,
                row.Name, token));
            var fonte = "";
            var motivo = "";
            var rawProductIcon = "";
            if (icon is not null)
            {
                fonte = FonteIcone(row);
                withIcon++;
            }
            else
            {
                motivo = ProgramFallbackReason(row);
                if (row.Program.IsMsi && row.Program.MsiProductCode != Guid.Empty)
                    rawProductIcon = WindowsMsiInventory.ReadProductProperty(row.Program.MsiProductCode, "ProductIcon") ?? "";
            }
            var tecnico = row.IsTechnical;
            if (!tecnico)
            {
                visible++;
                if (icon is not null) visibleWithIcon++;
            }
            lines.Add($"{(icon is null ? "monograma" : "icone")}\t{row.Name}\t{row.Program.Kind}\t{(tecnico ? "sim" : "nao")}" +
                $"\t{fonte}\t{motivo}\t{row.RegisteredIcon}\t{rawProductIcon}\t{row.ProgramInstallLocation}");
        }
        File.WriteAllLines(file, lines);
        return new Tally(rows.Count, withIcon, rows.Count - withIcon) { Visible = visible, VisibleWithIcon = visibleWithIcon };
    }

    private static string FonteIcone(UninstallerItemRow row)
    {
        if (row.RegisteredIcon is { Length: > 0 } &&
            SyncSafe(() => RegisteredProgramIcon.ReadAsync(row.RegisteredIcon, CancellationToken.None).GetAwaiter().GetResult()) is not null)
            return "DisplayIcon";
        if (row.ProductIcon is { Length: > 0 } &&
            SyncSafe(() => RegisteredProgramIcon.ReadAsync(row.ProductIcon, CancellationToken.None).GetAwaiter().GetResult()) is not null)
            return "ProductIcon";
        if (row.ProgramInstallLocation is { Length: > 0 } location)
        {
            if (SyncSafe(() => ProgramIconSource.BestExecutable(location, row.Name)) is { } best &&
                SyncSafe(() => RegisteredProgramIcon.ReadAsync(best, CancellationToken.None).GetAwaiter().GetResult()) is not null)
                return "ExeProprio";
            if (SyncSafe(() => ProgramIconSource.FindExecutableNear(location, row.Name, CancellationToken.None)) is { } near &&
                SyncSafe(() => RegisteredProgramIcon.ReadAsync(near, CancellationToken.None).GetAwaiter().GetResult()) is not null)
                return "ExeSubpasta";
        }
        if (row.UninstallerIcon is { Length: > 0 } &&
            SyncSafe(() => RegisteredProgramIcon.ReadAsync(row.UninstallerIcon, CancellationToken.None).GetAwaiter().GetResult()) is not null)
            return "Desinstalador";
        if (row.PackageIconRoot is { Length: > 0 } &&
            SyncSafe(() => PackagedProgramIcon.ReadAsync(row.PackageIconRoot, CancellationToken.None).GetAwaiter().GetResult()) is not null)
            return "AppxManifest";
        return "Generico";
    }

    private static string ProgramFallbackReason(UninstallerItemRow row)
    {
        if (row.RegisteredIcon is { Length: > 0 } || row.ProgramInstallLocation is { Length: > 0 } ||
            row.UninstallerIcon is { Length: > 0 } || row.PackageIconRoot is { Length: > 0 })
            return "candidato-sem-recurso-de-icone";
        if (row.Program.IsMsi && row.Program.MsiProductCode != Guid.Empty)
            return "msi-sem-producticon-no-banco";
        return "sem-candidato-no-registro";
    }

    // Inventário AppX completo do usuário (todas as classes de pacote), base fixa de comparação —
    // independente do catálogo opcional que a interface de "Aplicativos do Windows" apresenta.
    private static Tally AuditPackages(string file, CancellationToken token)
    {
        var script = OfficialAppx.LoadAppx + """

            try {
                $rows = @(Get-AppxPackage -PackageTypeFilter Main,Framework,Resource,Bundle,Optional -ErrorAction Stop |
                    ForEach-Object { [pscustomobject]@{
                        Family = [string]$_.PackageFamilyName
                        FullName = [string]$_.PackageFullName
                        InstallLocation = [string]$_.InstallLocation
                    } })
                ConvertTo-Json -InputObject @{ Rows = $rows } -Depth 3 -Compress
            } catch { exit 21 }
            """;
        var lines = new List<string> { "estado\tfamilia\tmotivo\tlocal" };
        var result = ProcessRunner.RunAsync(OfficialAppx.CreateStartInfo(script), cancellationToken: token)
            .GetAwaiter().GetResult();
        var parsed = result is { StartFailed: false, Cancelled: false, Interrupted: false, HasExitCode: true, ExitCode: 0 }
            ? JsonDocument.Parse(string.Join("", result.Output)).RootElement.GetProperty("Rows")
            : (JsonElement?)null;
        if (parsed is null)
        {
            File.WriteAllLines(file, [.. lines, "monograma\t<falha-no-inventario-appx>\tscript\t"]);
            return new Tally(0, 0, 0);
        }
        var withIcon = 0;
        var total = 0;
        foreach (var element in parsed.Value.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            var family = element.GetProperty("Family").GetString() ?? "";
            var location = element.GetProperty("InstallLocation").GetString();
            if (string.IsNullOrEmpty(location))
            {
                lines.Add($"sem-local\t{family}\tpacote-sem-pasta-de-instalacao\t");
                continue;
            }
            total++;
            var (icon, reason) = PackageWithReason(location, token);
            if (icon is not null) withIcon++;
            lines.Add($"{(icon is null ? "monograma" : "icone")}\t{family}\t{reason}\t{location}");
        }
        File.WriteAllLines(file, lines);
        return new Tally(total, withIcon, total - withIcon);
    }

    private static (BitmapSource?, string) PackageWithReason(string location, CancellationToken token)
    {
        try
        {
            if (!StartupPaths.TryLocalPath(location, out var root)) return (null, "caminho-local-recusado");
            if (!StartupPaths.IsSafeDirectory(root)) return (null, "pasta-insegura");
            var manifest = Path.Combine(root, "AppxManifest.xml");
            if (!StartupPaths.IsSafeFile(manifest)) return (null, "manifesto-inseguro");
            var document = PackagedProgramIcon.LoadManifest(manifest);
            var candidates = PackagedProgramIcon.LogoCandidates(document, null).Take(2).ToArray();
            if (candidates.Length == 0) return (null, "sem-logo-no-manifesto");
            var icon = PackagedProgramIcon.ReadAsync(location, CancellationToken.None).GetAwaiter().GetResult();
            return icon is null
                ? (null, "logo-nao-resolveu: " + string.Join(" | ", candidates))
                : (icon, "ok");
        }
        catch (Exception ex)
        {
            return (null, "excecao: " + ex.GetType().Name + " " + ex.Message[..Math.Min(120, ex.Message.Length)]);
        }
    }

    private static BitmapSource? AsyncSafe(Func<Task<BitmapSource?>> action)
    {
        try { return action().GetAwaiter().GetResult(); }
        catch { return null; }
    }

    private static T? SyncSafe<T>(Func<T?> action)
    {
        try { return action(); }
        catch { return default; }
    }
}
