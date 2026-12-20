using System.IO;
using WinCoreManager.Services.Benchmark;

namespace WinCoreManager.Services;

internal readonly record struct SessionTempCleanupResult(int RemovedCount, int SkippedInUseCount);

/// <summary>
/// Removes only disposable temporary files created by the current WinCore Manager process
/// after verifying they are not reparse points and are not currently in use.
/// Never touches preferences, history databases, backups, quarantine, manifests, or recovery data.
/// </summary>
internal static class SessionTempCleanup
{
    internal static SessionTempCleanupResult CleanCurrentSession(
        string? dataDirectory,
        string? tempRoot = null,
        int? processId = null)
    {
        var pid = processId ?? Environment.ProcessId;
        var resolvedTemp = string.IsNullOrWhiteSpace(tempRoot) ? Path.GetTempPath() : tempRoot;
        var removed = 0;
        var skipped = 0;

        CleanBenchmarkSessionFiles(resolvedTemp, pid, ref removed, ref skipped);
        if (!string.IsNullOrWhiteSpace(dataDirectory))
            CleanDataDirectorySessionTemps(dataDirectory, pid, ref removed, ref skipped);

        return new SessionTempCleanupResult(removed, skipped);
    }

    private static void CleanBenchmarkSessionFiles(string tempRoot, int pid, ref int removed, ref int skipped)
    {
        try
        {
            var folder = Path.Combine(tempRoot, DiskBenchmark.FolderName);
            if (!Directory.Exists(folder) || IsReparsePoint(folder)) return;

            var prefix = $"{DiskBenchmark.FilePrefix}{pid}-";
            foreach (var file in Directory.EnumerateFiles(folder, prefix + "*.tmp", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(file);
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                    !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    continue;

                var token = name[prefix.Length..^4];
                if (!Guid.TryParseExact(token, "N", out _)) continue;

                TryDeleteUnusedFile(file, ref removed, ref skipped);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("shutdown.temp-cleanup.benchmark", ex, "benchmark session temp sweep skipped");
        }
    }

    private static void CleanDataDirectorySessionTemps(string dataDirectory, int pid, ref int removed, ref int skipped)
    {
        try
        {
            if (!Directory.Exists(dataDirectory) || IsReparsePoint(dataDirectory)) return;

            var marker = $".{pid}.";
            foreach (var file in Directory.EnumerateFiles(dataDirectory, $"*{marker}*.tmp", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(file);
                var markerIndex = name.IndexOf(marker, StringComparison.Ordinal);
                if (markerIndex <= 0 || !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;

                var token = name[(markerIndex + marker.Length)..^4];
                if (!Guid.TryParseExact(token, "N", out _)) continue;

                TryDeleteUnusedFile(file, ref removed, ref skipped);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("shutdown.temp-cleanup.data", ex, "data session temp sweep skipped");
        }
    }

    private static bool IsReparsePoint(string path)
    {
        try { return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    private static void TryDeleteUnusedFile(string path, ref int removed, ref int skipped)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            if (attrs.HasFlag(FileAttributes.Directory) || attrs.HasFlag(FileAttributes.ReparsePoint))
                return;

            // Atomically verify exclusive access and delete on handle close (eliminates TOCTOU window).
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            removed++;
        }
        catch (FileNotFoundException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            skipped++;
        }
    }
}
