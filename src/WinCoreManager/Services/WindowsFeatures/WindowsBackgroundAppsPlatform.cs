using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services.WindowsFeatures;

/// <summary>Inventário de pacotes e leitura das políticas de aplicativos em segundo plano.</summary>
internal sealed class WindowsBackgroundAppsPlatform : IBackgroundAppsPlatform
{
    // BackgroundExecutionManager is scoped to the caller's package. The former registry
    // values are insufficient to verify or restore another package's effective permission.
    public bool SupportsDirectPreference => false;

    private const string AccessRoot = @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications";
    private const string PolicyRoot = @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy";
    private const string MdmPolicyRoot = @"SOFTWARE\Microsoft\PolicyManager\current\device\Privacy";

    public async Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token)
    {
        if (!WindowsOptimizationPlatform.MatchesInteractiveUser()) return null;
        var rows = await OfficialAppx.ReadCurrentBackgroundAppsAsync(BackgroundAppsService.BackgroundAppFamilies, token).ConfigureAwait(false);
        if (rows is null) return null;
        return rows.Where(row => row.IsMain && row.Current && row.Family.Length > 0 && row.FullName.Length > 0)
            .Select(row => new PackagedBackgroundApp(row.Family, row.FullName, row.Publisher, row.Protection, row.InstallLocation ?? "")
            {
                Runtime = row.BackgroundRuntime switch
                {
                    nameof(BackgroundAppRuntime.Uwp) => BackgroundAppRuntime.Uwp,
                    nameof(BackgroundAppRuntime.PackagedDesktop) => BackgroundAppRuntime.PackagedDesktop,
                    _ => BackgroundAppRuntime.Unverified,
                },
            })
            .ToArray();
    }

    public BackgroundRunningState ReadRunningState()
    {
        var root = WindowsAppsRoot();
        var rootWithSeparator = root + Path.DirectorySeparatorChar;
        var fullNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<BackgroundRunningProcess> processes = [];
        var buffer = new char[1024];
        foreach (var process in Process.GetProcesses())
        {
            var pid = process.Id;
            process.Dispose();
            if (pid <= 4) continue;
            var path = TryQueryProcessPath(pid, buffer);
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

    private static string? TryQueryProcessPath(int pid, char[] buffer)
    {
        var handle = OpenProcess(0x1000, false, (uint)pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (handle == 0) return null;
        try
        {
            var length = (uint)buffer.Length;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref length) && length > 0
                ? new string(buffer, 0, (int)length)
                : null;
        }
        finally { _ = CloseHandle(handle); }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] exeName, ref uint size);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    public BackgroundAppsPolicy ReadPolicy(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!WindowsOptimizationPlatform.MatchesInteractiveUser()) throw new UnauthorizedAccessException();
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
        var forceAllow = ReadPolicyPackages("LetAppsRunInBackground_ForceAllowTheseApps");
        var forceDeny = ReadPolicyPackages("LetAppsRunInBackground_ForceDenyTheseApps");
        foreach (var family in ReadMdmPackages("LetAppsRunInBackground_ForceAllowTheseApps")) forceAllow.Add(family);
        foreach (var family in ReadMdmPackages("LetAppsRunInBackground_ForceDenyTheseApps")) forceDeny.Add(family);
        var userControl = ReadPolicyPackages("LetAppsRunInBackground_UserInControlOfTheseApps");
        foreach (var family in ReadMdmPackages("LetAppsRunInBackground_UserInControlOfTheseApps")) userControl.Add(family);
        return new(global, letApps, forceAllow, forceDeny, mdmLetApps, environment) { UserInControl = userControl };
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
            if (run.StartFailed || !run.HasExitCode || run.OutputIncomplete) return null;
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

    public BackgroundAppPermission? ReadPermission(string family) => throw new NotSupportedException();

    public bool WritePermission(string family, BackgroundAppPermission permission) => throw new NotSupportedException();

    internal static string WindowsAppsRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");

    private static HashSet<string> ReadPolicyPackages(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(PolicyRoot);
        return ReadPackageList(key, name);
    }

    /// <summary>Listas por pacote aplicadas por MDM (PolicyManager), mescladas às do GPO.</summary>
    private static IReadOnlySet<string> ReadMdmPackages(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(MdmPolicyRoot);
        return key?.GetValue(name + "_ProviderSet") is 1 ? ReadPackageList(key, name) : [];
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
                foreach (var item in package.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    if (ValidFamily(item)) set.Add(item);
                break;
            case null:
            case string:
                break;
            default:
                throw new InvalidDataException("Invalid background policy package list.");
        }
        return set;
    }

    internal static bool ValidFamily(string family)
    {
        var separator = family.LastIndexOf('_');
        return separator is >= 3 and <= 50 && family.Length - separator == 14
            && family[..separator].All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-')
            && family[(separator + 1)..].All(char.IsAsciiLetterOrDigit);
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
