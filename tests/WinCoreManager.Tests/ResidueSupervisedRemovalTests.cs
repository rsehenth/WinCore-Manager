using System.Diagnostics;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

/// <summary>
/// Rota supervisionada de remoção em ProgramData: política de elegibilidade (propriedade exclusiva
/// comprovada, escopo restrito a ProgramData, pastas compartilhadas bloqueadas) e o removedor real
/// (IFileOperation → Lixeira), exercitado apenas com diretórios descartáveis criados pelo teste.
/// Nenhum diretório real do sistema é alterado.
/// </summary>
[Collection("residue-machine-access")]
public class ResidueSupervisedRemovalTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("supervised");
    private readonly WindowsRecycleRemover _remover = new();
    private readonly List<string> _fixtures = [];

    public void Dispose()
    {
        foreach (var fixture in _fixtures)
        {
            try
            {
                if (Directory.Exists(fixture))
                {
                    Directory.Delete(fixture, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        _env.Dispose();
    }

    private static ResidueItem MachineFolderItem(string path, bool requiresPrivilegedCleanup = true,
        ResidueConfidence confidence = ResidueConfidence.High, string? fingerprint = "impressão do conteúdo") => new()
    {
        Id = Guid.NewGuid(),
        Category = ResidueCategory.Folder,
        Location = path,
        Confidence = confidence,
        Fingerprint = fingerprint,
        Justifications = ["local registrado"],
        SizeBytes = 10,
        RequiresPrivilegedCleanup = requiresPrivilegedCleanup,
    };

    private string CreateFixture(params string[] relativeSegments)
    {
        var path = Path.Combine(
            [Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "WinCoreSupervisedFixture_" + Guid.NewGuid().ToString("N"), .. relativeSegments]);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "conteudo.txt"), "descartável");
        _fixtures.Add(path);
        return path;
    }

    // ---------------------------------------------------------------- Política

    [Fact]
    public void PastaComPropriedadeExclusivaRegistradaEhElegivel()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(_env.ProgramData, "VS Revo Group", "Revo Uninstaller Pro")).FullName;

        Assert.Null(ProgramDataResiduePolicy.DescribeSupervisedBlock(MachineFolderItem(directory), _env.Rules));
    }

    [Fact]
    public void RaizDoProgramDataEForaDeProgramDataSaoBloqueadas()
    {
        var root = MachineFolderItem(_env.ProgramData);
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.Supervised.OnlyProgramData"),
            ProgramDataResiduePolicy.DescribeSupervisedBlock(root, _env.Rules));

        var programFiles = MachineFolderItem(Path.Combine(_env.ProgramFiles, "Fabricante", "App"));
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.Supervised.OnlyProgramData"),
            ProgramDataResiduePolicy.DescribeSupervisedBlock(programFiles, _env.Rules));
    }

    [Fact]
    public void PastasCompartilhadasEDoWinCorePermanecemBloqueadas()
    {
        Assert.NotNull(ProgramDataResiduePolicy.DescribeSupervisedBlock(
            MachineFolderItem(Path.Combine(_env.ProgramData, "Microsoft", "Crypto")), _env.Rules));
        Assert.NotNull(ProgramDataResiduePolicy.DescribeSupervisedBlock(
            MachineFolderItem(Path.Combine(_env.ProgramData, "Package Cache", "Produto")), _env.Rules));

        var rules = new ResiduePathRules
        {
            WindowsDirectory = _env.Rules.WindowsDirectory,
            ProgramFiles = _env.Rules.ProgramFiles,
            ProgramFilesX86 = _env.Rules.ProgramFilesX86,
            ProgramData = _env.Rules.ProgramData,
            UserProfile = _env.Rules.UserProfile,
            AppDataRoaming = _env.Rules.AppDataRoaming,
            AppDataLocal = _env.Rules.AppDataLocal,
            AppBaseDirectory = _env.Rules.AppBaseDirectory,
            AdditionalProtectedDirectories =
            [Path.Combine(_env.ProgramData, "WinCoreManager", "MachineQuarantine")],
        };
        Assert.NotNull(ProgramDataResiduePolicy.DescribeSupervisedBlock(
            MachineFolderItem(Path.Combine(_env.ProgramData, "WinCoreManager", "MachineQuarantine", "Item")), rules));
    }

    [Fact]
    public void SemProvaDePropriedadeOuSemImpressaoDigitalPermaneceBloqueado()
    {
        var directory = Path.Combine(_env.ProgramData, "VS Revo Group", "Revo Uninstaller Pro");

        var semProva = MachineFolderItem(directory, requiresPrivilegedCleanup: false);
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.Supervised.NoOwnership"),
            ProgramDataResiduePolicy.DescribeSupervisedBlock(semProva, _env.Rules));

        var semImpressao = MachineFolderItem(directory, fingerprint: null);
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.Supervised.NoOwnership"),
            ProgramDataResiduePolicy.DescribeSupervisedBlock(semImpressao, _env.Rules));

        var media = MachineFolderItem(directory, confidence: ResidueConfidence.Medium);
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.Supervised.NoOwnership"),
            ProgramDataResiduePolicy.DescribeSupervisedBlock(media, _env.Rules));
    }

    [Fact]
    public void ArquivosENaoPastasSaoBloqueados()
    {
        var file = MachineFolderItem(Path.Combine(_env.ProgramData, "VS Revo Group", "log.txt"),
            fingerprint: null);
        var fileItem = new ResidueItem
        {
            Id = file.Id,
            Category = ResidueCategory.File,
            Location = file.Location,
            Confidence = file.Confidence,
            Fingerprint = file.Fingerprint,
            Justifications = file.Justifications,
            SizeBytes = file.SizeBytes,
            RequiresPrivilegedCleanup = file.RequiresPrivilegedCleanup,
        };
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.Supervised.OnlyFolders"),
            ProgramDataResiduePolicy.DescribeSupervisedBlock(fileItem, _env.Rules));
    }

    // ------------------------------------------------- Removedor real (Lixeira)

    [Fact]
    public void PastaDescartavelCriadaPeloTesteVaiParaALixeira()
    {
        var directory = CreateFixture();
        Assert.True(_remover.IsRecycleBinAvailable(directory));
        Assert.True(_remover.CanDeleteInCurrentSession(directory));

        var result = _remover.RemoveToRecycleBin(directory);

        Assert.True(result.Outcome == ProgramDataRemovalOutcome.SentToRecycleBin, result.Detail);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void CaminhoInexistenteFalhaSemExcluirNada()
    {
        var ghost = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "WinCoreSupervisedFixture_" + Guid.NewGuid().ToString("N"), "Ausente");

        var result = _remover.RemoveToRecycleBin(ghost);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.False(Directory.Exists(ghost));
    }

    [Fact]
    public void JunctionNoProprioCaminhoOuNoAncestralEhRecusada()
    {
        var fixture = CreateFixture();
        var real = Path.Combine(fixture, "Real");
        Directory.CreateDirectory(real);
        var link = Path.Combine(fixture, "Link");
        CreateJunction(link, real);

        var sub = Path.Combine(link, "Sub");
        Directory.CreateDirectory(sub);

        var direto = _remover.RemoveToRecycleBin(link);
        Assert.Equal(ProgramDataRemovalOutcome.Failed, direto.Outcome);
        Assert.True(Directory.Exists(real), "o alvo real não pode ser tocado");

        var ancestral = _remover.RemoveToRecycleBin(sub);
        Assert.Equal(ProgramDataRemovalOutcome.Failed, ancestral.Outcome);
        Assert.True(Directory.Exists(sub), "o conteúdo sob a junction não pode ser tocado");

        // Remove a junction em si (sem atravessá-la) para o Dispose poder limpar o restante.
        Directory.Delete(link, recursive: false);
    }

    private static void CreateJunction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        });
        Assert.NotNull(process);
        Assert.True(process.WaitForExit(15000));
        Assert.True(process.ExitCode == 0, "Pré-condição: junction criada pelo teste.");
    }
}
