using System.Diagnostics;
using WinCoreManager.Models;
using WinCoreManager.Services;
using Xunit;

namespace WinCoreManager.Tests;

public class UpdatesPreflightTests
{
    private static readonly WinGetPackage NodeJs = new()
    {
        Id = "OpenJS.NodeJS", Name = "Node.js", Source = "winget",
        InstalledVersion = "25.4.0", AvailableVersion = "25.5.0",
    };

    private static WinGetService Service(Func<WinGetPackage, CancellationToken, Task<bool?>>? requirement = null) =>
        new(() => "fixture-alias", (_, _, _, _, _) => Task.FromResult(new ProcessRunResult
        {
            ExitCode = 0,
            Observation = new(ControlledProcessState.Exited, DelegatedProcessState.CompletionVerified),
        }),
        readLocationRequirement: requirement ?? ((_, _) => Task.FromResult<bool?>(false)));

    private static Task<ProcessRunResult?> PrepareAsync(WinGetService service, WinGetPackage package, WinGetProcessControl control) =>
        ((IControlledWinGetService)service).PrepareUpgradeAsync(package, control, default);

    [Fact]
    public async Task Manifesto_indisponivel_degrada_para_upgrade_padrao_ao_invés_de_falhar()
    {
        var service = Service((_, _) => Task.FromResult<bool?>(null)); // leitura do manifesto falhou
        var control = new WinGetProcessControl();

        var refusal = await PrepareAsync(service, NodeJs, control);

        // A tentativa NÃO é rejeitada antes do lançamento: o upgrade padrão do WinGet valida o manifesto na origem.
        Assert.Null(refusal);
        Assert.Equal(NodeJs, control.PreparedPackage);
        Assert.NotNull(control.PreflightNote);
    }

    [Fact]
    public async Task BattleNet_com_versao_desconhecida_e_manifesto_indisponivel_continua_falhando()
    {
        // Battle.net exige o manifesto para verificar a instalação: sem ele a tentativa não começa.
        var service = Service((_, _) => Task.FromResult<bool?>(null));
        var control = new WinGetProcessControl();
        var battleNet = new WinGetPackage
        {
            Id = "Blizzard.BattleNet", Name = "Battle.net", Source = "winget",
            InstalledVersion = "unknown", AvailableVersion = "2.0.0.4232",
        };

        var refusal = await PrepareAsync(service, battleNet, control);

        Assert.True(refusal?.StartFailed);
        Assert.Null(control.PreparedPackage);
    }

    [Fact]
    public async Task Manifesto_disponivel_sem_exigencia_de_pasta_prossegue_sem_nota()
    {
        var service = Service((_, _) => Task.FromResult<bool?>(false));
        var control = new WinGetProcessControl();

        var refusal = await PrepareAsync(service, NodeJs, control);

        Assert.Null(refusal);
        Assert.Null(control.PreflightNote);
    }

    [Fact]
    public async Task Manifesto_exigindo_pasta_solicita_local_antes_do_upgrade()
    {
        string? chosen = null;
        var service = Service((_, _) => Task.FromResult<bool?>(true));
        var control = new WinGetProcessControl
        {
            ChooseInstallLocation = (_, _) =>
            {
                chosen = Environment.SystemDirectory; // pasta fixa e válida para a validação
                return Task.FromResult<string?>(chosen);
            },
        };

        var refusal = await PrepareAsync(service, NodeJs, control);

        Assert.Null(refusal);
        Assert.NotNull(chosen);
        Assert.Equal(chosen, control.InstallLocation);
    }

    [Fact]
    public void Diagnostico_geral_le_o_log_do_instalador_apontado_pelo_winget()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"wgdiag-{Guid.NewGuid():N}"));
        try
        {
            var logPath = Path.Combine(directory.FullName, "OpenJS.NodeJS_25.5.0-x64.log");
            var startedUtc = DateTime.UtcNow.AddSeconds(-5);
            File.WriteAllLines(logPath,
            [
                "Initializing...",
                "MSI (s) (A4:10) [10:00:00:000]: Installation success or error status: 1603.",
                "Action ended 10:00:01: InstallFinalize. Return value 3.",
            ]);
            var run = new ProcessRunResult
            {
                ExitCode = unchecked((int)0x8A15002B),
                HasExitCode = true,
                Output = [$"Installer log is available at: {logPath}"],
            };

            var detail = WinGetFailureDiagnostics.ReadInstallerLogSummary(run, startedUtc, directory.FullName);

            Assert.NotNull(detail);
            Assert.Contains("1603", detail, StringComparison.Ordinal);
            Assert.Contains("Return value 3", detail, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    [Fact]
    public void Diagnostico_geral_ignora_sucesso_log_fora_da_pasta_e_run_sem_log()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"wgdiag-{Guid.NewGuid():N}"));
        try
        {
            var startedUtc = DateTime.UtcNow.AddSeconds(-5);
            var success = new ProcessRunResult { ExitCode = 0, HasExitCode = true };
            Assert.Null(WinGetFailureDiagnostics.ReadInstallerLogSummary(success, startedUtc, directory.FullName));

            var noLog = new ProcessRunResult { ExitCode = 1, HasExitCode = true, Output = ["sem caminho de log"] };
            Assert.Null(WinGetFailureDiagnostics.ReadInstallerLogSummary(noLog, startedUtc, directory.FullName));

            var outside = Path.Combine(Path.GetTempPath(), $"fora-{Guid.NewGuid():N}.log");
            File.WriteAllText(outside, "erro qualquer");
            var external = new ProcessRunResult
            {
                ExitCode = 1,
                HasExitCode = true,
                Output = [$"Installer log is available at: {outside}"],
            };
            Assert.Null(WinGetFailureDiagnostics.ReadInstallerLogSummary(external, startedUtc, directory.FullName));
            File.Delete(outside);
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }
}
