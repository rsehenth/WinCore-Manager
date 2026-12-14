using WinCoreManager.Services.SelfUpdate;

internal static class PortableSecurityMigration
{
    internal static void Create(string source, string template, string destination, string publisherKey,
        Action<string> ensureNoApplicationProcess)
    {
        PortablePackage.CheckPath(Path.GetFullPath(source));
        PortablePackage.CheckPath(Path.GetFullPath(template));
        var oldRoot = PortableFileSystem.ResolveRoot(source);
        var newPackage = PortableFileSystem.ResolveRoot(template);
        var requested = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (Path.GetPathRoot(requested) is not { Length: 3 } drive ||
            new DriveInfo(drive).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new IOException("Select a destination on a local drive.");
        var parentPath = Path.GetDirectoryName(requested) ?? throw new IOException("Select a new portable directory.");
        PortablePackage.CheckPath(requested);
        // The parent may be the drive root, which is not an eligible installation root.
        var parent = parentPath == drive ? drive : PortableFileSystem.ResolveRoot(parentPath);
        var target = Path.Combine(parent, Path.GetFileName(requested));
        if (Contains(oldRoot, target) || Contains(newPackage, target) || Contains(oldRoot, newPackage) ||
            Contains(newPackage, oldRoot) || Path.Exists(target) || SetupInstallation.IsRegistered(oldRoot))
            throw new IOException("Select separate portable directories and a destination that does not exist.");

        using var paths = new PortableFileSystem();
        paths.PinDirectory(oldRoot);
        paths.PinDirectory(newPackage);
        paths.PinDirectory(parent);
        ensureNoApplicationProcess(oldRoot);
        ensureNoApplicationProcess(newPackage);
        if (PortableUpdateTransaction.FindPending(oldRoot).Count != 0)
            throw new IOException("Resolve the pending portable transaction before migrating data.");

        var manifest = PortablePackage.ReadSignedManifest(newPackage, publisherKey);
        if (!manifest.Files.ContainsKey(PortablePackage.MigrationGuide))
            throw new UpdateException(UpdateState.IncompatiblePackage);
        PortablePackage.VerifyFiles(newPackage, manifest.Files);
        RecoveryDeclaration.VerifyInstalled(newPackage, publisherKey);
        var library = PortablePackage.PayloadPath(newPackage, "WinCoreManager.dll");
        var version = PortablePackage.ReadBinaryVersion(library) ?? throw new UpdateException(UpdateState.VerificationFailed);
        PortablePackage.VerifyLayout(newPackage, version);

        var scratch = Path.Combine(parent, ".wincore-migration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            using (var copy = new PortableFileSystem())
            {
                foreach (var relative in manifest.WithMetadata().Select(entry => entry.Key))
                    CopyFile(copy, PortablePackage.PayloadPath(newPackage, relative), PortablePackage.PayloadPath(scratch, relative));
                foreach (var name in new[] { PortablePackage.RecoveryHelper, RecoveryDeclaration.FileName, RecoveryDeclaration.SignatureName })
                {
                    CopyFile(copy, Path.Combine(newPackage, PortablePackage.RecoveryDirectory, name),
                        Path.Combine(scratch, PortablePackage.RecoveryDirectory, name));
                }
                CopyData(paths, copy, Path.Combine(oldRoot, "Data"), Path.Combine(scratch, "Data"));
                var settings = Path.Combine(oldRoot, "settings.json");
                CopyFile(copy, Path.Exists(settings) ? settings : Path.Combine(newPackage, "settings.json"),
                    Path.Combine(scratch, "settings.json"));
                var copiedManifest = PortablePackage.ReadSignedManifest(scratch, publisherKey);
                PortablePackage.VerifyFiles(scratch, copiedManifest.Files);
                RecoveryDeclaration.VerifyInstalled(scratch, publisherKey);
                PortablePackage.VerifyLayout(scratch, version);
            }
            ensureNoApplicationProcess(oldRoot);
            if (PortableUpdateTransaction.FindPending(oldRoot).Count != 0)
                throw new IOException("A portable transaction appeared during the migration.");
            Directory.Move(scratch, target);
        }
        catch
        {
            // The published destination never exists until the complete, verified copy is ready.
            try { PortablePackage.CheckPath(scratch); Directory.Delete(scratch, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException) { }
            throw;
        }
    }

    private static bool Contains(string root, string path) =>
        root.Equals(path, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void CopyData(PortableFileSystem sourcePaths, PortableFileSystem targetPaths, string source, string target)
    {
        targetPaths.PinDirectory(target, create: true);
        PortablePackage.CheckPath(source);
        if (!Path.Exists(source)) return;

        var directories = new Stack<(string Source, string Target)>();
        directories.Push((source, target));
        while (directories.TryPop(out var pair))
        {
            sourcePaths.PinDirectory(pair.Source);
            targetPaths.PinDirectory(pair.Target, create: true);
            foreach (var path in Directory.EnumerateFileSystemEntries(pair.Source))
            {
                var destination = Path.Combine(pair.Target, Path.GetFileName(path));
                PortablePackage.CheckPath(path);
                if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
                    directories.Push((path, destination));
                else
                    CopyFile(targetPaths, path, destination);
            }
        }
    }

    private static void CopyFile(PortableFileSystem paths, string source, string target)
    {
        PortablePackage.CheckPath(source);
        using var input = PortableFileSystem.OpenRead(source);
        paths.PinDirectory(Path.GetDirectoryName(target)!, create: true);
        using var output = paths.CreateNew(target);
        input.CopyTo(output);
        output.Flush(flushToDisk: true);
    }
}
