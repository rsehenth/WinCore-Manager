using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

/// <summary>
/// Etapa 1 pós-RC.22: a seção expansível "Diagnóstico avançado" saiu da página Sensores, com a infraestrutura interna
/// de diagnóstico preservada. Nenhum sensor real é lido.
/// </summary>
public sealed class PostRc22Etapa1SensorsTests
{
    private static SensorPanelViewModel Monitor()
    {
        LocalizationService.Current.Apply(LocalizationService.Portuguese);
        return new SensorPanelViewModel(new HardwareTestScheduler())
        {
            Groups =
            [
                new("cpu", "CPU de teste", [HardwareReading.Create("cpu", "Utilização total", 42d, "fake", DateTimeOffset.Now, "%")]),
                new("disk", "NVMe", [HardwareReading.Create("disk", "Temperatura", 39d, "SMART", DateTimeOffset.Now, "°C")]),
            ],
            Notices = [new("GPU", ReadingState.Unsupported, LocalizationService.Source("Sensors.GpuUsageMissing"))],
        };
    }

    [Theory]
    [InlineData(LocalizationService.Portuguese)]
    [InlineData(LocalizationService.English)]
    public Task Sensors_page_ends_with_the_cards_and_has_no_advanced_diagnostics_section(string language) =>
        WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply(language);
            var panel = new SensorPanel { DataContext = Monitor() };
            var window = new Window { Content = panel, Width = 1060, Height = 620 };
            PostRc22Etapa1.Hide(window);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();

                // Seção removida: sem expansor, sem cabeçalho e sem o conteúdo exclusivo dela.
                Assert.Empty(PostRc22Etapa1.Visuals<Expander>(panel));
                Assert.Null(panel.FindName("AdvancedSection"));
                Assert.Null(panel.FindName("SensorDetailsButton"));
                Assert.Null(panel.FindName("SensorNotices"));
                Assert.Empty(PostRc22Etapa1.Visuals<AdvancedSensorsSettings>(panel));
                var header = LocalizationService.Current["Sensors.Simple.Advanced"];
                var unavailable = LocalizationService.Current["Sensors.Unavailable"];
                Assert.DoesNotContain(PostRc22Etapa1.Visuals<TextBlock>(panel), block => block.IsVisible && block.Text == header);
                Assert.DoesNotContain(PostRc22Etapa1.Visuals<TextBlock>(panel), block => block.IsVisible && block.Text == unavailable);

                // A página termina nos cartões de sensores: o último filho da rolagem é a lista de cartões.
                var groups = Assert.IsType<ItemsControl>(panel.FindName("SensorGroups"));
                Assert.Equal(2, groups.Items.Count);
                var scroll = Assert.IsType<ScrollViewer>(panel.FindName("SensorScroll"));
                var content = Assert.IsType<StackPanel>(scroll.Content);
                Assert.Same(groups, content.Children[^1]);
                Assert.Equal(0, scroll.ScrollableWidth);
                Assert.True(scroll.ExtentHeight > 0);
            }
            finally
            {
                window.Close();
                LocalizationService.Current.Apply(LocalizationService.Portuguese);
            }
        });

    [Theory]
    [InlineData(LocalizationService.Portuguese, AppTheme.Dark, 840, 420)]
    [InlineData(LocalizationService.Portuguese, AppTheme.Light, 1060, 620)]
    [InlineData(LocalizationService.English, AppTheme.Dark, 1060, 620)]
    [InlineData(LocalizationService.English, AppTheme.Light, 1280, 820)]
    public Task Sensors_page_bottom_has_no_residual_space(string language, AppTheme theme, double width, double height) =>
        WpfTestThread.Run(async () =>
        {
            var original = ThemeResources.Current;
            ThemeResources.Install(Application.Current.Resources, theme);
            LocalizationService.Current.Apply(language);
            var panel = new SensorPanel { DataContext = Monitor() };
            VisualTreeHelper.SetRootDpi(panel, new DpiScale(1.25, 1.25));
            try
            {
                var window = new Window { Content = panel, Width = width, Height = height };
                PostRc22Etapa1.Hide(window);
                window.Show();
                try
                {
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    var scroll = Assert.IsType<ScrollViewer>(panel.FindName("SensorScroll"));
                    scroll.ScrollToEnd();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();

                    // A rolagem chega ao fim e o último cartão encosta no rodapé: a diferença é só o preenchimento
                    // inferior da página, nunca o espaço de uma seção expansível removida.
                    var groups = Assert.IsType<ItemsControl>(panel.FindName("SensorGroups"));
                    var last = (FrameworkElement)groups.ItemContainerGenerator.ContainerFromIndex(groups.Items.Count - 1);
                    Assert.NotNull(last);
                    var content = (FrameworkElement)scroll.Content;
                    var lastBottom = last.TranslatePoint(new Point(0, last.ActualHeight), content).Y;
                    var trailing = scroll.ExtentHeight - lastBottom;
                    // Tolerância de arredondamento do layout: nunca uma faixa vazia grande no fim da página.
                    Assert.InRange(trailing, -1, 40);

                    if (Environment.GetEnvironmentVariable("WINCORE_SENSORS_VISUAL_DIR") is { Length: > 0 } directory)
                    {
                        Directory.CreateDirectory(directory);
                        var bitmap = new RenderTargetBitmap((int)(panel.ActualWidth * 1.25), (int)(panel.ActualHeight * 1.25),
                            96 * 1.25, 96 * 1.25, PixelFormats.Pbgra32);
                        bitmap.Render(panel);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using var stream = File.Create(Path.Combine(directory,
                            $"sensors-{language}-{theme}-{(int)width}x{(int)height}-bottom.png"));
                        encoder.Save(stream);
                    }
                }
                finally { window.Close(); }
            }
            finally
            {
                ThemeResources.Install(Application.Current.Resources, original);
                LocalizationService.Current.Apply(LocalizationService.Portuguese);
            }
        });

    [Fact]
    public Task Sensors_page_keeps_pause_disk_health_and_the_diagnostics_infrastructure() =>
        WpfTestThread.Run(async () =>
        {
            using var store = new TemporaryStore();
            var advanced = new AdvancedSensors(new FunctionalStateStore(store.Path), new OfflineEndpoint(), new NoSetup());
            var placeholder = new TestSettings();
            var settings = new SettingsViewModel(placeholder, new FakeHistoryService(),
                new StartupPresentationTests.OfflineWinGet(), theme: null,
                advanced: new AdvancedSensorsViewModel(advanced, new NoNavigation()),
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

    [Fact]
    public void Sensors_page_source_has_no_reference_to_the_removed_section()
    {
        var xaml = File.ReadAllText(Path.Combine(PostRc22Etapa1.SourceRoot(), "Views", "SensorPanel.xaml"));
        Assert.DoesNotContain("Sensors.Simple.Advanced", xaml);
        Assert.DoesNotContain("AdvancedSection", xaml);
        Assert.DoesNotContain("AdvancedSensorsSettings", xaml);
        Assert.DoesNotContain("SensorDetailsButton", xaml);
        Assert.DoesNotContain("SensorNotices", xaml);
        // O restante da página continua intacto.
        Assert.Contains("SensorPauseButton", xaml);
        Assert.Contains("Sensors.DiskDetails", xaml);
        Assert.Contains("SensorGroups", xaml);
        Assert.Contains("ThermalAlertSection", xaml);
    }

    [Fact]
    public void Sensor_model_keeps_shared_diagnostics_resources()
    {
        var directory = Path.Combine(PostRc22Etapa1.SourceRoot(), "Localization");
        var portuguese = System.Xml.Linq.XDocument.Load(Path.Combine(directory, "Strings.resx")).Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => element.Element("value")!.Value);
        // Recursos compartilhados da infraestrutura de diagnóstico não foram removidos.
        Assert.True(portuguese.ContainsKey("Sensors.Simple.Advanced"));
        Assert.True(portuguese.ContainsKey("Advanced.Title"));
        Assert.True(portuguese.ContainsKey("Sensors.DiskDetails"));
        // A coleta de indisponibilidades continua publicada pelo modelo.
        Assert.NotNull(new SensorPanelViewModel(new HardwareTestScheduler()).Notices);
    }

    private sealed class TemporaryStore : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "WinCore.PostRc22." + Guid.NewGuid().ToString("N"));

        public TemporaryStore() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class NoNavigation : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => false;
        public bool OpenFileLocation(string path) => false;
    }

    private sealed class OfflineEndpoint : IAdvancedSensorEndpoint
    {
        public (PawnIoAvailability, string?) DetectPawnIo() => (PawnIoAvailability.Missing, null);
        public Task<SensorHostResult> ReadAsync(CancellationToken token) =>
            Task.FromResult(new SensorHostResult(SensorConnection.Unavailable));
    }

    private sealed class NoSetup : IAdvancedSetupProvider
    {
        public Task<AdvancedSetupResult> ApplyAsync(AdvancedAction action, CancellationToken token) =>
            Task.FromResult(AdvancedSetupResult.Deferred);
    }
}
