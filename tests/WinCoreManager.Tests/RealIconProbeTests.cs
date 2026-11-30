using System.IO;
using System.Windows.Media.Imaging;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

// Leitura real e somente leitura do inventário desta máquina: o casamento de ícones portado
// (StellarHub icons.py) precisa funcionar contra os programas reais do Windows.
// Ative com WINCORE_PROBE_FUNCTIONAL_READS=1 (o CI padrão permanece sem rede/sistema).
public sealed class RealIconProbeTests
{
    [Fact]
    public async Task Real_installed_programs_get_real_icons()
    {
        if (Environment.GetEnvironmentVariable("WINCORE_PROBE_FUNCTIONAL_READS") != "1") return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var inventory = new RegistryProgramScanner(new WindowsUninstallRegistryView());
        var programs = (await inventory.GetInstalledProgramsAsync(deadline.Token))
            .Where(program => program.Name.Length > 0 && !program.IsUpdate).ToArray();
        Assert.True(programs.Length >= 5, $"inventário inesperado: {programs.Length} programas");

        var report = new List<string>();
        var withIcon = 0;
        var examined = 0;
        var nonMsi = 0;
        var nonMsiWithIcon = 0;
        foreach (var program in programs.Take(60))
        {
            deadline.Token.ThrowIfCancellationRequested();
            try
            {
                var icon = await ProgramIconService.ForProgramAsync(program, deadline.Token);
                examined++;
                var has = icon is BitmapSource source && source.PixelWidth > 0;
                if (has) withIcon++;
                if (program.Kind != ProgramKind.Msi)
                {
                    nonMsi++;
                    if (has) nonMsiWithIcon++;
                }
                report.Add($"{(has ? "ok" : "—")}\t{program.Name}\t{program.Kind}\t{program.DisplayIconRegistration}");
            }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { report.Add($"erro\t{program.Name}\t{ex.GetType().Name}"); }
        }
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "wincore-icon-probe.tsv"), report);
        Assert.True(examined > 0);
        // Programas com arquivo executável próprio quase sempre têm ícone real; MSIs de runtime do
        // sistema (VC++, .NET) genuinamente não carregam ProductIcon — para esses, monograma é o
        // fallback correto (o mesmo comportamento do StellarHub).
        Assert.True(nonMsiWithIcon * 10 >= nonMsi * 9, $"esperava ≥90% dos não-MSI com ícone; obtive {nonMsiWithIcon}/{nonMsi}");
        Assert.True(withIcon * 2 >= examined, $"esperava ≥50% do total com ícone; obtive {withIcon}/{examined}");
    }
}
