using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class WindowsEventsWindow : Window
{
    internal WindowsEventsWindow(WindowsEventsViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        SourceInitialized += (_, _) => WindowEffects.Apply(this);
        EventList.SelectionChanged += OnSelectionChanged;
        Loaded += async (_, _) =>
        {
            CopyButton.IsEnabled = model.Selected is not null;
            if (EventList.SelectedItem is { } selected) EventList.ScrollIntoView(selected);
            if (!model.HasResult) await model.LoadAsync();
        };
    }

    /// <summary>Janela própria sobre a coleta já feita; não navega nem consulta o Windows de novo.</summary>
    internal static void Open(Window owner, WindowsEventsViewModel source, int periodIndex, string? selectedKey = null) =>
        new WindowsEventsWindow(source.CreateView(periodIndex, selectedKey)) { Owner = owner }.ShowDialog();

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        CopyStatus.Text = "";
        CopyButton.IsEnabled = EventList.SelectedItem is not null;
        DetailsScroll.ScrollToTop();
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (EventList.SelectedItem is not WindowsEventItem item) return;
        try
        {
            Clipboard.SetText(item.ToClipboardText());
            CopyStatus.Text = LocalizationService.Current["WindowsEvents.Copied"];
        }
        catch (ExternalException)
        {
            CopyStatus.Text = LocalizationService.Current["WindowsEvents.CopyFailed"];
        }
    }
}
