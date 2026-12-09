/*
 * Serviço compartilhado de ícones de programas — port de stellarhub/engine/removal/icons.py e do
 * casamento por nome do stellarhub/engine/updater.py (_norm/_match, GPL-3.0,
 * commit b06b84b5a55f82d1e78fdf18640dd835d957fe30).
 * A cadeia única de candidatos vive em AppCenterIcons.ReadForDisplayAsync: DisplayIcon → ícone do
 * produto MSI → executável do próprio programa (raiz e subpastas) → executável do comando de
 * desinstalação → manifesto Appx → correlação com o launcher de inicialização → ícone genérico.
 * Nunca executa arquivos e nunca apresenta o ícone do launcher/desinstalador como se fosse o do
 * aplicativo principal.
 */
using System.IO;
using System.Windows.Media.Imaging;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal static class ProgramIconService
{
    private static readonly object InventoryGate = new();
    private static IReadOnlyList<InstalledProgram>? _programs;
    private static DateTimeOffset _programsReadAt;

    /// <summary>Inventário padrão para correlação de entradas de inicialização; definido na inicialização do app.</summary>
    internal static IProgramInventoryService? DefaultInventory { get; set; }

    internal static void InvalidateInventory()
    {
        lock (InventoryGate) { _programs = null; }
        StartMenuShortcutIcon.Invalidate();
    }

    /// <summary>Ícone do programa instalado casado pelo nome normalizado (port de _match, do updater).</summary>
    internal static async Task<BitmapSource?> ForInstalledNameAsync(string? name, IProgramInventoryService? inventory,
        CancellationToken token)
    {
        if (inventory is null || string.IsNullOrWhiteSpace(name)) return null;
        var programs = await InstalledProgramsAsync(inventory, token).ConfigureAwait(false);
        var match = UniqueNameMatch(programs, name);
        return match is null ? null : await ForProgramAsync(match, token).ConfigureAwait(false);
    }

    /// <summary>Cadeia de candidatos de icons.py aplicada a um programa do inventário.</summary>
    internal static Task<BitmapSource?> ForProgramAsync(InstalledProgram program, CancellationToken token)
    {
        var location = program.InstallLocation;
        if (location.Length == 0 && program.IsMsi && program.MsiProductCode != Guid.Empty)
            location = WindowsMsiInventory.ReadProductProperty(program.MsiProductCode, "InstallLocation") ?? "";
        return AppCenterIcons.ReadForDisplayAsync(
            catalog: null,
            registration: program.DisplayIconRegistration is { Length: > 0 } displayIcon ? displayIcon : null,
            productIcon: program.IsMsi && program.MsiProductCode != Guid.Empty
                ? WindowsMsiInventory.ReadProductProperty(program.MsiProductCode, "ProductIcon") : null,
            uninstallerPath: !program.IsMsi && UninstallCommandSplitter.TrySeparate(program.UninstallString, out var command)
                ? command.FileName : null,
            launcherPath: null, launcherArguments: null,
            packageRoot: program.Kind == ProgramKind.StoreApp && location.Length > 0 ? location : null,
            packageApplicationId: null,
            installLocation: location is { Length: > 0 } ? location : null,
            title: program.Name, token);
    }

    /// <summary>Ícone para uma entrada de inicialização: identifica o aplicativo real por trás de
    /// launchers e atualizadores (Update.exe do Discord, instaladores, wscript etc.) procurando o
    /// executável citado nos argumentos ou o executável principal perto do launcher, e por último
    /// casa com o inventário de aplicativos instalados por correspondência única e confiável.
    /// O launcher serve só como referência de pasta — o ícone dele jamais é apresentado — e não
    /// há ícone genérico: sem aplicativo identificado, a linha mostra as iniciais.</summary>
    internal static async Task<BitmapSource?> ForStartupAsync(string? launcherPath, string? arguments,
        string? title, CancellationToken token)
    {
        // 1) Alvos locais explícitos passados a hosts do Windows (cmd/powershell/wscript/rundll32/conhost):
        //    preserva o diretório real do script, DLL ou executável em vez de procurar em System32.
        foreach (var argPath in ProgramIconSource.ArgumentPaths(arguments, title))
        {
            token.ThrowIfCancellationRequested();
            if (IsDirectIconResource(argPath) && !IsIntermediaryTargetName(argPath))
            {
                if (await RegisteredProgramIcon.ReadAsync(argPath, token).ConfigureAwait(false) is { } direct)
                    return direct;
            }
            var argDir = Path.GetDirectoryName(argPath);
            if (argDir is not null && !IsWindowsSystemDirectory(argDir) && StartupPaths.IsSafeDirectory(argDir))
            {
                if (await ResolveFromDirectoryAsync(argDir, Path.GetFileNameWithoutExtension(argPath), arguments, title, token)
                    .ConfigureAwait(false) is { } fromArgDir)
                    return fromArgDir;
                foreach (var sibling in ProgramIconSource.BestExecutables(argDir, title))
                {
                    if (IsIntermediary(sibling)) continue;
                    if (await RegisteredProgramIcon.ReadAsync(sibling, token).ConfigureAwait(false) is { } siblingIcon)
                        return siblingIcon;
                }
            }
        }

        // 2) Launcher local fora das pastas do Windows (ex.: Squirrel Update.exe em LocalAppData):
        //    busca na vizinhança pelo executável citado nos argumentos, nome do launcher ou título.
        var folder = launcherPath is { Length: > 0 } path ? Path.GetDirectoryName(path) : null;
        if (folder is not null && !IsWindowsSystemDirectory(folder) && StartupPaths.IsSafeDirectory(folder))
        {
            if (await ResolveFromDirectoryAsync(folder, Path.GetFileNameWithoutExtension(launcherPath), arguments, title, token)
                .ConfigureAwait(false) is { } fromLauncherDir)
                return fromLauncherDir;
        }

        // 3) Correlação com o inventário instalado ou atalho exato do Menu Iniciar.
        if (await ForInstalledNameAsync(title, DefaultInventory, token).ConfigureAwait(false) is { } installed)
            return installed;

        foreach (var candidate in StartMenuShortcutIcon.FindCandidates(installLocation: null, title))
        {
            token.ThrowIfCancellationRequested();
            if (await RegisteredProgramIcon.ReadAsync(candidate, token).ConfigureAwait(false) is { } fromMenu)
                return fromMenu;
        }
        return null;
    }

    private static async Task<BitmapSource?> ResolveFromDirectoryAsync(string folder, string? nameHint,
        string? arguments, string? title, CancellationToken token)
    {
        var names = new List<string>();
        if (ProgramIconSource.ArgumentExecutable(arguments, title) is { Length: > 0 } fromArguments) names.Add(fromArguments);
        if (nameHint is { Length: >= 3 } hint) names.Add(hint + ".exe");
        if (title is { Length: >= 3 } display)
        {
            names.Add(Path.GetFileName(display
                .EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? display : display + ".exe"));
            // Entradas de startup do Electron são nomeadas "electron.app.<Aplicativo>".
            var lastDot = display.LastIndexOf('.');
            if (lastDot is > 0 && lastDot < display.Length - 1) names.Add(display[(lastDot + 1)..] + ".exe");
        }
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (IsIntermediary(name)) continue; // update/setup nunca é o aplicativo
            foreach (var executable in ExecutableCandidates(folder, name, token))
                if (await RegisteredProgramIcon.ReadAsync(executable, token).ConfigureAwait(false) is { } icon) return icon;
        }
        var near = ProgramIconSource.FindExecutableNear(folder, title, token);
        return near is not null ? await RegisteredProgramIcon.ReadAsync(near, token).ConfigureAwait(false) : null;
    }

    private static bool IsDirectIconResource(string path) =>
        Path.GetExtension(path).ToUpperInvariant() is ".EXE" or ".DLL" or ".CPL" or ".ICO";

    private static bool IsIntermediaryTargetName(string path)
    {
        var fileName = Path.GetFileName(path);
        return ProgramIconSource.UninstallerLike().IsMatch(fileName) || StartupPaths.Indirect.Contains(fileName);
    }

    internal static bool IsWindowsSystemDirectory(string directory)
    {
        var normalized = Path.TrimEndingDirectorySeparator(directory);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (windows is { Length: > 0 })
        {
            var winNorm = Path.TrimEndingDirectorySeparator(windows);
            if (string.Equals(normalized, winNorm, StringComparison.OrdinalIgnoreCase)) return true;
        }
        string[] systemDirs =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
        ];
        foreach (var sysDir in systemDirs)
        {
            if (sysDir is { Length: > 0 } &&
                string.Equals(normalized, Path.TrimEndingDirectorySeparator(sysDir), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>Candidatos ao executável citado: na pasta do launcher (e subpastas de um nível) e
    /// no nível superior da pasta-mãe. Somente leitura de nomes; nunca executa nada.</summary>
    private static IEnumerable<string> ExecutableCandidates(string folder, string name, CancellationToken token)
    {
        foreach (var root in new[] { folder, Path.GetDirectoryName(folder) })
        {
            if (root is null) continue;
            token.ThrowIfCancellationRequested();
            var direct = Path.Combine(root, name);
            if (StartupPaths.IsSafeFile(direct)) yield return direct;
            if (!root.Equals(folder, StringComparison.OrdinalIgnoreCase)) continue;
            string[] children = [];
            try { children = [.. Directory.EnumerateDirectories(root).Take(24)]; }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { }
            foreach (var child in children)
            {
                token.ThrowIfCancellationRequested();
                var candidate = Path.Combine(child, name);
                if (StartupPaths.IsSafeFile(candidate)) yield return candidate;
            }
        }
    }

    /// <summary>Intermediários que nunca representam o aplicativo: hosts de script/comandos
    /// (StartupPaths.Indirect), desinstaladores/atualizadores e arquivos sem ícone de aplicativo.</summary>
    internal static bool IsIntermediary(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;
        if (!Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return true;
        var name = Path.GetFileName(path);
        return ProgramIconSource.UninstallerLike().IsMatch(name) || StartupPaths.Indirect.Contains(name);
    }

    internal static InstalledProgram? UniqueNameMatch(IReadOnlyList<InstalledProgram> programs, string? name)
    {
        var target = ProgramIconSource.Normalize(name);
        if (target.Length < 4) return null;
        var exact = programs.FirstOrDefault(program => ProgramIconSource.Normalize(program.Name) == target);
        if (exact is not null) return exact;
        var prefix = programs.Where(program =>
        {
            var candidate = ProgramIconSource.Normalize(program.Name);
            return candidate.Length >= 4 &&
                (candidate.StartsWith(target, StringComparison.Ordinal) ||
                 target.StartsWith(candidate, StringComparison.Ordinal));
        }).ToArray();
        return prefix.Length == 1 ? prefix[0] : null;
    }

    private static async Task<IReadOnlyList<InstalledProgram>> InstalledProgramsAsync(IProgramInventoryService inventory,
        CancellationToken token)
    {
        lock (InventoryGate)
        {
            if (_programs is not null && DateTimeOffset.UtcNow - _programsReadAt < TimeSpan.FromMinutes(5)) return _programs;
        }
        var read = await inventory.GetInstalledProgramsAsync(token).ConfigureAwait(false);
        lock (InventoryGate)
        {
            _programs = read;
            _programsReadAt = DateTimeOffset.UtcNow;
        }
        return read;
    }
}
