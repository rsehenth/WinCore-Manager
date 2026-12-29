using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// Capturas dos estados de Manutenção com saída sintética: nenhuma ferramenta do Windows é executada.
internal static partial class Program
{
    private static void ConfigureMaintenanceCapture(IServiceCollection services)
    {
        services.AddSingleton<MaintenanceFixture>();
        services.AddSingleton(sp => new MaintenanceService(sp.GetRequiredService<IHistoryService>())
        {
            ExecutorOverride = sp.GetRequiredService<MaintenanceFixture>().ExecuteAsync,
        });
        services.AddSingleton(sp => new MaintenanceViewModel(sp.GetRequiredService<MaintenanceService>(),
            new WindowsEventsViewModel(() => Task.FromResult(new WindowsEventsResult([], [], false)))));
    }

    private static async Task CaptureMaintenanceAsync(MainWindow window, MainViewModel main, string directory, string tag, double scale)
    {
        var maintenance = main.Maintenance;
        var fixture = App.Services.GetRequiredService<MaintenanceFixture>();
        main.NavItems.Single(item => ReferenceEquals(item.ViewModel, maintenance)).IsSelected = true;
        await Settle(900);
        var page = Descendants<MaintenancePage>(window).Single();
        var scroll = (ScrollViewer)page.FindName("PageScroll");

        async Task ShotAsync(string name, double offset = 0)
        {
            scroll.ScrollToVerticalOffset(offset);
            await Settle(350);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{name}.png"), scale);
        }

        if (Args.GetValueOrDefault("local-source") is { Length: > 0 } sources)
        {
            await CaptureLocalSourceAsync(window, maintenance, page, sources, directory, tag, scale);
            return;
        }

        async Task RunAsync(string tool, int code, params string[] output)
        {
            maintenance.ConfirmHandler = _ => Task.FromResult(true);
            fixture.Enqueue(new ProcessRunResult { ExitCode = code, Output = [.. output] });
            await maintenance.RunToolCommand.ExecuteAsync(maintenance.Tools.Single(candidate => candidate.Key == tool));
        }

        async Task<TaskCompletionSource<ProcessRunResult>> HoldAsync()
        {
            var started = new TaskCompletionSource();
            var finish = new TaskCompletionSource<ProcessRunResult>();
            fixture.Enqueue(_ => { started.TrySetResult(); return finish.Task; });
            await Task.Yield();
            return finish;
        }

        await ShotAsync("01-inicio");
        await ShotAsync("02-ferramentas", 420);
        await ShotAsync("03-ferramentas-fim", 1100);
        await ShotAsync("03b-fim-da-pagina", 1650);

        var finish = await HoldAsync();
        maintenance.ConfirmHandler = _ => Task.FromResult(true);
        var run = maintenance.RunToolCommand.ExecuteAsync(maintenance.Tools.Single(tool => tool.Key == "sfc_scannow"));
        await Settle(1200);
        await ShotAsync("04-executando");
        finish.SetResult(new ProcessRunResult { Output = ["Windows Resource Protection did not find any integrity violations."] });
        await run;
        await ShotAsync("05-sem-problemas");

        await RunAsync("dism_checkhealth", 0, "The component store is repairable.", "The operation completed successfully.");
        await ShotAsync("06-problemas");
        await RunAsync("sfc_scannow", 0, "Windows Resource Protection found corrupt files and successfully repaired them.");
        await ShotAsync("07-corrigido");
        await RunAsync("dism_restorehealth", 1, "Error: 0x800f081f", "Total Detected Corruption: 2", "Total Repaired Corruption: 1");
        await ShotAsync("08-parcial");
        await RunAsync("dism_restorehealth", unchecked((int)0x800f081f), "The source files could not be found.");
        await ShotAsync("09-falha");
        await RunAsync("dism_restorehealth", 3010, "The restore operation completed successfully.");
        await ShotAsync("10-reiniciar");
        await RunAsync("flushdns", 0, "Windows IP Configuration");
        await ShotAsync("11-inconclusivo");
        finish = await HoldAsync();
        maintenance.ConfirmHandler = _ => Task.FromResult(true);
        run = maintenance.RunToolCommand.ExecuteAsync(maintenance.Tools.Single(tool => tool.Key == "sfc_verifyonly"));
        await Settle(200);
        await maintenance.CancelCommand.ExecuteAsync(null);
        await ShotAsync("12-cancelando");
        finish.SetResult(new ProcessRunResult { Cancelled = true });
        await run;
        await ShotAsync("13-cancelado");

        fixture.Enqueue(new ProcessRunResult { Output = ["The restore operation completed successfully."] });
        finish = new TaskCompletionSource<ProcessRunResult>();
        var second = finish;
        fixture.Enqueue(_ => second.Task);
        maintenance.ConfirmHandler = _ => Task.FromResult(true);
        run = maintenance.RunFullRepairCommand.ExecuteAsync(null);
        await Settle(900);
        await ShotAsync("14-reparo-completo-executando");
        finish.SetResult(new ProcessRunResult { ExitCode = 1, Output = ["Windows Resource Protection found corrupt files but was unable to fix some of them."] });
        await run;
        await ShotAsync("15-reparo-completo-resultado");
        await ShotAsync("16-reparo-completo-rolado", 330);

        maintenance.IsLogExpanded = true;
        await Settle(300);
        ((FrameworkElement)page.FindName("LogPanel")).BringIntoView();
        await Settle(300);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-17-registro.png"), scale);
        maintenance.IsLogExpanded = false;
        await ShotAsync("18-cartoes-com-estado", 560);
    }

    // Lê imagens sintéticas (.wim) da pasta indicada e mostra as confirmações; toda confirmação é recusada, então nada é executado.
    private static async Task CaptureLocalSourceAsync(MainWindow window, MaintenanceViewModel maintenance, MaintenancePage page, string sources, string directory, string tag, double scale)
    {
        var expander = (Expander)page.FindName("DismLocalSourceExpander");
        expander.IsExpanded = true;

        async Task DialogAsync(string name, Func<Task> run)
        {
            WinCoreManager.Models.MaintenanceConfirmationRequest? request = null;
            maintenance.ConfirmHandler = value => { request = value; return Task.FromResult(false); };
            await run();
            if (request is null) throw new InvalidOperationException($"No confirmation was requested: {name}.");
            var dialog = new MaintenanceConfirmDialog(request) { Owner = window };
            dialog.Show();
            await Settle(700);
            Shot((FrameworkElement)dialog.Content, Path.Combine(directory, $"{tag}-dialogo-{name}.png"), scale);
            dialog.Close();
        }

        foreach (var file in Directory.EnumerateFiles(sources, "*.wim").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            maintenance.LocalSourcePath = file;
            maintenance.InspectLocalSourceCommand.Execute(null);
            await Settle(300);
            expander.BringIntoView();
            await Settle(400);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-fonte-{name}.png"), scale);
            if (maintenance.RunDismLocalCommand.CanExecute(null))
                await DialogAsync($"fonte-{name}", () => maintenance.RunDismLocalCommand.ExecuteAsync(null));
        }

        foreach (var key in new[] { "dism_startcomponentcleanup", "winsock_reset" })
            await DialogAsync(key, () => maintenance.RunToolCommand.ExecuteAsync(maintenance.Tools.Single(tool => tool.Key == key)));
    }

    private static Color[] BrushColors(Brush brush) => brush switch
    {
        SolidColorBrush solid => [solid.Color],
        GradientBrush gradient => gradient.GradientStops.Select(stop => stop.Color).ToArray(),
        _ => throw new InvalidOperationException($"Unsupported contrast brush: {brush.GetType().Name}"),
    };

    private static double Contrast(Color a, Color b)
    {
        static double Channel(byte value)
        {
            var srgb = value / 255d;
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }
        static double Luminance(Color color) => Channel(color.R) * 0.2126 + Channel(color.G) * 0.7152 + Channel(color.B) * 0.0722;
        var first = Luminance(a);
        var second = Luminance(b);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private sealed class MaintenanceFixture
    {
        private readonly Queue<Func<CancellationToken, Task<ProcessRunResult>>> _results = new();

        public void Enqueue(ProcessRunResult result) => Enqueue(_ => Task.FromResult(result));
        public void Enqueue(Func<CancellationToken, Task<ProcessRunResult>> result) => _results.Enqueue(result);

        public Task<ProcessRunResult> ExecuteAsync(string executable, string arguments, CancellationToken token) =>
            _results.Dequeue()(token);
    }
}
