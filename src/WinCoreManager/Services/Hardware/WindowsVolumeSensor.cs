using System.IO;
using WinCoreManager.Localization;

namespace WinCoreManager.Services.Hardware;

internal sealed record TimedMemorySample(MemorySample Sample, DateTimeOffset At);
internal sealed record WindowsVolumeSample(string Root, long Total, long Free, DateTimeOffset At)
{
    internal long Used => Total - Free;
    internal double Occupied => 100d * Used / Total;
}

internal sealed class WindowsVolumeSensor : ISensorProvider
{
    public string Category => LocalizationService.Source("Widget.WindowsVolume");
    public TimeSpan Interval => TimeSpan.FromSeconds(15);
    public SensorDemand Demand => SensorDemand.Widget;

    internal static string? FindRoot(string windowsDirectory) =>
        Path.IsPathFullyQualified(windowsDirectory) && Path.GetPathRoot(windowsDirectory) is { Length: 3 } root
            && char.IsAsciiLetter(root[0]) && root[1] == ':' ? root : null;

    public SensorBatch Read(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (FindRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) is not { } root)
            return SensorBatch.Empty;
        var volume = new DriveInfo(root);
        var total = volume.TotalSize;
        var free = volume.TotalFreeSpace;
        return total > 0 && free >= 0 && free <= total
            ? SensorBatch.Empty with { WindowsVolume = new(root, total, free, DateTimeOffset.Now) }
            : SensorBatch.Empty;
    }

    public void Dispose() { }
}
