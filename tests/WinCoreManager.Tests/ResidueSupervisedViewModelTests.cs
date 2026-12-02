using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>
/// Fluxo da remoção supervisionada no ViewModel: revalidação obrigatória, confirmação explícita,
/// envio à Lixeira na sessão com direito de exclusão, elevação por UAC quando a pasta é protegida
/// (cancelamento do UAC e falha preservam a pasta) e nunca haver substituição por exclusão
/// permanente.
/// </summary>
public class ResidueSupervisedViewModelTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("supervised-vm");
    private readonly FakeResidueRegistryReader _reader = new();
    private readonly FakeResidueRegistryWriter _writer = new();
    private readonly FakeHistoryService _history = new();
    private readonly FakeQuarantineService _quarantine = new();
    private readonly FakeRecycleRemover _remover = new();
    private readonly ResidueCleanupExecutor _executor;
    private readonly InstalledProgram _program;

    public ResidueSupervisedViewModelTests()
    {
        _program = Program();
        _executor = new ResidueCleanupExecutor(_quarantine, _reader, _writer, _history);
    }

    public void Dispose() => _env.Dispose();

    private static InstalledProgram Program() => new()
    {
        Name = "Exemplo App",
        Publisher = "Fabricante Exemplo",
        RegistryKeyName = "ExemploApp",
        RegistryPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ExemploApp",
        Is64Bit = true,
        InstallLocation = "",
    };

    private static ResidueItem Item(ResidueCategory category, string location, ResidueConfidence confidence,
        bool requiresPrivilegedCleanup = false, string? fingerprint = null) => new()
    {
        Id = Guid.NewGuid(),
        Category = category,
        Location = location,
        Confidence = confidence,
        Fingerprint = fingerprint,
        Justifications = ["teste"],
        SizeBytes = 1024,
        RequiresPrivilegedCleanup = requiresPrivilegedCleanup,
    };

    private ResidueItem EligibleItem() => Item(ResidueCategory.Folder,
        Path.Combine(_env.ProgramData, "VS Revo Group", "Exemplo App"),
        ResidueConfidence.High, requiresPrivilegedCleanup: true, fingerprint: "conteúdo");

    private ResidueScanViewModel CreateViewModel(IResidueAnalysisService analysis)
    {
        // O planner compartilha a MESMA fonte de análise da varredura: a revalidação do comando
        // encontra exatamente o item apresentado (a detecção real não conhece itens sintéticos).
        return new ResidueScanViewModel(
            _program, [_program], analysis, new ResidueCleanupPlanner(analysis), _executor, _quarantine,
            new ImmediateSynchronizationContext(), pathRules: _env.Rules, recycleRemover: _remover);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        for (var waited = 0; waited < timeoutMs && !condition(); waited += 10)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private async Task<ResidueScanViewModel> ScannedAsync(params ResidueItem[] items)
    {
        var viewModel = CreateViewModel(new FakeResidueAnalysisService
        {
            Result = new ResidueScanResult { Program = _program, Items = items },
        });
        viewModel.ScanCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsScanning);
        return viewModel;
    }

    // ---------------------------------------------------------------- Classificação

    [Fact]
    public async Task PastaElegivelDeProgramDataGanhaBotaoEExclusaoDoLote()
    {
        var eligible = EligibleItem();
        var viewModel = await ScannedAsync(
            eligible,
            Item(ResidueCategory.Folder, Path.Combine(_env.ProgramFiles, "Fabricante", "App"), ResidueConfidence.High),
            Item(ResidueCategory.Folder, Path.Combine(_env.ProgramData, "Outro"), ResidueConfidence.Medium),
            Item(ResidueCategory.File, Path.Combine(_env.ProgramData, "rastro.log"), ResidueConfidence.High),
            Item(ResidueCategory.RegistryKey, @"HKEY_LOCAL_MACHINE\SOFTWARE\Exemplo App", ResidueConfidence.High));

        var eligibleRow = Assert.Single(viewModel.Rows, row => row.Item.Id == eligible.Id);
        Assert.True(eligibleRow.CanRemoveSupervised);
        Assert.False(eligibleRow.CanSelect);
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.Supervised.BatchExcluded"), eligibleRow.UnavailableReason);

        Assert.False(viewModel.Rows.Single(row => row.Item.Location.StartsWith(_env.ProgramFiles)).CanRemoveSupervised);
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.MachineReadOnly"),
            viewModel.Rows.Single(row => row.Item.Location.StartsWith(_env.ProgramFiles)).UnavailableReason);
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.Supervised.NoOwnership"),
            viewModel.Rows.Single(row => row.Item.Location == Path.Combine(_env.ProgramData, "Outro")).UnavailableReason);
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.Supervised.OnlyFolders"),
            viewModel.Rows.Single(row => row.Item.Category == ResidueCategory.File).UnavailableReason);
        Assert.Equal(LocalizationService.Source("ResidueAdvanced.MachineReadOnly"),
            viewModel.Rows.Single(row => row.Item.IsRegistry).UnavailableReason);

        Assert.Equal(5, viewModel.ProtectedMachineCount);
    }

    // ---------------------------------------------------------------- Remoção direta

    [Fact]
    public async Task RemocaoDiretaEnviaParaALixeiraERetiraALinha()
    {
        var eligible = EligibleItem();
        var viewModel = await ScannedAsync(eligible);
        viewModel.ConfirmHandler = _ => Task.FromResult(true);

        var row = Assert.Single(viewModel.Rows, r => r.Item.Id == eligible.Id);
        await viewModel.RemoveResidueCommand.ExecuteAsync(row);

        Assert.Equal(1, _remover.RemoveCalls);
        Assert.Equal(eligible.Location, Assert.Single(_remover.RemovedPaths));
        Assert.Equal(new DirectoryIdentity(7, 42), Assert.Single(_remover.ApprovedIdentities));
        Assert.Empty(viewModel.Rows);
        Assert.Equal(LocalizationService.Source("Message.Supervised.SentToRecycleBin0", eligible.Location),
            viewModel.StatusText);
    }

    [Fact]
    public async Task ConfirmacaoNegadaNaoRemoveNada()
    {
        var eligible = EligibleItem();
        var viewModel = await ScannedAsync(eligible);
        viewModel.ConfirmHandler = _ => Task.FromResult(false);

        await viewModel.RemoveResidueCommand.ExecuteAsync(Assert.Single(viewModel.Rows));

        Assert.Equal(0, _remover.RemoveCalls);
        Assert.Single(viewModel.Rows);
    }

    [Fact]
    public async Task FalhaNaLixeiraMantemALinhaEOfereceRemocaoManual()
    {
        var eligible = EligibleItem();
        var viewModel = await ScannedAsync(eligible);
        _remover.RemovalResult = new(ProgramDataRemovalOutcome.Failed, "acesso negado");
        viewModel.ConfirmHandler = _ => Task.FromResult(true);
        string? opened = null;
        viewModel.OpenLocationHandler = path =>
        {
            opened = path;
            return Task.FromResult(true);
        };

        var row = Assert.Single(viewModel.Rows);
        await viewModel.RemoveResidueCommand.ExecuteAsync(row);

        Assert.Equal(1, _remover.RemoveCalls);
        Assert.Single(viewModel.Rows, r => r.Item.Id == eligible.Id);
        Assert.Equal(eligible.Location, opened);
        Assert.Equal(LocalizationService.Source("Message.Supervised.Failed0", "acesso negado"), viewModel.StatusText);
    }

    [Fact]
    public async Task FalhaComPastaPreservadaNoStagingAbreCaminhoPreservadoEmVezDaOrigemOcupada()
    {
        var eligible = EligibleItem();
        var preservedStage = Path.Combine(_env.Root, "Staging", "ItemPreservado");
        var viewModel = await ScannedAsync(eligible);
        _remover.RemovalResult = new(ProgramDataRemovalOutcome.Failed, "origem ocupada", PreservedPath: preservedStage);
        viewModel.ConfirmHandler = _ => Task.FromResult(true);
        string? opened = null;
        viewModel.OpenLocationHandler = path =>
        {
            opened = path;
            return Task.FromResult(true);
        };

        await viewModel.RemoveResidueCommand.ExecuteAsync(Assert.Single(viewModel.Rows));

        Assert.Equal(1, _remover.RemoveCalls);
        Assert.Equal(preservedStage, opened);
    }

    [Fact]
    public async Task LixeiraIndisponivelCancelaSemExcluirEOfereceManual()
    {
        var eligible = EligibleItem();
        var viewModel = await ScannedAsync(eligible);
        _remover.BinAvailable = false;
        viewModel.ConfirmHandler = _ => Task.FromResult(true);
        string? opened = null;
        viewModel.OpenLocationHandler = path =>
        {
            opened = path;
            return Task.FromResult(true);
        };

        await viewModel.RemoveResidueCommand.ExecuteAsync(Assert.Single(viewModel.Rows));

        Assert.Equal(0, _remover.RemoveCalls);
        Assert.Single(viewModel.Rows);
        Assert.Equal(eligible.Location, opened);
        Assert.Equal(LocalizationService.Source("Message.Supervised.BinUnavailable"), viewModel.StatusText);
    }

    [Fact]
    public async Task IdentidadeIlegivelNaoEnviaNadaALixeira()
    {
        var eligible = EligibleItem();
        var viewModel = await ScannedAsync(eligible);
        _remover.Identity = null;
        viewModel.ConfirmHandler = _ => Task.FromResult(true);

        await viewModel.RemoveResidueCommand.ExecuteAsync(Assert.Single(viewModel.Rows));

        Assert.Equal(0, _remover.RemoveCalls);
        Assert.Single(viewModel.Rows);
        Assert.Equal(
            LocalizationService.Source("Message.Supervised.ValidateFailed0",
                LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview")),
            viewModel.StatusText);
    }

    // ---------------------------------------------------------------- Elevação
    // Independe de o processo de teste ser administrador (runner do GitHub é elevado): a decisão
    // usa só a permissão efetiva informada pelo removedor.

    [Fact]
    public async Task PastaProtegidaSolicitaElevacaoECancelamentoDoUacPreservaTudo()
    {
        var eligible = EligibleItem();
        var viewModel = await ScannedAsync(eligible);
        _remover.CanDelete = false;
        viewModel.ConfirmHandler = _ => Task.FromResult(true);
        ResidueRemovalPayload? transferred = null;
        viewModel.RequestElevation = payload =>
        {
            transferred = payload;
            return Task.FromResult(AdministratorRestartResult.Cancelled);
        };

        await viewModel.RemoveResidueCommand.ExecuteAsync(Assert.Single(viewModel.Rows));

        Assert.Equal(0, _remover.RemoveCalls);
        Assert.Single(viewModel.Rows);
        Assert.NotNull(transferred);
        Assert.Equal(eligible.Location, transferred!.ResiduePath);
        Assert.Equal(_program.RegistryPath, transferred.RegistryPath);
        Assert.Equal(LocalizationService.Source("Message.Supervised.UacCancelled"), viewModel.StatusText);
    }

    [Fact]
    public async Task FalhaDeElevacaoOfereceRemocaoManualESemRemocao()
    {
        var eligible = EligibleItem();
        var viewModel = await ScannedAsync(eligible);
        _remover.CanDelete = false;
        viewModel.ConfirmHandler = _ => Task.FromResult(true);
        var opened = new List<string>();
        viewModel.OpenLocationHandler = path =>
        {
            opened.Add(path);
            return Task.FromResult(true);
        };
        viewModel.RequestElevation = _ => Task.FromResult(AdministratorRestartResult.Failed);

        await viewModel.RemoveResidueCommand.ExecuteAsync(Assert.Single(viewModel.Rows));

        Assert.Equal(0, _remover.RemoveCalls);
        Assert.Single(viewModel.Rows);
        Assert.Equal([eligible.Location], opened);
    }

    [Fact]
    public async Task ElevacaoSucedidaTransfereASessaoSemRemoverNaSessaoAtual()
    {
        var eligible = EligibleItem();
        var viewModel = await ScannedAsync(eligible);
        _remover.CanDelete = false;
        viewModel.ConfirmHandler = _ => Task.FromResult(true);
        viewModel.RequestElevation = _ => Task.FromResult(AdministratorRestartResult.Transferred);

        await viewModel.RemoveResidueCommand.ExecuteAsync(Assert.Single(viewModel.Rows));

        Assert.Equal(0, _remover.RemoveCalls);
        Assert.Single(viewModel.Rows);
    }

    // ---------------------------------------------------------------- Revalidação

    [Fact]
    public async Task MudancaAposAPreviaBloqueiaARemocao()
    {
        var eligible = EligibleItem();
        var viewModel = CreateViewModel(new SequentialAnalysis(
            new ResidueScanResult { Program = _program, Items = [eligible] },
            new ResidueScanResult { Program = _program, Items = [] }));
        viewModel.ConfirmHandler = _ => Task.FromResult(true);
        viewModel.ScanCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsScanning);

        await viewModel.RemoveResidueCommand.ExecuteAsync(Assert.Single(viewModel.Rows));

        Assert.Equal(0, _remover.RemoveCalls);
        Assert.Single(viewModel.Rows);
        Assert.Equal(
            LocalizationService.Source("Message.Supervised.ValidateFailed0",
                LocalizationService.Source("Message.TheItemChangedOrDisappearedSinceThePreview")),
            viewModel.StatusText);
    }

    private sealed class SequentialAnalysis(params ResidueScanResult[] results) : IResidueAnalysisService
    {
        private int _index;

        public Task<ResidueScanReport> AnalyzeAsync(InstalledProgram program, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ResidueScanResult> DetectAsync(InstalledProgram program,
            IReadOnlyList<InstalledProgram> allPrograms, CancellationToken cancellationToken = default) =>
            Task.FromResult(results[Math.Min(_index++, results.Length - 1)]);
    }

    private sealed class FakeRecycleRemover : IResidueRecycleRemover
    {
        public bool BinAvailable { get; set; } = true;

        public bool CanDelete { get; set; } = true;

        public ProgramDataRemovalResult RemovalResult { get; set; } =
            new(ProgramDataRemovalOutcome.SentToRecycleBin, string.Empty);

        public int RemoveCalls { get; private set; }

        public List<string> RemovedPaths { get; } = [];

        public bool IsRecycleBinAvailable(string directoryPath) => BinAvailable;

        public bool CanDeleteInCurrentSession(string directoryPath) => CanDelete;

        public DirectoryIdentity? Identity { get; set; } = new(7, 42);

        public List<DirectoryIdentity> ApprovedIdentities { get; } = [];

        public DirectoryIdentity? CaptureIdentity(string directoryPath) => Identity;

        public ProgramDataRemovalResult RemoveToRecycleBin(string directoryPath, DirectoryIdentity approved)
        {
            RemoveCalls++;
            RemovedPaths.Add(directoryPath);
            ApprovedIdentities.Add(approved);
            return RemovalResult;
        }
    }
}
