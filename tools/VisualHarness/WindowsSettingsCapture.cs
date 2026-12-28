using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    // Keyboard order from the tab strip onwards: control type and the name a screen reader would announce.
    // Focusing a tab selects it, so each step waits for layout before moving on.
    private static async Task<List<string>> TabOrderAsync(Window window, FrameworkElement page)
    {
        var lines = new List<string>();
        var seen = new HashSet<DependencyObject>();
        window.Activate();
        ((TabControl)page.FindName("SectionTabs")).MoveFocus(new(System.Windows.Input.FocusNavigationDirection.First));
        while (System.Windows.Input.Keyboard.FocusedElement is UIElement element && page.IsAncestorOf(element) && seen.Add(element) && seen.Count < 500)
        {
            var name = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(element)?.GetName();
            lines.Add($"{element.GetType().Name}\t{name}");
            element.MoveFocus(new(System.Windows.Input.FocusNavigationDirection.Next));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        return lines;
    }

    // Usage: VisualHarness --windows-settings --out <folder> [--size 1160x760] [--theme Light] [--language pt-BR]
    private static async Task CaptureWindowsSettingsAsync(MainWindow window, MainViewModel main, string directory, double scale)
    {
        Directory.CreateDirectory(directory);
        var shell = (FrameworkElement)window.Content;
        var module = main.WindowsSettings;
        main.NavItems.Single(item => item.ViewModel == module).IsSelected = true;

        async Task Section(WindowsSettingsSection section, string name)
        {
            module.Section = section;
            await Settle(1800);
            Shot(shell, Path.Combine(directory, name + ".png"), scale);
            var page = Descendants<WindowsSettingsPage>(window).Single();
            var scroll = Descendants<ScrollViewer>((DependencyObject)page.FindName("SectionContent"))
                .Where(x => x.IsVisible && x.ScrollableHeight > 0).OrderByDescending(x => x.ExtentHeight).FirstOrDefault();
            if (scroll?.Content is FrameworkElement content)
            {
                // Shot renders from the element's own origin, so its margin would push the right edge out of the picture.
                var (margin, width, alignment) = (content.Margin, content.Width, content.HorizontalAlignment);
                (content.Width, content.Margin, content.HorizontalAlignment) = (content.ActualWidth, default, HorizontalAlignment.Left);
                Shot(content, Path.Combine(directory, name + "-completa.png"), scale);
                (content.Margin, content.Width, content.HorizontalAlignment) = (margin, width, alignment);
            }
            File.WriteAllLines(Path.Combine(directory, name + "-foco.txt"), await TabOrderAsync(window, page));
        }

        await Section(WindowsSettingsSection.Overview, "01-visao-geral");
        await Section(WindowsSettingsSection.System, "02-sistema-desempenho");
        await Section(WindowsSettingsSection.Privacy, "03-privacidade-dados");
        main.Privacy!.Presentation.SelectedTab = 2;
        await Section(WindowsSettingsSection.Privacy, "03-privacidade-permissoes");
        await Section(WindowsSettingsSection.Services, "04-servicos");
        await Section(WindowsSettingsSection.Security, "05-seguranca");
        await Section(WindowsSettingsSection.History, "06-historico");
    }
}
