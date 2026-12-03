using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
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

    private void OnOpenDiskHealth(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this)?.DataContext is MainViewModel main)
            main.OpenDiskHealth();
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
            _viewModel.CancelConfirmHandler = CancelTerminateAsync;
            _viewModel.LogLines.CollectionChanged += OnLogChanged;
            _viewModel.PropertyChanged += OnViewModelChanged;
        }
    }

    // O botão que inicia fica abaixo do progresso: trazer o cartão (e o Cancelar) à vista.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MaintenanceViewModel.IsRunning) && _viewModel is { IsRunning: true })
            Dispatcher.BeginInvoke(ProgressCard.BringIntoView, DispatcherPriority.Loaded);
    }

    private Task<bool> ConfirmAsync(MaintenanceConfirmationRequest request) =>
        Task.FromResult(Window.GetWindow(this) is { } owner && MaintenanceConfirmDialog.Show(owner, request));

    private Task<bool> CancelTerminateAsync(string title, string message) =>
        Task.FromResult(Window.GetWindow(this) is { } owner &&
            LocalizedDialog.Confirm(owner, title, message, "Maintenance.CancelTerminate"));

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
}
