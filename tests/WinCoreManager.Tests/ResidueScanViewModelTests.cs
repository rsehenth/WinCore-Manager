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
    public async Task KStudioEquivalentInElevatedDualStoreIsSelectableRemovedAndRestoredWithHashIntegrity()
    {
        var roaming = Directory.CreateDirectory(Path.Combine(_env.Roaming, "KStudio")).FullName;
        var cache = Directory.CreateDirectory(Path.Combine(roaming, "Cache")).FullName;
        var profiles = Directory.CreateDirectory(Path.Combine(roaming, "Profiles")).FullName;
        var originalHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < 40; i++)
        {
            var f = Path.Combine(cache, $"chunk_{i:D3}.bin");
            var bytes = System.Text.Encoding.UTF8.GetBytes($"cache-payload-{i}");
            File.WriteAllBytes(f, bytes);
            originalHashes[f] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        }
        for (var i = 0; i < 40; i++)
        {
            var f = Path.Combine(profiles, $"profile_{i:D2}.json");
            var bytes = System.Text.Encoding.UTF8.GetBytes($"{{\"idx\":{i}}}");
            File.WriteAllBytes(f, bytes);
            originalHashes[f] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        }
        for (var i = 0; i < 4; i++)
        {
            var f = Path.Combine(roaming, $"config_{i}.json");
            var bytes = System.Text.Encoding.UTF8.GetBytes($"{{\"k\":{i}}}");
            File.WriteAllBytes(f, bytes);
            originalHashes[f] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        }
        var install = Directory.CreateDirectory(Path.Combine(_env.Local, "Programs", "KStudio")).FullName;
        File.WriteAllText(Path.Combine(install, "KStudio.exe"), "exe");

        var app = new InstalledProgram
        {
            Name = "KStudio",
            Publisher = "Katoshi Produções / O Marco Digital",
            DisplayVersion = "0.9.12.0",
            Kind = ProgramKind.Msi,
            MsiProductCode = Guid.NewGuid(),
            MsiContext = 2,
            RegistryPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{1D9F4D80-9DB1-433C-A48B-580C75486737}",
            RegistryKeyName = "{1D9F4D80-9DB1-433C-A48B-580C75486737}",
            Is64Bit = true,
        };
        var scanner = new PostUninstallResidues(_env.Rules, _reader, _quarantine, _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([app], default));
        Directory.Delete(install, recursive: true);

        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
        var machineJournal = new SelectiveResidueJournal(Path.Combine(_env.Root, "ElevatedMachine"), null, machine: true)
        {
            TrustCurrentUserForTest = true,
        };
        var userJournal = new SelectiveResidueJournal(Path.Combine(_env.Root, "ElevatedUser"), null, machine: false);
        var selective = new SelectiveResidueExecution(machineJournal, _env.Rules, new ResidueRegistryMutation(_env.Rules),
            _history, (_, _) => true, elevated: true, machineEvidence: _ => true, userJournal: userJournal);

        var vm = new ResidueScanViewModel(app, [], new FakeResidueAnalysisService(), _planner, _executor, _quarantine,
            new ImmediateSynchronizationContext(), _env.Rules)
        {
            SelectiveExecution = selective,
            ConfirmAdditionalConsent = _ => true,
            ConfirmHandler = _ => Task.FromResult(true),
        };
        var opStore = new WinGetInterruptionStore(Path.Combine(_env.Root, "kstudio-ops"));
        bool Reserve(PackageChangeKind kind, string name, out PackageChangeReservation? reservation)
        {
            reservation = new PackageChangeReservation(opStore.BeginExternal(kind, name), () => { });
            return true;
        }
        vm.InitializePostUninstallReview(review, token => scanner.ScanAsync(target, new FakeProgramInventory(), token), Reserve);
        vm.RescanInvestigation = (t, p, ct) => scanner.ScanAsync(t, new FakeProgramInventory(), p, ct);

        Assert.Equal(87, vm.Rows.Count);
        Assert.Equal(87, vm.Rows.Count(r => r.CanSelect));
        Assert.False(vm.ShowFilesEmpty);
        var folderRow = vm.Rows.Single(r => r.Location.Equals(roaming, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(86, folderRow.ContainedCount);
        Assert.True(folderRow.CanSelect);
        Assert.False(folderRow.CanDeepenInvestigation);
        Assert.NotEqual(WinCoreManager.Localization.LocalizationService.Source("Uninstaller.Ownership.Class.Unavailable"), folderRow.ProtectionStateLabel);

        folderRow.IsSelected = true;
        Assert.True(folderRow.IsSelected);
        Assert.Equal(1, vm.ExecutableSelectionCount);
        await vm.CleanupSelectedCommand.ExecuteAsync(null);
        Assert.False(Directory.Exists(roaming));
        Assert.Empty(vm.Rows);

        var receipt = Assert.Single(selective.GetReceipts());
        var restored = selective.Restore(receipt.Id, default);
        Assert.Equal(QuarantineRestoreStatus.Restored, restored.Status);
        Assert.True(Directory.Exists(roaming));
        foreach (var (path, expectedHash) in originalHashes)
        {
            Assert.True(File.Exists(path), $"Missing restored file: {path}");
            Assert.Equal(expectedHash, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))));
        }
    }

    [Fact]
    public async Task MixedFolderConsolidatedSelectionPicksEligibleSubtreeAndLeavesProtectedItemsUntouched()
    {
        var root = Directory.CreateDirectory(Path.Combine(_env.Roaming, "MixedSuite")).FullName;
        var cache = Directory.CreateDirectory(Path.Combine(root, "Cache")).FullName;
        for (var i = 0; i < 10; i++) File.WriteAllText(Path.Combine(cache, $"c{i}.bin"), $"data-{i}");
        var cfg = Path.Combine(root, "settings.json");
        File.WriteAllText(cfg, "{}");
        var personal = Path.Combine(root, "invoice.pdf");
        File.WriteAllText(personal, "keep");

        var app = new InstalledProgram
        {
            Name = "MixedSuite", Publisher = "Vendor",
            RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MixedSuite",
            RegistryKeyName = "MixedSuite", Is64Bit = true,
        };
        var scanner = new PostUninstallResidues(_env.Rules, _reader, _quarantine, _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([app], default));
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
        var userJournal = new SelectiveResidueJournal(Path.Combine(_env.Root, "MixedUser"), null);
        var selective = new SelectiveResidueExecution(userJournal, _env.Rules, new ResidueRegistryMutation(_env.Rules),
            _history, (_, _) => true);

        var consentPrompts = 0;
        var vm = new ResidueScanViewModel(app, [], new FakeResidueAnalysisService(), _planner, _executor, _quarantine,
            new ImmediateSynchronizationContext(), _env.Rules)
        {
            SelectiveExecution = selective,
            ConfirmFolderEligibleConsent = (_, eligible, blocked, hasInconclusive) =>
            {
                consentPrompts++;
                Assert.Equal(12, eligible);
                Assert.Equal(1, blocked);
                Assert.True(hasInconclusive);
                return true;
            },
            ConfirmHandler = _ => Task.FromResult(true),
        };
        var opStore = new WinGetInterruptionStore(Path.Combine(_env.Root, "mixed-ops"));
        bool Reserve(PackageChangeKind kind, string name, out PackageChangeReservation? reservation)
        {
            reservation = new PackageChangeReservation(opStore.BeginExternal(kind, name), () => { });
            return true;
        }
        vm.InitializePostUninstallReview(review, token => scanner.ScanAsync(target, new FakeProgramInventory(), token), Reserve);

        var rootRow = vm.Rows.Single(r => r.Location.Equals(root, StringComparison.OrdinalIgnoreCase));
        var cacheRow = vm.Rows.Single(r => r.Location.Equals(cache, StringComparison.OrdinalIgnoreCase));
        var cfgRow = vm.Rows.Single(r => r.Location.Equals(cfg, StringComparison.OrdinalIgnoreCase));
        var personalRow = vm.Rows.Single(r => r.Location.Equals(personal, StringComparison.OrdinalIgnoreCase));

        Assert.False(rootRow.CanSelect);
        Assert.True(rootRow.CanSelectFolderEligible);
        Assert.Equal(12, rootRow.ContainedEligibleCount);
        Assert.Equal(1, rootRow.ContainedBlockedCount);

        // The row checkbox follows the same confirmed route as the folder button, and unchecking it clears the folder.
        Assert.True(rootRow.CanToggleSelection);
        Assert.Equal(false, rootRow.SelectionState);
        rootRow.SelectionState = true;
        Assert.Equal(1, consentPrompts);
        Assert.Null(rootRow.SelectionState);
        Assert.True(cacheRow.IsSelected && cfgRow.IsSelected);
        Assert.False(rootRow.IsSelected || personalRow.IsSelected || personalRow.CanToggleSelection);
        var recounts = 0;
        void CountRecounts(object? sender, PropertyChangedEventArgs e) => recounts += e.PropertyName == nameof(vm.SelectionSummary) ? 1 : 0;
        vm.PropertyChanged += CountRecounts;
        rootRow.SelectionState = false;
        vm.PropertyChanged -= CountRecounts;
        Assert.Equal(1, recounts);
        Assert.Equal(false, rootRow.SelectionState);
        Assert.DoesNotContain(vm.Rows, row => row.IsSelected);

        // The partial folder itself is not one more protected item: both lines report the single personal file.
        Assert.Contains("Protegidos: 1 ", vm.SelectionSummary);
        Assert.Contains("Protegidos: 1 ", vm.ReviewOverviewText);
        Assert.Contains("Pastas parciais: 1 ", vm.ReviewOverviewText);

        vm.SelectFolderEligibleCommand.Execute(rootRow);
        Assert.Equal(2, consentPrompts);
        Assert.True(cacheRow.IsSelected);
        Assert.True(cfgRow.IsSelected);
        Assert.False(personalRow.IsSelected);
        Assert.Equal(2, vm.ExecutableSelectionCount);

        await vm.CleanupSelectedCommand.ExecuteAsync(null);
        Assert.False(Directory.Exists(cache));
        Assert.False(File.Exists(cfg));
        Assert.True(File.Exists(personal));
        Assert.Equal("keep", File.ReadAllText(personal));
    }

    [Fact]
    public async Task DeepenInvestigationCommandUpdatesCanExecuteAndResolvesIncompleteBranch()
    {
        var root = Directory.CreateDirectory(Path.Combine(_env.Local, "DeepApp")).FullName;
        var deep = Directory.CreateDirectory(Path.Combine(root, "a", "b", "c", "d", "e", "f", "g", "h")).FullName;
        var leaf = Path.Combine(deep, "trace.log");
        File.WriteAllText(leaf, "trace");
        var app = new InstalledProgram
        {
            Name = "DeepApp", Publisher = "Vendor",
            RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\DeepApp",
            RegistryKeyName = "DeepApp", Is64Bit = true,
        };
        var scanner = new PostUninstallResidues(_env.Rules, _reader, _quarantine, _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([app], default));
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

        var vm = CreateViewModel(new FakeResidueAnalysisService());
        vm.InitializePostUninstallReview(review, token => scanner.ScanAsync(target, new FakeProgramInventory(), token), null);
        var rootRow = vm.Rows.Single(r => r.Location.Equals(root, StringComparison.OrdinalIgnoreCase));
        Assert.True(rootRow.CanDeepenInvestigation);
        Assert.False(vm.DeepenInvestigationCommand.CanExecute(rootRow));

        var canExecuteChanges = 0;
        vm.DeepenInvestigationCommand.CanExecuteChanged += (_, _) => canExecuteChanges++;
        vm.RescanInvestigation = (t, p, ct) => scanner.ScanAsync(t, new FakeProgramInventory(), p, ct);
        Assert.True(canExecuteChanges > 0);
        Assert.True(vm.DeepenInvestigationCommand.CanExecute(rootRow));

        vm.IsBusy = true;
        Assert.False(vm.DeepenInvestigationCommand.CanExecute(rootRow));
        var beforeIdle = canExecuteChanges;
        vm.IsBusy = false;
        Assert.True(canExecuteChanges > beforeIdle);
        Assert.True(vm.DeepenInvestigationCommand.CanExecute(rootRow));

        await vm.DeepenInvestigationCommand.ExecuteAsync(rootRow);
        var updatedRoot = vm.Rows.Single(r => r.Location.Equals(root, StringComparison.OrdinalIgnoreCase));
        Assert.True(updatedRoot.CanSelect);
        Assert.False(updatedRoot.CanDeepenInvestigation);
        Assert.Contains(vm.Rows, r => r.Location.Equals(leaf, StringComparison.OrdinalIgnoreCase));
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

    [Fact]
    public async Task MixedAppDataFolderShowsPartialReviewBlockersFilterNavigationAndScopedQuarantineRestore()
    {
        var driveRoot = Path.GetPathRoot(_env.Root)!;
        var absentInstall = Path.Combine(driveRoot, "StudioFixtureInstall_" + Guid.NewGuid().ToString("N"));
        var roaming = Directory.CreateDirectory(Path.Combine(_env.Roaming, "StudioFixture")).FullName;
        var cache = Directory.CreateDirectory(Path.Combine(roaming, "Cache")).FullName;
        var logs = Directory.CreateDirectory(Path.Combine(roaming, "Logs")).FullName;
        var sub = Directory.CreateDirectory(Path.Combine(cache, "Buckets")).FullName;
        var externalTarget = Directory.CreateDirectory(Path.Combine(_env.Root, "ExternalJunctionTarget")).FullName;
        File.WriteAllText(Path.Combine(externalTarget, "external.dat"), "never-touch");

        var expectedHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void WriteTracked(string path, string content)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(content);
            File.WriteAllBytes(path, bytes);
            expectedHashes[path] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        }

        // 3 eligible subfolders (Cache, Logs, Cache\Buckets) + 69 eligible files = 72 eligible descendants.
        for (var i = 0; i < 40; i++) WriteTracked(Path.Combine(sub, $"entry_{i:D2}.bin"), $"bucket-{i}");
        for (var i = 0; i < 20; i++) WriteTracked(Path.Combine(logs, $"trace_{i:D2}.log"), $"log-{i}");
        for (var i = 0; i < 8; i++) WriteTracked(Path.Combine(cache, $"index_{i:D2}.db"), $"db-{i}");
        var mutatedFile = Path.Combine(roaming, "preferences.json");
        WriteTracked(mutatedFile, "{\"v\":1}");

        // 6 blocking leaves (matching the 79 total / 72 eligible / 7 protected-or-blocked breakdown):
        // 3 personal files, 1 backup file, 1 directory junction, 1 locked in-use DLL.
        var personalPng = Path.Combine(roaming, "avatar.png");
        var personalJpg = Path.Combine(roaming, "banner.jpg");
        var personalTxt = Path.Combine(roaming, "notes.txt");
        var backupFile = Path.Combine(roaming, "config.bak");
        var inUseFile = Path.Combine(roaming, "active-plugin.dll");
        var junctionPath = Path.Combine(roaming, "LinkedMedia");
        File.WriteAllText(personalPng, "png");
        File.WriteAllText(personalJpg, "jpg");
        File.WriteAllText(personalTxt, "notes");
        File.WriteAllText(backupFile, "bak");
        File.WriteAllText(inUseFile, "busy");
        using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/d /c mklink /J \"{junctionPath}\" \"{externalTarget}\"")
            { UseShellExecute = false, CreateNoWindow = true })!)
        {
            Assert.True(mklink.WaitForExit(5000));
            Assert.Equal(0, mklink.ExitCode);
        }
        try
        {

        var app = new InstalledProgram
        {
            Name = "StudioFixture 2.4.1",
            Publisher = "Fixture Labs",
            DisplayVersion = "2.4.1",
            InstallLocation = absentInstall,
            RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\StudioFixture",
            RegistryKeyName = "StudioFixture",
            Is64Bit = true,
        };
        var scanner = new PostUninstallResidues(_env.Rules, _reader, _quarantine, _ => false);
        var captured = Assert.Single(await scanner.CaptureAsync([app], default));
        // Simulate a valid pre-uninstall snapshot that had one auxiliary limitation (Tasks).
        var target = captured with
        {
            IdentitySnapshot = captured.IdentitySnapshot! with
            {
                Limitations = [new(ResidueIdentitySource.Tasks, ResidueIdentityIssue.Unavailable)],
            },
        };

        using var lockStream = new FileStream(inUseFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

        // Installation source (absent top-level drive path) is Completed; Snapshot with partial limitation is Partial, NOT Unavailable.
        Assert.All(review.Investigation!.Coverage.Where(c => c.Source == "Uninstaller.Investigation.Installation"),
            c => Assert.Equal(ResidueSourceState.Completed, c.State));
        Assert.Contains(review.Investigation.Coverage,
            c => c.Source == "Uninstaller.Investigation.Snapshot" && c.State == ResidueSourceState.Partial);
        Assert.DoesNotContain(WinCoreManager.Localization.LocalizationService.Current.Format(
            "Uninstaller.Investigation.Source.Unavailable",
            WinCoreManager.Localization.LocalizationService.Current["Uninstaller.Investigation.Snapshot"]), review.Status);

        var userJournal = new SelectiveResidueJournal(Path.Combine(_env.Root, "StudioFixtureUser"), null);
        var selective = new SelectiveResidueExecution(userJournal, _env.Rules, new ResidueRegistryMutation(_env.Rules),
            _history, (_, _) => true);

        var vm = new ResidueScanViewModel(app, [], new FakeResidueAnalysisService(), _planner, _executor, _quarantine,
            new ImmediateSynchronizationContext(), _env.Rules)
        {
            SelectiveExecution = selective,
            ConfirmFolderEligibleConsent = (_, eligible, blocked, hasInconclusive) =>
            {
                Assert.Equal(72, eligible);
                Assert.True(blocked >= 5);
                Assert.True(hasInconclusive);
                return true;
            },
            ConfirmHandler = _ => Task.FromResult(true),
        };
        var opStore = new WinGetInterruptionStore(Path.Combine(_env.Root, "studio-ops"));
        bool Reserve(PackageChangeKind kind, string name, out PackageChangeReservation? reservation)
        {
            reservation = new PackageChangeReservation(opStore.BeginExternal(kind, name), () => { });
            return true;
        }
        vm.InitializePostUninstallReview(review, token => scanner.ScanAsync(target, new FakeProgramInventory(), token), Reserve);

        var rootRow = vm.Rows.Single(r => r.Location.Equals(roaming, StringComparison.OrdinalIgnoreCase));
        var cacheRow = vm.Rows.Single(r => r.Location.Equals(cache, StringComparison.OrdinalIgnoreCase));
        var subRow = vm.Rows.Single(r => r.Location.Equals(sub, StringComparison.OrdinalIgnoreCase));
        var mutatedRow = vm.Rows.Single(r => r.Location.Equals(mutatedFile, StringComparison.OrdinalIgnoreCase));

        // Mixed folder presents as Partial review (not scary red Protected) with full blocker transparency.
        Assert.False(rootRow.CanSelect);
        Assert.True(rootRow.IsPartialMixedFolder);
        Assert.True(rootRow.CanSelectFolderEligible);
        Assert.Equal("attention", rootRow.StateSymbol);
        Assert.Equal(WinCoreManager.Localization.LocalizationService.Source("Uninstaller.Ownership.Class.MixedFolder"), rootRow.ProtectionStateLabel);
        Assert.Contains("72", rootRow.FolderSummaryText);
        Assert.NotNull(rootRow.FolderBlockersText);
        Assert.Contains("avatar.png", rootRow.FolderBlockersText);
        Assert.Contains("LinkedMedia", rootRow.FolderBlockersText);
        Assert.Contains("Tasks", vm.FileCoverage);
        Assert.Contains("72", vm.ReviewOverviewText);

        // Folder navigation: drill down into Cache -> Buckets, then navigate up one folder.
        vm.ShowFolderContentsCommand.Execute(rootRow);
        Assert.True(vm.HasDirectoryFilter);
        Assert.False(vm.CanNavigateParentFolder);
        vm.ShowFolderContentsCommand.Execute(cacheRow);
        Assert.True(vm.CanNavigateParentFolder);
        vm.ShowFolderContentsCommand.Execute(subRow);
        Assert.True(vm.CanNavigateParentFolder);
        vm.NavigateParentFolderCommand.Execute(null);
        Assert.Contains(cache, vm.DirectoryFilterText, StringComparison.OrdinalIgnoreCase);
        vm.ClearFolderFilterCommand.Execute(null);

        // Scoped eligible selection updates folder selected count; switching to "Protected and blocked" keeps selection.
        vm.SelectFolderEligibleCommand.Execute(rootRow);
        Assert.Equal(72, rootRow.ContainedSelectedCount);
        Assert.Contains("72", rootRow.ItemTitle);
        Assert.True(mutatedRow.IsSelected);
        vm.ReviewStatusFilterIndex = 2; // Protected and blocked
        Assert.True(vm.FilterRow(vm.Rows.Single(r => r.Location.Equals(personalPng, StringComparison.OrdinalIgnoreCase))));
        Assert.False(vm.FilterRow(cacheRow));
        Assert.True(mutatedRow.IsSelected);
        vm.ReviewStatusFilterIndex = 0;

        // Mutate one selected file between review and execution -> partial operation blocks mutated file, quarantines rest.
        File.WriteAllText(mutatedFile, "{\"v\":2,\"mutated\":true}");
        await vm.CleanupSelectedCommand.ExecuteAsync(null);

        // Unchanged eligible subfolders were quarantined; mutated file, personal/backup/in-use/junction target stayed intact.
        Assert.False(Directory.Exists(cache));
        Assert.False(Directory.Exists(logs));
        Assert.True(File.Exists(mutatedFile));
        Assert.Equal("{\"v\":2,\"mutated\":true}", File.ReadAllText(mutatedFile));
        Assert.True(File.Exists(personalPng));
        Assert.True(File.Exists(personalTxt));
        Assert.True(File.Exists(backupFile));
        Assert.True(File.Exists(inUseFile));
        Assert.True(Directory.Exists(junctionPath));
        Assert.Equal("never-touch", File.ReadAllText(Path.Combine(externalTarget, "external.dat")));

        // Restore all quarantined receipts and verify SHA-256 integrity.
        var receipts = selective.GetReceipts().Where(r => r.State == SelectiveResidueState.Removed).ToArray();
        Assert.Equal(2, receipts.Length); // Cache tree + Logs tree
        foreach (var receipt in receipts)
        {
            var restored = selective.Restore(receipt.Id, default);
            Assert.Equal(QuarantineRestoreStatus.Restored, restored.Status);
        }
        foreach (var (path, hash) in expectedHashes.Where(pair => !pair.Key.Equals(mutatedFile, StringComparison.OrdinalIgnoreCase)))
        {
            Assert.True(File.Exists(path), $"Restored file missing: {path}");
            Assert.Equal(hash, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))));
        }
        }
        finally
        {
            if (Directory.Exists(junctionPath)) Directory.Delete(junctionPath);
        }
    }

    [Fact]
    public async Task AdvancedManualReviewUnlocksWinCoreConservativeAppDataItemsWhilePreservingWindowsAndCriticalBlocks()
    {
        var roaming = Directory.CreateDirectory(Path.Combine(_env.Roaming, "ManualReviewApp")).FullName;
        var machineDir = Directory.CreateDirectory(Path.Combine(_env.ProgramData, "ManualReviewApp")).FullName;
        var externalTarget = Directory.CreateDirectory(Path.Combine(_env.Root, "ManualExternal")).FullName;
        File.WriteAllText(Path.Combine(externalTarget, "secret.txt"), "external-keep");
        File.WriteAllText(Path.Combine(machineDir, "machine.png"), "machine-keep");

        var avatar = Path.Combine(roaming, "avatar.png");
        var backup = Path.Combine(roaming, "settings.bak");
        var cache = Path.Combine(roaming, "cache.db");
        var lockedDll = Path.Combine(roaming, "locked.dll");
        var junctionPath = Path.Combine(roaming, "LinkedExternal");
        var avatarBytes = System.Text.Encoding.UTF8.GetBytes("png-fixture-bytes");
        var backupBytes = System.Text.Encoding.UTF8.GetBytes("bak-fixture-bytes");
        File.WriteAllBytes(avatar, avatarBytes);
        File.WriteAllBytes(backup, backupBytes);
        File.WriteAllText(cache, "cache-data");
        File.WriteAllText(lockedDll, "dll-in-use");
        var avatarHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(avatarBytes));
        var backupHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(backupBytes));

        using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/d /c mklink /J \"{junctionPath}\" \"{externalTarget}\"")
            { UseShellExecute = false, CreateNoWindow = true })!)
        {
            Assert.True(mklink.WaitForExit(5000));
            Assert.Equal(0, mklink.ExitCode);
        }

        try
        {
            var app = new InstalledProgram
            {
                Name = "ManualReviewApp",
                Publisher = "Fixture Labs",
                DisplayVersion = "1.0",
                RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ManualReviewApp",
                RegistryKeyName = "ManualReviewApp",
                Is64Bit = true,
            };
            var scanner = new PostUninstallResidues(_env.Rules, _reader, _quarantine, _ => false);
            var target = Assert.Single(await scanner.CaptureAsync([app], default));
            using var dllLock = new FileStream(lockedDll, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

            var userJournal = new SelectiveResidueJournal(Path.Combine(_env.Root, "ManualReviewUser"), null);
            var selective = new SelectiveResidueExecution(userJournal, _env.Rules, new ResidueRegistryMutation(_env.Rules),
                _history, (_, _) => true);

            var manualApproved = false;
            var vm = new ResidueScanViewModel(app, [], new FakeResidueAnalysisService(), _planner, _executor, _quarantine,
                new ImmediateSynchronizationContext(), _env.Rules)
            {
                SelectiveExecution = selective,
                ConfirmAdditionalConsent = _ => true,
                ConfirmManualFolderReview = _ => manualApproved,
                ConfirmHandler = _ => Task.FromResult(true),
                RescanInvestigation = (t, p, ct) => scanner.ScanAsync(t, new FakeProgramInventory(), p, ct),
            };
            var opStore = new WinGetInterruptionStore(Path.Combine(_env.Root, "manual-ops"));
            bool Reserve(PackageChangeKind kind, string name, out PackageChangeReservation? reservation)
            {
                reservation = new PackageChangeReservation(opStore.BeginExternal(kind, name), () => { });
                return true;
            }
            vm.InitializePostUninstallReview(review, token => scanner.ScanAsync(target, new FakeProgramInventory(), token), Reserve);

            // Differentiate the 3 protection origins before manual review.
            var avatarBefore = vm.Rows.Single(r => r.Location.Equals(avatar, StringComparison.OrdinalIgnoreCase));
            var lockedBefore = vm.Rows.Single(r => r.Location.Equals(lockedDll, StringComparison.OrdinalIgnoreCase));
            var junctionBefore = vm.Rows.Single(r => r.Location.Equals(junctionPath, StringComparison.OrdinalIgnoreCase));
            var rootBefore = vm.Rows.Single(r => r.Location.Equals(roaming, StringComparison.OrdinalIgnoreCase));
            var machineFolderBefore = vm.Rows.Single(r => r.Location.Equals(machineDir, StringComparison.OrdinalIgnoreCase));

            Assert.Equal(ResidueProtectionOrigin.WinCorePolicy, avatarBefore.Item.Policy!.ProtectionOrigin);
            Assert.Equal(ResidueProtectionOrigin.WindowsPermissionOrLock, lockedBefore.Item.Policy!.ProtectionOrigin);
            Assert.Equal(ResidueProtectionOrigin.CriticalOrShared, junctionBefore.Item.Policy!.ProtectionOrigin);
            Assert.False(avatarBefore.CanSelect);
            Assert.True(rootBefore.CanStartManualFolderReview);
            Assert.False(machineFolderBefore.CanStartManualFolderReview); // ProgramData is never eligible for user AppData manual review.

            // Declining confirmation changes nothing.
            await vm.StartManualFolderReviewCommand.ExecuteAsync(rootBefore);
            Assert.False(vm.Rows.Single(r => r.Location.Equals(avatar, StringComparison.OrdinalIgnoreCase)).CanSelect);

            // Confirming unlocks ONLY WinCore-conservative items in that exact folder; nothing is auto-selected.
            manualApproved = true;
            await vm.StartManualFolderReviewCommand.ExecuteAsync(rootBefore);
            Assert.Equal(0, vm.SelectedCount);
            Assert.True(vm.HasDirectoryFilter);

            var rootAfter = vm.Rows.Single(r => r.Location.Equals(roaming, StringComparison.OrdinalIgnoreCase));
            var avatarAfter = vm.Rows.Single(r => r.Location.Equals(avatar, StringComparison.OrdinalIgnoreCase));
            var backupAfter = vm.Rows.Single(r => r.Location.Equals(backup, StringComparison.OrdinalIgnoreCase));
            var lockedAfter = vm.Rows.Single(r => r.Location.Equals(lockedDll, StringComparison.OrdinalIgnoreCase));
            var junctionAfter = vm.Rows.Single(r => r.Location.Equals(junctionPath, StringComparison.OrdinalIgnoreCase));
            var machineFileAfter = vm.Rows.Single(r => r.Location.Equals(Path.Combine(machineDir, "machine.png"), StringComparison.OrdinalIgnoreCase));

            Assert.True(avatarAfter.CanSelect);
            Assert.True(backupAfter.CanSelect);
            Assert.False(avatarAfter.CanSelectInBulk);
            Assert.Equal(ResiduePolicyReason.ManualAppDataReview, avatarAfter.Item.Policy!.Reason);
            Assert.Equal(ResidueOwnership.Unknown, avatarAfter.Item.Policy.Ownership);
            Assert.False(lockedAfter.CanSelect);
            Assert.False(junctionAfter.CanSelect);
            Assert.False(rootAfter.CanSelect); // Mixed folder stays non-selectable because locked.dll & junction remain blocked!
            Assert.False(machineFileAfter.CanSelect); // Scope never leaks outside the approved user AppData folder!

            // User individually selects avatar.png & settings.bak -> quarantine -> verified SHA-256 restore.
            avatarAfter.IsSelected = true;
            backupAfter.IsSelected = true;
            await vm.CleanupSelectedCommand.ExecuteAsync(null);

            Assert.False(File.Exists(avatar));
            Assert.False(File.Exists(backup));
            Assert.True(File.Exists(lockedDll));
            Assert.True(Directory.Exists(junctionPath));
            Assert.Equal("external-keep", File.ReadAllText(Path.Combine(externalTarget, "secret.txt")));
            Assert.True(File.Exists(Path.Combine(machineDir, "machine.png")));

            var receipts = selective.GetReceipts().Where(r => r.State == SelectiveResidueState.Removed).ToArray();
            Assert.Equal(2, receipts.Length);
            foreach (var receipt in receipts)
                Assert.Equal(QuarantineRestoreStatus.Restored, selective.Restore(receipt.Id, default).Status);
            Assert.Equal(avatarHash, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(avatar))));
            Assert.Equal(backupHash, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(backup))));

            // Sub-case: missing pre-uninstall snapshot (SnapshotUnavailable) in clean user AppData folder.
            var noSnapshotDir = Directory.CreateDirectory(Path.Combine(_env.Local, "NoSnapshotApp")).FullName;
            var noSnapshotCache = Path.Combine(noSnapshotDir, "cache.db");
            var noSnapshotPersonal = Path.Combine(noSnapshotDir, "readme.txt");
            File.WriteAllText(noSnapshotCache, "cache-no-snapshot");
            File.WriteAllText(noSnapshotPersonal, "manual-review-no-snapshot");
            var noSnapApp = new InstalledProgram
            {
                Name = "NoSnapshotApp",
                RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\NoSnapshotApp",
                RegistryKeyName = "NoSnapshotApp",
                Is64Bit = true,
            };
            var noSnapTarget = new PostUninstallTarget(noSnapApp); // IdentitySnapshot == null
            var noSnapReview = await scanner.ScanAsync(noSnapTarget, new FakeProgramInventory(), default);
            Assert.Empty(noSnapReview.Items);
            Assert.Contains(noSnapReview.NonEligibleItems, i => i.Location == noSnapshotCache && i.Policy?.Reason == ResiduePolicyReason.SnapshotUnavailable);
            Assert.Contains(noSnapReview.NonEligibleItems, i => i.Location == noSnapshotPersonal && i.Policy?.Reason == ResiduePolicyReason.Personal);
            var folderEvidence = noSnapReview.NonEligibleItems.Single(i => i.Location == noSnapshotDir).Investigation!;
            var manualScope = new ManualAppDataReviewScope(Guid.NewGuid(), noSnapshotDir, folderEvidence.DirectoryIdentity!.Value,
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(15));
            var unlockedReview = await scanner.ScanAsync(noSnapTarget with { ManualAppDataReview = manualScope }, new FakeProgramInventory(), default);
            Assert.Contains(unlockedReview.Items, i => i.Location == noSnapshotCache && i.Policy?.Reason == ResiduePolicyReason.ManualAppDataReview);
            Assert.Contains(unlockedReview.Items, i => i.Location == noSnapshotPersonal && i.Policy?.Reason == ResiduePolicyReason.ManualAppDataReview);
            Assert.Contains(unlockedReview.Items, i => i.Location == noSnapshotDir && i.Policy?.Reason == ResiduePolicyReason.ManualAppDataReview);

            // Guardrails: mismatched DirectoryIdentity or still-installed app invalidates ManualAppDataReviewScope.
            var wrongIdScope = manualScope with { DirectoryIdentity = new CleanupDirectoryIdentity(1, 2, 3, 4) };
            Assert.Empty((await scanner.ScanAsync(noSnapTarget with { ManualAppDataReview = wrongIdScope }, new FakeProgramInventory(), default)).Items);
            Assert.Empty((await scanner.ScanAsync(noSnapTarget with { ManualAppDataReview = manualScope }, new FakeProgramInventory(noSnapApp), default)).Items);
            // Guardrail: Windows/shared/ProgramData paths rejected by IsUserAppDataFolder.
            Assert.False(ResidueOwnershipPolicy.IsUserAppDataFolder(_env.Rules, _env.Roaming));
            Assert.False(ResidueOwnershipPolicy.IsUserAppDataFolder(_env.Rules, Path.Combine(_env.Roaming, "Microsoft", "App")));
            Assert.False(ResidueOwnershipPolicy.IsUserAppDataFolder(_env.Rules, machineDir));
            Assert.False(ResidueOwnershipPolicy.IsUserAppDataFolder(_env.Rules, _env.WindowsDir));
        }
        finally
        {
            if (Directory.Exists(junctionPath)) Directory.Delete(junctionPath);
        }
    }

    // Items that only the manual review unlocked: a bulk action, another product or an old authorization never reaches them.
    [Theory]
    [InlineData("bulk")]
    [InlineData("expired")]
    [InlineData("other-product")]
    [InlineData("replaced-folder")]
    public async Task ManualReviewItemsStayIndividualAndScoped(string scenario)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_env.Roaming, "ScopedReviewApp")).FullName;
        var personal = Path.Combine(folder, "notes.txt");
        var cache = Path.Combine(folder, "state.db");
        File.WriteAllText(personal, "mine");
        File.WriteAllText(cache, "cache");
        File.WriteAllText(Path.Combine(folder, "filter.sys"), "driver"); // Always protected: keeps the folder mixed.
        var app = new InstalledProgram
        {
            Name = "ScopedReviewApp", RegistryKeyName = "ScopedReviewApp", Is64Bit = true,
            RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ScopedReviewApp",
        };
        InstalledProgram[] others = scenario != "other-product" ? [] :
        [
            new()
            {
                Name = "Unrelated Suite", RegistryKeyName = "Unrelated", Is64Bit = true,
                RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Unrelated",
                InstallLocation = Directory.CreateDirectory(Path.Combine(folder, "Unrelated Suite")).FullName,
            },
        ];
        var scanner = new PostUninstallResidues(_env.Rules, _reader, _quarantine, _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([app], default));
        var first = await scanner.ScanAsync(target, new FakeProgramInventory(others), default);
        var identity = first.NonEligibleItems.Single(item => item.Location == folder).Investigation!.DirectoryIdentity!.Value;
        var now = DateTimeOffset.UtcNow;
        var expires = scenario == "expired" ? now.AddSeconds(4) : now.AddMinutes(15);
        if (scenario == "replaced-folder")
        {
            Directory.Move(folder, folder + "-old");
            Directory.CreateDirectory(folder);
            File.WriteAllText(personal, "another");
        }
        var scoped = target with { ManualAppDataReview = new(Guid.NewGuid(), folder, identity, now, expires) };
        var review = await scanner.ScanAsync(scoped, new FakeProgramInventory(others), default);
        if (scenario is "other-product" or "replaced-folder")
        {
            Assert.DoesNotContain(review.Items, item => item.Policy?.Reason == ResiduePolicyReason.ManualAppDataReview);
            return;
        }

        var selective = new SelectiveResidueExecution(new SelectiveResidueJournal(Path.Combine(_env.Root, "ScopedJournal"), null),
            _env.Rules, new ResidueRegistryMutation(_env.Rules), _history, (_, _) => true);
        var asked = 0;
        var vm = new ResidueScanViewModel(app, [], new FakeResidueAnalysisService(), _planner, _executor, _quarantine,
            new ImmediateSynchronizationContext(), _env.Rules)
        {
            SelectiveExecution = selective,
            ConfirmFolderEligibleConsent = (_, _, _, _) => true,
            ConfirmAdditionalConsent = _ => { asked++; return true; },
        };
        vm.InitializePostUninstallReview(review, token => scanner.ScanAsync(scoped, new FakeProgramInventory(), token), null);
        var personalRow = vm.Rows.Single(row => row.Location == personal);
        var folderRow = vm.Rows.Single(row => row.Location == folder);
        Assert.Equal(ResiduePolicyReason.ManualAppDataReview, personalRow.Item.Policy!.Reason);
        Assert.NotEqual("success", personalRow.StateSymbol);
        Assert.True(folderRow.IsPartialMixedFolder);
        if (scenario == "bulk")
        {
            vm.SelectFolderEligibleCommand.Execute(folderRow);
            Assert.False(personalRow.IsSelected);
            Assert.True(vm.Rows.Single(row => row.Location == cache).IsSelected);
            personalRow.IsSelected = true;
            Assert.True(personalRow.IsSelected);
            Assert.Equal(1, asked);
            return;
        }

        Assert.True(folderRow.IsManualReviewActive);
        await Task.Delay(expires - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(50));
        personalRow.IsSelected = true;
        Assert.False(personalRow.IsSelected);
        Assert.False(folderRow.IsManualReviewActive);
        Assert.True(folderRow.CanStartManualFolderReview); // The user can authorize the folder again.
        Assert.True(File.Exists(personal));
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
