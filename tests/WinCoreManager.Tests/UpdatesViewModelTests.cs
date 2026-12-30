using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Controls;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class Updates14BTests
{
    [Fact]
    public Task Pagina_de_atualizacoes_renderiza_dados_simulados_em_dois_tamanhos() =>
        WpfTestThread.Run(async () =>
        {
            var viewModel = new UpdatesViewModel(new FakeWinGet(), new HistoryService(new TestSettings()));
            await viewModel.RefreshCommand.ExecuteAsync(null);
            var page = new UpdatesPage { DataContext = viewModel };
            var grid = Assert.IsType<DataGrid>(page.FindName("PackagesGrid"));
            foreach (var size in new[] { new Size(920, 720), new Size(600, 400) })
            {
                page.Measure(size);
                page.Arrange(new Rect(size));
                page.UpdateLayout();
                Assert.Equal(2, grid.Items.Count);
                Assert.True(grid.ActualHeight > 0);
            }

            // A second click on the selection cell must not leave an edit transaction that makes the next search throw.
            grid.CurrentCell = new DataGridCellInfo(grid.Items[0], grid.Columns[0]);
            grid.BeginEdit();
            viewModel.SearchText = "Dois";
            Assert.Single(grid.Items);
        });

    [Fact]
    public async Task Nova_consulta_tenta_detectar_winget_novamente_apos_falha()
    {
        var winget = new FakeWinGet { Available = false };
        var viewModel = new UpdatesViewModel(winget, new HistoryService(new TestSettings()));

        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.True(viewModel.ScanFailed);

        winget.Available = true;
        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.False(viewModel.ScanFailed);
        Assert.Equal(2, winget.Detections);
        Assert.Equal(2, viewModel.Rows.Count);
    }

    [Fact]
    public Task Selecionar_todos_respeita_o_filtro_do_grid() => WpfTestThread.Run(async () =>
    {
        var viewModel = new UpdatesViewModel(new FakeWinGet(), new FakeHistoryService());
        viewModel.AttachFilter(System.Windows.Data.CollectionViewSource.GetDefaultView(viewModel.Rows));
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.AllSelected = true;
        viewModel.SearchText = "Dois";
        viewModel.AllSelected = false;
        viewModel.AllSelected = true;

        Assert.Equal(1, viewModel.SelectedCount);
        Assert.True(viewModel.AllSelected);
        Assert.Equal("Dois", Assert.Single(viewModel.Rows, row => row.IsSelected).Name);
    });

    [Fact]
    public async Task Cancelar_lote_aguarda_item_atual_e_preserva_o_que_nao_foi_iniciado()
    {
        var winget = new FakeWinGet();
        var history = new HistoryService(new TestSettings());
        var viewModel = new UpdatesViewModel(winget, history);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.AllSelected = true;
        winget.Execute = token =>
        {
            viewModel.CancelUpdateCommand.Execute(null);
            Assert.True(token.IsCancellationRequested);
            return new ProcessRunResult { ExitCode = 0 };
        };

        await viewModel.UpdateSelectedCommand.ExecuteAsync(null);

        Assert.Equal(UpdateRowStatus.Success, viewModel.Rows[0].Status);
        Assert.Equal(UpdateRowStatus.Idle, viewModel.Rows[1].Status);
        Assert.False(viewModel.Rows[0].IsSelected);
        Assert.True(viewModel.Rows[1].IsSelected);
        Assert.True(viewModel.AllSelected);
        Assert.Equal(1, viewModel.RemainingUpdates);
        Assert.Contains("1 não iniciado", viewModel.StatusText);
        Assert.Equal(HistoryStatus.Success, Assert.Single(await history.RecentAsync(5)).Status);
    }

    [Fact]
    public Task Each_failed_row_opens_its_own_attempt_and_retry_reviews_only_that_row() => WpfTestThread.Run(async () =>
    {
        var runs = new Queue<ProcessRunResult>([
            new() { ExitCode = unchecked((int)0x8A150010) },
            new() { ExitCode = unchecked((int)0x8A150006), Output = ["Installer failed with exit code: 1603"] },
        ]);
        var winget = new FakeWinGet { Execute = _ => runs.Dequeue() };
        var viewModel = new UpdatesViewModel(winget, new HistoryService(new TestSettings()));
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.AllSelected = true;
        await viewModel.UpdateSelectedCommand.ExecuteAsync(null);
        Assert.Empty(runs);
        Assert.Equal(2, viewModel.BatchFailed);
        Assert.All(viewModel.Rows, row => Assert.True(row.LastAttempt?.IsFailure));

        await viewModel.LoadAttemptHistoryCommand.ExecuteAsync(null);
        Assert.Equal(2, viewModel.AttemptHistory.Count);
        Assert.Equal(1603, viewModel.AttemptHistory.Single(item => item.Id == "Test.Two").InstallerCode);
        Assert.Equal(0x8A150010u, (uint)viewModel.AttemptHistory.Single(item => item.Id == "Test.One").ExitCode!.Value);

        var page = new UpdatesPage { DataContext = viewModel };
        var owner = new Window { Content = page, Width = 1120, Height = 820, ShowInTaskbar = false };
        try
        {
            owner.Show();
            await owner.Dispatcher.InvokeAsync(() => owner.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            var grid = Assert.IsType<DataGrid>(page.FindName("PackagesGrid"));
            string[]? retrySelection = null;
            viewModel.ReviewBatch = packages =>
            {
                retrySelection = packages.Select(package => package.Id).ToArray();
                return false;
            };
            foreach (var (id, close) in new[]
                     { ("Test.One", "Escape"), ("Test.Two", "Button"), ("Test.One", "System"), ("Test.Two", "Retry") })
            {
                var row = Assert.Single(viewModel.Rows, row => row.Id == id);
                grid.ScrollIntoView(row);
                grid.UpdateLayout();
                var opener = Assert.Single(Buttons(grid), button => button.Name == "failureButton" && button.IsVisible &&
                    ReferenceEquals(button.DataContext, row));
                Assert.True(opener.Focusable && opener.IsTabStop);
                Exception? failure = null;
                _ = owner.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = Application.Current.Windows.OfType<UpdateFailureWindow>().Single();
                    try
                    {
                        Assert.Same(owner, dialog.Owner);
                        var model = Assert.IsType<UpdateFailureViewModel>(dialog.DataContext);
                        Assert.Equal(row.Name, model.Name);
                        Assert.Equal("1.0", model.Installed);
                        Assert.Equal("2.0", model.Target);
                        Assert.Contains(id == "Test.One" ? "0x8A150010" : "1603", model.TechnicalCodes);
                        var button = Assert.IsType<Button>(dialog.FindName("CloseButton"));
                        Assert.Same(button, FocusManager.GetFocusedElement(dialog));
                        switch (close)
                        {
                            case "Escape":
                                AccessKeyManager.ProcessKey(PresentationSource.FromVisual(dialog), "\u001b", false);
                                break;
                            case "Button":
                                var peer = new ButtonAutomationPeer(button);
                                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                                break;
                            case "Retry":
                                var retry = Assert.IsType<Button>(dialog.FindName("RetryButton"));
                                Assert.True(retry.IsVisible && retry.IsEnabled);
                                retry.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                                break;
                            default:
                                SystemCommands.CloseWindow(dialog);
                                break;
                        }
                    }
                    catch (Exception ex) { failure = ex; dialog.Close(); }
                    _ = dialog.Dispatcher.InvokeAsync(() =>
                    {
                        if (!dialog.IsVisible) return;
                        failure = new InvalidOperationException($"Dialog did not close via {close}.");
                        dialog.Close();
                    }, DispatcherPriority.SystemIdle);
                }, DispatcherPriority.ApplicationIdle);

                opener.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
                Assert.Same(opener, FocusManager.GetFocusedElement(owner));
            }

            Assert.Equal(new[] { "Test.Two" }, retrySelection);
            Assert.Empty(runs);
        }
        finally { owner.Close(); }
    });

    private static IEnumerable<Button> Buttons(DependencyObject element)
    {
        if (element is Button button) yield return button;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
            foreach (var child in Buttons(VisualTreeHelper.GetChild(element, index))) yield return child;
    }

    private sealed class FakeWinGet : IWinGetService
    {
        public bool Available { get; set; } = true;
        public int Detections { get; private set; }
        public string? ExecutablePath => null;
        public WinGetAvailability? LastDetection { get; private set; }
        public Func<CancellationToken, ProcessRunResult>? Execute { get; set; }

        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default)
        {
            Detections++;
            LastDetection = new WinGetAvailability { IsInstalled = Available };
            return Task.FromResult(LastDetection);
        }

        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetScanResult
            {
                Packages =
                [
                    new WinGetPackage { Name = "Um", Id = "Test.One", InstalledVersion = "1.0", AvailableVersion = "2.0" },
                    new WinGetPackage { Name = "Dois", Id = "Test.Two", InstalledVersion = "1.0", AvailableVersion = "2.0" },
                ],
            });

        public Task<ProcessRunResult> UpgradePackageAsync(
            WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken) =>
            Task.FromResult(Execute!(cancellationToken));
    }
}
