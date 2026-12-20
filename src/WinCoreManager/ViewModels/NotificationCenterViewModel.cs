using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services.Notifications;

namespace WinCoreManager.ViewModels;

/// <summary>Presentation wrapper for the Dashboard header bell and recent notifications flyout.</summary>
public sealed partial class NotificationCenterViewModel : ObservableObject
{
    private readonly IOperationNotificationService? _service;
    private readonly Action? _openHistory;
    private static readonly ReadOnlyObservableCollection<OperationNotification> EmptyCollection = new([]);

    public NotificationCenterViewModel(IOperationNotificationService? service, Action? openHistory = null)
    {
        _service = service;
        _openHistory = openHistory;
        if (_service is not null)
        {
            _service.PropertyChanged += OnServicePropertyChanged;
            _service.OpenPanelRequested += OnOpenPanelRequested;
        }
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
    }

    public ReadOnlyObservableCollection<OperationNotification> Notifications => _service?.Notifications ?? EmptyCollection;
    public int UnreadCount => _service?.UnreadCount ?? 0;
    public bool HasUnread => _service?.HasUnread == true;
    public bool HasNotifications => _service?.HasNotifications == true;
    public bool IsEmpty => !HasNotifications;
    public string UnreadCountText => UnreadCount > 99 ? "99+" : UnreadCount.ToString(LocalizationService.Current.Culture);

    [ObservableProperty]
    private bool _isOpen;

    public string BellAccessibleName
    {
        get
        {
            var loc = LocalizationService.Current;
            return UnreadCount switch
            {
                0 => loc["Notification.Center.BellNameNone"],
                1 => loc["Notification.Center.BellNameOne"],
                _ => loc.Format("Notification.Center.BellNameMany", UnreadCount),
            };
        }
    }

    public string BellAccessibleHelp => LocalizationService.Current["Notification.Center.BellHelp"];

    [RelayCommand]
    private void TogglePanel() => IsOpen = !IsOpen;

    [RelayCommand]
    private void ClosePanel() => IsOpen = false;

    [RelayCommand]
    private void OpenNotification(OperationNotification? notification)
    {
        if (notification is null || _service is null) return;
        IsOpen = false;
        _service.RequestOpenNotification(notification);
    }

    [RelayCommand(CanExecute = nameof(HasUnread))]
    private void MarkAllAsRead() => _service?.MarkAllAsRead();

    [RelayCommand(CanExecute = nameof(HasNotifications))]
    private void ClearRecent() => _service?.ClearRecent();

    [RelayCommand]
    private void OpenHistory()
    {
        IsOpen = false;
        _openHistory?.Invoke();
    }

    private void OnServicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(UnreadCount));
        OnPropertyChanged(nameof(HasUnread));
        OnPropertyChanged(nameof(HasNotifications));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(UnreadCountText));
        OnPropertyChanged(nameof(BellAccessibleName));
        MarkAllAsReadCommand.NotifyCanExecuteChanged();
        ClearRecentCommand.NotifyCanExecuteChanged();
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(UnreadCountText));
        OnPropertyChanged(nameof(BellAccessibleName));
        OnPropertyChanged(nameof(BellAccessibleHelp));
    }

    private void OnOpenPanelRequested() => IsOpen = true;
}
