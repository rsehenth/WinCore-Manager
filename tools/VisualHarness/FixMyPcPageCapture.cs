using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.FixMyPc;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.Tests;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

/// <summary>
/// --fixmypc page --out folder [--language pt-BR] [--theme Dark] [--high-contrast] [--size 1160x760] [--scale 1] [--cases welcome,working,...]
/// --cases painel,intro shows the Dashboard and the introduction. Add --readme and --rc3 for an invented computer and disks.
/// The page over the invented computer of the tests. Nothing here exists in the application.
/// </summary>
internal static partial class Program
{
    private static readonly FixMyPcBench FixBench = new();

    private static void ConfigureFixMyPcPage(IServiceCollection services)
    {
        for (var i = 0; i < 2; i++) FixBench.StartupItems[i] = FixBench.StartupItems[i] with { DisplayName = i == 0 ? "Contoso Cloud" : "Fabrikam Chat" };
        services.AddSingleton(sp => sp.GetRequiredService<MainViewModel>().Attach(FixBench.Engine));
        // No capture can reach the power functions of this computer, close a program or change a file outside the folder of the bench.
        services.AddSingleton(sp => new ToolsViewModel(new(() => new(WinCoreManager.Services.Uninstaller.ResiduePathRules.ForEnvironment(), locks: _ => ToolLocks), sp.GetRequiredService<IHistoryService>(),
            (_, _) => Task.FromResult<WinCoreManager.Services.ProcessMonitor.ProcessOutcome?>(null)), new(ToolPower, sp.GetRequiredService<IHistoryService>())));
        WindowsEvent Event(string provider, int id, byte level, int hours, string text) => new("System", provider, id, level, DateTime.Now.AddHours(-hours), text);
        services.AddSingleton(sp => new MaintenanceViewModel(sp.GetRequiredService<MaintenanceService>(), new WindowsEventsViewModel(() => Task.FromResult(new WindowsEventsResult(
            [Event("Service Control Manager", 7031, 2, 3, "The Contoso service ended."), Event("Microsoft-Windows-Kernel-Power", 41, 1, 20, "The computer restarted."), Event("Fabrikam", 900, 3, 44, "Fabrikam notice.")],
            [], true)))));
        services.AddSingleton(sp => new FixMyPcViewModel(sp.GetRequiredService<FixMyPcEngine>, new(Path.Combine(FixBench.Files, "..", "history", "fixmypc.json"))));
    }

    private static readonly FakePower ToolPower = new() { Unsupported = WinCoreManager.Services.Tools.PowerAction.Sleep };
    private static IReadOnlyList<WinCoreManager.Services.Tools.LockingProcess> ToolLocks = [];

    /// <summary>A computer with something to say in every part of the page, with names that can be shown.</summary>
    private static FixFacts Showcase()
    {
        StartupEntry Entry(string name, StartupImpactLevel impact) => FixMyPcScenarios.Entry(name, impact: impact) with { DisplayName = name, FilePath = null };
        var computer = FixMyPcScenarios.All["protections-off"]();
        return computer with
        {
            Hardware = FixMyPcScenarios.Session(Args.GetValueOrDefault("hardware", "recurring-events")),
            Cleanup = FixMyPcScenarios.All["leftover-files"]().Cleanup,
            Startup = [Entry("Contoso Cloud", StartupImpactLevel.High), Entry("Fabrikam Chat", StartupImpactLevel.High)],
            Protections = [new("defender", ProtectionState.Enabled, ""), new("firewall-public", ProtectionState.Disabled, ""), new("uac", ProtectionState.Enabled, ""), new("memory-integrity", ProtectionState.Disabled, "")],
        };
    }

    private static async Task CaptureFixMyPcPageAsync(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        var root = (FrameworkElement)window.Content;
        var tag = Args.GetValueOrDefault("language", LocalizationService.Portuguese);
        LocalizationService.Current.Apply(tag);
        var theme = Args.GetValueOrDefault("theme", "Dark");
        ApplyTheme(theme);
        var size = Args.GetValueOrDefault("size", "1160x760").Split('x');
        (window.Width, window.Height) = (double.Parse(size[0]), double.Parse(size[1]));
        var prefix = Args.GetValueOrDefault("tag", $"{tag}-{(Args.ContainsKey("high-contrast") ? "HighContrast" : theme)}");
        var cases = Args.GetValueOrDefault("cases", "welcome,working,results,run,history").Split(',');
        var page = vm.FixMyPcPage!;
        page.Confirm = (_, _, _) => true;
        vm.Settings.Preferences!.Settings.DiagnosticsIntroShown = true;
        if (cases.Contains("painel"))
        {
            var past = App.Services.GetRequiredService<IHistoryService>();
            string[] names = ["Contoso Editor", "Fabrikam Chat", "Northwind Player", "Contoso Cloud", "Fabrikam Photos"];
            for (var i = 0; i < names.Length; i++)
                await past.AddAsync(new() { Type = WinCoreManager.Models.HistoryType.Update, Target = names[i], Status = WinCoreManager.Models.HistoryStatus.Success, Timestamp = DateTimeOffset.Now.AddHours(-i * 7) });
            async Task Dashboard(string name)
            {
                vm.NavItems[1].IsSelected = true;
                await Settle(200);
                vm.NavItems[0].IsSelected = true;
                await Settle(900);
                Descendants<FrameworkElement>(window).First(element => element.Name == "DiagnosticsCard").BringIntoView(new(0, -230, 100, 560));
                await Settle(300);
                Shot(root, Path.Combine(directory, $"{prefix}-{name}.png"), scale);
            }
            await Dashboard("painel-sem-resultado");
            FixBench.Facts = Showcase();
            FixBench.Hardware = (_, _, _) => Task.FromResult(FixBench.Facts!.Hardware!);
            await page.AnalyzeCommand.ExecuteAsync(null);
            await Dashboard("painel-com-resultado");
        }
        if (cases.Contains("intro"))
        {
            var intro = new FixMyPcIntroWindow { Owner = window };
            intro.Show();
            await Settle(500);
            Shot((FrameworkElement)intro.Content, Path.Combine(directory, $"{prefix}-modal.png"), scale);
            intro.Close();
        }
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, cases.Contains("ferramentas") ? vm.Tools : cases.Contains("central") ? vm.Essentials : page)).IsSelected = true;
        await Settle(700);
        var number = 0;
        async Task Take(string name, double scroll = 0)
        {
            await Settle(350);
            var view = Descendants<ScrollViewer>(Shown()).Where(viewer => viewer.IsVisible && viewer.ScrollableHeight > 0).MaxBy(viewer => viewer.ActualHeight);
            view?.ScrollToVerticalOffset(scroll * (view?.ScrollableHeight ?? 0));
            await Settle(200);
            Shot(root, Path.Combine(directory, $"{prefix}-{++number:00}-{name}.png"), scale);
            Audit(name);
        }
        // What a picture does not show: controls without a name, a hand over something that is not clickable, and words cut by the window.
        var audit = new List<string>();
        void Audit(string name)
        {
            foreach (var element in Descendants<FrameworkElement>(Shown()).Where(element => element.IsVisible))
            {
                if (element is Control { Focusable: true, IsEnabled: true } control and not ScrollViewer && !ReferenceEquals(control, page) &&
                    string.IsNullOrWhiteSpace(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(control)?.GetName()) && control is not UserControl)
                    audit.Add($"{name}: no name: {control.GetType().Name} {control.Name} {(control as ContentControl)?.Content}");
                if (element.ReadLocalValue(FrameworkElement.CursorProperty) != DependencyProperty.UnsetValue || element.Cursor == System.Windows.Input.Cursors.Hand)
                    if (element.Cursor == System.Windows.Input.Cursors.Hand && !Clickable(element)) audit.Add($"{name}: hand: {element.GetType().Name} {element.Name}");
                if (element is TextBlock { TextWrapping: TextWrapping.NoWrap, TextTrimming: TextTrimming.None } text && text.Text.Length > 0)
                {
                    text.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
                    text.InvalidateMeasure();
                    if (text.DesiredSize.Width - text.Margin.Left - text.Margin.Right > text.ActualWidth + 1) audit.Add($"{name}: cut: {text.Text}");
                }
            }
            File.WriteAllLines(Path.Combine(directory, $"{prefix}-audit.txt"), audit.Distinct().Prepend($"{number} screens"));
        }
        static bool Clickable(DependencyObject? element)
        {
            for (; element is not null; element = System.Windows.Media.VisualTreeHelper.GetParent(element))
                if (element is System.Windows.Controls.Primitives.ButtonBase or ComboBox or TabItem or ComboBoxItem or System.Windows.Controls.Primitives.ScrollBar) return true;
            return false;
        }

        FrameworkElement Shown() => cases.Contains("ferramentas") ? Descendant<ToolsPage>(window) : cases.Contains("central") ? root : Descendant<FixMyPcPage>(window);
        if (cases.Contains("ferramentas"))
        {
            await Take("ferramentas-visao-geral");
            var tools = vm.Tools!;
            tools.Files.Confirm = tools.Power.Confirm = (_, _, _) => true;
            tools.OpenFilesCommand.Execute(null);
            await Take("desbloquear-inicio");
            var folder = Directory.CreateDirectory(Path.Combine(FixBench.Files, "tools")).FullName;
            var file = Path.Combine(folder, "relatorio.docx");
            File.WriteAllText(file, new string('x', 48_000));
            ToolLocks = [new(new(8124, 1), "Contoso Editor", WinCoreManager.Services.Tools.LockingKind.Application), new(new(2216, 1), "Fabrikam Backup", WinCoreManager.Services.Tools.LockingKind.Service)];
            tools.Files.Path = file;
            await tools.Files.AnalyzeCommand.ExecuteAsync(null);
            await Take("desbloquear-em-uso");
            ToolLocks = [];
            await tools.Files.AnalyzeCommand.ExecuteAsync(null);
            await Take("desbloquear-livre", 1);
            tools.Files.Path = Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");
            await tools.Files.AnalyzeCommand.ExecuteAsync(null);
            await Take("desbloquear-protegido");
            tools.OpenPowerCommand.Execute(null);
            await Take("agendador");
            tools.Power.StartCommand.Execute(null);
            await Take("agendador-ativo");
            PowerWarningWindow? warning = null;
            ToolPower.Sleep(TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(12));
            await tools.Power.TickAsync();
            await Settle(500);
            warning = System.Windows.Interop.HwndSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(source => source.RootVisual).OfType<PowerWarningWindow>().Single();
            Shot((FrameworkElement)warning.Content, Path.Combine(directory, $"{prefix}-aviso.png"), scale);
            warning.Close();
            await Take("agendador-cancelado");
        }
        if (cases.Contains("central"))
        {
            await Take("central-inicio");
            vm.Essentials.AppHub!.SearchText = Args.GetValueOrDefault("search", "Antigravity");
            await vm.Essentials.AppHub.SearchTask;
            await Take("central");
        }
        if (cases.Contains("welcome")) { await Take("inicio"); page.IsComplete = true; await Take("inicio-completa", 1); page.IsQuick = true; }
        if (cases.Contains("working"))
        {
            var finish = new TaskCompletionSource();
            var read = FixBench.Hardware;
            FixBench.Hardware = async (profile, progress, token) => { progress?.Report(new(4, 9, 0.4)); await finish.Task.WaitAsync(token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); return await read(profile, progress, default); };
            var running = page.AnalyzeCommand.ExecuteAsync(null);
            await Settle(1300);
            await Take("analisando");
            page.SelectedTab = (int)FixTab.Hardware;
            await Take("analisando-outra-aba");
            page.CancelAnalysisCommand.Execute(null);
            await running;
            page.SelectedTab = (int)FixTab.Overview;
            await Take("cancelada");
            FixBench.Hardware = read;
        }
        if (cases.Contains("healthy")) { FixBench.Facts = FixMyPcScenarios.Computer() with { Startup = [] }; await page.AnalyzeCommand.ExecuteAsync(null); await Take("sem-problemas"); }
        if (cases.Contains("missing"))
        {
            FixBench.Hardware = (_, _, _) => Task.FromResult(FixMyPcScenarios.Session("missing-data"));
            await page.AnalyzeHardwareCommand.ExecuteAsync(null);
            page.SelectedTab = (int)FixTab.Hardware;
            await Take("hardware-parcial");
            page.SelectedTab = (int)FixTab.Overview;
        }
        if (cases.Contains("results"))
        {
            FixBench.Facts = Showcase();
            FixBench.Hardware = (_, _, _) => Task.FromResult(FixBench.Facts!.Hardware!);
            page.IsComplete = true;
            await page.AnalyzeCommand.ExecuteAsync(null);
            await Take("visao-geral"); await Take("visao-geral-fim", 1);
            page.SelectedTab = (int)FixTab.Hardware;
            await Take("hardware"); await Take("hardware-fim", 1);
            foreach (var expander in Descendants<Expander>(Descendant<FixHardwareView>(window)).Take(1)) expander.IsExpanded = true;
            await Take("hardware-detalhes");
            page.SelectedTab = (int)FixTab.System;
            await Take("sistema"); await Take("sistema-fim", 1);
            page.SelectedTab = (int)FixTab.Recommendations;
            await Take("recomendacoes"); await Take("recomendacoes-meio", .5); await Take("recomendacoes-fim", 1);
        }
        if (cases.Contains("held"))
        {
            // Damaged Windows files, an old list of updates and a folder read in part; then drives that do not answer.
            var facts = FixMyPcScenarios.All["leftover-files"]();
            FixBench.Facts = facts with { Cleanup = facts.Cleanup! with { Categories = [.. facts.Cleanup.Categories.Select(category => category.FileScan is { } scan ? category with { FileScan = scan with { IsPartial = true } } : category)] } };
            await page.AnalyzeCommand.ExecuteAsync(null); // the first use connects the engine to the Updates page
            FixBench.Engine.Sources.KnownUpdates = () => ([new() { Name = "Contoso", Id = "Contoso.App", InstalledVersion = "1.0", AvailableVersion = "2.0", Source = "winget" }], DateTimeOffset.Now.AddDays(-6));
            page.IsQuick = true;
            await page.AnalyzeCommand.ExecuteAsync(null);
            FixBench.Answer = (command, _) => Task.FromResult(command.StartsWith("sfc", StringComparison.Ordinal)
                ? FixMyPcBench.Says("Windows Resource Protection found integrity violations.", 1) : FixMyPcBench.Says("The component store is repairable."));
            foreach (var offer in page.Groups.SelectMany(group => group.Checks).Where(offer => offer.Selection.ActionId is FixActions.ScanImage or FixActions.VerifyFiles)) offer.IsSelected = true;
            page.ReviewCommand.Execute(null);
            await page.RunCommand.ExecuteAsync(null);
            page.BackCommand.Execute(null);
            page.SelectedTab = (int)FixTab.Recommendations;
            await Take("reparo-na-manutencao"); await Take("limpeza-parcial-e-atualizacoes", .5);
            foreach (var offer in page.Groups.SelectMany(group => group.Cards.SelectMany(card => card.Offers)).Where(offer => offer.Selection.ActionId == FixActions.CleanFiles)) offer.IsSelected = true;
            page.ReviewCommand.Execute(null);
            await Take("plano-limpeza-parcial");
            page.BackCommand.Execute(null);
            page.SelectedTab = (int)FixTab.Overview;
            await Take("visao-geral-avisos", 1);
            page.SelectedTab = (int)FixTab.System;
            await Take("sistema-avisos");
            FixBench.Hardware = (_, _, _) => throw new IOException("fixture");
            await page.AnalyzeHardwareCommand.ExecuteAsync(null);
            page.SelectedTab = (int)FixTab.Recommendations;
            await Settle(300);
            foreach (var expander in Descendants<Expander>(Descendant<FixRecommendationsView>(window)).TakeLast(1)) expander.IsExpanded = true;
            await Take("disco-sem-resposta"); await Take("disco-sem-resposta-ferramentas", 1);
        }
        if (cases.Contains("mixed"))
        {
            FixBench.Facts = Showcase();
            FixBench.Hardware = (_, _, _) => Task.FromResult(FixBench.Facts!.Hardware!);
            page.IsComplete = true;
            await page.AnalyzeCommand.ExecuteAsync(null);
            await page.AnalyzeHardwareCommand.ExecuteAsync(null);
            page.SelectedTab = (int)FixTab.Overview;
            await Take("so-hardware-visao-geral");
            page.SelectedTab = (int)FixTab.System;
            await Take("so-hardware-sistema");
            page.SelectedTab = (int)FixTab.Recommendations;
            await Take("so-hardware-recomendacoes");
        }
        if (cases.Contains("run"))
        {
            FixBench.Facts = null;
            page.IsQuick = true;
            await page.AnalyzeCommand.ExecuteAsync(null);
            page.SelectedTab = (int)FixTab.Recommendations;
            await Settle(300);
            foreach (var offer in page.Groups.SelectMany(group => group.Cards.SelectMany(card => card.Offers).Concat(group.Checks)).Where(offer => offer.Selection.ActionId is
                FixActions.ScanImage or FixActions.VerifyFiles or FixActions.DisableStartup or FixActions.ShowExtensions or FixActions.CleanFiles)) offer.IsSelected = true;
            await Take("selecao", 1);
            page.ReviewCommand.Execute(null);
            await Take("plano"); await Take("plano-fim", 1);
            var tool = new TaskCompletionSource();
            FixBench.Answer = async (command, token) => { await tool.Task.WaitAsync(token); return command.StartsWith("sfc", StringComparison.Ordinal) ? FixMyPcBench.Says("Windows Resource Protection found integrity violations.", 1) : FixMyPcBench.Refused; };
            var running = page.RunCommand.ExecuteAsync(null);
            await Settle(1300);
            await Take("execucao");
            page.SelectedTab = (int)FixTab.System;
            await Take("execucao-outra-aba");
            page.SelectedTab = (int)FixTab.Recommendations;
            tool.SetResult();
            await running;
            await Take("resultado"); await Take("resultado-fim", 1);
            if (page.Results.FirstOrDefault(row => row.CanUndo) is { } undo) { await page.UndoCommand.ExecuteAsync(undo); await Take("desfeita", 1); }
        }
        if (cases.Contains("keyboard"))
        {
            FixBench.Facts = Showcase();
            await page.AnalyzeCommand.ExecuteAsync(null);
            var stops = new List<string>();
            foreach (var tab in Enum.GetValues<FixTab>())
            {
                page.SelectedTab = (int)tab;
                await Settle(400);
                var host = Descendant<FixMyPcPage>(window);
                ((UIElement)Descendant<TabControl>(host).ItemContainerGenerator.ContainerFromIndex((int)tab)).Focus();
                var seen = new HashSet<object>();
                while (System.Windows.Input.Keyboard.FocusedElement is FrameworkElement focused && host.IsAncestorOf(focused) && seen.Add(focused))
                {
                    var at = focused.TransformToAncestor(host).TransformBounds(new(focused.RenderSize));
                    stops.Add($"{tab}: {focused.GetType().Name}: {System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(focused)?.GetName()} [{(at.Top >= 0 && at.Bottom <= host.ActualHeight + 1 ? "in view" : "OUT OF VIEW")}, {(focused.FocusVisualStyle is null ? "NO FOCUS VISUAL" : "focus visual")}]");
                    if (!focused.MoveFocus(new(System.Windows.Input.FocusNavigationDirection.Next))) break;
                    await Settle(40);
                }
            }
            File.WriteAllLines(Path.Combine(directory, $"{prefix}-keyboard.txt"), stops);
        }
        if (cases.Contains("history"))
        {
            page.SelectedTab = (int)FixTab.History;
            await Take("historico");
            page.ShowHistoryCommand.Execute(page.HistoryRows[0]);
            await Take("historico-detalhe");
            foreach (var extension in new[] { ".html", ".txt" })
            {
                page.PickReportFile = _ => Path.Combine(directory, $"{prefix}-relatorio{extension}");
                await page.ExportHistoryCommand.ExecuteAsync(page.SelectedHistory);
            }
        }
        FixBench.Dispose();
    }
}
