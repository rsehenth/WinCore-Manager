using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Services.Functional;

internal enum PrivacyCategory { Diagnostics, Personalization, SearchAndHistory, AppPermissions, Clipboard, Recall, Network }
internal enum PrivacyDestination { Diagnostics, General, Activity, Typing, Speech, Search, LockScreen, Background, Clipboard, Location, Camera, Microphone, AppNotifications, Notifications, Recall, Delivery }
internal enum PrivacySignal { Unknown, On, Off, Unsupported, Unavailable, Managed, Partial, NotConfigured, Observed }

internal sealed record PrivacyControl(string Id, PrivacyCategory Category, int MinimumBuild, params PrivacyDestination[] Destinations);
internal sealed record PrivacyControlReading(PrivacyControl Control, PrivacySignal State, string? Detail = null, bool CanOpen = true,
    string? DetailKey = null, string? AdditionalDetailKey = null);

internal static class PrivacyControls
{
    internal static IReadOnlyList<PrivacyControl> Catalog { get; } = Array.AsReadOnly<PrivacyControl>(
    [
        new("optional-diagnostics", PrivacyCategory.Diagnostics, 19041, PrivacyDestination.Diagnostics),
        new("feedback-requests", PrivacyCategory.Diagnostics, 14393, PrivacyDestination.Diagnostics),
        new("writing-personalization", PrivacyCategory.Diagnostics, 14393, PrivacyDestination.Diagnostics, PrivacyDestination.Typing, PrivacyDestination.Speech),
        new("advertising-id", PrivacyCategory.Personalization, 10240, PrivacyDestination.General),
        new("tailored-experiences", PrivacyCategory.Personalization, 15063, PrivacyDestination.Diagnostics, PrivacyDestination.General),
        new("spotlight", PrivacyCategory.Personalization, 10240, PrivacyDestination.LockScreen, PrivacyDestination.Background),
        new("windows-tips", PrivacyCategory.Personalization, 14393, PrivacyDestination.Notifications),
        new("activity-history", PrivacyCategory.SearchAndHistory, 17134, PrivacyDestination.Activity),
        new("web-search", PrivacyCategory.SearchAndHistory, 17134, PrivacyDestination.Search),
        new("cloud-search", PrivacyCategory.SearchAndHistory, 16299, PrivacyDestination.Search),
        new("search-history", PrivacyCategory.SearchAndHistory, 18362, PrivacyDestination.Search),
        new("location", PrivacyCategory.AppPermissions, 10240, PrivacyDestination.Location),
        new("camera", PrivacyCategory.AppPermissions, 10240, PrivacyDestination.Camera),
        new("microphone", PrivacyCategory.AppPermissions, 10240, PrivacyDestination.Microphone),
        new("notifications", PrivacyCategory.AppPermissions, 14393, PrivacyDestination.AppNotifications),
        new("clipboard-sync", PrivacyCategory.Clipboard, 17763, PrivacyDestination.Clipboard),
        new("clipboard-history", PrivacyCategory.Clipboard, 17763, PrivacyDestination.Clipboard),
        new("recall", PrivacyCategory.Recall, 26100, PrivacyDestination.Recall),
        new("delivery-optimization", PrivacyCategory.Network, OptimizationCatalog.DeliveryOptimization.MinimumBuild, PrivacyDestination.Delivery),
    ]);

    internal static bool Compatible(PrivacyControl control, OptimizationEnvironment environment) =>
        environment.WindowsClient && environment.Build >= control.MinimumBuild &&
        (control.Category != PrivacyCategory.Recall || environment.Build > 26100 || environment.Revision >= 3915);

    internal static string? Destination(PrivacyDestination destination, int build) => destination switch
    {
        PrivacyDestination.Diagnostics => "ms-settings:privacy-feedback",
        PrivacyDestination.General => build >= 26100 ? "ms-settings:privacy" : "ms-settings:privacy-general",
        PrivacyDestination.Activity => "ms-settings:privacy-activityhistory",
        PrivacyDestination.Typing => "ms-settings:privacy-speechtyping",
        PrivacyDestination.Speech => "ms-settings:privacy-speech",
        PrivacyDestination.Search => build >= 22000 ? "ms-settings:search-permissions" : "ms-settings:search",
        PrivacyDestination.LockScreen => "ms-settings:lockscreen",
        PrivacyDestination.Background => build >= 22000 ? "ms-settings:personalization-background" : null,
        PrivacyDestination.Clipboard => "ms-settings:clipboard",
        PrivacyDestination.Location => "ms-settings:privacy-location",
        PrivacyDestination.Camera => "ms-settings:privacy-webcam",
        PrivacyDestination.Microphone => "ms-settings:privacy-microphone",
        PrivacyDestination.AppNotifications => "ms-settings:privacy-notifications",
        PrivacyDestination.Notifications => "ms-settings:notifications",
        // Microsoft documents the settings path. The privacy landing page has a documented URI.
        PrivacyDestination.Recall => "ms-settings:privacy",
        PrivacyDestination.Delivery => OptimizationCatalog.DeliveryOptimization.Settings(build),
        _ => null,
    };
}

internal interface IPrivacyControlsPlatform
{
    OptimizationEnvironment Environment();
    Task<IReadOnlyList<PrivacyControlReading>> ReadAsync(OptimizationEnvironment environment, CancellationToken token);
    PrivacyControlReading ReadRecall(PrivacyControl control, OptimizationEnvironment environment, CancellationToken token);
    bool Open(string uri);
}

internal sealed class PrivacyControlsService(IPrivacyControlsPlatform platform, OptimizationService optimization,
    bool shareEnvironment = false)
{
    internal void InvalidateDelivery() => optimization.InvalidateDelivery();

    private Task<OptimizationEnvironment> EnvironmentAsync(CancellationToken token) => shareEnvironment
        ? optimization.ReadEnvironmentAsync(token) : Task.FromResult(platform.Environment());

    internal Task<(OptimizationEnvironment Environment, IReadOnlyList<PrivacyControlReading> Readings)> ReadAsync(CancellationToken token) =>
        Task.Run(async () =>
        {
            var environment = await EnvironmentAsync(token).ConfigureAwait(false);
            return (environment, await platform.ReadAsync(environment, token).ConfigureAwait(false));
        }, token);

    internal Task<PrivacyControlReading> ReadDetailAsync(PrivacyControl control, CancellationToken token) => Task.Run(async () =>
    {
        var environment = await EnvironmentAsync(token).ConfigureAwait(false);
        if (!PrivacyControls.Compatible(control, environment)) return new PrivacyControlReading(control, PrivacySignal.Unsupported, CanOpen: false);
        if (!environment.DesktopMatches) return new PrivacyControlReading(control, PrivacySignal.Unavailable, CanOpen: false);
        if (control.Category == PrivacyCategory.Recall) return platform.ReadRecall(control, environment, token);
        var reading = await optimization.ReadDeliveryAsync(token).ConfigureAwait(false);
        return new(control, reading.Observation.State switch
        {
            OptimizationState.Managed => PrivacySignal.Managed,
            OptimizationState.NotConfigured => PrivacySignal.NotConfigured,
            OptimizationState.Observed => PrivacySignal.Observed,
            OptimizationState.Unsupported => PrivacySignal.Unsupported,
            OptimizationState.Unavailable => PrivacySignal.Unavailable,
            _ => PrivacySignal.Unknown,
        }, reading.Observation.Detail, reading.CanOpen);
    }, token);

    internal bool Open(PrivacyControl control, PrivacyDestination destination)
    {
        var environment = platform.Environment();
        return PrivacyControls.Catalog.Contains(control) && control.Destinations.Contains(destination) &&
            environment.DesktopMatches && PrivacyControls.Compatible(control, environment) &&
            PrivacyControls.Destination(destination, environment.Build) is { } uri && platform.Open(uri);
    }
}
