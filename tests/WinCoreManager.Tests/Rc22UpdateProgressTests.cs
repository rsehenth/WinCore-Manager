using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class Rc22UpdateProgressTests
{
    [Theory]
    [InlineData("512 B / 1 KiB", 512, 1024, 50)]
    [InlineData("██▒ 1,5 MiB / 3.0 MB", 1572864, 3145728, 50)]
    [InlineData("██▒ 1 TB / 2 TiB", 1099511627776, 2199023255552, 50)]
    [InlineData("0 B / 50 kB", 0, 51200, 0)]
    [InlineData("2 MB / 2 MB", 2097152, 2097152, 100)]
    public void Percentage_is_the_ratio_of_the_two_printed_sizes(string line, long bytes, long total, double percent)
    {
        var progress = new WinGetDownloadProgress();
        Assert.True(progress.Observe(line, 0));
        var sample = progress.Read(0)!.Value;
        Assert.Equal(bytes, sample.Downloaded);
        Assert.Equal(total, sample.Total);
        Assert.Equal(percent, sample.Percent);
        Assert.Null(sample.RemainingSeconds);
    }

    [Theory]
    [InlineData("-1 MB / 2 MB")]
    [InlineData("10 MB / 0 MB")]
    [InlineData("10 MB / 2 MB")]
    [InlineData("1 EB / 400 EB")]
    public void Invalid_totals_discard_the_previous_measurement(string line)
    {
        var progress = new WinGetDownloadProgress();
        progress.Observe("1 MB / 2 MB", 0);
        Assert.True(progress.Observe(line, Stopwatch.Frequency));
        Assert.Null(progress.Read(Stopwatch.Frequency));
    }

    [Fact]
    public void Estimate_requires_two_intervals_and_starts_over_on_stall_or_restart()
    {
        var progress = new WinGetDownloadProgress();
        var second = Stopwatch.Frequency;
        progress.Observe("10 B / 200 B", 0);
        progress.Observe("20 B / 200 B", second);
        Assert.Null(progress.Read(second)!.Value.BytesPerSecond);
        progress.Observe("40 B / 200 B", 2 * second);
        Assert.Equal(13, progress.Read(2 * second)!.Value.BytesPerSecond);
        Assert.Equal(160d / 13, progress.Read(2 * second)!.Value.RemainingSeconds);
        Assert.Null(progress.Read(8 * second)!.Value.BytesPerSecond);
        progress.Observe("50 B / 200 B", 8 * second);
        progress.Observe("60 B / 200 B", 9 * second);
        progress.Observe("5 B / 200 B", 10 * second);
        Assert.Null(progress.Read(10 * second)!.Value.BytesPerSecond);
        Assert.Equal(2.5, progress.Read(10 * second)!.Value.Percent);
    }

    [Fact]
    public Task Scan_progress_is_visible_immediately_and_its_clock_is_removed_on_navigation_and_cancellation() =>
        WpfTestThread.Run(async () =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var service = new WinGetOperationFixture(2);
            var vm = new UpdatesViewModel(service, new FakeHistoryService());
            var page = new UpdatesPage { DataContext = vm };
            var window = new Window { Width = 840, Height = 420, Content = page, ShowInTaskbar = false };
            window.Show();
            try
            {
                await vm.LoadCommand.ExecutionTask!;
                service.ObserveListUpdates = async token =>
                {
                    entered.SetResult();
                    await Task.Delay(Timeout.Infinite, token);
                };
                var scan = vm.RefreshCommand.ExecuteAsync(null);
                Assert.True(vm.IsScanning);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var bar = Assert.IsType<ProgressBar>(page.FindName("UpdateScanProgress"));
                var marquee = Assert.IsType<WinCoreMarquee>(bar.Template.FindName("marquee", bar));
                Assert.Null(bar.Template.FindName("loader", bar));
                Assert.True(bar.IsVisible && bar.IsIndeterminate);
                Assert.Equal(SystemParameters.ClientAreaAnimation, marquee.IsAnimating);

                window.Content = new Grid();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(marquee.IsAnimating);
                window.Content = page;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(bar.IsVisible && vm.IsScanning);

                vm.CancelUpdateCommand.Execute(null);
                await scan.WaitAsync(TimeSpan.FromSeconds(3));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(bar.IsVisible || marquee.IsAnimating);
                Assert.Equal(2, vm.Rows.Count);
                var elapsed = vm.ScanElapsed;
                await Task.Delay(1100);
                Assert.Equal(elapsed, vm.ScanElapsed);
            }
            finally
            {
                if (vm.CancelUpdateCommand.CanExecute(null)) vm.CancelUpdateCommand.Execute(null);
                window.Close();
            }
        });

    [Fact]
    public Task Queue_counts_outcomes_separately_from_item_position_and_discards_old_samples() => WpfTestThread.Run(async () =>
    {
        var service = new WinGetOperationFixture(4);
        var history = new FakeHistoryService();
        var vm = new UpdatesViewModel(service, history);
        var first = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var third = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Run = (item, control, _) =>
        {
            control.State = WinGetControlState.Running;
            return item.Id switch { "Fixture.1" => first.Task, "Fixture.2" => second.Task, _ => third.Task };
        };
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.AllSelected = true;
        var run = vm.UpdateSelectedCommand.ExecuteAsync(null);
        var output = Assert.IsType<Action<string>>(service.Output);
        try
        {
            output("Installer is downloading extra files");
            output("██▒ 20 B / 100 B");
            await WaitFor(() => vm.OperationStatus == LocalizationService.Source("UpdateOperation.Progress.Processing"));
            Assert.False(vm.ShowDownloadProgress);
            output("Baixando https://example.invalid/dependency");
            output("██▒ 25,0 MiB / 100 MiB");
            await WaitFor(() => vm.DownloadPercent == 25);
            output("██▒ 45%");
            await WaitFor(() => !vm.DownloadIndeterminate && vm.DownloadPercent == 45);
            Assert.Equal(string.Empty, vm.DownloadSize);
            Assert.Equal(LocalizationService.Source("UpdateOperation.Progress.EtaCalculating"), vm.DownloadRate);
            output("██▒ 35,0 MiB / 100 MiB");
            await WaitFor(() => vm.DownloadPercent == 35);
            output("Baixando https://example.invalid/another");
            await WaitFor(() => vm.DownloadIndeterminate);
            Assert.NotEmpty(vm.DownloadEta);

            var notifications = 0;
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.DownloadPercent)) notifications++; };
            await Task.Run(() =>
            {
                for (var i = 1; i <= 100; i++) output($"██▒ {i} B / 100 B");
            });
            await WaitFor(() => vm.DownloadPercent == 100);
            Assert.InRange(notifications, 1, 4);
            Assert.Equal(0, vm.QueueProcessed);
            Assert.True(vm.IsUpdating && vm.BlocksPackageChanges);

            output("Iniciando a instalação do pacote...");
            await WaitFor(() => !vm.ShowDownloadProgress);
            Assert.Equal(0, vm.DownloadPercent);
            output("Downloading https://example.invalid/installer-internal");
            output("██▒ 10 B / 100 B");
            await WaitFor(() => vm.OperationLastMessage.EndsWith("/installer-internal", StringComparison.Ordinal));
            Assert.False(vm.ShowDownloadProgress);
            first.SetResult(new() { Observation = WinGetOperationFixture.Complete });
            await WaitFor(() => service.Launched.Count == 2);
            Assert.Equal((1, 4, 1), (vm.QueueProcessed, vm.QueueTotal, vm.QueueSucceeded));
            output("Baixando https://example.invalid/old");
            output("██▒ 75 B / 100 B");

            second.SetResult(new() { ExitCode = 5, Observation = WinGetOperationFixture.Complete });
            await WaitFor(() => service.Launched.Count == 3);
            Assert.Equal((2, 4, 1), (vm.QueueProcessed, vm.QueueTotal, vm.QueueSucceeded));
            service.Output!("Unexpected installer output");
            await WaitFor(() => vm.ShowUnmeasuredProgress);
            Assert.Equal(0, vm.DownloadPercent);
            third.SetResult(new() { Interrupted = true, HasExitCode = false });
            await run.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal((3, 4, 1), (vm.QueueProcessed, vm.QueueTotal, vm.QueueSucceeded));
            Assert.True(vm.HasInterruptedUpdate);
            Assert.False(vm.ShowActiveProgress || vm.ShowDownloadProgress);
            Assert.DoesNotContain("Fixture.4", service.Launched);
        }
        finally
        {
            first.TrySetResult(new() { StartFailed = true });
            second.TrySetResult(new() { StartFailed = true });
            third.TrySetResult(new() { Interrupted = true });
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    private static Task WaitFor(Func<bool> predicate) => WinGetCancellationTests.WaitUntilAsync(predicate);
}
