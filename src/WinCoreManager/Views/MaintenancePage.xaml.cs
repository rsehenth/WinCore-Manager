using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class MaintenancePage : UserControl
{
    private MaintenanceViewModel? _viewModel;
    private bool _followLog = true;
    private ScrollViewer? _logViewer;

    public MaintenancePage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => UpdateSubscription();
        Loaded += (_, _) => UpdateSubscription();
        Unloaded += (_, _) => Detach();
    }

    private void UpdateSubscription()
    {
        if (!IsLoaded || ReferenceEquals(_viewModel, DataContext))
        {
            return;
        }

        Detach();
        _viewModel = DataContext as MaintenanceViewModel;
        if (_viewModel is not null)
        {
            _ = _viewModel.WindowsEvents.LoadAsync();
            _viewModel.ConfirmHandler = ConfirmAsync;
            _viewModel.CancelConfirmHandler ??= CancelTerminateAsync;
            _viewModel.PropertyChanged += OnViewModelChanged;
            if (_viewModel.DiskHealthRequested)
            {
                _viewModel.DiskHealthRequested = false;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ShowDiskHealth));
            }
        }
    }

    private async void ShowDiskHealth()
    {
        // Sem os cartões carregados a página ainda é curta demais para rolar até o título da seção.
        if (DiskSection.DataContext is DiskHealthViewModel disks) await disks.LoadAsync(false);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        if (!IsLoaded || PageScroll.Content is not UIElement content) return;
        PageScroll.ScrollToVerticalOffset(DiskSection.TranslatePoint(default, content).Y);
        DiskSection.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private void OpenWindowsEvents(object sender, RoutedEventArgs e)
    {
        if (DataContext is MaintenanceViewModel model && Window.GetWindow(this) is { } owner)
            WindowsEventsWindow.Open(owner, model.WindowsEvents, model.WindowsEvents.PeriodIndex);
    }

    // O botão que inicia fica abaixo do progresso: trazer a área da operação (e o Cancelar) à vista.
    // The WMI card reports its own progress and result, so it stays in view when the progress card opens and closes.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MaintenanceViewModel.IsRunning) || _viewModel is not { } model) return;
        var wmi = model.Summary.ToolKey == Services.MaintenanceService.WmiVerifyRepositoryKey;
        if (wmi || model.IsRunning)
            Dispatcher.BeginInvoke((wmi ? WmiVerificationCard : (FrameworkElement)OperationArea).BringIntoView, DispatcherPriority.Loaded);
    }

    private Task<bool> ConfirmAsync(MaintenanceConfirmationRequest request) =>
        Task.FromResult(Window.GetWindow(this) is { } owner && MaintenanceConfirmDialog.Show(owner, request));

    private Task<bool> CancelTerminateAsync(string title, string message) =>
        Task.FromResult(Window.GetWindow(this) is { } owner &&
            LocalizedDialog.Confirm(owner, title, message, "Maintenance.CancelTerminate", symbol: "attention"));

    private void Detach()
    {
        if (_viewModel is not null)
        {
            if (_viewModel.ConfirmHandler == ConfirmAsync)
            {
                _viewModel.ConfirmHandler = null;
            }

            if (_viewModel.CancelConfirmHandler == CancelTerminateAsync)
            {
                _viewModel.CancelConfirmHandler = null;
            }

            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel = null;
        }
    }

    // Follows the end once per layout pass (not once per line), and only while the reader is there.
    private void OnLogScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource is not ScrollViewer viewer) return;
        _logViewer = viewer;
        if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
            _followLog = e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 1;
        else if (_followLog)
            viewer.ScrollToEnd();
    }

    private void ShowLog(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MaintenanceViewModel model) return;
        model.IsLogExpanded = true;
        _followLog = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _logViewer?.ScrollToEnd();
            LogPanel.BringIntoView();
            LogItems.Focus();
        }));
    }

    private void CopyLog(object sender, RoutedEventArgs e) => Copy(LogItems.Items.Cast<MaintenanceLogLine>());

    private void CopySelectedLog(object sender, ExecutedRoutedEventArgs e)
    {
        // SelectedItems keeps click order; the log is copied in its own order.
        var selected = LogItems.SelectedItems.Cast<MaintenanceLogLine>().ToHashSet(ReferenceEqualityComparer.Instance);
        Copy(LogItems.Items.Cast<MaintenanceLogLine>().Where(selected.Contains));
    }

    private void Copy(IEnumerable<MaintenanceLogLine> lines)
    {
        var culture = LocalizationService.Current.Culture;
        var text = string.Join(Environment.NewLine,
            lines.Select(line => line.Native ? line.Text : PresentationText.Translate(line.Text, culture)));
        if (text.Length == 0) return;
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            if (DataContext is MaintenanceViewModel model) model.StatusText = LocalizationService.Source("Maintenance.Log.CopyFailed");
        }
    }
}
