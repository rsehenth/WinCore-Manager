using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WinCoreManager.Models;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class MaintenancePage : UserControl
{
    private MaintenanceViewModel? _viewModel;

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
            _viewModel.LogLines.CollectionChanged += OnLogChanged;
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

    // O botão que inicia fica abaixo do progresso: trazer o cartão (e o Cancelar) à vista.
    // The WMI card reports its own progress and result, so it stays in view when the progress card opens and closes.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MaintenanceViewModel.IsRunning) || _viewModel is not { } model) return;
        var wmi = model.Summary.ToolKey == Services.MaintenanceService.WmiVerifyRepositoryKey;
        if (wmi || model.IsRunning)
            Dispatcher.BeginInvoke((wmi ? WmiVerificationCard : ProgressCard).BringIntoView, DispatcherPriority.Loaded);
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

            _viewModel.LogLines.CollectionChanged -= OnLogChanged;
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel = null;
        }
    }

    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Reset)
        {
            LogScroll.ScrollToEnd();
        }
    }

    private void LogScroll_OnLoaded(object sender, RoutedEventArgs e) => LogScroll.ScrollToEnd();
}
