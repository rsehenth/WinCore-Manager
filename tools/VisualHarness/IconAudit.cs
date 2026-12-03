using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace VisualHarness;

/*
 * Auditoria somente leitura dos ícones reais desta máquina (--icon-audit --out <pasta>):
 * inventário de desinstalação, entradas de inicialização Run/pastas e pacotes Appx, com a fonte
 * de cada ícone e o motivo dos monogramas restantes. Não executa, instala ou altera nada.
 */
internal static partial class Program
{
    internal static int AuditIcons(string output)
    {
        ProgramIconCache.Initialize(Path.Combine(output, "icon-cache"));
        var programs = AuditPrograms(Path.Combine(output, "audit-programs.tsv"));
        var startup = AuditStartup(Path.Combine(output, "audit-startup.tsv"));
        var packages = AuditPackages(Path.Combine(output, "audit-packages.tsv"), programs);
        var summary = new StringBuilder();
        summary.AppendLine($"programas\t{programs.Found}\t{programs.WithIcon}\t{programs.Fallback}\t{programs.None}");
        summary.AppendLine($"inicializacao\t{startup.Found}\t{startup.WithIcon}\t{startup.Fallback}\t{startup.None}");
        summary.AppendLine($"appx\t{packages.Found}\t{packages.WithIcon}\t{packages.Fallback}\t{packages.None}");
        File.WriteAllText(Path.Combine(output, "audit-summary.tsv"), summary.ToString());
        Console.WriteLine(summary.ToString());
        return 0;
    }

    private sealed record Tally(int Found, int WithIcon, int Fallback, int None);

    private static Tally AuditPrograms(string file)
    {
        var scanner = new RegistryProgramScanner(new WindowsUninstallRegistryView());
        var programs = Task.Run(() => scanner.GetInstalledProgramsAsync(CancellationToken.None))
            .GetAwaiter().GetResult()
            .Where(program => program.Name.Length > 0 && !program.IsUpdate).ToArray();
        var lines = new List<string> { "estado\tnome\ttipo\tlargura\tfonte\tmotivo\tdisplayicon\tinstalllocation" };
        var withIcon = 0;
        var fallback = 0;
        foreach (var program in programs)
        {
            var icon = Safe(() => ProgramIconService.ForProgramAsync(program, CancellationToken.None).GetAwaiter().GetResult());
            var source = icon is null ? null : FonteIcone(program);
            var (reason, _) = ProgramFallbackReason(program);
            if (icon is not null) withIcon++;
            else fallback++;
            lines.Add($"{(icon is null ? "monograma" : "icone")}\t{program.Name}\t{program.Kind}\t{icon?.PixelWidth ?? 0}" +
                $"\t{source ?? ""}\t{reason}\t{program.DisplayIconRegistration}\t{program.InstallLocation}");
        }
        File.WriteAllLines(file, lines);
        return new Tally(programs.Length, withIcon, fallback, 0);
    }

    /// <summary>Primeira fonte que produz ícone para o programa, na ordem da cadeia de exibição.</summary>
    private static string FonteIcone(InstalledProgram program)
    {
        if (program.DisplayIconRegistration is { Length: > 0 } registration &&
            Safe(() => RegisteredProgramIcon.ReadAsync(registration, CancellationToken.None).GetAwaiter().GetResult()) is not null)
            return "DisplayIcon";
        if (program.IsMsi && program.MsiProductCode != Guid.Empty)
        {
            var product = WindowsMsiInventory.ReadProductProperty(program.MsiProductCode, "ProductIcon");
            if (product is { Length: > 0 } && Safe(() => RegisteredProgramIcon.ReadAsync(product, CancellationToken.None).GetAwaiter().GetResult()) is not null)
                return "ProductIcon";
        }
        var location = program.InstallLocation;
        if (Safe(() => ProgramIconSource.BestExecutable(location, program.Name)) is { } best &&
            Safe(() => RegisteredProgramIcon.ReadAsync(best, CancellationToken.None).GetAwaiter().GetResult()) is not null)
            return "ExeProprio";
        if (Safe(() => ProgramIconSource.FindExecutableNear(location, program.Name, CancellationToken.None)) is { } near &&
            Safe(() => RegisteredProgramIcon.ReadAsync(near, CancellationToken.None).GetAwaiter().GetResult()) is not null)
            return "ExeSubpasta";
        if (!program.IsMsi && UninstallCommandSplitter.TrySeparate(program.UninstallString, out var command) &&
            Safe(() => RegisteredProgramIcon.ReadAsync(command.FileName, CancellationToken.None).GetAwaiter().GetResult()) is not null)
            return "Desinstalador";
        if (program.Kind == ProgramKind.StoreApp && location.Length > 0 &&
            Safe(() => PackagedProgramIcon.ReadAsync(location, CancellationToken.None).GetAwaiter().GetResult()) is not null)
            return "AppxManifest";
        return "Generico";
    }

    /// <summary>Motivo do monograma: nenhuma fonte candidata ou candidatos sem recurso de ícone.</summary>
    private static (string Reason, bool HadCandidate) ProgramFallbackReason(InstalledProgram program)
    {
        var hasRegistration = program.DisplayIconRegistration is { Length: > 0 };
        var hasLocation = program.InstallLocation is { Length: > 0 };
        var hasUninstaller = !program.IsMsi && UninstallCommandSplitter.TrySeparate(program.UninstallString, out _);
        var hasPackage = program.Kind == ProgramKind.StoreApp && program.InstallLocation.Length > 0;
        if (!hasRegistration && !hasLocation && !hasUninstaller && !hasPackage)
            return ("sem-candidato-no-registro", false);
        if (program.IsMsi && program.MsiProductCode == Guid.Empty && !hasLocation && !hasRegistration)
            return ("msi-sem-producticon", true);
        return ("candidato-sem-recurso-de-icone", true);
    }

    private static Tally AuditStartup(string file)
    {
        var lines = new List<string> { "estado\tnome\torigem\tlargura\tfonte\tcomando" };
        var entries = new List<(string Name, string Origin, string? FilePath, string Command, bool Expand)>();
        CollectRun(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKCU Run", false, entries);
        CollectRun(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM Run", true, entries);
        foreach (var folder in new[] {
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) })
            foreach (var shortcut in Safe(() => Directory.EnumerateFiles(folder).ToArray()) ?? [])
            {
                if (Path.GetExtension(shortcut).Equals(".ini", StringComparison.OrdinalIgnoreCase)) continue;
                var target = Path.GetExtension(shortcut).Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                    ? Safe(() => new WindowsStartupShortcutReader().Read(shortcut))
                    : null;
                entries.Add((Path.GetFileNameWithoutExtension(shortcut), "Pasta",
                    target?.Path ?? (File.GetAttributes(shortcut).HasFlag(FileAttributes.Directory) ? null : shortcut),
                    target?.Path ?? shortcut, false));
            }

        var withIcon = 0;
        var monogram = 0;
        foreach (var (name, origin, filePath, command, expand) in entries)
        {
            var target = Safe(() => StartupPaths.Command(command, expand));
            var direct = target?.Path ?? filePath;
            var directIcon = direct is { Length: > 0 }
                ? Safe(() => RegisteredProgramIcon.ReadAsync(direct, CancellationToken.None).GetAwaiter().GetResult())
                : null;
            var icon = directIcon ?? Safe(() => ProgramIconService.ForStartupAsync(
                ProgramIconSource.LauncherPath(command, expand), target?.Arguments, name, CancellationToken.None)
                .GetAwaiter().GetResult());
            var source = directIcon is not null ? "AlvoDireto" : icon is not null ? "Correlacao" : "";
            if (icon is not null) withIcon++;
            else monogram++;
            lines.Add($"{(icon is null ? "monograma" : "icone")}\t{name}\t{origin}\t{icon?.PixelWidth ?? 0}\t{source}\t{command}");
        }
        File.WriteAllLines(file, lines);
        return new Tally(entries.Count, withIcon, monogram, 0);
    }

    private static void CollectRun(RegistryKey hive, string path, string origin, bool expand,
        List<(string, string, string?, string, bool)> entries)
    {
        using var key = Safe(() => hive.OpenSubKey(path));
        if (key is null) return;
        foreach (var name in key.GetValueNames())
        {
            var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value is string command && command.Length > 0) entries.Add((name, origin, null, command, expand));
        }
    }

    private static Tally AuditPackages(string file, Tally _)
    {
        var lines = new List<string> { "estado\tfamilia\tlargura\tmotivo\tlocal" };
        var packages = Safe(() => OfficialAppx.ReadAsync(CancellationToken.None).GetAwaiter().GetResult()) ?? [];
        var withIcon = 0;
        var monogram = 0;
        foreach (var package in packages.Where(item => item.InstallLocation is { Length: > 0 }))
        {
            var (icon, reason) = PackageWithReason(package.InstallLocation!);
            if (icon is not null) withIcon++;
            else monogram++;
            lines.Add($"{(icon is null ? "monograma" : "icone")}\t{package.Family}\t{icon?.PixelWidth ?? 0}\t{reason}\t{package.InstallLocation}");
        }
        File.WriteAllLines(file, lines);
        return new Tally(packages.Count, withIcon, monogram, 0);
    }

    private static (BitmapSource?, string) PackageWithReason(string location)
    {
        try
        {
            if (!StartupPaths.TryLocalPath(location, out var root)) return (null, "caminho-local-recusado");
            if (!StartupPaths.IsSafeDirectory(root)) return (null, "pasta-insegura");
            var manifest = Path.Combine(root, "AppxManifest.xml");
            if (!StartupPaths.IsSafeFile(manifest)) return (null, "manifesto-inseguro");
            var document = PackagedProgramIcon.LoadManifest(manifest);
            var candidates = PackagedProgramIcon.LogoCandidates(document, null).Take(3).ToArray();
            if (candidates.Length == 0) return (null, "sem-logo-no-manifesto");
            var icon = PackagedProgramIcon.ReadAsync(location, CancellationToken.None).GetAwaiter().GetResult();
            if (icon is not null) return (icon, "ok");
            // Diagnóstico: pin da pasta do pacote (TOCTOU) é a diferença restante para a réplica.
            try
            {
                using var pin = new WindowsStartupFileMove.DirectoryPins();
                pin.Pin(root);
            }
            catch (Exception ex)
            {
                return (null, "pin-falhou: " + ex.GetType().Name + " " + ex.Message[..Math.Min(120, ex.Message.Length)]);
            }
            // Diagnóstico: replica ReadLogo estágio por estágio no primeiro logo.
            var declared = candidates[0];
            var basePath = Path.GetFullPath(Path.Combine(
                Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, declared.Replace('/', '\\')));
            var folder = Path.GetDirectoryName(basePath)!;
            var stem = PackagedProgramIcon.ResourceBaseName(Path.GetFileNameWithoutExtension(basePath));
            var variants = PackagedProgramIcon.Variants(folder, stem);
            var safe = variants.Where(StartupPaths.IsSafeFile).ToArray();
            var opened = 0;
            var decoded = 0;
            foreach (var variant in safe)
            {
                try
                {
                    using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(variant);
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 96;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    decoded++;
                }
                catch { }
                opened++;
            }
            return (null, $"vari={variants.Count} safe={safe.Length} opened={opened} decoded={decoded} " +
                $"stem={stem} folder={folder[(folder.LastIndexOf('\\') + 1)..]}");
        }
        catch (Exception ex)
        {
            return (null, "excecao: " + ex.GetType().Name + " " + ex.Message[..Math.Min(120, ex.Message.Length)]);
        }
    }

    private static T? Safe<T>(Func<T?> action)
    {
        try { return action(); }
        catch { return default; }
    }
}

