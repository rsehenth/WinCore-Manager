using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinCore.SensorClient;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>Utilitários compartilhados pelas regressões da Etapa 1 pós-RC.22.</summary>
internal static class PostRc22Etapa1
{
    internal static void Hide(Window window)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Opacity = 0;
        window.Left = -4500;
    }

    internal static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WinCoreManager.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "src", "WinCoreManager");
    }

    internal static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Visuals<T>(child)) yield return nested;
        }
    }
}

public sealed partial class HardwareSensorTests
{
    [Fact]
    public Task Sensors_page_keeps_pause_disk_health_and_the_diagnostics_infrastructure() =>
        WpfTestThread.Run(async () =>
        {
            using var store = new SensorTemporaryStore();
            var advanced = new AdvancedSensors(new FunctionalStateStore(store.Path), new SensorOfflineEndpoint(), new SensorNoSetup());
            var placeholder = new TestSettings();
            var settings = new SettingsViewModel(placeholder, new FakeHistoryService(),
                new StartupPresentationTests.OfflineWinGet(), theme: null,
                advanced: new AdvancedSensorsViewModel(advanced, new SensorNoNavigation()),
                selfUpdate: new SelfUpdateViewModel(placeholder, StartupPresentationTests.NoReleaseChecks,
                    GitHubReleases.InstalledVersion, placeholder.DataDirectory));
            var main = StartupPresentationTests.CreateFixtureMain(settings);
            var window = new MainWindow(main) { Width = 1060, Height = 620 };
            PostRc22Etapa1.Hide(window);
            try
            {
                window.Show();
                main.OpenSensors();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                var panel = Assert.Single(StartupPresentationTests.Descendants<SensorPanel>(window));

                // A infraestrutura interna de diagnóstico continua ligada ao modelo, agora sem bloco visual.
                Assert.NotNull(main.Sensors.Advanced);
                Assert.Same(settings.Advanced, main.Sensors.Advanced);
                Assert.Empty(PostRc22Etapa1.Visuals<AdvancedSensorsSettings>(panel));
                // A aquisição de temperatura da CPU continua usando o SensorHost fora de uma sessão elevada.
                Assert.IsType<HostTemperatures>(WindowsSensorFactory.CpuTemperature(advanced, elevated: false));

                // Pausar continua na página e comanda o modelo.
                var pause = Assert.IsType<Button>(panel.FindName("SensorPauseButton"));
                Assert.True(pause.IsEnabled && pause.Focusable);
                var label = main.Sensors.PauseLabel;
                pause.Command.Execute(null);
                Assert.NotEqual(label, main.Sensors.PauseLabel);
                pause.Command.Execute(null);
                Assert.Equal(label, main.Sensors.PauseLabel);

                // Alertas térmicos e indisponibilidades seguem no modelo compartilhado.
                Assert.NotNull(main.Sensors.ThermalAlerts);
                Assert.NotNull(main.Sensors.Notices);

                // Saúde dos Discos abre o modal sobre Sensores: sem navegar, sem mexer na telemetria e devolvendo o foco.
                var disks = PostRc22Etapa1.Visuals<Button>(panel).Single(button =>
                    Equals(button.Content, LocalizationService.Current["Sensors.DiskDetails"]));
                var (diskModel, _) = DiskHealthModalTests.Model();
                panel.DiskModel = () => diskModel;
                var sensors = main.Sensors;
                var pauseLabel = sensors.PauseLabel;
                Assert.True(disks.Focus());
                DiskHealthWindow? modal = null;
                _ = window.Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(300);
                    modal = Application.Current.Windows.OfType<DiskHealthWindow>().Single();
                    Assert.Same(window, modal.Owner);
                    Assert.Same(main.Sensors, main.CurrentViewModel);
                    modal.Close();
                }, DispatcherPriority.Background);
                disks.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.NotNull(modal);
                Assert.Same(sensors, main.CurrentViewModel);
                Assert.False(main.Maintenance.DiskHealthRequested);
                Assert.Equal(pauseLabel, sensors.PauseLabel);
                Assert.Same(panel, Assert.Single(StartupPresentationTests.Descendants<SensorPanel>(window)));
                Assert.Same(disks, FocusManager.GetFocusedElement(window));
                Assert.False(DiskHealthWindow.IsOpen);

                // O acesso pela seção Manutenção continua existindo.
                main.OpenDiskHealth();
                Assert.Same(main.Maintenance, main.CurrentViewModel);
                Assert.True(main.Maintenance.DiskHealthRequested);
            }
            finally { window.Close(); }
        });

    private sealed class SensorTemporaryStore : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "WinCore.PostRc22." + Guid.NewGuid().ToString("N"));

        public SensorTemporaryStore() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class SensorNoNavigation : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }

    private sealed class SensorOfflineEndpoint : IAdvancedSensorEndpoint
    {
        public (PawnIoAvailability, string?) DetectPawnIo() => (PawnIoAvailability.Missing, null);
        public Task<SensorHostResult> ReadAsync(CancellationToken token) =>
            Task.FromResult(new SensorHostResult(SensorConnection.Unavailable));
    }

    private sealed class SensorNoSetup : IAdvancedSetupProvider
    {
        public Task<AdvancedSetupResult> ApplyAsync(AdvancedAction action, CancellationToken token) =>
            Task.FromResult(AdvancedSetupResult.Deferred);
    }
}
