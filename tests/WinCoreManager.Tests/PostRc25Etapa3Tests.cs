using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Xml.Linq;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>RC.26 Etapa 3: the Process Monitor header keeps the title, controls and tabs without the removed subtitle.</summary>
public sealed class PostRc25Etapa3Tests
{
    [Theory]
    [InlineData("pt-BR", "Monitor de Processos")]
    [InlineData("en-US", "Process Monitor")]
    public Task Header_keeps_only_the_title_and_reclaims_the_subtitle_space(string language, string expectedTitle) =>
        WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply(language);
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
            var page = new ProcessMonitorPage { DataContext = monitor };
            var window = new Window { Content = page, Width = 1200, Height = 600, ShowInTaskbar = false };
            window.Show();
            try
            {
                window.UpdateLayout();
                var titlePanel = Assert.IsType<StackPanel>(page.FindName("HeaderTitle"));
                var title = Assert.IsType<TextBlock>(Assert.Single(titlePanel.Children));
                Assert.Same(page.FindName("TitleText"), title);
                Assert.Equal(expectedTitle, title.Text);
                Assert.Equal(VerticalAlignment.Center, titlePanel.VerticalAlignment);
                Assert.InRange(titlePanel.ActualHeight, title.ActualHeight, title.ActualHeight + 1);
                Assert.DoesNotContain(VisualTree<TextBlock>(page), block =>
                    block.Text.Contains("Veja em tempo real", StringComparison.Ordinal) ||
                    block.Text.Contains("See in real time", StringComparison.Ordinal));
            }
            finally { window.Close(); }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en-US")]
    public Task Header_controls_and_all_tabs_are_preserved(string language) =>
        WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply(language);
            var monitor = new ProcessMonitorViewModel(new SensorPanelViewModel(new NullSensors()), new FakeHistoryService());
            var page = new ProcessMonitorPage { DataContext = monitor };
            var window = new Window { Content = page, Width = 1200, Height = 600, ShowInTaskbar = false };
            window.Show();
            try
            {
                window.UpdateLayout();
                var controls = Assert.IsType<WrapPanel>(page.FindName("HeaderControls"));
                Assert.Contains(controls.Children.OfType<Border>(), border => ReferenceEquals(border, page.FindName("StatePill")));
                Assert.Contains(controls.Children.OfType<TextBlock>(), block => ReferenceEquals(block, page.FindName("MonitorCount")));
                Assert.Contains(controls.Children.OfType<ToggleButton>(), toggle => ReferenceEquals(toggle, page.FindName("PauseToggle")));
                Assert.Single(controls.Children.OfType<Button>());
                var tabs = Assert.Single(VisualTree<TabControl>(page));
                var expected = new[]
                {
                    "ProcessMonitor.Overview", "ProcessMonitor.Processes", "ProcessMonitor.Recommendations", "ProcessMonitor.History"
                }.Select(key => LocalizationService.Current[key]);
                Assert.Equal(expected, tabs.Items.OfType<TabItem>().Select(item => (string)item.Header));
                Assert.Equal(4, tabs.Items.Count);
            }
            finally { window.Close(); }
            return Task.CompletedTask;
        });

    [Fact]
    public void Subtitle_resource_and_view_model_property_are_removed_in_both_languages()
    {
        var source = SourceRoot();
        var portuguese = ReadResources(Path.Combine(source, "Localization", "Strings.resx"));
        var english = ReadResources(Path.Combine(source, "Localization", "Strings.en-US.resx"));
        Assert.False(portuguese.ContainsKey("ProcessMonitor.Subtitle"));
        Assert.False(english.ContainsKey("ProcessMonitor.Subtitle"));
        Assert.Equal(portuguese.Keys.Order(), english.Keys.Order());
        Assert.Null(typeof(ProcessMonitorViewModel).GetProperty("Subtitle"));
        var xaml = File.ReadAllText(Path.Combine(source, "Views", "ProcessMonitorPage.xaml"));
        Assert.DoesNotContain("ProcessMonitor.Subtitle", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Binding Subtitle", xaml, StringComparison.Ordinal);
    }

    private static IEnumerable<T> VisualTree<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T typed)
            {
                yield return typed;
            }
            foreach (var descendant in VisualTree<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private static Dictionary<string, string> ReadResources(string path) => XDocument.Load(path)
        .Root!.Elements("data").ToDictionary(element => (string)element.Attribute("name")!, element => element.Element("value")!.Value);

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WinCoreManager.sln")))
        {
            directory = directory.Parent;
        }
        return Path.Combine(directory!.FullName, "src", "WinCoreManager");
    }

    private sealed class NullSensors : ISensorScheduler
    {
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            yield break;
        }
    }
}
