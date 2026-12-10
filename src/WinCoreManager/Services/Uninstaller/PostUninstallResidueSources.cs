using System.IO;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed record PostUninstallShortcutRoot(string Path, string Source, bool IsStartup = false)
{
    internal static IReadOnlyList<PostUninstallShortcutRoot> ForEnvironment() =>
    [
        new(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Uninstaller.Residue.StartupFolderSource", true),
        new(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Uninstaller.Residue.StartupFolderSource", true),
        new(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Uninstaller.Residue.StartMenuSource"),
        new(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Uninstaller.Residue.StartMenuSource"),
        new(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Uninstaller.Residue.DesktopSource"),
        new(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Uninstaller.Residue.DesktopSource"),
    ];
}

internal sealed partial class PostUninstallResidues
{
    private const int StartupValueLimit = 128;
    private const int ShortcutLimit = 128;

    private static IEnumerable<string> ProductRegistryPaths(InstalledProgram program)
    {
        var product = ResidueNameMatcher.TrimProductName(program.Name);
        yield return $@"SOFTWARE\{product}";
        var publisher = program.Publisher.Trim();
        if (EligibleSegment(publisher) && !SamePath(publisher, product)) yield return $@"SOFTWARE\{publisher}\{product}";
    }

    private IEnumerable<(string Path, string Source)> AdditionalDirectories(InstalledProgram program)
    {
        var product = ResidueNameMatcher.TrimProductName(program.Name);
        var publisher = program.Publisher.Trim();
        var roots = new (string Root, string Source)[]
        {
            (rules.AppDataLocal, "Uninstaller.Residue.UserDataSource"),
            (rules.AppDataRoaming, "Uninstaller.Residue.UserDataSource"),
            (Path.Combine(rules.UserProfile, "AppData", "LocalLow"), "Uninstaller.Residue.UserDataSource"),
            (rules.ProgramData, "Uninstaller.Residue.MachineFolderSource"),
            (rules.ProgramFiles, "Uninstaller.Residue.MachineFolderSource"),
            (rules.ProgramFilesX86, "Uninstaller.Residue.MachineFolderSource"),
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, source) in roots)
        {
            if (Normalize(root) is not { } fullRoot) continue;
            var path = Path.Combine(fullRoot, product);
            if (Normalize(path) is { } fullPath && seen.Add(fullPath)) yield return (fullPath, source);
            if (!EligibleSegment(publisher) || SamePath(publisher, product)) continue;
            path = Path.Combine(fullRoot, publisher, product);
            if (Normalize(path) is { } nestedPath && seen.Add(nestedPath)) yield return (nestedPath, source);
        }
    }

    private void ScanAdditionalDirectory(string product, string path, string source, List<ResidueItem> observations,
        Action<ResidueScanProgress>? onProgress)
    {
        onProgress?.Invoke(new ResidueScanProgress(product, ResidueScanPhase.Files, path));
        if (!ProbePath(path) || ReadAttributes(path) is not { } attributes || !attributes.HasFlag(FileAttributes.Directory)) return;
        var protection = rules.DescribeFileSystemProtection(path, attributes.HasFlag(FileAttributes.ReparsePoint));
        AddNonEligible(observations, ResidueCategory.Folder, path, ResidueConfidence.Protected,
            protection ?? LocalizationService.Source("Uninstaller.Residue.PreserveData"), source: source);
    }

    private void ScanMachineRegistry(PostUninstallTarget target, string path, bool is64BitView, List<ResidueItem> observations,
        Action<ResidueScanProgress>? onProgress)
    {
        var fullPath = $@"HKEY_LOCAL_MACHINE\{path}";
        onProgress?.Invoke(new ResidueScanProgress(target.Program.Name, ResidueScanPhase.Registry, fullPath));
        if (registry.ReadSmallLeaf(ResidueRegistryHive.LocalMachine, path, is64BitView) is not { } contents) return;
        observations.Add(new ResidueItem
        {
            Id = Guid.NewGuid(), Category = ResidueCategory.RegistryKey, Location = fullPath, Is64BitView = is64BitView,
            Confidence = ResidueConfidence.Protected,
            Justifications =
            [
                LocalizationService.Source("Uninstaller.Residue.ProductRegistrySource"),
                LocalizationService.Source(GetRegistryEvidence(target, path, contents) is not null
                    ? "Uninstaller.Residue.MachineRegistryReference" : "Uninstaller.Residue.MachineRegistryName"),
            ],
        });
    }

    private string? CaptureReferenceExecutable(PostUninstallTarget target)
    {
        if (target.Executable is not null) return target.Executable;
        if (!RegisteredProgramIcon.TryParse(target.Program.DisplayIconRegistration, out var executable, out _) ||
            !Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
            StartupPaths.Indirect.Contains(Path.GetFileName(executable)) ||
            !ResidueNameMatcher.IsExactProductName(target.Program.Name, Path.GetFileNameWithoutExtension(executable)) ||
            !rules.IsInsideApprovedScope(executable, null) || !UninstallPlanner.IsPlainLocalPath(executable, directory: false) ||
            !ResidueFileGuard.PathIsCanonical(executable)) return null;

        var parent = Path.GetDirectoryName(executable);
        var matches = target.Location is null
            ? ResidueNameMatcher.IsExactProductName(target.Program.Name, Path.GetFileName(parent) ?? string.Empty)
            : SamePath(parent, target.Location);
        return matches ? executable : null;
    }

    private static void ScanUnverifiedExecutable(PostUninstallTarget target, string path, List<ResidueItem> observations,
        Action<ResidueScanProgress>? onProgress)
    {
        onProgress?.Invoke(new ResidueScanProgress(target.Program.Name, ResidueScanPhase.Files, path));
        if (!ProbePath(path) || ReadAttributes(path) is not { } attributes || attributes.HasFlag(FileAttributes.Directory)) return;
        AddNonEligible(observations, ResidueCategory.File, path, ResidueConfidence.Protected,
            LocalizationService.Source("Uninstaller.Residue.ProtectedLocation"), source: "Uninstaller.Residue.ExecutableSource");
    }

    private static IEnumerable<(ResidueRegistryHive Hive, bool View, string Path)> StartupRegistryLocations()
    {
        foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce" })
        {
            yield return (ResidueRegistryHive.CurrentUser, true, path);
            yield return (ResidueRegistryHive.LocalMachine, true, path);
            if (Environment.Is64BitOperatingSystem) yield return (ResidueRegistryHive.LocalMachine, false, path);
        }
    }

    private bool ScanStartupRegistry(string program, string executable, ResidueRegistryHive hive, bool view, string path,
        List<ResidueItem> observations, Action<ResidueScanProgress>? onProgress, CancellationToken token)
    {
        var fullPath = (hive == ResidueRegistryHive.CurrentUser ? "HKEY_CURRENT_USER" : "HKEY_LOCAL_MACHINE") + "\\" + path;
        onProgress?.Invoke(new ResidueScanProgress(program, ResidueScanPhase.Registry, fullPath));
        if (registry.ReadSmallLeaf(hive, path, view, StartupValueLimit) is not { } contents) return false;
        if (contents.IsSymbolicLink || contents.SubKeyNames.Count != 0) throw new IOException();
        if (contents.Values.Count > StartupValueLimit) throw new InvalidOperationException(LocalizationService.Source(Limit));

        var found = false;
        foreach (var value in contents.Values)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(value.Name) || value.Name.Any(char.IsControl) ||
                ReadCommand(value) is not { } command || !MatchesStartupCommand(command, value.Kind, executable)) continue;
            found = true;
            observations.Add(new ResidueItem
            {
                Id = Guid.NewGuid(), Category = ResidueCategory.RegistryValue, Location = fullPath, Is64BitView = view,
                Confidence = ResidueConfidence.Protected, ValueName = value.Name,
                ValueType = value.Kind == RegistryValueKind.ExpandString ? "REG_EXPAND_SZ" : "REG_SZ",
                Justifications = [LocalizationService.Source("Uninstaller.Residue.RunReference")],
            });
        }
        return found;
    }

    private static bool MatchesStartupCommand(string command, RegistryValueKind kind, string executable)
    {
        command = command.Trim();
        if (command.Length == 0) return false;
        var quoted = command[0] == '"';
        var end = quoted ? command.IndexOf('"', 1) : command.IndexOfAny([' ', '\t']);
        if (quoted && (end < 2 || (end + 1 < command.Length && !char.IsWhiteSpace(command[end + 1])))) return false;
        var path = command[(quoted ? 1 : 0)..(end < 0 ? command.Length : end)];
        if (kind == RegistryValueKind.ExpandString) path = Environment.ExpandEnvironmentVariables(path);
        return (quoted || !path.Any(char.IsWhiteSpace)) && SamePath(Normalize(path), executable);
    }

    private static void ScanShortcuts(InstalledProgram program, string executable, PostUninstallShortcutRoot source,
        List<ResidueItem> observations, Action<ResidueScanProgress>? onProgress, CancellationToken token, Action onMatch)
    {
        if (source.Path.Length == 0) return;
        if (Normalize(source.Path) is not { } root) throw new IOException();
        ScanDirectory(root);
        if (source.Source == "Uninstaller.Residue.StartMenuSource" &&
            Normalize(Path.Combine(root, ResidueNameMatcher.TrimProductName(program.Name))) is { } productDirectory)
            ScanDirectory(productDirectory);

        void ScanDirectory(string directory)
        {
            token.ThrowIfCancellationRequested();
            if (!ProbePath(directory, reportUnsafe: true) || ReadAttributes(directory) is null) return;
            if (!UninstallPlanner.IsPlainLocalPath(directory, directory: true) || !ResidueFileGuard.PathIsCanonical(directory))
                throw new IOException();

            onProgress?.Invoke(new ResidueScanProgress(program.Name, ResidueScanPhase.Files, directory));
            var inspected = 0;
            foreach (var path in Directory.EnumerateFiles(directory, "*.lnk", SearchOption.TopDirectoryOnly))
            {
                token.ThrowIfCancellationRequested();
                if (++inspected > ShortcutLimit) throw new InvalidOperationException(LocalizationService.Source(Limit));
                if (!UninstallPlanner.IsPlainLocalPath(path, directory: false) || !ResidueFileGuard.PathIsCanonical(path)) continue;
                if (new FileInfo(path).Length > 1024 * 1024) throw new IOException();
                var metadata = WindowsStartupShortcutReader.TryReadRaw(path);
                if (!SamePath(metadata.Target.Path, executable)) continue;
                onMatch();
                AddNonEligible(observations, ResidueCategory.File, path, ResidueConfidence.Protected,
                    LocalizationService.Source("Uninstaller.Residue.ShortcutReference"), source: source.Source);
            }
        }
    }

    // Check parents from the root down. A leaf reparse point can be reported without traversing it.
    private static bool ProbePath(string path, bool reportUnsafe = false)
    {
        var root = Path.GetPathRoot(path)!;
        var parent = Path.GetDirectoryName(path);
        if (parent is null) return false;
        if (new DriveInfo(root).DriveType != DriveType.Fixed) return Unsafe();
        var current = root;
        foreach (var segment in parent[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (ReadAttributes(current) is not { } attributes) return false;
            if (!attributes.HasFlag(FileAttributes.Directory) || attributes.HasFlag(FileAttributes.ReparsePoint)) return Unsafe();
        }
        return ResidueFileGuard.PathIsCanonical(parent) || Unsafe();

        bool Unsafe() => reportUnsafe ? throw new IOException() : false;
    }

    private static bool SamePath(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
