using WinCoreManager.ViewModels;
using System.Reflection;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task Maintenance_summary_tracks_commands_and_preserves_log_through_navigation_and_tab_changes() =>
        WpfTestThread.Run(async () =>
        {
            const string nativeStatus = "Liberação do Cache do DNS Resolver bem-sucedida.";
            const string nativeDetail = "Falha";
            var calls = 0;
            var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            var finish = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var history = new FakeHistoryService();
            var service = new MaintenanceService(history)
            {
                ExecutorOverride = (_, _, token) =>
                {
                    if (++calls == 1)
                        return Task.FromResult(new ProcessRunResult { Output = [nativeStatus], Errors = [nativeDetail, "  detalhe  "] });
                    entered.SetResult(token);
                    return finish.Task;
                },
            };
            var main = new ScreenFixture().CreateMain(history: history, maintenanceService: service);
            var maintenance = main.Maintenance;
            var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            var nav = main.NavItems.Single(item => item.ViewModel == maintenance);
            var dns = maintenance.Tools.Single(tool => tool.Key == "flushdns");
            var scan = maintenance.Tools.Single(tool => tool.Key == "sfc_verifyonly");
            Task? active = null;
            async Task<MaintenancePage> OpenMaintenance()
            {
                nav.IsSelected = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                return Assert.Single(Descendants<MaintenancePage>(window));
            }
            static T Named<T>(MaintenancePage page, string name) => Assert.IsType<T>(page.FindName(name));
            static async Task Settle(MaintenancePage page)
            {
                page.UpdateLayout();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                page.UpdateLayout();
            }

            try
            {
                LocalizationService.Current.Apply("en-US");
                window.Show();
                var page = await OpenMaintenance();
                Assert.Equal(MaintenanceFinding.Empty, maintenance.Summary.Diagnostic.Finding);
                Assert.False(Named<Border>(page, "ResultCard").IsVisible);
                Assert.False(Named<Expander>(page, "LogPanel").IsVisible);
                maintenance.ConfirmHandler = _ => Task.FromResult(true);
                await maintenance.RunToolCommand.ExecuteAsync(dns);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(MaintenanceFinding.DnsFlushed, maintenance.Summary.Diagnostic.Finding);
                Assert.Contains("cleared", Assert.IsType<TextBlock>(page.FindName("SummaryResult")).Text);
                Assert.True(Assert.IsType<TextBlock>(page.FindName("SummaryRecommendation")).IsVisible);
                Assert.Contains("Try reaching", Assert.IsType<TextBlock>(page.FindName("SummaryRecommendation")).Text);

                await Settle(page);
                Assert.True(Named<Border>(page, "ResultCard").IsVisible);
                Assert.NotEqual("", Named<TextBlock>(page, "ResultTimingText").Text);
                Assert.Equal("success", maintenance.Cards[dns.Key].Symbol);

                maintenance.IsLogExpanded = true;
                await Settle(page);
                var log = Named<ListBox>(page, "LogItems");
                var native = Descendants<TextBlock>(log).Select(block => block.Text).ToArray();
                Assert.Contains(nativeStatus, native);
                Assert.Contains(nativeDetail, native);
                Assert.Contains("  detalhe  ", native);

                active = maintenance.RunToolCommand.ExecuteAsync(scan);
                var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(MaintenanceFinding.Running, maintenance.Summary.Diagnostic.Finding);
                Assert.Equal(scan.Key, maintenance.Summary.ToolKey);
                Assert.True(maintenance.ProgressIndeterminate);
                await Settle(page);
                Assert.False(Named<Border>(page, "ResultCard").IsVisible);
                Assert.Equal("running", maintenance.Cards[scan.Key].Symbol);

                // A silent tool is reported as still running, not left looking frozen.
                typeof(MaintenanceViewModel).GetField("_lastOutputAt", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(maintenance, Stopwatch.GetTimestamp() - 30 * Stopwatch.Frequency);
                await Task.Delay(600);
                Assert.Contains("continua em execução", maintenance.LastActivityText);
                main.NavItems.First(item => item.ViewModel != maintenance).IsSelected = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                page = await OpenMaintenance();
                Assert.True(Named<Expander>(page, "LogPanel").IsExpanded);
                Assert.True(maintenance.IsRunning);
                Assert.True(maintenance.ProgressIndeterminate);
                Assert.False(token.IsCancellationRequested);
                var cancel = Assert.IsType<Button>(page.FindName("CancelButton"));
                Assert.True(cancel.IsEnabled);
                Assert.Equal("Cancel", cancel.Content);
                await maintenance.CancelCommand.ExecuteAsync(null);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(cancel.IsEnabled);
                Assert.Equal("Cancelling…", cancel.Content);
                Assert.True(token.IsCancellationRequested);
                Assert.Equal(MaintenanceFinding.Running, maintenance.Summary.Diagnostic.Finding);
                finish.SetResult(new ProcessRunResult { Cancelled = true });
                await active;
                Assert.Equal(MaintenanceFinding.Cancelled, maintenance.Summary.Diagnostic.Finding);
                Assert.False(maintenance.IsRunning);
                LocalizationService.Current.Apply("pt-BR");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("Cancelada", Assert.IsType<TextBlock>(page.FindName("SummaryStatus")).Text);
                Assert.Equal("cancelled", maintenance.Cards[scan.Key].Symbol);
                Assert.Contains(maintenance.LogLines, line => line.Native && line.Text == nativeStatus);
                Assert.Equal(2, calls);
                Assert.Equal(2, history.Records.Count);

                // A long log stays virtualized, and a reader who scrolled up is not pulled back down.
                log = Named<ListBox>(page, "LogItems");
                for (var line = 0; line < 2000; line++) maintenance.LogLines.Add(new($"line {line}", true));
                await Settle(page);
                Assert.InRange(Descendants<ListBoxItem>(log).Count(), 1, 100);
                var viewer = Descendants<ScrollViewer>(log).First();
                Assert.True(viewer.VerticalOffset > 0);
                viewer.ScrollToTop();
                await Settle(page);
                maintenance.LogLines.Add(new("after scrolling up", true));
                await Settle(page);
                Assert.Equal(0, viewer.VerticalOffset);
            }
            finally
            {
                finish.TrySetResult(new ProcessRunResult { Cancelled = true });
                if (active is not null) await active;
                window.Close();
            }
        });
}
