using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class Rc20PostUninstallTests : IDisposable
{
    private readonly ResidueTestEnvironment _paths = new("etapa5");
    private readonly FakeResidueRegistryReader _registry = new();
    private readonly FakeResidueRegistryWriter _writer = new();
    private readonly FakeHistoryService _history = new();
    private const string ProductKey = @"SOFTWARE\WinDirStat";
    private bool? _stillInstalled = false;

    private InstalledProgram Product(string? location = null, string publisher = "WinDirStat Team") => new()
    {
        Name = "WinDirStat", DisplayVersion = "2.9.3", Publisher = publisher, InstallLocation = location ?? "",
        RegistryPath = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\WinDirStat",
        RegistryKeyName = "WinDirStat", Kind = ProgramKind.Msi, Is64Bit = true, MsiContext = WindowsMsiInventory.UnmanagedUser,
        MsiProductCode = new("277C1BC9-9B77-426D-BFEB-1E293CFA2379"),
        DisplayIconRegistration = location is null ? "" : Path.Combine(location, "WinDirStat.exe"),
    };

    private PostUninstallResidues Scanner(IResidueQuarantineService? quarantine = null) =>
        new(_paths.Rules, _registry, quarantine ?? new FakeQuarantineService(), _ => _stillInstalled);

    private string Location => Path.Combine(_paths.Local, "WinDirStat");

    [Fact]
    public async Task WinDirStat_293_without_remaining_directory_or_keys_has_no_review()
    {
        Directory.CreateDirectory(Location);
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([Product(Location)], default));
        Directory.Delete(Location);
        var result = scanner.Scan(target, [], default);
        Assert.Empty(result.Items);
        Assert.Null(result.Limitation);
        Assert.Equal(LocalizationService.Current.Format("Uninstaller.Residue.None", "WinDirStat"), result.Status);
    }

    [Fact]
    public async Task Exact_metadata_finds_existing_empty_folder_and_small_registry_leaf_once()
    {
        Directory.CreateDirectory(Location);
        var scanner = Scanner();
        var product = Product(Location, "WinDirStat");
        AddRegistry(product);
        var target = Assert.Single(await scanner.CaptureAsync([product], default));
        var result = scanner.Scan(target, [], default);
        Assert.Null(result.Limitation);
        Assert.Equal(2, result.Items.Count);
        Assert.Contains(result.Items, item => item is { Category: ResidueCategory.Folder } && item.Location == Location);
        Assert.Single(result.Items, item => item.Category == ResidueCategory.RegistryKey);
        Assert.All(result.Items, item => Assert.True(item.IsEligibleForCleanup && item.Fingerprint is not null));
        Assert.True(Directory.Exists(Location));
        Assert.Empty(_writer.Operations);
    }

    [Fact]
    public async Task Registered_app_executable_can_be_reviewed_without_selecting_personal_files()
    {
        Directory.CreateDirectory(Location);
        await File.WriteAllTextAsync(Path.Combine(Location, "WinDirStat.exe"), "synthetic executable fixture");
        await File.WriteAllTextAsync(Path.Combine(Location, "Personal.project"), "fixture document");
        await File.WriteAllTextAsync(Path.Combine(Location, "OtherApp.exe"), "fixture for another app");
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([Product(Location)], default));
        var result = scanner.Scan(target, [], default);
        var item = Assert.Single(result.Items);
        Assert.Equal(ResidueCategory.File, item.Category);
        Assert.EndsWith("WinDirStat.exe", item.Location, StringComparison.Ordinal);
        await File.WriteAllTextAsync(item.Location, "changed since the preview");
        Assert.Empty(result.Intersect(scanner.Scan(target, [], default)).Items);
    }

    [Theory]
    [InlineData("similar")]
    [InlineData("shared-path")]
    [InlineData("reinstalled")]
    public async Task New_installed_apps_prevent_review(string conflict)
    {
        Directory.CreateDirectory(Location);
        var scanner = Scanner();
        var product = Product(Location);
        AddRegistry(product);
        var target = Assert.Single(await scanner.CaptureAsync([product], default));
        var other = conflict switch
        {
            "similar" => new InstalledProgram { Name = "WinDirStat Portable" },
            "shared-path" => new InstalledProgram { Name = "Other app", InstallLocation = Path.Combine(Location, "Other app") },
            _ => Product(),
        };
        var result = scanner.Scan(target, [other], default);
        Assert.Empty(result.Items);
        if (conflict == "reinstalled") Assert.Equal("Uninstaller.Residue.InstallationUnverified", result.Limitation);
    }

    [Fact]
    public async Task Batch_removal_does_not_hide_evidence_of_a_shared_installation_location()
    {
        Directory.CreateDirectory(Location);
        var scanner = Scanner();
        var product = Product(Location);
        var other = new InstalledProgram { Name = "Suite companion", InstallLocation = Location };
        var target = Assert.Single(await scanner.CaptureAsync([product], default)) with
        {
            InventoryBeforeUninstall = [product, other],
        };
        Assert.Empty(scanner.Scan(target, [], default).Items);
    }

    [Theory]
    [InlineData("name-only")]
    [InlineData("shared-tree")]
    [InlineData("data")]
    [InlineData("symlink")]
    public async Task Registry_selection_rejects_ambiguous_shared_linked_or_personal_values(string kind)
    {
        var scanner = Scanner();
        var product = Product(Location);
        if (kind == "name-only")
            _registry.Add(ResidueRegistryHive.CurrentUser, ProductKey);
        else
            AddRegistry(product);
        if (kind == "shared-tree") _registry.Add(ResidueRegistryHive.CurrentUser, ProductKey + @"\Other App");
        if (kind == "data") _registry.Add(ResidueRegistryHive.CurrentUser, ProductKey,
            new Dictionary<string, string> { ["RecentFile"] = @"C:\Users\example\MyDocument.docx" });
        if (kind == "symlink") _registry.SymbolicLinks.Add(ProductKey);
        var target = Assert.Single(await scanner.CaptureAsync([product], default));
        Assert.Empty(scanner.Scan(target, [], default).Items);
    }

    [Fact]
    public async Task Directory_link_and_personal_directory_are_out_of_scope()
    {
        var scanner = Scanner();
        var personal = Directory.CreateDirectory(Path.Combine(_paths.Rules.UserProfile, "Documents", "WinDirStat")).FullName;
        var personalTarget = Assert.Single(await scanner.CaptureAsync([Product(personal)], default));
        Assert.Empty(scanner.Scan(personalTarget, [], default).Items);
        Directory.CreateDirectory(Location);
        var target = Assert.Single(await scanner.CaptureAsync([Product(Location)], default));
        Directory.Delete(Location);
        try { Directory.CreateSymbolicLink(Location, personal); }
        catch (IOException) { return; } // The Windows fixture may lack symlink creation rights; junction regressions execute separately.
        catch (UnauthorizedAccessException) { return; }
        Assert.Empty(scanner.Scan(target, [], default).Items);
        Assert.True(Directory.Exists(personal));
    }

    [Fact]
    public async Task Access_failure_yields_partial_with_only_independently_verified_items()
    {
        Directory.CreateDirectory(Location);
        var scanner = Scanner();
        var product = Product(Location);
        AddRegistry(product);
        _registry.UnreadableKeys.Add(ProductKey);
        var target = Assert.Single(await scanner.CaptureAsync([product], default));
        var result = scanner.Scan(target, [], default);
        Assert.Equal("Uninstaller.Residue.ReadError", result.Limitation);
        Assert.Equal(ResidueCategory.Folder, Assert.Single(result.Items).Category);
    }

    [Fact]
    public async Task Missing_metadata_limits_cancel_and_unknown_registration_are_not_empty_success()
    {
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([Product()], default));
        Assert.Equal("Uninstaller.Residue.Metadata", scanner.Scan(target, [], default).Limitation);
        Assert.Equal("Uninstaller.Residue.Limit", scanner.Scan(target, Enumerable.Repeat(Product(), 8193).ToArray(), default).Limitation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scanner.ScanAsync(target, new FakeProgramInventory(), new(true)));
        _stillInstalled = null;
        var unverified = scanner.Scan(target, [], default);
        Assert.Equal("Uninstaller.Residue.InstallationUnverified", unverified.Limitation);
        Assert.Empty(unverified.Items);
    }

    [Fact]
    public async Task A_pending_file_operation_inside_the_registered_location_blocks_the_review()
    {
        Directory.CreateDirectory(Location);
        var scanner = new PostUninstallResidues(_paths.Rules, _registry, new FakeQuarantineService(), _ => false,
            path => PostUninstallResidues.IsPendingFor(@"!\??\" + Path.Combine(Location, "WinDirStat.exe"), path));
        var target = Assert.Single(await scanner.CaptureAsync([Product(Location)], default));
        var result = scanner.Scan(target, [], default);
        Assert.Empty(result.Items);
        Assert.Equal("Uninstaller.Residue.Reboot", result.Limitation);
        Assert.False(PostUninstallResidues.IsPendingFor(@"\??\" + Location + " Portable", Location));
    }

    [Theory]
    [InlineData(UninstallOutcome.SuccessRebootRequired, "Uninstaller.Residue.Reboot")]
    [InlineData(UninstallOutcome.Interrupted, "Uninstaller.Residue.Observation")]
    [InlineData(UninstallOutcome.Cancelled, null)]
    [InlineData(UninstallOutcome.Failure, null)]
    public Task Uncertain_or_unsuccessful_uninstall_does_not_start_a_scan(UninstallOutcome outcome, string? limitation) =>
        WpfTestThread.Run(async () =>
        {
            var analysis = new ScriptedAnalysis();
            var planner = new UninstallPlanner();
            var model = new UninstallersViewModel(new FakeProgramInventory(Product()), planner,
                new UninstallBatchRunner(planner, new FakeUninstallExecutor(outcome), _history), analysis)
            { ConfirmHandler = _ => Task.FromResult(true) };
            await model.LoadCommand.ExecuteAsync(null);
            model.AllSelected = true;
            await model.UninstallSelectedCommand.ExecuteAsync(null);
            Assert.Equal(0, analysis.ScanCalls);
            if (limitation is null) Assert.Empty(model.PostUninstallResults);
            else
            {
                var result = Assert.Single(model.PostUninstallResults);
                Assert.False(result.CanReview);
                Assert.Equal(limitation, result.Review.Limitation);
            }
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task Review_opens_only_if_an_item_still_exists(bool disappears, bool movedWhileReviewing) => WpfTestThread.Run(async () =>
    {
        Directory.CreateDirectory(Location);
        var scanner = Scanner();
        var product = Product(Location);
        var target = Assert.Single(await scanner.CaptureAsync([product], default));
        var analysis = new ScriptedAnalysis
        {
            Analyze = _ => scanner.Scan(target, [], default),
        };
        var planner = new UninstallPlanner();
        var installedList = new List<InstalledProgram> { product };
        var dynamicInventory = new DynamicInventory(installedList);
        var removingExecutor = new RemovingExecutor(installedList);
        var model = new UninstallersViewModel(dynamicInventory, planner,
            new UninstallBatchRunner(planner, removingExecutor, _history), analysis)
        {
            ConfirmHandler = _ => Task.FromResult(true),
            OfferResidueScanHandler = _ => Task.FromResult(true),
        };
        var reviews = new List<PostUninstallReview>();
        model.ShowPostUninstallReview = review =>
        {
            reviews.Add(review);
            if (movedWhileReviewing) Directory.Delete(Location);
        };
        await model.LoadCommand.ExecuteAsync(null);
        model.AllSelected = true;
        await model.UninstallSelectedCommand.ExecuteAsync(null);
        var preview = Assert.Single(model.PostUninstallResults);
        Assert.True(preview.CanReview);
        Assert.Empty(reviews);
        if (disappears) Directory.Delete(Location);
        await model.ReviewPostUninstallResiduesCommand.ExecuteAsync(preview);
        if (disappears)
        {
            Assert.Empty(reviews);
            Assert.False(preview.CanReview);
            Assert.Equal("Uninstaller.Residue.Changed", preview.Review.Limitation);
        }
        else
        {
            Assert.Single(Assert.Single(reviews).Items);
            Assert.Equal(!movedWhileReviewing, preview.CanReview);
        }
    });

    [Fact]
    public Task Finished_review_ignores_late_progress_from_its_worker() => WpfTestThread.Run(async () =>
    {
        var target = new PostUninstallTarget(Product(Location));
        var review = new PostUninstallReview(target, [ReviewItem()]);
        Action<ResidueScanProgress>? reportProgress = null;
        var analysis = new ScriptedAnalysis
        {
            AnalyzeWithProgress = (_, progress, _) =>
            {
                reportProgress = progress;
                return Task.FromResult(review);
            },
        };
        var model = CreateReviewModel(analysis, review);
        var row = Assert.Single(model.PostUninstallResults);
        await model.ReviewPostUninstallResiduesCommand.ExecuteAsync(row);
        Assert.False(model.IsAnalyzingPostUninstall);

        Assert.NotNull(reportProgress);
        reportProgress(new(target.Program.Name, ResidueScanPhase.Registry, "late progress"));
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert.Empty(model.OperationLocationText);
        Assert.Empty(model.OperationPhaseTitle);
    });

    [Fact]
    public Task Concurrent_bulk_review_cannot_replace_an_active_individual_review() => WpfTestThread.Run(async () =>
    {
        var target = new PostUninstallTarget(Product(Location));
        var review = new PostUninstallReview(target, [ReviewItem()]);
        var release = new TaskCompletionSource<PostUninstallReview>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var analysis = new ScriptedAnalysis
        {
            AnalyzeWithProgress = (_, _, _) => ++calls == 1 ? release.Task : Task.FromResult(review),
        };
        var model = CreateReviewModel(analysis, review);
        model.ShowPostUninstallBatchReview = _ => new PostUninstallCleanupOutcome();
        var row = Assert.Single(model.PostUninstallResults);
        var individual = model.ReviewPostUninstallResiduesCommand.ExecuteAsync(row);
        try
        {
            Assert.True(model.IsAnalyzingPostUninstall);
            Assert.False(model.ReviewAllPostUninstallResiduesCommand.CanExecute(null));
            await model.ReviewAllPostUninstallResiduesCommand.ExecuteAsync(null);
            Assert.Equal(1, calls);
            Assert.True(model.IsAnalyzingPostUninstall);
        }
        finally
        {
            release.TrySetResult(review);
            await individual;
        }
    });

    private UninstallersViewModel CreateReviewModel(ScriptedAnalysis analysis, PostUninstallReview review)
    {
        var planner = new UninstallPlanner();
        var model = new UninstallersViewModel(new FakeProgramInventory(), planner,
            new UninstallBatchRunner(planner, new FakeUninstallExecutor(), _history), analysis)
        {
            ShowPostUninstallReview = _ => { },
        };
        model.PostUninstallResults.Add(new PostUninstallResultRow(review));
        return model;
    }

    private ResidueItem ReviewItem() => new()
    {
        Id = Guid.NewGuid(), Category = ResidueCategory.File, Location = Path.Combine(Location, "fixture.bin"),
        Confidence = ResidueConfidence.High, Fingerprint = "fixture",
    };

    private sealed class DynamicInventory(List<InstalledProgram> items) : IProgramInventoryService
    {
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>(items.ToArray());
    }

    private sealed class RemovingExecutor(List<InstalledProgram> items) : IUninstallExecutor
    {
        public Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? onOutputLine, CancellationToken cancellationToken)
        {
            items.Remove(plan.Program);
            return Task.FromResult(new UninstallExecutionResult { Program = plan.Program, Outcome = UninstallOutcome.Success, ExitCode = 0 });
        }
    }

    private sealed class ScriptedAnalysis : IResidueAnalysisService, IPostUninstallResidues
    {
        public int ScanCalls { get; private set; }
        public Func<PostUninstallTarget, PostUninstallReview> Analyze { get; init; } = target => new(target, []);
        public Func<PostUninstallTarget, Action<ResidueScanProgress>?, CancellationToken, Task<PostUninstallReview>>? AnalyzeWithProgress { get; init; }

        public Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory,
            Action<ResidueScanProgress>? onProgress, CancellationToken token)
        {
            if (AnalyzeWithProgress is null) return ScanAsync(target, inventory, token);
            ScanCalls++;
            return AnalyzeWithProgress(target, onProgress, token);
        }
        public Task<IReadOnlyList<PostUninstallTarget>> CaptureAsync(IReadOnlyList<InstalledProgram> programs, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PostUninstallTarget>>(programs.Select(program => new PostUninstallTarget(program)).ToArray());
        public Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory, CancellationToken token)
        {
            ScanCalls++;
            return Task.FromResult(Analyze(target));
        }
        public Task<ResidueScanResult> DetectAsync(InstalledProgram program, IReadOnlyList<InstalledProgram> allPrograms,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResidueScanReport> AnalyzeAsync(InstalledProgram program, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public Task Removal_requires_confirmation_reservation_and_fresh_validation_and_records_cleanup() => WpfTestThread.Run(async () =>
    {
        Directory.CreateDirectory(Location);
        var quarantine = new FakeQuarantineService();
        var scanner = Scanner(quarantine);
        var program = Product(Location);
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var review = scanner.Scan(target, [], default);
        var analysis = new FakeResidueAnalysisService();
        var store = new WinGetInterruptionStore(Path.Combine(_paths.Root, "receipts"));
        var model = new ResidueScanViewModel(program, [], analysis, new(analysis),
            new(quarantine, _registry, _writer, _history), quarantine);
        InstalledProgram[] installed = [];
        var validations = 0;
        model.InitializePostUninstallReview(review, async token =>
        {
            validations++;
            Assert.Throws<IOException>(() => store.BeginBatch());
            return await scanner.ScanAsync(target, new FakeProgramInventory(installed), token);
        }, Reserve);
        var row = Assert.Single(model.Rows);
        Assert.False(row.IsSelected);
        row.IsSelected = true;
        model.ConfirmHandler = _ => Task.FromResult(false);
        await model.CleanupSelectedCommand.ExecuteAsync(null);
        Assert.Empty(quarantine.Entries);
        Assert.Equal(0, validations);

        model.ConfirmHandler = _ => Task.FromResult(true);
        using (store.BeginBatch())
        {
            await model.CleanupSelectedCommand.ExecuteAsync(null);
            Assert.Empty(quarantine.Entries);
            Assert.Equal(0, validations);
        }
        await model.CleanupSelectedCommand.ExecuteAsync(null);
        var moved = Assert.Single(quarantine.Entries);
        Assert.Equal(moved.Id, Assert.Single(model.QuarantineEntries).Entry.Id);
        Assert.True(model.HasQuarantineEntries);
        Assert.Equal(HistoryType.ResidueCleanup, Assert.Single(_history.Records).Type);
        Assert.False(store.HasReceipt);

        // Same candidates reviewed before an external registration appeared are blocked after reacquiring the lock.
        model.InitializePostUninstallReview(review, token => scanner.ScanAsync(target, new FakeProgramInventory(installed), token), Reserve);
        Assert.Single(model.Rows).IsSelected = true;
        installed = [program];
        await model.CleanupSelectedCommand.ExecuteAsync(null);
        Assert.Single(quarantine.Entries);
        Assert.False(store.HasReceipt);

        bool Reserve(PackageChangeKind kind, string name, out PackageChangeReservation? reservation)
        {
            try { reservation = new PackageChangeReservation(store.BeginExternal(kind, name), () => { }); return true; }
            catch (IOException) { reservation = null; return false; }
        }
    });

    private void AddRegistry(InstalledProgram program) => _registry.Add(ResidueRegistryHive.CurrentUser, ProductKey,
        new Dictionary<string, string> { ["ProductCode"] = program.MsiProductCode.ToString("B") });

    public void Dispose() => _paths.Dispose();
}
