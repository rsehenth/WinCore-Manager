using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Controls;
using WinCoreManager.Models;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>RC.22 Etapa 13: presentation rules of the Process Monitor. Nothing here changes what the policy allows.</summary>
public sealed class ProcessMonitorRefinementTests
{
    [Fact]
    public Task Location_action_opens_only_the_selected_executable_and_reports_denial() => WpfTestThread.Run(() =>
    {
        var navigation = new LocationNavigation();
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService(), navigation: navigation);
        var sample = ProcessMonitorTests.Sample(10, 100) with { Path = @"C:\Fixture\app.exe" };
        monitor.Apply(new(DateTimeOffset.UtcNow, 1, [sample, ProcessMonitorTests.Sample(11, 101) with { Path = null }], true));
        var command = monitor.OpenExecutableLocationCommand;
        Assert.False(command.CanExecute(null));
        monitor.Selected = monitor.CurrentRows.Single(row => row.Pid == 11);
        Assert.False(command.CanExecute(null));
        monitor.Selected = monitor.CurrentRows.Single(row => row.Pid == 10);
        Assert.True(command.CanExecute(null));
        command.Execute(null);
        Assert.Equal(sample.Path, navigation.Path);
        Assert.Empty(monitor.ActionStatus);

        navigation.Allowed = false;
        command.Execute(null);
        Assert.Equal(ProcessMonitorViewModel.L("Action.LocationUnavailable"), monitor.ActionStatus);
        return Task.CompletedTask;
    });

    private sealed class LocationNavigation : WinCoreManager.Services.IExternalNavigation
    {
        internal bool Allowed { get; set; } = true;
        internal string? Path { get; private set; }
        public bool OpenFileLocation(string path) { Path = path; return Allowed; }
        public bool OpenWeb(Uri uri) => false;
    }

    [Fact]
    public void Chart_runs_never_join_samples_across_a_gap_or_out_of_range_value()
    {
        double?[] values = [10, 20, null, 30, 40, 50, 120, null, 60];
        Assert.Equal([(0, 2), (3, 3), (8, 1)], ProcessChart.Runs(values));
        Assert.Empty(ProcessChart.Runs([]));
        Assert.Empty(ProcessChart.Runs([null, null]));
        Assert.Equal([(0, 1)], ProcessChart.Runs([0d]));
    }

    [Fact]
    public async Task Monitor_state_reflects_real_collection_not_each_routine_tick()
    {
        await WpfTestThread.Run(() =>
        {
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
            Assert.Equal(2, monitor.MonitorState);
            monitor.Apply(new(DateTimeOffset.UtcNow, 1, [ProcessMonitorTests.Sample(10, 100)], true));
            Assert.Equal(0, monitor.MonitorState);
            Assert.True(monitor.IsLive);
            monitor.Apply(new(DateTimeOffset.UtcNow, 2, [ProcessMonitorTests.Sample(10, 100)], true));
            Assert.Equal(0, monitor.MonitorState);
            monitor.Paused = true;
            Assert.Equal(1, monitor.MonitorState);
            Assert.False(monitor.IsLive);
            monitor.Paused = false;
            Assert.Equal(0, monitor.MonitorState);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Highlight_bars_exist_only_where_the_maximum_is_defined()
    {
        await WpfTestThread.Run(() =>
        {
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
            var busy = ProcessMonitorTests.Sample(10, 100) with { Cpu = 40, Gpu = 25, ReadRate = 2048, WriteRate = 0 };
            monitor.Apply(new(DateTimeOffset.UtcNow, 1, [busy, ProcessMonitorTests.Sample(11, 101) with { Cpu = 5 }], true));
            var byLabel = monitor.Highlights.ToDictionary(card => card.Label);
            Assert.Equal(0.4, byLabel[ProcessMonitorViewModel.L("CpuNow")].Fraction);
            Assert.Equal(0.25, byLabel[ProcessMonitorViewModel.L("Gpu")].Fraction);
            Assert.Null(byLabel[ProcessMonitorViewModel.L("Io")].Fraction);
            Assert.False(byLabel[ProcessMonitorViewModel.L("Io")].HasFraction);
            // Installed RAM is unknown without a global sample, so no bar is drawn instead of guessing a maximum.
            Assert.Null(byLabel[ProcessMonitorViewModel.L("ProcessMemory")].Fraction);
            Assert.All(monitor.Highlights, card => Assert.NotEqual("DangerBrush", card.Accent));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Display_name_and_identity_are_cached_until_the_file_metadata_or_path_changes()
    {
        var profile = ProcessKnowledge.Find("chrome.exe")!;
        var sample = ProcessMonitorTests.Sample(30, 300) with { Executable = "chrome.exe", Path = profile.Locations[0] };
        var row = new ProcessRow(sample);
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal(Identification.Insufficient, row.Identity);
        Assert.Equal(profile.Name, row.DisplayName);
        Assert.Same(row.DisplayName, row.DisplayName);
        row.File = new FileMetadata("Chrome", profile.Company, profile.Publisher, SignatureState.Verified, null);
        Assert.Equal(Identification.Application, row.Identity);
        // Metadados que chegam depois da primeira exibição não renomeiam a linha.
        Assert.Equal(profile.Name, row.DisplayName);
        row.Apply(sample with { Path = @"C:\Lab\chrome.exe" });
        Assert.Equal(Identification.Incompatible, row.Identity);
        row.File = new FileMetadata("Description", null, null, SignatureState.Unavailable, null);
        Assert.Equal("Description", row.DisplayName);
        Assert.Contains(nameof(ProcessRow.DisplayName), changed);
    }

    [Theory]
    [InlineData("WhatsApp.Root.exe", "WhatsApp.Root")]
    [InlineData("COMMAND CODE.EXE", "COMMAND CODE")]
    [InlineData("System", "System")]
    [InlineData("fixture", "fixture")]
    public void Friendly_name_fallback_strips_only_the_final_exe_extension(string executable, string expected)
    {
        var row = new ProcessRow(ProcessMonitorTests.Sample(50, 500) with
        {
            Executable = executable,
            Path = $@"C:\Lab\{executable}",
        });
        Assert.Equal(expected, row.DisplayName);
        Assert.Equal(executable, row.Executable);
    }

    [Fact]
    public void Metadata_available_before_the_first_display_is_prioritized()
    {
        var row = new ProcessRow(ProcessMonitorTests.Sample(51, 501) with
        {
            Executable = "WhatsApp.Root.exe",
            Path = @"C:\Lab\WhatsApp.Root.exe",
        });
        row.File = new FileMetadata("WhatsApp Root", "Meta", null, SignatureState.Unavailable, null);
        Assert.Equal("WhatsApp Root", row.DisplayName);
        Assert.Equal("WhatsApp.Root.exe", row.Executable);
    }

    [Fact]
    public void Metadata_arriving_after_the_first_display_does_not_rename_the_row()
    {
        var row = new ProcessRow(ProcessMonitorTests.Sample(52, 502) with
        {
            Executable = "WhatsApp.Root.exe",
            Path = @"C:\Lab\WhatsApp.Root.exe",
        });
        var name = row.DisplayName;
        row.File = new FileMetadata("WhatsApp Root", "Meta", null, SignatureState.Unavailable, null);
        row.NotifyDisplay();
        Assert.Equal(name, row.DisplayName);
        Assert.Equal("WhatsApp.Root.exe", row.Executable);
    }

    [Fact]
    public void Search_and_sort_keep_both_the_friendly_name_and_the_original_executable()
    {
        var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
        var alpha = ProcessMonitorTests.Sample(60, 600) with { Executable = "Alpha.exe", Path = @"C:\Lab\Alpha.exe" };
        var whatsapp = ProcessMonitorTests.Sample(61, 601) with { Executable = "WhatsApp.Root.exe", Path = @"C:\Lab\WhatsApp.Root.exe" };
        monitor.Apply(new(DateTimeOffset.UtcNow, 1, [alpha, whatsapp], true));

        monitor.Search = "WhatsApp.Root";
        Assert.Equal(61, Assert.Single(monitor.Rows.Cast<ProcessRow>()).Pid);
        monitor.Search = "WhatsApp.Root.exe";
        Assert.Equal(61, Assert.Single(monitor.Rows.Cast<ProcessRow>()).Pid);

        monitor.Search = "";
        Assert.Equal(new[] { "Alpha", "WhatsApp.Root" }, monitor.Rows.Cast<ProcessRow>().Select(row => row.DisplayName));
        monitor.Rows.SortDescriptions.Clear();
        monitor.Rows.SortDescriptions.Add(new(nameof(ProcessRow.DisplayName), ListSortDirection.Ascending));
        Assert.Equal(new[] { 60, 61 }, monitor.Rows.Cast<ProcessRow>().Select(row => row.Pid));
    }

    [Fact]
    public void Group_label_is_cached_and_rebuilt_when_the_group_root_changes()
    {
        var row = new ProcessRow(ProcessMonitorTests.Sample(40, 400) with { Path = @"C:\Labpp.exe", Session = 1 });
        var own = row.AppGroup;
        Assert.Same(own, row.AppGroup);
        row.GroupRoot = new(7, 70);
        Assert.Contains("PID 7", row.AppGroup);
        Assert.NotSame(own, row.AppGroup);
    }

    [Fact]
    public async Task Cpu_cell_bar_is_a_progress_bar_without_the_hidden_loader_of_the_global_style()
    {
        await WpfTestThread.Run(() =>
        {
            var page = new ProcessMonitorPage();
            var grid = Assert.IsType<DataGrid>(page.FindName("Table"));
            var column = Assert.Single(grid.Columns.OfType<DataGridTemplateColumn>(), item => item.SortMemberPath == nameof(ProcessRow.Cpu));
            var cell = Assert.IsType<StackPanel>(column.CellTemplate.LoadContent());
            var bar = Assert.Single(cell.Children.OfType<ProgressBar>());
            bar.ApplyTemplate();
            Assert.NotNull(bar.Template.FindName("PART_Indicator", bar));
            Assert.Null(bar.Template.FindName("loader", bar));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Confirmation_names_the_forced_end_the_count_the_targets_and_the_policy_result()
    {
        var root = ProcessMonitorTests.Sample(10, 100);
        var child = ProcessMonitorTests.Sample(11, 110, 10);
        var one = ProcessMonitorViewModel.ConfirmationText(new(ProcessAction.Terminate, root.Id, [root]));
        var tree = ProcessMonitorViewModel.ConfirmationText(new(ProcessAction.Tree, root.Id, [child, root]));
        Assert.Contains(ProcessMonitorViewModel.L("Confirm.Forced"), one);
        Assert.Contains(ProcessMonitorViewModel.L("Confirm.CountOne"), one);
        Assert.Contains("fixture-10.exe (PID 10)", one);
        Assert.Contains(ProcessMonitorViewModel.L("Confirm.NoProtected"), one);
        Assert.Contains(ProcessMonitorViewModel.L("ConfirmRisk"), one);
        Assert.Contains("2", tree);
        Assert.True(tree.IndexOf("fixture-11.exe", StringComparison.Ordinal) < tree.IndexOf("fixture-10.exe", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(HistoryStatus.Success, "Terminated", "Success")]
    [InlineData(HistoryStatus.Failure, "AccessDenied", "Failed")]
    [InlineData(HistoryStatus.Interrupted, "Partial", "Partial")]
    [InlineData(HistoryStatus.Interrupted, "Unconfirmed", "Unconfirmed")]
    [InlineData(HistoryStatus.Cancelled, "Cancelled", "Cancelled")]
    [InlineData(HistoryStatus.NotExecutable, "Blocked", "Blocked")]
    public void History_entries_carry_a_text_category_and_a_glyph(HistoryStatus status, string outcome, string expected)
    {
        var entry = ProcessMonitorViewModel.HistoryEntry(new()
        {
            Type = HistoryType.ProcessMonitor, Target = "fixture.exe (PID 7)", Status = status,
            Details = WinCoreManager.Localization.LocalizationService.Source("ProcessMonitor.Action.Tree"),
            Message = WinCoreManager.Localization.LocalizationService.Source($"ProcessMonitor.Outcome.{outcome}")
        });
        Assert.Equal(expected, entry.Key);
        Assert.False(string.IsNullOrWhiteSpace(entry.Category));
        Assert.False(string.IsNullOrWhiteSpace(entry.Glyph));
        Assert.Contains("fixture.exe (PID 7)", entry.ToString());
    }

    [Fact]
    public async Task Header_controls_move_below_the_title_instead_of_clipping_it_when_the_state_text_is_long()
    {
        await WpfTestThread.Run(() =>
        {
            WinCoreManager.Localization.LocalizationService.Current.Apply("pt-BR");
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
            var page = new ProcessMonitorPage { DataContext = monitor };
            var window = new System.Windows.Window { Content = page, Width = 592, Height = 380, ShowInTaskbar = false };
            window.Show();
            try
            {
                var controls = Assert.IsType<System.Windows.Controls.WrapPanel>(page.FindName("HeaderControls"));
                var title = Assert.IsType<System.Windows.Controls.StackPanel>(page.FindName("HeaderTitle"));
                monitor.MonitorState = 3;
                window.UpdateLayout();
                Assert.Equal(1, System.Windows.Controls.Grid.GetRow(controls));
                Assert.True(title.ActualWidth >= title.DesiredSize.Width - 1);
                window.Width = 1200;
                window.UpdateLayout();
                Assert.Equal(0, System.Windows.Controls.Grid.GetRow(controls));
            }
            finally { window.Close(); WinCoreManager.Localization.LocalizationService.Current.Apply("en-US"); }
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-BR")]
    public async Task Header_placement_settles_at_every_width_and_state_and_never_flips_back(string language)
    {
        await WpfTestThread.Run(() =>
        {
            WinCoreManager.Localization.LocalizationService.Current.Apply(language);
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
            var page = new ProcessMonitorPage { DataContext = monitor, Width = 600, HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
            var window = new System.Windows.Window { Content = page, Width = 1300, Height = 380, ShowInTaskbar = false };
            window.Show();
            try
            {
                var controls = Assert.IsType<System.Windows.Controls.WrapPanel>(page.FindName("HeaderControls"));
                for (var state = 0; state < 4; state++)
                {
                    monitor.MonitorState = state;
                    var beside = false;
                    for (var width = 560; width <= 1240; width += 4)
                    {
                        page.Width = width;
                        window.UpdateLayout();
                        var now = System.Windows.Controls.Grid.GetRow(controls) == 0;
                        // Wider can only keep the controls beside the title, never push them back below it.
                        Assert.True(!beside || now, $"{language} state {state} flipped at width {width}");
                        beside = now;
                    }
                    Assert.True(beside, $"{language} state {state} never fitted beside the title");
                }
            }
            finally { window.Close(); WinCoreManager.Localization.LocalizationService.Current.Apply("en-US"); }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Page_binds_without_two_way_writes_to_read_only_properties_on_every_tab()
    {
        await WpfTestThread.Run(() =>
        {
            var errors = new List<string>();
            var listener = new BindingErrors(errors);
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            try
            {
                var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
                var page = new ProcessMonitorPage { DataContext = monitor };
                var window = new System.Windows.Window { Content = page, Width = 900, Height = 600 };
                window.Show();
                try
                {
                    monitor.Apply(new(DateTimeOffset.UtcNow, 1,
                        [ProcessMonitorTests.Sample(14, 500) with { Cpu = 23 }, ProcessMonitorTests.Sample(15, 501, 14)], true));
                    for (var tab = 0; tab < 4; tab++)
                    {
                        monitor.Tab = tab;
                        monitor.Selected = monitor.Rows.Cast<ProcessRow>().First();
                        window.UpdateLayout();
                    }
                    monitor.Layout = 2;
                    window.UpdateLayout();
                    monitor.Layout = 1;
                    window.UpdateLayout();
                    Assert.NotEmpty(monitor.Essentials);
                    Assert.NotEmpty(monitor.Advanced);
                }
                finally { window.Close(); }
            }
            finally
            {
                PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Off;
            }
            Assert.DoesNotContain(errors, text => text.Contains("TwoWay", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("somente leitura", StringComparison.OrdinalIgnoreCase) || text.Contains("read-only", StringComparison.OrdinalIgnoreCase));
            return Task.CompletedTask;
        });
    }

    private sealed class BindingErrors(List<string> errors) : TraceListener
    {
        public override void Write(string? message) => errors.Add(message ?? "");
        public override void WriteLine(string? message) => errors.Add(message ?? "");
    }

    private sealed class NullSensors : ISensorScheduler
    {
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            yield break;
        }
    }
}
