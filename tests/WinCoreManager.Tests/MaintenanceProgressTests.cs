using System.Globalization;
using System.IO;
using System.Text;
using WinCoreManager.Services;
using Xunit;

namespace WinCoreManager.Tests;

public class MaintenanceProgressTests
{
    [Theory]
    [InlineData("=== SFC Scannow iniciado (14:48:24) ===", false, 0)]
    [InlineData("Comando: sfc.exe /scannow", false, 0)]
    [InlineData("Verificação 25% concluída.", true, 25)]
    [InlineData("Verificação 100% concluída.", true, 100)]
    [InlineData("Verification 37% complete.", true, 37)]
    [InlineData("Scan 3 % complete", true, 3)]
    [InlineData("Progresso sem número: %", false, 0)]
    public void Parser_extrai_apenas_percentuais_reais(string line, bool shouldFind, int expected)
    {
        var found = MaintenanceProgressParser.TryReadPercent(line, out var percent);
        Assert.Equal(shouldFind, found);
        if (shouldFind)
        {
            Assert.Equal(expected, percent);
        }
    }

    [Theory]
    [InlineData("2026-12-01 14:48:30,123 Info CSI 00000010 [SR] Verifying 100 components", true)]
    [InlineData("2026-11-30 09:00:00,000 Info CSI 00000010 [SR] Verifying 100 components", false)] // execução antiga
    [InlineData("2026-12-01 14:48:30,123 Info CSI 00000010 Beginning verify transaction", false)] // sem [SR]
    [InlineData("linha sem carimbo [SR]", false)]
    public void Cbs_aceita_somente_linhas_sr_da_execucao_atual(string line, bool expected)
    {
        var started = new DateTime(2026, 12, 1, 14, 48, 0, DateTimeKind.Local);
        Assert.Equal(expected, CbsProgressMonitor.IsCurrentRunEntry(line, started));
    }

    [Fact]
    public void Reparo_e_detectado_pelas_linhas_sr()
    {
        Assert.True(MaintenanceProgressParser.IsRepairActivity(
            "2026-12-01 14:49:00,000 Info CSI 00000020 [SR] Beginning Verify and Repair Transaction"));
        Assert.True(MaintenanceProgressParser.IsRepairActivity(
            "2026-12-01 14:49:00,000 Info CSI 00000021 [SR] Repairing corrupted file [l:0]"));
        Assert.False(MaintenanceProgressParser.IsRepairActivity(
            "2026-12-01 14:49:00,000 Info CSI 00000022 [SR] Verifying 100 components"));
    }

    [Fact]
    public void Monitor_emite_apenas_linhas_sr_recentes_e_resume_reparos()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbs-{Guid.NewGuid():N}.log");
        try
        {
            using (File.Create(path)) { }
            var now = DateTime.Now;
            var activities = new List<CbsProgressMonitor.CbsActivity>();
            using var monitor = new CbsProgressMonitor(activities.Add, now.AddSeconds(-30), path, autoStart: false);

            // Duas execuções: a antiga (ontem) e a atual. Somente a atual pode aparecer.
            var content = new StringBuilder()
                .AppendLine($"{now.AddDays(-1):yyyy-MM-dd HH:mm:ss,fff} Info CSI 00000001 [SR] Verifying 900 components")
                .AppendLine($"{now:yyyy-MM-dd HH:mm:ss,fff} Info CSI 00000002 [SR] Beginning Verify and Repair Transaction")
                .AppendLine($"{now:yyyy-MM-dd HH:mm:ss,fff} Info CSI 00000003 [SR] Repairing corrupted file [l:0]")
                .AppendLine($"{now:yyyy-MM-dd HH:mm:ss,fff} Info CSI 00000004 [SR] Cannot repair member file [l:0] \"x.dll\"")
                .AppendLine($"{now:yyyy-MM-dd HH:mm:ss,fff} Info CSI 00000005 Info sem marcador SR")
                .ToString();
            File.AppendAllText(path, content, new UTF8Encoding(false));

            monitor.PollForTesting();

            Assert.Equal(3, activities.Count); // 1 antiga e 1 sem [SR] ficam de fora
            Assert.Contains(activities, a => a.Line.Contains("[SR] Repairing corrupted file", StringComparison.Ordinal) && a.RepairStarted);
            Assert.All(activities, a => Assert.DoesNotContain("00000001", a.Line));
            var (repaired, unrepaired, any) = monitor.Summary;
            Assert.Equal(1, repaired);
            Assert.Equal(1, unrepaired);
            Assert.True(any);

            // Nada novo: nenhuma repetição.
            monitor.PollForTesting();
            Assert.Equal(3, activities.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Monitor_sem_permissao_falha_em_silencio_sem_inventar_atividade()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbs-{Guid.NewGuid():N}\\inexistente\\CBS.log");
        var activities = new List<CbsProgressMonitor.CbsActivity>();
        using var monitor = new CbsProgressMonitor(activities.Add, DateTime.Now, path, autoStart: false);
        monitor.PollForTesting();
        Assert.Empty(activities);
        Assert.False(monitor.Summary.Any);
    }
}
