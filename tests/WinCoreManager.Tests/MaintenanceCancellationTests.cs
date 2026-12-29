using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests;

public class MaintenanceCancellationTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
    [Fact]
    public void Somente_verificacoes_somente_leitura_podem_ser_encerradas() =>
        Assert.Equal(["dism_analyzecomponentstore", "dism_checkhealth", "dism_scanhealth", "sfc_verifyonly", "wmi_verifyrepository"],
            MaintenanceService.Tools.Where(tool => tool.SafeToTerminate).Select(tool => tool.Key).Order(StringComparer.Ordinal));

    [Fact]
    public void Reparos_sao_interrompiveis_apenas_por_cancelamento_do_usuario()
    {
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "sfc_scannow").UserCancellable);
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "dism_restorehealth").UserCancellable);
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "dism_restorehealth_local").UserCancellable);
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "dism_startcomponentcleanup").UserCancellable);
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "dism_analyzecomponentstore").UserCancellable);
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "sfc_verifyonly").UserCancellable);
        Assert.False(MaintenanceService.Tools.First(t => t.Key == "chkdsk_scan").UserCancellable);
        Assert.False(MaintenanceService.Tools.First(t => t.Key == "flushdns").UserCancellable);
        Assert.False(MaintenanceService.Tools.First(t => t.Key == "winsock_reset").UserCancellable);
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "wmi_verifyrepository").UserCancellable);
        Assert.False(MaintenanceService.Tools.First(t => t.Key == "wmi_verifyrepository").ConfirmTermination);

        // A confirmação com aviso existe somente para reparos e limpeza que alteram o Windows.
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "sfc_scannow").ConfirmTermination);
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "dism_restorehealth").ConfirmTermination);
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "dism_restorehealth_local").ConfirmTermination);
        Assert.True(MaintenanceService.Tools.First(t => t.Key == "dism_startcomponentcleanup").ConfirmTermination);
        Assert.False(MaintenanceService.Tools.First(t => t.Key == "dism_analyzecomponentstore").ConfirmTermination);
        Assert.False(MaintenanceService.Tools.First(t => t.Key == "sfc_verifyonly").ConfirmTermination);
    }

    [Fact]
    public void Carencia_apos_cancelamento_de_manutencao_e_curta()
    {
        // O encerramento é ativo e confirmado; a carência só cobre a observação da saída.
        Assert.Equal(TimeSpan.FromSeconds(5), ProcessObservationPolicy.Maintenance.AfterCancellation);
    }

    [Fact]
    public Task Cancelar_responde_na_hora_e_mantem_a_espera_visivel_ate_a_etapa_terminar() => WpfTestThread.Run(async () =>
    {
        var service = new MaintenanceService(new HistoryService(new TestSettings()));
        var release = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = CancellationToken.None;
        service.ExecutorOverride = (_, _, cancellation) => { token = cancellation; return release.Task; };
        var sounds = new StableEtapa09eTests.CountingSounds();
        var model = new MaintenanceViewModel(service, sounds);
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
            Assert.Equal(Localization.LocalizationService.Current["UI.Cancel"], button.Content);
            Assert.True(button.IsVisible && button.IsEnabled);
            Assert.Contains("00:00", detail.Text);
            Assert.Equal(Localization.LocalizationService.Current["Maintenance.WaitingForOutput"], model.LastActivityText);
            Assert.True(model.ProgressIndeterminate);

            model.CancelCommand.Execute(null);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            Assert.True(token.IsCancellationRequested);
            Assert.False(button.IsEnabled);
            Assert.Equal(Localization.LocalizationService.Current["Maintenance.Cancelling"], button.Content);
            Assert.NotEmpty(detail.Text);
            Assert.DoesNotContain("00:00", detail.Text);

            release.SetResult(new ProcessRunResult { ExitCode = -1, Cancelled = true });
            await run;
            Assert.False(model.IsRunning);
            Assert.Equal(0, sounds.Completions);
            Assert.Empty(model.OperationDetail);
        }
        finally
        {
            release.TrySetResult(new ProcessRunResult { ExitCode = -1, Cancelled = true });
            window.Close();
        }
    });

    [Fact]
    public Task Completed_maintenance_command_requests_one_sound() => WpfTestThread.Run(async () =>
    {
        var service = new MaintenanceService(new FakeHistoryService())
        {
            ExecutorOverride = (_, _, _) => Task.FromResult(new ProcessRunResult { ExitCode = 0 }),
        };
        var sounds = new StableEtapa09eTests.CountingSounds();
        var model = new MaintenanceViewModel(service, sounds) { ConfirmHandler = _ => Task.FromResult(true) };
        await model.RunToolCommand.ExecuteAsync(MaintenanceService.Tools.Single(tool => tool.Key == "flushdns"));
        Assert.Equal(1, sounds.Completions);
    });

    [Fact]
    public Task Recibo_de_manutencao_e_liberado_quando_cancelamento_observa_a_saida() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var store = new WinGetInterruptionStore(NewDirectory());
        var history = new HistoryService(settings);
        var service = new MaintenanceService(history);
        var release = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.ExecutorOverride = (_, _, _) => release.Task;
        var model = new MaintenanceViewModel(service);
        PackageChangeReservation? captured = null;
        model.TryReservePackageChange = (PackageChangeKind kind, string target, out PackageChangeReservation? reservation) =>
        {
            reservation = new PackageChangeReservation(store.BeginExternal(kind, target), () => { });
            captured = reservation;
            return true;
        };
        model.ConfirmHandler = _ => Task.FromResult(true);

        var run = model.RunToolCommand.ExecuteAsync(MaintenanceService.Tools.First(t => t.Key == "sfc_scannow"));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.NotNull(captured);
        // Identidade do processo "capturada" e persistida: prova de propriedade do processo iniciado.
        captured!.Control.PersistRoot = _ => { };
        captured.Control.RootIdentity = new WinGetProcessIdentity(4_000_001, 12_345);
        Assert.True(store.HasReceipt);

        release.SetResult(new ProcessRunResult
        {
            ExitCode = -1,
            HasExitCode = true,
            Cancelled = true,
            Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible),
        });
        await run;

        // Resultado real registrado no histórico e recibo liberado: nenhum bloqueio global remanescente.
        var record = Assert.Single(await history.RecentAsync(1));
        Assert.Equal(HistoryStatus.Cancelled, record.Status);
        Assert.True(captured.Control.IdentityPersisted);
        Assert.False(store.HasReceipt);
    });

    [Fact]
    public Task Rc20_repair_cannot_be_terminated_without_a_confirmation_handler() => WpfTestThread.Run(async () =>
    {
        var service = new MaintenanceService(new HistoryService(new TestSettings()));
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<ProcessRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.ExecutorOverride = (_, _, token) =>
        {
            started.SetResult(token);
            return finish.Task;
        };
        var model = new MaintenanceViewModel(service) { ConfirmHandler = _ => Task.FromResult(true) };
        var run = model.RunToolCommand.ExecuteAsync(MaintenanceService.Tools.Single(tool => tool.Key == "sfc_scannow"));
        try
        {
            var token = await started.Task;
            await model.CancelCommand.ExecuteAsync(null);
            Assert.False(token.IsCancellationRequested);
            Assert.True(model.IsRunning);
        }
        finally
        {
            finish.TrySetResult(new ProcessRunResult());
            await run;
        }
    });

    [Fact]
    public Task Recibo_de_manutencao_permanece_enquanto_a_saida_nao_e_conclusiva() => WpfTestThread.Run(async () =>
    {
        var settings = new TestSettings();
        var store = new WinGetInterruptionStore(NewDirectory());
        var history = new HistoryService(settings);
        var service = new MaintenanceService(history);
        service.ExecutorOverride = (_, _, _) => Task.FromResult(new ProcessRunResult
        {
            Interrupted = true,
            HasExitCode = false,
        });
        var model = new MaintenanceViewModel(service);
        PackageChangeReservation? captured = null;
        model.TryReservePackageChange = (PackageChangeKind kind, string target, out PackageChangeReservation? reservation) =>
        {
            reservation = new PackageChangeReservation(store.BeginExternal(kind, target), () => { });
            captured = reservation;
            return true;
        };
        model.ConfirmHandler = _ => Task.FromResult(true);

        var run = model.RunToolCommand.ExecuteAsync(MaintenanceService.Tools.First(t => t.Key == "sfc_scannow"));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.NotNull(captured);
        captured!.Control.PersistRoot = _ => { };
        captured.Control.RootIdentity = new WinGetProcessIdentity(4_000_002, 12_345);

        await run;

        // O processo pode ainda estar vivo: o recibo permanece como caso legítimo de recuperação
        // e a reconciliação automática o resolve quando a saída for observada.
        var record = Assert.Single(await history.RecentAsync(1));
        Assert.Equal(HistoryStatus.Interrupted, record.Status);
        Assert.True(store.HasReceipt);
    });

    private string NewDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"wincore-maint-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        _tempDirs.Add(root);
        return root;
    }
}
