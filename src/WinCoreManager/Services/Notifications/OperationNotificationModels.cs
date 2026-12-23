using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WinCoreManager.Localization;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Notifications;

public enum NotificationModule
{
    Updates,
    Cleanup,
    Uninstaller,
    Maintenance,
    Benchmark,
    Network,
    AppCenter,
    GamingBoost,
}

public enum NotificationOperationKind
{
    UpdateCheck,
    UpdateBatch,
    CleanupAnalysis,
    CleanupFiles,
    CleanupRecycleBin,
    Uninstall,
    ResidueAnalysis,
    ResidueCleanup,
    ResidueQuarantineRestore,
    ResidueBackupDiscard,
    MaintenanceSfc,
    MaintenanceDism,
    MaintenanceChkdsk,
    MaintenanceWmi,
    MaintenanceFullRepair,
    MaintenanceFlushDns,
    MaintenanceExplorerRestart,
    MaintenanceOperation,
    BenchmarkRun,
    StressTest,
    NetworkScan,
    DnsBenchmark,
    ConnectivityDiagnostic,
    Traceroute,
    StabilityMonitor,
    AppCenterCheck,
    AppInstall,
    GamingBoostChange,
}

public enum NotificationOutcome
{
    Success,
    Partial,
    Failure,
    Cancelled,
    Inconclusive,
}

public enum NotificationSeverity
{
    Success,
    Attention,
    Failure,
}

/// <summary>Argument wrapper that formats a byte count using the active display culture.</summary>
public sealed record NotificationByteArg(long Bytes);

/// <summary>Argument wrapper that resolves a localization key in the active display culture.</summary>
public sealed record NotificationKeyArg(string Key);

/// <summary>Deferred localized string specification so panel entries re-render on language change.</summary>
public sealed record NotificationText(string Key, params object?[] Args)
{
    public string Render(CultureInfo culture)
    {
        var template = LocalizationService.Resources.GetString(Key, culture) ?? Key;
        if (Args.Length == 0) return template;

        var resolved = new object?[Args.Length];
        for (var i = 0; i < Args.Length; i++)
        {
            resolved[i] = Args[i] switch
            {
                NotificationByteArg bytes => StorageSize.Format(bytes.Bytes, culture),
                NotificationKeyArg nested => LocalizationService.Resources.GetString(nested.Key, culture) ?? nested.Key,
                NotificationText nestedText => nestedText.Render(culture),
                _ => Args[i],
            };
        }

        return string.Format(culture, template, resolved);
    }
}

/// <summary>Typed internal destination. Navigation never executes commands or restarts operations.</summary>
public sealed record NotificationTarget(
    NotificationModule Module,
    string? SubSection = null,
    string? ResultId = null,
    HistoryType? FallbackHistoryType = null);

/// <summary>Immutable operational result submitted by a module upon genuine completion.</summary>
public sealed record OperationNotificationRequest(
    string OperationId,
    NotificationModule Module,
    NotificationOperationKind OperationKind,
    NotificationOutcome Outcome,
    NotificationText Title,
    NotificationText Summary,
    NotificationText NativeTitle,
    NotificationText NativeBody,
    NotificationTarget Target,
    DateTimeOffset? Timestamp = null,
    bool RestartRequired = false,
    bool AlreadyPlayedSound = false,
    bool SuppressNative = false,
    bool AllowUpdateExisting = false);

/// <summary>Real-time shell window and navigation state evaluated at completion time.</summary>
public sealed record NotificationWindowContext(
    bool IsWindowVisible,
    bool IsWindowActive,
    bool IsMinimized,
    bool IsInBackground,
    NotificationModule? ActiveModule,
    string? ActiveSubSection,
    bool IsBenchmarkMeasuring);

public interface INotificationContextProvider
{
    NotificationWindowContext Capture();
}

/// <summary>Privacy-sanitized payload handed to the Windows tray notification channel.</summary>
public sealed record NativeNotificationPayload(
    string Title,
    string Body,
    NotificationSeverity Severity,
    bool Silent,
    string? OperationId);

public sealed record NativeNotificationClick(string? OperationId, bool IsAmbiguous);

public interface INativeNotificationChannel
{
    bool TryShow(NativeNotificationPayload payload);
    event Action<NativeNotificationClick>? Activated;
}

/// <summary>Session notification item presented in the Dashboard notification center.</summary>
public sealed partial class OperationNotification : ObservableObject
{
    private NotificationText _titleSpec;
    private NotificationText _summarySpec;
    private NotificationText _nativeTitleSpec;
    private NotificationText _nativeBodySpec;

    public OperationNotification(OperationNotificationRequest request)
    {
        OperationId = request.OperationId;
        Module = request.Module;
        OperationKind = request.OperationKind;
        Outcome = request.Outcome;
        RestartRequired = request.RestartRequired;
        Target = request.Target;
        Timestamp = (request.Timestamp ?? DateTimeOffset.Now).ToLocalTime();
        _titleSpec = request.Title;
        _summarySpec = request.Summary;
        _nativeTitleSpec = request.NativeTitle;
        _nativeBodySpec = request.NativeBody;
    }

    public string OperationId { get; }
    public NotificationModule Module { get; }
    public NotificationOperationKind OperationKind { get; }
    public NotificationOutcome Outcome { get; private set; }
    public bool RestartRequired { get; private set; }
    public NotificationTarget Target { get; private set; }
    public DateTimeOffset Timestamp { get; private set; }

    [ObservableProperty]
    private bool _isRead;

    public NotificationSeverity Severity => ComputeSeverity(Outcome, RestartRequired);

    public string ModuleArtKey => Module switch
    {
        NotificationModule.Updates => "Art.updates",
        NotificationModule.Cleanup => "Art.cleanup",
        NotificationModule.Uninstaller => "Art.uninstaller",
        NotificationModule.Maintenance => "Art.maintenance",
        NotificationModule.Benchmark => "Art.performance_settings",
        NotificationModule.Network => "Art.network",
        NotificationModule.AppCenter => "Art.central_apps",
        NotificationModule.GamingBoost => "Art.gaming",
        _ => "Art.dashboard",
    };

    public string ModuleName => RenderKey(Module switch
    {
        NotificationModule.Updates => "Message.Updates",
        NotificationModule.Cleanup => "Message.Cleanup",
        NotificationModule.Uninstaller => "Message.Uninstaller",
        NotificationModule.Maintenance => "Message.Maintenance",
        NotificationModule.Benchmark => "Benchmark.Title",
        NotificationModule.Network => "Navigation.NetworkInternet",
        NotificationModule.AppCenter => "Message.Essentials",
        NotificationModule.GamingBoost => "GamingBoost.Title",
        _ => "Message.Dashboard",
    });

    public string Title => _titleSpec.Render(LocalizationService.Current.Culture);
    public string Summary => _summarySpec.Render(LocalizationService.Current.Culture);
    public string NativeTitle => _nativeTitleSpec.Render(LocalizationService.Current.Culture);
    public string NativeBody => _nativeBodySpec.Render(LocalizationService.Current.Culture);

    public string OutcomeLabel => RenderKey(Outcome switch
    {
        NotificationOutcome.Success when RestartRequired => "Notification.Outcome.RestartRequired",
        NotificationOutcome.Success => "Notification.Outcome.Success",
        NotificationOutcome.Partial => "Notification.Outcome.Partial",
        NotificationOutcome.Failure => "Notification.Outcome.Failure",
        NotificationOutcome.Cancelled => "Notification.Outcome.Cancelled",
        _ => "Notification.Outcome.Inconclusive",
    });

    public string RestartBadgeText => RenderKey("Notification.Outcome.RestartRequired");

    public string TimeText => Timestamp.ToLocalTime().ToString("t", LocalizationService.Current.Culture);
    public string FullTimestampText => Timestamp.ToLocalTime().ToString("g", LocalizationService.Current.Culture);

    public string AccessibleName
    {
        get
        {
            var culture = LocalizationService.Current.Culture;
            var readState = RenderKey(IsRead ? "Notification.State.Read" : "Notification.State.Unread");
            return string.Format(culture, RenderKey("Notification.Item.AccessibleName"),
                ModuleName, Title, Summary, OutcomeLabel, TimeText, readState);
        }
    }

    internal void Update(OperationNotificationRequest request)
    {
        Outcome = request.Outcome;
        RestartRequired = request.RestartRequired;
        Target = request.Target;
        Timestamp = (request.Timestamp ?? DateTimeOffset.Now).ToLocalTime();
        _titleSpec = request.Title;
        _summarySpec = request.Summary;
        _nativeTitleSpec = request.NativeTitle;
        _nativeBodySpec = request.NativeBody;
        IsRead = false;
        RefreshLocalization();
        OnPropertyChanged(nameof(Outcome));
        OnPropertyChanged(nameof(RestartRequired));
        OnPropertyChanged(nameof(Severity));
        OnPropertyChanged(nameof(Target));
        OnPropertyChanged(nameof(Timestamp));
    }

    partial void OnIsReadChanged(bool value) => OnPropertyChanged(nameof(AccessibleName));

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(ModuleName));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(OutcomeLabel));
        OnPropertyChanged(nameof(RestartBadgeText));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(FullTimestampText));
        OnPropertyChanged(nameof(AccessibleName));
    }

    internal static NotificationSeverity ComputeSeverity(NotificationOutcome outcome, bool restartRequired) => outcome switch
    {
        NotificationOutcome.Failure => NotificationSeverity.Failure,
        NotificationOutcome.Success when !restartRequired => NotificationSeverity.Success,
        _ => NotificationSeverity.Attention,
    };

    private static string RenderKey(string key) =>
        LocalizationService.Resources.GetString(key, LocalizationService.Current.Culture) ?? key;
}
