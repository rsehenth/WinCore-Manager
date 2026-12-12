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
public enum ServiceControl { Start, Stop, Restart }

public sealed record ServiceReading(string Name, ServiceRunState State, ServiceStartMode StartMode)
{
    public ServiceManagement Management { get; init; } = ServiceManagement.Unproven;
    /// <summary>Há backup do WinCore para este serviço.</summary>
    public bool Changed { get; init; }
    public bool CanRestore { get; init; }
    /// <summary>Inicializações que podem ser gravadas agora, já descontados dependentes, uso e o modo atual.</summary>
    public IReadOnlyList<ServiceStartMode> Targets { get; init; } = [];
    public IReadOnlyList<ServiceControl> Controls { get; init; } = [];
    public bool? HasDependents { get; init; }
    public bool? InUse { get; init; }
}

/// <summary>Imagem que identifica o serviço e inicializações que o WinCore pode gravar nele.</summary>
internal sealed record ServicePolicy(string Name, string Image, ServiceStartMode[] Targets);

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
    /// <summary>true = algo instalado precisa do serviço em execução automática; null = não verificado.</summary>
    bool? InUse(string name) => null;
    /// <summary>Inicia, para ou reinicia se a configuração ainda for <paramref name="expected"/>; false = nada foi feito.</summary>
    bool Control(string name, ServiceSnapshot expected, ServiceControl action) => false;
}

internal sealed class PrivacyServiceInventory(IServiceInventoryPlatform platform, FunctionalStateStore? store = null)
{
    internal static readonly string[] Catalog = ["DiagTrack", "dmwappushservice", "RetailDemo", "MapsBroker", "RemoteRegistry", "WerSvc", "Spooler", "SysMain", "WSearch", "XboxGipSvc", "XblAuthManager", "XblGameSave", "XboxNetApiSvc", "lfsvc", "PhoneSvc", "WbioSrvc"];
    private const string Svchost = "svchost.exe";
    private static readonly ServiceStartMode[] AnyMode = [ServiceStartMode.Automatic, ServiceStartMode.AutomaticDelayed, ServiceStartMode.Manual, ServiceStartMode.Disabled];
    // Decisões por serviço (guia da Microsoft para desativar serviços do sistema, Windows Server 2016+):
    // RemoteRegistry nunca volta a iniciar sozinho pelo WinCore (acesso remoto ao Registro);
    // WerSvc não é desabilitado ("Do not disable"); WbioSrvc fica fora: desativá-lo pode impedir a entrada
    // por rosto ou digital e o WinCore não comprova que ninguém a usa. Dependentes e impressoras são verificados na leitura.
    internal static readonly ServicePolicy[] Policies =
    [
        new("DiagTrack", Svchost, AnyMode),
        new("dmwappushservice", Svchost, AnyMode),
        new("RetailDemo", Svchost, AnyMode),
        new("MapsBroker", Svchost, AnyMode),
        new("RemoteRegistry", Svchost, [ServiceStartMode.Manual, ServiceStartMode.Disabled]),
        new("WerSvc", Svchost, [ServiceStartMode.Automatic, ServiceStartMode.AutomaticDelayed, ServiceStartMode.Manual]),
        new("Spooler", "spoolsv.exe", AnyMode),
        new("SysMain", Svchost, AnyMode),
        new("WSearch", "SearchIndexer.exe", AnyMode),
        new("XboxGipSvc", Svchost, AnyMode),
        new("XblAuthManager", Svchost, AnyMode),
        new("XblGameSave", Svchost, AnyMode),
        new("XboxNetApiSvc", Svchost, AnyMode),
        new("lfsvc", Svchost, AnyMode),
        new("PhoneSvc", Svchost, AnyMode),
    ];
    internal static readonly string[] Manageable = Policies.Select(policy => policy.Name).ToArray();
    private const uint Auto = 2, Demand = 3, Off = 4;

    // AfterDelayed ausente nos backups anteriores equivale a false: eles só registravam manual ou desabilitado.
    private sealed record Backup(int Version, string Name, uint ServiceType, string BinaryPath, uint BeforeStart, bool BeforeDelayed, uint AfterStart, bool AfterDelayed = false);

    internal Task<IReadOnlyList<ServiceReading>> ReadAsync(CancellationToken token) => Task.Run<IReadOnlyList<ServiceReading>>(() =>
        Catalog.Select(name => { token.ThrowIfCancellationRequested(); return Evaluate(name); }).ToArray(), token);

    private ServiceReading Evaluate(string name)
    {
        var reading = platform.Read(name);
        if (!Manageable.Contains(name))
            return reading with { Management = reading.State == ServiceRunState.Unavailable ? ServiceManagement.Unavailable : ServiceManagement.Protected };
        try
        {
            var snapshot = platform.Query(name);
            var backup = ReadBackup(name);
            var management = reading.State == ServiceRunState.Unavailable ? ServiceManagement.Unavailable : Classify(name, snapshot);
            var inUse = management == ServiceManagement.Manageable ? platform.InUse(name) : null;
            return reading with
            {
                Management = management,
                Changed = backup is not null,
                CanRestore = backup is not null && (snapshot is not null && Restored(snapshot, backup) || Check(name, null, snapshot, backup) is null),
                Targets = management == ServiceManagement.Manageable && backup is null ? Targets(name, snapshot!, inUse) : [],
                Controls = management == ServiceManagement.Manageable ? Controls(name, reading.State, snapshot!, inUse) : [],
                HasDependents = snapshot?.HasDependents,
                InUse = inUse,
            };
        }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException)
        { return reading with { Management = ServiceManagement.Unproven }; }
    }

    private static ServicePolicy Policy(string name) => Policies.Single(policy => policy.Name == name);

    private static ServiceStartMode Mode(ServiceSnapshot snapshot) => snapshot.StartType switch
    {
        Auto => snapshot.Delayed ? ServiceStartMode.AutomaticDelayed : ServiceStartMode.Automatic,
        Demand => ServiceStartMode.Manual,
        Off => ServiceStartMode.Disabled,
        _ => ServiceStartMode.Unknown,
    };

    // Desabilitar com dependentes impede que eles iniciem; sem início automático, impressoras instaladas param de imprimir.
    private static ServiceStartMode[] Targets(string name, ServiceSnapshot snapshot, bool? inUse) => Policy(name).Targets
        .Where(mode => mode != Mode(snapshot)
            && !(mode == ServiceStartMode.Disabled && snapshot.HasDependents != false)
            && !(mode is ServiceStartMode.Manual or ServiceStartMode.Disabled && inUse != false))
        .ToArray();

    // Iniciar só quando a política aceitaria o serviço em execução automática; parar só sem dependentes.
    // Em uso (impressoras), parar deixaria de imprimir; reiniciar continua disponível, pois o serviço volta.
    private static ServiceControl[] Controls(string name, ServiceRunState state, ServiceSnapshot snapshot, bool? inUse)
    {
        var canStart = Policy(name).Targets.Contains(ServiceStartMode.Automatic) && snapshot.StartType != Off;
        var canHalt = snapshot.HasDependents == false;
        if (state == ServiceRunState.Stopped) return canStart ? [ServiceControl.Start] : [];
        if (state != ServiceRunState.Running || !canHalt) return [];
        var controls = new List<ServiceControl>();
        if (inUse == false) controls.Add(ServiceControl.Stop);
        if (canStart) controls.Add(ServiceControl.Restart);
        return [.. controls];
    }

    private ServiceManagement Classify(string name, ServiceSnapshot? snapshot)
    {
        if (snapshot is null) return ServiceManagement.Unavailable;
        if (!HasExpectedImage(name, snapshot)) return ServiceManagement.Unproven;
        if (snapshot.HasDependents is null) return ServiceManagement.CriticalDependency;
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

    // Identidade: serviço Win32 executando a imagem esperada de System32 (svchost só com um grupo -k), não um substituto.
    internal static bool HasExpectedImage(string name, ServiceSnapshot snapshot)
    {
        if ((snapshot.ServiceType & 0x30) == 0) return false;
        var image = Path.Combine(Environment.SystemDirectory, Policy(name).Image);
        var path = Environment.ExpandEnvironmentVariables(snapshot.BinaryPath.Trim().Replace("\"", ""));
        return Policy(name).Image == Svchost
            ? path.StartsWith(image + " -k ", StringComparison.OrdinalIgnoreCase)
            : path.Equals(image, StringComparison.OrdinalIgnoreCase) || path.StartsWith(image + " ", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>target null = restaurar o tipo de inicialização salvo antes da alteração do WinCore.</summary>
    internal async Task<ServiceChangeStatus> ChangeAsync(string name, ServiceStartMode? target,
        Func<ServiceReading, ServiceStartMode?, bool> confirm, CancellationToken token)
    {
        if (store is null || !Manageable.Contains(name) || target == ServiceStartMode.Unknown)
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

    /// <summary>Inicia, para ou reinicia sem alterar a configuração; não há backup porque o estado de execução é transitório.</summary>
    internal async Task<ServiceChangeStatus> ControlAsync(string name, ServiceControl action,
        Func<ServiceReading, ServiceControl, bool> confirm, CancellationToken token)
    {
        if (!Manageable.Contains(name)) return ServiceChangeStatus.Unavailable;
        if (token.IsCancellationRequested) return ServiceChangeStatus.Cancelled;
        ServiceReading reading;
        ServiceSnapshot? snapshot;
        try { (reading, snapshot) = await Task.Run(() => (Evaluate(name), platform.Query(name)), token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return ServiceChangeStatus.Cancelled; }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException) { return ServiceChangeStatus.Failed; }
        // Evaluate engole falhas de leitura como Unproven; a releitura da configuração precisa ter sucesso.
        if (snapshot is null || !reading.Controls.Contains(action)) return ServiceChangeStatus.Unavailable;
        if (token.IsCancellationRequested || !confirm(reading, action)) return ServiceChangeStatus.Cancelled;
        return await Task.Run(() =>
        {
            var attempted = false;
            try
            {
                // Revalidação após a confirmação: estado e configuração precisam ser os que o usuário viu.
                var current = Evaluate(name);
                if (platform.Query(name) != snapshot || current.State != reading.State) return ServiceChangeStatus.Conflict;
                if (!current.Controls.Contains(action)) return ServiceChangeStatus.Unavailable;
                attempted = true;
                if (!platform.Control(name, snapshot, action)) return ServiceChangeStatus.Conflict;
                var expected = action == ServiceControl.Stop ? ServiceRunState.Stopped : ServiceRunState.Running;
                return platform.Read(name).State == expected ? ServiceChangeStatus.Applied : ServiceChangeStatus.Unconfirmed;
            }
            catch (Exception ex) when (StartupErrors.Expected(ex) || ex is InvalidDataException)
            { return attempted ? ServiceChangeStatus.Unconfirmed : ServiceChangeStatus.Failed; }
        }, CancellationToken.None);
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

            var (code, delayed) = target switch
            {
                ServiceStartMode.Automatic => (Auto, false),
                ServiceStartMode.AutomaticDelayed => (Auto, true),
                ServiceStartMode.Manual => (Demand, snapshot.Delayed),
                _ => (Off, snapshot.Delayed),
            };
            store.Save(name, new Backup(1, name, snapshot.ServiceType, snapshot.BinaryPath, snapshot.StartType, snapshot.Delayed, code, delayed));
            journalled = true;
            // false = a releitura dentro da plataforma divergiu e nada foi gravado.
            if (!platform.CompareExchangeStart(name, snapshot, code, delayed))
            {
                store.Delete(name);
                return ServiceChangeStatus.Conflict;
            }
            var after = platform.Query(name);
            return after is not null && SameIdentity(after, snapshot) && Mode(after) == target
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
            if (!SameIdentity(snapshot, backup) || snapshot.StartType != backup.AfterStart ||
                backup.AfterStart == Auto && snapshot.Delayed != backup.AfterDelayed) return ServiceChangeStatus.Conflict;
            if (!HasExpectedImage(name, snapshot) || platform.ReadAuthority() != ManagementAuthority.Local ||
                platform.LocalServicePolicy(name) != false || platform.ChangeAccess(name) != OperationAccess.Available)
                return ServiceChangeStatus.Unavailable;
            return null;
        }
        if (backup is not null) return ServiceChangeStatus.Conflict;
        if (Classify(name, snapshot) != ServiceManagement.Manageable) return ServiceChangeStatus.Unavailable;
        return Targets(name, snapshot, platform.InUse(name)).Contains(target.Value) ? null : ServiceChangeStatus.Unavailable;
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
            backup.AfterStart is not (Auto or Demand or Off) || string.IsNullOrWhiteSpace(backup.BinaryPath)))
            throw new InvalidDataException("Invalid service backup.");
        return backup;
    }
}

internal sealed class WindowsServiceInventory : IServiceInventoryPlatform
{
    private const uint QueryConfig = 0x0001, ChangeConfig = 0x0002, QueryStatus = 0x0004, EnumerateDependents = 0x0008,
        StartRight = 0x0010, StopRight = 0x0020, NoChange = 0xFFFFFFFF;
    private static readonly TimeSpan ControlTimeout = TimeSpan.FromSeconds(30);

    // Impressoras com porta física ou de rede: sem o spooler automático elas deixam de imprimir.
    public bool? InUse(string name)
    {
        if (name != "Spooler") return false;
        try
        {
            using var queues = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Printers");
            using var connections = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Printers\Connections");
            if (connections?.SubKeyCount > 0) return true;
            foreach (var queue in queues?.GetSubKeyNames() ?? [])
            {
                using var key = queues!.OpenSubKey(queue);
                if (IsPhysicalPrinterPort(key?.GetValue("Port") as string ?? "")) return true;
            }
            return false;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex)) { return null; }
    }

    // shortcut: portas virtuais são reconhecidas pelo formato "NOME:" (PORTPROMPT:, nul:, FOXIT_PDF:); uma porta
    // desconhecida conta como física, o que só bloqueia mais. Trocar por EnumPorts/monitor se surgir falso positivo.
    internal static bool IsPhysicalPrinterPort(string port)
    {
        var value = port.Trim();
        if (!value.EndsWith(':')) return true;
        return value.StartsWith("LPT", StringComparison.OrdinalIgnoreCase) || value.StartsWith("COM", StringComparison.OrdinalIgnoreCase);
    }

    public bool Control(string name, ServiceSnapshot expected, ServiceControl action)
    {
        if (!PrivacyServiceInventory.Manageable.Contains(name, StringComparer.Ordinal)) return false;
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) return false;
        using var service = OpenService(manager, name, QueryConfig | QueryStatus | EnumerateDependents | StartRight | StopRight);
        if (service.IsInvalid || Config(service) != expected) return false;
        if (action != ServiceControl.Start)
        {
            var status = new ServiceStatus();
            // 1062 = ERROR_SERVICE_NOT_ACTIVE: já parado. 1051 (dependentes em execução) sobe como falha.
            if (!ControlService(service, 1, ref status) && Marshal.GetLastWin32Error() is var stopError && stopError != 1062)
                throw new Win32Exception(stopError);
            // 1053 = ERROR_SERVICE_REQUEST_TIMEOUT: sem parada comprovada, reiniciar não pode ser dado como feito.
            if (!WaitFor(service, 1)) throw new Win32Exception(1053);
        }
        if (action != ServiceControl.Stop)
        {
            // 1056 = ERROR_SERVICE_ALREADY_RUNNING.
            if (!StartService(service, 0, IntPtr.Zero) && Marshal.GetLastWin32Error() is var startError && startError != 1056)
                throw new Win32Exception(startError);
            WaitFor(service, 4);
        }
        return true;
    }

    private static bool WaitFor(ServiceHandle service, uint state)
    {
        var deadline = DateTime.UtcNow + ControlTimeout;
        var status = new ServiceStatusProcess();
        while (QueryServiceStatusEx(service, 0, ref status, Marshal.SizeOf<ServiceStatusProcess>(), out _))
        {
            if (status.CurrentState == state) return true;
            if (DateTime.UtcNow > deadline) return false;
            Thread.Sleep(250);
        }
        return false;
    }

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

    internal static ServiceRunState ReadRunState(string name)
    {
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) return ServiceRunState.Unavailable;
        using var service = OpenService(manager, name, QueryStatus);
        return service.IsInvalid ? ServiceRunState.Unavailable : ReadStatus(service);
    }

    private static ServiceRunState ReadStatus(ServiceHandle service)
    {
        var status = new ServiceStatusProcess();
        return QueryServiceStatusEx(service, 0, ref status, Marshal.SizeOf<ServiceStatusProcess>(), out _)
            ? status.CurrentState switch { 1 => ServiceRunState.Stopped, 4 => ServiceRunState.Running, >= 2 and <= 7 => ServiceRunState.Pending, _ => ServiceRunState.Unavailable }
            : ServiceRunState.Unavailable;
    }

    public ServiceReading Read(string name)
    {
        if (!PrivacyServiceInventory.Catalog.Contains(name, StringComparer.Ordinal)) throw new ArgumentException("Unknown service", nameof(name));
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) return Unavailable(name);
        using var service = OpenService(manager, name, QueryConfig | QueryStatus);
        if (service.IsInvalid) return Unavailable(name);
        var state = ReadStatus(service);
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
        // Abrir com os direitos de configurar, iniciar e parar só verifica o acesso efetivo; nada é alterado.
        using var service = OpenService(manager, name, QueryConfig | ChangeConfig | StartRight | StopRight);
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
    [StructLayout(LayoutKind.Sequential)] private struct ServiceStatus { public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint; }
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ControlService(ServiceHandle service, uint control, ref ServiceStatus status);
    [DllImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool StartService(ServiceHandle service, uint count, IntPtr arguments);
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
