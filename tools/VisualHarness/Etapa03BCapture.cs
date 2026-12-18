using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Components;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureEtapa03BAsync(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        Directory.CreateDirectory(directory);
        var fixture = App.Services.GetRequiredService<UpdateProgressFixture>();
        var updates = main.Updates;
        updates.ReviewBatch = _ => true;
        var root = (FrameworkElement)window.Content;
        var sidebar = (Border)window.FindName("SidebarPanel");
        var updatesNav = main.NavItems.Single(item => ReferenceEquals(item.ViewModel, updates));
        var notes = new List<string>();

        async Task Capture(string scene)
        {
            await Settle(500);
            window.UpdateLayout();
            var spinner = Descendants<UpdatesSpinner>(sidebar).Single();
            var button = Descendants<RadioButton>(sidebar).Single(candidate => ReferenceEquals(candidate.DataContext, updatesNav));
            notes.Add($"{scene}\tactivity={updates.IconActivity}\tspinner={spinner.Activity}\tloop={spinner.LoopState}" +
                      $"\tmarker={spinner.ActivityMarkerVisible}\ttooltip={button.ToolTip}\tpage={main.CurrentViewModel?.GetType().Name}" +
                      $"\tcollapsed={main.IsSidebarCollapsed}");
            Shot(root, Path.Combine(directory, $"{tag}-{scene}.png"), scale);
        }

        await Capture("01-idle-dashboard-dark");
        updatesNav.IsSelected = true;
        await Settle(350);
        if (updates.LoadCommand.ExecutionTask is { } initial) await initial.WaitAsync(TimeSpan.FromSeconds(10));
        await Capture("02-idle-updates-dark");

        fixture.HoldScan = true;
        var scan = updates.RefreshCommand.ExecuteAsync(null);
        await Until(() => updates.IsScanning);
        await Capture("03-scan-updates-dark");
        main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.History)).IsSelected = true;
        await Capture("04-scan-away-history-dark-a");
        await Task.Delay(450);
        await Capture("05-scan-away-history-dark-b");
        ThemeResources.Install(Application.Current.Resources, AppTheme.Light);
        await Capture("06-scan-away-history-light");
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        fixture.ScanFinished.SetResult();
        await scan.WaitAsync(TimeSpan.FromSeconds(10));
        fixture.HoldScan = false;
        await Capture("07-scan-finished-history-dark");

        updates.AllSelected = true;
        var batch = updates.UpdateSelectedCommand.ExecuteAsync(null);
        await Until(() => fixture.Attempts.Count > 0);
        var attempt = fixture.Attempts[0];
        attempt.Output("Downloading https://example.invalid/fixture");
        await Until(() => updates.IsUpdating && updates.IconActivity == UpdatesIconActivity.Working);
        main.NavItems.Single(item => ReferenceEquals(item.ViewModel, main.History)).IsSelected = true;
        await Capture("08-updating-away-history-dark-a");
        await Task.Delay(450);
        await Capture("09-updating-away-history-dark-b");
        ThemeResources.Install(Application.Current.Resources, AppTheme.FullBlack);
        await Capture("10-updating-away-fullblack");
        ThemeResources.Install(Application.Current.Resources, AppTheme.FullWhite);
        await Capture("11-updating-away-fullwhite");
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark, highContrast: true);
        await Capture("12-updating-away-highcontrast");
        ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        main.IsSidebarCollapsed = true;
        await Settle(350);
        await Capture("13-updating-away-collapsed-dark");

        updates.CancelUpdateCommand.Execute(null);
        await Capture("14-stopping-away-collapsed-dark");
        attempt.Complete(exitCode: 1602, cancelled: true);
        attempt.Installed.SetResult("1.0");
        await batch.WaitAsync(TimeSpan.FromSeconds(10));
        await Capture("15-stopped-away-collapsed-dark");
        ThemeResources.Install(Application.Current.Resources, AppTheme.FullBlack);
        await Capture("16-stopped-away-collapsed-fullblack");

        await File.WriteAllLinesAsync(Path.Combine(directory, $"{tag}-observations.tsv"), notes);

        static async Task Until(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            while (!ready())
            {
                if (watch.Elapsed >= TimeSpan.FromSeconds(10)) throw new TimeoutException("Fixture state was not published.");
                await Task.Delay(25);
            }
        }
    }
}
