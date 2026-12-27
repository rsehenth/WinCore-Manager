using System.IO;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.Tools;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task Tools_open_from_the_menu_without_reading_or_scheduling_anything() => WpfTestThread.Run(async () =>
    {
        var pc = new FakePower { Unsupported = PowerAction.Sleep };
        var tools = new ToolsViewModel(new(() => throw new InvalidOperationException("Nothing should be read."), new FakeHistoryService()), new(pc, new FakeHistoryService()));
        var vm = new ScreenFixture().CreateMain();
        vm.Attach(tools);
        var order = vm.NavItems.Select(item => item.ViewModel).ToList();
        Assert.Equal(order.IndexOf(vm.Essentials) - 1, order.IndexOf(tools));

        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0, Width = 1100, Height = 800 };
        try
        {
            window.Show();
            vm.NavItems[order.IndexOf(tools)].IsSelected = true;
            await Idle(window);
            var page = Assert.Single(Descendants<ToolsPage>(window));
            var overview = Assert.Single(Descendants<ToolsOverviewView>(page));
            Assert.IsType<Button>(overview.FindName("OpenFilesButton")).Command.Execute(null);
            await Idle(window);
            Assert.Single(Descendants<FileUnlockView>(page));
            tools.OpenPowerCommand.Execute(null);
            await Idle(window);
            var power = Assert.Single(Descendants<PowerScheduleView>(page));
            Assert.Equal(["ShutDown", "Restart", "Hibernate", "SignOut", "Lock"], tools.Power.Options.Where(option => option.IsAvailable).Select(option => option.Action.ToString()));
            Assert.Equal(6, Descendants<RadioButton>(power).Count(button => button.GroupName == "PowerAction"));

            string? confirmation = null;
            tools.Power.Confirm = (_, text, _) => { confirmation = text; return false; };
            foreach (var language in new[] { LocalizationService.English, LocalizationService.Spanish, LocalizationService.Portuguese })
            {
                LocalizationService.Current.Apply(language);
                await Idle(window);
                Assert.DoesNotContain(Descendants<TextBlock>(page), text => text.Text.Contains("Tools.", StringComparison.Ordinal));
                tools.Power.StartCommand.Execute(null);
                foreach (var key in new[] { "Tools.Power.Confirm.Save", "Tools.Power.Confirm.Visibility", "Tools.Power.Confirm.Open" })
                {
                    var notice = LocalizationService.Current[key];
                    Assert.NotEqual(key, notice);
                    Assert.Contains(notice, confirmation);
                }
                Assert.False(tools.Power.IsActive);
            }
            Assert.False(pc.Awake);
        }
        finally
        {
            LocalizationService.Current.Apply(LocalizationService.Portuguese);
            window.Close();
        }
    });

    [Fact]
    public Task A_power_schedule_warns_first_and_closing_WinCore_or_the_warning_cancels_it() => WpfTestThread.Run(async () =>
    {
        var pc = new FakePower();
        var history = new FakeHistoryService();
        var tools = new ToolsViewModel(new(() => throw new InvalidOperationException(), history), new(pc, history));
        var power = tools.Power;
        var vm = new ScreenFixture().CreateMain();
        vm.Attach(tools);
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        window.Show();
        await Idle(window);
        PowerWarningWindow? Warning() => Application.Current is null ? null : PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>()
            .Select(source => source.RootVisual).OfType<PowerWarningWindow>().SingleOrDefault(shown => shown.IsVisible);

        (power.Hours, power.Minutes) = (0, 5);
        power.Confirm = (_, _, _) => false;
        power.StartCommand.Execute(null);
        Assert.False(power.IsActive);
        string? question = null;
        power.Confirm = (_, text, _) => { question = text; return true; };
        power.StartCommand.Execute(null);
        Assert.True(power.IsActive);
        Assert.Contains(LocalizationService.Current["Tools.Power.Confirm.Save"], question);

        // It is cancelled by closing, is never lost to an update, and does not wait for itself.
        var operation = Assert.Single(window.CollectShutdownPlan().Operations, item => item.Id == "power.schedule");
        Assert.Equal(ShutdownBehavior.Cancellable, operation.Behavior);
        Assert.False(window.CanCloseForUpdate);
        Assert.False(window.PowerActionWouldInterrupt());

        pc.Sleep(TimeSpan.FromMinutes(4));
        await power.TickAsync();
        await Idle(window);
        var warning = Assert.IsType<PowerWarningWindow>(Warning());
        Assert.True(warning is { Topmost: true, Owner: null });
        warning.Close();
        Assert.False(power.IsActive);
        Assert.Contains(LocalizationService.Current["Tools.History.End.Cancelled"], power.Notice);

        power.StartCommand.Execute(null);
        window.ChooseCloseAction = plan => plan.Actions.First(action => action != ShutdownPlan.Keep);
        window.Close();
        for (var wait = 0; wait < 100 && power.IsActive; wait++) await Task.Delay(50);
        Assert.False(power.IsActive);
        Assert.False(pc.Awake);
        Assert.Empty(pc.Ran);
        Assert.Equal([HistoryStatus.Cancelled, HistoryStatus.Cancelled], history.Records.Select(record => record.Status));
        Assert.All(history.Records, record => Assert.Equal("Shut down the computer", new HistoryTargetConverter().Convert(record, typeof(string), null!, new("en-US"))));
    });

    [Fact]
    public Task The_file_unlocker_asks_before_each_change_and_records_what_happened() => WpfTestThread.Run(async () =>
    {
        using var env = new ResidueTestEnvironment("unlock-page");
        var folder = Directory.CreateDirectory(Path.Combine(env.Rules.UserProfile, "Documents", "work")).FullName;
        var path = Path.Combine(folder, "report.txt");
        File.WriteAllText(path, "text");
        IReadOnlyList<LockingProcess> found = [new(new(4321, 7), "Contoso Editor", LockingKind.Application), new(new(4322, 7), "Contoso Service", LockingKind.Service),
            new(new(Environment.ProcessId, 7), "WinCore Manager", LockingKind.Application)];
        var history = new FakeHistoryService();
        var closed = new List<ProcessIdentity>();
        var page = new FileUnlockViewModel(() => new(env.Rules, [Path.Combine(env.Rules.UserProfile, "Documents")], locks: _ => found) { BinAvailable = _ => false }, history,
            (process, _) => { closed.Add(process.Id); found = []; return Task.FromResult<ProcessOutcome?>(ProcessOutcome.Closed); });
        var accept = false;
        var questions = new List<string>();
        page.Confirm = (_, text, _) => { questions.Add(text); return accept; };

        page.Path = path;
        await page.AnalyzeCommand.ExecuteAsync(null);
        Assert.Equal([true, false, false], page.Rows.Select(row => row.CanClose));
        Assert.False(page.CanChange);
        foreach (var row in page.Rows) await page.CloseProcessCommand.ExecuteAsync(row);
        Assert.Empty(closed);
        accept = true;
        foreach (var row in page.Rows.ToArray()) await page.CloseProcessCommand.ExecuteAsync(row);
        Assert.Equal([new ProcessIdentity(4321, 7)], closed);
        // Checked again by itself.
        Assert.True(page.CanChange);

        accept = false;
        questions.Clear();
        await page.RemoveCommand.ExecuteAsync(null);
        Assert.Contains(LocalizationService.Current["Tools.Files.Delete.Hint"], Assert.Single(questions));
        Assert.True(File.Exists(path));
        accept = true;
        page.Busy = () => true;
        page.NewName = "final.txt";
        await page.RenameCommand.ExecuteAsync(null);
        Assert.True(File.Exists(path));
        page.Busy = null;
        await page.RenameCommand.ExecuteAsync(null);
        Assert.Equal((Path.Combine(folder, "final.txt"), false, "Success"), (page.Path, page.HasItem, page.NoticeTone));
        var record = Assert.Single(history.Records);
        Assert.Equal((HistoryType.Tools, path, HistoryStatus.Success), (record.Type, record.Target, record.Status));
        Assert.Equal("Item renamed", PresentationText.Translate(record.Details, new("en-US")));

        // The result belongs to the path that was checked.
        await page.AnalyzeCommand.ExecuteAsync(null);
        Assert.True(page.HasItem);
        page.Path += "x";
        Assert.False(page.HasItem);
        Assert.False(page.RemoveCommand.CanExecute(null));
    });
}
