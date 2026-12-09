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
    private sealed record Tally(
        int Found, int Original, int GenericFallback, int Monogram,
        int Visible = -1, int VisibleOriginal = -1, int VisibleGeneric = -1, int VisibleMonogram = -1);

    internal static async Task RunIconAuditAsync(MainWindow window, MainViewModel vm, string output)
    {
        Directory.CreateDirectory(output);
        var token = CancellationToken.None;
        var perf = new StringBuilder("metrica\tvalor").AppendLine();
        var proc = System.Diagnostics.Process.GetCurrentProcess();

        var swStartupPage = System.Diagnostics.Stopwatch.StartNew();
        var startupItem = vm.NavItems.Single(item => item.ViewModel is StartupViewModel);
        startupItem.IsSelected = true;
        if (vm.Startup.RefreshCommand.ExecutionTask is not { } startupScan)
        {
            vm.Startup.RefreshCommand.Execute(null);
            startupScan = vm.Startup.RefreshCommand.ExecutionTask;
        }
        if (startupScan is not null) await startupScan;
        await Settle(400);
        swStartupPage.Stop();

        AppCenterIcons.ClearLocalCache();
        var swStartupCold = System.Diagnostics.Stopwatch.StartNew();
        var startup = AuditStartupRows(Path.Combine(output, "audit-startup.tsv"), vm.Startup.Rows, token);
        swStartupCold.Stop();
        var swStartupWarm = System.Diagnostics.Stopwatch.StartNew();
        _ = AuditStartupRows(Path.Combine(output, "audit-startup-warm.tsv"), vm.Startup.Rows, token);
        swStartupWarm.Stop();
        File.Delete(Path.Combine(output, "audit-startup-warm.tsv"));

        var swUninstallPage = System.Diagnostics.Stopwatch.StartNew();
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
        swUninstallPage.Stop();

        AppCenterIcons.ClearLocalCache();
        var swProgramsCold = System.Diagnostics.Stopwatch.StartNew();
        var programs = AuditProgramRows(Path.Combine(output, "audit-programs.tsv"), vm.Uninstallers.Rows, token);
        swProgramsCold.Stop();
        var swProgramsWarm = System.Diagnostics.Stopwatch.StartNew();
        _ = AuditProgramRows(Path.Combine(output, "audit-programs-warm.tsv"), vm.Uninstallers.Rows, token);
        swProgramsWarm.Stop();
        File.Delete(Path.Combine(output, "audit-programs-warm.tsv"));

        var (packages, mainPackagesTotal, mainPackagesIcon) = AuditPackages(Path.Combine(output, "audit-packages.tsv"), token);

        proc.Refresh();
        perf.AppendLine($"startup_page_ms\t{swStartupPage.ElapsedMilliseconds}");
        perf.AppendLine($"startup_icons_cold_ms\t{swStartupCold.ElapsedMilliseconds}");
        perf.AppendLine($"startup_icons_warm_ms\t{swStartupWarm.ElapsedMilliseconds}");
        perf.AppendLine($"uninstallers_page_ms\t{swUninstallPage.ElapsedMilliseconds}");
        perf.AppendLine($"uninstallers_icons_cold_ms\t{swProgramsCold.ElapsedMilliseconds}");
        perf.AppendLine($"uninstallers_icons_warm_ms\t{swProgramsWarm.ElapsedMilliseconds}");
        perf.AppendLine($"process_handles\t{proc.HandleCount}");
        perf.AppendLine($"process_private_mb\t{proc.PrivateMemorySize64 / (1024 * 1024)}");
        perf.AppendLine($"local_cache_count\t{AppCenterIcons.LocalCacheCount}");
        File.WriteAllText(Path.Combine(output, "audit-perf.tsv"), perf.ToString());

        var summary = new StringBuilder();
        summary.AppendLine($"desinstalador\ttotal={programs.Found}\toriginal={programs.Original}\tgenerico={programs.GenericFallback}\tmonograma={programs.Monogram}\t" +
            $"visiveis={programs.Visible}\tvisiveis-original={programs.VisibleOriginal}\tvisiveis-generico={programs.VisibleGeneric}\tvisiveis-monograma={programs.VisibleMonogram}");
        summary.AppendLine($"inicializar\ttotal={startup.Found}\toriginal={startup.Original}\tgenerico={startup.GenericFallback}\tmonograma={startup.Monogram}");
        summary.AppendLine($"appx\ttotal={packages.Found}\toriginal={packages.Original}\tmonograma={packages.Monogram}\tmain-total={mainPackagesTotal}\tmain-original={mainPackagesIcon}");
        File.WriteAllText(Path.Combine(output, "audit-summary.tsv"), summary.ToString());
        Console.WriteLine(summary.ToString());
        Console.WriteLine(perf.ToString());
        await Settle(200);
    }

    private static Tally AuditStartupRows(string file, IReadOnlyList<StartupRow> rows, CancellationToken token)
    {
        var lines = new List<string> { "estado\tnome\torigem\tfonte\tmotivo\tcomando" };
        var original = 0;
        var generic = 0;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            var resolved = AsyncSafeResult(() => AppCenterIcons.ResolveWithKindAsync(null, row.IconRegistration,
                row.IconFallback, null, row.IconLauncher, row.IconArguments, row.PackageIconRoot,
                row.PackageApplicationId, row.PackageFamilyName, null, row.Name, allowGenericFallback: false, token));
            var estado = resolved.Kind switch
            {
                AppCenterIcons.IconResolutionKind.Original => "original",
                AppCenterIcons.IconResolutionKind.GenericFallback => "generico",
                _ => "monograma",
            };
            if (resolved.Kind == AppCenterIcons.IconResolutionKind.Original) original++;
            else if (resolved.Kind == AppCenterIcons.IconResolutionKind.GenericFallback) generic++;

            var motivo = resolved.Kind == AppCenterIcons.IconResolutionKind.Original ? ""
                : row.IconRegistration is { Length: > 0 } || row.PackageIconRoot is { Length: > 0 }
                    ? "candidato-sem-recurso-de-icone"
                    : row.IconLauncher is { Length: > 0 }
                        ? "aplicativo-nao-identificado-proximo-ao-launcher"
                        : "sem-fonte-de-icone";
            lines.Add($"{estado}\t{row.Name}\t{row.Source}\t{resolved.SourceStage}\t{motivo}\t{row.Entry.OriginalCommand ?? row.Location}");
        }
        File.WriteAllLines(file, lines);
        return new Tally(rows.Count, original, generic, rows.Count - original - generic);
    }

    private static Tally AuditProgramRows(string file, IReadOnlyList<UninstallerItemRow> rows, CancellationToken token)
    {
        var lines = new List<string> { "estado\tnome\ttipo\ttecnico\tfonte\tmotivo\tdisplayicon\tproducticon\tinstalllocation" };
        var original = 0;
        var generic = 0;
        var visible = 0;
        var visibleOriginal = 0;
        var visibleGeneric = 0;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            row.WarmIconSources();
            var resolved = AsyncSafeResult(() => AppCenterIcons.ResolveWithKindAsync(null, row.RegisteredIcon,
                row.ProductIcon, row.UninstallerIcon, null, null, row.PackageIconRoot, null, null,
                row.ProgramInstallLocation, row.Name, allowGenericFallback: true, token));
            var estado = resolved.Kind switch
            {
                AppCenterIcons.IconResolutionKind.Original => "original",
                AppCenterIcons.IconResolutionKind.GenericFallback => "generico",
                _ => "monograma",
            };
            if (resolved.Kind == AppCenterIcons.IconResolutionKind.Original) original++;
            else if (resolved.Kind == AppCenterIcons.IconResolutionKind.GenericFallback) generic++;

            var motivo = "";
            var rawProductIcon = row.ProductIcon ?? "";
            if (resolved.Kind != AppCenterIcons.IconResolutionKind.Original)
                motivo = ProgramFallbackReason(row);

            var tecnico = row.IsTechnical;
            if (!tecnico)
            {
                visible++;
                if (resolved.Kind == AppCenterIcons.IconResolutionKind.Original) visibleOriginal++;
                else if (resolved.Kind == AppCenterIcons.IconResolutionKind.GenericFallback) visibleGeneric++;
            }
            lines.Add($"{estado}\t{row.Name}\t{row.Program.Kind}\t{(tecnico ? "sim" : "nao")}" +
                $"\t{resolved.SourceStage}\t{motivo}\t{row.RegisteredIcon}\t{rawProductIcon}\t{row.ProgramInstallLocation}");
        }
        File.WriteAllLines(file, lines);
        return new Tally(rows.Count, original, generic, rows.Count - original - generic)
        {
            Visible = visible,
            VisibleOriginal = visibleOriginal,
            VisibleGeneric = visibleGeneric,
            VisibleMonogram = visible - visibleOriginal - visibleGeneric,
        };
    }

    private static string ProgramFallbackReason(UninstallerItemRow row)
    {
        if (row.PackageIconRoot is { Length: > 0 })
            return "appx-sem-asset-ou-logo-ausente";
        if (row.RegisteredIcon is { Length: > 0 } || row.ProductIcon is { Length: > 0 } ||
            row.UninstallerIcon is { Length: > 0 } || row.ProgramInstallLocation is { Length: > 0 })
            return "candidato-sem-recurso-de-icone";
        if (row.Program.IsMsi && row.Program.MsiProductCode != Guid.Empty)
            return "msi-sem-producticon-no-banco";
        return "sem-candidato-no-registro";
    }

    // Inventário AppX completo do usuário (todas as classes de pacote), base fixa de comparação —
    // independente do catálogo opcional que a interface de "Aplicativos do Windows" apresenta.
    private static (Tally All, int MainTotal, int MainWithIcon) AuditPackages(string file, CancellationToken token)
    {
        var script = OfficialAppx.LoadAppx + """

            try {
                $rows = @(Get-AppxPackage -PackageTypeFilter Main,Framework,Resource,Bundle,Optional -ErrorAction Stop |
                    ForEach-Object { [pscustomobject]@{
                        Family = [string]$_.PackageFamilyName
                        FullName = [string]$_.PackageFullName
                        InstallLocation = [string]$_.InstallLocation
                        IsFramework = [bool]$_.IsFramework
                        IsResource = [bool]$_.IsResourcePackage
                        IsBundle = [bool]$_.IsBundle
                    } })
                ConvertTo-Json -InputObject @{ Rows = $rows } -Depth 3 -Compress
            } catch { exit 21 }
            """;
        var lines = new List<string> { "estado\tfamilia\tclasse\tmotivo\tlocal" };
        var result = ProcessRunner.RunAsync(OfficialAppx.CreateStartInfo(script), cancellationToken: token)
            .GetAwaiter().GetResult();
        var parsed = result is { StartFailed: false, Cancelled: false, Interrupted: false, HasExitCode: true, ExitCode: 0 }
            ? JsonDocument.Parse(string.Join("", result.Output)).RootElement.GetProperty("Rows")
            : (JsonElement?)null;
        if (parsed is null)
        {
            File.WriteAllLines(file, [.. lines, "monograma\t<falha-no-inventario-appx>\t\tscript\t"]);
            return (new Tally(0, 0, 0, 0), 0, 0);
        }
        var withIcon = 0;
        var total = 0;
        var mainTotal = 0;
        var mainWithIcon = 0;
        foreach (var element in parsed.Value.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            var family = element.GetProperty("Family").GetString() ?? "";
            var location = element.GetProperty("InstallLocation").GetString();
            var isMain = !element.GetProperty("IsFramework").GetBoolean()
                && !element.GetProperty("IsResource").GetBoolean()
                && !element.GetProperty("IsBundle").GetBoolean();
            var classe = isMain ? "Main" : "Aux";
            if (string.IsNullOrEmpty(location))
            {
                lines.Add($"sem-local\t{family}\t{classe}\tpacote-sem-pasta-de-instalacao\t");
                continue;
            }
            total++;
            if (isMain) mainTotal++;
            var (icon, reason) = PackageWithReason(location, family, token);
            if (icon is not null)
            {
                withIcon++;
                if (isMain) mainWithIcon++;
            }
            lines.Add($"{(icon is null ? "monograma" : "original")}\t{family}\t{classe}\t{reason}\t{location}");
        }
        File.WriteAllLines(file, lines);
        return (new Tally(total, withIcon, 0, total - withIcon), mainTotal, mainWithIcon);
    }

    private static (BitmapSource?, string) PackageWithReason(string location, string family, CancellationToken token)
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
            var icon = PackagedProgramIcon.ReadAsync(location, null, family, ThemeResources.Current == AppTheme.Dark, CancellationToken.None)
                .GetAwaiter().GetResult();
            return icon is null
                ? (null, "logo-nao-resolveu: " + string.Join(" | ", candidates))
                : (icon, "ok");
        }
        catch (Exception ex)
        {
            return (null, "excecao: " + ex.GetType().Name + " " + ex.Message[..Math.Min(120, ex.Message.Length)]);
        }
    }

    private static AppCenterIcons.ResolvedIconResult AsyncSafeResult(Func<Task<AppCenterIcons.ResolvedIconResult>> action)
    {
        try { return action().GetAwaiter().GetResult(); }
        catch { return new(null, AppCenterIcons.IconResolutionKind.None, "Erro"); }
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
