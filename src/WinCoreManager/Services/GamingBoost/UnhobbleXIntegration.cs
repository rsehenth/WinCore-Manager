using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.Benchmark;

namespace WinCoreManager.Services.GamingBoost;

internal enum GameState { Checking, Compatible, Unconfirmed, Incompatible, Active, ActiveOutsideWinCore, RecoveryNeeded, Activating, Restoring, Failed }

/// <summary>A failure explained by a localization key. NeedsAdministrator is set when nothing was changed for lack of permission.</summary>
internal sealed class GamingBoostException(string reasonKey, Exception? inner = null) : Exception(reasonKey, inner)
{
    internal string ReasonKey { get; } = reasonKey;
    internal bool NeedsAdministrator { get; init; }
}

/// <summary>What the files on disk say about one game right now.</summary>
internal sealed record GameInspection(GameState State, string ReasonKey, string? Subject = null)
{
    internal PhysXCoreBuild? Core { get; init; }
    /// <summary>The PhysX files of the game's own installer will be placed next to the game.</summary>
    internal BundledPhysX? Bundle { get; init; }
    /// <summary>The current PhysXLoader.dll is neither NVIDIA's nor AGEIA's: probably a mod. It is backed up like the original.</summary>
    internal bool ThirdPartyLoader { get; init; }
    /// <summary>When the loader last reported a simulation step that really ran on several threads.</summary>
    internal DateTime? ParallelWorkSeen { get; init; }
}

/// <summary>
/// Puts the UnhobbleX loader into one game folder and takes it out again. A manifest in the game folder is written before
/// the first change and names every file with its SHA-256 before and after, so an interrupted run can always be undone and
/// a file that someone else changed is recognised and left alone.
/// </summary>
internal sealed partial class UnhobbleXIntegration(PhysXRuntime runtime)
{
    internal const string WorkFolder = "WinCoreGamingBoost";
    internal const string LoaderName = "PhysXLoader.dll";
    // The loader searches PhysXLoader.dll.orig* for NVIDIA's core id when PhysX runs on the GPU (Arkham City needs it).
    internal const string LoaderBackupName = "PhysXLoader.dll.orig-wincore";
    private const string CoreFolder = "UnhobbleX_PhysX";
    private static readonly string[] ConfigurationFiles = ["physx_par.txt", "par_nokeys.txt", "par_overlay.txt", "par_allow280.txt"];
    private static readonly string[] GeneratedFiles = ["physx_loader.log", "unhobblex_working.txt"];
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    internal string LoaderSource { get; init; } = UnhobbleXComponent.DefaultLoaderPath;
    internal string LoaderSha256 { get; init; } = UnhobbleXComponent.LoaderSha256;
    internal Func<string, bool> IsRunning { get; init; } = IsProcessRunning;
    internal Func<GameDefinition, int> Threads { get; init; } = game =>
        UnhobbleXCatalog.DefaultThreads(game, Environment.ProcessorCount, CpuTopology.Read().Count);
    internal Func<bool> Elevated { get; init; } = () => Environment.IsPrivilegedProcess;
    /// <summary>The signed-in user's token without administrator rights, or null when there is none to use.</summary>
    internal Func<SafeAccessTokenHandle?> StandardUser { get; init; } = OpenStandardUser;
    internal Action<string, string> Move { get; init; } = (source, target) => File.Move(source, target, overwrite: true);

    internal enum Phase { Applying, Applied, Removing }

    /// <summary>Original is null when the file did not exist; Installed is null for files the loader itself writes while the game runs.</summary>
    internal sealed record Entry(string Path, string? Original, string? Installed);

    internal sealed record Manifest(int Schema, string Game, string ComponentVersion, Phase Phase, IReadOnlyList<Entry> Files);

    // ------------------------------------------------------------------ inspection

    internal GameInspection Inspect(GameInstall install)
    {
        if (install.Game is not { } game) return new(GameState.Incompatible, "GamingBoost.Reason.OtherEdition");
        try
        {
            var directory = install.Directory;
            var manifestPath = ManifestPath(directory);
            if (File.Exists(manifestPath))
            {
                if (ReadManifest(manifestPath, game) is not { } manifest) return new(GameState.Failed, "GamingBoost.Reason.ManifestUnreadable");
                if (manifest.Phase != Phase.Applied) return new(GameState.RecoveryNeeded, "GamingBoost.Reason.Interrupted");
                if (manifest.Files.FirstOrDefault(file => IsLibrary(file.Path) &&
                    GameFiles.Sha256(Path.Combine(directory, file.Path)) != file.Installed) is { } changed)
                    return new(GameState.RecoveryNeeded, "GamingBoost.Reason.ChangedOutside", changed.Path);
                var active = Assess(game, directory, installed: true);
                var working = new FileInfo(Path.Combine(directory, "unhobblex_working.txt"));
                return active with
                {
                    State = GameState.Active,
                    ReasonKey = active.State == GameState.Compatible ? "GamingBoost.Reason.Active" : active.ReasonKey,
                    ParallelWorkSeen = working.Exists ? working.LastWriteTime : null,
                };
            }

            var loader = Path.Combine(directory, LoaderName);
            var hasLoader = File.Exists(loader);
            if (hasLoader && GameFiles.Contains(loader, "physx_loader attach"u8))
                return new(GameState.ActiveOutsideWinCore, "GamingBoost.Reason.Outside");
            var assessment = Assess(game, directory, installed: false);
            if (!hasLoader) return assessment;
            var company = FileVersionInfo.GetVersionInfo(loader).CompanyName ?? "";
            return assessment with
            {
                ThirdPartyLoader = !company.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) &&
                    !company.Contains("AGEIA", StringComparison.OrdinalIgnoreCase),
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            DiagnosticTrace.Operation("gamingboost.inspect", error, "compatibility not confirmed");
            return new(GameState.Unconfirmed, "GamingBoost.Reason.Unreadable");
        }
    }

    private GameInspection Assess(GameDefinition game, string directory, bool installed)
    {
        switch (GameFiles.IsX86(Path.Combine(directory, game.Executable)))
        {
            case null: return new(GameState.Unconfirmed, "GamingBoost.Reason.Unreadable");
            case false: return new(GameState.Incompatible, "GamingBoost.Reason.OtherEdition");
        }
        foreach (var (required, name) in new[]
        {
            (game.RequiredFile is not null, game.RequiredFile), (game.LocalCoreOnly, "PhysXCore.dll"), (!game.SystemLoader, LoaderName),
        })
            if (required && !File.Exists(Path.Combine(directory, name!)))
                return new(GameState.Unconfirmed, "GamingBoost.Reason.MissingFile", name);

        var local = Path.Combine(directory, "PhysXCore.dll");
        if (File.Exists(local)) return AssessCore(game, local);
        if (installed && File.Exists(Path.Combine(directory, CorePath(game)))) return AssessCore(game, Path.Combine(directory, CorePath(game)));
        if (!installed && game.Bundled is { } bundle && runtime.IsUsable(bundle, directory))
            return new(GameState.Compatible, "GamingBoost.Reason.Compatible") { Core = bundle.Core, Bundle = bundle };
        return runtime.InstalledCore(game.RuntimeVersion) is { } core
            ? AssessCore(game, core)
            : new(GameState.Unconfirmed, "GamingBoost.Reason.RuntimeMissing", game.RuntimeVersion);
    }

    private static GameInspection AssessCore(GameDefinition game, string path)
    {
        var sameSize = game.Cores.Where(core => core.Size == new FileInfo(path).Length).ToArray();
        if (sameSize.Length == 0) return new(GameState.Incompatible, "GamingBoost.Reason.UnknownCore");
        var crc = GameFiles.Crc32(path);
        return sameSize.FirstOrDefault(core => core.Crc32 == crc) is { } known
            ? new(GameState.Compatible, "GamingBoost.Reason.Compatible") { Core = known }
            : new(GameState.Unconfirmed, "GamingBoost.Reason.AlteredCore");
    }

    // ------------------------------------------------------------------ activation

    /// <summary>
    /// Runs a file operation with the fewest rights that work. With WinCore elevated, the user's own rights are tried first:
    /// there, redirecting a path reaches nothing the user could not already change. Only a folder that refuses them is written
    /// with administrator rights, and then every folder involved is held open.
    /// </summary>
    private async Task<T> WithLeastRightsAsync<T>(string directory, Func<string, FolderGuard?, Task<T>> operation)
    {
        if (!Elevated()) return await operation(directory, null);
        using (var user = StandardUser())
            if (user is not null)
                try { return await WindowsIdentity.RunImpersonatedAsync(user, () => operation(directory, null)); }
                catch (GamingBoostException error) when (error.NeedsAdministrator) { }
        using var guard = new FolderGuard(directory);
        return await operation(guard.Root, guard);
    }

    private static SafeAccessTokenHandle? OpenStandardUser()
    {
        try { return WindowsSessionCapabilities.OpenStandardDesktopToken(); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Activates UnhobbleX in its original, exact mode. Does nothing when it is already active.</summary>
    internal Task ApplyAsync(GameInstall install) => WithLeastRightsAsync(install.Directory, async (directory, guard) =>
    {
        await ApplyAsync(install with { Directory = directory }, guard);
        return true;
    });

    private async Task ApplyAsync(GameInstall install, FolderGuard? guard)
    {
        var inspection = Inspect(install);
        if (inspection.State == GameState.Active) return;
        if (inspection.State != GameState.Compatible || install.Game is not { } game) throw new GamingBoostException(inspection.ReasonKey);
        EnsureClosed(game);

        var directory = install.Directory;
        var staging = Path.Combine(directory, WorkFolder, "staging");
        Manifest? manifest = null;
        try
        {
            RejectLinks(directory, [WorkFolder, CoreFolder]);
            PrepareStaging(directory, guard);
            CopyDurable(LoaderSource, Path.Combine(staging, LoaderName));
            if (GameFiles.Sha256(Path.Combine(staging, LoaderName)) != LoaderSha256) throw new GamingBoostException("GamingBoost.Error.Component");
            WriteDurable(Path.Combine(staging, "physx_par.txt"), Threads(game).ToString(System.Globalization.CultureInfo.InvariantCulture));
            // In-game shortcuts can switch to the experimental modes, which change effects. Only the exact mode is offered.
            WriteDurable(Path.Combine(staging, "par_nokeys.txt"), "");
            WriteDurable(Path.Combine(staging, "par_overlay.txt"), "off popup=off");
            if (game.OptInFile is { } optIn) WriteDurable(Path.Combine(staging, optIn), "");
            if (inspection.Bundle is { } bundle)
                await runtime.ExtractAsync(game, bundle, directory,
                    CreateFolder(guard, directory, Path.Combine(WorkFolder, "staging", CoreFolder, "v" + game.RuntimeVersion)),
                    CreateFolder(guard, directory, Path.Combine(WorkFolder, "unpack")));

            // The loader goes last, so the game never starts with it and without its configuration.
            var staged = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(staging, path)).OrderBy(path => path == LoaderName).ToArray();
            RejectLinks(directory, staged);
            var files = staged.Concat(GeneratedFiles).Select(path => new Entry(path, GameFiles.Sha256(Path.Combine(directory, path)),
                GameFiles.Sha256(Path.Combine(staging, path)))).ToArray();
            if (files.Any(file => !IsOwnPath(file.Path))) throw new GamingBoostException("GamingBoost.Error.Bundle");

            var pending = new Manifest(1, game.Id, UnhobbleXComponent.Version, Phase.Applying, files);
            WriteManifest(directory, pending);
            manifest = pending;
            foreach (var file in files) BackUp(directory, file, guard);
            EnsureClosed(game);
            foreach (var file in files.Where(file => file.Installed is not null))
                Replace(Path.Combine(staging, file.Path), directory, file.Path, guard);
            foreach (var file in files.Where(file => file.Installed is not null))
                if (GameFiles.Sha256(Path.Combine(directory, file.Path)) != file.Installed)
                    throw new GamingBoostException("GamingBoost.Error.Verification");
            WriteManifest(directory, manifest with { Phase = Phase.Applied });
            guard?.ReleaseSubfolders();
            DeleteStaging(directory);
        }
        catch (Exception error) when (IsExpected(error))
        {
            guard?.ReleaseSubfolders();
            if (manifest is null) DeleteStaging(directory);
            else
                try { Undo(directory, manifest, guard); }
                catch (Exception undo) when (IsExpected(undo))
                {
                    DiagnosticTrace.Operation("gamingboost.rollback", undo, "manifest kept for recovery");
                    throw new GamingBoostException("GamingBoost.Error.RollbackPending", error);
                }
            throw Explain(error, needsMoreRights: manifest is null && guard is null);
        }
    }

    // ------------------------------------------------------------------ restore

    /// <summary>
    /// Deactivation, rollback and recovery are the same operation. Returns the files it left alone because someone else changed
    /// them after activation. Safe to repeat at any point.
    /// </summary>
    internal IReadOnlyList<string> Restore(GameInstall install) =>
        // Nothing in a restore waits, so the task is already complete here.
        WithLeastRightsAsync(install.Directory, (directory, guard) =>
            Task.FromResult(Restore(install with { Directory = directory }, guard))).GetAwaiter().GetResult();

    /// <summary>The game in a folder that holds a WinCore manifest, whatever detection knows about it. Null when there is none.</summary>
    internal static GameInstall? FindManaged(string directory)
    {
        try
        {
            var manifest = ManifestPath(directory);
            return File.Exists(manifest) && UnhobbleXCatalog.Games.FirstOrDefault(game => ReadManifest(manifest, game) is not null) is { } known
                ? new(directory, GameStore.Manual, known) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private IReadOnlyList<string> Restore(GameInstall install, FolderGuard? guard)
    {
        if (install.Game is not { } game || !File.Exists(ManifestPath(install.Directory))) return [];
        var manifest = ReadManifest(ManifestPath(install.Directory), game) ?? throw new GamingBoostException("GamingBoost.Reason.ManifestUnreadable");
        EnsureClosed(game);
        var changing = false;
        try
        {
            RejectLinks(install.Directory, [WorkFolder, CoreFolder, .. manifest.Files.Select(file => file.Path)]);
            guard?.Hold(Path.Combine(install.Directory, WorkFolder));
            WriteManifest(install.Directory, manifest with { Phase = Phase.Removing });
            changing = true;
            return Undo(install.Directory, manifest, guard);
        }
        catch (Exception error) when (IsExpected(error)) { throw Explain(error, needsMoreRights: !changing && guard is null); }
    }

    private List<string> Undo(string directory, Manifest manifest, FolderGuard? guard)
    {
        if (guard is not null)
            foreach (var folder in manifest.Files.Select(file => Path.GetDirectoryName(file.Path)!).Where(path => path.Length > 0)
                .SelectMany(path => new[] { CoreFolder, path }).Concat([WorkFolder, Path.Combine(WorkFolder, "backup")]).Distinct())
                if (Directory.Exists(Path.Combine(directory, folder))) guard.Hold(Path.Combine(directory, folder));
        var kept = new List<string>();
        foreach (var file in manifest.Files.OrderByDescending(file => file.Path == LoaderName))
        {
            var target = Path.Combine(directory, file.Path);
            var backup = Path.Combine(directory, BackupPath(file.Path));
            var current = GameFiles.Sha256(target);
            if (current == file.Original)
            {
                // Never touched, already restored, or put back by the store. Our copy is no longer needed.
                if (file.Original is not null && GameFiles.Sha256(backup) == file.Original) Delete(backup);
            }
            else if (current is null || (file.Installed is null ? IsLoaderOutput(target) : current == file.Installed))
            {
                if (file.Original is null) Delete(target);
                else if (GameFiles.Sha256(backup) == file.Original) Replace(backup, directory, file.Path, guard);
                else throw new GamingBoostException("GamingBoost.Error.BackupMissing");
            }
            else kept.Add(file.Path);
        }
        guard?.ReleaseSubfolders();
        DeleteStaging(directory);
        Delete(ManifestPath(directory));
        foreach (var folder in manifest.Files.Select(file => Path.GetDirectoryName(file.Path)!).Where(path => path.Length > 0).Distinct()
            .Append(CoreFolder).Append(Path.Combine(WorkFolder, "backup")).Append(WorkFolder))
            DeleteEmpty(Path.Combine(directory, folder));
        return kept;
    }

    // ------------------------------------------------------------------ files

    private static string ManifestPath(string directory) => Path.Combine(directory, WorkFolder, "manifest.json");
    private static string CorePath(GameDefinition game) => Path.Combine(CoreFolder, "v" + game.RuntimeVersion, "PhysXCore.dll");
    private static string BackupPath(string path) => path == LoaderName ? LoaderBackupName : Path.Combine(WorkFolder, "backup", path);

    /// <summary>
    /// The two files the loader writes are recognised by their first line, as the audited source prints it. A file of the same
    /// name with any other content belongs to someone else.
    /// </summary>
    private static bool IsLoaderOutput(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var start = new char[400];
        var first = new string(start, 0, reader.ReadBlock(start)).Split('\n')[0].TrimEnd('\r');
        return (path.EndsWith("physx_loader.log", StringComparison.OrdinalIgnoreCase) ? LoaderLog() : LoaderWorking()).IsMatch(first);
    }

    [GeneratedRegex(@"\A\d\d:\d\d:\d\d\.\d{3} \[t\d+\] physx_loader attach, pid \d+", RegexOptions.CultureInvariant)]
    private static partial Regex LoaderLog();
    [GeneratedRegex(@"\A\d+ \d{4}-\d\d-\d\d \d\d:\d\d game \d+\z", RegexOptions.CultureInvariant)]
    private static partial Regex LoaderWorking();

    private static bool IsLibrary(string path) => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

    // The manifest lives in a folder other programs can write to, so it may only ever name files this integration creates.
    private static bool IsOwnPath(string path) =>
        path == LoaderName || ConfigurationFiles.Contains(path) || GeneratedFiles.Contains(path) ||
        path.Split('\\') is [CoreFolder, var version, var name] && UnhobbleXCatalog.Games.Any(game => version == "v" + game.RuntimeVersion) &&
        IsLibrary(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static Manifest? ReadManifest(string path, GameDefinition game)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path));
            return manifest is { Schema: 1, Files: not null } && manifest.Game == game.Id && Enum.IsDefined(manifest.Phase) &&
                manifest.Files.All(file => file?.Path is not null && IsOwnPath(file.Path)) ? manifest : null;
        }
        catch (JsonException) { return null; }
    }

    private static void WriteManifest(string directory, Manifest manifest)
    {
        var path = ManifestPath(directory);
        WriteDurable(path + ".new", JsonSerializer.Serialize(manifest, JsonOptions));
        File.Move(path + ".new", path, overwrite: true);
    }

    private static void BackUp(string directory, Entry file, FolderGuard? guard)
    {
        if (file.Original is null || file.Original == file.Installed) return;
        var backup = Path.Combine(directory, BackupPath(file.Path));
        var existing = GameFiles.Sha256(backup);
        if (existing == file.Original) return;
        if (existing is not null)
        {
            // A copy kept from an earlier activation whose original has since been replaced: it stays available.
            var previous = Path.Combine(directory, WorkFolder, "previous", $"{Path.GetFileName(file.Path)}.{existing[..12]}");
            CreateFolder(guard, directory, Path.Combine(WorkFolder, "previous"));
            File.Move(backup, previous, overwrite: true);
        }
        CreateFolder(guard, directory, Path.GetDirectoryName(BackupPath(file.Path))!);
        CopyDurable(Path.Combine(directory, file.Path), backup + ".new");
        if (GameFiles.Sha256(backup + ".new") != file.Original) throw new GamingBoostException("GamingBoost.Error.Verification");
        File.Move(backup + ".new", backup, overwrite: true);
        File.SetAttributes(backup, File.GetAttributes(Path.Combine(directory, file.Path)));
    }

    // Creates the folder one level at a time and, with administrator rights, holds each level before going deeper.
    private static string CreateFolder(FolderGuard? guard, string directory, string relative)
    {
        var folder = directory;
        foreach (var part in relative.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            folder = Path.Combine(folder, part);
            Directory.CreateDirectory(folder);
            guard?.Hold(folder);
        }
        return folder;
    }

    private void Replace(string source, string directory, string path, FolderGuard? guard)
    {
        var target = Path.Combine(directory, path);
        CreateFolder(guard, directory, Path.GetDirectoryName(path)!);
        ClearReadOnly(target);
        Move(source, target);
    }

    private static void CopyDurable(string source, string target)
    {
        using (var input = GameFiles.OpenNoFollow(source, create: false))
        using (var output = GameFiles.OpenNoFollow(target, create: true))
        {
            input.CopyTo(output);
            output.Flush(flushToDisk: true);
        }
        File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));
    }

    private static void WriteDurable(string path, string text)
    {
        using var output = GameFiles.OpenNoFollow(path, create: true);
        output.Write(System.Text.Encoding.UTF8.GetBytes(text));
        output.Flush(flushToDisk: true);
    }

    private static void PrepareStaging(string directory, FolderGuard? guard)
    {
        var staging = Path.Combine(directory, WorkFolder, "staging");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        CreateFolder(guard, directory, Path.Combine(WorkFolder, "staging"));
    }

    // Leftover staging copies are harmless, so failing to delete them never turns a finished operation into a failure.
    private static void DeleteStaging(string directory)
    {
        try
        {
            foreach (var folder in new[] { "staging", "unpack" })
                if (Directory.Exists(Path.Combine(directory, WorkFolder, folder))) Directory.Delete(Path.Combine(directory, WorkFolder, folder), recursive: true);
            DeleteEmpty(Path.Combine(directory, WorkFolder));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("gamingboost.staging.cleanup", error, "staging folder kept");
        }
    }

    private static void Delete(string path)
    {
        ClearReadOnly(path);
        if (File.Exists(path)) File.Delete(path);
    }

    private static void DeleteEmpty(string folder)
    {
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }

    private static void ClearReadOnly(string path)
    {
        var file = new FileInfo(path);
        if (file.Exists && file.IsReadOnly) file.IsReadOnly = false;
    }

    // Following a link would change a file outside the game folder.
    private static void RejectLinks(string directory, IEnumerable<string> paths)
    {
        foreach (var path in paths)
            for (var part = path; part.Length > 0; part = Path.GetDirectoryName(part)!)
            {
                var info = new FileInfo(Path.Combine(directory, part));
                if ((int)info.Attributes != -1 && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new GamingBoostException("GamingBoost.Error.Link");
            }
    }

    private void EnsureClosed(GameDefinition game)
    {
        if (IsRunning(Path.GetFileNameWithoutExtension(game.Executable))) throw new GamingBoostException("GamingBoost.Error.Running");
    }

    // A process without threads has already exited and is only kept visible by a handle in another program.
    private static bool IsProcessRunning(string name)
    {
        var running = false;
        foreach (var process in Process.GetProcessesByName(name))
            using (process)
                try { running |= process.Threads.Count > 0; }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return running;
    }

    private static bool IsExpected(Exception error) => error is IOException or UnauthorizedAccessException or GamingBoostException;

    private static GamingBoostException Explain(Exception error, bool needsMoreRights) => error switch
    {
        GamingBoostException known => known,
        UnauthorizedAccessException when needsMoreRights =>
            new("GamingBoost.Error.NeedsAdministrator", error) { NeedsAdministrator = true },
        IOException { HResult: unchecked((int)0x80070070) or unchecked((int)0x80070027) } => new("GamingBoost.Error.DiskFull", error),
        _ => new("GamingBoost.Error.FileRefused", error),
    };
}
