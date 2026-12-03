using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Functional;

public sealed record PrivacyOption(string Id, bool DeviceScope, int MinimumBuild, bool EnterpriseOnly = false);
public enum PrivacyPolicyState { Unconfigured, Restricted, ConfiguredExternally, PendingRecovery, Unavailable }
public enum PrivacyPreference { Unknown, FeedbackNever, FeedbackAutomatic, FeedbackOther, FeedbackAlways, FeedbackDaily, FeedbackWeekly }
public sealed record PrivacyReading(PrivacyOption Option, PrivacyPolicyState State, bool CanApply, bool CanUndo)
{
    public PrivacyPreference Preference { get; init; } = PrivacyPreference.Unknown;
    internal OperationAccess Access { get; init; } = OperationAccess.Unsupported;
    internal ManagementAuthority Authority { get; init; } = ManagementAuthority.Unknown;
}
public enum PrivacyChangeStatus { Applied, Undone, Cancelled, Conflict, Unavailable, Failed, Unconfirmed }
public enum ProtectionState { Enabled, Disabled, Unknown }
public sealed record ProtectionReading(string Id, ProtectionState State, string Evidence);

internal interface IPrivacyPlatform
{
    bool CanWrite(PrivacyOption option);
    OperationAccess Access(PrivacyOption option) => CanWrite(option) ? OperationAccess.Available : OperationAccess.Unsupported;
    int? Read(PrivacyOption option);
    PrivacyPreference ReadPreference(PrivacyOption option) => PrivacyPreference.Unknown;
    ManagementAuthority ReadAuthority() => ManagementAuthority.Unknown;
    bool CompareExchange(PrivacyOption option, int? expected, int? desired);
}

internal sealed class PrivacyService(IPrivacyPlatform platform, FunctionalStateStore userStore, FunctionalStateStore machineStore)
{
    private sealed record Backup(int Version, string Id, int? Before, int After);
    internal static IReadOnlyList<PrivacyOption> Options { get; } = Array.AsReadOnly<PrivacyOption>(
    [
        new("advertising-id", true, 14393),
        new("optional-diagnostics", true, 19041),
        new("tailored-experiences", false, 15063),
        new("windows-tips", true, 14393, EnterpriseOnly: true),
        new("feedback-requests", true, 14393),
        new("writing-personalization", true, 14393),
        new("clipboard-sync", true, 17763),
    ]);

    internal Task<IReadOnlyList<PrivacyReading>> ReadAsync(CancellationToken token) =>
        Task.Run<IReadOnlyList<PrivacyReading>>(() => Options.Select(option =>
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var current = platform.Read(option);
                var access = platform.Access(option);
                var writable = access == OperationAccess.Available;
                var backup = ReadBackup(Store(option), option);
                var restricted = current == WindowsPrivacyPlatform.RestrictedValue(option);
                var state = backup is not null && current != backup.After ? PrivacyPolicyState.PendingRecovery
                    : restricted && backup is not null ? PrivacyPolicyState.Restricted
                    : current is null ? PrivacyPolicyState.Unconfigured : PrivacyPolicyState.ConfiguredExternally;
                return new PrivacyReading(option, state, writable && backup is null && current is null,
                    writable && backup is not null && (current == backup.After || current == backup.Before))
                { Access = current is not null && backup is null ? OperationAccess.PolicyManaged : access,
                    Preference = platform.ReadPreference(option), Authority = platform.ReadAuthority() };
            }
            catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException)
            { return new PrivacyReading(option, PrivacyPolicyState.Unavailable, false, false); }
        }).ToArray(), token);

    internal Task<PrivacyChangeStatus> ChangeAsync(string id, bool undo, Func<PrivacyOption, bool, bool> confirm, CancellationToken token)
    {
        var option = Options.SingleOrDefault(x => x.Id == id);
        if (option is null) return Task.FromResult(PrivacyChangeStatus.Unavailable);
        if (token.IsCancellationRequested || !confirm(option, undo)) return Task.FromResult(PrivacyChangeStatus.Cancelled);
        return Task.Run(() => Change(option, undo, token), CancellationToken.None);
    }

    private PrivacyChangeStatus Change(PrivacyOption option, bool undo, CancellationToken token)
    {
        var journalled = false;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!platform.CanWrite(option)) return PrivacyChangeStatus.Unavailable;
            var store = Store(option);
            using var held = store.Lock();
            var backup = ReadBackup(store, option);
            var current = platform.Read(option);
            token.ThrowIfCancellationRequested();

            if (undo)
            {
                if (backup is null || current != backup.After && current != backup.Before)
                    return PrivacyChangeStatus.Conflict;
                journalled = true;
                if (current != backup.Before &&
                    (!platform.CompareExchange(option, backup.After, backup.Before) || platform.Read(option) != backup.Before))
                    return PrivacyChangeStatus.Unconfirmed;
                store.Delete(option.Id);
                return PrivacyChangeStatus.Undone;
            }

            // A pre-existing policy is managed elsewhere. Only claim unconfigured values.
            if (backup is not null || current is not null) return PrivacyChangeStatus.Conflict;
            var after = WindowsPrivacyPlatform.RestrictedValue(option);
            store.Save(option.Id, new Backup(1, option.Id, current, after));
            journalled = true;
            if (token.IsCancellationRequested)
            {
                store.Delete(option.Id);
                return PrivacyChangeStatus.Cancelled;
            }
            if (!platform.CompareExchange(option, current, after))
            {
                store.Delete(option.Id);
                return PrivacyChangeStatus.Conflict;
            }
            return platform.Read(option) == after ? PrivacyChangeStatus.Applied : PrivacyChangeStatus.Unconfirmed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return PrivacyChangeStatus.Cancelled; }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException)
        { return journalled ? PrivacyChangeStatus.Unconfirmed : PrivacyChangeStatus.Failed; }
    }

    private FunctionalStateStore Store(PrivacyOption option) => option.DeviceScope ? machineStore : userStore;

    private static Backup? ReadBackup(FunctionalStateStore store, PrivacyOption option)
    {
        var backup = store.Read<Backup>(option.Id);
        if (backup is not null && (backup.Version != 1 || backup.Id != option.Id || backup.Before is not null ||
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
        "writing-personalization" => (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\TextInput", "AllowLinguisticDataCollection", 0),
        _ => throw new ArgumentException(nameof(id)),
    };

    internal static int RestrictedValue(PrivacyOption option) => Address(option.Id).Restricted;
    // A detecção de ingresso não comprova a precedência de todas as políticas externas.
    internal static bool PolicyWritesValidated => false;

    public bool CanWrite(PrivacyOption option) => Access(option) == OperationAccess.Available;
    public ManagementAuthority ReadAuthority() => WindowsManagementAuthority.Read();

    public OperationAccess Access(PrivacyOption option)
    {
        if (!PolicyWritesValidated) return OperationAccess.NotHomologated;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, option.MinimumBuild)) return OperationAccess.Unsupported;
        using var root = Open(RegistryHive.LocalMachine);
        using var version = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var edition = version?.GetValue("EditionID") as string ?? "";
        if (version?.GetValue("InstallationType") is not "Client") return OperationAccess.Unsupported;
        var enterprise = edition.StartsWith("Enterprise", StringComparison.OrdinalIgnoreCase) ||
            edition.StartsWith("Education", StringComparison.OrdinalIgnoreCase) ||
            edition.StartsWith("IoTEnterprise", StringComparison.OrdinalIgnoreCase);
        if (!enterprise && (option.EnterpriseOnly || !edition.StartsWith("Professional", StringComparison.OrdinalIgnoreCase)))
            return OperationAccess.Unsupported;
        if (WindowsManagementAuthority.Read() != ManagementAuthority.Local) return OperationAccess.PolicyManaged;
        var access = WindowsSessionCapabilities.AdministratorAccess;
        if (access != OperationAccess.Available) return access;
        return option.DeviceScope || WindowsSessionCapabilities.CanUseDesktopUser()
            ? OperationAccess.Available : OperationAccess.WrongUser;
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
        if (!CanWrite(option) || !PrivacyService.Options.Contains(option) ||
            !(expected is null && desired == RestrictedValue(option) || desired is null && expected == RestrictedValue(option)))
            return false;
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
