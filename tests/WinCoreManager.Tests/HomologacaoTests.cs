using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using WinCore.SensorClient;
using WinCore.SensorContracts;
using WinCore.SensorHost;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests;

/// <summary>Regressions for defects reproduced during the 0.2.0-rc.4 VM homologation.</summary>
public sealed class HomologacaoTests
{
    [Fact]
    public void Privacy_never_offers_a_change_the_unelevated_process_cannot_write()
    {
        // HKCU\SOFTWARE\Policies is read-only for the account itself, exactly like the HKLM policies.
        var platform = new WindowsPrivacyPlatform();
        Assert.All(PrivacyService.Options,
            option => Assert.True(Environment.IsPrivilegedProcess || !platform.CanWrite(option), option.Id));
    }

    [Fact]
    public Task A_switch_runs_its_action_when_assistive_technology_toggles_it() => WpfTestThread.Run(async () =>
    {
        // Screen readers use the UI Automation Toggle pattern, not a mouse click.
        var runs = 0;
        var view = new AdvancedSensorsSettings
        {
            DataContext = new { ToggleCommand = new RelayCommand(() => runs++), CanInteract = true, PrefersAdvanced = false }
        };
        var window = new Window { Content = view, Width = 700, Height = 600, ShowInTaskbar = false, Left = -4000 };
        window.Show();
        try
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement((CheckBox)view.FindName("AdvancedSwitch")!);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
            // The action may open a modal dialog, so the automation call must return before it runs.
            Assert.Equal(0, runs);
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.Equal(1, runs);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task A_disabled_list_keeps_the_theme_background() => WpfTestThread.Run(() =>
    {
        // The default ListBox template paints a disabled list white, even on the dark theme.
        var list = new ListBox();
        var window = new Window { Content = list, Width = 300, Height = 200, ShowInTaskbar = false, Left = -4000 };
        window.Show();
        try
        {
            list.IsEnabled = false;
            window.UpdateLayout();
            var frame = (Border)System.Windows.Media.VisualTreeHelper.GetChild(list, 0);
            Assert.Equal(list.Background?.ToString(), frame.Background?.ToString());
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public void Items_shown_in_lists_are_announced_by_their_text_not_their_type()
    {
        // UI Automation names combo options and rows with ToString(); the default prints the type or the record members.
        var app = typeof(WinCoreManager.ViewModels.NavItem).Assembly;
        string[] names =
        [
            "ViewModels.AppHubSearchMode", "ViewModels.AppHubFilterOption", "ViewModels.AppHubCategory",
            "ViewModels.StartupSourceOption", "ViewModels.HistoryTypeOption", "ViewModels.HistoryStatusOption",
            "ViewModels.ThemeOption", "ViewModels.LanguageOption", "ViewModels.SensorPollOption",
            "Services.WindowsFeatures.TweakChoice", "ViewModels.NavItem", "ViewModels.UpdateItemRow",
            "ViewModels.UninstallerItemRow", "ViewModels.StartupRow", "ViewModels.CleanupRow", "ViewModels.DiskHealthRow",
            "ViewModels.DiskFact", "ViewModels.DashboardGauge", "ViewModels.PrivacyFinding", "Models.MaintenanceToolDef",
            "Services.Hardware.HardwareSection", "Services.Hardware.SensorNotice",
            "Services.Hardware.HardwareReading", "Services.Hardware.SensorGroup",
            "Models.HistoryRecord", "ViewModels.StartupStatusOption", "ViewModels.AppHubGroup", "ViewModels.AppHubKit",
            "ViewModels.AppHubCard", "ViewModels.AppHubQueueRow", "ViewModels.AppHubHistoryRow", "ViewModels.DriverPlanRow",
            "ViewModels.DriverUpdateRow", "ViewModels.DriverDeviceRow", "ViewModels.DriverBackupRow", "ViewModels.DriverHistoryRow",
            "ViewModels.PrivacySettingGroup", "ViewModels.PrivacyHistoryRow", "ViewModels.TweakRow", "ViewModels.ResidueItemRow",
            "ViewModels.QuarantineEntryRow", "Services.Uninstaller.WindowsAppRow", "Views.OptionalAppRow"
        ];
        Assert.All(names, name =>
        {
            var type = app.GetType("WinCoreManager." + name, throwOnError: true)!;
            var method = type.GetMethod(nameof(ToString), Type.EmptyTypes)!;
            Assert.True(method.DeclaringType == type &&
                !method.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false), name);
        });
    }

    [Fact]
    public void English_has_no_portuguese_left_in_the_texts_seen_on_the_VM()
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        string English(string text) => PresentationText.Translate(text, english);
        string Source(string key, params object[] args) => LocalizationService.Source(key, args);

        Assert.Equal("CPU and motherboard temperatures", English(Source("Advanced.TemperatureScope")));
        Assert.Equal("PawnIO missing", English(Source("Advanced.PawnMissing")));
        Assert.DoesNotContain("ativado", English("Microsoft Windows 11 Pro · 26H2 · " + Source("WindowsCard.NotActivated")));
        Assert.StartsWith("User temporary files (Temp) · 6 removed", English(Source("Cleanup.CategoryResult",
            Source("Message.CleanupUserTemp"), 6, 0, 0, 0, "1 MB", 1048576)));

        var entry = new StartupEntry("task:x", "x", null, StartupSource.ScheduledTask, StartupStatus.Enabled, "x", null, null,
            Source("Message.TheTargetIsIndirectOrTheExecutablePath"), Protection: Source("Message.ScheduledTasksAreReadOnly"));
        var details = English(new StartupRow(entry).Details);
        Assert.DoesNotContain("modo", details);
        Assert.DoesNotContain("Destino", details);
    }

    [Fact]
    public void History_targets_show_WinCore_labels_in_the_current_language_and_product_names_literally()
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        string Shown(HistoryType type, string target) => (string)new HistoryTargetConverter()
            .Convert(new HistoryRecord { Type = type, Target = target }, typeof(string), null!, english);

        Assert.Equal("Clipboard sync", Shown(HistoryType.Privacy, "clipboard-sync"));
        Assert.Equal("User temporary files (Temp)", Shown(HistoryType.Cleanup, LocalizationService.Source("Message.CleanupUserTemp")));
        Assert.Equal("Show file extensions", Shown(HistoryType.Tweak, LocalizationService.Source("Message.ShowFileExtensions")));
        // Screen readers announce the row by ToString: same label as the Target column, never the stored id.
        Assert.DoesNotContain("clipboard-sync", new HistoryRecord { Type = HistoryType.Privacy, Target = "clipboard-sync" }.ToString());
        // A program may be called like a WinCore label; it must stay as installed.
        Assert.Equal("Inicializar", Shown(HistoryType.Uninstall, "Inicializar"));
    }

    [Fact]
    public Task The_history_target_column_can_still_sort_using_the_stored_target() => WpfTestThread.Run(() =>
    {
        var page = new HistoryPage();
        var column = Descendants<DataGrid>(page).Single().Columns
            .Single(c => Equals(c.Header, LocalizationService.Current["UI.Target"]));
        Assert.True(column.CanUserSort);
        Assert.Equal(nameof(HistoryRecord.Target), column.SortMemberPath);
        return Task.CompletedTask;

        static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                if (child is T match) yield return match;
                foreach (var nested in Descendants<T>(child)) yield return nested;
            }
        }
    });

    [Fact]
    public async Task A_client_that_leaves_before_being_accepted_does_not_stop_the_sensor_server()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var name = "WinCore.Test." + Guid.NewGuid().ToString("N");
        using var pipe = SensorPipeServer.CreatePipe(name, identity.User!);

        // During a cold start a client can reach the new pipe and give up before the server accepts it.
        using (var early = new NamedPipeClientStream(".", name, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
                   PipeOptions.None, TokenImpersonationLevel.Identification, HandleInheritability.None))
            early.Connect(2000);

        SensorSnapshot Snapshot() => new(DateTimeOffset.UtcNow, SensorProtocol.HostVersion, true, null,
            SensorState.Unsupported, [], null);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var process = Process.GetCurrentProcess();
        var server = new SensorPipeServer(name, identity.User!, process.SessionId, Snapshot, Snapshot, TimeSpan.FromSeconds(8));
        var running = server.RunAsync(pipe, stop.Token);

        var result = await new SensorHostClient(name, _ => true, connectTimeout: TimeSpan.FromSeconds(3)).CheckAsync(stop.Token);

        Assert.False(running.IsFaulted, running.Exception?.GetBaseException().ToString());
        Assert.Equal(SensorConnection.Connected, result.Connection);
        stop.Cancel();
        await running;
    }
}
