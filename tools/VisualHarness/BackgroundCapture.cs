using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;

namespace VisualHarness;

// Captura da seção "Aplicativos em segundo plano" da página Tweaks.
// --background-fixture: dados SIMULADOS, identificados como fixture, apenas para inspeção visual.
// --background-readonly: leitura real do computador (nenhuma permissão é alterada) com TSV de evidência.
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

        var tweaks = vm.NavItems.Single(item => item.ViewModel is TweaksViewModel);
        tweaks.IsSelected = true;
        var model = (TweaksViewModel)tweaks.ViewModel;
        if (model.RefreshCommand.ExecutionTask is { } refresh) await refresh;
        await Settle(600);

        var section = model.BackgroundApps;
        if (section is not null)
        {
            var inventory = App.Services!.GetRequiredService<IProgramInventoryService>();
            var programs = inventory.GetInstalledProgramsAsync().GetAwaiter().GetResult();
            File.WriteAllLines(Path.Combine(outDir, "background-readonly.tsv"),
            [
                $"status\t{section.Status.Render(LocalizationService.Current.Culture)}",
                $"inventory\t{inventory.GetType().Name}\t{programs.Count}\t{string.Join(", ", programs.Select(program => program.Name))}",
                $"apps\t{section.Visible.Count}",
                "IsPackaged\tFamily\tName\tState\tRunning\tHasStartupEntry",
                .. section.Visible.Select(row => $"{(row.Info.IsPackaged ? 1 : 0)}\t{row.Info.Family}\t{row.Name}\t{row.Info.State}\t{(row.Info.IsRunning ? 1 : 0)}\t{(row.Info.HasStartupEntry ? 1 : 0)}"),
            ]);
        }

        var page = (System.Windows.FrameworkElement)window.Content;
        // Card da seção: pela árvore lógica (sem presenters), sobe até o Border cujo pai é TweaksScroll.
        var list = FindItemsControl(page, "BackgroundAppsList");
        if (list is not null)
        {
            DependencyObject node = list, previous = list;
            while (System.Windows.LogicalTreeHelper.GetParent(node) is { } parent && (parent as FrameworkElement)?.Name != "TweaksScroll")
            {
                previous = node;
                node = parent;
            }
            if (previous is FrameworkElement cardElement)
                SaveFullElement(cardElement, Path.Combine(outDir, $"{tag}-background-apps-card.png"), scale);
        }
        SaveFullElement(page, Path.Combine(outDir, $"{tag}-background-apps-page.png"), scale);
    }

    private static System.Windows.Controls.ItemsControl? FindItemsControl(DependencyObject parent, string name)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is System.Windows.Controls.ItemsControl control && control.Name == name) return control;
            if (FindItemsControl(child, name) is { } found) return found;
        }
        return null;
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

    private sealed class FixtureBackgroundApps : IBackgroundAppsPlatform
    {
        private static readonly string Hash = "9f8e7d6c5v4b3n2m";
        private static PackagedBackgroundApp Package(string name, string? protection = null) =>
            new($"{name}_{Hash}", $"{name}_1.4.2.0_x64__{Hash}", "Contoso Ltd.", protection,
                @"C:\Program Files\WindowsApps\" + $"{name}_1.4.2.0_x64__{Hash}");

        public Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PackagedBackgroundApp>?>(
            [
                Package("Contoso.AlphaStudio"),
                Package("Contoso.BetaSync"),
                Package("Contoso.GammaPlayer"),
                Package("Microsoft.Windows.EssentialComponent", "NonRemovable"),
            ]);

        public BackgroundRunningState ReadRunningState()
        {
            var alpha = Package("Contoso.AlphaStudio");
            return new(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { alpha.FullName },
                [new(@"C:\AuditFixtures\DropboxFixture", "Dropbox.exe")]);
        }

        public BackgroundAppsPolicy ReadPolicy() => BackgroundAppsPolicy.Default;

        public BackgroundAppPermission? ReadPermission(string family) => family switch
        {
            { } value when value.StartsWith("Contoso.BetaSync", StringComparison.OrdinalIgnoreCase) => BackgroundAppPermission.Blocked,
            { } value when value.StartsWith("Contoso.GammaPlayer", StringComparison.OrdinalIgnoreCase) => BackgroundAppPermission.Allowed,
            _ => null,
        };

        public bool WritePermission(string family, BackgroundAppPermission permission) => false;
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
