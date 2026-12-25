using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WinCoreManager;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;
using WinCoreManager.Models;

namespace VisualHarness;

// Usage: VisualHarness --welcome --out <folder> [--scale 1.0] [--high-contrast]
// Every screen of the welcome board, the Settings entry and the cost of opening it. Nothing on this computer is changed.
internal static partial class Program
{
    private static async Task CaptureWelcomeAsync(MainWindow window, MainViewModel vm, string directory, double scale)
    {
        var loc = LocalizationService.Current;
        var log = new List<string>();
        var contrast = Args.ContainsKey("high-contrast");
        string Code(string language) => language == LocalizationService.Portuguese ? "pt-BR" : language;

        async Task<WelcomeBoardWindow> OpenAsync(double? width = null, double? height = null)
        {
            var board = new WelcomeBoardWindow { Owner = window };
            if (width is { } w) board.Width = w;
            if (height is { } h) board.Height = h;
            board.Show();
            await Settle(400);
            return board;
        }

        async Task AllScreensAsync(WelcomeBoardWindow board, string prefix, int[]? only = null)
        {
            for (var screen = 0; screen < WelcomeBoardWindow.Count; screen++)
            {
                await Settle(350);
                if (only is null || only.Contains(screen))
                    Shot((FrameworkElement)VisualTreeHelper.GetChild(board, 0),
                        Path.Combine(directory, $"{prefix}-{screen + 1}.png"), scale);
                if (screen < WelcomeBoardWindow.Count - 1)
                    board.NextButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            board.Close();
        }

        if (contrast)
        {
            loc.Apply(LocalizationService.Portuguese);
            ApplyTheme("Dark");
            await Settle(500);
            await AllScreensAsync(await OpenAsync(), "contraste");
            return;
        }

        loc.Apply(LocalizationService.Portuguese);
        ApplyTheme("Dark");
        await Settle(1500);

        // Cost of the board on top of the running application.
        static (double Private, double Managed) Memory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var process = Process.GetCurrentProcess();
            return (process.PrivateMemorySize64 / 1048576d, GC.GetTotalMemory(true) / 1048576d);
        }
        var gates = MotionGate.AttachedCount;
        for (var run = 1; run <= 5; run++)
        {
            var before = Memory();
            var watch = Stopwatch.StartNew();
            var board = new WelcomeBoardWindow { Owner = window };
            var rendered = new TaskCompletionSource();
            board.ContentRendered += (_, _) => rendered.TrySetResult();
            board.Show();
            await rendered.Task;
            var opened = watch.Elapsed.TotalMilliseconds;
            await Settle(700);
            var open = Memory();
            var floating = board.FloatState;
            board.WindowState = WindowState.Minimized;
            await Settle(300);
            var minimized = board.FloatState;
            board.Close();
            await Settle(700);
            var after = Memory();
            log.Add(FormattableString.Invariant(
                $"run {run}\topen={opened:0} ms\tprivate {before.Private:0.0} -> {open.Private:0.0} -> {after.Private:0.0} MB\tmanaged {before.Managed:0.0} -> {open.Managed:0.0} -> {after.Managed:0.0} MB\tfloat {floating}/{minimized}/{board.FloatState}\tmotion gates {gates} -> {MotionGate.AttachedCount}"));
        }

        foreach (var theme in new[] { "Dark", "Light" })
        {
            ApplyTheme(theme);
            foreach (var language in new[] { LocalizationService.Portuguese, "en-US", "es-ES" })
            {
                loc.Apply(language);
                await Settle(300);
                await AllScreensAsync(await OpenAsync(), $"{theme}-{Code(language)}");
            }
        }
        foreach (var theme in new[] { "FullWhite", "FullBlack" })
        {
            ApplyTheme(theme);
            loc.Apply(LocalizationService.Portuguese);
            await Settle(300);
            await AllScreensAsync(await OpenAsync(), theme, [0, 1, 6]);
        }

        // Narrow window: the longest texts, in the longest language.
        ApplyTheme("Dark");
        foreach (var language in new[] { LocalizationService.Portuguese, "es-ES" })
        {
            loc.Apply(language);
            await Settle(300);
            await AllScreensAsync(await OpenAsync(480, 640), $"estreita-{Code(language)}");
        }

        loc.Apply(LocalizationService.Portuguese);
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Settings)).IsSelected = true;
        await Settle(900);
        Shot((FrameworkElement)window.Content, Path.Combine(directory, "configuracoes.png"), scale);
        File.WriteAllLines(Path.Combine(directory, "medidas.tsv"), log);
    }
}
