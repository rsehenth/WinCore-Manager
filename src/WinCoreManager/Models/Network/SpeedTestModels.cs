namespace WinCoreManager.Models.Network;

public enum SpeedTestProvider
{
    Cloudflare,
    LibreSpeed,
}

public enum SpeedTestStatus
{
    Completed,
    Cancelled,
    Failed,
    Busy,
}

public enum SpeedTestPhase
{
    Idle,
    Preparing,
    Latency,
    Download,
    Upload,
    Completed,
}

public static class SpeedTestLimits
{
    public const long MaxDownloadBytes = 30L * 1024 * 1024;
    public const long MaxUploadBytes = 20L * 1024 * 1024;
    public const long DefaultDataCapBytes = MaxDownloadBytes + MaxUploadBytes;
    public const int MaxTotalDurationSeconds = 90;
    public const int MaxMetaBytes = 64 * 1024;
    public const int MaxServerListBytes = 512 * 1024;
    public const int MaxSmallResponseBytes = 4096;
}

public sealed record SpeedTestProgress(
    SpeedTestProvider Provider,
    SpeedTestPhase Phase,
    double Fraction,
    double? DownloadMbps,
    double? UploadMbps,
    double? IdleLatencyMs,
    string? Message);

public sealed class SpeedTestResult
{
    public SpeedTestProvider Provider { get; init; }
    public SpeedTestStatus Status { get; init; } = SpeedTestStatus.Failed;
    public string? Reason { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public string? ServerName { get; init; }
    public string? ServerEndpoint { get; init; }
    public double? DownloadMbps { get; init; }
    public double? UploadMbps { get; init; }
    public double? IdleLatencyMs { get; init; }
    public double? DownloadLoadedLatencyMs { get; init; }
    public double? UploadLoadedLatencyMs { get; init; }
    public double? JitterMs { get; init; }
    public double? PacketLossPercent { get; init; }
    public double? BufferbloatMs { get; init; }
    public TimeSpan Duration { get; init; }
    public long DownloadedBytes { get; init; }
    public long UploadedBytes { get; init; }
    public long DataCapBytes { get; init; } = SpeedTestLimits.DefaultDataCapBytes;
    public bool LimitedByCap { get; init; }
    public int LatencySamples { get; init; }
    public IReadOnlyList<string> Limitations { get; init; } = [];

    public long TotalBytes => DownloadedBytes + UploadedBytes;
    public bool IsPartial => Status == SpeedTestStatus.Cancelled;
}
