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
        var approved = _remover.CaptureIdentity(directory);
        Assert.NotNull(approved);

        // Exercita IFileOperation real com o sink: PreDeleteItem + PostDeleteItem com FileId conferido.
        var result = _remover.RemoveToRecycleBin(directory, approved!);

        Assert.True(result.Outcome == ProgramDataRemovalOutcome.SentToRecycleBin, result.Detail);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void CaminhoInexistenteFalhaSemExcluirNada()
    {
        var ghost = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "WinCoreSupervisedFixture_" + Guid.NewGuid().ToString("N"), "Ausente");

        var result = _remover.RemoveToRecycleBin(ghost, AnyIdentity);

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

        var direto = _remover.RemoveToRecycleBin(link, _remover.CaptureIdentity(link) ?? AnyIdentity);
        Assert.Equal(ProgramDataRemovalOutcome.Failed, direto.Outcome);
        Assert.True(Directory.Exists(real), "o alvo real não pode ser tocado");

        var ancestral = _remover.RemoveToRecycleBin(sub, _remover.CaptureIdentity(sub) ?? AnyIdentity);
        Assert.Equal(ProgramDataRemovalOutcome.Failed, ancestral.Outcome);
        Assert.True(Directory.Exists(sub), "o conteúdo sob a junction não pode ser tocado");

        // Remove a junction em si (sem atravessá-la) para o Dispose poder limpar o restante.
        Directory.Delete(link, recursive: false);
    }

    // ------------------------------------- Prova de identidade (shell simulado, sem Lixeira real)

    private static readonly DirectoryIdentity AnyIdentity = new(0, 0);

    /// <summary>Simula o envio: a "Lixeira" é outra pasta do teste; Directory.Move preserva o FileId como o shell.</summary>
    private static ProgramDataRemovalResult SimulatedRecycle(RecycleIdentityGuard guard, string bin)
    {
        if (!guard.AllowDelete(guard.Path))
        {
            return guard.Verdict(WindowsRecycleRemover.HresultCancelled, aborted: true);
        }

        var recycled = Path.Combine(bin, "$R" + Guid.NewGuid().ToString("N")[..6]);
        Directory.Move(guard.Path, recycled);
        guard.Deleted(0, recycled);
        return guard.Verdict(0, aborted: false);
    }

    [Fact]
    public void EnvioComprovadoPeloFileIdDoItemNaLixeira()
    {
        var directory = CreateFixture();
        var bin = CreateFixture();
        var remover = new WindowsRecycleRemover(guard => SimulatedRecycle(guard, bin));

        var result = remover.RemoveToRecycleBin(directory, remover.CaptureIdentity(directory)!);

        Assert.True(result.Outcome == ProgramDataRemovalOutcome.SentToRecycleBin, result.Detail);
        Assert.False(Directory.Exists(directory));
        Assert.Single(Directory.GetDirectories(bin));
    }

    [Fact]
    public void PastaRecriadaNoMesmoCaminhoApósAprovacaoEhRecusadaSemChamarOShell()
    {
        var directory = CreateFixture();
        var approved = _remover.CaptureIdentity(directory)!;
        Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);
        var shellCalls = 0;
        var remover = new WindowsRecycleRemover(guard =>
        {
            shellCalls++;
            return guard.Verdict(0, aborted: false);
        });

        var result = remover.RemoveToRecycleBin(directory, approved);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source("Message.Supervised.IdentityChanged"), result.Detail);
        Assert.Equal(0, shellCalls);
        Assert.True(Directory.Exists(directory));
    }

    [Fact]
    public void TrocaEntreValidacaoEExecucaoEhAbortadaNoPreDeleteItem()
    {
        var directory = CreateFixture();
        var moved = directory + "_original";
        var bin = CreateFixture();
        _fixtures.Add(moved);
        var remover = new WindowsRecycleRemover(guard =>
        {
            // Corrida: depois da validação, outra pasta ocupa o mesmo caminho antes do shell agir.
            Directory.Move(guard.Path, moved);
            Directory.CreateDirectory(guard.Path);
            return SimulatedRecycle(guard, bin);
        });

        var result = remover.RemoveToRecycleBin(directory, remover.CaptureIdentity(directory)!);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source("Message.Supervised.IdentityChanged"), result.Detail);
        Assert.True(Directory.Exists(directory), "a pasta substituta não pode ser enviada");
        Assert.True(Directory.Exists(moved), "a original não foi tocada");
        Assert.Empty(Directory.GetDirectories(bin));
    }

    [Fact]
    public void ItemDeOutraIdentidadeNaLixeiraNuncaEhSucesso()
    {
        var directory = CreateFixture();
        var other = CreateFixture();
        var bin = CreateFixture();
        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path));
            var recycled = Path.Combine(bin, "$Routro");
            Directory.Move(other, recycled);
            guard.Deleted(0, recycled);
            return guard.Verdict(0, aborted: false);
        });

        var result = remover.RemoveToRecycleBin(directory, remover.CaptureIdentity(directory)!);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source("Message.Supervised.RecycledOtherObject"), result.Detail);
        Assert.True(Directory.Exists(directory));
    }

    [Theory]
    [InlineData(unchecked((int)0x80070005), null, ProgramDataRemovalOutcome.Failed)]
    [InlineData(0, null, ProgramDataRemovalOutcome.Failed)]
    [InlineData(unchecked((int)0x800704C7), null, ProgramDataRemovalOutcome.Cancelled)]
    [InlineData(0x00270008, null, ProgramDataRemovalOutcome.Failed)] // sucesso do shell, mas sem item na Lixeira
    public void FalhaOuEnvioSemItemNaLixeiraNaoEhSucesso(int deleteResult, string? recycled, ProgramDataRemovalOutcome expected)
    {
        var directory = CreateFixture();
        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path));
            guard.Deleted(deleteResult, recycled);
            return guard.Verdict(deleteResult, aborted: false);
        });

        var result = remover.RemoveToRecycleBin(directory, remover.CaptureIdentity(directory)!);

        Assert.Equal(expected, result.Outcome);
        Assert.True(Directory.Exists(directory));
    }

    [Fact]
    public async Task OperacoesConcorrentesDoMesmoObjetoEnviamApenasUmaVez()
    {
        var directory = CreateFixture();
        var bin = CreateFixture();
        var shellCalls = 0;
        var remover = new WindowsRecycleRemover(guard =>
        {
            Interlocked.Increment(ref shellCalls);
            Thread.Sleep(200);
            return SimulatedRecycle(guard, bin);
        });
        var approved = remover.CaptureIdentity(directory)!;
        using var start = new ManualResetEventSlim();

        var tasks = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            start.Wait();
            return remover.RemoveToRecycleBin(directory, approved);
        })).ToArray();
        start.Set();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, shellCalls);
        Assert.Single(results, r => r.Outcome == ProgramDataRemovalOutcome.SentToRecycleBin);
        Assert.Single(results, r => r.Outcome == ProgramDataRemovalOutcome.Failed);
        Assert.Single(Directory.GetDirectories(bin));
    }

    // ------------------------------- Nunca exclusão permanente (shell real, só pastas do teste)

    [Fact]
    public void CaminhoPermanenteDoShellEhRecusadoENadaEhExcluido()
    {
        var directory = CreateFixture();
        Directory.CreateDirectory(Path.Combine(directory, "Sub"));
        File.WriteAllText(Path.Combine(directory, "Sub", "interno.txt"), "descartável");
        // Mesmo IFileOperation e mesmo sink da produção, mas sem as flags de reciclagem: o shell segue o
        // caminho permanente, como faria se não conseguisse reciclar o alvo.
        var remover = new WindowsRecycleRemover(guard => WindowsRecycleRemover.PerformShellDelete(guard, recycleFlags: 0));

        var result = remover.RemoveToRecycleBin(directory, remover.CaptureIdentity(directory)!);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source("Message.Supervised.PermanentDeleteRefused"), result.Detail);
        Assert.True(File.Exists(Path.Combine(directory, "conteudo.txt")));
        Assert.True(File.Exists(Path.Combine(directory, "Sub", "interno.txt")));
    }

    [Fact]
    public void ExclusaoItemAItemAposAprovarAPastaEhRecusadaEmCadaItem()
    {
        // Pasta aprovada como reciclagem, mas o shell passa a excluir os itens internos (sem Lixeira).
        var directory = CreateFixture();
        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path, recycling: true));
            Assert.False(guard.AllowDelete(Path.Combine(guard.Path, "conteudo.txt"), recycling: true));
            Assert.False(guard.AllowDelete(guard.Path, recycling: true));
            return guard.Verdict(0, aborted: false);
        });

        var result = remover.RemoveToRecycleBin(directory, remover.CaptureIdentity(directory)!);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source("Message.Supervised.PermanentDeleteRefused"), result.Detail);
        Assert.True(File.Exists(Path.Combine(directory, "conteudo.txt")));
    }

    [Fact]
    public void SemConferenciaNoPreDeleteItemNaoHaSucesso()
    {
        var directory = CreateFixture();
        var bin = CreateFixture();
        var remover = new WindowsRecycleRemover(guard =>
        {
            var recycled = Path.Combine(bin, "$Rsemconferencia");
            Directory.Move(guard.Path, recycled);
            guard.Deleted(0, recycled);
            return guard.Verdict(0, aborted: false);
        });

        var result = remover.RemoveToRecycleBin(directory, remover.CaptureIdentity(directory)!);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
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
