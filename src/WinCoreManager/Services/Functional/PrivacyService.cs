using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Services.Functional;

public sealed record PrivacyOption(string Id, bool DeviceScope, int MinimumBuild, bool EnterpriseOnly = false, bool RestoreOnly = false,
    int? MinimumApplyBuild = null);
public enum PrivacyPolicyState { Unconfigured, Restricted, ConfiguredExternally, PendingRecovery, Unavailable }
public enum PrivacyOrigin { None, WinCore, Policy, Mdm }
public enum PrivacyPreference { Unknown, FeedbackNever, FeedbackAutomatic, FeedbackOther, FeedbackAlways, FeedbackDaily, FeedbackWeekly }
public sealed record PrivacyReading(PrivacyOption Option, PrivacyPolicyState State, bool CanApply, bool CanUndo)
{
    public PrivacyPreference Preference { get; init; } = PrivacyPreference.Unknown;
    public int? PolicyValue { get; init; }
    public PrivacyOrigin Origin { get; init; }
    internal OperationAccess Access { get; init; } = OperationAccess.Unsupported;
    internal ManagementAuthority Authority { get; init; } = ManagementAuthority.Unknown;
    internal bool HasReceipt { get; init; }
}
public enum PrivacyChangeStatus { Applied, Undone, Cancelled, Conflict, Unavailable, Failed, Unconfirmed }
public enum ProtectionState { Enabled, Disabled, Unknown }
public sealed record ProtectionReading(string Id, ProtectionState State, string Evidence);

internal interface IPrivacyPlatform
{
    bool CanWrite(PrivacyOption option);
    bool SupportsNewPolicy(PrivacyOption option) => !option.RestoreOnly;
    OperationAccess Access(PrivacyOption option) => CanWrite(option) ? OperationAccess.Available : OperationAccess.Unsupported;
    Func<PrivacyOption, bool, OperationAccess> ReadAccess(ManagementAuthority authority) => (option, _) => Access(option);
    string UserSid() => WindowsSessionCapabilities.CurrentUserSid();
    bool CompetingPolicy(PrivacyOption option) => false;
    int? Read(PrivacyOption option);
    PrivacyPreference ReadPreference(PrivacyOption option) => PrivacyPreference.Unknown;
    ManagementAuthority ReadAuthority() => ManagementAuthority.Unknown;
    bool MdmConfigured(PrivacyOption option) => false;
    bool CompareExchange(PrivacyOption option, int? expected, int? desired);
}

internal sealed class PrivacyService(IPrivacyPlatform platform, FunctionalStateStore userStore, FunctionalStateStore machineStore)
{
    // v1 journals recorded an absent value and wrote a DWORD. v2 binds the same invariant to the operator SID.
    private sealed record Backup(int Version, string Id, int? Before, int After, string? Owner = null);
    internal static IReadOnlyList<PrivacyOption> Options { get; } = Array.AsReadOnly<PrivacyOption>(
    [
        new("advertising-id", true, 14393),
        new("optional-diagnostics", true, 19041),
        new("tailored-experiences", false, 15063),
        new("windows-tips", true, 14393, EnterpriseOnly: true, RestoreOnly: true),
        new("feedback-requests", true, 14393),
        new("writing-personalization", true, 14393, MinimumApplyBuild: 17763),
        new("clipboard-sync", true, 17763),
        new("cloud-search", true, 16299),
    ]);

    internal Task<IReadOnlyList<PrivacyReading>> ReadAsync(CancellationToken token) =>
        Task.Run<IReadOnlyList<PrivacyReading>>(() =>
        {
            var owner = platform.UserSid();
            var authority = platform.ReadAuthority();
            var accessFor = platform.ReadAccess(authority);
            return Options.Select(option =>
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (accessFor(option, false) == OperationAccess.WrongUser)
                        return new PrivacyReading(option, PrivacyPolicyState.Unavailable, false, false) { Access = OperationAccess.WrongUser };
                    var mdm = platform.MdmConfigured(option);
                    var competing = platform.CompetingPolicy(option);
                    var access = competing ? OperationAccess.PolicyManaged : accessFor(option, mdm);
                    var current = platform.Read(option);
                    var backup = ReadBackup(Store(option), option);
                    var owned = backup is not null && Owns(backup, owner);
                    var writable = access == OperationAccess.Available && !mdm;
                    var applied = owned && current == backup!.After;
                    var origin = mdm ? PrivacyOrigin.Mdm : competing ? PrivacyOrigin.Policy : applied ? PrivacyOrigin.WinCore
                        : current is not null ? PrivacyOrigin.Policy : PrivacyOrigin.None;
                    var state = backup is not null && (!applied || mdm || competing) ? PrivacyPolicyState.PendingRecovery
                        : applied ? PrivacyPolicyState.Restricted
                        : current is not null || mdm || competing ? PrivacyPolicyState.ConfiguredExternally : PrivacyPolicyState.Unconfigured;
                    return new PrivacyReading(option, state, writable && backup is null && current is null && platform.SupportsNewPolicy(option),
                        writable && owned && (current == backup!.After || current == backup.Before))
                    {
                        Access = (current is not null || mdm) && backup is null ? OperationAccess.PolicyManaged : access,
                        Preference = platform.ReadPreference(option), Authority = authority,
                        PolicyValue = current, Origin = origin, HasReceipt = backup is not null,
                    };
                }
                catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException or JsonException)
                { return new PrivacyReading(option, PrivacyPolicyState.Unavailable, false, false); }
            }).ToArray();
        }, token);

    internal Task<PrivacyChangeStatus> ChangeAsync(string id, bool undo, Func<PrivacyOption, bool, bool> confirm, CancellationToken token)
    {
        var option = Options.SingleOrDefault(x => x.Id == id);
        if (option is null || !undo && !platform.SupportsNewPolicy(option)) return Task.FromResult(PrivacyChangeStatus.Unavailable);
        if (token.IsCancellationRequested || !confirm(option, undo)) return Task.FromResult(PrivacyChangeStatus.Cancelled);
        return Task.Run(() => Change(option, undo, token), CancellationToken.None);
    }

    private PrivacyChangeStatus Change(PrivacyOption option, bool undo, CancellationToken token)
    {
        var journalled = false;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!platform.CanWrite(option) || platform.MdmConfigured(option) || platform.CompetingPolicy(option))
                return PrivacyChangeStatus.Unavailable;
            var owner = platform.UserSid();
            var store = Store(option);
            using var held = store.Lock();
            var backup = ReadBackup(store, option);
            var current = platform.Read(option);
            token.ThrowIfCancellationRequested();

            if (undo)
            {
                if (backup is null || !Owns(backup, owner) || current != backup.After && current != backup.Before)
                    return PrivacyChangeStatus.Conflict;
                if (platform.UserSid() != owner || !platform.CanWrite(option) || platform.MdmConfigured(option) || platform.CompetingPolicy(option))
                    return PrivacyChangeStatus.Unavailable;
                journalled = true;
                if (current != backup.Before && !platform.CompareExchange(option, backup.After, backup.Before))
                    return PrivacyChangeStatus.Unconfirmed;
                if (platform.Read(option) != backup.Before || platform.UserSid() != owner || platform.MdmConfigured(option) || platform.CompetingPolicy(option))
                    return PrivacyChangeStatus.Unconfirmed;
                store.Delete(option.Id);
                return PrivacyChangeStatus.Undone;
            }

            // A pre-existing policy is managed elsewhere. Only claim unconfigured values.
            if (backup is not null || current is not null) return PrivacyChangeStatus.Conflict;
            var after = WindowsPrivacyPlatform.RestrictedValue(option);
            store.Save(option.Id, new Backup(2, option.Id, current, after, owner));
            journalled = true;
            if (token.IsCancellationRequested)
            {
                store.Delete(option.Id);
                return PrivacyChangeStatus.Cancelled;
            }
            if (platform.UserSid() != owner || !platform.CanWrite(option) || platform.MdmConfigured(option) || platform.CompetingPolicy(option) ||
                !platform.CompareExchange(option, current, after))
            {
                store.Delete(option.Id);
                return PrivacyChangeStatus.Conflict;
            }
            return platform.Read(option) == after && platform.UserSid() == owner && !platform.MdmConfigured(option) && !platform.CompetingPolicy(option)
                ? PrivacyChangeStatus.Applied : PrivacyChangeStatus.Unconfirmed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return PrivacyChangeStatus.Cancelled; }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException or JsonException)
        { return journalled ? PrivacyChangeStatus.Unconfirmed : PrivacyChangeStatus.Failed; }
    }

    private FunctionalStateStore Store(PrivacyOption option) => option.DeviceScope ? machineStore : userStore;
    private static bool Owns(Backup backup, string owner) => backup.Version == 1 || backup.Owner == owner;

    private static Backup? ReadBackup(FunctionalStateStore store, PrivacyOption option)
    {
        var backup = store.Read<Backup>(option.Id);
        if (backup is not null && (backup.Version is not (1 or 2) || backup.Id != option.Id || backup.Before is not null ||
            backup.Version == 2 && string.IsNullOrEmpty(backup.Owner) ||
            backup.After != WindowsPrivacyPlatform.RestrictedValue(option)))
            throw new InvalidDataException("Invalid privacy backup.");
        return backup;
    }
}

internal sealed class WindowsPrivacyPlatform : IPrivacyPlatform
{
    private const string Policy = @"SOFTWARE\Policies\Microsoft\Windows\";
    private const string DataCollection = Policy + "DataCollection";
    private const string Cloud = Policy + "CloudContent";
    private static (string Path, string Name, int Restricted) Address(string id) => id switch
    {
        "advertising-id" => (Policy + "AdvertisingInfo", "DisabledByGroupPolicy", 1),
        "optional-diagnostics" => (DataCollection, "AllowTelemetry", 1),
        "tailored-experiences" => (Cloud, "DisableTailoredExperiencesWithDiagnosticData", 1),
        "windows-tips" => (Cloud, "DisableSoftLanding", 1),
        "feedback-requests" => (DataCollection, "DoNotShowFeedbackNotifications", 1),
        "clipboard-sync" => (Policy + "System", "AllowCrossDeviceClipboard", 0),
        "cloud-search" => (Policy + "Windows Search", "AllowCloudSearch", 0),
        "writing-personalization" => (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\TextInput", "AllowLinguisticDataCollection", 0),
        _ => throw new ArgumentException(nameof(id)),
    };

    internal static int RestrictedValue(PrivacyOption option) => Address(option.Id).Restricted;
    // Policy CSP equivalente de cada opção (learn.microsoft.com/windows/client-management/mdm/policy-csp-*).
    private static (string Area, string Name) Csp(string id) => id switch
    {
        "advertising-id" => ("Privacy", "DisableAdvertisingId"),
        "optional-diagnostics" => ("System", "AllowTelemetry"),
        "tailored-experiences" => ("Experience", "AllowTailoredExperiencesWithDiagnosticData"),
        "windows-tips" => ("Experience", "AllowWindowsTips"),
        "feedback-requests" => ("Experience", "DoNotShowFeedbackNotifications"),
        "writing-personalization" => ("TextInput", "AllowLinguisticDataCollection"),
        "clipboard-sync" => ("Privacy", "AllowCrossDeviceClipboard"),
        "cloud-search" => ("Search", "AllowCloudSearch"),
        _ => throw new ArgumentException(nameof(id)),
    };

    public bool CanWrite(PrivacyOption option) => Access(option) == OperationAccess.Available;
    public bool SupportsNewPolicy(PrivacyOption option) => CanApplyOnBuild(option, System.Environment.OSVersion.Version.Build);
    public ManagementAuthority ReadAuthority() => WindowsManagementAuthority.Read();

    public OperationAccess Access(PrivacyOption option)
    {
        try
        {
            var read = ReadAccess(ReadAuthority());
            var access = read(option, false);
            return access is OperationAccess.Available or OperationAccess.RequiresElevation
                ? CompetingPolicy(option) ? OperationAccess.PolicyManaged : read(option, MdmConfigured(option))
                : access;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return OperationAccess.NotHomologated; }
    }

    public Func<PrivacyOption, bool, OperationAccess> ReadAccess(ManagementAuthority authority)
    {
        var environment = new WindowsOptimizationPlatform().Environment();
        var session = WindowsSessionCapabilities.AdministratorAccess;
        return (option, mdm) => !environment.DesktopMatches ? OperationAccess.WrongUser
            : !SupportsPolicy(option, environment) ? OperationAccess.Unsupported
            : Authorize(authority, mdm, session);
    }

    internal static bool SupportsPolicy(PrivacyOption option, OptimizationEnvironment environment) =>
        environment.WindowsClient && environment.Build >= option.MinimumBuild &&
        (option.EnterpriseOnly ? environment.EnterpriseExperiencePolicies : environment.AdministrativePoliciesSupported);

    internal static bool CanApplyOnBuild(PrivacyOption option, int build) =>
        !option.RestoreOnly && build >= (option.MinimumApplyBuild ?? option.MinimumBuild);

    // Decisão por opção: não há precedência universal entre GPO e MDM, então qualquer fonte
    // administrativa da própria opção bloqueia; um valor já presente é tratado no serviço.
    // mdm null = sonda falhou. Domínio, Entra (dispositivo) ou MDM bloqueiam o dispositivo todo.
    internal static OperationAccess Authorize(ManagementAuthority authority, bool? mdm, OperationAccess session) =>
        authority == ManagementAuthority.Unknown || mdm is null ? OperationAccess.NotHomologated
        : authority == ManagementAuthority.Organization || mdm == true ? OperationAccess.PolicyManaged
        : session;

    public bool MdmConfigured(PrivacyOption option)
    {
        var (area, name) = Csp(option.Id);
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        var user = identity.User?.Value ?? throw new UnauthorizedAccessException();
        using var root = Open(RegistryHive.LocalMachine);
        foreach (var scope in new[] { "device", user })
        {
            using var key = root.OpenSubKey($@"SOFTWARE\Microsoft\PolicyManager\current\{scope}\{area}");
            if (key?.GetValue(name) is not null || key?.GetValue(name + "_ProviderSet") is not null) return true;
        }
        return false;
    }

    public bool CompetingPolicy(PrivacyOption option)
    {
        // Diagnostic policy also exists at user scope. Keep the user's GPO separate from MDM.
        if (option.Id != "optional-diagnostics") return false;
        using var root = Open(RegistryHive.CurrentUser);
        using var policy = root.OpenSubKey(DataCollection);
        return policy?.GetValue("AllowTelemetry") is not null;
    }

    public int? Read(PrivacyOption option)
    {
        var (path, name, _) = Address(option.Id);
        using var root = Open(option.DeviceScope ? RegistryHive.LocalMachine : RegistryHive.CurrentUser);
        using var key = root.OpenSubKey(path);
        return ReadValue(key, name);
    }

    public PrivacyPreference ReadPreference(PrivacyOption option)
    {
        if (option.Id != "feedback-requests") return PrivacyPreference.Unknown;
        using var root = Open(RegistryHive.CurrentUser);
        using var key = root.OpenSubKey(@"Software\Microsoft\Siuf\Rules");
        var period = key?.GetValue("PeriodInNanoSeconds");
        var count = key?.GetValue("NumberOfSIUFInPeriod");
        return InterpretFeedbackPreference(period, count);
    }

    internal static PrivacyPreference InterpretFeedbackPreference(object? period, object? count)
    {
        if (period is null && count is null) return PrivacyPreference.FeedbackAutomatic;
        long? ticks = period switch { int p when p >= 0 => p, long p when p >= 0 => p, _ => null };
        return (ticks, count) switch
        {
            (0, 0) => PrivacyPreference.FeedbackNever,
            (100000000, null) => PrivacyPreference.FeedbackAlways,
            (864000000000, 1) => PrivacyPreference.FeedbackDaily,
            (6048000000000, 1) => PrivacyPreference.FeedbackWeekly,
            _ => PrivacyPreference.FeedbackOther,
        };
    }

    public bool CompareExchange(PrivacyOption option, int? expected, int? desired)
    {
        if (!PrivacyService.Options.Contains(option) ||
            desired is not null && !SupportsNewPolicy(option) ||
            !(expected is null && desired == RestrictedValue(option) || desired is null && expected == RestrictedValue(option)))
            return false;
        if (!CanWrite(option)) return false;
        var (path, name, _) = Address(option.Id);
        using var root = Open(option.DeviceScope ? RegistryHive.LocalMachine : RegistryHive.CurrentUser);
        using var key = desired is null ? root.OpenSubKey(path, writable: true) : root.CreateSubKey(path, writable: true);
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        var hivePath = option.DeviceScope ? @"\REGISTRY\MACHINE"
            : $@"\REGISTRY\USER\{identity.User?.Value ?? throw new UnauthorizedAccessException()}";
        if (key is null || !WindowsStartupRunRegistry.MatchesPath(key.Handle, hivePath, path) ||
            ReadValue(key, name) != expected) return false;
        if (desired is int value) key.SetValue(name, value, RegistryValueKind.DWord);
        else key.DeleteValue(name, throwOnMissingValue: true);
        key.Flush();
        return true;
    }

    private static int? ReadValue(RegistryKey? key, string name) =>
        key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) switch
        {
            null => null,
            int value when key.GetValueKind(name) == RegistryValueKind.DWord => value,
            _ => throw new InvalidDataException("Unexpected policy value type."),
        };

    internal static RegistryKey Open(RegistryHive hive) => RegistryKey.OpenBaseKey(hive,
        Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
}

internal static class WindowsProtectionInventory
{
    internal static Task<IReadOnlyList<ProtectionReading>> ReadAsync(CancellationToken token) =>
        Task.Run<IReadOnlyList<ProtectionReading>>(() =>
        {
            token.ThrowIfCancellationRequested();
            var rows = new List<ProtectionReading>();
            Add("defender", "RealTimeProtectionEnabled", () =>
                Wmi(@"root\Microsoft\Windows\Defender", "MSFT_MpComputerStatus", "RealTimeProtectionEnabled") as bool?);
            token.ThrowIfCancellationRequested();
            rows.AddRange(Firewall());
            token.ThrowIfCancellationRequested();
            Add("smartscreen", "Explorer shell", SmartScreen);
            Add("uac", "EnableLUA", () => RegistryFlag(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA"));
            Add("memory-integrity", "Win32_DeviceGuard.SecurityServicesRunning", () =>
                Wmi(@"root\Microsoft\Windows\DeviceGuard", "Win32_DeviceGuard", "SecurityServicesRunning") is uint[] running
                    ? running.Contains(2u) : null);
            token.ThrowIfCancellationRequested();
            return rows;

            void Add(string id, string source, Func<bool?> probe)
            {
                try { rows.Add(new(id, State(probe()), source)); }
                catch (Exception ex) when (ProbeFailure(ex)) { rows.Add(new(id, ProtectionState.Unknown, source)); }
            }
        }, token);

    private static IReadOnlyList<ProtectionReading> Firewall()
    {
        var profiles = new[] { (1, "domain"), (2, "private"), (4, "public") };
        object? firewall = null;
        var rows = new List<ProtectionReading>();
        try
        {
            firewall = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", throwOnError: true)!);
            foreach (var (profile, id) in profiles)
            {
                bool? enabled;
                try { enabled = ((dynamic)firewall!).FirewallEnabled[profile]; }
                catch (Exception ex) when (ProbeFailure(ex)) { enabled = null; }
                rows.Add(new("firewall-" + id, State(enabled), "INetFwPolicy2"));
            }
        }
        catch (Exception ex) when (ProbeFailure(ex))
        { return profiles.Select(profile => new ProtectionReading("firewall-" + profile.Item2, ProtectionState.Unknown, "INetFwPolicy2")).ToArray(); }
        finally { if (firewall is not null && Marshal.IsComObject(firewall)) Marshal.ReleaseComObject(firewall); }
        return rows;
    }

    private static bool? SmartScreen()
    {
        var policy = RegistryFlag(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen");
        if (policy is not null) return policy;
        using var root = WindowsPrivacyPlatform.Open(RegistryHive.LocalMachine);
        using var shell = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer");
        return (shell?.GetValue("SmartScreenEnabled") as string) switch
        {
            "Off" => false,
            "RequireAdmin" or "Warn" or "Prompt" => true,
            _ => null,
        };
    }

    private static bool? RegistryFlag(string path, string name)
    {
        using var root = WindowsPrivacyPlatform.Open(RegistryHive.LocalMachine);
        using var key = root.OpenSubKey(path);
        return key?.GetValue(name) switch { 0 => false, 1 => true, _ => null };
    }

    private static object? Wmi(string scope, string type, string property)
    {
        using var search = new ManagementObjectSearcher(scope, $"SELECT {property} FROM {type}",
            new() { Timeout = TimeSpan.FromSeconds(5), ReturnImmediately = true });
        using var results = search.Get();
        foreach (ManagementBaseObject item in results)
            using (item) return item[property];
        return null;
    }

    private static ProtectionState State(bool? enabled) => enabled switch
    { true => ProtectionState.Enabled, false => ProtectionState.Disabled, _ => ProtectionState.Unknown };

    private static bool ProbeFailure(Exception ex) => StartupErrors.Expected(ex) ||
        ex is ManagementException or InvalidOperationException or InvalidCastException or TypeLoadException;
}
