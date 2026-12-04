using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WinCoreManager.Helpers;
using WinCoreManager.Localization;
using WinCoreManager.Services;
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
        ActionStatus.Text = "";
        CopyButton.IsEnabled = EventList.SelectedItem is not null;
        DetailsScroll.ScrollToTop();
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (EventList.SelectedItem is not WindowsEventItem item) return;
        try
        {
            Clipboard.SetText(item.ToClipboardText());
            ActionStatus.Text = LocalizationService.Current["WindowsEvents.Copied"];
        }
        catch (ExternalException)
        {
            ActionStatus.Text = LocalizationService.Current["WindowsEvents.CopyFailed"];
        }
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (DataContext is not WindowsEventsViewModel model || !model.CanExport) return;
        var exportedAt = DateTime.Now;
        var dialog = new SaveFileDialog
        {
            FileName = WindowsEventsReport.SuggestedFileName(exportedAt),
            Filter = LocalizationService.Current["WindowsEvents.ExportFilter"],
            AddExtension = true,
            DefaultExt = ".txt",
            OverwritePrompt = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        ActionStatus.Text = "";
        if (dialog.ShowDialog(this) != true) return;
        model.IsExporting = true;
        try
        {
            ActionStatus.Text = LocalizationService.Current["WindowsEvents.Exporting"];
            var culture = LocalizationService.Current.Culture;
            var buildReport = model.PrepareExportReport(exportedAt, culture);
            var content = await Task.Run(buildReport);
            await WindowsEventsReport.WriteAsync(dialog.FileName, content);
            ActionStatus.Text = LocalizationService.Current.Format("WindowsEvents.ExportSaved", dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or NotSupportedException or ArgumentException)
        {
            ActionStatus.Text = LocalizationService.Current.Format("WindowsEvents.ExportFailed", ex.Message);
        }
        finally
        {
            model.IsExporting = false;
        }
    }
}
