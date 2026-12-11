using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureRc22StartupUpdateAsync(MainWindow window, MainViewModel vm, string output, string tag, double scale)
    {
        var loc = LocalizationService.Current;
        var theme = Args.GetValueOrDefault("theme", "dark").Equals("light", StringComparison.OrdinalIgnoreCase)
            ? AppTheme.Light : AppTheme.Dark;
        var phases = new (string Name, StartupUpdateStatus Status)[]
        {
            ("checking", new(StartupUpdatePhase.Checking)),
            ("available", new(StartupUpdatePhase.Available, "1.0.0-rc.26")),
            ("download-waiting", new(StartupUpdatePhase.Downloading, "1.0.0-rc.26")),
            ("download-bytes", new(StartupUpdatePhase.Downloading, "1.0.0-rc.26",
                new UpdateTransfer(24_352_768, 60_000_000, TimeSpan.FromSeconds(4)))),
            ("verifying", new(StartupUpdatePhase.Verifying, "1.0.0-rc.26")),
            ("handoff", new(StartupUpdatePhase.Handoff, "1.0.0-rc.26")),
            ("current", new(StartupUpdatePhase.Current)),
            ("offline", new(StartupUpdatePhase.CheckFailed)),
        };
        var frame = new Grid { Width = window.Width, Height = window.Height };
        var splash = new SplashWindow(theme, loc["Shell.Tagline"], "1.0.0-rc.26", loc["Splash.Dashboard"])
        {
            ShowActivated = false,
        };
        // Use the real splash content centered within each owner-sized viewport.
        var content = (FrameworkElement)splash.Content;
        splash.Content = null;
        content.Resources = splash.Resources;
        frame.Children.Add(content);
        try
        {
            if (Args.ContainsKey("post-rc22-etapa6a"))
            {
                foreach (var (name, progress) in new (string, WinGetComponentProgress)[]
                {
                    ("components-checking", new(false)),
                    ("components-updating", new(true)),
                    ("components-transfer", new(true, .4)),
                })
                {
                    splash.ShowComponents(progress);
                    Capture(name);
                }
                splash.ShowUpdate(new(StartupUpdatePhase.Verifying, "1.0.0-rc.26"));
                Capture("portable-updater");
                return;
            }

            Capture("dashboard");
            foreach (var (name, phase) in phases)
            {
                splash.ShowUpdate(phase);
                Capture(name);
            }
        }
        finally { splash.Close(); }

        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Settings)).IsSelected = true;
        await Settle(100);
        var page = Descendant<SettingsPage>(window);
        var card = Descendants<Border>(page).First(item => ReferenceEquals(item.DataContext, vm.Settings.SelfUpdate));
        foreach (var enabled in new[] { true, false })
        {
            vm.Settings.SelfUpdate.CheckOnStartup = enabled;
            var check = Descendants<CheckBox>(card).Single(item => Equals(item.Content, loc["Updater.CheckOnStartup"]));
            Descendants<TextBlock>(card).Single(item => Equals(item.Text, loc["Updater.CheckOnStartupDescription"])).BringIntoView();
            await Settle(100);
            if (check.IsChecked != enabled) throw new InvalidOperationException("Startup preference was not reflected by Settings.");
            Shot(window, Path.Combine(output, $"{tag}-settings-{(enabled ? "on" : "off")}.png"), scale);
        }

        var ask = Descendants<CheckBox>(page).Single(box => Equals(box.Content, loc["Tray.AskBeforeClosing"]));
        ask.BringIntoView();
        await Settle(100);
        Shot(window, Path.Combine(output, $"{tag}-closing-preference.png"), scale);

        var close = new ShutdownDialog(window, () => new([]), () => true) { ShowActivated = false };
        close.Show();
        try
        {
            await Settle(80);
            Shot((FrameworkElement)VisualTreeHelper.GetChild(close, 0), Path.Combine(output, $"{tag}-closing-dialog.png"), scale);
        }
        finally { close.Close(); }

        void Capture(string name)
        {
            var size = new Size(frame.Width, frame.Height);
            frame.Measure(size);
            frame.Arrange(new Rect(size));
            Shot(frame, Path.Combine(output, $"{tag}-{name}.png"), scale);
        }
    }
}
