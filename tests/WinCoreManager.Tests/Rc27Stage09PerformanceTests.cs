using System.Collections.Specialized;
using WinCoreManager.Helpers;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>Etapa 09 — população em lote, progresso e cancelamento cooperativo.</summary>
public sealed class Rc27Stage09PerformanceTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("rc27-stage09-perf");

    [Fact]
    public void BulkCollectionPublishesOneResetForLargeLists()
    {
        var collection = new BulkObservableCollection<int>();
        var changes = new List<NotifyCollectionChangedAction>();
        collection.CollectionChanged += (_, args) => changes.Add(args.Action);

        collection.AddRange(Enumerable.Range(0, 5_000));
        Assert.Equal(5_000, collection.Count);
        Assert.Equal([NotifyCollectionChangedAction.Reset], changes);

        changes.Clear();
        collection.ReplaceAll(Enumerable.Range(1_000, 3_000));
        Assert.Equal(3_000, collection.Count);
        Assert.Equal([NotifyCollectionChangedAction.Reset], changes);
    }

    [Fact]
    public void FileInvestigationReportsProcessedAndFoundCounts()
    {
        var install = Directory.CreateDirectory(Path.Combine(_env.ProgramFiles, "Fixture App")).FullName;
        var executable = Path.Combine(install, "Fixture App.exe");
        File.WriteAllText(executable, "synthetic");
        File.WriteAllText(Path.Combine(install, "settings.json"), "{}");

        var target = new PostUninstallTarget(Program(install), install);
        var progress = new List<ResidueScanProgress>();
        var result = new ResidueFileInvestigator(_env.Rules, []).Scan(target, [], progress.Add, default);

        Assert.Contains(result.Candidates, candidate => candidate.Path == install);
        Assert.Contains(result.Candidates, candidate => candidate.Path == executable);
        Assert.Equal(result.Candidates.Select(item => item.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            result.Candidates.Count);
        Assert.Contains(progress, item => item.Phase == ResidueScanPhase.Files && item.Processed > 0);
        Assert.Contains(progress, item => item.Found > 0);
        Assert.Contains(progress, item => item.Elapsed is { } elapsed && elapsed > TimeSpan.Zero);
        Assert.True(result.Duration >= TimeSpan.Zero);
    }

    [Fact]
    public async Task LargeReviewListPopulatesInBatchesAndSelectsInBulk()
    {
        const int count = 5_000;
        var program = Program(Path.Combine(_env.Local, "Bulk App"));
        var items = Enumerable.Range(0, count).Select(index => new ResidueItem
        {
            Id = Guid.NewGuid(),
            Category = ResidueCategory.File,
            Location = Path.Combine(_env.Local, "Bulk App", $"file{index}.dat"),
            Confidence = ResidueConfidence.High,
            SizeBytes = 16,
            Justifications = ["fixture"],
        }).ToArray();
        var analysis = new FakeResidueAnalysisService
        {
            Result = new ResidueScanResult { Program = program, Items = items },
        };
        var quarantine = new FakeQuarantineService();
        var reader = new FakeResidueRegistryReader();
        var writer = new FakeResidueRegistryWriter();
        var viewModel = new ResidueScanViewModel(program, [program], analysis,
            new ResidueCleanupPlanner(analysis),
            new ResidueCleanupExecutor(quarantine, reader, writer, new FakeHistoryService()),
            quarantine, new ImmediateSynchronizationContext());

        var notifications = 0;
        viewModel.Rows.CollectionChanged += (_, _) => notifications++;
        viewModel.ScanCommand.Execute(null);
        for (var attempt = 0; attempt < 100 && (viewModel.IsScanning || viewModel.Rows.Count != count); attempt++)
            await Task.Delay(10);

        Assert.Equal(count, viewModel.Rows.Count);
        Assert.True(notifications <= 4, $"A lista publicou {notifications} notificações para {count} itens.");
        viewModel.SelectEligible(true);
        Assert.Equal(count, viewModel.SelectedCount);
        Assert.All(viewModel.Rows, row => Assert.True(row.IsSelected));
    }

    [Fact]
    public void CanceledFileInvestigationReportsCanceledCoverageWithoutCandidates()
    {
        var install = Directory.CreateDirectory(Path.Combine(_env.ProgramFiles, "Canceled App")).FullName;
        File.WriteAllText(Path.Combine(install, "Canceled App.exe"), "synthetic");
        var target = new PostUninstallTarget(Program(install), install);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var result = new ResidueFileInvestigator(_env.Rules, []).Scan(target, [], null, cancellation.Token);

        Assert.Empty(result.Candidates);
        Assert.Equal(ResidueInvestigationState.Canceled, result.State);
        Assert.Contains(result.Coverage, source => source.State == ResidueSourceState.Canceled);
    }

    public void Dispose() => _env.Dispose();

    private static InstalledProgram Program(string location) => new()
    {
        Name = "Fixture App",
        Publisher = "Fixture Studio",
        RegistryPath = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Fixture App",
        InstallLocation = location,
        Kind = ProgramKind.Executable,
    };
}
