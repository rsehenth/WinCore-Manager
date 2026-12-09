using System.IO;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static void CapturePostRc23Etapa2(string output, string tag, double scale)
    {
        var loc = LocalizationService.Current;
        var theme = Args.GetValueOrDefault("theme", "dark").Equals("light", StringComparison.OrdinalIgnoreCase)
            ? AppTheme.Light : AppTheme.Dark;
        var splash = new SplashWindow(theme, loc["Shell.Tagline"], "1.0.0-rc.24", loc["Splash.Dashboard"])
        {
            ShowActivated = false,
        };
        var content = (FrameworkElement)splash.Content;
        splash.Content = null;
        content.Resources = splash.Resources;
        var frame = new Grid { Width = content.Width, Height = content.Height };
        frame.Children.Add(content);

        var phases = new (string Name, StartupUpdateStatus Status)[]
        {
            ("01-download-zero", new(StartupUpdatePhase.Downloading, "1.0.0-rc.24",
                new UpdateTransfer(0, 86_000_000, TimeSpan.Zero))),
            ("02-download-progress", new(StartupUpdatePhase.Downloading, "1.0.0-rc.24",
                new UpdateTransfer(30_000_000, 86_000_000, TimeSpan.FromSeconds(4.5)))),
            ("03-download-complete", new(StartupUpdatePhase.Downloading, "1.0.0-rc.24",
                new UpdateTransfer(86_000_000, 86_000_000, TimeSpan.FromSeconds(13)))),
            ("04-download-unknown-total", new(StartupUpdatePhase.Downloading, "1.0.0-rc.24",
                new UpdateTransfer(30_000_000, 0, TimeSpan.FromSeconds(4.5)))),
            ("05-download-measuring", new(StartupUpdatePhase.Downloading, "1.0.0-rc.24",
                new UpdateTransfer(0, 86_000_000, TimeSpan.Zero))),
            ("06-verifying", new(StartupUpdatePhase.Verifying, "1.0.0-rc.24")),
            ("07-handoff", new(StartupUpdatePhase.Handoff, "1.0.0-rc.24")),
        };
        try
        {
            foreach (var (name, status) in phases)
            {
                splash.ShowUpdate(status);
                Capture(name);
            }

            splash.ShowComponents(new(true, .4));
            Capture("08-components-progress");
            splash.ShowComponents(new(false));
            Capture("09-components-checking");
        }
        finally { splash.Close(); }

        void Capture(string name)
        {
            var size = new Size(frame.Width, frame.Height);
            frame.Measure(size);
            frame.Arrange(new Rect(size));
            Shot(frame, Path.Combine(output, $"{tag}-{name}.png"), scale);
        }
    }
}
