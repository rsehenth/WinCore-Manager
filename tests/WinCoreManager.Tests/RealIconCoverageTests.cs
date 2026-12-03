using System.IO;
using System.Text;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

// Verificação real e somente leitura da cobertura de ícones em QUALQUER máquina: o resolvedor é
// genérico (Registro, manifestos Appx, sistema de arquivos) — nada pode depender dos aplicativos
// de uma máquina específica. Estas verificações medem a cobertura contra o inventário local e
// falham se a cadeia genérica deixar de resolver casos que o Windows consegue resolver.
// Ative com WINCORE_PROBE_FUNCTIONAL_READS=1 (o CI padrão permanece sem rede/sistema).
public sealed class RealIconCoverageTests
{
    private static bool Enabled => Environment.GetEnvironmentVariable("WINCORE_PROBE_FUNCTIONAL_READS") == "1";

    [Fact]
    public async Task Installed_programs_resolve_icons_from_generic_sources()
    {
        if (!Enabled) return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var scanner = new RegistryProgramScanner(new WindowsUninstallRegistryView());
        var programs = (await scanner.GetInstalledProgramsAsync(deadline.Token))
            .Where(program => program.Name.Length > 0 && !program.IsUpdate).ToArray();
        Assert.True(programs.Length >= 5, $"inventário inesperado: {programs.Length} programas");

        var nonMsi = 0;
        var nonMsiWithIcon = 0;
        var report = new StringBuilder("estado\tnome\ttipo\tfonte\tmotivo").AppendLine();
        foreach (var program in programs)
        {
            deadline.Token.ThrowIfCancellationRequested();
            var icon = await Safe(() => ProgramIconService.ForProgramAsync(program, deadline.Token));
            if (program.Kind != ProgramKind.Msi)
            {
                nonMsi++;
                if (icon is not null) nonMsiWithIcon++;
            }
            report.Append(icon is null ? "monograma" : "icone").Append('\t').Append(program.Name).Append('\t')
                .Append(program.Kind).Append('\t').Append(icon is null ? "" : Fonte(program)).Append('\t')
                .Append(icon is null ? Motivo(program) : "").AppendLine();
        }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "wincore-icon-coverage-programs.tsv"), report.ToString());
        // Executáveis com arquivo próprio quase sempre têm ícone; monogramas restantes precisam de
        // motivo (sem candidato no Registro ou candidato genuinamente sem recurso de ícone).
        Assert.True(nonMsiWithIcon * 100 >= nonMsi * 85, $"esperava ≥85% dos não-MSI com ícone; obtive {nonMsiWithIcon}/{nonMsi}");
    }

    [Fact]
    public async Task Appx_packages_resolve_their_manifest_logo()
    {
        if (!Enabled) return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var packages = await OfficialAppx.ReadAsync(deadline.Token) ?? [];
        var readable = packages.Where(package => package.InstallLocation is { Length: > 0 }).ToArray();
        Assert.True(readable.Length > 0, "nenhum pacote Appx com pasta de instalação legível");
        var withIcon = 0;
        var report = new StringBuilder("estado\tfamilia\tlocal").AppendLine();
        foreach (var package in readable)
        {
            deadline.Token.ThrowIfCancellationRequested();
            var icon = await Safe(() => PackagedProgramIcon.ReadAsync(package.InstallLocation!, deadline.Token));
            if (icon is not null) withIcon++;
            report.Append(icon is null ? "monograma" : "icone").Append('\t').Append(package.Family)
                .Append('\t').Append(package.InstallLocation).AppendLine();
        }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "wincore-icon-coverage-appx.tsv"), report.ToString());
        // Pacotes publicados na Store declaram Square44x44Logo/Square150x150Logo com variantes;
        // um índice baixo indica regressão na leitura de manifestos, não apps exóticos.
        Assert.True(withIcon * 10 >= readable.Length * 8, $"esperava ≥80% dos pacotes Appx com ícone; obtive {withIcon}/{readable.Length}");
    }

    [Fact]
    public async Task Startup_commands_pointing_at_real_executables_get_icons()
    {
        if (!Enabled) return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var entries = new List<(string Name, string Command, bool Expand)>();
        CollectRun(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", entries, false);
        CollectRun(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", entries, false);
        Assert.True(entries.Count > 0, "nenhuma entrada Run nesta máquina");

        var expected = 0;
        var withIcon = 0;
        var report = new StringBuilder("estado\tnome\tmotivo\tcomando").AppendLine();
        foreach (var (name, command, expand) in entries)
        {
            deadline.Token.ThrowIfCancellationRequested();
            var target = Safe(() => StartupPaths.Command(command, expand));
            if (target?.Path is not { Length: > 0 } path || target.Problem is not null) continue;
            expected++;
            var icon = await Safe(() => RegisteredProgramIcon.ReadAsync(path, deadline.Token));
            if (icon is not null) withIcon++;
            report.Append(icon is null ? "monograma" : "icone").Append('\t').Append(name).Append('\t')
                .Append(icon is null ? "executável-direto-sem-ícone" : "").Append('\t').Append(command).AppendLine();
        }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "wincore-icon-coverage-startup.tsv"), report.ToString());
        if (expected == 0) return;
        // Serviços de driver e ferramentas de console podem não ter recurso de ícone algum (o
        // shell também não extrai); o limite baixo existe para reprovar regressões sistêmicas.
        Assert.True(withIcon * 10 >= expected * 7, $"esperava ≥70% dos alvos diretos com ícone; obtive {withIcon}/{expected}");
    }

    private static void CollectRun(RegistryKey hive, string path, List<(string, string, bool)> entries, bool expand)
    {
        using var key = hive.OpenSubKey(path);
        if (key is null) return;
        foreach (var name in key.GetValueNames())
            if (key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string command && command.Length > 0)
                entries.Add((name, command, expand));
    }

    private static string Fonte(InstalledProgram program)
    {
        if (program.DisplayIconRegistration is { Length: > 0 } &&
            Safe(() => RegisteredProgramIcon.ReadAsync(program.DisplayIconRegistration, CancellationToken.None).GetAwaiter().GetResult()) is not null)
            return "DisplayIcon";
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
        return program.Kind == ProgramKind.StoreApp ? "AppxManifest" : "Generico";
    }

    private static string Motivo(InstalledProgram program) =>
        program.DisplayIconRegistration is { Length: > 0 } || program.InstallLocation is { Length: > 0 } ||
        (!program.IsMsi && UninstallCommandSplitter.TrySeparate(program.UninstallString, out _))
            ? "candidato-sem-recurso-de-icone" : "sem-candidato-no-registro";

    private static T? Safe<T>(Func<T?> action)
    {
        try { return action(); }
        catch { return default; }
    }

    private static async Task<T?> Safe<T>(Func<Task<T?>> action)
    {
        try { return await action(); }
        catch { return default; }
    }
}
