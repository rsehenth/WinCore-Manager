using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class PostRc22Etapa6bTests
{
    private static readonly string[] RealWinGetConPtyFrames =
    [
        "\x1b[?9001h\x1b[?1004h\x1b[2J\x1b[m\x1b]0;C:\\Program Files\\WindowsApps\\winget.exe\x07\x1b[?25l\x1b[H\x1b[?25hEncontrado \x1b[96mNotepad++ \x1b[m[\x1b[96mNotepad++.Notepad++\x1b[m] Versão 8.9.9.1",
        "Este aplicativo é licenciado para você pelo proprietário.",
        "A Microsoft não é responsável por, nem concede licenças a pacotes de terceiros.",
        "Baixando \x1b[94mhttps://github.com/notepad-plus-plus/notepad-plus-plus/releases/download/v8.9.9.1/npp.8.9.9.1.Installer.x64.msi\x1b[?25l\x1b]9;4;3;0\x1b\\\x1b[m\x1b[38;2;0;120;212m",
        "   - \x1b[m\x1b[38;2;0;120;212m",
        "   \\ \x1b[m\x1b[38;2;0;120;212m",
        "   | \x1b[m\x1b[38;2;0;120;212m",
        "   / \x1b[m",
        "\x1b[K\x1b[120C\x1b]9;4;0;0\x1b\\\x1b]9;4;1;13\x1b\\",
        "  \x1b[38;2;0;120;212m\x1b[48;2;0;40;70m███▉\x1b[26X\x1b[m\x1b[26C  1024 KB / 7.56 MB",
        "  \x1b]9;4;1;47\x1b\\\x1b[38;2;0;120;212m\x1b[48;2;0;40;70m██████████████▏\x1b[15X\x1b[m\x1b[15C  3.56 MB / 7.56 MB",
        "  \x1b]9;4;1;60\x1b\\\x1b[38;2;0;120;212m\x1b[48;2;0;40;70m██████████████████\x1b[12X\x1b[m\x1b[12C  4.56 MB / 7.56 MB",
        "  \x1b]9;4;1;86\x1b\\\x1b[38;2;0;120;212m\x1b[48;2;0;40;70m██████████████████████████    \x1b[m  6.56 MB / 7.56 MB",
        "  \x1b]9;4;1;100\x1b\\\x1b]9;4;1;100\x1b\\",
        "  \x1b[38;2;0;120;212m\x1b[48;2;0;40;70m██████████████████████████████\x1b[m  7.56 MB / 7.56 MB\x1b]9;4;0;0\x1b\\",
    ];

    [Fact]
    public void Percentage_only_and_osc_progress_estimate_eta_smooth_speed_and_reset_on_stall_or_restart()
    {
        var progress = new WinGetDownloadProgress();
        var second = Stopwatch.Frequency;

        Assert.Equal(WinGetProgressObservation.Indeterminate,
            progress.ObserveProgress("   - \x1b[m", "-", 0));
        Assert.Null(progress.Read(0));

        // Percent-only frames without bytes: measuring ETA first, then smoothed ETA after 2 intervals.
        Assert.Equal(WinGetProgressObservation.Measured,
            progress.ObserveProgress("[████ 10%]", "[████ 10%]", 0));
        var initial = progress.Read(0)!.Value;
        Assert.False(initial.HasSizes);
        Assert.Equal(10, initial.Percent);
        Assert.Null(initial.BytesPerSecond);
        Assert.Null(initial.RemainingSeconds);
        Assert.True(initial.IsMeasuringEta);

        Assert.Equal(WinGetProgressObservation.Measured,
            progress.ObserveProgress("20%", "20%", second));
        Assert.True(progress.Read(second)!.Value.IsMeasuringEta);
        Assert.Null(progress.Read(second)!.Value.RemainingSeconds);

        // Speed variation: 10%/s then 30%/s -> EMA = 10 + 0.3*(30-10) = 16%/s -> remaining 50 / 16 = 3.125 s.
        Assert.Equal(WinGetProgressObservation.Measured,
            progress.ObserveProgress("\x1b]9;4;1;50\x1b\\", "", 2 * second));
        var measured = progress.Read(2 * second)!.Value;
        Assert.False(measured.HasSizes);
        Assert.Equal(50, measured.Percent);
        Assert.False(measured.IsMeasuringEta);
        Assert.Equal(50d / 16d, measured.RemainingSeconds!.Value, 6);

        // Repeated stalled percentage past StaleInterval keeps RemainingSeconds null and IsMeasuringEta false.
        Assert.Null(progress.Read(8 * second)!.Value.RemainingSeconds);
        Assert.False(progress.Read(8 * second)!.Value.IsMeasuringEta);
        Assert.Equal(WinGetProgressObservation.Measured,
            progress.ObserveProgress("50%", "50%", 8 * second));
        Assert.False(progress.Read(8 * second)!.Value.IsMeasuringEta);
        Assert.Null(progress.Read(8 * second)!.Value.RemainingSeconds);

        // Restart resets measurements back to initial measuring state.
        Assert.Equal(WinGetProgressObservation.Measured,
            progress.ObserveProgress("15%", "15%", 9 * second));
        var restarted = progress.Read(9 * second)!.Value;
        Assert.Equal(15, restarted.Percent);
        Assert.True(restarted.IsMeasuringEta);
        Assert.Null(restarted.RemainingSeconds);
    }

    [Fact]
    public void Cursor_repositioning_splits_frames_and_osc_does_not_override_active_byte_sizes()
    {
        var frames = WinGetDownloadProgress.SplitTerminalFrames(
            "  1024 KB / 7.56 MB\x1b[7;1H  3.56 MB / 7.56 MB\x1b[1G  4.56 MB / 7.56 MB");
        Assert.Equal(["  1024 KB / 7.56 MB", "  3.56 MB / 7.56 MB", "  4.56 MB / 7.56 MB"], frames);

        var progress = new WinGetDownloadProgress();
        var second = Stopwatch.Frequency;
        Assert.Equal(WinGetProgressObservation.Measured,
            progress.ObserveProgress(RealWinGetConPtyFrames[9], WinGetDownloadProgress.StripControls(RealWinGetConPtyFrames[9]), 0));
        Assert.Equal(WinGetProgressObservation.Indeterminate,
            progress.ObserveProgress(RealWinGetConPtyFrames[13], WinGetDownloadProgress.StripControls(RealWinGetConPtyFrames[13]), second));
        var sample = progress.Read(second)!.Value;
        Assert.True(sample.HasSizes);
        Assert.InRange(sample.Percent, 13.0, 13.5);
    }

    [Fact]
    public void Prose_with_osc_indeterminate_still_triggers_phase_transition()
    {
        var second = Stopwatch.Frequency;
        var progress = new WinGetDownloadProgress();
        var raw = RealWinGetConPtyFrames[3];
        var clean = WinGetDownloadProgress.StripControls(raw);
        Assert.Equal(WinGetProgressObservation.None, progress.ObserveProgress(raw, clean, second));
        Assert.Equal("UpdateOperation.Downloading", WinGetDownloadProgress.FindUpdatePhase(clean));
    }

    [Fact]
    public Task Real_winget_conpty_capture_drives_horizontal_bar_rate_eta_and_clean_phases() => WpfTestThread.Run(async () =>
    {
        var service = new WinGetOperationFixture(1);
        var history = new FakeHistoryService();
        var vm = new UpdatesViewModel(service, history);
        var page = new UpdatesPage { DataContext = vm };
        var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, Opacity = 0 };
        var tcs = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Run = (_, control, _) =>
        {
            control.State = WinGetControlState.Running;
            return tcs.Task;
        };
        window.Show();
        try
        {
            await vm.LoadCommand.ExecutionTask!;
            vm.AllSelected = true;
            var run = vm.UpdateSelectedCommand.ExecuteAsync(null);
            var output = await WaitForOutputAsync(service);

            var indeterminateBar = Assert.IsType<ProgressBar>(page.FindName("UpdateIndeterminateProgress"));
            var downloadBar = Assert.IsType<ProgressBar>(page.FindName("UpdateDownloadProgress"));
            // A collapsed progress bar can defer template realization until its first layout pass.
            indeterminateBar.ApplyTemplate();
            downloadBar.ApplyTemplate();
            Assert.IsType<WinCoreMarquee>(indeterminateBar.Template.FindName("marquee", indeterminateBar));
            Assert.Null(indeterminateBar.Template.FindName("loader", indeterminateBar));
            Assert.IsType<WinCoreMarquee>(downloadBar.Template.FindName("marquee", downloadBar));
            Assert.Null(downloadBar.Template.FindName("loader", downloadBar));

            // Feed header and spinner frames (before OSC 9;4;1;13) from captured WinGet ConPTY output.
            foreach (var frame in RealWinGetConPtyFrames[..8])
                foreach (var split in WinGetDownloadProgress.SplitTerminalFrames(frame))
                    output(split);

            await WaitFor(() => vm.ShowDownloadProgress && vm.DownloadIndeterminate);
            Assert.Equal(LocalizationService.Source("UpdateOperation.Progress.EtaCalculating"), vm.DownloadEta);
            Assert.DoesNotContain(vm.LogLines, l => l is "-" or "\\" or "|" or "/");

            // Frame 8 carries OSC 9;4;1;13, then Frame 9 upgrades to exact byte progress (1024 KB / 7.56 MB).
            output(RealWinGetConPtyFrames[8]);
            await WaitFor(() => !vm.DownloadIndeterminate && vm.DownloadPercent == 13);
            output(RealWinGetConPtyFrames[9]);
            await WaitFor(() => vm.DownloadSize.Length > 0 && vm.DownloadPercent > 13);
            Assert.Equal(LocalizationService.Source("UpdateOperation.Progress.EtaCalculating"), vm.DownloadEta);
            await Task.Delay(550);
            output(RealWinGetConPtyFrames[10]);
            await Task.Delay(550);
            output(RealWinGetConPtyFrames[12]);
            await WaitFor(() => vm.DownloadRate.Contains("MB/s", StringComparison.Ordinal));
            Assert.Contains("MB/s", vm.DownloadRate, StringComparison.Ordinal);
            Assert.Matches(@"^\d{2}:\d{2}(:\d{2})?$", vm.DownloadEta);

            // 100% downloaded is NOT completed.
            output(RealWinGetConPtyFrames[13]);
            output(RealWinGetConPtyFrames[14]);
            await WaitFor(() => vm.DownloadPercent >= 100);
            Assert.Equal(LocalizationService.Source("UpdateOperation.Downloading"), vm.OperationStatus);
            Assert.Equal(string.Empty, vm.DownloadEta);
            Assert.Equal(string.Empty, vm.DownloadRate);
            Assert.True(vm.IsUpdating);

            // Verification -> Installation (with % then indeterminate) -> Completion.
            output("Hash do instalador verificado com êxito");
            await WaitFor(() => !vm.ShowDownloadProgress && vm.OperationStatus == LocalizationService.Source("UpdateOperation.Progress.HashVerified"));
            output("Iniciando a instalação do pacote...");
            await WaitFor(() => vm.OperationStatus == LocalizationService.Source("UpdateOperation.Installing") && vm.OperationIndeterminate);
            output("  █████████████  45%");
            await WaitFor(() => !vm.OperationIndeterminate && vm.OperationPercent == 45);
            Assert.False(vm.ShowDownloadProgress);
            output("\x1b]9;4;3;0\x1b\\");
            await WaitFor(() => vm.OperationIndeterminate);

            tcs.SetResult(new() { Observation = WinGetOperationFixture.Complete });
            await run.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(LocalizationService.Source("UpdateOperation.Completed"), vm.OperationStatus);
            Assert.False(vm.ShowActiveProgress || vm.ShowDownloadProgress);
        }
        finally
        {
            tcs.TrySetResult(new() { StartFailed = true });
            window.Close();
        }
    });

    [Fact]
    public async Task ConPty_activates_console_progress_unlike_pipe_and_completes_cleanly()
    {
        var pipeResult = await ProcessRunner.RunWinGetAsync(
            WinGetCancellationTests.Fixture("conpty-complete"), null, default, new(),
            externalInstallerPossible: true, usePseudoConsole: false).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.DoesNotContain(pipeResult.Output, line => line.Contains("MB / 100 MB", StringComparison.Ordinal));

        var liveLines = new List<string>();
        var control = new WinGetProcessControl { DelegateSettleWindow = TimeSpan.Zero };
        var conPtyResult = await ProcessRunner.RunWinGetAsync(
            WinGetCancellationTests.Fixture("conpty-complete"),
            line => { lock (liveLines) liveLines.Add(line); },
            default, control, externalInstallerPossible: true, usePseudoConsole: true).WaitAsync(TimeSpan.FromSeconds(15));

        Assert.True(conPtyResult.HasExitCode);
        Assert.Equal(0, conPtyResult.ExitCode);
        Assert.False(conPtyResult.Interrupted || conPtyResult.Cancelled);
        Assert.Contains(liveLines, line => line.Contains("20.0 MB / 100 MB", StringComparison.Ordinal));
        Assert.Contains(liveLines, line => line.Contains("75.0 MB / 100 MB", StringComparison.Ordinal));
        // Transient spinner and bar frames do not flood result.Output.
        Assert.DoesNotContain(conPtyResult.Output, line => line.Contains("20.0 MB / 100 MB", StringComparison.Ordinal));
        Assert.Contains(conPtyResult.Output, line => line.Contains("Instalado com êxito", StringComparison.Ordinal));
    }

    [Fact]
    public Task ConPty_progress_streams_into_viewmodel_and_cancels_cleanly() => WpfTestThread.Run(async () =>
    {
        var service = new WinGetOperationFixture(2) { Version = _ => "1.0" };
        var history = new FakeHistoryService();
        var vm = new UpdatesViewModel(service, history);
        ProcessRunResult? observed = null;
        service.Run = async (_, control, token) => observed = await ProcessRunner.RunWinGetAsync(
            WinGetCancellationTests.Fixture("conpty-progress"),
            line => service.Output!(line), token, control, externalInstallerPossible: false, usePseudoConsole: true);

        await vm.RefreshCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        var run = vm.UpdateSelectedCommand.ExecuteAsync(null);
        try
        {
            await WaitFor(() => vm.DownloadRate.Contains("/s", StringComparison.Ordinal));
            Assert.True(vm.ShowDownloadProgress);
            Assert.False(vm.DownloadIndeterminate);
            Assert.InRange(vm.DownloadPercent, 45, 100);
            Assert.NotEmpty(vm.DownloadSize);
            Assert.NotEmpty(vm.DownloadEta);
        }
        finally
        {
            vm.CancelUpdateCommand.Execute(null);
            await run.WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.Single(service.Launched);
        Assert.Equal(HistoryStatus.Cancelled, Assert.Single(history.Records).Status);
        Assert.True(observed is { Cancelled: true, HasExitCode: true });
        Assert.False(vm.ShowDownloadProgress || vm.ShowActiveProgress);
    });

    [Fact]
    public Task Unmeasured_size_and_indeterminate_timeout_report_eta_unavailable_without_inventing_values() => WpfTestThread.Run(async () =>
    {
        var service = new WinGetOperationFixture(1);
        var vm = new UpdatesViewModel(service, new FakeHistoryService());
        var tcs = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Run = (_, control, _) =>
        {
            control.State = WinGetControlState.Running;
            return tcs.Task;
        };
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        var run = vm.UpdateSelectedCommand.ExecuteAsync(null);
        try
        {
            var output = await WaitForOutputAsync(service);
            output("Baixando https://example.invalid/unknown-total");
            await WaitFor(() => vm.ShowDownloadProgress && vm.DownloadIndeterminate);
            Assert.Equal(LocalizationService.Source("UpdateOperation.Progress.EtaCalculating"), vm.DownloadEta);

            output("██▒ 12 MB");
            await WaitFor(() => vm.DownloadEta == LocalizationService.Source("UpdateOperation.Progress.EtaUnavailable"));
            Assert.True(vm.DownloadIndeterminate);
        }
        finally
        {
            tcs.SetResult(new() { Cancelled = true, StartFailed = true });
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    [Fact]
    public Task Multi_app_batch_resets_download_state_and_translates_long_eta_and_units() => WpfTestThread.Run(async () =>
    {
        var service = new WinGetOperationFixture(2);
        var vm = new UpdatesViewModel(service, new FakeHistoryService());
        var first = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Run = (pkg, control, _) =>
        {
            control.State = WinGetControlState.Running;
            return pkg.Id == "Fixture.1" ? first.Task : second.Task;
        };
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        var run = vm.UpdateSelectedCommand.ExecuteAsync(null);
        try
        {
            var output = await WaitForOutputAsync(service);
            output("Baixando https://example.invalid/app1");
            output("0 B / 100 MB");
            await WaitFor(() => vm.ShowDownloadProgress && !vm.DownloadIndeterminate);
            await Task.Delay(600);
            output("5 KB / 100 MB");
            await Task.Delay(600);
            output("10 KB / 100 MB");
            await WaitFor(() => vm.DownloadRate.Contains("KB/s", StringComparison.Ordinal));
            // Slow download yields a multi-hour ETA (HH:MM:SS) and a KB/s rate translatable to EN-US.
            var en = CultureInfo.GetCultureInfo(LocalizationService.English);
            Assert.Contains("KB/s", vm.DownloadRate, StringComparison.Ordinal);
            Assert.Matches(@"^\d+(?:[.,]\d)? KB/s$", PresentationText.Translate(vm.DownloadRate, en));
            Assert.Matches(@"^\d{2}:\d{2}:\d{2}$", vm.DownloadEta);

            first.SetResult(new() { Observation = WinGetOperationFixture.Complete });
            await WaitFor(() => service.Launched.Count == 2);
            Assert.Equal((1, 2, 1), (vm.QueueProcessed, vm.QueueTotal, vm.QueueSucceeded));
            Assert.False(vm.ShowDownloadProgress);
            Assert.Equal(0, vm.DownloadPercent);
            Assert.Equal(string.Empty, vm.DownloadRate);
            Assert.Equal(string.Empty, vm.DownloadSize);

            output = service.Output!;
            output("Downloading https://example.invalid/app2");
            await WaitFor(() => vm.ShowDownloadProgress && vm.DownloadIndeterminate);
            Assert.Equal(LocalizationService.Source("UpdateOperation.Progress.EtaCalculating"), vm.DownloadEta);
        }
        finally
        {
            first.TrySetResult(new() { Cancelled = true, StartFailed = true });
            second.TrySetResult(new() { Cancelled = true, StartFailed = true });
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, 840, 420)]
    [InlineData("en-US", AppTheme.Light, 1060, 620)]
    [InlineData("pt-BR", AppTheme.Light, 1280, 820)]
    public Task Updates_page_renders_horizontal_marquee_and_localized_metrics_across_themes_and_sizes(
        string language, AppTheme theme, double width, double height) => WpfTestThread.Run(async () =>
    {
        var originalTheme = Application.Current.Resources.MergedDictionaries.OfType<ResourceDictionary>()
            .Any(d => d.Source?.OriginalString.Contains("Light", StringComparison.OrdinalIgnoreCase) == true)
            ? AppTheme.Light : AppTheme.Dark;
        ThemeResources.Install(Application.Current.Resources, theme);
        LocalizationService.Current.Apply(language);

        var service = new WinGetOperationFixture(2);
        var vm = new UpdatesViewModel(service, new FakeHistoryService());
        var page = new UpdatesPage { DataContext = vm };
        var window = new Window { Content = page, Width = width, Height = height, ShowInTaskbar = false, Opacity = 0 };
        var tcs = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Run = (_, control, _) =>
        {
            control.State = WinGetControlState.Running;
            return tcs.Task;
        };
        window.Show();
        try
        {
            await vm.LoadCommand.ExecutionTask!;
            vm.AllSelected = true;
            var run = vm.UpdateSelectedCommand.ExecuteAsync(null);
            var output = await WaitForOutputAsync(service);

            output("Downloading https://example.invalid/theme-test");
            await WaitFor(() => vm.DownloadEta == LocalizationService.Source("UpdateOperation.Progress.EtaCalculating"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();

            var etaBlock = Assert.IsType<TextBlock>(page.FindName("UpdateDownloadEta"));
            var bar = Assert.IsType<ProgressBar>(page.FindName("UpdateDownloadProgress"));
            Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
            Assert.Null(bar.Template.FindName("loader", bar));
            Assert.True(bar.ActualWidth > 100);
            Assert.Equal(language == "en-US" ? "Calculating..." : "Calculando...", etaBlock.Text);
            Assert.DoesNotContain(Descendants<WinCoreLoader>(page), loader => loader.IsVisible);

            output("50.0 MB / 200 MB");
            await Task.Delay(600);
            output("60.0 MB / 200 MB");
            await Task.Delay(600);
            output("70.0 MB / 200 MB");
            await WaitFor(() => vm.DownloadRate.Contains("/s", StringComparison.Ordinal));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Assert.Matches(@"^\d{2}:\d{2}(:\d{2})?$", etaBlock.Text);

            tcs.SetResult(new() { Observation = WinGetOperationFixture.Complete });
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            tcs.TrySetResult(new() { Cancelled = true, StartFailed = true });
            window.Close();
            ThemeResources.Install(Application.Current.Resources, originalTheme);
        }
    });

    [Fact]
    public Task Updates_table_omits_source_column() => WpfTestThread.Run(async () =>
    {
        var service = new WinGetOperationFixture(1);
        var vm = new UpdatesViewModel(service, new FakeHistoryService());
        var page = new UpdatesPage { DataContext = vm };
        var window = new Window { Content = page, Width = 1060, Height = 620, ShowInTaskbar = false, Opacity = 0 };
        window.Show();
        try
        {
            await vm.LoadCommand.ExecutionTask!;
            var grid = Assert.IsType<DataGrid>(page.FindName("PackagesGrid"));
            Assert.Null(page.FindName("PackageSourceColumn"));
            var sourceHeader = LocalizationService.Source("UI.Source");
            Assert.DoesNotContain(grid.Columns, column => Equals(column.Header, sourceHeader));
        }
        finally
        {
            window.Close();
        }
    });

    private static async Task<Action<string>> WaitForOutputAsync(WinGetOperationFixture fixture)
    {
        await WaitFor(() => fixture.Output is not null);
        return fixture.Output!;
    }

    private static Task WaitFor(Func<bool> predicate) => WinGetCancellationTests.WaitUntilAsync(predicate);

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
