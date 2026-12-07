using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureRc20Uninstaller(IServiceCollection services)
    {
        services.AddSingleton<UninstallerCaptureFixture>();
        services.AddSingleton<IProgramInventoryService>(sp => sp.GetRequiredService<UninstallerCaptureFixture>());
        services.AddSingleton<IResidueAnalysisService>(sp => sp.GetRequiredService<UninstallerCaptureFixture>());
        services.AddSingleton<IUninstallExecutor>(sp => sp.GetRequiredService<UninstallerCaptureFixture>());
        services.AddSingleton(sp =>
        {
            var state = new FunctionalStateStore(Path.Combine(Args["out"], "unused-privacy-backups"));
            var platform = sp.GetRequiredService<UninstallerCaptureFixture>();
            return new PrivacyViewModel(new PrivacyService(platform, state, state),
                _ => Task.FromResult<IReadOnlyList<ProtectionReading>>([]), services: new PrivacyServiceInventory(platform));
        });
    }

    private static async Task CaptureRc20UninstallerAsync(MainWindow shell, MainViewModel vm, string directory, string tag, double scale)
    {
        var fixture = App.Services.GetRequiredService<UninstallerCaptureFixture>();
        var tools = vm.Uninstallers;
        var loc = LocalizationService.Current;
        var log = new List<string> { $"{loc.CultureName} / {shell.Width}x{shell.Height} DIPs / simulated uninstall and services" };

        async Task Navigate(ViewModelBase page)
        {
            vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
            await Settle(230);
        }

        async Task Snap(FrameworkElement surface, string name, FrameworkElement? bringIntoView = null)
        {
            bringIntoView?.BringIntoView();
            await Settle(160);
            surface.UpdateLayout();
            Shot(surface, Path.Combine(directory, $"{tag}-{name}.png"), scale);
            log.Add($"{name} / {surface.ActualWidth:F0}x{surface.ActualHeight:F0}");
        }

        await Navigate(tools);
        if (tools.LoadCommand.ExecutionTask is { } loading) await loading;
        var page = Descendant<UninstallersPage>(shell);
        var root = (FrameworkElement)shell.Content;
        var toolbar = Descendants<Button>(page).Single(button => Equals(button.Content, loc["Optional.Open"]));
        if (!toolbar.IsVisible || !toolbar.Focusable || toolbar.ActualWidth <= 0 ||
            Descendants<Button>(page).Any(button => Equals(button.Content, "OneDrive")) ||
            !tools.Catalog.Any(row => row.Name == "Microsoft OneDrive"))
            throw new InvalidOperationException("Unexpected Windows Apps or OneDrive presentation.");
        await Snap(root, "01-desinstalador");

        var shortPlan = new UninstallPlanner().CreatePlan(fixture.Product, silentPreferred: false);
        var longProduct = new InstalledProgram
        {
            Name = "Suite de análise e organização de arquivos para estações de trabalho com múltiplos volumes e configurações de equipe",
            DisplayVersion = "2026.12.4", Publisher = "Studio North",
        };
        await Confirmation(shortPlan, "02-confirmacao", expand: true);
        await Confirmation(new UninstallPlan
        {
            Program = longProduct, Method = UninstallMethod.Executable, ExecutablePath = @"C:\Studio North\remove.exe",
            Arguments = "/uninstall /interactive",
        }, "04-nome-longo", expand: false);

        tools.ConfirmHandler = _ => Task.FromResult(true);
        fixture.BlockAnalysis = true;
        tools.Catalog.Single(row => row.Program == fixture.Product).IsSelected = true;
        var running = tools.UninstallSelectedCommand.ExecuteAsync(null);
        try
        {
            await fixture.Analyzing.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var cancel = Descendants<Button>(page).Single(button => ReferenceEquals(button.Command, tools.CancelUninstallCommand));
            if (!cancel.IsEnabled || !Equals(cancel.Content, loc["Message.CancelScan"]))
                throw new InvalidOperationException("Residue analysis should be cancellable.");
            await Snap(root, "05-analise-em-andamento", cancel);
        }
        finally
        {
            fixture.ReleaseAnalysis.TrySetResult();
            await running;
        }

        var reviewButton = Descendants<Button>(page).Single(button => Equals(button.Content, loc["Uninstaller.Residue.Review"]));
        if (!reviewButton.IsEnabled || !reviewButton.Focusable ||
            !Equals(reviewButton.ToolTip, loc["Uninstaller.Residue.ReviewTip"]) || reviewButton.Cursor != Cursors.Hand)
            throw new InvalidOperationException("Review action has no keyboard or tooltip affordance.");
        await Snap(root, "06-residuos-encontrados", reviewButton);
        var reviewCapture = Application.Current.Dispatcher.InvokeAsync(async () =>
        {
            await Settle(220);
            var review = Application.Current.Windows.OfType<ResidueScanWindow>().Single();
            var model = (ResidueScanViewModel)review.DataContext;
            try
            {
                if (model.Rows.Count != 1 || model.SelectedCount != 0 || !Directory.Exists(model.Rows[0].Item.Location))
                    throw new InvalidOperationException("Review must open with existing, unselected items.");
                await Snap((FrameworkElement)review.Content, "07-revisao");
            }
            finally { review.Close(); }
        }, DispatcherPriority.ApplicationIdle).Task.Unwrap();
        await tools.ReviewPostUninstallResiduesCommand.ExecuteAsync(tools.PostUninstallResults.Single());
        await reviewCapture;

        await RunResult("08-sem-residuos", null);
        await RunResult("09-analise-incompleta", "Uninstaller.Residue.ReadError");
        fixture.Installed = true;
        fixture.Failure = true;
        await tools.RefreshCommand.ExecuteAsync(null);
        tools.Catalog.Single(row => row.Program == fixture.Product).IsSelected = true;
        await tools.UninstallSelectedCommand.ExecuteAsync(null);
        await Settle(170);
        var logPanel = (ScrollViewer)page.FindName("LogScroll");
        _ = Descendants<TextBlock>(logPanel).Single(block => block.Text == "  Falha técnica externa  ");
        var localizedOutcome = Descendants<TextBlock>(logPanel).Single(block =>
            block.Text.StartsWith($"'{fixture.Product.Name}': {loc["Message.Failed"]}.", StringComparison.Ordinal));
        await Snap(root, "10-log", localizedOutcome);

        var privacy = vm.Privacy ?? throw new InvalidOperationException("Privacy module missing.");
        await Navigate(privacy);
        if (privacy.RefreshCommand.ExecutionTask is { } refresh) await refresh;
        privacy.Presentation.SelectedTab = 3;
        await Settle(200);
        if (privacy.ServicesRead.Count != 16 || privacy.Presentation.Services.Count != 15 ||
            privacy.Presentation.Services.Any(service => service.TechnicalName == "WbioSrvc"))
            throw new InvalidOperationException("The presentation must hide WbioSrvc while keeping inventory intact.");
        await Snap(root, "11-servicos");
        File.WriteAllLines(Path.Combine(directory, $"{tag}-validacao.log"), log);

        async Task RunResult(string name, string? limitation)
        {
            fixture.Installed = true;
            fixture.ReportCandidates = false;
            fixture.Limitation = limitation;
            await tools.RefreshCommand.ExecuteAsync(null);
            tools.Catalog.Single(row => row.Program == fixture.Product).IsSelected = true;
            await tools.UninstallSelectedCommand.ExecuteAsync(null);
            await Settle(150);
            var result = tools.PostUninstallResults.Single();
            if (result.CanReview || result.Review.Limitation != limitation)
                throw new InvalidOperationException("Ineligible or inconclusive scan exposed its review action.");
            var status = Descendants<TextBlock>(page).First(block => ReferenceEquals(block.DataContext, result));
            var expected = limitation is null ? loc.Format("Uninstaller.Residue.None", fixture.Product.Name)
                : loc.Format("Uninstaller.Residue.Incomplete", fixture.Product.Name, loc[limitation]);
            if (status.Text != expected) throw new InvalidOperationException("The residue status was partially localized.");
            await Snap(root, name, status);
        }

        async Task Confirmation(UninstallPlan plan, string name, bool expand)
        {
            var request = new UninstallConfirmationRequest
            {
                Title = UninstallConfirmationRequest.DescribeTitle([plan]), Description = "",
                Effects = LocalizationService.Source("Uninstaller.Confirm.OfficialEffects"),
                Warnings = plan.Method == UninstallMethod.Msi
                    ? [.. plan.Warnings, LocalizationService.Source("Message.Uninstaller.UacWarning")] : plan.Warnings,
                Programs = [plan.Program],
                Plans = [plan], ItemCount = 1,
            };
            var dialog = new UninstallConfirmDialog(request) { Owner = shell, MaxHeight = shell.ActualHeight };
            dialog.Show();
            try
            {
                await Settle(160);
                var details = (Expander)dialog.FindName("TechnicalDetails");
                var viewport = (ScrollViewer)dialog.FindName("ConfirmationViewport");
                var cancel = (Button)dialog.FindName("CancelButton");
                var confirm = (Button)dialog.FindName("ConfirmButton");
                var title = Descendants<TextBlock>(dialog).First(block => block.Text == loc.Format("Message.Uninstall0",
                    UninstallConfirmationRequest.DisplayName(plan.Program)));
                if (details.IsExpanded || !cancel.IsDefault || !cancel.IsCancel || !confirm.Focusable ||
                    title.TextWrapping != TextWrapping.Wrap || title.ActualWidth > viewport.ActualWidth)
                    throw new InvalidOperationException("Confirmation layout or keyboard defaults are invalid.");
                var minContrast = BrushColors(title.Foreground).Min(fg =>
                    BrushColors(dialog.Background).Min(bg => Contrast(bg, fg)));
                if (minContrast < 4.5) throw new InvalidOperationException($"Confirmation contrast {minContrast:F2}:1");
                log.Add($"{name} title contrast {minContrast:F2}:1");
                await Snap((FrameworkElement)dialog.Content, name);
                if (!expand) return;
                var peer = (IExpandCollapseProvider)new ExpanderAutomationPeer(details).GetPattern(PatternInterface.ExpandCollapse);
                peer.Expand();
                await Snap((FrameworkElement)dialog.Content, "03-detalhes-tecnicos", details);
                viewport.ScrollToBottom();
                await Settle(130);
                if (!details.IsExpanded || (shell.Height <= 420 && viewport.VerticalOffset <= 0))
                    throw new InvalidOperationException("Technical details were not reachable by scrolling.");
                await Snap((FrameworkElement)dialog.Content, "03b-detalhes-rolagem");
                peer.Collapse();
                if (details.IsExpanded) throw new InvalidOperationException("Technical details did not collapse.");
            }
            finally { dialog.Close(); }
        }
    }

    private sealed class UninstallerCaptureFixture : IProgramInventoryService, IUninstallExecutor, IResidueAnalysisService,
        IPostUninstallResidues, IServiceInventoryPlatform, IPrivacyPlatform
    {
        public InstalledProgram Product { get; } = new()
        {
            Name = "WinDirStat", DisplayVersion = "2.9.3", Publisher = "WinDirStat Team",
            RegistryKeyName = "{60B7F0D6-678C-4A26-97C2-95B4CE30A4D2}",
            RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{60B7F0D6-678C-4A26-97C2-95B4CE30A4D2}",
            InstallLocation = @"C:\Program Files\WinDirStat", InstallSource = @"C:\Installers\WinDirStat",
            Is64Bit = true, Origin = LocalizationService.Source("Message.Registry64Bit"), Kind = ProgramKind.Msi,
            MsiContext = WindowsMsiInventory.Machine, MsiProductCode = new("60B7F0D6-678C-4A26-97C2-95B4CE30A4D2"),
        };
        private readonly InstalledProgram _oneDrive = new() { Name = "Microsoft OneDrive", Publisher = "Microsoft Corporation" };
        private readonly string _folder = Directory.CreateDirectory(Path.Combine(Args["out"], "fixture-data", "WinDirStat")).FullName;
        public bool Failure { get; set; }
        public bool Installed { get; set; } = true;
        public bool ReportCandidates { get; set; } = true;
        public bool BlockAnalysis { get; set; }
        public string? Limitation { get; set; }
        public TaskCompletionSource Analyzing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseAnalysis { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>(Installed ? [Product, _oneDrive] : [_oneDrive]);

        public Task<UninstallExecutionResult> ExecuteAsync(UninstallPlan plan, Action<string>? output, CancellationToken token)
        {
            if (Failure) output?.Invoke("  Falha técnica externa  ");
            else Installed = false;
            return Task.FromResult(new UninstallExecutionResult
            {
                Program = plan.Program, Outcome = Failure ? UninstallOutcome.Failure : UninstallOutcome.Success,
                Message = LocalizationService.Source(Failure ? "Message.Failed" : "Message.Success"),
            });
        }
        public Task<IReadOnlyList<PostUninstallTarget>> CaptureAsync(IReadOnlyList<InstalledProgram> programs, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PostUninstallTarget>>(programs.Select(program => new PostUninstallTarget(program)).ToArray());
        public async Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory, CancellationToken token)
        {
            if (BlockAnalysis)
            {
                Analyzing.TrySetResult();
                await ReleaseAnalysis.Task.WaitAsync(token);
                BlockAnalysis = false;
            }
            return new(target, ReportCandidates ?
                [new ResidueItem
                {
                    Id = Guid.NewGuid(), Location = _folder, Fingerprint = "fixture-only",
                    Category = ResidueCategory.Folder, Confidence = ResidueConfidence.High,
                    Justifications = [LocalizationService.Source("Uninstaller.Residue.EmptyInstallFolder")],
                }] : [], Limitation);
        }
        public Task<ResidueScanResult> DetectAsync(InstalledProgram program, IReadOnlyList<InstalledProgram> allPrograms,
            CancellationToken cancellationToken = default) => Task.FromResult(new ResidueScanResult { Program = program });
        public Task<ResidueScanReport> AnalyzeAsync(InstalledProgram program, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResidueScanReport { Program = program });

        public ServiceReading Read(string name) => new(name, name is "DiagTrack" or "Spooler" or "WSearch" or "WbioSrvc"
            ? ServiceRunState.Running : ServiceRunState.Stopped,
            Args.ContainsKey("rc22-etapa19c") && name == "DiagTrack" ? ServiceStartMode.AutomaticDelayed : ServiceStartMode.Manual);
        bool IPrivacyPlatform.CanWrite(PrivacyOption option) => false;
        int? IPrivacyPlatform.Read(PrivacyOption option) => null;
        bool IPrivacyPlatform.CompareExchange(PrivacyOption option, int? expected, int? desired) => throw new NotSupportedException();
    }
}
