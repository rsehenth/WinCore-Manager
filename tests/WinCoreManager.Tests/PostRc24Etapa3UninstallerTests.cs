using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>
/// Testes direcionados da Etapa 3 pós-RC.24: reformulação do fluxo do Desinstalador Avançado.
/// Usa exclusivamente fixtures sintéticas e pastas temporárias controladas; nenhum aplicativo real é alterado.
/// </summary>
public sealed class PostRc24Etapa3UninstallerTests : IDisposable
{
    private readonly ResidueTestEnvironment _paths = new("post-rc24-etapa3");
    private readonly FakeResidueRegistryReader _registry = new();
    private readonly FakeResidueRegistryWriter _writer = new();
    private readonly FakeHistoryService _history = new();

    private InstalledProgram MakeApp(string name, string? location = null, string? registryPath = null, Guid? msiCode = null) => new()
    {
        Name = name,
        DisplayVersion = "2.1.0",
        Publisher = $"{name} Labs",
        InstallLocation = location ?? string.Empty,
        RegistryPath = registryPath ?? $@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{name}",
        RegistryKeyName = name,
        Origin = "HKCU",
        Kind = ProgramKind.Msi,
        Is64Bit = true,
        MsiContext = WindowsMsiInventory.UnmanagedUser,
        MsiProductCode = msiCode ?? Guid.NewGuid(),
        DisplayIconRegistration = location is null ? string.Empty : Path.Combine(location, $"{name}.exe"),
    };

    // ─────────────────────────────────── Desinstalação & Oferta ───────────────────────────────────

    [Fact]
    public Task Confirmed_uninstall_shows_offer_and_decline_never_runs_analysis_or_marks_failure() => WpfTestThread.Run(async () =>
    {
        var app = MakeApp("Foxit PDF Editor");
        var inventory = new MutableInventory(app);
        var executor = new ScriptedExecutor(inventory, _ => UninstallOutcome.Success);
        var analysis = new CountingAnalysis();
        var planner = new UninstallPlanner();
        var vm = new UninstallersViewModel(inventory, planner, new UninstallBatchRunner(planner, executor, _history), analysis)
        {
            ConfirmHandler = _ => Task.FromResult(true),
        };

        PostUninstallOfferRequest? receivedOffer = null;
        vm.OfferResidueScanHandler = request =>
        {
            receivedOffer = request;
            return Task.FromResult(false);
        };

        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        await vm.UninstallSelectedCommand.ExecuteAsync(null);

        Assert.NotNull(receivedOffer);
        Assert.Single(receivedOffer!.ConfirmedPrograms, p => p.Name == "Foxit PDF Editor");
        Assert.Contains("Foxit PDF Editor", receivedOffer.Message);
        Assert.Equal(0, analysis.ScanCalls);
        Assert.Empty(vm.PostUninstallResults);
        Assert.NotNull(vm.FinalSummary);
        Assert.Equal(PostUninstallSummarySeverity.Success, vm.FinalSummary!.Severity);
        Assert.Equal(LocalizationService.Source("Uninstaller.Summary.UninstallSuccess"), vm.FinalSummary.UninstallStatusText);
        Assert.Equal(LocalizationService.Source("Uninstaller.Summary.AnalysisNotRunDeclined"), vm.FinalSummary.AnalysisStatusText);
        Assert.Null(vm.FinalSummary.IssuesText);
        Assert.Equal(HistoryStatus.Success, Assert.Single(_history.Records).Status);
    });

    [Fact]
    public Task Without_offer_handler_residue_scan_never_starts_automatically() => WpfTestThread.Run(async () =>
    {
        var app = MakeApp("Foxit PDF Editor");
        var inventory = new MutableInventory(app);
        var executor = new ScriptedExecutor(inventory, _ => UninstallOutcome.Success);
        var analysis = new CountingAnalysis();
        var planner = new UninstallPlanner();
        var vm = new UninstallersViewModel(inventory, planner, new UninstallBatchRunner(planner, executor, _history), analysis)
        {
            ConfirmHandler = _ => Task.FromResult(true),
            OfferResidueScanHandler = null,
        };

        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        await vm.UninstallSelectedCommand.ExecuteAsync(null);

        Assert.Equal(0, analysis.ScanCalls);
        Assert.NotNull(vm.FinalSummary);
        Assert.Equal(LocalizationService.Source("Uninstaller.Summary.AnalysisNotRunDeclined"), vm.FinalSummary!.AnalysisStatusText);
    });

    [Theory]
    [InlineData(UninstallOutcome.Failure, PostUninstallSummarySeverity.Error)]
    [InlineData(UninstallOutcome.Cancelled, PostUninstallSummarySeverity.Neutral)]
    [InlineData(UninstallOutcome.Interrupted, PostUninstallSummarySeverity.Warning)]
    [InlineData(UninstallOutcome.SuccessRebootRequired, PostUninstallSummarySeverity.Warning)]
    public Task Non_confirmed_outcomes_never_show_residue_offer_or_false_success(
        UninstallOutcome outcome, PostUninstallSummarySeverity expectedSeverity) => WpfTestThread.Run(async () =>
    {
        var app = MakeApp("Foxit PDF Editor");
        var inventory = new MutableInventory(app);
        var executor = new ScriptedExecutor(inventory, _ => outcome);
        var analysis = new CountingAnalysis();
        var planner = new UninstallPlanner();
        var offerCalls = 0;
        var vm = new UninstallersViewModel(inventory, planner, new UninstallBatchRunner(planner, executor, _history), analysis)
        {
            ConfirmHandler = _ => Task.FromResult(true),
            OfferResidueScanHandler = _ => { offerCalls++; return Task.FromResult(true); },
        };

        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        await vm.UninstallSelectedCommand.ExecuteAsync(null);

        Assert.Equal(0, offerCalls);
        Assert.Equal(0, analysis.ScanCalls);
        Assert.NotNull(vm.FinalSummary);
        Assert.Equal(expectedSeverity, vm.FinalSummary!.Severity);
        Assert.NotEqual("Uninstaller.Summary.TitleSuccess", vm.FinalSummary.TitleKey);
        if (outcome == UninstallOutcome.SuccessRebootRequired)
            Assert.NotNull(vm.FinalSummary.RebootText);
    });

    [Fact]
    public Task Still_installed_or_insufficient_identity_blocks_offer_and_scan() => WpfTestThread.Run(async () =>
    {
        // Case 1: Executor reports Success, but inventory still lists the app after refresh.
        var stillListedApp = MakeApp("StickyApp");
        var stickyInventory = new MutableInventory(stillListedApp);
        var nonRemovingExecutor = new ScriptedExecutor(stickyInventory, _ => UninstallOutcome.Success, removeFromInventory: false);
        var analysis = new CountingAnalysis();
        var planner = new UninstallPlanner();
        var offerCalls = 0;
        var vm = new UninstallersViewModel(stickyInventory, planner, new UninstallBatchRunner(planner, nonRemovingExecutor, _history), analysis)
        {
            ConfirmHandler = _ => Task.FromResult(true),
            OfferResidueScanHandler = _ => { offerCalls++; return Task.FromResult(true); },
        };
        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        await vm.UninstallSelectedCommand.ExecuteAsync(null);

        Assert.Equal(0, offerCalls);
        Assert.Equal(0, analysis.ScanCalls);
        Assert.Equal("Uninstaller.Residue.InstallationUnverified", Assert.Single(vm.PostUninstallResults).Review.Limitation);

        // Case 2: Insufficient identity (short/unregistered product name).
        var weakApp = MakeApp("X", registryPath: "", msiCode: Guid.Empty);
        Assert.False(PostUninstallResidues.HasSufficientIdentity(weakApp));
    });

    // ─────────────────────────────────── Diálogo de Oferta ───────────────────────────────────

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, true)]
    [InlineData("en-US", AppTheme.Light, false)]
    public Task Offer_dialog_handles_accept_decline_and_window_close_safely(
        string language, AppTheme theme, bool clickScan) => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply(language);
        ThemeResources.Install(Application.Current.Resources, theme);
        try
        {
            var app = MakeApp("Foxit PDF Editor");
            var request = new PostUninstallOfferRequest
            {
                ConfirmedPrograms = [app],
                AllResults = [new UninstallExecutionResult { Program = app, Outcome = UninstallOutcome.Success }],
            };

            var dialog = new PostUninstallOfferDialog(request) { ShowInTaskbar = false };
            var act = dialog.Dispatcher.InvokeAsync(() =>
            {
                dialog.UpdateLayout();
                var message = Assert.IsType<TextBlock>(dialog.FindName("SuccessMessage"));
                Assert.Contains("Foxit PDF Editor", message.Text);
                var button = Assert.IsType<Button>(dialog.FindName(clickScan ? "ScanButton" : "FinishButton"));
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }, DispatcherPriority.ApplicationIdle);
            var accepted = dialog.ShowDialog() == true;
            await act.Task;
            Assert.Equal(clickScan, accepted);

            // Closing the window directly without pressing a button must be equivalent to declining.
            var closedDialog = new PostUninstallOfferDialog(request) { ShowInTaskbar = false };
            var closeAct = closedDialog.Dispatcher.InvokeAsync(() => closedDialog.Close(), DispatcherPriority.ApplicationIdle);
            var closedResult = closedDialog.ShowDialog() == true;
            await closeAct.Task;
            Assert.False(closedResult);
        }
        finally
        {
            LocalizationService.Current.Apply(LocalizationService.Portuguese);
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
    });

    // ─────────────────────────── Análise: Nenhum / Protegido / Incompleto / Cancelado ───────────────────────────

    [Fact]
    public Task Accepted_offer_with_no_residues_keeps_uninstall_success_separate_from_scan_result() => WpfTestThread.Run(async () =>
    {
        var app = MakeApp("Foxit PDF Editor");
        var inventory = new MutableInventory(app);
        var executor = new ScriptedExecutor(inventory, _ => UninstallOutcome.Success);
        var analysis = new CountingAnalysis { Factory = target => new PostUninstallReview(target, []) };
        var planner = new UninstallPlanner();
        var vm = new UninstallersViewModel(inventory, planner, new UninstallBatchRunner(planner, executor, _history), analysis)
        {
            ConfirmHandler = _ => Task.FromResult(true),
            OfferResidueScanHandler = _ => Task.FromResult(true),
        };

        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        await vm.UninstallSelectedCommand.ExecuteAsync(null);

        Assert.Equal(1, analysis.ScanCalls);
        Assert.NotNull(vm.FinalSummary);
        Assert.Equal(PostUninstallSummarySeverity.Success, vm.FinalSummary!.Severity);
        Assert.Equal("Uninstaller.Summary.TitleSuccess", vm.FinalSummary.TitleKey);
        Assert.Equal(LocalizationService.Source("Uninstaller.Summary.UninstallSuccess"), vm.FinalSummary.UninstallStatusText);
        Assert.Equal(LocalizationService.Source("Uninstaller.Summary.AnalysisCompletedNone"), vm.FinalSummary.AnalysisStatusText);
        Assert.False(vm.FinalSummary.CanReviewRemaining);
    });

    [Fact]
    public Task Protected_and_non_eligible_items_are_distinguished_and_never_selectable() => WpfTestThread.Run(async () =>
    {
        var folder = Path.Combine(_paths.Local, "FoxitApp");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "UserNotes.txt"), "personal content");

        var app = MakeApp("FoxitApp", folder);
        var scanner = new PostUninstallResidues(_paths.Rules, _registry, new FakeQuarantineService(), _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([app], default));
        var review = scanner.Scan(target, [], default);

        // Non-empty folder is NOT eligible for automatic removal, but is reported in NonEligibleItems.
        Assert.Empty(review.Items);
        var nonEligible = Assert.Single(review.NonEligibleItems);
        Assert.Equal(folder, nonEligible.Location);
        Assert.False(nonEligible.IsEligibleForCleanup);

        var quarantine = new FakeQuarantineService();
        var analysisSvc = new FakeResidueAnalysisService();
        var scanVm = new ResidueScanViewModel(app, [], analysisSvc, new ResidueCleanupPlanner(analysisSvc),
            new ResidueCleanupExecutor(quarantine, _registry, _writer, _history), quarantine);
        scanVm.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);

        var row = Assert.Single(scanVm.Rows);
        Assert.False(row.CanSelect);
        scanVm.SelectEligible(true);
        Assert.False(row.IsSelected);
        Assert.Equal(0, scanVm.SelectedCount);
        Assert.False(scanVm.CleanupSelectedCommand.CanExecute(null));
    });

    [Fact]
    public Task Analysis_can_be_canceled_mid_scan_without_removing_anything() => WpfTestThread.Run(async () =>
    {
        var app = MakeApp("SlowScanApp");
        var inventory = new MutableInventory(app);
        var executor = new ScriptedExecutor(inventory, _ => UninstallOutcome.Success);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var analysis = new CountingAnalysis
        {
            AsyncFactory = async (target, token) =>
            {
                started.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), token);
                return new PostUninstallReview(target, []);
            },
        };
        var planner = new UninstallPlanner();
        var vm = new UninstallersViewModel(inventory, planner, new UninstallBatchRunner(planner, executor, _history), analysis)
        {
            ConfirmHandler = _ => Task.FromResult(true),
            OfferResidueScanHandler = _ => Task.FromResult(true),
        };

        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        var run = vm.UninstallSelectedCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(vm.IsAnalyzingPostUninstall);
        Assert.True(vm.ShowOperationProgress);
        Assert.Equal(LocalizationService.Source("Uninstaller.Progress.CancelAnalysis"), vm.CancelButtonText);

        vm.CancelUninstallCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsAnalyzingPostUninstall);
        Assert.False(vm.ShowOperationProgress);
        Assert.NotNull(vm.FinalSummary);
        Assert.Equal(LocalizationService.Source("Uninstaller.Summary.AnalysisCanceled"), vm.FinalSummary!.AnalysisStatusText);
    });

    [Fact]
    public Task Incomplete_and_inaccessible_scan_reports_exact_limitation() => WpfTestThread.Run(async () =>
    {
        var app = MakeApp("RestrictedApp");
        var inventory = new MutableInventory(app);
        var executor = new ScriptedExecutor(inventory, _ => UninstallOutcome.Success);
        var analysis = new CountingAnalysis
        {
            Factory = target => new PostUninstallReview(target, [], "Uninstaller.Residue.ReadError"),
        };
        var planner = new UninstallPlanner();
        var vm = new UninstallersViewModel(inventory, planner, new UninstallBatchRunner(planner, executor, _history), analysis)
        {
            ConfirmHandler = _ => Task.FromResult(true),
            OfferResidueScanHandler = _ => Task.FromResult(true),
        };

        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        await vm.UninstallSelectedCommand.ExecuteAsync(null);

        Assert.NotNull(vm.FinalSummary);
        Assert.Contains(LocalizationService.Source("Uninstaller.Residue.ReadError"), vm.FinalSummary!.AnalysisStatusText);
    });

    // ─────────────────────────── Lote, Resultados Mistos, Parar após o atual & Concorrência ───────────────────────────

    [Fact]
    public Task Mixed_batch_offers_only_confirmed_apps_and_keeps_app_association_in_batch_cleanup() => WpfTestThread.Run(async () =>
    {
        var dirA = Path.Combine(_paths.Local, "AlphaSuite");
        var dirB = Path.Combine(_paths.Local, "BetaTool");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);

        var appA = MakeApp("AlphaSuite", dirA);
        var appB = MakeApp("BetaTool", dirB);
        var appC = MakeApp("GammaFail");

        var inventory = new MutableInventory(appA, appB, appC);
        var executor = new ScriptedExecutor(inventory, p => p.Name == "GammaFail" ? UninstallOutcome.Failure : UninstallOutcome.Success);
        var quarantine = new FakeQuarantineService();
        var scanner = new PostUninstallResidues(_paths.Rules, _registry, quarantine, p => inventory.Contains(p));
        var store = new WinGetInterruptionStore(Path.Combine(_paths.Root, "receipts"));

        var planner = new UninstallPlanner();
        var vm = new UninstallersViewModel(inventory, planner, new UninstallBatchRunner(planner, executor, _history), new DelegatingAnalysis(scanner))
        {
            ConfirmHandler = _ => Task.FromResult(true),
            TryReservePackageChange = (PackageChangeKind kind, string target, out PackageChangeReservation? reservation) =>
            {
                try { reservation = new PackageChangeReservation(store.BeginExternal(kind, target), () => { }); return true; }
                catch (IOException) { reservation = null; return false; }
            },
        };

        PostUninstallOfferRequest? offer = null;
        var lockHeldDuringOffer = false;
        vm.OfferResidueScanHandler = request =>
        {
            offer = request;
            lockHeldDuringOffer = store.HasReceipt; // Must be FALSE: reservation released before dialog!
            return Task.FromResult(true);
        };

        IReadOnlyList<PostUninstallReview>? batchReviews = null;
        vm.ShowPostUninstallBatchReview = reviews =>
        {
            batchReviews = reviews;
            // Drive ResidueScanViewModel in batch mode using an immediate SynchronizationContext inside the synchronous callback.
            var scanVm = new ResidueScanViewModel(reviews[0].Target.Program, [], new FakeResidueAnalysisService(),
                new ResidueCleanupPlanner(new FakeResidueAnalysisService()),
                new ResidueCleanupExecutor(quarantine, _registry, _writer, _history), quarantine,
                uiContext: new ImmediateSynchronizationContext());
            scanVm.InitializePostUninstallBatchReview(reviews, (t, ct) => vm.RevalidatePostUninstallAsync(t, ct), vm.TryReservePackageChange);
            Assert.True(scanVm.ShowProgramColumn);
            Assert.Equal(2, scanVm.Rows.Count);
            Assert.All(scanVm.Rows, r => Assert.False(r.IsSelected)); // Safe initial default: unselected.
            var alphaRow = Assert.Single(scanVm.Rows, r => r.ProgramName == "AlphaSuite");
            var betaRow = Assert.Single(scanVm.Rows, r => r.ProgramName == "BetaTool");
            alphaRow.IsSelected = true;
            Assert.False(betaRow.IsSelected);
            scanVm.ConfirmHandler = _ => Task.FromResult(true);
            Task.Run(() => scanVm.CleanupSelectedCommand.ExecuteAsync(null)).GetAwaiter().GetResult();
            return scanVm.GetSessionOutcome();
        };

        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        await vm.UninstallSelectedCommand.ExecuteAsync(null);

        Assert.False(lockHeldDuringOffer);
        Assert.False(store.HasReceipt);
        Assert.NotNull(offer);
        Assert.True(offer!.HasExcludedItems);
        Assert.Equal(["AlphaSuite", "BetaTool"], offer.ConfirmedPrograms.Select(p => p.Name).Order().ToArray());
        Assert.NotNull(batchReviews);
        Assert.Equal(2, batchReviews!.Count);

        // AlphaSuite removed via quarantine; BetaTool preserved!
        var moved = Assert.Single(quarantine.Entries);
        Assert.Equal("AlphaSuite", moved.ProgramName);
        Assert.Equal(dirA, moved.OriginalPath);

        Assert.NotNull(vm.FinalSummary);
        Assert.Equal(PostUninstallSummarySeverity.Warning, vm.FinalSummary!.Severity);
        Assert.Equal("1", vm.FinalSummary.RemovedText);
        Assert.Equal("1", vm.FinalSummary.PreservedText);
        Assert.NotNull(vm.FinalSummary.IssuesText);
        Assert.Contains("GammaFail", vm.FinalSummary.IssuesText!);
    });

    [Fact]
    public Task Reinstalled_app_between_scan_and_removal_is_blocked_during_batch_cleanup() => WpfTestThread.Run(async () =>
    {
        var dirA = Path.Combine(_paths.Local, "ReinstallApp");
        Directory.CreateDirectory(dirA);
        var appA = MakeApp("ReinstallApp", dirA);
        var inventory = new MutableInventory();
        var quarantine = new FakeQuarantineService();
        var scanner = new PostUninstallResidues(_paths.Rules, _registry, quarantine, p => inventory.Contains(p));
        var target = Assert.Single(await scanner.CaptureAsync([appA], default));
        var review = scanner.Scan(target, [], default);
        Assert.Single(review.Items);

        var scanVm = new ResidueScanViewModel(appA, [], new FakeResidueAnalysisService(),
            new ResidueCleanupPlanner(new FakeResidueAnalysisService()),
            new ResidueCleanupExecutor(quarantine, _registry, _writer, _history), quarantine);
        var store = new WinGetInterruptionStore(Path.Combine(_paths.Root, "reinstall-receipts"));
        scanVm.InitializePostUninstallBatchReview([review, review with { Target = target with { Program = MakeApp("OtherEmpty") }, Items = [] }],
            (t, ct) => scanner.ScanAsync(t, inventory, ct),
            (PackageChangeKind kind, string name, out PackageChangeReservation? reservation) =>
            {
                reservation = new PackageChangeReservation(store.BeginExternal(kind, name), () => { });
                return true;
            });

        // Simulate app being reinstalled BEFORE user clicks Clean!
        inventory.Add(appA);
        Assert.Single(scanVm.Rows).IsSelected = true;
        scanVm.ConfirmHandler = _ => Task.FromResult(true);
        await scanVm.CleanupSelectedCommand.ExecuteAsync(null);

        Assert.Empty(quarantine.Entries);
        var outcome = scanVm.GetSessionOutcome();
        Assert.Equal(0, outcome.RemovedCount);
        Assert.Equal(1, outcome.BlockedCount);
        Assert.False(store.HasReceipt);
    });

    [Fact]
    public Task Stop_after_current_distinguishes_completed_and_unstarted_apps_in_batch() => WpfTestThread.Run(async () =>
    {
        var app1 = MakeApp("FirstApp");
        var app2 = MakeApp("SecondApp");
        var inventory = new MutableInventory(app1, app2);
        var firstStarted = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedCount = 0;

        var executor = new AsyncScriptedExecutor(async (plan, ct) =>
        {
            if (Interlocked.Increment(ref startedCount) == 1)
            {
                firstStarted.TrySetResult(plan.Program.Name);
                await releaseFirst.Task;
                inventory.Remove(plan.Program);
                return new UninstallExecutionResult { Program = plan.Program, Outcome = UninstallOutcome.Success, ExitCode = 0 };
            }
            return new UninstallExecutionResult { Program = plan.Program, Outcome = UninstallOutcome.Success, ExitCode = 0 };
        });

        var planner = new UninstallPlanner();
        PostUninstallOfferRequest? offer = null;
        var vm = new UninstallersViewModel(inventory, planner, new UninstallBatchRunner(planner, executor, _history), new CountingAnalysis())
        {
            ConfirmHandler = _ => Task.FromResult(true),
            OfferResidueScanHandler = req => { offer = req; return Task.FromResult(false); },
        };

        await vm.LoadCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        var run = vm.UninstallSelectedCommand.ExecuteAsync(null);
        var completedApp = await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var skippedApp = completedApp == "FirstApp" ? "SecondApp" : "FirstApp";

        vm.CancelUninstallCommand.Execute(null);
        Assert.True(vm.IsStoppingAfterCurrent);
        Assert.Equal(LocalizationService.Source("Uninstaller.Progress.StoppingAfterCurrent"), vm.OperationPhaseTitle);

        releaseFirst.TrySetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        // Only the already-running app completed; the unstarted app was skipped/cancelled and never offered for residue scanning.
        Assert.NotNull(offer);
        Assert.Equal(completedApp, Assert.Single(offer!.ConfirmedPrograms).Name);
        Assert.True(offer.HasExcludedItems);
        Assert.NotNull(vm.FinalSummary);
        Assert.NotNull(vm.FinalSummary!.IssuesText);
        Assert.Contains(skippedApp, vm.FinalSummary.IssuesText!);
    });

    // ─────────────────────────────────── Interface, Localização & Histórico ───────────────────────────────────

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    public Task Main_page_removes_leftover_buttons_and_permanent_log_and_uses_horizontal_progress(
        string language, AppTheme theme) => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply(language);
        ThemeResources.Install(Application.Current.Resources, theme);
        var main = StartupPresentationTests.CreateFixtureMain();
        var window = new MainWindow(main) { Width = 1060, Height = 620 };
        PostRc22Etapa1.Hide(window);
        try
        {
            window.Show();
            main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.Uninstallers)).IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();

            var page = Assert.Single(StartupPresentationTests.Descendants<UninstallersPage>(window));
            // Permanent technical log panel is gone from the page.
            Assert.Null(page.FindName("LogScroll"));

            // Neither residue button exists on the main page.
            var buttons = StartupPresentationTests.Descendants<Button>(page).ToArray();
            var manualLabel = LocalizationService.Current["Uninstaller.ManualResidueScan"];
            var scanLabel = LocalizationService.Current["UI.ScanForLeftovers"];
            Assert.DoesNotContain(buttons, b => TextInside(b).Contains(manualLabel, StringComparison.Ordinal));
            Assert.DoesNotContain(buttons, b => TextInside(b).Contains(scanLabel, StringComparison.Ordinal));

            // Horizontal progress bar uses MarqueeProgressBar style (no three-dot default template).
            var progress = Assert.IsType<ProgressBar>(page.FindName("UninstallProgressBar"));
            Assert.Same(Application.Current.FindResource("MarqueeProgressBar"), progress.Style);

            // Dismissing summary & navigating to History works cleanly.
            var historyOpened = false;
            main.Uninstallers.OpenHistoryRequested = () => historyOpened = true;
            main.Uninstallers.OpenHistoryCommand.Execute(null);
            Assert.True(historyOpened);
        }
        finally
        {
            window.Close();
            LocalizationService.Current.Apply(LocalizationService.Portuguese);
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
    });

    [Fact]
    public Task History_page_exposes_contextual_residue_recovery_only_for_uninstall_records() => WpfTestThread.Run(async () =>
    {
        var history = new QueryableHistoryService();
        await history.AddAsync(new HistoryRecord
        {
            Timestamp = DateTimeOffset.Now,
            Type = HistoryType.Uninstall,
            Target = "Foxit PDF Editor",
            Details = "MSI · HKLM",
            Status = HistoryStatus.Success,
            Message = "Concluído.",
        });
        await history.AddAsync(new HistoryRecord
        {
            Timestamp = DateTimeOffset.Now,
            Type = HistoryType.Update,
            Target = "Some Updated App",
            Details = "WinGet",
            Status = HistoryStatus.Success,
            Message = "Atualizado.",
        });

        var vm = new HistoryViewModel(history);
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.False(vm.CanRecoverResidues);

        var updateRecord = vm.Records.Single(r => r.Type == HistoryType.Update);
        vm.SelectedRecord = updateRecord;
        Assert.True(vm.HasSelectedRecord);
        Assert.False(vm.CanRecoverResidues);

        var uninstallRecord = vm.Records.Single(r => r.Type == HistoryType.Uninstall);
        vm.SelectedRecord = uninstallRecord;
        Assert.True(vm.CanRecoverResidues);

        string? recoveredTarget = null;
        vm.RecoverResiduesRequested = (_, target) => { recoveredTarget = target; return Task.CompletedTask; };
        var page = new HistoryPage { DataContext = vm };
        var host = new Window { Content = page, Width = 960, Height = 580, ShowInTaskbar = false };
        PostRc22Etapa1.Hide(host);
        try
        {
            host.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            host.UpdateLayout();
            var button = Assert.IsType<Button>(page.FindName("RecoverResiduesButton"));
            Assert.Equal(Visibility.Visible, button.Visibility);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal("Foxit PDF Editor", recoveredTarget);
        }
        finally
        {
            host.Close();
        }
    });

    private static string TextInside(DependencyObject root)
    {
        var texts = new List<string>();
        if (root is ContentControl cc && cc.Content is string s) texts.Add(s);
        foreach (var tb in StartupPresentationTests.Descendants<TextBlock>(root))
            if (!string.IsNullOrEmpty(tb.Text)) texts.Add(tb.Text);
        return string.Join(" ", texts);
    }

    public void Dispose() => _paths.Dispose();

    // ─────────────────────────────────── Fakes ───────────────────────────────────

    private sealed class QueryableHistoryService : IHistoryService
    {
        private readonly List<HistoryRecord> _records = [];
        public Task AddAsync(HistoryRecord record) { _records.Add(record); return Task.CompletedTask; }
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) => Task.FromResult<IReadOnlyList<HistoryRecord>>(_records.ToArray());
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) => Task.FromResult<IReadOnlyList<HistoryRecord>>(_records.Take(count).ToArray());
        public Task<int> ClearAsync() { var n = _records.Count; _records.Clear(); return Task.FromResult(n); }
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => Task.FromResult(0);
    }

    private sealed class MutableInventory(params InstalledProgram[] initial) : IProgramInventoryService
    {
        private readonly List<InstalledProgram> _programs = [.. initial];
        public void Add(InstalledProgram p) => _programs.Add(p);
        public void Remove(InstalledProgram p) => _programs.Remove(p);
        public bool Contains(InstalledProgram p) => _programs.Contains(p);
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>(_programs.ToArray());
    }

    private sealed class ScriptedExecutor(MutableInventory inventory, Func<InstalledProgram, UninstallOutcome> decide, bool removeFromInventory = true)
        : IUninstallExecutor
    {
        public Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? onOutputLine, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = decide(plan.Program);
            if (removeFromInventory && outcome is UninstallOutcome.Success or UninstallOutcome.SuccessRebootRequired)
                inventory.Remove(plan.Program);
            return Task.FromResult(new UninstallExecutionResult
            {
                Program = plan.Program,
                Outcome = outcome,
                ExitCode = outcome == UninstallOutcome.Success ? 0 : outcome == UninstallOutcome.SuccessRebootRequired ? 3010 : 1603,
                Message = outcome.ToString(),
            });
        }
    }

    private sealed class AsyncScriptedExecutor(Func<UninstallPlan, CancellationToken, Task<UninstallExecutionResult>> run) : IUninstallExecutor
    {
        public Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? onOutputLine, CancellationToken cancellationToken) =>
            run(plan, cancellationToken);
    }

    private sealed class CountingAnalysis : IResidueAnalysisService, IPostUninstallResidues
    {
        public int ScanCalls { get; private set; }
        public Func<PostUninstallTarget, PostUninstallReview>? Factory { get; init; }
        public Func<PostUninstallTarget, CancellationToken, Task<PostUninstallReview>>? AsyncFactory { get; init; }

        public Task<IReadOnlyList<PostUninstallTarget>> CaptureAsync(IReadOnlyList<InstalledProgram> programs, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PostUninstallTarget>>(programs.Select(p => new PostUninstallTarget(p)).ToArray());

        public async Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory, CancellationToken token)
        {
            ScanCalls++;
            if (AsyncFactory is not null) return await AsyncFactory(target, token);
            return Factory is not null ? Factory(target) : new PostUninstallReview(target, []);
        }

        public Task<ResidueScanResult> DetectAsync(InstalledProgram program, IReadOnlyList<InstalledProgram> allPrograms, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResidueScanResult { Program = program, Items = [] });

        public Task<ResidueScanReport> AnalyzeAsync(InstalledProgram program, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResidueScanReport { Program = program });
    }

    private sealed class DelegatingAnalysis(PostUninstallResidues inner) : IResidueAnalysisService, IPostUninstallResidues
    {
        public Task<IReadOnlyList<PostUninstallTarget>> CaptureAsync(IReadOnlyList<InstalledProgram> programs, CancellationToken token) =>
            inner.CaptureAsync(programs, token);
        public Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory, CancellationToken token) =>
            inner.ScanAsync(target, inventory, token);
        public Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory,
            Action<ResidueScanProgress>? onProgress, CancellationToken token) =>
            inner.ScanAsync(target, inventory, onProgress, token);
        public Task<ResidueScanResult> DetectAsync(InstalledProgram program, IReadOnlyList<InstalledProgram> allPrograms, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResidueScanResult { Program = program, Items = [] });
        public Task<ResidueScanReport> AnalyzeAsync(InstalledProgram program, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResidueScanReport { Program = program });
    }
}
