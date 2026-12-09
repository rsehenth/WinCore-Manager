using System.IO;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

/// <summary>Correlaciona aplicativos instalados com atalhos reais do Menu Iniciar somente leitura.
/// Aceita apenas vínculo físico com a pasta de instalação ou nome normalizado exato e inequívoco —
/// nunca associa por semelhança vaga de nome nem aciona resolução de atalhos.</summary>
internal static class StartMenuShortcutIcon
{
    private const int MaxDirectories = 512;
    private const int MaxShortcuts = 2048;
    private static readonly object CacheGate = new();
    private static ShortcutEntry[]? _cached;
    private static DateTimeOffset _cachedAt;

    private static readonly HashSet<string> GenericIconLibraries = new(StringComparer.OrdinalIgnoreCase)
    {
        "shell32.dll", "imageres.dll", "ddores.dll", "moricons.dll", "pifmgr.dll",
    };

    internal sealed record ShortcutEntry(
        string NormalizedName, string? TargetPath, string? Arguments, string? IconRegistration, string? IconFilePath);

    internal static void Invalidate()
    {
        lock (CacheGate) { _cached = null; }
    }

    internal static IReadOnlyList<string> FindCandidates(string? installLocation, string? title) =>
        FindCandidates(ReadMenuShortcuts(), installLocation, title);

    internal static IReadOnlyList<string> FindCandidates(IEnumerable<ShortcutEntry> entries,
        string? installLocation, string? title)
    {
        var list = entries as IReadOnlyList<ShortcutEntry> ?? [.. entries];
        if (list.Count == 0) return [];

        var results = new List<string>();
        var targetName = ProgramIconSource.Normalize(title);

        // 1) Atalho apontando fisicamente para dentro da pasta de instalação do aplicativo, desde que
        //    também exista vínculo de identidade entre título e atalho/destino (impede que plugins ou
        //    complementos instalados na mesma pasta roubem o ícone do aplicativo hospedeiro).
        if (StartupPaths.TryLocalPath(installLocation, out var safeRoot) && IsDedicatedInstallFolder(safeRoot))
        {
            var anchored = list
                .Where(entry => !IsUninstallerShortcut(entry) &&
                    ((entry.TargetPath is not null && IsInsideOrEqual(entry.TargetPath, safeRoot) &&
                      !ProgramIconService.IsIntermediary(entry.TargetPath)) ||
                     (entry.IconFilePath is not null && IsInsideOrEqual(entry.IconFilePath, safeRoot) &&
                      !IsGenericSystemIcon(entry.IconFilePath))) &&
                    MatchesAnchoredIdentity(entry, title, targetName))
                .OrderByDescending(entry => targetName.Length >= 3 && entry.NormalizedName == targetName)
                .ThenBy(entry => entry.NormalizedName, StringComparer.Ordinal);

            foreach (var entry in anchored)
                AppendRegistrations(results, entry);
        }

        // 2) Nome exato e inequívoco no Menu Iniciar (somente quando todos os candidatos com esse nome
        //    apontam para um único recurso/destino real).
        if (targetName.Length >= 4)
        {
            var exactMatches = list
                .Where(entry => !IsUninstallerShortcut(entry) && entry.NormalizedName == targetName)
                .ToArray();
            if (exactMatches.Length > 0)
            {
                var exactCandidates = new List<string>();
                foreach (var entry in exactMatches)
                    AppendRegistrations(exactCandidates, entry);

                var distinctFiles = exactCandidates
                    .Select(c => RegisteredProgramIcon.TryParseReadable(c, out var p, out _, out _) ? p : c)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (distinctFiles.Length == 1)
                {
                    foreach (var candidate in exactCandidates)
                        if (!results.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                            results.Add(candidate);
                }
            }
        }

        return results;
    }

    internal static ShortcutEntry[] ScanDirectories(IEnumerable<string> roots)
    {
        var results = new List<ShortcutEntry>();
        var queue = new Queue<string>();
        var visitedDirs = 0;

        foreach (var root in roots)
        {
            if (StartupPaths.TryLocalPath(root, out var full) && StartupPaths.IsSafeDirectory(full))
                queue.Enqueue(full);
        }

        while (queue.TryDequeue(out var dir) && visitedDirs < MaxDirectories && results.Count < MaxShortcuts)
        {
            visitedDirs++;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.lnk"); }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { continue; }

            foreach (var file in files)
            {
                if (results.Count >= MaxShortcuts) break;
                try
                {
                    var raw = WindowsStartupShortcutReader.TryReadRaw(file);
                    var target = raw.Target.Path;
                    var iconReg = raw.IconRegistration;
                    string? iconFile = null;
                    if (iconReg is not null && RegisteredProgramIcon.TryParseReadable(iconReg, out var parsedIcon, out _, out _))
                    {
                        if (IsGenericSystemIcon(parsedIcon))
                            iconReg = null;
                        else
                            iconFile = parsedIcon;
                    }
                    else
                    {
                        iconReg = null;
                    }

                    if (target is null && iconReg is null) continue;
                    var normalized = ProgramIconSource.Normalize(Path.GetFileNameWithoutExtension(file));
                    if (normalized.Length == 0) continue;
                    results.Add(new(normalized, target, raw.RawArguments, iconReg, iconFile));
                }
                catch (Exception ex) when (StartupErrors.Expected(ex)) { }
            }

            try
            {
                foreach (var child in Directory.EnumerateDirectories(dir))
                    if (StartupPaths.IsSafeDirectory(child)) queue.Enqueue(child);
            }
            catch (Exception ex) when (StartupErrors.Expected(ex)) { }
        }

        return [.. results];
    }

    private static ShortcutEntry[] ReadMenuShortcuts()
    {
        lock (CacheGate)
        {
            if (_cached is not null && DateTimeOffset.UtcNow - _cachedAt < TimeSpan.FromMinutes(5))
                return _cached;
        }

        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        ];
        var scanned = ScanDirectories(roots);
        lock (CacheGate)
        {
            _cached = scanned;
            _cachedAt = DateTimeOffset.UtcNow;
        }
        return scanned;
    }

    private static void AppendRegistrations(List<string> results, ShortcutEntry entry)
    {
        if (entry.IconRegistration is { Length: > 0 } iconReg && !results.Contains(iconReg, StringComparer.OrdinalIgnoreCase))
            results.Add(iconReg);
        if (entry.TargetPath is { Length: > 0 } target && !ProgramIconService.IsIntermediary(target) &&
            !results.Contains(target, StringComparer.OrdinalIgnoreCase))
            results.Add(target);
    }

    private static bool IsUninstallerShortcut(ShortcutEntry entry) =>
        entry.NormalizedName.StartsWith("uninstall", StringComparison.Ordinal) ||
        entry.NormalizedName.StartsWith("desinstalar", StringComparison.Ordinal) ||
        (entry.TargetPath is not null && ProgramIconSource.UninstallerLike().IsMatch(Path.GetFileName(entry.TargetPath)));

    internal static bool MatchesAnchoredIdentity(ShortcutEntry entry, string? title, string normalizedTitle)
    {
        if (normalizedTitle.Length >= 4 &&
            (entry.NormalizedName.Contains(normalizedTitle, StringComparison.Ordinal) ||
             normalizedTitle.Contains(entry.NormalizedName, StringComparison.Ordinal)))
            return true;

        var targetStem = entry.TargetPath is { Length: > 0 }
            ? ProgramIconSource.Normalize(Path.GetFileNameWithoutExtension(entry.TargetPath))
            : string.Empty;
        if (normalizedTitle.Length >= 4 && targetStem.Length >= 4 &&
            (normalizedTitle.Contains(targetStem, StringComparison.Ordinal) ||
             targetStem.Contains(normalizedTitle, StringComparison.Ordinal)))
            return true;

        if (string.IsNullOrWhiteSpace(title)) return false;
        var titleTokens = title.Split([' ', '-', '_', '.', '(', ')', '/', ':'], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 4 && !IgnoredVersionTokens.Contains(t))
            .Select(ProgramIconSource.Normalize)
            .Where(t => t.Length >= 4)
            .ToArray();
        return titleTokens.Any(token =>
            entry.NormalizedName.Contains(token, StringComparison.Ordinal) ||
            (targetStem.Length >= 4 && targetStem.Contains(token, StringComparison.Ordinal)));
    }

    private static readonly HashSet<string> IgnoredVersionTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "version", "edition", "update", "windows", "microsoft", "common", "components", "support", "plugin",
    };

    private static bool IsGenericSystemIcon(string path)
    {
        var name = Path.GetFileName(path);
        return GenericIconLibraries.Contains(name);
    }

    private static bool IsInsideOrEqual(string filePath, string root) =>
        string.Equals(Path.GetDirectoryName(filePath), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase) ||
        StartupPaths.IsWithin(filePath, root);

    internal static bool IsDedicatedInstallFolder(string folder)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(folder);
        if (trimmed.Length <= 3) return false;
        string[] sharedRoots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ];
        foreach (var root in sharedRoots)
        {
            if (root is { Length: > 0 } &&
                string.Equals(trimmed, Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return StartupPaths.IsSafeDirectory(trimmed);
    }
}
