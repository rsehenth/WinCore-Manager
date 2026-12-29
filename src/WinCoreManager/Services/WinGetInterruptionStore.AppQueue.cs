using System.IO;
using System.Text.Json;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services;

internal sealed partial class WinGetInterruptionStore
{
    private const int AppQueueSizeLimit = 256 * 1024;
    private string AppQueuePath => Path.Combine(directory, "appcenter-queue.json");

    internal SavedAppInstallQueue? LoadAppQueue()
    {
        if (!File.Exists(AppQueuePath)) return null;
        try
        {
            CheckRegularFile(AppQueuePath);
            using var stream = new FileStream(AppQueuePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is < 2 or > AppQueueSizeLimit) return null;
            var saved = JsonSerializer.Deserialize<SavedAppInstallQueue>(stream, ReceiptJson);
            if (saved is null || saved.Version != 1 || saved.Items is not { Length: > 0 and <= AppCenterCatalog.SelectionLimit })
                return null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in saved.Items)
            {
                if (string.IsNullOrWhiteSpace(item.AppId) || !Enum.IsDefined(item.State) ||
                    AppCenterCatalog.PackageForSelection(item.AppId) is null || !seen.Add(item.AppId))
                    return null;
            }
            return saved;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal void SaveAppQueue(SavedAppInstallQueue queue)
    {
        Directory.CreateDirectory(directory);
        CheckRegularFile(AppQueuePath, allowMissing: true);
        if (queue.Items.Length == 0)
        {
            ClearAppQueue();
            return;
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(queue, ReceiptJson);
        if (bytes.Length > AppQueueSizeLimit) throw new IOException("The saved App Center queue exceeds its size limit.");
        PersistFile(AppQueuePath, bytes, overwrite: true);
    }

    internal void ClearAppQueue()
    {
        try
        {
            if (!File.Exists(AppQueuePath)) return;
            CheckRegularFile(AppQueuePath);
            File.Delete(AppQueuePath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
    }

    internal sealed record SavedAppQueueItem(
        string AppId,
        AppInstallState State,
        string? Stage = null,
        int? ExitCode = null,
        string? InstalledVersion = null,
        string? LogExcerpt = null);

    internal sealed record SavedAppInstallQueue(
        SavedAppQueueItem[] Items,
        bool QueueBlocked,
        long UpdatedUtcTicks,
        int Version = 1);
}
