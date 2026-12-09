using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// A seção "Aplicativos em segundo plano" saiu da interface de Tweaks na pós-RC.22.
// O inventário continua no produto, arquivado para uma versão futura. Este capture mantém apenas
// a sonda de leitura real (nenhuma permissão é alterada) e a página de Tweaks vigente.
internal static partial class Program
{
    private static async Task CaptureBackgroundApps(MainWindow window, MainViewModel vm, string outDir, string tag, double scale)
    {
        if (Args.ContainsKey("background-probe"))
        {
            var probe = new WindowsBackgroundAppsPlatform();
            var policy = probe.ReadPolicy();
            var running = probe.ReadRunningState();
            var start = new System.Diagnostics.ProcessStartInfo(
                System.IO.Path.Combine(Environment.SystemDirectory, "dsregcmd.exe"), "/status");
            using var deadline = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(System.Threading.CancellationToken.None);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            var run = WinCoreManager.Services.ProcessRunner.RunAsync(start, cancellationToken: deadline.Token).GetAwaiter().GetResult();
            var raw = string.Join("", run.Output);
            var visible = new System.Text.StringBuilder();
            foreach (var ch in raw.Take(400))
            {
                visible.Append(char.IsControl(ch) ? $"<{(int)ch:X2}>" : ch);
            }
            File.WriteAllLines(Path.Combine(outDir, "background-probe.txt"),
            [
                $"ManagedEnvironment: {policy.ManagedEnvironment}",
                $"LetAppsRunInBackground: {policy.LetAppsRunInBackground?.ToString() ?? "(ausente)"}",
                $"MdmLetAppsRunInBackground: {policy.MdmLetAppsRunInBackground?.ToString() ?? "(ausente)"}",
                $"GlobalDisabled: {policy.GlobalDisabled}",
                $"ForceAllow: {policy.ForceAllow.Count} ForceDeny: {policy.ForceDeny.Count}",
                $"Processos: {running.Processes.Count}",
                $"dsregcmd: StartFailed={run.StartFailed} HasExitCode={run.HasExitCode} ExitCode={run.ExitCode} Interrupted={run.Interrupted}",
                $"dsregcmd linhas: {run.Output.Count} chars: {raw.Length}",
                $"dsregcmd head: {visible}",
            ]);
            return;
        }

        using var bindingLog = new TextWriterTraceListener(Path.Combine(outDir, "bindings.log"));
        var bindings = PresentationTraceSources.DataBindingSource;
        bindings.Switch.Level = SourceLevels.Warning;
        bindings.Listeners.Add(bindingLog);
        try { await CaptureBackgroundPageAsync(window, vm, outDir, tag, scale); }
        finally
        {
            bindings.Listeners.Remove(bindingLog);
            bindingLog.Flush();
        }
    }

    private static async Task CaptureBackgroundPageAsync(MainWindow window, MainViewModel vm, string outDir, string tag, double scale)
    {
        var tweaks = vm.NavItems.Single(item => item.ViewModel is TweaksViewModel);
        tweaks.IsSelected = true;
        var model = (TweaksViewModel)tweaks.ViewModel;
        await model.OpenAsync();
        await Settle(600);

        // Evidence that the archived inventory exists but is never queried by the page.
        var section = model.BackgroundApps;
        File.WriteAllLines(Path.Combine(outDir, "background-readonly.tsv"),
        [
            $"page\tremoved",
            $"model\t{(section is null ? "absent" : "archived")}",
            $"loading\t{(section?.IsLoading == true ? "yes" : "no")}",
            $"busy\t{(model.IsBusy ? "yes" : "no")}",
            $"rows\t{section?.Visible.Count ?? 0}",
        ]);

        var page = Descendants<TweaksPage>(window).Single();
        var scroll = (ScrollViewer)page.FindName("TweaksScroll");
        scroll.ScrollToTop();
        await Settle(160);
        Shot(window, Path.Combine(outDir, $"{tag}-tweaks-page.png"), scale);
        if (page.FindName("OptimizationOptions") is ItemsControl options)
        {
            window.UpdateLayout();
            var first = options.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement
                ?? Descendants<ContentPresenter>(options).FirstOrDefault();
            if (first is not null)
            {
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + first.TranslatePoint(new Point(), scroll).Y - 8);
                await Settle(160);
                Shot(window, Path.Combine(outDir, $"{tag}-tweaks-settings.png"), scale);
            }
        }
    }

    /// <summary>Renderiza o elemento inteiro, inclusive o que está fora da área rolável (port de Rc3Capture).</summary>
    private static void SaveFullElement(FrameworkElement element, string file, double scale)
    {
        element.UpdateLayout();
        var area = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
        // O VisualBrush enxerga o deslocamento do elemento no pai; a Viewbox absoluta compensa.
        var offset = System.Windows.Media.VisualTreeHelper.GetOffset(element);
        var drawing = new System.Windows.Media.DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle((System.Windows.Media.Brush)Application.Current.FindResource("WindowBgBrush"), null, area);
            context.DrawRectangle(new System.Windows.Media.VisualBrush(element)
            {
                Stretch = System.Windows.Media.Stretch.None,
                AlignmentX = System.Windows.Media.AlignmentX.Left,
                AlignmentY = System.Windows.Media.AlignmentY.Top,
                ViewboxUnits = System.Windows.Media.BrushMappingMode.Absolute,
                Viewbox = new Rect(offset.X, offset.Y, area.Width, area.Height),
                ViewportUnits = System.Windows.Media.BrushMappingMode.Absolute,
                Viewport = area,
            }, null, area);
        }
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(area.Width * scale),
            (int)Math.Ceiling(area.Height * scale), 96 * scale, 96 * scale, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
    // Fixtures de inventário: mantêm a infraestrutura interna disponível para uma recuperação futura
    // da seção "Aplicativos em segundo plano". Nada aqui toca na interface atual.
    private sealed class FixtureBackgroundApps : IBackgroundAppsPlatform
    {
        private const string PublisherId = "8wekyb3d8bbwe";
        internal const string Weather = "Microsoft.BingWeather_" + PublisherId;
        private readonly Dictionary<string, BackgroundAppPermission> _preferences = new(StringComparer.OrdinalIgnoreCase);

        public bool SupportsDirectPreference => !Args.ContainsKey("background-view-only");

        private static PackagedBackgroundApp Package(string family, BackgroundAppRuntime runtime, string? protection = null)
        {
            var fullName = $"{family.Split('_')[0]}_1.4.2.0_x64__{PublisherId}";
            return new(family, fullName, "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US",
                protection, @"C:\VisualFixture\WindowsApps\" + fullName) { Runtime = runtime };
        }

        public Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PackagedBackgroundApp>?>(
            [
                Package(Weather, BackgroundAppRuntime.Uwp),
                Package("Microsoft.WindowsCalculator_" + PublisherId, BackgroundAppRuntime.Uwp),
                Package("Microsoft.WindowsCamera_" + PublisherId, BackgroundAppRuntime.Uwp),
                Package("Microsoft.WindowsFeedbackHub_" + PublisherId, BackgroundAppRuntime.Uwp),
                Package("Microsoft.WindowsSoundRecorder_" + PublisherId, BackgroundAppRuntime.Uwp, "NonRemovable"),
                Package("Microsoft.Paint_" + PublisherId, BackgroundAppRuntime.PackagedDesktop),
            ]);

        public BackgroundRunningState ReadRunningState() => BackgroundRunningState.Empty;

        public BackgroundAppsPolicy ReadPolicy(CancellationToken token = default) =>
            BackgroundAppsPolicy.Default with { ForceDeny = new HashSet<string> { "Microsoft.WindowsFeedbackHub_" + PublisherId } };

        internal BackgroundAppPermission? Permission(string family) =>
            _preferences.TryGetValue(family, out var value) ? value : null;

        public BackgroundAppPermission? ReadPermission(string family) => Permission(family);

        public bool WritePermission(string family, BackgroundAppPermission permission)
        {
            if (permission == BackgroundAppPermission.ManagedByWindows) _preferences.Remove(family);
            else _preferences[family] = permission;
            return true;
        }
    }

    private sealed class FixtureBackgroundPrograms : IProgramInventoryService
    {
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>(
            [
                new()
                {
                    Name = "Dropbox (fixture)", Publisher = "Dropbox", DisplayVersion = "1.0.0",
                    Kind = ProgramKind.Executable, InstallLocation = @"C:\AuditFixtures\DropboxFixture",
                    UninstallString = @"C:\AuditFixtures\NonExistentUninstaller.exe",
                },
            ]);
    }

    private sealed class FixtureBackgroundStartup : IStartupInventory
    {
        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new StartupInventoryResult(
            [
                new StartupEntry("fixture-dropbox", "Dropbox (fixture)", "Dropbox", StartupSource.UserRun, StartupStatus.Enabled,
                    @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", @"C:\AuditFixtures\DropboxFixture\Dropbox.exe",
                    "/autostart", "Resolvido (fixture)"),
            ], []));
    }
}
