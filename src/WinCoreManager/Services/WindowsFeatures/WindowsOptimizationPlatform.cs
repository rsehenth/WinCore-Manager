using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.WindowsFeatures;

internal sealed class WindowsOptimizationPlatform : IOptimizationPlatform
{
    private const string Edge = @"SOFTWARE\Policies\Microsoft\Edge";
    private const string Policy = @"SOFTWARE\Policies\Microsoft\Windows\";
    private const string Mdm = @"SOFTWARE\Microsoft\PolicyManager\current\device\";

    public OptimizationEnvironment Environment()
    {
        // Probe the client SKU independently of the build number (Server can share a client build).
        var version = new OsVersion { Size = Marshal.SizeOf<OsVersion>() };
        if (RtlGetVersion(ref version) != 0) return new(0, false, false, false);
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var edition = key?.GetValue("EditionID") as string;
        return new(version.Build, version.ProductType == 1, SupportsAdministrativePolicies(edition),
            MatchesInteractiveUser(), key?.GetValue("UBR") as int? ?? 0,
            edition is "Enterprise" or "EnterpriseN" or "EnterpriseS" or "EnterpriseSN"
                or "Education" or "EducationN" or "IoTEnterprise" or "IoTEnterpriseS");
    }

    internal static bool SupportsAdministrativePolicies(string? edition) =>
        edition is "Professional" or "ProfessionalN" or "ProfessionalEducation" or "ProfessionalEducationN"
            or "ProfessionalWorkstation" or "ProfessionalWorkstationN" or "Education" or "EducationN"
            or "Enterprise" or "EnterpriseN" or "EnterpriseS" or "EnterpriseSN" or "IoTEnterprise" or "IoTEnterpriseS";

    internal static bool MatchesInteractiveUser()
    {
        try
        {
            using var token = WindowsSessionCapabilities.OpenDesktopToken(0x0008);
            using var identity = new WindowsIdentity(token.DangerousGetHandle());
            return identity.User?.Value == WindowsSessionCapabilities.CurrentUserSid();
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidOperationException)
        { return false; }
    }

    public OptimizationObservation Read(OptimizationDefinition definition, OptimizationEnvironment environment)
    {
        try
        {
            return definition.Surface switch
            {
                OptimizationSurface.Captures when environment.AdministrativePoliciesSupported && environment.Build < 22000 =>
                    ReadDevicePolicy(Policy + "GameDVR", "AllowGameDVR", "ApplicationManagement"),
                OptimizationSurface.Widgets when environment.AdministrativePoliciesSupported =>
                    ReadDevicePolicy(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", "NewsAndInterests"),
                OptimizationSurface.EdgeBackground => ReadEdgePolicy("BackgroundModeEnabled"),
                OptimizationSurface.EdgeStartup => ReadEdgePolicy("StartupBoostEnabled"),
                OptimizationSurface.Start when environment.AdministrativePoliciesSupported &&
                    (environment.Build > 22621 || environment.Build == 22621 && environment.Revision >= 1928) =>
                    ReadStartPromotionPolicy(),
                OptimizationSurface.WindowsSuggestions when environment.EnterpriseExperiencePolicies &&
                    environment.Build >= 14393 => ReadSuggestionPolicies(environment.Build),
                OptimizationSurface.Sync when environment.AdministrativePoliciesSupported =>
                    ReadSyncPolicy(),
                OptimizationSurface.Transparency => OptimizationObservation.FromBoolean(WindowsOptimizationProbes.ReadTransparency()),
                OptimizationSurface.Search => WindowsOptimizationProbes.ReadSearch(),
                OptimizationSurface.Hibernation => WindowsOptimizationProbes.ReadHibernation(),
                _ => OptimizationObservation.Unknown,
            };
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is COMException or InvalidCastException or EntryPointNotFoundException or InvalidDataException)
        { return OptimizationObservation.Unavailable; }
    }

    private static OptimizationObservation ReadStartPromotionPolicy()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var machinePolicy = machine.OpenSubKey(Policy + "Explorer");
        using var userPolicy = user.OpenSubKey(Policy + "Explorer");
        using var mdm = machine.OpenSubKey(Mdm + "Start");
        const string name = "HideRecommendedPersonalizedSites";
        return machinePolicy?.GetValue(name) is not null || userPolicy?.GetValue(name) is not null
            || mdm?.GetValue(name + "_ProviderSet") is 1
            ? PolicyFound("Optimization.StartPolicy") : OptimizationObservation.Unknown;
    }

    private static OptimizationObservation ReadSuggestionPolicies(int build)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var machinePolicy = machine.OpenSubKey(Policy + "CloudContent");
        using var userPolicy = user.OpenSubKey(Policy + "CloudContent");
        using var mdm = machine.OpenSubKey(Mdm + "Experience");
        var tips = machinePolicy?.GetValue("DisableSoftLanding") is not null
            || mdm?.GetValue("AllowWindowsTips_ProviderSet") is 1;
        var welcome = build >= 15063 && userPolicy?.GetValue("DisableWindowsSpotlightWindowsWelcomeExperience") is not null;
        return (tips, welcome) switch
        {
            (true, true) => PolicyFound("Optimization.TipsAndWelcomePolicy"),
            (true, false) => PolicyFound("Optimization.TipsPolicy"),
            (false, true) => PolicyFound("Optimization.WelcomePolicy"),
            _ => OptimizationObservation.Unknown,
        };
    }

    private static OptimizationObservation ReadSyncPolicy()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var sync = machine.OpenSubKey(Policy + "SettingSync");
        return sync?.GetValue("DisableSettingSync") is not null ? PolicyFound("Optimization.SyncPolicy") : OptimizationObservation.Unknown;
    }

    private static OptimizationObservation PolicyFound(string key) =>
        new(OptimizationState.Managed, LocalizationService.Source(key));

    private static OptimizationObservation ReadDevicePolicy(string key, string setting, string mdmArea)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var gpo = machine.OpenSubKey(key);
        using var mdm = machine.OpenSubKey(Mdm + mdmArea);
        var localValue = gpo?.GetValue(setting);
        var provider = mdm?.GetValue(setting + "_ProviderSet");
        var managedValue = provider is 1 ? mdm?.GetValue(setting) ?? "" : null;
        if (localValue is null && managedValue is null) return OptimizationObservation.Unknown;
        var detail = (localValue, managedValue) switch
        {
            (0, null or 0) or (null, 0) => "Optimization.PolicyDisallows",
            (1, null or 1) or (null, 1) => "Optimization.PolicyAllows",
            _ => "Optimization.PolicyConflict",
        };
        return new(OptimizationState.Managed, LocalizationService.Source(detail));
    }

    private static OptimizationObservation ReadEdgePolicy(string setting)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var machinePolicy = machine.OpenSubKey(Edge);
        using var userPolicy = user.OpenSubKey(Edge);
        var compulsory = new[] { machinePolicy?.GetValue(setting), userPolicy?.GetValue(setting) };
        if (compulsory.Any(value => value is not null))
            return new(OptimizationState.Managed, LocalizationService.Source("Optimization.EdgeMandatory"));
        using var machineRecommendation = machine.OpenSubKey(Edge + @"\Recommended");
        using var userRecommendation = user.OpenSubKey(Edge + @"\Recommended");
        return machineRecommendation?.GetValue(setting) is not null || userRecommendation?.GetValue(setting) is not null
            ? new(OptimizationState.Unknown, LocalizationService.Source("Optimization.EdgeRecommended"))
            : new(OptimizationState.Unknown, LocalizationService.Source("Optimization.EdgePolicyPage"));
    }

    // One explicit, profile-free query for the active mode and its provider, shared with future callers.
    // Use only the operating system's module and executable, never PATH or a user's PowerShell module.
    public async Task<OptimizationObservation> ReadDeliveryAsync(CancellationToken token)
    {
        var shell = Path.Combine(System.Environment.SystemDirectory, "WindowsPowerShell", "v1.0");
        var module = Path.Combine(shell, "Modules", "DeliveryOptimization", "DeliveryOptimization.psd1");
        if (!File.Exists(module)) return OptimizationObservation.Unavailable;
        var startup = new ProcessStartInfo(Path.Combine(shell, "powershell.exe"))
        {
            WorkingDirectory = System.Environment.SystemDirectory,
        };
        startup.Environment["PSModulePath"] = Path.Combine(shell, "Modules");
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command" })
            startup.ArgumentList.Add(argument);
        startup.ArgumentList.Add("""
            $ErrorActionPreference = 'Stop'
            $WarningPreference = 'SilentlyContinue'
            Import-Module (Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell/v1.0/Modules/DeliveryOptimization/DeliveryOptimization.psd1') -DisableNameChecking
            $config = Get-DOConfig
            [pscustomobject]@{ Mode = [string](Get-DODownloadMode); Provider = [string]$config.DownloadModeProvider } | ConvertTo-Json -Compress
            """);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var result = await ProcessRunner.RunAsync(startup, cancellationToken: timeout.Token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (result.StartFailed || result.Cancelled || !result.HasExitCode || result.ExitCode != 0 || result.OutputIncomplete)
            return OptimizationObservation.Unavailable;
        try
        {
            var data = JsonSerializer.Deserialize<DeliveryReading>(string.Join('\n', result.Output));
            return DescribeDelivery(data?.Mode, data?.Provider);
        }
        catch (JsonException) { return OptimizationObservation.Unavailable; }
    }

    internal static OptimizationObservation DescribeDelivery(string? mode, string? provider)
    {
        var modeKey = mode switch
        {
            "CdnOnly" => "Optimization.DeliveryCdn",
            "Lan" => "Optimization.DeliveryLan",
            "Group" => "Optimization.DeliveryGroup",
            "Internet" => "Optimization.DeliveryInternet",
            "Simple" => "Optimization.DeliverySimple",
            _ => null,
        };
        if (modeKey is null || string.IsNullOrWhiteSpace(provider)) return OptimizationObservation.Unknown;
        var state = provider switch
        {
            "DefaultProvider" => OptimizationState.NotConfigured,
            "UserProvider" or "User" => OptimizationState.Observed,
            "GroupPolicy" or "GroupPolicyProvider" or "MdmProvider" or "MDMProvider" or "Mdm" => OptimizationState.Managed,
            _ => OptimizationState.Unknown,
        };
        return new(state, LocalizationService.Source(modeKey));
    }

    public bool Open(string destination) => OpenForDesktop(destination);

    internal static bool OpenForDesktop(string destination)
    {
        if (!MatchesInteractiveUser()) return false;
        if (destination == "Microsoft.PowerOptions")
        {
            var control = new ProcessStartInfo(Path.Combine(System.Environment.SystemDirectory, "control.exe"))
            { UseShellExecute = false, WorkingDirectory = System.Environment.SystemDirectory };
            foreach (var argument in new[] { "/name", "Microsoft.PowerOptions", "/page", "pageGlobalSettings" })
                control.ArgumentList.Add(argument);
            return WindowsExternalNavigation.Start(control);
        }
        return WindowsExternalNavigation.Start(new ProcessStartInfo(destination) { UseShellExecute = true });
    }

    private sealed record DeliveryReading(string? Mode, string? Provider);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OsVersion
    {
        internal int Size;
        private int Major, Minor;
        internal int Build;
        private int Platform;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] private string ServicePack;
        private ushort ServicePackMajor, ServicePackMinor, SuiteMask;
        internal byte ProductType;
        private byte Reserved;
    }

    [DllImport("ntdll.dll", ExactSpelling = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RtlGetVersion(ref OsVersion version);
}
