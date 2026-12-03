using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Functional;

public enum ServiceRunState { Running, Stopped, Pending, Unavailable }
public enum ServiceStartMode { Automatic, AutomaticDelayed, Manual, Disabled, Unknown }
public enum ServiceManagement { Manageable, RequiresAdministrator, Protected, CriticalDependency, ExternallyManaged, Unproven, Unavailable }
public enum ServiceChangeStatus { Applied, Restored, Cancelled, Conflict, Unavailable, Failed, Unconfirmed }

public sealed record ServiceReading(string Name, ServiceRunState State, ServiceStartMode StartMode)
{
    public ServiceManagement Management { get; init; } = ServiceManagement.Unproven;
    /// <summary>Há backup do WinCore para este serviço.</summary>
    public bool Changed { get; init; }
    public bool CanRestore { get; init; }
}

/// <summary>Configuração do SCM que identifica o serviço e o que o WinCore altera.</summary>
internal sealed record ServiceSnapshot(uint ServiceType, string BinaryPath, uint StartType, bool Delayed, bool? HasDependents);

internal interface IServiceInventoryPlatform
{
    ServiceReading Read(string name);
    /// <summary>null quando o serviço não existe ou não pode ser consultado.</summary>
    ServiceSnapshot? Query(string name) => null;
    OperationAccess ChangeAccess(string name) => OperationAccess.Unsupported;
    ManagementAuthority ReadAuthority() => ManagementAuthority.Unknown;
    /// <summary>true = política local define a inicialização do serviço; null = não foi possível verificar.</summary>
    bool? LocalServicePolicy(string name) => null;
    /// <summary>Muda só o tipo de inicialização se a configuração atual ainda for <paramref name="expected"/>.</summary>
    bool CompareExchangeStart(string name, ServiceSnapshot expected, uint startType, bool delayed) => false;
}

internal sealed class PrivacyServiceInventory(IServiceInventoryPlatform platform, FunctionalStateStore? store = null)
{
    internal static readonly string[] Catalog = ["DiagTrack", "dmwappushservice", "RetailDemo", "MapsBroker", "RemoteRegistry", "WerSvc", "Spooler", "SysMain", "WSearch", "XboxGipSvc", "XblAuthManager", "XblGameSave", "XboxNetApiSvc", "lfsvc", "PhoneSvc", "WbioSrvc"];
    // Únicos serviços cuja inicialização pode ser alterada: sem dependentes, hospedados no svchost do
    // sistema e cuja desativação só afeta o modo de demonstração e os mapas offline.
    internal static readonly string[] Manageable = ["RetailDemo", "MapsBroker"];
    private const uint Auto = 2, Demand = 3, Off = 4;

    private sealed record Backup(int Version, string Name, uint ServiceType, string BinaryPath, uint BeforeStart, bool BeforeDelayed, uint AfterStart);

    internal Task<IReadOnlyList<ServiceReading>> ReadAsync(CancellationToken token) => Task.Run<IReadOnlyList<ServiceReading>>(() =>
        Catalog.Select(name => { token.ThrowIfCancellationRequested(); return Evaluate(name); }).ToArray(), token);

    private ServiceReading Evaluate(string name)
    {
        var reading = platform.Read(name);
        if (!Manageable.Contains(name))
            return reading with { Management = reading.State == ServiceRunState.Unavailable ? ServiceManagement.Unavailable : Fixed(name) };
        try
        {
            var snapshot = platform.Query(name);
            var backup = ReadBackup(name);
            return reading with
            {
                Management = reading.State == ServiceRunState.Unavailable ? ServiceManagement.Unavailable : Classify(name, snapshot),
                Changed = backup is not null,
                CanRestore = backup is not null && (snapshot is not null && Restored(snapshot, backup) || Check(name, null, snapshot, backup) is null),
            };
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException)
        { return reading with { Management = ServiceManagement.Unproven }; }
    }

    private static ServiceManagement Fixed(string name) => name switch
    {
        "RemoteRegistry" or "WbioSrvc" => ServiceManagement.Protected,
        "dmwappushservice" or "Spooler" or "WSearch" => ServiceManagement.CriticalDependency,
        _ => ServiceManagement.Unproven,
    };

    private ServiceManagement Classify(string name, ServiceSnapshot? snapshot)
    {
        if (snapshot is null) return ServiceManagement.Unavailable;
        if (!IsSystemSvchost(snapshot)) return ServiceManagement.Unproven;
        if (snapshot.HasDependents != false) return ServiceManagement.CriticalDependency;
        if (snapshot.StartType is not (Auto or Demand or Off)) return ServiceManagement.Protected;
        var authority = platform.ReadAuthority();
        if (authority == ManagementAuthority.Organization) return ServiceManagement.ExternallyManaged;
        if (authority != ManagementAuthority.Local) return ServiceManagement.Unproven;
        switch (platform.LocalServicePolicy(name))
        {
            case true: return ServiceManagement.ExternallyManaged;
            case null: return ServiceManagement.Unproven;
        }
        return platform.ChangeAccess(name) switch
        {
            OperationAccess.Available => ServiceManagement.Manageable,
            OperationAccess.RequiresElevation => ServiceManagement.RequiresAdministrator,
            _ => ServiceManagement.Unproven,
        };
    }

    // Identidade: serviço Win32 hospedado no svchost.exe de System32, não um binário substituto.
    internal static bool IsSystemSvchost(ServiceSnapshot snapshot) =>
        (snapshot.ServiceType & 0x30) != 0 &&
        Environment.ExpandEnvironmentVariables(snapshot.BinaryPath.Trim().Replace("\"", ""))
            .StartsWith(Path.Combine(Environment.SystemDirectory, "svchost.exe") + " -k ", StringComparison.OrdinalIgnoreCase);

    /// <summary>target null = restaurar o tipo de inicialização salvo antes da alteração do WinCore.</summary>
    internal async Task<ServiceChangeStatus> ChangeAsync(string name, ServiceStartMode? target,
        Func<ServiceReading, ServiceStartMode?, bool> confirm, CancellationToken token)
    {
        if (store is null || !Manageable.Contains(name) || target is not (null or ServiceStartMode.Manual or ServiceStartMode.Disabled))
            return ServiceChangeStatus.Unavailable;
        if (token.IsCancellationRequested) return ServiceChangeStatus.Cancelled;
        ServiceSnapshot? snapshot;
        Backup? backup;
        ServiceReading reading;
        try
        {
            (snapshot, backup, reading) = await Task.Run(() => (platform.Query(name), ReadBackup(name), Evaluate(name)), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return ServiceChangeStatus.Cancelled; }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException) { return ServiceChangeStatus.Failed; }
        // Já está no estado original: só descarta o backup, nada é gravado no serviço.
        if (target is null && backup is not null && snapshot is not null && Restored(snapshot, backup))
            return await Task.Run(() => Commit(name, null, snapshot, backup), CancellationToken.None);
        if (Check(name, target, snapshot, backup) is { } blocked) return blocked;
        if (token.IsCancellationRequested || !confirm(reading, target)) return ServiceChangeStatus.Cancelled;
        return await Task.Run(() => Commit(name, target, snapshot!, backup), CancellationToken.None);
    }

    private ServiceChangeStatus Commit(string name, ServiceStartMode? target, ServiceSnapshot expected, Backup? expectedBackup)
    {
        var journalled = false;
        try
        {
            using var held = store!.Lock();
            var backup = ReadBackup(name);
            var snapshot = platform.Query(name);
            // Revalidação após a confirmação: outra origem pode ter mudado o serviço ou o backup.
            if (snapshot is null || snapshot != expected || backup != expectedBackup) return ServiceChangeStatus.Conflict;
            if (target is null && backup is not null && Restored(snapshot, backup))
            {
                store.Delete(name);
                return ServiceChangeStatus.Restored;
            }
            if (Check(name, target, snapshot, backup) is { } blocked) return blocked;

            if (target is null)
            {
                journalled = true;
                var exchanged = platform.CompareExchangeStart(name, snapshot, backup!.BeforeStart, backup.BeforeDelayed);
                var restored = platform.Query(name);
                if (restored is not null && Restored(restored, backup))
                {
                    store.Delete(name);
                    return ServiceChangeStatus.Restored;
                }
                return !exchanged && restored == snapshot ? ServiceChangeStatus.Conflict : ServiceChangeStatus.Unconfirmed;
            }

            var code = target == ServiceStartMode.Disabled ? Off : Demand;
            store.Save(name, new Backup(1, name, snapshot.ServiceType, snapshot.BinaryPath, snapshot.StartType, snapshot.Delayed, code));
            journalled = true;
            // false = a releitura dentro da plataforma divergiu e nada foi gravado.
            if (!platform.CompareExchangeStart(name, snapshot, code, snapshot.Delayed))
            {
                store.Delete(name);
                return ServiceChangeStatus.Conflict;
            }
            var after = platform.Query(name);
            return after is not null && SameIdentity(after, snapshot) && after.StartType == code
                ? ServiceChangeStatus.Applied : ServiceChangeStatus.Unconfirmed;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException)
        { return journalled ? ServiceChangeStatus.Unconfirmed : ServiceChangeStatus.Failed; }
    }

    private ServiceChangeStatus? Check(string name, ServiceStartMode? target, ServiceSnapshot? snapshot, Backup? backup)
    {
        if (snapshot is null) return backup is null ? ServiceChangeStatus.Unavailable : ServiceChangeStatus.Conflict;
        if (target is null)
        {
            if (backup is null) return ServiceChangeStatus.Unavailable;
            // Removido, substituído ou reconfigurado por outra origem: preservar o backup e não sobrescrever.
            if (!SameIdentity(snapshot, backup) || snapshot.StartType != backup.AfterStart) return ServiceChangeStatus.Conflict;
            if (!IsSystemSvchost(snapshot) || platform.ReadAuthority() != ManagementAuthority.Local ||
                platform.LocalServicePolicy(name) != false || platform.ChangeAccess(name) != OperationAccess.Available)
                return ServiceChangeStatus.Unavailable;
            return null;
        }
        if (backup is not null) return ServiceChangeStatus.Conflict;
        if (Classify(name, snapshot) != ServiceManagement.Manageable) return ServiceChangeStatus.Unavailable;
        return snapshot.StartType == (target == ServiceStartMode.Disabled ? Off : Demand) ? ServiceChangeStatus.Unavailable : null;
    }

    private static bool SameIdentity(ServiceSnapshot a, ServiceSnapshot b) =>
        a.ServiceType == b.ServiceType && string.Equals(a.BinaryPath, b.BinaryPath, StringComparison.OrdinalIgnoreCase);

    private static bool SameIdentity(ServiceSnapshot a, Backup b) =>
        a.ServiceType == b.ServiceType && string.Equals(a.BinaryPath, b.BinaryPath, StringComparison.OrdinalIgnoreCase);

    private static bool Restored(ServiceSnapshot snapshot, Backup backup) => SameIdentity(snapshot, backup) &&
        snapshot.StartType == backup.BeforeStart && (backup.BeforeStart != Auto || snapshot.Delayed == backup.BeforeDelayed);

    private Backup? ReadBackup(string name)
    {
        var backup = store?.Read<Backup>(name);
        if (backup is not null && (backup.Version != 1 || backup.Name != name || backup.BeforeStart is not (Auto or Demand or Off) ||
            backup.AfterStart is not (Demand or Off) || string.IsNullOrWhiteSpace(backup.BinaryPath)))
            throw new InvalidDataException("Invalid service backup.");
        return backup;
    }
}

internal sealed class WindowsServiceInventory : IServiceInventoryPlatform
{
    private const uint QueryConfig = 0x0001, ChangeConfig = 0x0002, QueryStatus = 0x0004, EnumerateDependents = 0x0008, NoChange = 0xFFFFFFFF;

    public ManagementAuthority ReadAuthority() => WindowsManagementAuthority.Read();

    // Modelo de segurança da GPO local ("System Services"): é a fonte local documentada que fixa a
    // inicialização de serviços e a reaplica. Domínio e MDM já bloqueiam pela autoridade.
    internal static string LocalSecurityTemplate => Path.Combine(Environment.SystemDirectory,
        @"GroupPolicy\Machine\Microsoft\Windows NT\SecEdit\GptTmpl.inf");

    public bool? LocalServicePolicy(string name)
    {
        try
        {
            if (!File.Exists(LocalSecurityTemplate)) return false;
            return TemplateConfiguresService(File.ReadAllLines(LocalSecurityTemplate), name);
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }

    /// <summary>null quando a seção de serviços existe mas uma linha não pode ser interpretada.</summary>
    internal static bool? TemplateConfiguresService(IEnumerable<string> lines, string name)
    {
        var inSection = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inSection = line.Equals("[Service General Setting]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection || line.Length == 0 || line.StartsWith(';')) continue;
            var comma = line.IndexOf(',');
            if (comma <= 0) return null;
            if (line[..comma].Trim().Trim('"').Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public ServiceReading Read(string name)
    {
        if (!PrivacyServiceInventory.Catalog.Contains(name, StringComparer.Ordinal)) throw new ArgumentException("Unknown service", nameof(name));
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) return Unavailable(name);
        using var service = OpenService(manager, name, QueryConfig | QueryStatus);
        if (service.IsInvalid) return Unavailable(name);
        var status = new ServiceStatusProcess();
        var state = QueryServiceStatusEx(service, 0, ref status, Marshal.SizeOf<ServiceStatusProcess>(), out _)
            ? status.CurrentState switch { 1 => ServiceRunState.Stopped, 4 => ServiceRunState.Running, >= 2 and <= 7 => ServiceRunState.Pending, _ => ServiceRunState.Unavailable }
            : ServiceRunState.Unavailable;
        var config = Config(service);
        if (config is null) return new(name, state, ServiceStartMode.Unknown);
        var mode = config.StartType switch { 2 => ServiceStartMode.Automatic, 3 => ServiceStartMode.Manual, 4 => ServiceStartMode.Disabled, _ => ServiceStartMode.Unknown };
        if (mode == ServiceStartMode.Automatic && config.Delayed) mode = ServiceStartMode.AutomaticDelayed;
        return new(name, state, mode);
    }

    public ServiceSnapshot? Query(string name)
    {
        if (!PrivacyServiceInventory.Manageable.Contains(name, StringComparer.Ordinal)) throw new ArgumentException("Unmanaged service", nameof(name));
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) return null;
        using var service = OpenService(manager, name, QueryConfig | EnumerateDependents);
        return service.IsInvalid ? null : Config(service);
    }

    public OperationAccess ChangeAccess(string name)
    {
        if (!PrivacyServiceInventory.Manageable.Contains(name, StringComparer.Ordinal)) return OperationAccess.Unsupported;
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) return OperationAccess.Unsupported;
        // Abrir com SERVICE_CHANGE_CONFIG só verifica o direito efetivo; nada é alterado.
        using var service = OpenService(manager, name, QueryConfig | ChangeConfig);
        if (!service.IsInvalid) return OperationAccess.Available;
        return Marshal.GetLastWin32Error() == 5 && !Environment.IsPrivilegedProcess ? OperationAccess.RequiresElevation : OperationAccess.Unsupported;
    }

    // shortcut: o SCM não oferece comparar-e-trocar; a janela entre a releitura e a gravação fica
    // aberta a outro processo e é coberta pela verificação posterior no serviço.
    public bool CompareExchangeStart(string name, ServiceSnapshot expected, uint startType, bool delayed)
    {
        if (!PrivacyServiceInventory.Manageable.Contains(name, StringComparer.Ordinal) || startType is not (2 or 3 or 4)) return false;
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) return false;
        using var service = OpenService(manager, name, QueryConfig | ChangeConfig | EnumerateDependents);
        if (service.IsInvalid || Config(service) != expected) return false;
        if (!ChangeServiceConfig(service, NoChange, startType, NoChange, null, null, IntPtr.Zero, null, null, null, null))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (startType == 2 && delayed != expected.Delayed)
        {
            var info = new DelayedInfo { Delayed = delayed ? 1 : 0 };
            if (!ChangeServiceConfig2(service, 3, ref info)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        return true;
    }

    private static ServiceSnapshot? Config(ServiceHandle service)
    {
        QueryServiceConfig(service, IntPtr.Zero, 0, out var needed);
        if (needed <= 0 || needed > 1024 * 1024) return null;
        var buffer = Marshal.AllocHGlobal(needed);
        try
        {
            if (!QueryServiceConfig(service, buffer, needed, out _)) return null;
            var config = Marshal.PtrToStructure<ServiceConfig>(buffer);
            var delayed = new DelayedInfo();
            if (config.StartType == 2 && !QueryServiceConfig2(service, 3, ref delayed, Marshal.SizeOf<DelayedInfo>(), out _)) return null;
            // ERROR_MORE_DATA (234) indica dependentes; outra falha deixa a resposta desconhecida.
            bool? dependents = EnumDependentServices(service, 3, IntPtr.Zero, 0, out _, out var count) ? count != 0
                : Marshal.GetLastWin32Error() == 234 ? true : null;
            return new(config.ServiceType, Marshal.PtrToStringUni(config.BinaryPathName) ?? "", config.StartType, delayed.Delayed != 0, dependents);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static ServiceReading Unavailable(string name) => new(name, ServiceRunState.Unavailable, ServiceStartMode.Unknown);
    [StructLayout(LayoutKind.Sequential)] private struct ServiceConfig { public uint ServiceType, StartType, ErrorControl; public IntPtr BinaryPathName, LoadOrderGroup; public uint TagId; public IntPtr Dependencies, ServiceStartName, DisplayName; }
    [StructLayout(LayoutKind.Sequential)] private struct ServiceStatusProcess { public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint, ProcessId, ServiceFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct DelayedInfo { public int Delayed; }
    private sealed class ServiceHandle : SafeHandleZeroOrMinusOneIsInvalid { private ServiceHandle() : base(true) { } protected override bool ReleaseHandle() => CloseServiceHandle(handle); }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ServiceHandle OpenService(ServiceHandle manager, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryServiceStatusEx(ServiceHandle service, int level, ref ServiceStatusProcess status, int size, out int needed);
    [DllImport("advapi32.dll", EntryPoint = "QueryServiceConfigW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryServiceConfig(ServiceHandle service, IntPtr config, int size, out int needed);
    [DllImport("advapi32.dll", EntryPoint = "QueryServiceConfig2W", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryServiceConfig2(ServiceHandle service, int level, ref DelayedInfo config, int size, out int needed);
    [DllImport("advapi32.dll", EntryPoint = "EnumDependentServicesW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumDependentServices(ServiceHandle service, uint state, IntPtr services, int size, out int needed, out int count);
    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig(ServiceHandle service, uint type, uint start, uint error, string? binary, string? group, IntPtr tag, string? dependencies, string? account, string? password, string? display);
    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ChangeServiceConfig2(ServiceHandle service, int level, ref DelayedInfo info);
}
