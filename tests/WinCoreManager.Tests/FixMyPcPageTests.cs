using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WinCoreManager.Services.FixMyPc;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class FixMyPcPageTests
{
    [Fact]
    public Task Opening_the_page_and_changing_tabs_analyzes_nothing_and_keeps_the_session() => WpfTestThread.Run(async () =>
    {
        using var bench = new FixMyPcBench();
        var (created, reads) = (0, 0);
        var hardware = bench.Hardware;
        bench.Hardware = (profile, progress, token) => { reads++; return hardware(profile, progress, token); };
        var page = Page(bench, () => { created++; return bench.Engine; });
        void Visit() { foreach (var tab in Enum.GetValues<FixTab>()) page.SelectedTab = (int)tab; }

        Visit();
        Assert.Equal((0, 0), (created, reads));
        Assert.True(page.ShowWelcome);
        await page.AnalyzeCommand.ExecuteAsync(null);
        var groups = page.Groups;
        Assert.NotEmpty(Offers(page));
        Visit();
        Assert.Equal((1, 1), (created, reads));
        Assert.Same(groups, page.Groups);
        Assert.Equal(0, bench.ConnectivityRuns);
        Assert.Empty(bench.Commands);
    });

    [Fact]
    public Task Nothing_comes_chosen_and_a_change_of_choice_discards_the_reviewed_plan() => WpfTestThread.Run(async () =>
    {
        using var bench = new FixMyPcBench();
        var page = Page(bench);
        await page.AnalyzeCommand.ExecuteAsync(null);
        Assert.All(Offers(page), offer => Assert.False(offer.IsSelected));
        Assert.False(page.ReviewCommand.CanExecute(null));

        Choose(page, FixActions.ScanImage);
        page.ReviewCommand.Execute(null);
        Assert.Equal(FixStage.Review, page.Stage);
        Assert.Empty(bench.Commands);
        Choose(page, FixActions.VerifyFiles);
        Assert.Equal(FixStage.List, page.Stage);
        await page.RunCommand.ExecuteAsync(null);
        Assert.Empty(bench.Commands);

        page.ReviewCommand.Execute(null);
        Assert.Equal(2, page.Steps.Count);
        await page.AnalyzeCommand.ExecuteAsync(null);
        Assert.Equal(FixStage.List, page.Stage);
        // Nothing chosen for the old analysis survives into the new one.
        Assert.All(Offers(page), offer => Assert.False(offer.IsSelected));
        Assert.False(page.ReviewCommand.CanExecute(null));
    });

    [Fact]
    public Task What_cannot_be_undone_asks_again_and_what_can_is_put_back_only_after_a_yes() => WpfTestThread.Run(async () =>
    {
        using var bench = new FixMyPcBench();
        var page = Page(bench);
        var (answer, asked) = (false, 0);
        page.Confirm = (_, _, _) => { asked++; return answer; };
        await page.AnalyzeCommand.ExecuteAsync(null);
        Choose(page, FixActions.DisableStartup);
        Choose(page, FixActions.CleanFiles);
        page.ReviewCommand.Execute(null);
        await page.RunCommand.ExecuteAsync(null);
        Assert.Equal((1, FixStage.Review), (asked, page.Stage));

        answer = true;
        await page.RunCommand.ExecuteAsync(null);
        Assert.Equal(FixStage.Results, page.Stage);
        Assert.All(page.Results, row => Assert.True(row.Result.Succeeded));
        var undo = page.Results.First(row => row.CanUndo);
        Assert.Contains(page.Results, row => !row.CanUndo);
        answer = false;
        await page.UndoCommand.ExecuteAsync(undo);
        Assert.Contains(page.Results, row => row.CanUndo && row.Result == undo.Result);
        answer = true;
        await page.UndoCommand.ExecuteAsync(undo);
        Assert.DoesNotContain(page.Results, row => row.CanUndo && row.Result == undo.Result);

        // The whole session is one entry of the history, which tells the steps and offers none.
        var entry = Assert.Single(page.HistoryRows).Entry;
        Assert.Equal(page.Results.Count + 1, entry.Report.Steps.Count);
        Assert.True(entry.Report.Steps[^1].Undo);
    });

    [Fact]
    public Task A_repair_is_only_left_in_the_middle_after_a_second_warning() => WpfTestThread.Run(async () =>
    {
        using var bench = new FixMyPcBench(repairs: true);
        var page = Page(bench);
        await page.AnalyzeCommand.ExecuteAsync(null);
        bench.Answer = (_, _) => Task.FromResult(FixMyPcBench.Says("The component store is repairable."));
        Choose(page, FixActions.ScanImage);
        page.ReviewCommand.Execute(null);
        await page.RunCommand.ExecuteAsync(null);
        page.BackCommand.Execute(null);

        var answer = true;
        var asked = new List<string>();
        page.Confirm = (_, _, accept) => { asked.Add(accept); return answer; };
        Choose(page, FixActions.RepairImage);
        page.ReviewCommand.Execute(null);
        var started = new TaskCompletionSource();
        bench.Answer = async (_, token) => { started.TrySetResult(); await Task.Delay(Timeout.Infinite, token); return FixMyPcBench.Says(""); };
        var running = page.RunCommand.ExecuteAsync(null);
        await started.Task;
        Assert.False(page.AnalyzeCommand.CanExecute(null));
        answer = false;
        page.StopNowCommand.Execute(null);
        Assert.False(page.IsStopping);
        answer = true;
        page.StopNowCommand.Execute(null);
        await running;
        Assert.Equal(["FixMyPc.Page.Plan.Run", "FixMyPc.Page.Run.Interrupt", "FixMyPc.Page.Run.Interrupt"], asked);
        Assert.False(Assert.Single(page.Results).Result.Succeeded);
    });

    [Fact]
    public Task The_reason_an_action_cannot_run_and_the_care_it_needs_are_on_the_screen() => WpfTestThread.Run(async () =>
    {
        using var bench = new FixMyPcBench("recurring-events");
        var page = Page(bench);
        await page.AnalyzeCommand.ExecuteAsync(null);
        var scan = Offers(page).First(offer => offer.Selection.ActionId == FixActions.ScanVolume);
        Assert.Contains(scan.Risk, Shown());
        bench.Hardware = (_, _, _) => throw new IOException("fixture");
        await page.AnalyzeHardwareCommand.ExecuteAsync(null);
        var held = page.Groups.SelectMany(group => group.Cards.SelectMany(card => card.Held)).First();
        Assert.Contains(held.Reason, Shown());
        Assert.DoesNotContain(Offers(page), offer => offer.Selection.ActionId == FixActions.ScanVolume);

        string Shown()
        {
            var view = new Views.FixRecommendationsView { DataContext = page };
            view.Measure(new(900, 4000));
            view.Arrange(new(0, 0, 900, 4000));
            view.UpdateLayout();
            return string.Join('\n', Texts(view));
        }
        static IEnumerable<string> Texts(DependencyObject part) => part is UIElement { Visibility: not Visibility.Visible } ? []
            : (part is TextBlock text ? [new TextRange(text.ContentStart, text.ContentEnd).Text] : Array.Empty<string>())
                .Concat(Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(part)).SelectMany(index => Texts(VisualTreeHelper.GetChild(part, index))));
    });

    [Fact]
    public Task A_cancelled_analysis_says_so_and_keeps_what_was_read() => WpfTestThread.Run(async () =>
    {
        using var bench = new FixMyPcBench();
        var read = bench.Hardware;
        bench.Hardware = async (profile, progress, token) =>
        {
            await Task.Delay(Timeout.Infinite, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return await read(profile, progress, default) with { Outcome = Services.HardwareDiagnosis.DiagnosticOutcome.Cancelled };
        };
        var page = Page(bench);
        var running = page.AnalyzeCommand.ExecuteAsync(null);
        Assert.True(page.IsAnalyzing);
        page.CancelAnalysisCommand.Execute(null);
        Assert.False(page.CancelAnalysisCommand.CanExecute(null));
        await running;
        Assert.True(page.ShowSummary);
        Assert.Equal("Warning", page.OverallBadge.Tone);
        Assert.Equal(FixOutcome.Cancelled, Assert.Single(page.HistoryRows).Entry.Report.Outcome);
    });

    [Fact]
    public Task The_last_saved_result_is_read_without_an_engine_and_leaves_with_the_history() => WpfTestThread.Run(async () =>
    {
        using var bench = new FixMyPcBench();
        var first = Page(bench);
        await first.ReadLastResultAsync();
        Assert.False(first.HasLastResult);
        await first.AnalyzeCommand.ExecuteAsync(null);

        var next = Page(bench, () => throw new InvalidOperationException("Nothing should be analyzed."));
        await next.ReadLastResultAsync();
        Assert.Equal(first.HistoryRows[0].Entry.Id, next.LastResult?.Entry.Id);
        Assert.NotEqual("", next.LastResult!.When);
        next.Confirm = (_, _, _) => true;
        await next.ClearHistoryCommand.ExecuteAsync(null);
        Assert.False(next.HasLastResult);
    });

    [Fact]
    public Task Alike_recommendations_are_read_once_and_each_target_keeps_its_choice_and_its_warning() => WpfTestThread.Run(async () =>
    {
        using var bench = new FixMyPcBench();
        bench.Facts = FixMyPcScenarios.Computer() with
        {
            Startup = [FixMyPcScenarios.Entry("Contoso", impact: Services.Startup.StartupImpactLevel.High), FixMyPcScenarios.Entry("Fabrikam", impact: Services.Startup.StartupImpactLevel.High)],
            Cleanup = FixMyPcScenarios.All["leftover-files"]().Cleanup,
        };
        var page = Page(bench);
        await page.AnalyzeCommand.ExecuteAsync(null);

        Assert.All(page.Groups, group =>
        {
            var shown = group.Clusters.SelectMany(cluster => cluster.Items).Select(item => item.Card).ToArray();
            Assert.Equal(group.Cards.Count, shown.Length);
            Assert.Empty(group.Cards.Except(shown));
        });
        var startup = page.Groups.SelectMany(group => group.Clusters).Single(cluster => cluster.Head.Item.RuleId.StartsWith("startup.", StringComparison.Ordinal));
        var offers = startup.Items.SelectMany(item => item.Card.Offers).ToArray();
        Assert.Equal(2, offers.Select(offer => offer.Selection.Target).Distinct().Count());
        offers[0].IsSelected = true;
        Assert.False(offers[1].IsSelected);
        // What cannot be undone is warned about beside the choice, not only inside the details.
        var irreversible = Offers(page).Where(offer => FixActions.Find(offer.Selection.ActionId)!.Undo == FixUndo.Impossible).ToArray();
        Assert.NotEmpty(irreversible);
        Assert.All(irreversible, offer => Assert.Contains(offer.Risk, offer.Warning));
    });

    private static FixMyPcViewModel Page(FixMyPcBench bench, Func<FixMyPcEngine>? create = null) =>
        new(create ?? (() => bench.Engine), new(Path.Combine(bench.Files, "history", "fixmypc.json"))) { Confirm = (_, _, _) => throw new InvalidOperationException("Nothing should be asked.") };

    private static IEnumerable<FixOfferRow> Offers(FixMyPcViewModel page) => page.Groups.SelectMany(group => group.Cards.SelectMany(card => card.Offers).Concat(group.Checks));
    private static void Choose(FixMyPcViewModel page, string action) => Offers(page).First(offer => offer.Selection.ActionId == action).IsSelected = true;
}
