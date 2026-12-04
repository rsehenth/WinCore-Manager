using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void ConfigureRc20MaintenanceSummary(IServiceCollection services)
    {
        services.AddSingleton<MaintenanceSummaryFixture>();
        services.AddSingleton(sp => new MaintenanceService(sp.GetRequiredService<IHistoryService>())
        {
            ExecutorOverride = sp.GetRequiredService<MaintenanceSummaryFixture>().ExecuteAsync,
        });
        services.AddSingleton(sp => new MaintenanceViewModel(sp.GetRequiredService<MaintenanceService>(),
            new WindowsEventsViewModel(() => Task.FromResult(new WindowsEventsResult([], [], false)))));
    }

    private static async Task CaptureRc20MaintenanceSummaryAsync(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        var maintenance = main.Maintenance;
        var fixture = App.Services.GetRequiredService<MaintenanceSummaryFixture>();
        var language = LocalizationService.Current.CultureName;
        var log = new List<string> { $"Synthetic output · {language} · {window.Width}×{window.Height} DIPs" };
        var selection = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, maintenance));
        selection.IsSelected = true;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var page = Descendants<MaintenancePage>(window).Single();
        var tabs = (TabControl)page.FindName("ResultTabs");
        var summaryTab = (TabItem)page.FindName("SummaryTab");
        var logTab = (TabItem)page.FindName("LogTab");
        var tabPeer = new TabControlAutomationPeer(tabs);
        var summaryPeer = new TabItemAutomationPeer(summaryTab, tabPeer);
        var logPeer = new TabItemAutomationPeer(logTab, tabPeer);
        var scroll = (ScrollViewer)page.FindName("PageScroll");
        var panel = (StackPanel)page.FindName("SummaryPanel");
        var status = (TextBlock)page.FindName("SummaryStatus");
        var result = (TextBlock)page.FindName("SummaryResult");
        var recommendation = (TextBlock)page.FindName("SummaryRecommendation");
        maintenance.ConfirmHandler = _ => Task.FromResult(true);

        void Select(TabItemAutomationPeer peer)
        {
            if (!peer.IsKeyboardFocusable() || peer.GetPattern(PatternInterface.SelectionItem) is not ISelectionItemProvider item)
                throw new InvalidOperationException("The result tab must expose keyboard focus and the selection pattern.");
            item.Select();
        }

        async Task RevealAsync(FrameworkElement element)
        {
            window.UpdateLayout();
            element.BringIntoView();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }

        async Task CaptureAsync(string name, MaintenanceFinding expected, FrameworkElement? reveal = null)
        {
            if (maintenance.Summary.Diagnostic.Finding != expected ||
                !summaryTab.IsSelected || summaryTab.Header as string != LocalizationService.Current["Maintenance.Summary.Tab"])
                throw new InvalidOperationException($"Unexpected summary state for {name}: {maintenance.Summary.Diagnostic.Finding}");
            await RevealAsync(reveal ?? summaryTab);
            if (reveal is null && window.Height <= 420 && expected is not (MaintenanceFinding.Empty or MaintenanceFinding.Running))
            {
                // At minimum size, frame the completed summary and demonstrate the continuation by scrolling.
                var offset = tabs.TransformToAncestor(scroll).Transform(new Point()).Y + scroll.VerticalOffset;
                scroll.ScrollToVerticalOffset(Math.Max(0, offset - 10));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
            }
            var hasDetails = expected is not (MaintenanceFinding.Empty or MaintenanceFinding.Running);
            if (!ContainsText(status) || !ContainsText(result) || hasDetails &&
                (!recommendation.IsVisible || !ContainsText(recommendation) ||
                 !Descendants<TextBlock>(panel).Any(block => block.IsVisible &&
                     block.Text == LocalizationService.Current["Maintenance.Summary.AnalysisLabel"])))
                throw new InvalidOperationException($"Missing localized summary text for {name}.");
            var visibleText = Descendants<TextBlock>(panel).Where(block => block.IsVisible).ToArray();
            foreach (var text in visibleText)
            {
                if (text.TextWrapping != TextWrapping.Wrap || text.TextTrimming != TextTrimming.None ||
                    text.ActualWidth > panel.ActualWidth + 1)
                    throw new InvalidOperationException($"Unexpected wrap or clipping in {name}: {text.Text}");
            }
            var card = (Border)tabs.Parent;
            var backgrounds = BrushColors(card.Background);
            var minimumContrast = visibleText.Min(text =>
                BrushColors(text.Foreground).Min(foreground => backgrounds.Min(background => Contrast(foreground, background))));
            if (minimumContrast < 4.5)
                throw new InvalidOperationException($"Insufficient text contrast in {name}: {minimumContrast:F2}:1");
            await Settle(160);
            log.Add($"{name} / {status.Text} / {result.Text} / contrast {minimumContrast:F2}:1 / scroll {scroll.VerticalOffset:F1}");
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{name}.png"), scale);
        }

        async Task RunAsync(string tool, int code, params string[] output)
        {
            var definition = maintenance.Tools.Single(candidate => candidate.Key == tool);
            fixture.Enqueue(new ProcessRunResult { ExitCode = code, Output = [.. output] });
            await maintenance.RunToolCommand.ExecuteAsync(definition);
        }

        if (logTab.Header as string != LocalizationService.Current["UI.Log"] || tabs.Items[0] != logTab || tabs.Items[1] != summaryTab)
            throw new InvalidOperationException("Expected Log followed by Summary.");
        Select(summaryPeer);
        await CaptureAsync("01-empty", MaintenanceFinding.Empty);

        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Enqueue(token => { started.SetResult(token); return finished.Task; });
        var verification = maintenance.RunToolCommand.ExecuteAsync(maintenance.Tools.Single(tool => tool.Key == "sfc_verifyonly"));
        try
        {
            var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await CaptureAsync("02-running", MaintenanceFinding.Running);
            var cancel = (Button)page.FindName("CancelButton");
            if (!cancel.IsEnabled || cancel.Content as string != LocalizationService.Current["UI.Cancel"])
                throw new InvalidOperationException("The cancel button must remain enabled and localized during execution.");
            Select(logPeer);
            Select(summaryPeer);
            if (token.IsCancellationRequested || !maintenance.IsRunning || !maintenance.ProgressIndeterminate)
                throw new InvalidOperationException("Changing tabs affected an active process.");
            await maintenance.CancelCommand.ExecuteAsync(null);
            if (!token.IsCancellationRequested)
                throw new InvalidOperationException("Changing tabs disabled cancellation.");
        }
        finally
        {
            finished.TrySetResult(new ProcessRunResult { Cancelled = true });
            await verification;
        }
        await CaptureAsync("03-cancelled", MaintenanceFinding.Cancelled);

        await RunAsync("dism_scanhealth", 0, "No component store corruption detected.");
        await CaptureAsync("04-clean", MaintenanceFinding.DismClean);
        const string repairable = "O repositório de componentes pode ser reparado.";
        await RunAsync("dism_checkhealth", 0, repairable, "A operação foi concluída com êxito.");
        await CaptureAsync("05-corruption", MaintenanceFinding.DismRepairable);
        var resultBeforeSwitch = maintenance.Summary;
        Select(logPeer);
        await RevealAsync(logTab);
        var logItems = (ItemsControl)page.FindName("LogItems");
        if (!Descendants<TextBlock>(logItems).Any(block => block.Text == repairable))
            throw new InvalidOperationException("The native Portuguese log text did not survive the tab change.");
        Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-06-log.png"), scale);
        Select(summaryPeer);
        if (!ReferenceEquals(resultBeforeSwitch, maintenance.Summary))
            throw new InvalidOperationException("The summary changed while selecting Log.");
        await RunAsync("sfc_scannow", 0, "Windows Resource Protection found corrupt files and successfully repaired them.");
        await CaptureAsync("07-repaired", MaintenanceFinding.SfcRepaired);
        await RunAsync("dism_restorehealth", 1, "Error: 0x800f081f", "Total Detected Corruption: 2", "Total Repaired Corruption: 1");
        await CaptureAsync("08-partial", MaintenanceFinding.DismPartial);
        await RunAsync("dism_restorehealth", unchecked((int)0x800f081f), "The source files could not be found.");
        await CaptureAsync("09-failed", MaintenanceFinding.DismSourceMissing);
        await RunAsync("dism_restorehealth", 3010, "The restore operation completed successfully.");
        if (!maintenance.Summary.Diagnostic.RestartRequired)
            throw new InvalidOperationException("Expected a restart requirement.");
        await CaptureAsync("10-restart", MaintenanceFinding.DismRestored);
        await RunAsync("flushdns", 0, "Windows IP Configuration");
        await CaptureAsync("11-inconclusive", MaintenanceFinding.Inconclusive);

        fixture.Enqueue(new ProcessRunResult { Output = ["The restore operation completed successfully."] });
        fixture.Enqueue(new ProcessRunResult { ExitCode = 1, Output = ["Windows Resource Protection found corrupt files but was unable to fix some of them."] });
        await maintenance.RunFullRepairCommand.ExecuteAsync(null);
        if (maintenance.Summary.Phases.Count != 2)
            throw new InvalidOperationException("Expected two independent phases.");
        await CaptureAsync("12-full-repair", MaintenanceFinding.FullPartial);
        await CaptureAsync("13-full-repair-scrolled", MaintenanceFinding.FullPartial, recommendation);
        if (recommendation.TransformToAncestor(scroll).TransformBounds(new Rect(recommendation.RenderSize)).Bottom > scroll.ActualHeight + 1)
            throw new InvalidOperationException("The final recommendation is clipped after scrolling.");
        if (fixture.Executions != 10)
            throw new InvalidOperationException($"Unexpected executor count: {fixture.Executions}");
        log.Add("Tab selection, process cancellation, original log, wrapping, scrolling and automatic-execution checks passed.");
        File.WriteAllLines(Path.Combine(directory, $"{tag}-validacao.log"), log);
    }

    private static bool ContainsText(TextBlock block) =>
        !string.IsNullOrWhiteSpace(block.Text) && !block.Text.Contains("Maintenance.Summary.", StringComparison.Ordinal);

    private static Color[] BrushColors(Brush brush) => brush switch
    {
        SolidColorBrush solid => [solid.Color],
        GradientBrush gradient => gradient.GradientStops.Select(stop => stop.Color).ToArray(),
        _ => throw new InvalidOperationException($"Unsupported contrast brush: {brush.GetType().Name}"),
    };

    private static double Contrast(Color a, Color b)
    {
        static double Channel(byte value)
        {
            var srgb = value / 255d;
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }
        static double Luminance(Color color) => Channel(color.R) * 0.2126 + Channel(color.G) * 0.7152 + Channel(color.B) * 0.0722;
        var first = Luminance(a);
        var second = Luminance(b);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private sealed class MaintenanceSummaryFixture
    {
        private readonly Queue<Func<CancellationToken, Task<ProcessRunResult>>> _results = new();
        public int Executions { get; private set; }

        public void Enqueue(ProcessRunResult result) => Enqueue(_ => Task.FromResult(result));
        public void Enqueue(Func<CancellationToken, Task<ProcessRunResult>> result) => _results.Enqueue(result);

        public Task<ProcessRunResult> ExecuteAsync(string executable, string arguments, CancellationToken token)
        {
            Executions++;
            return _results.Dequeue()(token);
        }
    }
}
