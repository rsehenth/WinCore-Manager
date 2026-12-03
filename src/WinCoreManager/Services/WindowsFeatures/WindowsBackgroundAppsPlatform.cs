using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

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

    public async Task<IReadOnlyList<PackagedBackgroundApp>?> ReadPackagedAppsAsync(CancellationToken token)
    {
        var rows = await OfficialAppx.ReadAsync(token).ConfigureAwait(false);
        if (rows is null) return null;
        return rows.Where(row => row.IsMain && row.Family.Length > 0 && row.FullName.Length > 0)
            .Select(row => new PackagedBackgroundApp(row.Family, row.FullName, row.Publisher, row.Protection, row.InstallLocation ?? ""))
            .ToArray();
    }

    public BackgroundRunningState ReadRunningState()
    {
        var root = WindowsAppsRoot();
        var rootWithSeparator = root + Path.DirectorySeparatorChar;
        var fullNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
            }
            if (Path.GetDirectoryName(path) is { Length: > 3 } directory)
                directories.Add(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }
        return new(fullNames, directories);
    }

    public BackgroundAppsPolicy ReadPolicy()
    {
        int? letApps = null;
        using (var key = Registry.LocalMachine.OpenSubKey(PolicyRoot))
        {
            if (key?.GetValue("LetAppsRunInBackground") is int value && value is 0 or 1 or 2) letApps = value;
        }
        var global = false;
        using (var key = Registry.CurrentUser.OpenSubKey(AccessRoot))
        {
            global = key?.GetValue("GlobalUserDisabled") is int disabled && disabled != 0;
        }
        return new(global, letApps, ReadPolicyPackages("LetAppsRunInBackground_ForceAllowThesePackages"),
            ReadPolicyPackages("LetAppsRunInBackground_ForceDenyThesePackages"));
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

    private static IReadOnlySet<string> ReadPolicyPackages(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(PolicyRoot);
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
