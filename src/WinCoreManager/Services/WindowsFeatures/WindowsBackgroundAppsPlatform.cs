using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services.WindowsFeatures;

/// <summary>
/// Leitura e gravação reais das permissões de segundo plano do Windows, pelos mesmos valores que a
/// Configuração do Windows usa:
/// - HKCU\...\BackgroundAccessApplications\&lt;PFN&gt;: Disabled e DisabledByUser (por aplicativo);
/// - HKCU\...\BackgroundAccessApplications\GlobalUserDisabled: interruptor global do usuário;
/// - HKLM\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy: LetAppsRunInBackground (0 = controle do
///   usuário, 1 = forçar permitir, 2 = forçar bloquear) e as listas por pacote de GPO/MDM.
/// O inventário empacotado reutiliza o script Appx compartilhado do desinstalador, com a mesma
/// classificação de proteção (NonRemovable, dependências e metadados).
/// </summary>
internal sealed class WindowsBackgroundAppsPlatform : IBackgroundAppsPlatform
{
    private const string AccessRoot = @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications";
    private const string PolicyRoot = @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy";
    private const string MdmPolicyRoot = @"SOFTWARE\Microsoft\PolicyManager\current\device\Privacy";

    public async Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token)
    {
        var rows = await OfficialAppx.ReadAllAsync(token).ConfigureAwait(false);
        if (rows is null) return null;
        return rows.Where(row => row.IsMain && row.Current && row.Family.Length > 0 && row.FullName.Length > 0)
            .Select(row => new PackagedBackgroundApp(row.Family, row.FullName, row.Publisher, row.Protection, row.InstallLocation ?? ""))
            .ToArray();
    }

    public BackgroundRunningState ReadRunningState()
    {
        var root = WindowsAppsRoot();
        var rootWithSeparator = root + Path.DirectorySeparatorChar;
        var fullNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<BackgroundRunningProcess> processes = [];
        foreach (var process in Process.GetProcesses())
        {
            string? path = null;
            try { path = process.MainModule?.FileName; }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { }
            finally { process.Dispose(); }
            if (path is not { Length: > 0 }) continue;
            if (path.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                var rest = path[rootWithSeparator.Length..];
                var separator = rest.IndexOf(Path.DirectorySeparatorChar);
                if (separator > 0) fullNames.Add(rest[..separator]);
                continue;
            }
            if (Path.GetDirectoryName(path) is { Length: > 3 } directory &&
                Path.GetFileName(path) is { Length: > 0 } fileName)
            {
                processes.Add(new(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), fileName));
            }
        }
        return new(fullNames, processes);
    }

    public BackgroundAppsPolicy ReadPolicy(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        int? letApps = null;
        using (var key = Registry.LocalMachine.OpenSubKey(PolicyRoot))
        {
            // Valor presente mas fora de 0/1/2: política não reconhecida — o efeito não é
            // comprovável e o controle fica bloqueado (-1 marca "presente e desconhecido").
            var raw = key?.GetValue("LetAppsRunInBackground");
            if (raw is not null) letApps = raw is int value && value is 0 or 1 or 2 ? (int)raw : -1;
        }
        var (mdmLetApps, mdmManaged) = ReadMdmPrivacy();
        var environment = CombineAuthority(DetectManagedEnvironment(token), WindowsManagementAuthority.Read());
        if (mdmManaged && environment != BackgroundManagedEnvironment.Unknown) environment = BackgroundManagedEnvironment.MdmManaged;
        var global = false;
        using (var key = Registry.CurrentUser.OpenSubKey(AccessRoot))
        {
            var raw = key?.GetValue("GlobalUserDisabled");
            if (raw is not null and not int) throw new InvalidDataException("Invalid global background policy.");
            global = raw is int disabled && disabled != 0;
        }
        var forceAllow = ReadPolicyPackages("LetAppsRunInBackground_ForceAllowThesePackages");
        var forceDeny = ReadPolicyPackages("LetAppsRunInBackground_ForceDenyThesePackages");
        foreach (var family in ReadMdmPackages("LetAppsRunInBackground_ForceAllowThesePackages")) forceAllow.Add(family);
        foreach (var family in ReadMdmPackages("LetAppsRunInBackground_ForceDenyThesePackages")) forceDeny.Add(family);
        return new(global, letApps, forceAllow, forceDeny, mdmLetApps, environment);
    }

    /// <summary>Política MDM de privacidade (Intune/PolicyManager). ProviderSet=1 comprova que o
    /// CSP foi aplicado por um provedor externo; valor fora de 0/1/2 vira "presente e desconhecido".</summary>
    private static (int? MdmLetApps, bool Managed) ReadMdmPrivacy()
    {
        using var key = Registry.LocalMachine.OpenSubKey(MdmPolicyRoot);
        if (key is null) return (null, false);
        if (key.GetValue("LetAppsRunInBackground_ProviderSet") is { } provider && provider is not int)
            throw new InvalidDataException("Invalid MDM provider status.");
        var providerSet = key.GetValue("LetAppsRunInBackground_ProviderSet") is int set && set != 0;
        var managed = providerSet;
        if (!managed)
        {
            foreach (var name in key.GetValueNames())
            {
                if (name.EndsWith("_ProviderSet", StringComparison.OrdinalIgnoreCase) &&
                    key.GetValue(name) is int flag && flag != 0)
                {
                    managed = true;
                    break;
                }
            }
        }
        if (!providerSet) return (null, managed);
        return key.GetValue("LetAppsRunInBackground") is int value
            ? (value is 0 or 1 or 2 ? value : -1, true)
            : (-1, true);
    }

    /// <summary>Classificação do ambiente de gestão. Fonte primária: dsregcmd /status (somente
    /// leitura, sem elevação) — a mesma ferramenta de diagnóstico oficial do Windows. Sufixo DNS
    /// nunca é tratado como evidência de gestão. As fontes são consultadas novamente antes de alterações.</summary>
    internal static BackgroundManagedEnvironment CombineAuthority(BackgroundManagedEnvironment detected, ManagementAuthority authority) =>
        authority switch
        {
            ManagementAuthority.Unknown => BackgroundManagedEnvironment.Unknown,
            ManagementAuthority.Organization when detected is BackgroundManagedEnvironment.Personal or BackgroundManagedEnvironment.WorkplaceAccount => BackgroundManagedEnvironment.DomainJoined,
            _ => detected,
        };

    private static BackgroundManagedEnvironment DetectManagedEnvironment(CancellationToken token)
    {
        var fields = ReadDsRegStatus(token);
        if (fields is { } status)
        {
            if (status.TryGetValue("MdmUrl", out var mdmUrl) && mdmUrl.Length > 0) return BackgroundManagedEnvironment.MdmManaged;
            if (Yes(status, "DomainJoined") || Yes(status, "EnterpriseJoined")) return BackgroundManagedEnvironment.DomainJoined;
            if (Yes(status, "AzureAdJoined")) return BackgroundManagedEnvironment.EntraJoined;
            if (Yes(status, "WorkplaceJoined")) return BackgroundManagedEnvironment.WorkplaceAccount;
            return BackgroundManagedEnvironment.Personal;
        }

        // dsregcmd indisponível: fallbacks de Registro. Sem evidência confiável, o resultado é
        // conservador (controle bloqueado) — incerteza administrativa não habilita edição.
        using (var tenant = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\TenantInfo"))
        {
            if (tenant is not null && tenant.GetSubKeyNames() is { Length: > 0 }) return BackgroundManagedEnvironment.EntraJoined;
        }
        using (var workplace = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Workplace"))
        {
            if (workplace is not null && workplace.GetSubKeyNames() is { Length: > 0 }) return BackgroundManagedEnvironment.WorkplaceAccount;
        }
        using (var privacy = Registry.LocalMachine.OpenSubKey(MdmPolicyRoot))
        {
            if (privacy is not null && privacy.GetValueNames().Any(name =>
                    name.EndsWith("_ProviderSet", StringComparison.OrdinalIgnoreCase) &&
                    privacy.GetValue(name) is int flag && flag != 0))
            {
                return BackgroundManagedEnvironment.MdmManaged;
            }
        }
        return BackgroundManagedEnvironment.DomainJoined;
    }

    private static bool Yes(Dictionary<string, string> fields, string name) =>
        fields.TryGetValue(name, out var value) && value.Equals("YES", StringComparison.OrdinalIgnoreCase);

    /// <summary>dsregcmd /status: linhas "Campo : Valor" em texto ANSI quando redirecionado.
    /// A remoção de NULs mantém o parse robusto independentemente do codepage do console.</summary>
    private static Dictionary<string, string>? ReadDsRegStatus(CancellationToken token)
    {
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "dsregcmd.exe"), "/status");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            var run = ProcessRunner.RunAsync(start, cancellationToken: deadline.Token).GetAwaiter().GetResult();
            token.ThrowIfCancellationRequested();
            if (run.StartFailed || !run.HasExitCode) return null;
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // As linhas chegam sem terminador: o join repõe o \n para o split por linha abaixo.
            foreach (var line in string.Join("\n", run.Output).Replace("\0", "").Split('\n'))
            {
                var separator = line.IndexOf(':');
                if (separator <= 0) continue;
                fields[line[..separator].Trim()] = line[(separator + 1)..].Trim();
            }
            return fields.ContainsKey("AzureAdJoined") ? fields : null;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        {
            return null;
        }
    }

    public BackgroundAppPermission? ReadPermission(string family)
    {
        ValidateFamily(family);
        using var key = Registry.CurrentUser.OpenSubKey($@"{AccessRoot}\{family}");
        if (key is null) return null;
        var disabled = ReadFlag(key, "Disabled");
        var byUser = ReadFlag(key, "DisabledByUser");
        if (disabled is > 0 || byUser is > 0) return BackgroundAppPermission.Blocked;
        if (disabled == 0 || byUser == 0) return BackgroundAppPermission.Allowed;
        return null;
    }

    public bool WritePermission(string family, BackgroundAppPermission permission)
    {
        ValidateFamily(family);
        using (var key = Registry.CurrentUser.CreateSubKey($@"{AccessRoot}\{family}", RegistryKeyPermissionCheck.ReadWriteSubTree))
        {
            switch (permission)
            {
                case BackgroundAppPermission.Allowed:
                    key.SetValue("Disabled", 0, RegistryValueKind.DWord);
                    key.DeleteValue("DisabledByUser", throwOnMissingValue: false);
                    break;
                case BackgroundAppPermission.Blocked:
                    key.SetValue("Disabled", 1, RegistryValueKind.DWord);
                    break;
                case BackgroundAppPermission.ManagedByWindows:
                    key.DeleteValue("Disabled", throwOnMissingValue: false);
                    key.DeleteValue("DisabledByUser", throwOnMissingValue: false);
                    break;
                default:
                    return false;
            }
        }
        // Revalidação real: relê do Registro; sem valor explícito o estado é "gerenciado pelo Windows".
        return (ReadPermission(family) ?? BackgroundAppPermission.ManagedByWindows) == permission;
    }

    internal static string WindowsAppsRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");

    private static int? ReadFlag(RegistryKey key, string name)
    {
        var value = key.GetValue(name);
        if (value is null) return null;
        if (value is not int number) throw new InvalidDataException();
        return number;
    }

    private static HashSet<string> ReadPolicyPackages(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(PolicyRoot);
        return ReadPackageList(key, name);
    }

    /// <summary>Listas por pacote aplicadas por MDM (PolicyManager), mescladas às do GPO.</summary>
    private static IReadOnlySet<string> ReadMdmPackages(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(MdmPolicyRoot);
        return ReadPackageList(key, name);
    }

    private static HashSet<string> ReadPackageList(RegistryKey? key, string name)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        switch (key?.GetValue(name))
        {
            case string[] packages:
                foreach (var package in packages)
                {
                    if (package.Length > 0) set.Add(package);
                }
                break;
            case string package when package.Length > 0:
                set.Add(package);
                break;
            case null:
            case string:
                break;
            default:
                throw new InvalidDataException("Invalid background policy package list.");
        }
        return set;
    }

    /// <summary>Package Family Name é nome de subchave do Registro: valida formato e proíbe separadores.</summary>
    private static void ValidateFamily(string family)
    {
        if (family.Length is 0 or > 255 || !family.Contains('_') ||
            family.IndexOfAny(['\\', '/', '*', '?', '"', '<', '>', '|', ':']) >= 0 || family.Any(char.IsControl))
        {
            throw new ArgumentException(nameof(family));
        }
    }
}

/// <summary>Journal de recuperação e desfazer das permissões de segundo plano, com o mesmo
/// mecanismo de trava e gravação verificada do journal de ajustes.</summary>
internal sealed class WindowsBackgroundAppsJournal(string root) : IBackgroundAppsJournal
{
    private string Journal => Path.Combine(root, "last-change.json");

    public IDisposable Lock()
    {
        var pins = new WindowsStartupFileMove.DirectoryPins();
        try
        {
            pins.Pin(root, create: true);
            return new JournalLock(pins, WindowsStartupFileMove.OpenExclusiveLock(Path.Combine(root, "changes.lock")));
        }
        catch
        {
            pins.Dispose();
            throw;
        }
    }

    public BackgroundAppsJournalState Read()
    {
        try { _ = File.GetAttributes(Journal); }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException) { return new(); }
        using var pins = new WindowsStartupFileMove.DirectoryPins();
        pins.Pin(root);
        if (!StartupPaths.IsSafeFile(Journal)) throw new InvalidDataException();
        using var stream = WindowsStartupFileMove.OpenVerifiedFileForRead(Journal, allowReplacement: true);
        if (stream.Length is < 2 or > 65536) throw new InvalidDataException();
        var state = JsonSerializer.Deserialize<BackgroundAppsJournalState>(stream);
        if (state is null || !Valid(state.Last) || !Valid(state.Pending)) throw new InvalidDataException();
        return state;
    }

    public void Save(BackgroundAppsJournalState state)
    {
        if (!Valid(state.Last) || !Valid(state.Pending)) throw new InvalidDataException();
        StartupJournalFile.Save(Journal, state, replace: true);
    }

    private static bool Valid(IReadOnlyList<BackgroundAppsChange>? changes) =>
        changes is null || changes.All(change => change.Valid);

    private sealed class JournalLock(IDisposable pins, IDisposable file) : IDisposable
    {
        public void Dispose()
        {
            file.Dispose();
            pins.Dispose();
        }
    }
}
