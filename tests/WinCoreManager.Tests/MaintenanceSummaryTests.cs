using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

public class MaintenanceSummaryTests
{
    // Terminal messages from Microsoft Support/Learn and representative console fixtures.
    [Theory]
    [InlineData("sfc_verifyonly", 0, "Windows Resource Protection did not find any integrity violations.", MaintenanceFinding.SfcClean)]
    [InlineData("sfc_verifyonly", 1, "A Proteção de Recursos do Windows encontrou violações de integridade.", MaintenanceFinding.SfcViolations)]
    [InlineData("sfc_scannow", 0, "A Proteção de Recursos do Windows encontrou arquivos corrompidos e os reparou com êxito.", MaintenanceFinding.SfcRepaired)]
    [InlineData("sfc_scannow", 1, "Windows Resource Protection found corrupt files but was unable to fix some of them.", MaintenanceFinding.SfcUnrepaired)]
    [InlineData("sfc_scannow", 1, "Windows Resource Protection could not perform the requested operation.", MaintenanceFinding.SfcOperationFailed)]
    [InlineData("sfc_scannow", 1, "Windows Resource Protection found corrupt files and successfully repaired some of them.", MaintenanceFinding.SfcPartial)]
    [InlineData("sfc_verifyonly", 0, "Windows Resource Protection found corrupt files and successfully repaired them.", MaintenanceFinding.Inconclusive)]
    [InlineData("dism_checkhealth", 0, "O repositório de componentes pode ser reparado.\nA operação foi concluída com êxito.", MaintenanceFinding.DismRepairable)]
    [InlineData("dism_scanhealth", 0, "[===========100.0%===========] No component store corruption detected.", MaintenanceFinding.DismClean)]
    [InlineData("dism_scanhealth", 0, "The component store cannot be repaired.", MaintenanceFinding.DismNotRepairable)]
    [InlineData("dism_restorehealth", 0, "A operação de restauração foi concluída com êxito.", MaintenanceFinding.DismRestored)]
    [InlineData("dism_restorehealth", 0, "No component store corruption detected.\nThe restore operation completed successfully.", MaintenanceFinding.DismClean)]
    [InlineData("dism_restorehealth", 0, "The component store is repairable.", MaintenanceFinding.DismRepairPending)]
    [InlineData("dism_restorehealth", unchecked((int)0x800f081f), "The source files could not be found.", MaintenanceFinding.DismSourceMissing)]
    [InlineData("dism_restorehealth", unchecked((int)0x800f0906), "", MaintenanceFinding.DismSourceMissing)]
    [InlineData("dism_restorehealth", unchecked((int)0x80070005), "", MaintenanceFinding.AccessDenied)]
    [InlineData("dism_restorehealth", unchecked((int)0x800f0830), "", MaintenanceFinding.DismNotRepairable)]
    [InlineData("dism_restorehealth", 1, "The restore operation failed.", MaintenanceFinding.DismRepairFailed)]
    [InlineData("dism_restorehealth", 87, "Error: 87", MaintenanceFinding.DismInvalidArguments)]
    [InlineData("dism_restorehealth", 1, "Error: 0x800f081f\nTotal Detected Corruption: 2\nTotal Repaired Corruption: 1", MaintenanceFinding.DismPartial)]
    [InlineData("chkdsk_scan", 0, "Windows has scanned the file system and found no problems.\nNo further action is required.", MaintenanceFinding.DiskClean)]
    [InlineData("chkdsk_scan", 1, "O Windows fez correções no sistema de arquivos.", MaintenanceFinding.DiskRepaired)]
    [InlineData("chkdsk_scan", 2, "Windows found problems with the file system.", MaintenanceFinding.DiskProblems)]
    [InlineData("chkdsk_scan", 3, "Please run chkdsk /spotfix to fix the issues.", MaintenanceFinding.DiskOfflineRepair)]
    [InlineData("chkdsk_scan", 3, "Windows has found problems that must be fixed offline.\nPlease run \"chkdsk /spotfix\" to fix the issues.", MaintenanceFinding.DiskOfflineRepair)]
    [InlineData("chkdsk_scan", 3, "Cannot open volume for direct access.", MaintenanceFinding.AccessDenied)]
    [InlineData("chkdsk_scan", 3, "Windows has scanned the file system and found no problems.", MaintenanceFinding.Inconclusive)]
    [InlineData("chkdsk_scan", 2, "", MaintenanceFinding.Inconclusive)]
    [InlineData("flushdns", 0, "Successfully flushed the DNS Resolver Cache.", MaintenanceFinding.DnsFlushed)]
    [InlineData("flushdns", 0, "Liberação do Cache do DNS Resolver bem-sucedida.", MaintenanceFinding.DnsFlushed)]
    [InlineData("flushdns", 1, "Could not flush the DNS Resolver Cache: Function failed during execution.", MaintenanceFinding.DnsFailed)]
    [InlineData("flushdns", 0, "", MaintenanceFinding.Inconclusive)]
    [InlineData("flushdns", 0, "Windows IP Configuration", MaintenanceFinding.Inconclusive)]
    [InlineData("sfc_verifyonly", 12345, "Windows Resource Protection did not find any integrity violations.", MaintenanceFinding.Inconclusive)]
    [InlineData("dism_checkhealth", 0, "The operation completed successfully.", MaintenanceFinding.Inconclusive)]
    [InlineData("sfc_verifyonly", 0, "Verification 100% complete.", MaintenanceFinding.Inconclusive)]
    [InlineData("dism_restorehealth", 0, "The operation completed successfully.", MaintenanceFinding.Inconclusive)]
    public void Interpreta_evidências_representativas(string tool, int exitCode, string line, MaintenanceFinding expected)
    {
        Assert.Equal(expected, MaintenanceInterpreter.Interpret(Outcome(tool, exitCode, line)).Finding);
    }

    [Fact]
    public void Normaliza_bom_nulos_acentos_e_quebras_sem_modificar_a_entrada()
    {
        const string raw = "\uFEFFA\0  PROTEC\u0327A\u0303O de Recursos\r\ndo\tWindows  na\u0303o encontrou nenhuma\u00a0violação de integridade.";
        var outcome = Outcome("sfc_verifyonly", 0, raw);
        Assert.Equal(MaintenanceFinding.SfcClean, MaintenanceInterpreter.Interpret(outcome).Finding);
        Assert.Equal(raw, Assert.Single(outcome.Process!.Output));
    }

    [Theory]
    [InlineData(1200)]
    [InlineData(850)]
    public void Interpreta_saída_portuguesa_decodificada_em_unicode_ou_oem(int codePage)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var encoding = System.Text.Encoding.GetEncoding(codePage);
        var raw = encoding.GetString(encoding.GetBytes("A Proteção de Recursos do Windows não encontrou nenhuma violação de integridade."));
        Assert.Equal(MaintenanceFinding.SfcClean,
            MaintenanceInterpreter.Interpret(Outcome("sfc_verifyonly", 0, raw)).Finding);
    }

    [Fact]
    public void Pedido_de_restart_sem_término_observado_continua_inconclusivo()
    {
        var outcome = Outcome("dism_restorehealth", 3010, "The restore operation completed successfully.",
            MaintenanceStatus.Interrupted);
        Assert.Equal(new MaintenanceDiagnostic(MaintenanceFinding.Interrupted), MaintenanceInterpreter.Interpret(outcome));
    }

    [Fact]
    public void Evidências_contraditórias_em_fluxos_distintos_são_inconclusivas()
    {
        var outcome = Outcome("dism_scanhealth", 0, "No component store corruption detected.",
            error: "The component store is repairable.");
        Assert.Equal(MaintenanceFinding.Inconclusive, MaintenanceInterpreter.Interpret(outcome).Finding);
    }

    [Fact]
    public void Captura_incompleta_impede_usar_até_mensagem_terminal()
    {
        var outcome = Outcome("dism_restorehealth", 3010, "The restore operation completed successfully.", incomplete: true);
        Assert.Equal(new MaintenanceDiagnostic(MaintenanceFinding.Inconclusive, RestartRequired: true),
            MaintenanceInterpreter.Interpret(outcome));
    }

    [Theory]
    [InlineData(null, MaintenanceFinding.StartFailed)]
    [InlineData(5, MaintenanceFinding.AccessDenied)]
    [InlineData(740, MaintenanceFinding.AccessDenied)]
    public void Falha_de_inicialização_tem_precedência(int? nativeCode, MaintenanceFinding finding)
    {
        var outcome = Outcome("dism_scanhealth", 0, "");
        outcome.Process = new ProcessRunResult { StartFailed = true, StartErrorCode = nativeCode };
        Assert.Equal(finding, MaintenanceInterpreter.Interpret(outcome).Finding);
    }

    [Fact]
    public void Chkdsk_só_interpreta_os_argumentos_de_verificação_online()
    {
        var outcome = Outcome("chkdsk_scan", 0, "Windows has scanned the file system and found no problems.");
        outcome.Arguments = "D: /f";
        Assert.Equal(MaintenanceFinding.Inconclusive, MaintenanceInterpreter.Interpret(outcome).Finding);
    }

    [Theory]
    [InlineData("dism_scanhealth", "O repositório de componentes pode ser reparado.", "en-US", "Consider running DISM RestoreHealth")]
    [InlineData("dism_checkhealth", "The component store is repairable.", "pt-BR", "Execute DISM ScanHealth")]
    [InlineData("dism_checkhealth", "O repositório de componentes pode ser reparado.", "en-US", "Run DISM ScanHealth")]
    [InlineData("dism_checkhealth", "No component store corruption detected.", "pt-BR", "não indica necessidade de reparo")]
    [InlineData("dism_scanhealth", "El almacén de componentes se puede reparar.", "es-ES", "Considere ejecutar DISM RestoreHealth")]
    public void Idioma_da_interface_independe_da_evidência(string key, string output, string culture, string recommendation)
    {
        var outcome = Outcome(key, 0, output);
        var summary = new MaintenanceSummary(key, outcome.Tool.DisplayName, MaintenanceInterpreter.Interpret(outcome), []);
        var display = ViewModels.MaintenanceSummaryDisplay.Create(summary);
        Assert.Contains(recommendation, display.Recommendation!.Render(System.Globalization.CultureInfo.GetCultureInfo(culture)));
    }

    [Theory]
    [InlineData(MaintenanceStatus.Cancelled, MaintenanceFinding.Cancelled)]
    [InlineData(MaintenanceStatus.Interrupted, MaintenanceFinding.Interrupted)]
    public void Resultado_do_processo_prevalece_sobre_saída_parcial(MaintenanceStatus status, MaintenanceFinding finding)
    {
        var outcome = Outcome("sfc_scannow", 0, "Windows Resource Protection found corrupt files and successfully repaired them.", status);
        Assert.Equal(finding, MaintenanceInterpreter.Interpret(outcome).Finding);
    }

    [Fact]
    public void Reinicialização_preserva_resultado_da_fase_e_ausência_da_fase_seguinte()
    {
        var dism = Outcome("dism_restorehealth", 3010, "The restore operation completed successfully.");
        var full = MaintenanceInterpreter.FullRepair([dism]);
        Assert.True(full.Diagnostic.RestartRequired);
        Assert.Equal(MaintenanceFinding.FullPartial, full.Diagnostic.Finding);
        Assert.Collection(full.Phases,
            phase => Assert.Equal(MaintenanceFinding.DismRestored, phase.Diagnostic.Finding),
            phase => Assert.Equal(MaintenanceFinding.NotRun, phase.Diagnostic.Finding));
    }

    [Fact]
    public void Reparo_completo_parcial_preserva_ambos_os_resultados()
    {
        var dism = Outcome("dism_restorehealth", 0, "The restore operation completed successfully.");
        var sfc = Outcome("sfc_scannow", 1, "Windows Resource Protection found corrupt files but was unable to fix some of them.");
        var full = MaintenanceInterpreter.FullRepair([dism, sfc]);
        Assert.Equal(MaintenanceFinding.FullPartial, full.Diagnostic.Finding);
        Assert.Collection(full.Phases,
            phase => Assert.Equal(MaintenanceFinding.DismRestored, phase.Diagnostic.Finding),
            phase => Assert.Equal(MaintenanceFinding.SfcUnrepaired, phase.Diagnostic.Finding));
    }

    [Fact]
    public void Reparo_completo_exige_duas_fases_confirmadas()
    {
        var dism = Outcome("dism_restorehealth", 0, "The restore operation completed successfully.");
        var clean = Outcome("sfc_scannow", 0, "Windows Resource Protection did not find any integrity violations.");
        var unknown = Outcome("sfc_scannow", 0, "Verification complete.");
        var failed = Outcome("dism_restorehealth", 1, "The restore operation failed.");
        Assert.Equal(MaintenanceFinding.FullCompleted, MaintenanceInterpreter.FullRepair([dism, clean]).Diagnostic.Finding);
        Assert.Equal(MaintenanceFinding.Inconclusive, MaintenanceInterpreter.FullRepair([dism, unknown]).Diagnostic.Finding);
        Assert.Equal(MaintenanceFinding.FullFailed, MaintenanceInterpreter.FullRepair([failed]).Diagnostic.Finding);
    }

    [Fact]
    public void Reparo_completo_cancelado_antes_da_segunda_fase_preserva_a_primeira()
    {
        var dism = Outcome("dism_restorehealth", 0, "The restore operation completed successfully.");
        var sfc = Outcome("sfc_scannow", 1, "", MaintenanceStatus.Cancelled);
        sfc.Process = new ProcessRunResult { StartFailed = true, Cancelled = true };
        var full = MaintenanceInterpreter.FullRepair([dism, sfc]);
        Assert.Equal(MaintenanceFinding.Cancelled, full.Diagnostic.Finding);
        Assert.True(full.Phases[0].Started);
        Assert.False(full.Phases[1].Started);
        Assert.Equal(MaintenanceFinding.DismRestored, full.Phases[0].Diagnostic.Finding);
    }

    [Fact]
    public void Todas_as_ferramentas_do_catálogo_têm_análise_e_textos_localizados()
    {
        foreach (var tool in MaintenanceService.Tools)
        {
            var summary = new MaintenanceSummary(tool.Key, tool.DisplayName, new(MaintenanceFinding.Inconclusive), []);
            var display = ViewModels.MaintenanceSummaryDisplay.Create(summary);
            foreach (var cultureName in new[] { "pt-BR", "en-US" })
            {
                var culture = System.Globalization.CultureInfo.GetCultureInfo(cultureName);
                foreach (var message in new[] { display.Analysis!, display.Result, display.Recommendation!, display.Status })
                    Assert.DoesNotContain("Maintenance.Summary.", message.Render(culture));
            }
        }
    }

    internal static MaintenanceOutcome Outcome(string key, int exitCode, string line,
        MaintenanceStatus? status = null, string? error = null, bool incomplete = false)
    {
        var tool = MaintenanceService.Tools.Single(tool => tool.Key == key);
        return new MaintenanceOutcome
        {
            Tool = tool,
            ExitCode = exitCode,
            Status = status ?? (exitCode == 0 ? MaintenanceStatus.Success : MaintenanceStatus.Failed),
            Arguments = key == "chkdsk_scan" ? "D: /scan" : tool.Arguments,
            Process = new ProcessRunResult
            {
                ExitCode = exitCode,
                Output = line.Length == 0 ? [] : [line],
                Errors = error is null ? [] : [error],
                OutputIncomplete = incomplete,
            },
        };
    }
}
