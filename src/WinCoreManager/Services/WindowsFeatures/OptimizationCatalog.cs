using WinCoreManager.Localization;

namespace WinCoreManager.Services.WindowsFeatures;

public enum OptimizationState
{
    Unknown, Enabled, Disabled, NotConfigured, Partial, Managed, Unsupported, Unavailable, Pending, Observed,
}

public enum OptimizationScope { User, Device }

internal enum OptimizationSurface
{
    Captures, Search, Widgets, EdgeBackground, EdgeStartup, DeliveryOptimization, Start,
    WindowsSuggestions, Sync, Transparency, Animation, Hibernation,
}

internal sealed record OptimizationDefinition(
    OptimizationSurface Surface, string Id, string Category, OptimizationScope Scope, int MinimumBuild,
    string Destination, string Reference, string? Windows10Destination = null)
{
    internal string Key => "Optimization." + Id;
    internal string Title => LocalizationService.Source(Key);
    internal string Description => LocalizationService.Source(Key + ".Description");
    internal string Consequences => LocalizationService.Source(Key + ".Consequences");
    internal string Settings(int build) => build < 22000 ? Windows10Destination ?? Destination : Destination;
}

internal static class OptimizationCatalog
{
    private const string SettingsDocs = "https://learn.microsoft.com/windows/apps/develop/launch/launch-settings";
    private const string EdgePolicies = "https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/";

    internal static IReadOnlyList<OptimizationDefinition> All { get; } = Array.AsReadOnly<OptimizationDefinition>(
    [
        new(OptimizationSurface.Captures, "Captures", "Games", OptimizationScope.User, 10240,
            "ms-settings:gaming-gamedvr", "https://learn.microsoft.com/windows/client-management/mdm/policy-csp-applicationmanagement#allowgamedvr"),
        new(OptimizationSurface.Search, "Search", "SearchCategory", OptimizationScope.Device, 10240,
            "ms-settings:search", "https://support.microsoft.com/windows/experience/performance-optimization/search-indexing-in-windows"),
        new(OptimizationSurface.Widgets, "Widgets", "Appearance", OptimizationScope.User, 22000,
            "ms-settings:taskbar", "https://learn.microsoft.com/windows/client-management/mdm/policy-csp-newsandinterests#allownewsandinterests"),
        new(OptimizationSurface.EdgeBackground, "EdgeBackground", "Apps", OptimizationScope.User, 10240,
            "microsoft-edge:edge://settings/system", EdgePolicies + "backgroundmodeenabled"),
        new(OptimizationSurface.EdgeStartup, "EdgeStartup", "Apps", OptimizationScope.User, 10240,
            "microsoft-edge:edge://settings/system", EdgePolicies + "startupboostenabled"),
        new(OptimizationSurface.DeliveryOptimization, "DeliveryOptimization", "Network", OptimizationScope.Device, 10586,
            "ms-settings:delivery-optimization", "https://learn.microsoft.com/windows/deployment/do/waas-delivery-optimization-reference"),
        new(OptimizationSurface.Start, "Start", "Appearance", OptimizationScope.User, 10240,
            "ms-settings:personalization-start", "https://learn.microsoft.com/windows/configuration/start/policy-settings"),
        new(OptimizationSurface.WindowsSuggestions, "WindowsSuggestions", "Appearance", OptimizationScope.User, 10240,
            "ms-settings:notifications", "https://support.microsoft.com/windows/experience/notifications-and-do-not-disturb-in-windows"),
        new(OptimizationSurface.Sync, "Sync", "Accounts", OptimizationScope.User, 10240,
            "ms-settings:sync", SettingsDocs),
        new(OptimizationSurface.Transparency, "Transparency", "Appearance", OptimizationScope.User, 15063,
            "ms-settings:easeofaccess-visualeffects", "https://learn.microsoft.com/uwp/api/windows.ui.viewmanagement.uisettings.advancedeffectsenabled",
            "ms-settings:easeofaccess-display"),
        new(OptimizationSurface.Animation, "Animation", "Appearance", OptimizationScope.User, 10240,
            "ms-settings:easeofaccess-visualeffects", "https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-systemparametersinfow",
            "ms-settings:easeofaccess-display"),
        new(OptimizationSurface.Hibernation, "Hibernation", "Energy", OptimizationScope.Device, 10240,
            "Microsoft.PowerOptions", "https://learn.microsoft.com/windows-hardware/design/device-experiences/powercfg-command-line-options#hibernate-or-h"),
    ]);

    internal static OptimizationDefinition DeliveryOptimization => All.Single(item => item.Surface == OptimizationSurface.DeliveryOptimization);
    internal static OptimizationDefinition Animation => All.Single(item => item.Surface == OptimizationSurface.Animation);
}

internal sealed record OptimizationObservation(OptimizationState State, string Detail = "")
{
    internal static OptimizationObservation Unknown { get; } = new(OptimizationState.Unknown);
    internal static OptimizationObservation Unsupported { get; } = new(OptimizationState.Unsupported);
    internal static OptimizationObservation Unavailable { get; } = new(OptimizationState.Unavailable);
    internal static OptimizationObservation FromBoolean(bool enabled) =>
        new(enabled ? OptimizationState.Enabled : OptimizationState.Disabled);
}

internal sealed record OptimizationReading(OptimizationDefinition Definition, OptimizationObservation Observation, bool CanOpen);
internal sealed record OptimizationEnvironment(int Build, bool WindowsClient, bool AdministrativePoliciesSupported,
    bool DesktopMatches, int Revision = 0, bool EnterpriseExperiencePolicies = false);

internal interface IOptimizationPlatform
{
    OptimizationEnvironment Environment();
    OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment);
    bool Open(string destination);
    Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token);
}

internal sealed class OptimizationService(IOptimizationPlatform platform, bool sessionCaching = false) : IDisposable
{
    private readonly SessionQuery<OptimizationEnvironment>? _environment = sessionCaching
        ? new(token => Task.FromResult(platform.Environment()), cancelWhenUnused: false) : null;
    private readonly SessionQuery<OptimizationObservation>? _delivery = sessionCaching
        ? new(platform.ReadDeliveryAsync, cancelWhenUnused: true) : null;

    internal Task<OptimizationEnvironment> ReadEnvironmentAsync(CancellationToken token) =>
        _environment?.ReadAsync(token) ?? Task.Run(platform.Environment, token);

    internal void InvalidateDelivery() => _delivery?.Invalidate();

    internal void InvalidateEnvironment()
    {
        _environment?.Invalidate();
        _delivery?.Invalidate();
    }

    public void Dispose()
    {
        _environment?.Invalidate(close: true);
        _delivery?.Invalidate(close: true);
    }

    internal async Task<OptimizationReading> ReadDeliveryAsync(CancellationToken token)
    {
        var environment = await ReadEnvironmentAsync(token).ConfigureAwait(false);
        var definition = OptimizationCatalog.DeliveryOptimization;
        var compatible = Compatible(definition, environment);
        return new(definition, compatible ? await ObserveDeliveryAsync(token).ConfigureAwait(false)
            : OptimizationObservation.Unsupported, compatible && environment.DesktopMatches);
    }

    internal Task<IReadOnlyList<OptimizationReading>> ReadAsync(bool includeDelivery, CancellationToken token) =>
        Task.Run(async () =>
        {
            var environment = await ReadEnvironmentAsync(token).ConfigureAwait(false);
            var readings = new List<OptimizationReading>(OptimizationCatalog.All.Count);
            foreach (var definition in OptimizationCatalog.All)
            {
                token.ThrowIfCancellationRequested();
                if (definition.Surface == OptimizationSurface.Animation) continue;
                var compatible = Compatible(definition, environment);
                var userAccessible = definition.Scope == OptimizationScope.Device || environment.DesktopMatches;
                var observation = !compatible ? OptimizationObservation.Unsupported : !userAccessible
                    ? new(OptimizationState.Unavailable, LocalizationService.Source("Optimization.WrongUser"))
                    : definition.Surface == OptimizationSurface.DeliveryOptimization
                        ? includeDelivery
                            ? await ObserveDeliveryAsync(token).ConfigureAwait(false)
                            : new(OptimizationState.Unknown, LocalizationService.Source("Optimization.DeliveryRefresh"))
                        : platform.Read(definition, environment);
                readings.Add(new(definition, observation, compatible && environment.DesktopMatches));
            }
            token.ThrowIfCancellationRequested();
            return (IReadOnlyList<OptimizationReading>)readings;
        }, token);

    private Task<OptimizationObservation> ObserveDeliveryAsync(CancellationToken token) =>
        _delivery?.ReadAsync(token) ?? platform.ReadDeliveryAsync(token);

    internal bool Open(OptimizationReading reading)
    {
        var environment = platform.Environment();
        return reading.CanOpen && environment.DesktopMatches && Compatible(reading.Definition, environment)
            && platform.Open(reading.Definition.Settings(environment.Build));
    }

    internal static bool Compatible(OptimizationDefinition definition, OptimizationEnvironment environment) =>
        environment.WindowsClient && environment.Build >= definition.MinimumBuild;
}
