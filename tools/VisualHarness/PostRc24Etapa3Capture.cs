using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigurePostRc24Etapa3(IServiceCollection services)
    {
        services.AddSingleton<Etapa3CaptureFixture>();
        services.AddSingleton<IProgramInventoryService>(sp => sp.GetRequiredService<Etapa3CaptureFixture>());
        services.AddSingleton<IResidueAnalysisService>(sp => sp.GetRequiredService<Etapa3CaptureFixture>());
        services.AddSingleton<IUninstallExecutor>(sp => sp.GetRequiredService<Etapa3CaptureFixture>());
        services.AddSingleton<IResidueQuarantineService>(sp => sp.GetRequiredService<Etapa3CaptureFixture>().Quarantine);
    }

    private static async Task CapturePostRc24Etapa3Async(MainWindow shell, MainViewModel vm, string directory, string tag, double scale)
    {
        var fixture = App.Services.GetRequiredService<Etapa3CaptureFixture>();
        var tools = vm.Uninstallers;
        var root = (FrameworkElement)shell.Content;

        async Task Navigate(ViewModelBase target)
        {
            vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, target)).IsSelected = true;
            await Settle(220);
        }

        async Task Snap(FrameworkElement surface, string name, FrameworkElement? bringIntoView = null)
        {
            bringIntoView?.BringIntoView();
            await Settle(180);
            surface.UpdateLayout();
            Shot(surface, Path.Combine(directory, $"{tag}-{name}.png"), scale);
        }

        await Navigate(tools);
        if (tools.LoadCommand.ExecutionTask is { } loading) await loading;
        var page = Descendant<UninstallersPage>(shell);

        // 01: Main page with app selected (no leftover buttons, no permanent log).
        tools.SelectedRow = tools.Catalog.First(r => r.Name == fixture.Foxit.Name);
        await Snap(root, "01-pagina-principal");

        // 02: Uninstall in progress (horizontal MarqueeProgressBar, real stage, elapsed time).
        tools.ConfirmHandler = _ => Task.FromResult(true);
        fixture.HoldUninstall = true;
        fixture.HoldAnalysis = true;
        tools.Catalog.Single(r => r.Program == fixture.Foxit).IsSelected = true;

        var offerSnap = Task.CompletedTask;
        var analysisSnap = Task.CompletedTask;
        var reviewSnap = Task.CompletedTask;

        tools.OfferResidueScanHandler = async request =>
        {
            var dialog = new PostUninstallOfferDialog(request) { Owner = shell };
            if (shell.ActualHeight > 0) dialog.MaxHeight = Math.Min(dialog.MaxHeight, shell.ActualHeight);
            if (shell.ActualWidth > 0) dialog.Width = Math.Min(dialog.Width, shell.ActualWidth);
            offerSnap = Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                await Settle(180);
                await Snap((FrameworkElement)dialog.Content, "03-oferta-individual");
                var scanBtn = (Button)dialog.FindName("ScanButton");
                scanBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }, DispatcherPriority.ApplicationIdle).Task.Unwrap();
            var accepted = dialog.ShowDialog() == true;
            await offerSnap;
            return accepted;
        };

        tools.ShowPostUninstallBatchReview = reviews =>
        {
            var reviewWindow = new ResidueScanWindow(CreateBatchModel(reviews, fixture, tools)) { Owner = shell };
            reviewWindow.MaxWidth = reviewWindow.Width = Math.Min(reviewWindow.MaxWidth, shell.ActualWidth);
            reviewWindow.MinHeight = Math.Min(reviewWindow.MinHeight, shell.ActualHeight);
            reviewWindow.MaxHeight = reviewWindow.Height = Math.Min(reviewWindow.MaxHeight, shell.ActualHeight);
            var reviewVm = (ResidueScanViewModel)reviewWindow.DataContext;
            reviewVm.ConfirmHandler = _ => Task.FromResult(true);

            reviewSnap = Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                await Settle(240);
                await Snap((FrameworkElement)reviewWindow.Content, "05-revisao-candidatos");
                // Select 1 eligible item and run controlled quarantine cleanup.
                var eligible = reviewVm.Rows.First(r => r.CanSelect);
                eligible.IsSelected = true;
                await reviewVm.CleanupSelectedCommand.ExecuteAsync(null);
                await Settle(150);
                reviewWindow.Close();
            }, DispatcherPriority.ApplicationIdle).Task.Unwrap();

            reviewWindow.ShowDialog();
            var outcome = reviewVm.GetSessionOutcome();
            if (outcome.RemovedCount != 1)
                throw new InvalidOperationException($"Expected 1 removed in controlled cleanup, got {outcome.RemovedCount}. Status={reviewVm.StatusText}");
            return outcome;
        };

        var run = tools.UninstallSelectedCommand.ExecuteAsync(null);
        await fixture.UninstallStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Settle(220);
        await Snap(root, "02-desinstalando", (FrameworkElement)page.FindName("OperationProgressPanel"));
        fixture.ReleaseUninstall.TrySetResult();

        await fixture.AnalysisStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Settle(220);
        await Snap(root, "04-analise-residuos", (FrameworkElement)page.FindName("OperationProgressPanel"));
        fixture.ReleaseAnalysis.TrySetResult();

        await run;
        await reviewSnap;
        await Snap(root, "07-pos-remocao", (FrameworkElement)page.FindName("PostUninstallSummaryPanel"));

        // 06: Result when no eligible residues found (uninstall success clearly separated).
        fixture.ResetSingle(reportCandidates: false);
        await tools.RefreshCommand.ExecuteAsync(null);
        tools.OfferResidueScanHandler = _ => Task.FromResult(true);
        tools.Catalog.Single(r => r.Program == fixture.Foxit).IsSelected = true;
        await tools.UninstallSelectedCommand.ExecuteAsync(null);
        await Snap(root, "06-sem-residuos", (FrameworkElement)page.FindName("PostUninstallSummaryPanel"));

        // 08 & 09: Consolidated batch offer + mixed batch final summary.
        fixture.ResetBatch();
        await tools.RefreshCommand.ExecuteAsync(null);
        tools.AllSelected = true;
        tools.OfferResidueScanHandler = async request =>
        {
            var dialog = new PostUninstallOfferDialog(request) { Owner = shell };
            if (shell.ActualHeight > 0) dialog.MaxHeight = Math.Min(dialog.MaxHeight, shell.ActualHeight);
            if (shell.ActualWidth > 0) dialog.Width = Math.Min(dialog.Width, shell.ActualWidth);
            var snapTask = Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                await Settle(180);
                await Snap((FrameworkElement)dialog.Content, "08-oferta-lote");
                var finishBtn = (Button)dialog.FindName("FinishButton");
                finishBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }, DispatcherPriority.ApplicationIdle).Task.Unwrap();
            var accepted = dialog.ShowDialog() == true;
            await snapTask;
            return accepted;
        };
        await tools.UninstallSelectedCommand.ExecuteAsync(null);
        await Snap(root, "09-resultado-lote", (FrameworkElement)page.FindName("PostUninstallSummaryPanel"));

        // 10: History page showing details and contextual residue recovery for uninstall record.
        await Navigate(vm.History);
        await vm.History.ReloadCommand.ExecuteAsync(null);
        vm.History.SelectedRecord = vm.History.Records.FirstOrDefault(r => r.Type == HistoryType.Uninstall);
        await Snap(root, "10-historico-recuperacao");
    }

    private static ResidueScanViewModel CreateBatchModel(IReadOnlyList<PostUninstallReview> reviews,
        Etapa3CaptureFixture fixture, UninstallersViewModel tools)
    {
        var model = new ResidueScanViewModel(
            reviews[0].Target.Program,
            [],
            App.Services.GetRequiredService<IResidueAnalysisService>(),
            App.Services.GetRequiredService<ResidueCleanupPlanner>(),
            App.Services.GetRequiredService<ResidueCleanupExecutor>(),
            fixture.Quarantine,
            pathRules: App.Services.GetRequiredService<ResiduePathRules>(),
            recycleRemover: App.Services.GetRequiredService<IResidueRecycleRemover>());
        var store = App.Services.GetRequiredService<WinGetInterruptionStore>();
        bool Reserve(PackageChangeKind kind, string name, out PackageChangeReservation? reservation)
        {
            try { reservation = new PackageChangeReservation(store.BeginExternal(kind, name), () => { }); return true; }
            catch (IOException) { reservation = null; return false; }
        }
        model.InitializePostUninstallBatchReview(reviews, (t, ct) => tools.RevalidatePostUninstallAsync(t, ct), Reserve);
        return model;
    }

    private sealed class Etapa3CaptureFixture : IProgramInventoryService, IUninstallExecutor, IResidueAnalysisService, IPostUninstallResidues
    {
        private readonly string _dataDir;
        private readonly string _eligibleFolder;
        private readonly string _eligibleFile;
        private readonly string _protectedFolder;
        private readonly List<InstalledProgram> _installed = [];

        public InstalledProgram Foxit { get; }
        public InstalledProgram NotePad { get; }
        public InstalledProgram BrokenApp { get; }
        public InMemoryCaptureQuarantine Quarantine { get; } = new();

        public bool HoldUninstall { get; set; }
        public bool HoldAnalysis { get; set; }
        public bool ReportCandidates { get; set; } = true;
        public TaskCompletionSource UninstallStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseUninstall { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AnalysisStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseAnalysis { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Etapa3CaptureFixture()
        {
            _dataDir = Path.Combine(Args["out"], "etapa3-fixture");
            _eligibleFolder = Directory.CreateDirectory(Path.Combine(_dataDir, "Foxit PDF Editor")).FullName;
            _eligibleFile = Path.Combine(_dataDir, "FoxitPDFEditor.exe");
            File.WriteAllText(_eligibleFile, "Synthetic fixture data");
            _protectedFolder = Path.Combine(_dataDir, "ProgramData-Foxit");

            Foxit = MakeProgram("Foxit PDF Editor", "2025.1.0", "Foxit Software Inc.", _eligibleFolder);
            NotePad = MakeProgram("Studio Notes", "3.4.0", "Northwind Tools", Path.Combine(_dataDir, "Studio Notes"));
            BrokenApp = MakeProgram("Legacy Codec Pack", "1.0.2", "Legacy Media", Path.Combine(_dataDir, "Legacy Codec"));
            _installed.AddRange([Foxit, NotePad]);
        }

        public void ResetSingle(bool reportCandidates)
        {
            ReportCandidates = reportCandidates;
            HoldUninstall = false;
            HoldAnalysis = false;
            _installed.Clear();
            _installed.AddRange([Foxit, NotePad]);
        }

        public void ResetBatch()
        {
            ReportCandidates = false;
            HoldUninstall = false;
            HoldAnalysis = false;
            _installed.Clear();
            _installed.AddRange([Foxit, NotePad, BrokenApp]);
        }

        private static InstalledProgram MakeProgram(string name, string version, string publisher, string location) => new()
        {
            Name = name,
            DisplayVersion = version,
            Publisher = publisher,
            InstallLocation = location,
            RegistryKeyName = name,
            RegistryPath = $@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{name}",
            Origin = LocalizationService.Source("Message.Registry64Bit"),
            Kind = ProgramKind.Msi,
            Is64Bit = true,
            MsiContext = WindowsMsiInventory.UnmanagedUser,
            MsiProductCode = Guid.NewGuid(),
        };

        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>(_installed.ToArray());

        public async Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? onOutputLine, CancellationToken cancellationToken)
        {
            if (HoldUninstall)
            {
                UninstallStarted.TrySetResult();
                await ReleaseUninstall.Task.WaitAsync(cancellationToken);
                HoldUninstall = false;
            }
            if (ReferenceEquals(plan.Program, BrokenApp))
            {
                return new UninstallExecutionResult
                {
                    Program = plan.Program,
                    Outcome = UninstallOutcome.Failure,
                    ExitCode = 1603,
                    Message = LocalizationService.Source("Message.TheUninstallerReturnedCode0", 1603),
                };
            }
            _installed.Remove(plan.Program);
            return new UninstallExecutionResult
            {
                Program = plan.Program,
                Outcome = UninstallOutcome.Success,
                ExitCode = 0,
                Message = LocalizationService.Source("Message.Complete"),
            };
        }

        public Task<IReadOnlyList<PostUninstallTarget>> CaptureAsync(IReadOnlyList<InstalledProgram> programs, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PostUninstallTarget>>(programs.Select(p => new PostUninstallTarget(p, p.InstallLocation)).ToArray());

        public Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory, CancellationToken token) =>
            ScanAsync(target, inventory, null, token);

        public async Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory,
            Action<ResidueScanProgress>? onProgress, CancellationToken token)
        {
            onProgress?.Invoke(new ResidueScanProgress(target.Program.Name, ResidueScanPhase.Files, target.Location));
            if (HoldAnalysis)
            {
                AnalysisStarted.TrySetResult();
                await ReleaseAnalysis.Task.WaitAsync(token);
                HoldAnalysis = false;
            }

            if (!ReportCandidates)
                return new PostUninstallReview(target, []);

            var items = new List<ResidueItem>();
            if (Directory.Exists(_eligibleFolder) && !Quarantine.Moved.Contains(_eligibleFolder))
            {
                items.Add(new ResidueItem
                {
                    Id = Guid.NewGuid(),
                    Category = ResidueCategory.Folder,
                    Location = _eligibleFolder,
                    Fingerprint = "fp-folder",
                    Confidence = ResidueConfidence.High,
                    Justifications = [LocalizationService.Source("Uninstaller.Residue.EmptyInstallFolder")],
                });
            }
            if (File.Exists(_eligibleFile) && !Quarantine.Moved.Contains(_eligibleFile))
            {
                items.Add(new ResidueItem
                {
                    Id = Guid.NewGuid(),
                    Category = ResidueCategory.File,
                    Location = _eligibleFile,
                    Fingerprint = "fp-file",
                    SizeBytes = 24_576,
                    Confidence = ResidueConfidence.High,
                    Justifications = [LocalizationService.Source("Uninstaller.Residue.RegisteredExecutable")],
                });
            }

            var nonEligible = new List<ResidueItem>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    Category = ResidueCategory.Folder,
                    Location = _protectedFolder,
                    Confidence = ResidueConfidence.Protected,
                    Justifications = [LocalizationService.Source("Uninstaller.Residue.ProtectedLocation")],
                },
                new()
                {
                    Id = Guid.NewGuid(),
                    Category = ResidueCategory.RegistryKey,
                    Location = @"HKEY_CURRENT_USER\SOFTWARE\Foxit Software",
                    Is64BitView = true,
                    Confidence = ResidueConfidence.Low,
                    Justifications = [LocalizationService.Source("Uninstaller.Residue.RegistryNotEligible")],
                },
            };

            return new PostUninstallReview(target, items) { NonEligibleItems = nonEligible };
        }

        public Task<ResidueScanResult> DetectAsync(InstalledProgram program, IReadOnlyList<InstalledProgram> allPrograms, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResidueScanResult { Program = program });

        public Task<ResidueScanReport> AnalyzeAsync(InstalledProgram program, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResidueScanReport { Program = program });
    }

    private sealed class InMemoryCaptureQuarantine : IResidueQuarantineService
    {
        public HashSet<string> Moved { get; } = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<QuarantineEntry> _entries = [];

        public string? DescribeUnsupportedItem(ResidueItem item) => null;
        public string? AlternateStorage(ResidueItem item) => null;
        public QuarantineEntry MoveToQuarantine(string path, ResidueCategory category, string programName, CancellationToken ct, string? expectedFingerprint = null)
        {
            Moved.Add(path);
            var entry = new QuarantineEntry
            {
                Id = Guid.NewGuid(),
                Timestamp = DateTimeOffset.Now,
                ProgramName = programName,
                Category = category,
                OriginalPath = path,
                QuarantinedPath = Path.Combine(@"D:\Quarantine", Guid.NewGuid().ToString("N")),
                Fingerprint = expectedFingerprint ?? "fp",
            };
            _entries.Add(entry);
            return entry;
        }
        public QuarantineEntry ExportRegistryKey(ResidueRegistryHive hive, string subKeyPath, bool is64BitView, string originalPath, string programName, CancellationToken ct, string? expectedFingerprint = null) =>
            throw new NotSupportedException();
        public IReadOnlyList<QuarantineEntry> GetEntries() => _entries.ToArray();
        public QuarantineRestoreResult Restore(Guid entryId, bool overwriteConfirmed, CancellationToken ct) =>
            new(QuarantineRestoreStatus.Restored, "Restored", null);
    }
}
