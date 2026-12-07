using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Services.Functional;

internal sealed class WindowsPrivacyControls(IOptimizationPlatform platform) : IPrivacyControlsPlatform
{
    private const string WindowsPolicy = @"SOFTWARE\Policies\Microsoft\Windows\";
    private const string PolicyManager = @"SOFTWARE\Microsoft\PolicyManager\current\";

    public OptimizationEnvironment Environment() => platform.Environment();
    public bool Open(string uri) => platform.Open(uri);

    public async Task<IReadOnlyList<PrivacyControlReading>> ReadAsync(OptimizationEnvironment environment, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var clipboard = environment is { WindowsClient: true, DesktopMatches: true, Build: >= 17763 }
            ? await WindowsPrivacySignals.ReadClipboardAsync(token).ConfigureAwait(false) : default;
        token.ThrowIfCancellationRequested();
        using var registry = environment.DesktopMatches ? new PolicyValues() : null;
        var result = new List<PrivacyControlReading>(PrivacyControls.Catalog.Count);
        foreach (var control in PrivacyControls.Catalog)
        {
            token.ThrowIfCancellationRequested();
            if (!PrivacyControls.Compatible(control, environment))
                result.Add(new(control, PrivacySignal.Unsupported, CanOpen: false));
            else if (registry is null)
                result.Add(new(control, PrivacySignal.Unavailable, CanOpen: false, DetailKey: "WrongUser"));
            else
                result.Add(ReadControl(control, environment, registry, clipboard));
        }
        return result;
    }

    private static PrivacyControlReading ReadControl(PrivacyControl control, OptimizationEnvironment environment, PolicyValues registry,
        WindowsPrivacySignals.ClipboardSettings clipboard)
    {
        try
        {
            var policy = environment.AdministrativePoliciesSupported ? ReadPolicy(control.Id, environment, registry) : null;
            return control.Id switch
            {
                "advertising-id" => WithEffectiveSignal(control, policy, () => WindowsPrivacySignals.ReadAdvertisingEnabled()),
                "tailored-experiences" when environment.Build >= 15063 =>
                    WithEffectiveSignal(control, policy, () => WindowsPrivacySignals.ReadTailoredDiagnostics()),
                "clipboard-sync" => WithEffectiveSignal(control, policy, () => clipboard.Roaming),
                "clipboard-history" => WithEffectiveSignal(control, policy, () => clipboard.History),
                "activity-history" => new(control, policy is null ? PrivacySignal.Unknown : PrivacySignal.Managed,
                    DetailKey: HasLegacyActivitySync(environment) ? "ActivityLegacy" : "ActivityLocal"),
                "delivery-optimization" => new(control, PrivacySignal.Unknown, DetailKey: "ProbeOnDemand"),
                "recall" => new(control, policy is null ? PrivacySignal.Unknown : PrivacySignal.Managed, DetailKey: "ProbeOnDemand"),
                _ => policy is null ? new(control, PrivacySignal.Unknown) : new(control, PrivacySignal.Managed, DetailKey: policy),
            };
        }
        catch (Exception ex) when (Expected(ex)) { return new(control, PrivacySignal.Unavailable); }
    }

    private static PrivacyControlReading WithEffectiveSignal(PrivacyControl control, string? policy, Func<bool?> read)
    {
        try
        {
            if (read() is bool enabled)
                return policy is null ? new(control, enabled ? PrivacySignal.On : PrivacySignal.Off)
                    : new(control, PrivacySignal.Managed, DetailKey: enabled ? "EffectiveOn" : "EffectiveOff");
        }
        catch (Exception ex) when (Expected(ex)) { }
        return policy is null ? new(control, PrivacySignal.Unavailable)
            : new(control, PrivacySignal.Managed, DetailKey: policy);
    }

    internal static bool HasLegacyActivitySync(OptimizationEnvironment environment) => environment.Build switch
    {
        >= 26100 => false,
        22631 or 22621 => environment.Revision < 3085,
        19045 => environment.Revision < 3996,
        _ => true,
    };

    private static string? ReadPolicy(string id, OptimizationEnvironment environment, PolicyValues registry)
    {
        bool Has(string path, string area, string gpo, string? csp = null, bool user = false) =>
            registry.Has(path, area, gpo, csp ?? gpo, user);
        return id switch
        {
            "optional-diagnostics" when Has("DataCollection", "System", "AllowTelemetry", user: true) =>
                registry.AgreedDword("DataCollection", "System", "AllowTelemetry", user: true) switch
                {
                    0 when environment.EnterpriseExperiencePolicies => "DiagnosticsPolicyOff",
                    0 or 1 => "DiagnosticsPolicyRequired",
                    3 => "DiagnosticsPolicyOptional",
                    _ => "DiagnosticsPolicy",
                },
            "optional-diagnostics" when Has("DataCollection", "System", "DisableTelemetryOptInSettingsUx",
                "ConfigureTelemetryOptInSettingsUx") => "DiagnosticsPreferencesPolicy",
            "advertising-id" when Has("AdvertisingInfo", "Privacy", "DisabledByGroupPolicy", "DisableAdvertisingId") => "PolicyDetected",
            "tailored-experiences" when Has("CloudContent", "Experience", "DisableTailoredExperiencesWithDiagnosticData",
                "AllowTailoredExperiencesWithDiagnosticData", user: true) => "PolicyDetected",
            "activity-history" when Has("System", "Privacy", "PublishUserActivities") ||
                Has("System", "Privacy", "EnableActivityFeed") ||
                HasLegacyActivitySync(environment) && Has("System", "Privacy", "UploadUserActivities") => "PolicyDetected",
            "web-search" when environment.EnterpriseExperiencePolicies &&
                Has("Windows Search", "Search", "ConnectedSearchUseWeb", "DoNotUseWebResults") => "PolicyDetected",
            "cloud-search" when Has("Windows Search", "Search", "AllowCloudSearch") => "PolicyDetected",
            "spotlight" when environment.EnterpriseExperiencePolicies &&
                (Has("CloudContent", "Experience", "DisableWindowsSpotlightFeatures", "AllowWindowsSpotlight", user: true) ||
                Has("CloudContent", "Experience", "DisableWindowsSpotlightOnLockScreen", "ConfigureWindowsSpotlightOnLockScreen", user: true) ||
                Has("CloudContent", "Experience", "DisableThirdPartySuggestions", "AllowThirdPartySuggestionsInWindowsSpotlight", user: true) ||
                environment.Build >= 22000 && Has("CloudContent", "Experience", "DisableSpotlightCollectionOnDesktop", "AllowSpotlightCollection", user: true)) => "SpotlightPolicy",
            "clipboard-sync" when Has("System", "Privacy", "AllowCrossDeviceClipboard") => "PolicyDetected",
            "clipboard-history" when Has("System", "Experience", "AllowClipboardHistory") => "PolicyDetected",
            "location" when Has("LocationAndSensors", "System", "DisableLocation", "AllowLocation", user: true) ||
                AppPolicy(registry, "Location") => "AppPolicy",
            "camera" when Has("Camera", "Camera", "AllowCamera") || AppPolicy(registry, "Camera") => "AppPolicy",
            "microphone" when AppPolicy(registry, "Microphone") => "AppPolicy",
            "notifications" when AppPolicy(registry, "Notifications") => "AppPolicy",
            "recall" when Has("WindowsAI", "WindowsAI", "AllowRecallEnablement") ||
                Has("WindowsAI", "WindowsAI", "DisableAIDataAnalysis", user: true) => "PolicyDetected",
            _ => null,
        };
    }

    private static bool AppPolicy(PolicyValues registry, string capability)
    {
        var name = "LetAppsAccess" + capability;
        return registry.Has("AppPrivacy", "Privacy", name, name) ||
            registry.Has("AppPrivacy", "Privacy", name + "_ForceAllowTheseApps", name + "_ForceAllowTheseApps") ||
            registry.Has("AppPrivacy", "Privacy", name + "_ForceDenyTheseApps", name + "_ForceDenyTheseApps") ||
            registry.Has("AppPrivacy", "Privacy", name + "_UserInControlOfTheseApps", name + "_UserInControlOfTheseApps");
    }

    public PrivacyControlReading ReadRecall(PrivacyControl control, OptimizationEnvironment environment, CancellationToken token)
    {
        using var registry = new PolicyValues();
        var hardwarePolicy = environment.AdministrativePoliciesSupported && registry.Has("WindowsAI", "WindowsAI", "AllowRecallEnablement", "AllowRecallEnablement");
        var savePolicy = environment.AdministrativePoliciesSupported && registry.Has("WindowsAI", "WindowsAI", "DisableAIDataAnalysis", "DisableAIDataAnalysis", user: true);
        var enable = hardwarePolicy ? registry.AgreedDword("WindowsAI", "WindowsAI", "AllowRecallEnablement", user: false) : null;
        var save = savePolicy ? registry.AgreedDword("WindowsAI", "WindowsAI", "DisableAIDataAnalysis", user: true) : null;
        token.ThrowIfCancellationRequested();
        int? component;
        try
        {
            using var query = new ManagementObjectSearcher(new ManagementScope(@"root\CIMV2"),
                new ObjectQuery("SELECT InstallState FROM Win32_OptionalFeature WHERE Name = 'Recall'"),
                new System.Management.EnumerationOptions { ReturnImmediately = true, Rewindable = false, Timeout = TimeSpan.FromSeconds(2) });
            using var rows = query.Get();
            using var enumerator = rows.GetEnumerator();
            token.ThrowIfCancellationRequested();
            if (enumerator.MoveNext())
            {
                using var item = enumerator.Current;
                component = item["InstallState"] is uint state ? (int)state : null;
            }
            else component = 3;
        }
        catch (Exception ex) when (Expected(ex)) { component = null; }
        token.ThrowIfCancellationRequested();
        return DescribeRecall(control, component, hardwarePolicy || savePolicy, enable, save);
    }

    internal static PrivacyControlReading DescribeRecall(PrivacyControl control, int? component, bool managed, int? enable, int? save)
    {
        var availability = component switch
        {
            1 => "RecallComponentEnabled",
            2 => "RecallComponentDisabled",
            3 => "RecallComponentAbsent",
            _ => "RecallComponentUnknown",
        };
        var consent = enable == 0 ? "RecallDisallowed" : save == 1 ? "RecallSavingForbidden"
            : save == 0 ? "RecallSavingPermitted" : "RecallConsentUnknown";
        return new(control, managed ? PrivacySignal.Managed : component switch
        {
            1 or 2 => PrivacySignal.Partial,
            3 => PrivacySignal.Unavailable,
            _ => PrivacySignal.Unknown,
        }, DetailKey: availability, AdditionalDetailKey: consent);
    }

    private static bool Expected(Exception ex) => StartupErrors.Expected(ex) || ex is COMException or ManagementException or
        InvalidOperationException or EntryPointNotFoundException or InvalidDataException;

    // Cache open keys within one snapshot. Never enumerate consent stores, package lists or permission history.
    private sealed class PolicyValues : IDisposable
    {
        private readonly RegistryKey _machine = WindowsPrivacyPlatform.Open(RegistryHive.LocalMachine);
        private readonly RegistryKey _user = WindowsPrivacyPlatform.Open(RegistryHive.CurrentUser);
        private readonly string _sid = WindowsSessionCapabilities.CurrentUserSid();
        private readonly Dictionary<(bool Machine, string Path), RegistryKey?> _keys = [];

        internal bool Has(string path, string area, string gpo, string csp, bool user = false) =>
            Sources(path, area, gpo, csp, user).Any(value => value is not null);

        internal int? AgreedDword(string path, string area, string name, bool user)
        {
            var values = Sources(path, area, name, name, user).Where(value => value is not null).Distinct().ToArray();
            return values is [int value] ? value : null;
        }

        private IEnumerable<object?> Sources(string path, string area, string gpo, string csp, bool user)
        {
            yield return Get(true, WindowsPolicy + path, gpo);
            yield return Mdm("device", area, csp);
            if (!user) yield break;
            yield return Get(false, WindowsPolicy + path, gpo);
            yield return Mdm(_sid, area, csp);
        }

        private object? Mdm(string scope, string area, string name)
        {
            var path = PolicyManager + scope + "\\" + area;
            return Get(true, path, name + "_ProviderSet") is 1 ? Get(true, path, name) ?? "" : null;
        }

        private object? Get(bool machine, string path, string name)
        {
            if (!_keys.TryGetValue((machine, path), out var key))
                _keys[(machine, path)] = key = (machine ? _machine : _user).OpenSubKey(path);
            return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }

        public void Dispose()
        {
            foreach (var key in _keys.Values) key?.Dispose();
            _user.Dispose();
            _machine.Dispose();
        }
    }
}
