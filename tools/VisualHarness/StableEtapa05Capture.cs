using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureStableEtapa05Async(MainWindow window, MainViewModel vm, string directory, string tag, double scale)
    {
        var single = new[]
        {
            Package("Waves Central", "WavesAudio.WavesCentral", "1.6.7.2", "17.1.8.349178"),
        };

        var multiple = new[]
        {
            Package("Waves Central", "WavesAudio.WavesCentral", "1.6.7.2", "17.1.8.349178"),
            Package("Photoshop", "Adobe.Photoshop", "1.8", "1.9"),
            Package("Stirling PDF", "StirlingTools.StirlingPDF", "3.6.0", "3.6.1"),
            Package("Battle.net", "Blizzard.BattleNet", "Unknown", "2.40.0"),
        };

        var extensive = Enumerable.Range(1, 25)
            .Select(i => Package($"Application Suite {i:00}", $"Vendor.SuitePackage.Component{i:00}", $"1.{i}.0", $"2.{i}.4"))
            .ToArray();

        var narrowLong = new[]
        {
            Package(
                "Enterprise Security & Diagnostics Management Console (x64)",
                "Enterprise.Platform.Diagnostics.ManagementConsole.DesktopClient",
                "Unknown",
                "2026.12.14.10042-beta.1"),
            Package("Photoshop", "Adobe.Photoshop", "1.8", "1.9"),
            Package("Stirling PDF", "StirlingTools.StirlingPDF", "3.6.0", "3.6.1"),
            Package("Git for Windows", "Git.Git", "2.47.0", "2.47.1"),
        };

        // Ensure UpdatesPage navigation & command wiring remain intact.
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Updates)).IsSelected = true;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Settle(120);

        await CaptureReviewAsync(single, $"{tag}-selecao-unica.png");
        await CaptureReviewAsync(multiple, $"{tag}-selecao-multipla.png");
        await CaptureReviewAsync(extensive, $"{tag}-lista-extensa.png", maxHeight: Math.Min(SystemParameters.WorkArea.Height, 520));
        await CaptureReviewAsync(narrowLong, $"{tag}-janela-reduzida.png", width: 380, maxHeight: 360);

        async Task CaptureReviewAsync(IReadOnlyList<WinGetPackage> packages, string fileName, double? width = null, double? maxHeight = null)
        {
            var dialog = new UpdateBatchReviewWindow(new UpdateBatchReviewViewModel(packages))
            {
                Owner = window,
            };
            if (width.HasValue) dialog.Width = width.Value;
            if (maxHeight.HasValue) dialog.MaxHeight = Math.Min(dialog.MaxHeight, maxHeight.Value);
            try
            {
                dialog.Show();
                await Settle(150);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                dialog.UpdateLayout();
                if (dialog.ActualWidth > SystemParameters.WorkArea.Width + 0.5 ||
                    dialog.ActualHeight > SystemParameters.WorkArea.Height + 0.5)
                {
                    throw new InvalidOperationException($"Review window exceeded monitor work area: {dialog.ActualWidth}x{dialog.ActualHeight}");
                }
                if (dialog.FindName("PackagesScroll") is ScrollViewer scroll && packages.Count >= 20 && scroll.ScrollableHeight <= 0)
                {
                    throw new InvalidOperationException("Expected vertical scrolling for extensive package list.");
                }
                Shot((FrameworkElement)dialog.Content, Path.Combine(directory, fileName), scale);
            }
            finally
            {
                dialog.Close();
            }
        }

        static WinGetPackage Package(string name, string id, string installed, string available) => new()
        {
            Name = name,
            Id = id,
            InstalledVersion = installed,
            AvailableVersion = available,
            Source = "winget",
        };
    }
}
