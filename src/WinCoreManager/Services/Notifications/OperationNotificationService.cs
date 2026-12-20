using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Notifications;

public interface IOperationNotificationService : INotifyPropertyChanged, IDisposable
{
    ReadOnlyObservableCollection<OperationNotification> Notifications { get; }
    int UnreadCount { get; }
    bool HasUnread { get; }
    bool HasNotifications { get; }

    bool Publish(OperationNotificationRequest request);
    void SetBenchmarkMeasuring(bool measuring);
    void MarkAsRead(string operationId);
    void MarkAllAsRead();
    void ClearRecent();
    OperationNotification? FindById(string operationId);

    void AttachContextProvider(INotificationContextProvider provider);
    void AttachNativeChannel(INativeNotificationChannel channel);
    void DetachNativeChannel(INativeNotificationChannel channel);

    event Action<OperationNotification>? OpenNotificationRequested;
    event Action? OpenPanelRequested;
    void RequestOpenNotification(OperationNotification notification);
    void RequestOpenPanel();
}

/// <summary>Pure delivery policy deciding whether a completed operation warrants a Windows notification.</summary>
public static class NotificationDeliveryPolicy
{
    public const int MaxNativeTitleLength = 63;
    public const int MaxNativeBodyLength = 255;

    public static bool IsUserObserving(NotificationTarget target, NotificationWindowContext context)
    {
        if (!context.IsWindowVisible || !context.IsWindowActive || context.IsMinimized || context.IsInBackground)
            return false;
        if (context.ActiveModule != target.Module)
            return false;

        // Modules with distinct functional sub-tabs only suppress when the matching sub-tab is active.
        if (target.Module is NotificationModule.Network or NotificationModule.Benchmark &&
            !string.IsNullOrEmpty(target.SubSection) &&
            !string.IsNullOrEmpty(context.ActiveSubSection) &&
            !string.Equals(target.SubSection, context.ActiveSubSection, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public static bool ShouldDeliverNative(
        OperationNotificationRequest request,
        NotificationWindowContext context,
        bool windowsNotificationsEnabled)
    {
        if (!windowsNotificationsEnabled) return false;
        if (request.SuppressNative) return false;
        if (context.IsBenchmarkMeasuring) return false;
        return !IsUserObserving(request.Target, context);
    }

    /// <summary>Strips control characters and enforces Shell_NotifyIconW fixed buffer limits.</summary>
    public static string SanitizeForShell(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var chars = new char[Math.Min(text.Length, maxLength)];
        var count = 0;
        var previousSpace = false;
        foreach (var ch in text)
        {
            if (count >= maxLength) break;
            if (ch is '\r' or '\n' or '\t')
            {
                if (!previousSpace && count > 0)
                {
                    chars[count++] = ' ';
                    previousSpace = true;
                }
                continue;
            }
            if (char.IsControl(ch)) continue;
            var isSpace = ch == ' ';
            if (isSpace && (count == 0 || previousSpace)) continue;
            chars[count++] = ch;
            previousSpace = isSpace;
        }
        while (count > 0 && chars[count - 1] == ' ') count--;
        return new string(chars, 0, count);
    }
}

/// <summary>
/// Central local operational notification store and dispatcher.
/// Observes completed module results, enforces deduplication and capacity limits,
/// suppresses banners during benchmark measurements, and routes clicks safely without running operations.
/// </summary>
public sealed class OperationNotificationService : IOperationNotificationService
{
    public const int MaxRecentNotifications = 30;
    public const int MaxSeenOperationIds = 512;

    private readonly ISettingsService _settings;
    private readonly Action<Action> _dispatch;
    private readonly object _sync = new();
    private readonly ObservableCollection<OperationNotification> _items = [];
    private readonly HashSet<string> _seenOperationIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private readonly List<OperationNotificationRequest> _deferredDuringBenchmark = [];
    private INotificationContextProvider? _contextProvider;
    private INativeNotificationChannel? _nativeChannel;
    private bool _benchmarkMeasuring;
    private volatile bool _disposed;

    public OperationNotificationService(ISettingsService settings, Action<Action>? dispatch = null)
    {
        _settings = settings;
        _dispatch = dispatch ?? UiDispatch;
        Notifications = new ReadOnlyObservableCollection<OperationNotification>(_items);
        LocalizationService.Current.PropertyChanged += OnLocalizationChanged;
    }

    public ReadOnlyObservableCollection<OperationNotification> Notifications { get; }
    public int UnreadCount => _items.Count(item => !item.IsRead);
    public bool HasUnread => UnreadCount > 0;
    public bool HasNotifications => _items.Count > 0;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<OperationNotification>? OpenNotificationRequested;
    public event Action? OpenPanelRequested;

    public void AttachContextProvider(INotificationContextProvider provider)
    {
        lock (_sync) _contextProvider = provider;
    }

    public void AttachNativeChannel(INativeNotificationChannel channel)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_nativeChannel, channel)) return;
            if (_nativeChannel is not null) _nativeChannel.Activated -= OnNativeChannelActivated;
            _nativeChannel = channel;
            _nativeChannel.Activated += OnNativeChannelActivated;
        }
    }

    public void DetachNativeChannel(INativeNotificationChannel channel)
    {
        lock (_sync)
        {
            if (!ReferenceEquals(_nativeChannel, channel)) return;
            _nativeChannel.Activated -= OnNativeChannelActivated;
            _nativeChannel = null;
        }
    }

    public bool Publish(OperationNotificationRequest request)
    {
        if (_disposed || string.IsNullOrWhiteSpace(request.OperationId)) return false;

        bool isNew;
        lock (_sync)
        {
            if (_disposed) return false;
            isNew = !_seenOperationIds.Contains(request.OperationId);
            if (!isNew && !request.AllowUpdateExisting) return false;
            if (isNew) RecordSeenLocked(request.OperationId);
        }

        _dispatch(() =>
        {
            if (_disposed) return;

            var existing = _items.FirstOrDefault(item => string.Equals(item.OperationId, request.OperationId, StringComparison.Ordinal));
            if (!isNew)
            {
                if (!request.AllowUpdateExisting || existing is null) return;
                existing.Update(request);
                MoveToTop(existing);
                NotifyCollectionSummaryChanged();
                HandleNativeDelivery(request);
                return;
            }

            if (existing is not null)
            {
                existing.Update(request);
                MoveToTop(existing);
            }
            else
            {
                var item = new OperationNotification(request);
                _items.Insert(0, item);
                while (_items.Count > MaxRecentNotifications)
                    _items.RemoveAt(_items.Count - 1);
            }

            NotifyCollectionSummaryChanged();
            HandleNativeDelivery(request);
        });
        return true;
    }

    private void RecordSeenLocked(string operationId)
    {
        if (!_seenOperationIds.Add(operationId)) return;
        _seenOrder.Enqueue(operationId);
        while (_seenOrder.Count > MaxSeenOperationIds)
        {
            var oldest = _seenOrder.Dequeue();
            _seenOperationIds.Remove(oldest);
        }
    }

    public void SetBenchmarkMeasuring(bool measuring)
    {
        _dispatch(() =>
        {
            if (_disposed) return;
            lock (_sync)
            {
                if (_benchmarkMeasuring == measuring) return;
                _benchmarkMeasuring = measuring;
            }
            if (!measuring) FlushDeferredNative();
        });
    }

    public void MarkAsRead(string operationId)
    {
        if (string.IsNullOrWhiteSpace(operationId)) return;
        _dispatch(() =>
        {
            var item = _items.FirstOrDefault(n => string.Equals(n.OperationId, operationId, StringComparison.Ordinal));
            if (item is null || item.IsRead) return;
            item.IsRead = true;
            NotifyCollectionSummaryChanged();
        });
    }

    public void MarkAllAsRead()
    {
        _dispatch(() =>
        {
            var changed = false;
            foreach (var item in _items)
            {
                if (!item.IsRead)
                {
                    item.IsRead = true;
                    changed = true;
                }
            }
            if (changed) NotifyCollectionSummaryChanged();
        });
    }

    public void ClearRecent()
    {
        _dispatch(() =>
        {
            if (_items.Count == 0) return;
            _items.Clear();
            NotifyCollectionSummaryChanged();
        });
    }

    public OperationNotification? FindById(string operationId) =>
        string.IsNullOrWhiteSpace(operationId)
            ? null
            : _items.FirstOrDefault(item => string.Equals(item.OperationId, operationId, StringComparison.Ordinal));

    public void RequestOpenNotification(OperationNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        _dispatch(() =>
        {
            if (_disposed) return;
            if (!notification.IsRead)
            {
                notification.IsRead = true;
                NotifyCollectionSummaryChanged();
            }
            OpenNotificationRequested?.Invoke(notification);
        });
    }

    public void RequestOpenPanel()
    {
        _dispatch(() =>
        {
            if (_disposed) return;
            OpenPanelRequested?.Invoke();
        });
    }

    private void HandleNativeDelivery(OperationNotificationRequest request)
    {
        if (request.SuppressNative) return;
        var context = CaptureContext();
        bool measuring;
        lock (_sync) measuring = _benchmarkMeasuring;
        if (measuring || context.IsBenchmarkMeasuring)
        {
            if (_settings.Settings.WindowsNotificationsEnabled)
            {
                lock (_sync)
                {
                    if (!_deferredDuringBenchmark.Any(d => string.Equals(d.OperationId, request.OperationId, StringComparison.Ordinal)))
                    {
                        if (_deferredDuringBenchmark.Count >= MaxRecentNotifications)
                            _deferredDuringBenchmark.RemoveAt(0);
                        _deferredDuringBenchmark.Add(request);
                    }
                }
            }
            return;
        }

        if (!NotificationDeliveryPolicy.ShouldDeliverNative(request, context, _settings.Settings.WindowsNotificationsEnabled))
            return;

        DeliverSingleNative(request);
    }

    private void FlushDeferredNative()
    {
        var context = CaptureContext();
        if (context.IsBenchmarkMeasuring) return;

        OperationNotificationRequest[] pending;
        lock (_sync)
        {
            if (_deferredDuringBenchmark.Count == 0) return;
            pending = _deferredDuringBenchmark.ToArray();
            _deferredDuringBenchmark.Clear();
        }

        if (!_settings.Settings.WindowsNotificationsEnabled) return;

        var eligible = pending
            .Where(request => NotificationDeliveryPolicy.ShouldDeliverNative(request, context, windowsNotificationsEnabled: true))
            .ToArray();

        if (eligible.Length == 0) return;
        if (eligible.Length == 1)
        {
            DeliverSingleNative(eligible[0]);
            return;
        }

        // Multiple completions while measuring coalesce into one neutral summary opening the panel.
        var culture = LocalizationService.Current.Culture;
        var title = NotificationDeliveryPolicy.SanitizeForShell(
            LocalizationService.Resources.GetString("Notification.Native.MultipleTitle", culture) ?? "WinCore Manager",
            NotificationDeliveryPolicy.MaxNativeTitleLength);
        var bodyTemplate = LocalizationService.Resources.GetString("Notification.Native.MultipleBody", culture) ?? "{0}";
        var body = NotificationDeliveryPolicy.SanitizeForShell(
            string.Format(culture, bodyTemplate, eligible.Length),
            NotificationDeliveryPolicy.MaxNativeBodyLength);
        var severity = eligible.Any(r => r.Outcome == NotificationOutcome.Failure)
            ? NotificationSeverity.Failure
            : eligible.Any(r => OperationNotification.ComputeSeverity(r.Outcome, r.RestartRequired) == NotificationSeverity.Attention)
                ? NotificationSeverity.Attention
                : NotificationSeverity.Success;
        TrySendToNativeChannel(new NativeNotificationPayload(title, body, severity, Silent: eligible.All(r => r.AlreadyPlayedSound), OperationId: null));
    }

    private void DeliverSingleNative(OperationNotificationRequest request)
    {
        var culture = LocalizationService.Current.Culture;
        var title = NotificationDeliveryPolicy.SanitizeForShell(
            request.NativeTitle.Render(culture),
            NotificationDeliveryPolicy.MaxNativeTitleLength);
        var body = NotificationDeliveryPolicy.SanitizeForShell(
            request.NativeBody.Render(culture),
            NotificationDeliveryPolicy.MaxNativeBodyLength);
        if (title.Length == 0) title = "WinCore Manager";
        if (body.Length == 0) return;

        var severity = OperationNotification.ComputeSeverity(request.Outcome, request.RestartRequired);
        TrySendToNativeChannel(new NativeNotificationPayload(title, body, severity, Silent: request.AlreadyPlayedSound, OperationId: request.OperationId));
    }

    private void TrySendToNativeChannel(NativeNotificationPayload payload)
    {
        INativeNotificationChannel? channel;
        lock (_sync) channel = _nativeChannel;
        if (channel is null) return;
        try
        {
            _ = channel.TryShow(payload);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("notifications.native", ex, "native notification unavailable; internal panel preserved");
        }
    }

    private void OnNativeChannelActivated(NativeNotificationClick click)
    {
        _dispatch(() =>
        {
            if (_disposed) return;
            if (!click.IsAmbiguous && !string.IsNullOrEmpty(click.OperationId) && FindById(click.OperationId) is { } match)
            {
                RequestOpenNotification(match);
                return;
            }
            RequestOpenPanel();
        });
    }

    private NotificationWindowContext CaptureContext()
    {
        INotificationContextProvider? provider;
        bool measuring;
        lock (_sync)
        {
            provider = _contextProvider;
            measuring = _benchmarkMeasuring;
        }
        if (provider is null)
            return new NotificationWindowContext(false, false, false, false, null, null, measuring);
        try
        {
            var captured = provider.Capture();
            return measuring && !captured.IsBenchmarkMeasuring
                ? captured with { IsBenchmarkMeasuring = true }
                : captured;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagnosticTrace.Operation("notifications.context", ex, "falling back to default notification context");
            return new NotificationWindowContext(false, false, false, false, null, null, measuring);
        }
    }

    private void MoveToTop(OperationNotification item)
    {
        var index = _items.IndexOf(item);
        if (index > 0) _items.Move(index, 0);
    }

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LocalizationService.Culture)) return;
        _dispatch(() =>
        {
            if (_disposed) return;
            foreach (var item in _items) item.RefreshLocalization();
        });
    }

    private void NotifyCollectionSummaryChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UnreadCount)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasUnread)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasNotifications)));
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_nativeChannel is not null)
            {
                _nativeChannel.Activated -= OnNativeChannelActivated;
                _nativeChannel = null;
            }
            _contextProvider = null;
            _deferredDuringBenchmark.Clear();
            _seenOperationIds.Clear();
            _seenOrder.Clear();
        }
        LocalizationService.Current.PropertyChanged -= OnLocalizationChanged;
    }

    private static void UiDispatch(Action action)
    {
        try
        {
            var app = Application.Current;
            if (app is null || app.Dispatcher.CheckAccess())
            {
                action();
                return;
            }
            app.Dispatcher.BeginInvoke(action);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException)
        {
            // Dispatcher shutting down; safely ignore.
        }
    }
}
