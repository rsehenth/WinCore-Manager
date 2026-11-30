using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests;

public class MaintenanceCancellationTests
{
    [Fact]
    public void Somente_verificacoes_somente_leitura_podem_ser_encerradas() =>
        Assert.Equal(["dism_checkhealth", "dism_scanhealth", "sfc_verifyonly"],
            MaintenanceService.Tools.Where(tool => tool.SafeToTerminate).Select(tool => tool.Key).Order(StringComparer.Ordinal));

    [Fact]
    public Task Cancelar_responde_na_hora_e_mantem_a_espera_visivel_ate_a_etapa_terminar() => WpfTestThread.Run(async () =>
    {
        var service = new MaintenanceService(new HistoryService(new TestSettings()));
        var release = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = CancellationToken.None;
        service.ExecutorOverride = (_, _, cancellation) => { token = cancellation; return release.Task; };
        var model = new MaintenanceViewModel(service);
        var page = new MaintenancePage { DataContext = model };
        var window = new Window { Content = page, Width = 1000, Height = 700, ShowInTaskbar = false, Opacity = 0 };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            model.ConfirmHandler = _ => Task.FromResult(true); // a página instala o diálogo real ao carregar
            var button = Assert.IsType<Button>(page.FindName("CancelButton"));
            var detail = Assert.IsType<TextBlock>(page.FindName("OperationDetailText"));

            var run = model.RunToolCommand.ExecuteAsync(MaintenanceService.Tools.First(tool => tool.Key == "dism_scanhealth"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(LocalizationService.Current["UI.Cancel"], button.Content);
            Assert.True(button.IsVisible && button.IsEnabled);
            Assert.Contains("00:00:00", detail.Text);

            model.CancelCommand.Execute(null);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            Assert.True(token.IsCancellationRequested);
            Assert.False(button.IsEnabled);
            Assert.Equal(LocalizationService.Current["Maintenance.Cancelling"], button.Content);
            Assert.NotEmpty(detail.Text);
            Assert.DoesNotContain("00:00:00", detail.Text);

            release.SetResult(new ProcessRunResult { ExitCode = -1, Cancelled = true });
            await run;
            Assert.False(model.IsRunning);
            Assert.Empty(model.OperationDetail);
        }
        finally
        {
            release.TrySetResult(new ProcessRunResult { ExitCode = -1, Cancelled = true });
            window.Close();
        }
    });
}
