using System.IO;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.Services.Network;
using WinCoreManager.Services.Network.Diagnostics;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Services.FixMyPc;

/// <summary>How the analysis reaches the services WinCore already has. Everything here only reads.</summary>
internal sealed class FixMyPcSources
{
    internal required Func<DiagnosticProfile, IProgress<DiagnosticProgress>?, CancellationToken, Task<DiagnosticSession>> Hardware { get; init; }
    /// <summary>The list has the only categories to look at.</summary>
    internal required Func<IReadOnlyCollection<string>, TimeSpan, CancellationToken, Task<CleanupSnapshot>> Cleanup { get; init; }
    internal required Func<CancellationToken, Task<StartupInventoryResult>> Startup { get; init; }
    internal required IWinGetService WinGet { get; init; }
    internal required Func<Task<IReadOnlyList<HistoryRecord>>> UpdateHistory { get; init; }
    internal required Func<IReadOnlyList<AdapterInfo>> Adapters { get; init; }
    internal required Func<AdapterInfo, CancellationToken, Task<ConnectivityDiagnosticResult>> Connectivity { get; init; }
    internal required Func<CancellationToken, Task<IReadOnlyList<ProtectionReading>>> Protections { get; init; }
    internal required Func<CancellationToken, Task<IReadOnlyList<PrivacyControlReading>>> Privacy { get; init; }
    internal required Func<CancellationToken, Task<IReadOnlyList<TweakReading>>> FolderOptions { get; init; }
    internal required Func<CancellationToken, Task<RestorePointInfo>> RestorePoint { get; init; }
    internal required IProcessInventory Processes { get; init; }
    internal required Func<CancellationToken, Task<IReadOnlyList<InstalledProgram>>> Programs { get; init; }
    internal Func<IReadOnlyList<string>> ScanDrives { get; init; } = MaintenanceService.GetFixedDriveLetters;

    /// <summary>See <see cref="FixFacts.RepairsReleased"/>.</summary>
    internal bool RepairsReleased { get; init; }

    /// <summary>The last list of the Updates page, when it has one. It is asked on the caller's thread.</summary>
    internal Func<(IReadOnlyList<WinGetPackage> Packages, DateTimeOffset At)?> KnownUpdates { get; set; } = () => null;
    /// <summary>The offers the person chose not to see on the Updates page.</summary>
    internal Func<WinGetPackage, bool> IsHiddenUpdate { get; set; } = _ => false;

    /// <summary>Reads WinGet without preparing it: installing or updating WinGet belongs to the Updates page.</summary>
    internal async Task<UpdateFacts> ReadUpdatesAsync(CancellationToken token)
    {
        if (!(await WinGet.DetectAsync(token).ConfigureAwait(false)).IsInstalled) return new(false, [], 0, DateTimeOffset.Now);
        var scan = await WinGet.ListUpdatesAsync(token).ConfigureAwait(false);
        return scan.Failed ? new(false, [], 0, DateTimeOffset.Now) : Visible(scan.Packages, DateTimeOffset.Now);
    }

    internal UpdateFacts Visible(IReadOnlyList<WinGetPackage> packages, DateTimeOffset at)
    {
        var visible = packages.Where(package => !IsHiddenUpdate(package)).ToArray();
        return new(true, visible, packages.Count - visible.Length, at);
    }

    internal const int ProcessSamples = 13;
    private const double BusyMemoryShare = 0.25, BusyDiskRate = 50 * 1024 * 1024, BusyGpu = 50;

    /// <summary>Processes that kept using a lot of one resource for the whole window. A moment of use is never enough.</summary>
    internal async Task<IReadOnlyList<ProcessLoad>> ReadProcessesAsync(TimeProvider time, TimeSpan pause, CancellationToken token)
    {
        var cpu = new Dictionary<ProcessIdentity, CpuWindow>();
        var disk = new Dictionary<ProcessIdentity, List<double>>();
        ProcessFrame? previous = null;
        var since = time.GetTimestamp();
        for (var sample = 0; sample < ProcessSamples; sample++)
        {
            if (sample > 0) await Task.Delay(pause, time, token).ConfigureAwait(false);
            var frame = Processes.Read(token, includeWindows: false).WithRates(previous, Environment.ProcessorCount);
            if (previous is not null)
                foreach (var process in frame.Samples.Where(process => process.Id.Verified && process.Id.Pid != Environment.ProcessId))
                {
                    if (!cpu.TryGetValue(process.Id, out var window)) cpu[process.Id] = window = new();
                    window.Push(process.Cpu);
                    if (!disk.TryGetValue(process.Id, out var rates)) disk[process.Id] = rates = [];
                    if (process.IoRate is { } rate) rates.Add(rate);
                }
            previous = frame;
        }
        var observed = time.GetElapsedTime(since);
        var names = previous!.Samples.Where(process => process.Id.Verified).ToDictionary(process => process.Id, process => process.Executable);
        var loads = new List<ProcessLoad>();
        foreach (var (id, window) in cpu)
            if (names.TryGetValue(id, out var name) && window is { Pattern: CpuPattern.Persistent, Average: { } average }) loads.Add(new(ProcessResource.Cpu, name, average, observed));
        foreach (var (id, rates) in disk)
            if (names.TryGetValue(id, out var name) && rates.Count >= 10 && rates.Count(rate => rate >= BusyDiskRate) >= rates.Count * 0.8)
                loads.Add(new(ProcessResource.Disk, name, rates.Average(), observed));
        var installed = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        // Only one process, the largest, and only when it holds a quarter of the memory by itself.
        if (previous.Samples.Where(process => process.Id.Pid != Environment.ProcessId && !process.IsMemoryCompression && process.PrivateBytes is not null).MaxBy(process => process.PrivateBytes)
            is { PrivateBytes: { } bytes } largest && bytes >= installed * BusyMemoryShare) loads.Add(new(ProcessResource.Memory, largest.Executable, bytes, observed));
        return [.. loads.OrderBy(load => load.Resource).ThenByDescending(load => load.Value)];
    }

    /// <summary>The use of the graphics card by process was already watched by the detailed hardware diagnosis, so it is not read again.</summary>
    internal static IReadOnlyList<ProcessLoad> GpuLoads(DiagnosticSession? session, Func<int, string?> name)
    {
        var frames = session?.Facts.Snapshots.Select(snapshot => snapshot.ProcessGpu).OfType<ProcessGpuSample>().DistinctBy(frame => frame.At).ToArray() ?? [];
        if (frames.Length < 10) return [];
        return [.. frames.SelectMany(frame => frame.Loads).GroupBy(use => use.Key).Where(use => use.Key != Environment.ProcessId && use.Count(sample => sample.Value >= BusyGpu) >= frames.Length * 0.8)
            .Select(use => (Name: name(use.Key), Average: use.Average(sample => sample.Value))).Where(use => use.Name is not null)
            .Select(use => new ProcessLoad(ProcessResource.Gpu, use.Name!, Math.Min(100, use.Average), frames[^1].At - frames[0].At))];
    }

    /// <summary>Only folders on a fixed local drive are looked at, and only a folder that Windows says does not exist counts.</summary>
    internal async Task<(int Registered, int MissingFolder)> ReadProgramsAsync(CancellationToken token)
    {
        var programs = (await Programs(token).ConfigureAwait(false)).Where(program => program is { IsSystemComponent: false, IsUpdate: false }).ToArray();
        return (programs.Length, programs.Count(program => program.InstallLocation.Trim().Trim('"') is { Length: > 0 } folder && IsGone(folder)));
    }

    internal static bool IsGone(string? path)
    {
        if (!StartupPaths.TryLocalPath(path, out var full)) return false;
        try { File.GetAttributes(full); return false; }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception error) when (StartupErrors.Expected(error)) { return false; }
    }
}
