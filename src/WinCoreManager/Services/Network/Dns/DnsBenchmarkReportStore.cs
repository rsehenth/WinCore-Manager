using System.IO;
using System.Text.Json;
using WinCoreManager.Models.Network;

namespace WinCoreManager.Services.Network.Dns;

/// <summary>Writes an explicitly requested local snapshot. Running a benchmark does not write a report.</summary>
public sealed class DnsBenchmarkReportStore
{
    public DnsBenchmarkReportStore(ISettingsService settings) : this(settings.DataDirectory) { }

    internal DnsBenchmarkReportStore(string dataDirectory) =>
        DirectoryPath = Path.Combine(dataDirectory, "dns-benchmark-exports");

    public string DirectoryPath { get; }

    public async Task<string> SaveAsync(DnsBenchmarkResult result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(DirectoryPath);
        var id = FormattableString.Invariant($"dns-benchmark-{DateTime.UtcNow:yyyyMMddTHHmmssZ}-{Guid.NewGuid():N}");
        var path = Path.Combine(DirectoryPath, id + ".json");
        var temp = path + ".tmp";
        var created = false;
        try
        {
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 16_384, useAsync: true))
            {
                created = true;
                await JsonSerializer.SerializeAsync(file, new Report(1, result), NetworkHistoryStore.Json, cancellationToken)
                    .ConfigureAwait(false);
                await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                file.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, path);
            created = false;
            return path;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temp); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    DiagnosticTrace.Operation("network.dns.export", error, "temporary report cleanup failed");
                }
            }
        }
    }

    private sealed record Report(int Version, DnsBenchmarkResult Result);
}
