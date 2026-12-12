using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

/// <summary>
/// Rota supervisionada de remoção em ProgramData: política de elegibilidade, isolamento preventivo por
/// handle em área privada no mesmo volume (P1-01), envio estrito à Lixeira via ITransferSource::RecycleItem
/// sem fallback para exclusão permanente (P2-01) e recuperação segura após falha ou interrupção.
/// Exercitado apenas com diretórios descartáveis em TEMP. Nenhum diretório real do sistema é alterado.
/// </summary>
[Collection("residue-machine-access")]
public class ResidueSupervisedRemovalTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("supervised");
    private readonly WindowsRecycleRemover _remover = new();
    private readonly List<string> _fixtures = [];

    public void Dispose()
    {
        CleanupRecycledTestFixtures();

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
        var baseRoot = Path.Combine(Path.GetTempPath(), "WinCoreSupervisedFixture_" + Guid.NewGuid().ToString("N"));
        _fixtures.Add(baseRoot);
        var path = relativeSegments.Length == 0 ? baseRoot : Path.Combine([baseRoot, .. relativeSegments]);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "conteudo.txt"), "descartável");
        return path;
    }

    private string CreateStagingRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "WinCoreSupervisedStage_" + Guid.NewGuid().ToString("N"));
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

    // ------------------------------------------------- Removedor real (Windows Shell: ITransferSource::RecycleItem)

    [Fact]
    public void PastaDescartavelCriadaPeloTesteVaiParaALixeira()
    {
        var directory = CreateFixture();
        var remover = new WindowsRecycleRemover(shell: null, stagingRoot: CreateStagingRoot());
        Assert.True(remover.IsRecycleBinAvailable(directory));
        Assert.True(remover.CanDeleteInCurrentSession(directory));
        var approved = remover.CaptureIdentity(directory);
        Assert.NotNull(approved);

        var result = remover.RemoveToRecycleBin(directory, approved!);

        Assert.True(result.Outcome == ProgramDataRemovalOutcome.SentToRecycleBin, result.Detail);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void ReciclagemNativaComSubpastasEAtributoSomenteLeituraPreservaFileIdELimpaStaging()
    {
        var stagingRoot = CreateStagingRoot();
        var remover = new WindowsRecycleRemover(null, stagingRoot);
        var directory = CreateFixture("Vendor", "Produto");
        var nested = Directory.CreateDirectory(Path.Combine(directory, "Config", "Cache")).FullName;
        File.WriteAllText(Path.Combine(nested, "estado.json"), "{}");
        new DirectoryInfo(directory).Attributes |= FileAttributes.ReadOnly;

        var approved = remover.CaptureIdentity(directory);
        Assert.NotNull(approved);

        var result = remover.RemoveToRecycleBin(directory, approved!);

        Assert.True(result.Outcome == ProgramDataRemovalOutcome.SentToRecycleBin, result.Detail);
        Assert.False(Directory.Exists(directory));
        Assert.Empty(Directory.GetDirectories(stagingRoot));
        Assert.Empty(Directory.GetFiles(stagingRoot, "*.json"));
        Assert.True(new DirectoryInfo(stagingRoot).GetAccessControl().AreAccessRulesProtected);
    }

    [Fact]
    public void FaltaDeEspacoNaLixeiraComArquivoEsparsoNoShellRealRecusaSemExcluirERestauraOrigem()
    {
        var stagingRoot = CreateStagingRoot();
        var remover = new WindowsRecycleRemover(null, stagingRoot);
        var directory = CreateFixture("Vendor", "AppAcimaDaCapacidade");
        var sparseFile = Path.Combine(directory, "volume_esparso.bin");
        CreateZeroDiskSparseFile(sparseFile, logicalSizeBytes: 8L * 1024 * 1024 * 1024 * 1024);

        var approved = remover.CaptureIdentity(directory);
        Assert.NotNull(approved);

        // Exercita ITransferSource::RecycleItem real: retorna COPYENGINE_E_RECYCLE_SIZE_TOO_BIG (0x80270037)
        // sem acionar exclusão permanente, e o removedor restaura a pasta do staging para a origem.
        var result = remover.RemoveToRecycleBin(directory, approved!);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source("Message.Supervised.PermanentDeleteRefused"), result.Detail);
        Assert.Null(result.PreservedPath);
        Assert.True(Directory.Exists(directory), "a pasta deve voltar intacta à origem");
        Assert.Equal(approved, remover.CaptureIdentity(directory));
        Assert.True(File.Exists(Path.Combine(directory, "conteudo.txt")));
        Assert.True(File.Exists(sparseFile));
        Assert.Empty(Directory.GetDirectories(stagingRoot));
        Assert.Empty(Directory.GetFiles(stagingRoot, "*.json"));
    }

    [Fact]
    public void FixacaoPorHandleImpedeRenomeacaoConcorrenteDaPastaEDoAncestralDuranteTransicao()
    {
        var stagingRoot = CreateStagingRoot();
        var directory = CreateFixture("AncestralFixado", "AlvoFixado");
        var parent = Path.GetDirectoryName(directory)!;
        var hookExecuted = false;
        int parentDeleteError = 0;
        int targetDeleteError = 0;

        var remover = new WindowsRecycleRemover(null, stagingRoot)
        {
            AfterOriginPinnedForTest = pinnedOrigin =>
            {
                hookExecuted = true;
                using var tryParent = CreateFileW(@"\\?\" + parent, 0x00010000 /* DELETE */, 7,
                    IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
                parentDeleteError = tryParent.IsInvalid ? Marshal.GetLastWin32Error() : 0;

                using var tryTarget = CreateFileW(@"\\?\" + pinnedOrigin, 0x00010000 /* DELETE */, 7,
                    IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
                targetDeleteError = tryTarget.IsInvalid ? Marshal.GetLastWin32Error() : 0;
            },
        };

        var approved = remover.CaptureIdentity(directory)!;
        var result = remover.RemoveToRecycleBin(directory, approved);

        Assert.True(hookExecuted);
        Assert.Equal(32 /* ERROR_SHARING_VIOLATION */, parentDeleteError);
        Assert.Equal(32 /* ERROR_SHARING_VIOLATION */, targetDeleteError);
        Assert.Equal(ProgramDataRemovalOutcome.SentToRecycleBin, result.Outcome);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void JunctionPlantadaNaOrigemAposIsolamentoNaoAfetaAlvoCanarioNoShellReal()
    {
        var stagingRoot = CreateStagingRoot();
        var directory = CreateFixture("Vendor", "AlvoOriginal");
        var canary = CreateFixture("CanarioProtegido");
        File.WriteAllText(Path.Combine(canary, "intocavel.txt"), "protegido");
        var approved = _remover.CaptureIdentity(directory)!;

        // Fase 1 interrompida para plantar uma junction na origem antes da reciclagem real.
        var interrupter = new WindowsRecycleRemover(null, stagingRoot)
        {
            AfterStageInterruptForTest = _ => true,
        };
        var interrupted = interrupter.RemoveToRecycleBin(directory, approved);
        Assert.Equal(ProgramDataRemovalOutcome.Failed, interrupted.Outcome);
        Assert.NotNull(interrupted.PreservedPath);
        Assert.False(Directory.Exists(directory));

        // Concorrente planta uma junction no caminho original apontando para o canário.
        CreateJunction(directory, canary);
        try
        {
            // A reconciliação não pode atravessar nem sobrescrever a junction plantada na origem.
            var recoveredWhileOccupied = interrupter.RecoverPendingStaging(directory);
            Assert.Equal(0, recoveredWhileOccupied);
            Assert.True(File.Exists(Path.Combine(canary, "intocavel.txt")));
            Assert.Equal(approved, interrupter.CaptureIdentity(interrupted.PreservedPath!));

            // E uma nova tentativa sobre o caminho original (agora junction) é recusada sem tocar no canário.
            var blockedAttempt = _remover.RemoveToRecycleBin(directory, approved);
            Assert.Equal(ProgramDataRemovalOutcome.Failed, blockedAttempt.Outcome);
            Assert.True(File.Exists(Path.Combine(canary, "intocavel.txt")));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: false);
            }
        }

        // Liberada a origem, a recuperação restaura exatamente o objeto aprovado.
        Assert.Equal(1, interrupter.RecoverPendingStaging(directory));
        Assert.Equal(approved, interrupter.CaptureIdentity(directory));
    }

    [Fact]
    public void CaminhoInexistenteFalhaSemExcluirNada()
    {
        var ghost = Path.Combine(Path.GetTempPath(),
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

        Assert.Null(_remover.CaptureIdentity(link));
        var direto = _remover.RemoveToRecycleBin(link, AnyIdentity);
        Assert.Equal(ProgramDataRemovalOutcome.Failed, direto.Outcome);
        Assert.True(Directory.Exists(real), "o alvo real não pode ser tocado");

        var ancestral = _remover.RemoveToRecycleBin(sub, _remover.CaptureIdentity(sub) ?? AnyIdentity);
        Assert.Equal(ProgramDataRemovalOutcome.Failed, ancestral.Outcome);
        Assert.True(Directory.Exists(sub), "o conteúdo sob a junction não pode ser tocado");

        // Remove a junction em si (sem atravessá-la) para o Dispose poder limpar o restante.
        Directory.Delete(link, recursive: false);
    }

    // ------------------------------------- Prova de identidade, concorrência e recuperação (shell simulado)

    private static readonly DirectoryIdentity AnyIdentity = new(0, 0);

    /// <summary>Simula o envio: a "Lixeira" é outra pasta do teste; Directory.Move preserva o FileId como o shell.</summary>
    private static ProgramDataRemovalResult SimulatedRecycle(RecycleIdentityGuard guard, string bin)
    {
        if (!guard.AllowDelete(guard.Path))
        {
            return guard.Verdict(WindowsRecycleRemover.HresultCancelled, 0, aborted: true);
        }

        var recycled = Path.Combine(bin, "$R" + Guid.NewGuid().ToString("N")[..6]);
        Directory.Move(guard.Path, recycled);
        guard.Deleted(0, recycled);
        return guard.Verdict(0, 0, aborted: false);
    }

    [Fact]
    public void EnvioComprovadoPeloFileIdDoItemNaLixeira()
    {
        var directory = CreateFixture();
        var bin = CreateFixture();
        var remover = new WindowsRecycleRemover(guard => SimulatedRecycle(guard, bin), CreateStagingRoot());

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
            return guard.Verdict(0, 0, aborted: false);
        }, CreateStagingRoot());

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
        string? stagedTarget = null;
        var remover = new WindowsRecycleRemover(guard =>
        {
            stagedTarget = guard.Path;
            Directory.Move(guard.Path, moved);
            Directory.CreateDirectory(guard.Path);
            return SimulatedRecycle(guard, bin);
        }, CreateStagingRoot());

        var result = remover.RemoveToRecycleBin(directory, remover.CaptureIdentity(directory)!);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source("Message.Supervised.IdentityChanged"), result.Detail);
        Assert.NotNull(stagedTarget);
        Assert.True(Directory.Exists(stagedTarget!), "a pasta substituta não pode ser enviada");
        Assert.False(Directory.Exists(directory), "o substituto não aprovado jamais pode ser restaurado à origem");
        Assert.True(Directory.Exists(moved), "a original não foi tocada");
        Assert.Empty(Directory.GetDirectories(bin));
    }

    [Fact]
    public void SubstituicaoNaOrigemAposAceiteDoCallbackPreservaSubstitutoEReciclaSomenteAprovado()
    {
        var directory = CreateFixture();
        var displaced = directory + "_deslocada";
        var bin = CreateFixture();
        _fixtures.Add(displaced);
        var approved = _remover.CaptureIdentity(directory)!;

        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path));

            // Janela pós-aceite: na origem pública surge outro objeto antes da mutação do Shell.
            if (Directory.Exists(directory))
            {
                Directory.Move(directory, displaced);
            }
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "substituto_intocavel.txt"), "novo");

            var recycled = Path.Combine(bin, "$R" + Guid.NewGuid().ToString("N")[..6]);
            Directory.Move(guard.Path, recycled);
            guard.Deleted(0, recycled);
            return guard.Verdict(0, 0, aborted: false);
        }, CreateStagingRoot());

        var result = remover.RemoveToRecycleBin(directory, approved);

        Assert.True(File.Exists(Path.Combine(directory, "substituto_intocavel.txt")),
            "o objeto substituto criado na origem jamais pode ser movido pelo Shell");
        Assert.Equal(ProgramDataRemovalOutcome.SentToRecycleBin, result.Outcome);
        var recycledItem = Assert.Single(Directory.GetDirectories(bin));
        Assert.Equal(approved, _remover.CaptureIdentity(recycledItem));
    }

    [Fact]
    public void ItemDeOutraIdentidadeNaLixeiraNuncaEhSucessoERestauraOrigem()
    {
        var directory = CreateFixture();
        var other = CreateFixture();
        var bin = CreateFixture();
        var approved = _remover.CaptureIdentity(directory)!;
        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path));
            var recycled = Path.Combine(bin, "$Routro");
            Directory.Move(other, recycled);
            guard.Deleted(0, recycled);
            return guard.Verdict(0, 0, aborted: false);
        }, CreateStagingRoot());

        var result = remover.RemoveToRecycleBin(directory, approved);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source("Message.Supervised.RecycledOtherObject"), result.Detail);
        Assert.True(Directory.Exists(directory));
        Assert.Equal(approved, remover.CaptureIdentity(directory));
    }

    [Theory]
    [InlineData(unchecked((int)0x80070005), null, ProgramDataRemovalOutcome.Failed)]
    [InlineData(0, null, ProgramDataRemovalOutcome.Failed)]
    [InlineData(unchecked((int)0x800704C7), null, ProgramDataRemovalOutcome.Cancelled)]
    [InlineData(unchecked((int)0x80270000), null, ProgramDataRemovalOutcome.Cancelled)]
    [InlineData(0x00270008, null, ProgramDataRemovalOutcome.Failed)] // sucesso do shell, mas sem item na Lixeira
    public void FalhaOuEnvioSemItemNaLixeiraNaoEhSucessoERestauraOrigem(
        int deleteResult, string? recycled, ProgramDataRemovalOutcome expected)
    {
        var directory = CreateFixture();
        var approved = _remover.CaptureIdentity(directory)!;
        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path));
            guard.Deleted(deleteResult, recycled);
            return guard.Verdict(deleteResult, 0, aborted: false);
        }, CreateStagingRoot());

        var result = remover.RemoveToRecycleBin(directory, approved);

        Assert.Equal(expected, result.Outcome);
        Assert.True(Directory.Exists(directory));
        Assert.Equal(approved, remover.CaptureIdentity(directory));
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
        }, CreateStagingRoot());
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

    [Fact]
    public void FalhaDeAberturaDoHandlePorViolacaoDeCompartilhamentoAbortaSemMoverNada()
    {
        var directory = CreateFixture();
        var approved = _remover.CaptureIdentity(directory)!;
        var shellCalls = 0;
        var remover = new WindowsRecycleRemover(guard =>
        {
            shellCalls++;
            return guard.Verdict(0, 0, aborted: false);
        }, CreateStagingRoot());

        // Outro processo segura a pasta sem FILE_SHARE_DELETE.
        using (var exclusive = CreateFileW(@"\\?\" + directory, 0x0020 | 0x0080, 1 | 2, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero))
        {
            Assert.False(exclusive.IsInvalid);
            var result = remover.RemoveToRecycleBin(directory, approved);

            Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
            Assert.Equal(0, shellCalls);
            Assert.True(Directory.Exists(directory));
            Assert.True(File.Exists(Path.Combine(directory, "conteudo.txt")));
        }
    }

    [Fact]
    public void ArquivoFilhoBloqueadoSemShareDeleteAbortaTransicaoNaFaseASemDeixarDiarioOrfao()
    {
        var stagingRoot = CreateStagingRoot();
        var directory = CreateFixture();
        var childFile = Path.Combine(directory, "em_uso.lock");
        File.WriteAllText(childFile, "ativo");
        var approved = _remover.CaptureIdentity(directory)!;
        var shellCalls = 0;
        var remover = new WindowsRecycleRemover(guard =>
        {
            shellCalls++;
            return guard.Verdict(0, 0, aborted: false);
        }, stagingRoot);

        using (var locked = new FileStream(childFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var result = remover.RemoveToRecycleBin(directory, approved);

            Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
            Assert.Equal(0, shellCalls);
            Assert.True(Directory.Exists(directory));
            Assert.True(File.Exists(childFile));
            Assert.Empty(Directory.Exists(stagingRoot) ? Directory.GetDirectories(stagingRoot) : []);
            Assert.Empty(Directory.Exists(stagingRoot) ? Directory.GetFiles(stagingRoot, "*.json") : []);
        }
    }

    [Fact]
    public void AcessoNegadoMapeiaMensagemCorretaEPreservaPasta()
    {
        var directory = CreateFixture("PaiSemDeleteChild", "AlvoSemPermissao");
        var parent = Path.GetDirectoryName(directory)!;
        var approved = _remover.CaptureIdentity(directory)!;

        // Caso 1: erro nativo de acesso/elevação reportado pela camada de transferência.
        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path));
            guard.Deleted(WindowsRecycleRemover.CopyEngineRequiresElevation, null);
            return guard.Verdict(WindowsRecycleRemover.CopyEngineRequiresElevation, 0, aborted: false);
        }, CreateStagingRoot());

        var result = remover.RemoveToRecycleBin(directory, approved);
        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source("Message.Supervised.AccessDenied"), result.Detail);
        Assert.Equal(approved, remover.CaptureIdentity(directory));

        // Caso 2: negação explícita de DELETE na pasta e de FILE_DELETE_CHILD no pai imediato.
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is { } userSid)
        {
            var parentInfo = new DirectoryInfo(parent);
            var childInfo = new DirectoryInfo(directory);
            var parentAcl = parentInfo.GetAccessControl();
            var childAcl = childInfo.GetAccessControl();
            var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

            var denyChildUser = new FileSystemAccessRule(
                userSid, FileSystemRights.Delete, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny);
            var denyParentUser = new FileSystemAccessRule(
                userSid, FileSystemRights.DeleteSubdirectoriesAndFiles, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny);
            var denyChildAdmins = new FileSystemAccessRule(
                adminsSid, FileSystemRights.Delete, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny);
            var denyParentAdmins = new FileSystemAccessRule(
                adminsSid, FileSystemRights.DeleteSubdirectoriesAndFiles, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny);

            parentAcl.AddAccessRule(denyParentUser);
            childAcl.AddAccessRule(denyChildUser);
            if (Environment.IsPrivilegedProcess)
            {
                parentAcl.AddAccessRule(denyParentAdmins);
                childAcl.AddAccessRule(denyChildAdmins);
            }
            parentInfo.SetAccessControl(parentAcl);
            childInfo.SetAccessControl(childAcl);
            try
            {
                Assert.False(remover.CanDeleteInCurrentSession(directory));
                var deniedOpen = remover.RemoveToRecycleBin(directory, approved);
                Assert.Equal(ProgramDataRemovalOutcome.Failed, deniedOpen.Outcome);
                Assert.Equal(LocalizationService.Source("Message.Supervised.AccessDenied"), deniedOpen.Detail);
                Assert.True(File.Exists(Path.Combine(directory, "conteudo.txt")));
            }
            finally
            {
                if (Environment.IsPrivilegedProcess)
                {
                    childAcl.RemoveAccessRule(denyChildAdmins);
                    parentAcl.RemoveAccessRule(denyParentAdmins);
                }
                childAcl.RemoveAccessRule(denyChildUser);
                parentAcl.RemoveAccessRule(denyParentUser);
                childInfo.SetAccessControl(childAcl);
                parentInfo.SetAccessControl(parentAcl);
            }
        }
    }

    [Fact]
    public void OrigemOcupadaPorNovoConteudoDuranteFalhaPreservaAmbosSemSobrescrever()
    {
        var stagingRoot = CreateStagingRoot();
        var directory = CreateFixture("Vendor", "AppResiduo");
        var approved = _remover.CaptureIdentity(directory)!;

        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path));

            // Enquanto a pasta aprovada está isolada no staging, um novo diretório surge na origem.
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "novo_conteudo.txt"), "intocável");

            // Falha na reciclagem (ex.: Lixeira cheia).
            guard.Deleted(WindowsRecycleRemover.CopyEngineRecycleSizeTooBig, null);
            return guard.Verdict(WindowsRecycleRemover.CopyEngineRecycleSizeTooBig, 0, aborted: false);
        }, stagingRoot);

        var result = remover.RemoveToRecycleBin(directory, approved);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.NotNull(result.PreservedPath);
        Assert.Contains(result.PreservedPath!, result.Detail, StringComparison.Ordinal);

        // O novo conteúdo na origem não foi sobrescrito.
        Assert.True(File.Exists(Path.Combine(directory, "novo_conteudo.txt")));
        Assert.False(File.Exists(Path.Combine(directory, "conteudo.txt")));

        // O objeto aprovado permaneceu íntegro e com o mesmo FileId no staging, com diário preservado.
        Assert.True(Directory.Exists(result.PreservedPath!));
        Assert.Equal(approved, remover.CaptureIdentity(result.PreservedPath!));
        Assert.True(File.Exists(Path.Combine(result.PreservedPath!, "conteudo.txt")));
        Assert.Single(Directory.GetFiles(stagingRoot, "*.json"));
    }

    [Fact]
    public void AncestralSubstituidoPorJunctionDuranteFalhaImpedeRollbackInseguroEPreservaStaging()
    {
        var stagingRoot = CreateStagingRoot();
        var baseDir = CreateFixture();
        var originParent = Path.Combine(baseDir, "VendorParent");
        var directory = Path.Combine(originParent, "App");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "original.txt"), "dados");
        var canaryParent = Path.Combine(baseDir, "CanaryParent");
        Directory.CreateDirectory(canaryParent);

        var approved = _remover.CaptureIdentity(directory)!;
        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path));

            // Durante a Fase B, o pai original é trocado por uma junction apontando para outra árvore.
            Directory.Delete(originParent, recursive: false);
            CreateJunction(originParent, canaryParent);

            guard.Deleted(WindowsRecycleRemover.CopyEngineRecycleBinNotFound, null);
            return guard.Verdict(WindowsRecycleRemover.CopyEngineRecycleBinNotFound, 0, aborted: false);
        }, stagingRoot);

        try
        {
            var result = remover.RemoveToRecycleBin(directory, approved);

            Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
            Assert.NotNull(result.PreservedPath);
            Assert.Empty(Directory.GetFileSystemEntries(canaryParent));
            Assert.Equal(approved, remover.CaptureIdentity(result.PreservedPath!));
            Assert.True(File.Exists(Path.Combine(result.PreservedPath!, "original.txt")));
        }
        finally
        {
            if (Directory.Exists(originParent) && File.GetAttributes(originParent).HasFlag(FileAttributes.ReparsePoint))
            {
                Directory.Delete(originParent, recursive: false);
            }
        }
    }

    [Fact]
    public void InterrupcaoAposMovimentacaoIntermediariaPreservaDiarioERecuperaQuandoOrigemSegura()
    {
        var stagingRoot = CreateStagingRoot();
        var directory = CreateFixture("Vendor", "AppInterrompido");
        var approved = _remover.CaptureIdentity(directory)!;

        var interruptedRemover = new WindowsRecycleRemover(_ => throw new InvalidOperationException("não deve executar"), stagingRoot)
        {
            AfterStageInterruptForTest = _ => true,
        };

        var interrupted = interruptedRemover.RemoveToRecycleBin(directory, approved);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, interrupted.Outcome);
        Assert.NotNull(interrupted.PreservedPath);
        Assert.False(Directory.Exists(directory));
        Assert.Equal(approved, interruptedRemover.CaptureIdentity(interrupted.PreservedPath!));
        Assert.Single(Directory.GetFiles(stagingRoot, "*.json"));

        // Enquanto a origem estiver ocupada por novo conteúdo, a reconciliação não sobrescreve.
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "ocupado.txt"), "novo");
        Assert.Equal(0, interruptedRemover.RecoverPendingStaging(directory));
        Assert.True(File.Exists(Path.Combine(directory, "ocupado.txt")));
        Assert.Equal(approved, interruptedRemover.CaptureIdentity(interrupted.PreservedPath!));

        // Desocupada a origem, a reconciliação restaura atomicamente por handle e limpa o diário.
        Directory.Delete(directory, recursive: true);
        Assert.Equal(1, interruptedRemover.RecoverPendingStaging(directory));
        Assert.True(Directory.Exists(directory));
        Assert.Equal(approved, interruptedRemover.CaptureIdentity(directory));
        Assert.True(File.Exists(Path.Combine(directory, "conteudo.txt")));
        Assert.Empty(Directory.GetDirectories(stagingRoot));
        Assert.Empty(Directory.GetFiles(stagingRoot, "*.json"));
    }

    [Fact]
    public void AreaIntermediariaSobrepostaOuComJunctionEhRecusadaSemMoverNada()
    {
        var directory = CreateFixture("Vendor", "App");
        var approved = _remover.CaptureIdentity(directory)!;

        // Caso 1: staging dentro da própria árvore da origem.
        var overlapping = new WindowsRecycleRemover(null, Path.Combine(directory, "SubStaging"));
        var overlapResult = overlapping.RemoveToRecycleBin(directory, approved);
        Assert.Equal(ProgramDataRemovalOutcome.Failed, overlapResult.Outcome);
        Assert.Equal(approved, _remover.CaptureIdentity(directory));

        // Caso 2: staging apontando através de uma junction.
        var realStage = CreateFixture("RealStage");
        var linkStage = Path.Combine(CreateFixture("LinkHolder"), "StageJunction");
        CreateJunction(linkStage, realStage);
        try
        {
            var viaJunction = new WindowsRecycleRemover(null, Path.Combine(linkStage, "Inner"));
            var junctionResult = viaJunction.RemoveToRecycleBin(directory, approved);
            Assert.Equal(ProgramDataRemovalOutcome.Failed, junctionResult.Outcome);
            Assert.Equal(approved, _remover.CaptureIdentity(directory));
        }
        finally
        {
            if (Directory.Exists(linkStage))
            {
                Directory.Delete(linkStage, recursive: false);
            }
        }
    }

    [Fact]
    public void AreaIntermediariaEmOutroVolumeEhRecusadaSemMoverNemCopiar()
    {
        var directory = CreateFixture("Vendor", "App");
        var otherVolumeStage = Path.Combine(AppContext.BaseDirectory, "StageCrossVol_" + Guid.NewGuid().ToString("N"));
        if (!ResidueQuarantineService.RequiresCrossVolume(directory, otherVolumeStage))
        {
            return;
        }

        try
        {
            var approved = _remover.CaptureIdentity(directory)!;
            var shellCalls = 0;
            var remover = new WindowsRecycleRemover(guard =>
            {
                shellCalls++;
                return guard.Verdict(0, 0, aborted: false);
            }, otherVolumeStage);

            var result = remover.RemoveToRecycleBin(directory, approved);

            Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
            Assert.Equal(LocalizationService.Source("Message.QuarantineIsOnAnotherVolumeTheMoveWas"), result.Detail);
            Assert.Equal(0, shellCalls);
            Assert.True(Directory.Exists(directory));
            Assert.Equal(approved, _remover.CaptureIdentity(directory));
        }
        finally
        {
            if (Directory.Exists(otherVolumeStage))
            {
                Directory.Delete(otherVolumeStage, recursive: true);
            }
        }
    }

    [Fact]
    public async Task TravaDeStagingSincronizaContencaoCurtaERecusaTravaIndireta()
    {
        var stagingRoot = CreateStagingRoot();
        Directory.CreateDirectory(stagingRoot);
        var lockPath = Path.Combine(stagingRoot, "staging.lock");
        var directory = CreateFixture();
        var bin = CreateFixture();
        var approved = _remover.CaptureIdentity(directory)!;
        var remover = new WindowsRecycleRemover(guard => SimulatedRecycle(guard, bin), stagingRoot);

        // Contenção curta por outra instância segurando staging.lock: aguarda liberação e conclui.
        using (var externalLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var releaseTask = Task.Run(async () =>
            {
                await Task.Delay(150);
                externalLock.Dispose();
            });
            var contendedResult = remover.RemoveToRecycleBin(directory, approved);
            await releaseTask;
            Assert.Equal(ProgramDataRemovalOutcome.SentToRecycleBin, contendedResult.Outcome);
        }

        // Se staging.lock for substituído por um diretório/reparse point, falha imediatamente sem mover a origem.
        File.Delete(lockPath);
        Directory.CreateDirectory(lockPath);
        var secondDir = CreateFixture();
        var secondApproved = _remover.CaptureIdentity(secondDir)!;
        var invalidLockResult = remover.RemoveToRecycleBin(secondDir, secondApproved);
        Assert.Equal(ProgramDataRemovalOutcome.Failed, invalidLockResult.Outcome);
        Assert.Equal(secondApproved, _remover.CaptureIdentity(secondDir));
    }

    [Theory]
    [InlineData(WindowsRecycleRemover.CopyEngineRecycleBinNotFound, "Message.Supervised.BinUnavailable")]
    [InlineData(WindowsRecycleRemover.CopyEngineRecycleForceNuke, "Message.Supervised.BinUnavailable")]
    [InlineData(WindowsRecycleRemover.CopyEngineRecycleSizeTooBig, "Message.Supervised.PermanentDeleteRefused")]
    [InlineData(WindowsRecycleRemover.CopyEngineRecyclePathTooLong, "Message.Supervised.PermanentDeleteRefused")]
    [InlineData(WindowsRecycleRemover.CopyEngineAccessDeniedReadOnly, "Message.Supervised.AccessDenied")]
    public void ErrosNativosDeReciclagemMapeiamDiagnosticoSemExclusaoERestauramOrigem(int nativeHr, string expectedKey)
    {
        var directory = CreateFixture();
        var approved = _remover.CaptureIdentity(directory)!;
        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path));
            guard.Deleted(nativeHr, null);
            return guard.Verdict(nativeHr, 0, aborted: false);
        }, CreateStagingRoot());

        var result = remover.RemoveToRecycleBin(directory, approved);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source(expectedKey), result.Detail);
        Assert.Equal(approved, remover.CaptureIdentity(directory));
        Assert.True(File.Exists(Path.Combine(directory, "conteudo.txt")));
    }

    [Fact]
    public void TransferAdviseSinkVetaSobrescritaPerdaDeCriptografiaEFalhasDeArquivo()
    {
        var overwriteSink = new WindowsRecycleRemover.TransferAdviseSink();
        Assert.Equal(WindowsRecycleRemover.CopyEngineUserCancelled,
            overwriteSink.ConfirmOverwrite(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
        Assert.True(overwriteSink.Aborted);
        Assert.Equal(0, overwriteSink.FailureHresult);

        var encryptionSink = new WindowsRecycleRemover.TransferAdviseSink();
        Assert.Equal(WindowsRecycleRemover.CopyEngineUserCancelled,
            encryptionSink.ConfirmEncryptionLoss(IntPtr.Zero));
        Assert.True(encryptionSink.Aborted);

        var fileFailureSink = new WindowsRecycleRemover.TransferAdviseSink();
        Assert.Equal(WindowsRecycleRemover.CopyEngineUserCancelled,
            fileFailureSink.FileFailure(IntPtr.Zero, IntPtr.Zero, WindowsRecycleRemover.CopyEngineRecycleSizeTooBig, IntPtr.Zero, 0));
        Assert.True(fileFailureSink.Aborted);
        Assert.Equal(WindowsRecycleRemover.CopyEngineRecycleSizeTooBig, fileFailureSink.FailureHresult);
    }

    [Theory]
    [InlineData(unchecked((int)0x80004005), 0, false, true, ProgramDataRemovalOutcome.Failed)]
    [InlineData(0, 0, true, true, ProgramDataRemovalOutcome.Cancelled)]
    [InlineData(0, unchecked((int)0x80004005), false, true, ProgramDataRemovalOutcome.Failed)]
    [InlineData(0x00270008, 1, false, true, ProgramDataRemovalOutcome.SentToRecycleBin)]
    [InlineData(0, 0, false, false, ProgramDataRemovalOutcome.Failed)]
    public void VereditoTambemDependeDoResultadoGlobal(
        int performed, int query, bool aborted, bool sourceVerified, ProgramDataRemovalOutcome expected)
    {
        var approved = new DirectoryIdentity(7, 42);
        var original = Path.Combine(Path.GetTempPath(), "original");
        var recycled = Path.Combine(Path.GetTempPath(), "recycled");
        var moved = false;
        var guard = new RecycleIdentityGuard(original, approved,
            path => path == (moved ? recycled : original) ? approved : null,
            path => sourceVerified && path == original);

        Assert.True(guard.AllowDelete(original));
        moved = true;
        guard.Deleted(0x00270008, recycled);

        Assert.Equal(expected, guard.Verdict(performed, query, aborted).Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CallbackAusenteOuDuplicadoAposAprovacaoNaoConfirmaEnvio(bool duplicate)
    {
        var approved = new DirectoryIdentity(7, 42);
        var guard = new RecycleIdentityGuard("original", approved, _ => approved, _ => true);
        Assert.True(guard.AllowDelete("original"));
        if (duplicate)
        {
            guard.Deleted(unchecked((int)0x80004005), null);
            guard.Deleted(0, "recycled");
        }

        Assert.Equal(ProgramDataRemovalOutcome.Failed, guard.Verdict(0, 0, aborted: false).Outcome);
    }

    [Fact]
    public void SolicitacaoPermanenteEhRecusadaAntesDeMovimentarAPasta()
    {
        var directory = CreateFixture();
        Directory.CreateDirectory(Path.Combine(directory, "Sub"));
        File.WriteAllText(Path.Combine(directory, "Sub", "interno.txt"), "descartável");
        var remover = new WindowsRecycleRemover(guard =>
        {
            // Simula a solicitação ao callback, sem pedir exclusão ao Shell.
            Assert.False(guard.AllowDelete(guard.Path, recycling: false));
            return guard.Verdict(WindowsRecycleRemover.HresultCancelled, 0, aborted: true);
        }, CreateStagingRoot());

        var result = remover.RemoveToRecycleBin(directory, remover.CaptureIdentity(directory)!);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(LocalizationService.Source("Message.Supervised.PermanentDeleteRefused"), result.Detail);
        Assert.True(File.Exists(Path.Combine(directory, "conteudo.txt")));
        Assert.True(File.Exists(Path.Combine(directory, "Sub", "interno.txt")));
    }

    [Fact]
    public void ExclusaoItemAItemAposAprovarAPastaEhRecusadaEmCadaItem()
    {
        // Pasta aprovada como reciclagem, mas um callback adicional tenta excluir itens internos.
        var directory = CreateFixture();
        var remover = new WindowsRecycleRemover(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path, recycling: true));
            Assert.False(guard.AllowDelete(Path.Combine(guard.Path, "conteudo.txt"), recycling: true));
            Assert.False(guard.AllowDelete(guard.Path, recycling: true));
            return guard.Verdict(0, 0, aborted: false);
        }, CreateStagingRoot());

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
            return guard.Verdict(0, 0, aborted: false);
        }, CreateStagingRoot());

        var result = remover.RemoveToRecycleBin(directory, remover.CaptureIdentity(directory)!);

        Assert.Equal(ProgramDataRemovalOutcome.Failed, result.Outcome);
    }

    // ------------------------------------------------------------- Utilitários de laboratório descartável

    private static void CreateZeroDiskSparseFile(string path, long logicalSizeBytes)
    {
        const uint FsctlSetSparse = 0x000900C4;
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        if (!DeviceIoControl(stream.SafeFileHandle, FsctlSetSparse, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        stream.SetLength(logicalSizeBytes);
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

    private static void CleanupRecycledTestFixtures()
    {
        var root = Path.GetPathRoot(Path.GetTempPath());
        if (string.IsNullOrEmpty(root))
        {
            return;
        }

        var recycleRoot = Path.Combine(root, "$Recycle.Bin");
        if (!Directory.Exists(recycleRoot))
        {
            return;
        }

        foreach (var sidFolder in Directory.EnumerateDirectories(recycleRoot))
        {
            IEnumerable<string> indexFiles;
            try
            {
                indexFiles = Directory.EnumerateFiles(sidFolder, "$I*").ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var indexFile in indexFiles)
            {
                try
                {
                    var bytes = File.ReadAllBytes(indexFile);
                    if (bytes.Length < 30)
                    {
                        continue;
                    }

                    var charCount = BitConverter.ToInt32(bytes, 24);
                    if (charCount <= 1 || 28 + (charCount - 1) * 2 > bytes.Length)
                    {
                        continue;
                    }

                    var recordedPath = Encoding.Unicode.GetString(bytes, 28, (charCount - 1) * 2);
                    if (!recordedPath.Contains("WinCoreSupervised", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var dataPath = Path.Combine(sidFolder, "$R" + Path.GetFileName(indexFile)[2..]);
                    if (Directory.Exists(dataPath))
                    {
                        ClearReadOnlyRecursive(dataPath);
                        Directory.Delete(dataPath, recursive: true);
                    }

                    File.Delete(indexFile);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static void ClearReadOnlyRecursive(string directoryPath)
    {
        var dirInfo = new DirectoryInfo(directoryPath);
        if ((dirInfo.Attributes & FileAttributes.ReadOnly) != 0)
        {
            dirInfo.Attributes &= ~FileAttributes.ReadOnly;
        }

        foreach (var sub in dirInfo.EnumerateDirectories("*", SearchOption.AllDirectories))
        {
            if ((sub.Attributes & FileAttributes.ReadOnly) != 0)
            {
                sub.Attributes &= ~FileAttributes.ReadOnly;
            }
        }

        foreach (var file in dirInfo.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            if ((file.Attributes & FileAttributes.ReadOnly) != 0)
            {
                file.Attributes &= ~FileAttributes.ReadOnly;
            }
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, uint share, IntPtr securityAttributes, uint disposition,
        uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle handle, uint ioControlCode, IntPtr inBuffer, uint inBufferSize,
        IntPtr outBuffer, uint outBufferSize, out uint bytesReturned, IntPtr overlapped);
}
