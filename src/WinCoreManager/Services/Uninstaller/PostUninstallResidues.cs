using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Uninstaller;

internal sealed record PostUninstallTarget(InstalledProgram Program, string? Location = null,
    CleanupDirectoryIdentity? DirectoryIdentity = null, string? Executable = null, string? ExecutableFingerprint = null,
    CleanupFileIdentity? ExecutableIdentity = null, string? Limitation = null)
{
    internal IReadOnlyList<InstalledProgram> InventoryBeforeUninstall { get; init; } = [];
}

internal sealed record PostUninstallReview(PostUninstallTarget Target, IReadOnlyList<ResidueItem> Items, string? Limitation = null)
{
    public string Status
    {
        get
        {
            var loc = LocalizationService.Current;
            var program = Target.Program.Name;
            if (Items.Count > 0)
                return loc.Format("Uninstaller.Residue.Found", program, Items.Count) +
                    (Limitation is null ? "" : "\n" + loc[Limitation]);
            return Limitation is null ? loc.Format("Uninstaller.Residue.None", program)
                : loc.Format("Uninstaller.Residue.Incomplete", program, loc[Limitation]);
        }
    }

    public PostUninstallReview Intersect(PostUninstallReview current) => current with
    {
        Items = current.Items.Where(candidate => Items.Any(previous => SameCandidate(previous, candidate))).ToArray(),
        Limitation = current.Limitation ?? Limitation,
    };

    internal static bool SameCandidate(ResidueItem previous, ResidueItem candidate) =>
        previous.Category == candidate.Category && previous.Is64BitView == candidate.Is64BitView &&
        string.Equals(previous.Location, candidate.Location, StringComparison.OrdinalIgnoreCase) &&
        previous.Fingerprint is not null && previous.Fingerprint == candidate.Fingerprint &&
        previous.ObservedRegistryWrite == candidate.ObservedRegistryWrite;
}

internal interface IPostUninstallResidues
{
    Task<IReadOnlyList<PostUninstallTarget>> CaptureAsync(IReadOnlyList<InstalledProgram> programs, CancellationToken token);
    Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory, CancellationToken token);
}

/// <summary>Verifica somente locais atribuíveis por metadados guardados antes da execução oficial.</summary>
internal sealed class PostUninstallResidues(
    ResiduePathRules rules, IResidueRegistryReader registry, IResidueQuarantineService? quarantine,
    Func<InstalledProgram, bool?> entryExists, Func<string, bool>? pendingFileOperations = null) : IPostUninstallResidues
{
    private const string Limit = "Uninstaller.Residue.Limit";
    private const string ReadError = "Uninstaller.Residue.ReadError";
    private const string Metadata = "Uninstaller.Residue.Metadata";
    private const string Changed = "Uninstaller.Residue.Identity";
    private static readonly TimeSpan ScanBudget = TimeSpan.FromSeconds(5);
    private static readonly HashSet<string> InstallationValueNames = new(StringComparer.OrdinalIgnoreCase)
        { "ProductCode", "InstallDir", "InstallLocation", "InstallPath" };

    public async Task<IReadOnlyList<PostUninstallTarget>> CaptureAsync(
        IReadOnlyList<InstalledProgram> programs, CancellationToken token)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(ScanBudget);
        var boundedToken = budget.Token;
        try
        {
            return await Task.Run<IReadOnlyList<PostUninstallTarget>>(
                () => programs.Select(program => Capture(program, boundedToken)).ToArray(), boundedToken)
                .WaitAsync(boundedToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return programs.Select(program => new PostUninstallTarget(program, Limitation: Limit)).ToArray();
        }
    }

    private PostUninstallTarget Capture(InstalledProgram program, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (program.Kind == ProgramKind.StoreApp) return new(program);
        var location = Normalize(program.InstallLocation);
        try
        {
            if (location is null && program.IsMsi)
                location = Normalize(WindowsMsiInventory.ReadInstallLocation(program.MsiProductCode, program.MsiContext));
            if (location is null) return new(program, Limitation: Metadata);
            if (!IsDedicatedLocation(program, location)) return new(program, location);
            var attributes = ReadAttributes(location);
            if (attributes is null) return new(program, location);
            if (!UninstallPlanner.IsPlainLocalPath(location, directory: true))
                return new(program, location, Limitation: ReadError);
            using var handle = ResidueFileGuard.OpenCleanupFile(location, deleting: false);
            var identity = ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, location);
            if (identity is null) return new(program, location, Limitation: ReadError);

            if (!RegisteredProgramIcon.TryParse(program.DisplayIconRegistration, out var executable, out _) ||
                !Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetDirectoryName(executable), location, StringComparison.OrdinalIgnoreCase) ||
                !ResidueNameMatcher.IsExactProductName(program.Name, Path.GetFileNameWithoutExtension(executable)))
                return new(program, location, identity);

            if (ReadAttributes(executable) is not { } file) return new(program, location, identity);
            if (rules.DescribeFileSystemProtection(executable, file.HasFlag(FileAttributes.ReparsePoint)) is not null)
                return new(program, location, identity);
            using var executableHandle = ResidueFileGuard.OpenCleanupFile(executable, deleting: false);
            var executableIdentity = ResidueFileGuard.ReadCleanupIdentity(executableHandle, executable);
            var inspection = Inspect(executable, token);
            return executableIdentity is not null &&
                inspection is { IsDirectory: false, HasHardLinks: false, HasReparsePoint: false, Complete: true }
                ? new(program, location, identity, executable, inspection.Fingerprint, executableIdentity)
                : new(program, location, identity);
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            TraceFailure(ex);
            return new(program, location, Limitation: ReadError);
        }
    }

    public async Task<PostUninstallReview> ScanAsync(PostUninstallTarget target, IProgramInventoryService inventory, CancellationToken token)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(ScanBudget);
        var boundedToken = budget.Token;
        try
        {
            var programs = await Task.Run(() => inventory is RegistryProgramScanner scanner
                    ? scanner.ReadForResidueVerificationAsync(boundedToken)
                    : inventory.GetInstalledProgramsAsync(boundedToken), boundedToken)
                .WaitAsync(boundedToken).ConfigureAwait(false);
            return await Task.Run(() => Scan(target, programs, boundedToken), boundedToken)
                .WaitAsync(boundedToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(target, [], Limit);
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            TraceFailure(ex);
            return new(target, [], LimitationFor(ex));
        }
    }

    internal PostUninstallReview Scan(PostUninstallTarget target, IReadOnlyList<InstalledProgram> installed, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var program = target.Program;
        var product = ResidueNameMatcher.TrimProductName(program.Name);
        if (!EligibleSegment(product) || (!ResiduePathRules.IsUninstallEntryPath(program.RegistryPath) && program.MsiProductCode == Guid.Empty))
            return new(target, [], Metadata);
        if (installed.Count > 8192 || target.InventoryBeforeUninstall.Count > 8192) return new(target, [], Limit);
        if (WinGetNative.WindowsInstallerBusy() || entryExists(program) != false ||
            installed.Any(other => SameRegistration(program, other)))
            return new(target, [], "Uninstaller.Residue.InstallationUnverified");
        if (target.Location is { } scope && pendingFileOperations?.Invoke(scope) == true)
            return new(target, [], "Uninstaller.Residue.Reboot");

        // Preserve shared ownership evidence even when two related apps disappear in the same batch.
        var otherPrograms = target.InventoryBeforeUninstall
            .Where(other => !ReferenceEquals(other, program)).Concat(installed);
        if (otherPrograms.Any(other => ConflictsWith(target.Location, product, other)))
            return new(target, [], target.Limitation);

        var items = new List<ResidueItem>();
        var limitation = target.Limitation;
        Probe(() => ScanFiles(target, items, token));
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { $@"SOFTWARE\{product}" };
        var publisher = program.Publisher.Trim();
        if (EligibleSegment(publisher) && !publisher.Equals(product, StringComparison.OrdinalIgnoreCase))
            keys.Add($@"SOFTWARE\{publisher}\{product}");
        foreach (var path in keys)
        {
            token.ThrowIfCancellationRequested();
            if (otherPrograms.Any(other => ResidueNameMatcher.MatchesPublisherName(other.Publisher, product) ||
                path.Equals($@"SOFTWARE\{other.Publisher.Trim()}", StringComparison.OrdinalIgnoreCase))) continue;
            Probe(() => ScanRegistry(target, path, items));
        }
        token.ThrowIfCancellationRequested();
        return entryExists(program) == false && !WinGetNative.WindowsInstallerBusy()
            ? new(target, items, limitation)
            : new(target, [], "Uninstaller.Residue.InstallationUnverified");

        void Probe(Action action)
        {
            try { action(); }
            catch (Exception ex) when (IsReadError(ex))
            {
                TraceFailure(ex);
                limitation ??= LimitationFor(ex);
            }
        }
    }

    private void ScanFiles(PostUninstallTarget target, List<ResidueItem> items, CancellationToken token)
    {
        if (target.Location is not { } location || !IsDedicatedLocation(target.Program, location) ||
            ReadAttributes(location) is not { } attributes) return;
        if (rules.DescribeFileSystemProtection(location, attributes.HasFlag(FileAttributes.ReparsePoint)) is not null) return;
        if (!UninstallPlanner.IsPlainLocalPath(location, directory: true)) throw new IOException();
        using var handle = ResidueFileGuard.OpenCleanupFile(location, deleting: false);
        var current = ResidueFileGuard.ReadCleanupDirectoryIdentity(handle, location);
        if (current is null) throw new IOException();
        if (target.DirectoryIdentity is not { } original || !original.SameDirectory(current.Value))
            throw new InvalidOperationException(LocalizationService.Source(Changed));

        // Zero descendant budget: a nonempty directory never becomes a recursive cleanup target.
        if (Inspect(location, token) is { IsDirectory: true, Complete: true, HasReparsePoint: false } directory)
            Add(items, ResidueCategory.Folder, location, directory.Fingerprint, "Uninstaller.Residue.EmptyInstallFolder");
        if (target.Executable is not { } path || ReadAttributes(path) is not { } file ||
            rules.DescribeFileSystemProtection(path, file.HasFlag(FileAttributes.ReparsePoint)) is not null) return;
        using var executableHandle = ResidueFileGuard.OpenCleanupFile(path, deleting: false);
        var executableIdentity = ResidueFileGuard.ReadCleanupIdentity(executableHandle, path);
        if (Inspect(path, token) is { IsDirectory: false, Complete: true, HasReparsePoint: false, HasHardLinks: false } executable &&
            executableIdentity is not null && executableIdentity == target.ExecutableIdentity &&
            executable.Fingerprint == target.ExecutableFingerprint)
            Add(items, ResidueCategory.File, path, executable.Fingerprint, "Uninstaller.Residue.RegisteredExecutable", executable.TotalBytes);
    }

    private void ScanRegistry(PostUninstallTarget target, string path, List<ResidueItem> items)
    {
        var fullPath = $@"HKEY_CURRENT_USER\{path}";
        if (rules.DescribeRegistryProtection(fullPath, []) is not null) return;
        // HKCU\Software outside Classes uses a shared view on WOW64.
        var contents = registry.ReadSmallLeaf(ResidueRegistryHive.CurrentUser, path, is64BitView: true);
        if (contents is null || contents.IsSymbolicLink || contents.SubKeyNames.Count != 0 ||
            contents.Values.Count is 0 or > 16 || contents.Values.Any(value => !InstallationValueNames.Contains(value.Name))) return;
        var productCode = target.Program.MsiProductCode;
        var explicitlyLinked = contents.Values.Any(value => value.Name.Equals("ProductCode", StringComparison.OrdinalIgnoreCase)
            ? productCode != Guid.Empty && Guid.TryParse(ReadString(value), out var code) && code == productCode
            : target.Location is { } location && IsDedicatedLocation(target.Program, location) &&
              string.Equals(Normalize(ReadString(value)), location, StringComparison.OrdinalIgnoreCase));
        if (!explicitlyLinked) return;
        var snapshot = new RegistryKeyData
        {
            SubKeyPath = path.Split('\\')[^1],
            Values = contents.Values.OrderBy(value => value.Name, StringComparer.OrdinalIgnoreCase)
                .Select(value => RegistryValueData.From(value.Name, value.Kind, value.Data)).ToArray(),
        };
        Add(items, ResidueCategory.RegistryKey, fullPath, RegistrySnapshot.ComputeHash(snapshot),
            "Uninstaller.Residue.RegistryEvidence", registryWrite: contents.LastWrite);
    }

    private void Add(List<ResidueItem> items, ResidueCategory category, string location, string fingerprint,
        string reason, long size = 0, long? registryWrite = null)
    {
        var item = new ResidueItem
        {
            Id = Guid.NewGuid(), Category = category, Location = location, Fingerprint = fingerprint,
            Is64BitView = category == ResidueCategory.RegistryKey, ObservedRegistryWrite = registryWrite,
            Confidence = ResidueConfidence.High, Justifications = [LocalizationService.Source(reason)], SizeBytes = size,
        };
        if (quarantine is not null && quarantine.DescribeUnsupportedItem(item) is null)
            items.Add(item);
    }

    private bool IsDedicatedLocation(InstalledProgram program, string location) =>
        ResiduePathRules.IsUninstallEntryPath(program.RegistryPath) &&
        rules.IsInsideApprovedScope(location, installLocation: null) && !rules.IsMachineCleanupPath(location) &&
        rules.DescribeFileSystemProtection(location, isReparsePoint: false) is null &&
        ResidueNameMatcher.IsExactProductName(program.Name, Path.GetFileName(location));

    private static bool SameRegistration(InstalledProgram program, InstalledProgram other) =>
        program.MsiProductCode != Guid.Empty && program.MsiProductCode == other.MsiProductCode ||
        program.RegistryPath.Length > 0 && program.Is64Bit == other.Is64Bit &&
        program.RegistryPath.Equals(other.RegistryPath, StringComparison.OrdinalIgnoreCase);

    private static bool ConflictsWith(string? location, string product, InstalledProgram other)
    {
        if (ResidueNameMatcher.MatchProduct(product, other.Name).Quality is
            ResidueNameMatcher.MatchQuality.Perfect or ResidueNameMatcher.MatchQuality.Containment) return true;
        if (location is null) return false;
        if (Overlaps(Normalize(other.InstallLocation))) return true;
        return UninstallCommandSplitter.TrySeparate(other.UninstallString, out var command) &&
            Normalize(command.FileName) is { } executable && Overlaps(Path.GetDirectoryName(executable));

        bool Overlaps(string? path) => path is not null &&
            (ResiduePathRules.IsSameOrUnder(location, path) || ResiduePathRules.IsSameOrUnder(path, location));
    }

    private static ResidueFileInspection Inspect(string path, CancellationToken token) =>
        ResidueFileGuard.PathIsCanonical(path) && ResidueFileGuard.Inspect(path, 0, token) is { } info ? info : throw new IOException();

    private static string? Normalize(string? path) =>
        path is { Length: > 0 and <= 1024 } && !path.Split('\\', '/').Any(part => part is "." or "..") &&
        ResiduePathRules.TryNormalize(path.Trim().Trim('"'), out var normalized) ? normalized : null;

    private static FileAttributes? ReadAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static bool EligibleSegment(string name) =>
        name.Length is >= 4 and <= 100 && name.All(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '.' or '-' or '_') &&
        name.Any(char.IsLetterOrDigit);

    private static string? ReadString(RegistryRawValue value) => value.Kind != RegistryValueKind.String ? null : value.Data switch
    {
        string text => text,
        NativeRegistryValue native when native.Bytes.Length % 2 == 0 => Encoding.Unicode.GetString(native.Bytes).TrimEnd('\0'),
        _ => null,
    };

    internal static bool HasPendingFileOperations(string location)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager", writable: false);
        if (key is null) throw new IOException();
        if (key.GetValue("PendingFileRenameOperations") is not { } pending) return false;
        if (pending is not string[] paths || paths.Length > 8192)
            throw new InvalidOperationException(LocalizationService.Source(Limit));
        return paths.Any(path => IsPendingFor(path, location));
    }

    internal static bool IsPendingFor(string operationPath, string location)
    {
        var path = operationPath.TrimStart('!');
        if (path.StartsWith(@"\??\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal))
            path = path[4..];
        return Normalize(path) is { } normalized &&
            (ResiduePathRules.IsSameOrUnder(normalized, location) || ResiduePathRules.IsSameOrUnder(location, normalized));
    }

    private static bool IsReadError(Exception error) => MachineUninstallPolicy.IsValidationError(error) || error is InvalidOperationException;
    private static string LimitationFor(Exception error) => error.Message == LocalizationService.Source(Limit) ? Limit : ReadError;
    private static void TraceFailure(Exception error) => Debug.WriteLine($"post-uninstall residue: {error.GetType().Name}");
}
