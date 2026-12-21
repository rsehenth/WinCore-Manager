using System.ComponentModel;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>Análise falsa: devolve a lista configurada (nenhum acesso a disco/Registro).</summary>
public sealed class FakeResidueAnalysisService : IResidueAnalysisService
{
    public ResidueScanResult Result { get; set; } = new()
    {
        Program = new InstalledProgram { Name = "X", RegistryKeyName = "X", RegistryPath = "HKLM\\...\\X" },
    };

    public int DetectCalls { get; private set; }

    public Task<ResidueScanReport> AnalyzeAsync(InstalledProgram program, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ResidueScanResult> DetectAsync(InstalledProgram program, IReadOnlyList<InstalledProgram> allPrograms, CancellationToken cancellationToken = default)
    {
        DetectCalls++;
        return Task.FromResult(new ResidueScanResult
        {
            Program = program,
            Items = Result.Items,
            ScanFailed = Result.ScanFailed,
            Error = Result.Error,
        });
    }
}

/// <summary>Quarentena falsa: movimentações simuladas em memória.</summary>
public sealed class FakeQuarantineService : IResidueQuarantineService
{
    public List<QuarantineEntry> Entries { get; } = [];

    public bool FailNextMove { get; set; }

    public bool FailNextExport { get; set; }

    public QuarantineEntry MoveToQuarantine(string originalPath, ResidueCategory category, string programName, CancellationToken ct, string? expectedFingerprint = null)
    {
        if (FailNextMove)
        {
            FailNextMove = false;
            throw new InvalidOperationException("falha simulada de movimentação");
        }

        var entry = new QuarantineEntry
        {
            Id = Guid.NewGuid(),
            OriginalPath = originalPath,
            QuarantinedPath = $@"C:\quarentena\{Guid.NewGuid():N}",
            Category = category,
            ProgramName = programName,
            Timestamp = DateTimeOffset.Now,
        };
        Entries.Add(entry);
        return entry;
    }

    public QuarantineEntry ExportRegistryKey(ResidueRegistryHive hive, string subKeyPath, bool is64BitView, string fullKeyPath, string programName, CancellationToken ct, string? expectedFingerprint = null)
    {
        if (FailNextExport)
        {
            FailNextExport = false;
            throw new InvalidOperationException("falha simulada de exportação");
        }

        var entry = new QuarantineEntry
        {
            Id = Guid.NewGuid(),
            OriginalPath = fullKeyPath,
            QuarantinedPath = $@"C:\quarentena\{Guid.NewGuid():N}_snapshot.json",
            Category = ResidueCategory.RegistryKey,
            ProgramName = programName,
            Timestamp = DateTimeOffset.Now,
            RegistryBackupFile = $@"C:\quarentena\{Guid.NewGuid():N}.reg",
            Is64BitView = is64BitView,
            Fingerprint = expectedFingerprint,
        };
        Entries.Add(entry);
        return entry;
    }

    public IReadOnlyList<QuarantineEntry> GetEntries() => Entries;

    public QuarantineRestoreResult Restore(Guid entryId, bool overwriteConfirmed, CancellationToken ct)
    {
        var entry = Entries.FirstOrDefault(e => e.Id == entryId);
        if (entry is null)
        {
            return new QuarantineRestoreResult(QuarantineRestoreStatus.EntryNotFound, "não encontrada", null);
        }

        if (!overwriteConfirmed)
        {
            return new QuarantineRestoreResult(QuarantineRestoreStatus.ConflictDestinationExists, "destino ocupado", entry);
        }

        Entries.Remove(entry);
        return new QuarantineRestoreResult(QuarantineRestoreStatus.Restored, "recuperado", entry);
    }
}

/// <summary>Contexto imediato: callbacks executam na mesma linha (determinismo nos testes).</summary>
public sealed class ImmediateSynchronizationContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => d(state);

    public override void Send(SendOrPostCallback d, object? state) => d(state);
}

public partial class ResidueScanViewModelTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("vm");
    private readonly FakeResidueRegistryReader _reader = new();
    private readonly FakeResidueRegistryWriter _writer = new();
    private readonly FakeHistoryService _history = new();
    private readonly FakeQuarantineService _quarantine = new();
    private readonly ResidueCleanupPlanner _planner;
    private readonly ResidueCleanupExecutor _executor;

    public ResidueScanViewModelTests()
    {
        var analysis = new ResidueAnalysisService(new FakeRegistryView(), _reader, _env.Rules);
        _planner = new ResidueCleanupPlanner(analysis);
        _executor = new ResidueCleanupExecutor(_quarantine, _reader, _writer, _history);
    }

    private static InstalledProgram Program(string installLocation = "") => new()
    {
        Name = "Exemplo App",
        RegistryKeyName = "ExemploApp",
        RegistryPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ExemploApp",
        Is64Bit = true,
        InstallLocation = installLocation,
    };

    private static ResidueItem Item(ResidueCategory category, string location, ResidueConfidence confidence) => new()
    {
        Id = Guid.NewGuid(),
        Category = category,
        Location = location,
        Confidence = confidence,
        Justifications = ["teste"],
        SizeBytes = 1024,
    };

    private ResidueScanViewModel CreateViewModel(IResidueAnalysisService analysis)
    {
        return new ResidueScanViewModel(
            Program(), [Program()], analysis, _planner, _executor, _quarantine,
            new ImmediateSynchronizationContext());
    }

    [Fact]
    public void InvestigatedContentsAreGroupedUnderTheirFolderAndStaySelectable()
    {
        const string root = @"C:\Data\Fixture", cache = @"C:\Data\Fixture\cache", blob = @"C:\Data\Fixture\cache\a.bin";
        static ResidueItem Investigated(ResidueCategory category, string path, string? parent, params string[] children) =>
            new ResidueCandidateEvidence(path, category, category == ResidueCategory.Folder ? ResidueContentKind.Directory
                : ResidueContentKind.Unknown, "Fixture", Guid.Empty, null, parent, children, [], ResidueInspectionFlags.None,
                1, null, null, null, null).ToReviewItem(policy: new(ResiduePolicyClass.Exclusive, ResidueConfidence.High,
                    ResidueOwnership.Exclusive, ResidueRemovalRisk.Routine, ResiduePolicyReason.DirectOwnership,
                    Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow.AddHours(1)));
        var items = new[] { Investigated(ResidueCategory.Folder, root, null, cache),
            Investigated(ResidueCategory.Folder, cache, root, blob), Investigated(ResidueCategory.File, blob, cache) };
        var review = new PostUninstallReview(new(Program()), items);
        var vm = CreateViewModel(new FakeResidueAnalysisService());
        vm.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
        var (folder, sub, file) = (vm.Rows.Single(r => r.Item == items[0]), vm.Rows.Single(r => r.Item == items[1]), vm.Rows.Single(r => r.Item == items[2]));

        Assert.True(vm.FilterRow(folder));
        Assert.False(vm.FilterRow(sub));
        Assert.False(vm.FilterRow(file));
        Assert.Equal((2, 1, 0), (folder.ContainedCount, sub.ContainedCount, file.ContainedCount));
        vm.ShowFolderContentsCommand.Execute(folder);
        Assert.True(vm.FilterRow(folder) && vm.FilterRow(sub));
        Assert.False(vm.FilterRow(file));
        vm.ShowFolderContentsCommand.Execute(sub);
        Assert.True(vm.FilterRow(file));
        vm.ClearFolderFilterCommand.Execute(null);
        // Collapsed contents stay selectable and counted.
        file.IsSelected = true;
        Assert.True(file.IsSelected);
        Assert.Equal(1, vm.SelectedCount);

        // Filtering out the parent folder must not hide matching nested items.
        vm.SelectedCategory = vm.CategoryOptions[1];
        Assert.True(vm.FilterRow(file));
        Assert.False(vm.FilterRow(folder));
        vm.SelectedCategory = vm.CategoryOptions[0];

        // Removing a nested item updates ancestor ContainedCount and ungroups orphans if a folder row is removed.
        vm.Rows.Remove(file);
        Assert.Equal((1, 0), (folder.ContainedCount, sub.ContainedCount));
        vm.Rows.Remove(folder);
        Assert.True(vm.FilterRow(sub));
    }

    [Fact]
    public void MixedFolderFilterKeepsSelectionsAndExcludesSimilarSiblingPaths()
    {
        var program = Program();
        var folder = Item(ResidueCategory.Folder, @"C:\Apps\Mixed", ResidueConfidence.Protected);
        var child = Item(ResidueCategory.File, @"C:\Apps\Mixed\owned.exe", ResidueConfidence.High);
        var protectedChild = Item(ResidueCategory.File, @"C:\Apps\Mixed\driver.sys", ResidueConfidence.Protected);
        var sibling = Item(ResidueCategory.File, @"C:\Apps\MixedOther\other.exe", ResidueConfidence.High);
        var key = Item(ResidueCategory.RegistryKey, @"HKEY_CURRENT_USER\SOFTWARE\Example", ResidueConfidence.High);
        var review = new PostUninstallReview(new(program), [child, sibling, key]) { NonEligibleItems = [folder, protectedChild] };
        var vm = CreateViewModel(new FakeResidueAnalysisService());
        vm.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
        var owned = vm.Rows.Single(row => row.Item == child);
        var outside = vm.Rows.Single(row => row.Item == sibling);
        var protectedRow = vm.Rows.Single(row => row.Item == protectedChild);
        var registry = vm.Rows.Single(row => row.Item == key);
        owned.IsSelected = true;
        registry.IsSelected = true;
        vm.ShowRegistryTab(false);
        vm.ShowFolderContentsCommand.Execute(vm.Rows.Single(row => row.Item == folder));
        Assert.True(vm.HasDirectoryFilter);
        Assert.True(vm.FilterRow(owned));
        Assert.True(vm.FilterRow(protectedRow));
        Assert.False(protectedRow.CanSelect);
        Assert.False(vm.FilterRow(outside));
        Assert.True(owned.IsSelected);
        vm.ShowRegistryTab(true);
        Assert.True(vm.FilterRow(registry));
        Assert.True(registry.IsSelected);
        vm.ClearFolderFilterCommand.Execute(null);
        vm.ShowRegistryTab(false);
        Assert.True(vm.FilterRow(outside));
        Assert.True(owned.IsSelected);
        Assert.True(registry.IsSelected);
    }

    [Fact]
    public void KnownZeroLengthIsNotTreatedAsUnknown()
    {
        var evidence = new ResidueCandidateEvidence(@"C:\Apps\empty.txt", ResidueCategory.File,
            ResidueContentKind.Configuration, "Example", Guid.Empty, null, null, [], [],
            ResidueInspectionFlags.None, 0, null, null, null, null);
        var empty = new ResidueItemRow(evidence.ToReviewItem());
        var unknown = new ResidueItemRow((evidence with { Length = null }).ToReviewItem());
        Assert.Equal(0, empty.KnownSize);
        Assert.Null(unknown.KnownSize);
        Assert.NotEqual("—", empty.SizeText);
        Assert.Equal("—", unknown.SizeText);
    }

    [Fact]
    public void SummaryDoesNotDoubleCountLegacyParentAndChild()
    {
        var program = Program();
        var parent = Item(ResidueCategory.Folder, @"C:\Apps\Example", ResidueConfidence.High);
        var child = Item(ResidueCategory.File, @"C:\Apps\Example\a.txt", ResidueConfidence.High);
        var review = new PostUninstallReview(new(program), [child, parent]);
        var vm = CreateViewModel(new FakeResidueAnalysisService());
        vm.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
        foreach (var row in vm.Rows) row.IsSelected = true;
        Assert.Equal(2, vm.Rows.Count(row => row.IsSelected));
        var expectedSize = WinCoreManager.Localization.StorageSize.Format(1024, WinCoreManager.Localization.LocalizationService.Current.Culture);
        var expected = WinCoreManager.Localization.LocalizationService.Current.Format("Uninstaller.Review.SelectionSummary", 0, 1, 0, expectedSize, 0, 0, 0);
        Assert.Equal(expected, vm.SelectionSummary);
    }

    [Fact]
    public void ConsentExplanationIncludesSpecificKnownDataConsequence()
    {
        var evidence = new ResidueCandidateEvidence(@"C:\Apps\backup.zip", ResidueCategory.File,
            ResidueContentKind.Backup, "Example", Guid.Empty, null, null, [], [],
            ResidueInspectionFlags.None, 10, null, null, null, null);
        var policy = new ResiduePolicyDecision(ResiduePolicyClass.AppData, ResidueConfidence.High,
            ResidueOwnership.Exclusive, ResidueRemovalRisk.DataLoss, ResiduePolicyReason.AppData, "revision", DateTimeOffset.UtcNow.AddHours(1));
        var row = new ResidueItemRow(evidence.ToReviewItem(policy: policy));
        Assert.Contains(policy.Explanation, row.ConsentExplanation);
        Assert.Contains(WinCoreManager.Localization.LocalizationService.Current["Uninstaller.Review.Consequence.Backup"], row.ConsentExplanation);
    }

    [Fact]
    public void PartialAndCanceledSourcesRemainVisibleWithValidFindings()
    {
        var program = Program();
        var child = Item(ResidueCategory.File, @"C:\Apps\Mixed\owned.exe", ResidueConfidence.High);
        var investigation = new ResidueFileInvestigation([], [
            new("Uninstaller.Investigation.ProgramFiles", @"C:\Apps", ResidueSourceState.AccessDenied, 1, TimeSpan.Zero),
            new("Uninstaller.Investigation.Local", null, ResidueSourceState.Canceled, 0, TimeSpan.Zero)], TimeSpan.Zero);
        var review = new PostUninstallReview(new(program), [child], "Uninstaller.Residue.Canceled") { Investigation = investigation };
        var vm = CreateViewModel(new FakeResidueAnalysisService());
        vm.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
        Assert.Single(vm.Rows);
        Assert.True(vm.HasFileCoverage);
        Assert.Contains("C:\\Apps", vm.FileCoverage);
        Assert.Contains("1", vm.FileCoverage);
        Assert.Equal(ResidueInvestigationState.Canceled, investigation.State);
        Assert.Contains(WinCoreManager.Localization.LocalizationService.Current["Uninstaller.Review.SourceState.AccessDenied"], vm.FileCoverage);
        Assert.Contains(WinCoreManager.Localization.LocalizationService.Current["Uninstaller.Review.SourceState.Canceled"], vm.FileCoverage);
    }

    [Fact]
    public void EmptyPartialInvestigationStillOffersCoverageDetails()
    {
        var program = Program();
        var investigation = new ResidueFileInvestigation([], [
            new("Uninstaller.Investigation.Local", null, ResidueSourceState.AccessDenied, 1, TimeSpan.Zero)], TimeSpan.Zero);
        var review = new PostUninstallReview(new(program), [], "Uninstaller.Investigation.Partial") { Investigation = investigation };
        var result = new PostUninstallResultRow(review);
        var vm = CreateViewModel(new FakeResidueAnalysisService());
        vm.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
        Assert.False(result.CanReview);
        Assert.True(result.HasNonEligible);
        Assert.Empty(vm.Rows);
        Assert.True(vm.HasFileCoverage);
        Assert.True(vm.ShowFilesEmpty);
        Assert.Equal(WinCoreManager.Localization.LocalizationService.Source("Uninstaller.Review.FilesEmptyPartial"), vm.FilesEmptyMessage);
        Assert.Equal(WinCoreManager.Localization.LocalizationService.Source("Uninstaller.RegistryDiscovery.EmptyPartial"), vm.RegistryEmptyMessage);
    }

    [Fact]
    public async Task MuitosResultadosSaoListadosEFiltrados()
    {
        var items = new List<ResidueItem>();
        for (var i = 0; i < 5000; i++)
        {
            items.Add(Item(ResidueCategory.Folder, $@"C:\Program Files\Exemplo {i}", ResidueConfidence.Medium));
        }

        items.Add(Item(ResidueCategory.Folder, @"C:\Program Files\Exemplo App", ResidueConfidence.High));
        items.Add(Item(ResidueCategory.RegistryKey, @"HKEY_CURRENT_USER\SOFTWARE\Exemplo App", ResidueConfidence.High));
        items.Add(Item(ResidueCategory.File, @"C:\ProgramData\Exemplo App.log", ResidueConfidence.Protected));

        var viewModel = CreateViewModel(new FakeResidueAnalysisService
        {
            Result = new ResidueScanResult { Program = Program(), Items = items },
        });

        viewModel.ScanCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsScanning);

        Assert.Equal(5003, viewModel.Rows.Count);
        Assert.Contains("Alta: 2", viewModel.SummaryText);

        // Filtro de categoria/confiança (função interna, sem depender de CollectionView).
        viewModel.SelectedCategory = "Registro";
        var registryRow = viewModel.Rows.Single(r => r.Category == ResidueCategory.RegistryKey);
        Assert.True(viewModel.FilterRow(registryRow));
        Assert.False(viewModel.FilterRow(viewModel.Rows[0]));

        viewModel.SelectedConfidence = "Protegido";
        Assert.False(viewModel.FilterRow(registryRow));
        viewModel.SelectedCategory = "Todas as categorias";
        var protectedRow = viewModel.Rows.Single(r => r.Item.Confidence == ResidueConfidence.Protected);
        Assert.True(viewModel.FilterRow(protectedRow));

        viewModel.SelectedConfidence = "Todas as confianças";
        Assert.True(viewModel.FilterRow(protectedRow));
    }

    [Fact]
    public async Task SelecionarElegiveisNuncaMarcaAmbiguosOuProtegidos()
    {
        var items = new List<ResidueItem>
        {
            Item(ResidueCategory.Folder, @"C:\Program Files\Exemplo App", ResidueConfidence.High),
            Item(ResidueCategory.Folder, @"C:\Program Files\Exemplo", ResidueConfidence.Medium),
            Item(ResidueCategory.File, @"C:\ProgramData\Exemplo App.log", ResidueConfidence.Low),
            Item(ResidueCategory.Folder, @"C:\Windows\Exemplo App", ResidueConfidence.Protected),
        };

        var viewModel = CreateViewModel(new FakeResidueAnalysisService
        {
            Result = new ResidueScanResult { Program = Program(), Items = items },
        });
        viewModel.ScanCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsScanning);

        viewModel.SelectAllEligible = true;

        Assert.Equal(1, viewModel.SelectedCount);
        Assert.Equal(1, viewModel.Rows.Count(r => r.IsSelected));
        Assert.Equal(ResidueConfidence.High, viewModel.Rows.Single(r => r.IsSelected).Item.Confidence);
    }

    [Fact]
    public async Task SelecionarTodosERestringidoAosResiduosVisiveis()
    {
        var viewModel = CreateViewModel(new FakeResidueAnalysisService
        {
            Result = new ResidueScanResult
            {
                Program = Program(),
                Items =
                [
                    Item(ResidueCategory.Folder, @"C:\Exemplo App", ResidueConfidence.High),
                    Item(ResidueCategory.RegistryKey, @"HKEY_CURRENT_USER\SOFTWARE\Exemplo App", ResidueConfidence.High),
                ],
            },
        });
        await viewModel.ScanCommand.ExecuteAsync(null);
        viewModel.SelectAllEligible = true;

        viewModel.SelectedCategory = viewModel.CategoryOptions[3];
        viewModel.SelectAllEligible = false;
        viewModel.SelectAllEligible = true;

        Assert.Equal(1, viewModel.SelectedCount);
        Assert.True(viewModel.SelectAllEligible);
        Assert.Equal(ResidueCategory.RegistryKey, Assert.Single(viewModel.Rows, row => row.IsSelected).Category);
    }

    [Fact]
    public async Task LimpezaSemConfirmacaoNaoExecuta()
    {
        var directory = Path.Combine(_env.ProgramFiles, "Exemplo App");
        Directory.CreateDirectory(directory);
        var sounds = new StableEtapa09eTests.CountingSounds();

        var viewModel = new ResidueScanViewModel(
            Program(directory), [Program(directory)],
            new ResidueAnalysisService(new FakeRegistryView(), _reader, _env.Rules),
            _planner, _executor, _quarantine, new ImmediateSynchronizationContext())
        {
            ConfirmHandler = _ => Task.FromResult(false),
            Sounds = sounds,
        };

        viewModel.ScanCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsScanning);
        viewModel.SelectAllEligible = true;
        Assert.Equal(1, viewModel.SelectedCount);

        viewModel.CleanupSelectedCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsCleaning);

        Assert.True(Directory.Exists(directory));
        Assert.Empty(_history.Records);
        Assert.Equal(0, sounds.Completions);
        Assert.Contains(viewModel.LogLines, l => l.Contains("cancelada"));
    }

    [Fact]
    public async Task LimpezaComConfirmacaoRemoveERegistra()
    {
        var directory = Path.Combine(_env.ProgramFiles, "Exemplo App");
        Directory.CreateDirectory(directory);
        var sounds = new StableEtapa09eTests.CountingSounds();

        var viewModel = new ResidueScanViewModel(
            Program(directory), [Program(directory)],
            new ResidueAnalysisService(new FakeRegistryView(), _reader, _env.Rules),
            _planner, _executor, _quarantine, new ImmediateSynchronizationContext())
        {
            ConfirmHandler = _ => Task.FromResult(true),
            Sounds = sounds,
        };

        viewModel.ScanCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsScanning);
        viewModel.SelectAllEligible = true;

        await viewModel.CleanupSelectedCommand.ExecuteAsync(null);

        // A quarentena falsa registra a movimentação (a movimentação real é testada em ResidueCleanupTests).
        Assert.Single(_quarantine.Entries);
        Assert.Equal(1, sounds.Completions);
        Assert.Equal(directory, _quarantine.Entries[0].OriginalPath);
        Assert.Single(_history.Records);
        Assert.Equal(HistoryType.ResidueCleanup, _history.Records[0].Type);
        Assert.DoesNotContain(viewModel.Rows, r => r.Item.Location == directory);
        Assert.Contains(viewModel.LogLines, l => l.Contains("Concluído"));
    }

    [Fact]
    public async Task RevalidacaoBloqueiaItemAlterado()
    {
        var directory = Path.Combine(_env.ProgramFiles, "Exemplo App");
        Directory.CreateDirectory(directory);
        var sounds = new StableEtapa09eTests.CountingSounds();

        var viewModel = new ResidueScanViewModel(
            Program(directory), [Program(directory)],
            new ResidueAnalysisService(new FakeRegistryView(), _reader, _env.Rules),
            _planner, _executor, _quarantine, new ImmediateSynchronizationContext())
        {
            ConfirmHandler = _ => Task.FromResult(true),
            Sounds = sounds,
        };

        viewModel.ScanCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.IsScanning);
        viewModel.SelectAllEligible = true;

        Directory.Delete(directory, recursive: true); // muda entre prévia e limpeza

        await viewModel.CleanupSelectedCommand.ExecuteAsync(null);

        Assert.Empty(_quarantine.Entries);
        Assert.Equal(0, sounds.Completions);
        Assert.Contains(viewModel.LogLines, l => l.Contains("Bloqueado"));
        Assert.Contains(viewModel.LogLines, l => l.Contains("nada foi removido"));
    }

    [Fact]
    public async Task RecuperacaoComConflitoExigeConfirmacao()
    {
        var entry = _quarantine.MoveToQuarantine(@"C:\fake\item", ResidueCategory.File, "X", CancellationToken.None);
        var viewModel = CreateViewModel(new FakeResidueAnalysisService());
        var sounds = new StableEtapa09eTests.CountingSounds();
        viewModel.Sounds = sounds;
        await viewModel.RefreshQuarantineAsync();
        Assert.Single(viewModel.QuarantineEntries);

        viewModel.AskOverwriteHandler = _ => Task.FromResult(false);
        await viewModel.RestoreCommand.ExecuteAsync(viewModel.QuarantineEntries[0]);
        Assert.Single(_quarantine.Entries);
        Assert.Equal(0, sounds.Completions);

        viewModel.AskOverwriteHandler = _ => Task.FromResult(true);
        await viewModel.RestoreCommand.ExecuteAsync(viewModel.QuarantineEntries[0]);
        Assert.Empty(_quarantine.Entries);
        Assert.Equal(1, sounds.Completions);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "condição não atingida");
    }

    public void Dispose() => _env.Dispose();
}
