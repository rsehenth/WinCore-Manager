using System.ComponentModel;
using System.Diagnostics;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Services.ProcessMonitor;

internal readonly record struct ProcessIdentity(int Pid, long Created)
{
    internal bool Verified => Pid > 0 && Created > 0;
}

internal enum ProcessProtection { Unverified, Critical, Protected, Restricted, Candidate }
internal sealed record ProcessSample(ProcessIdentity Id, int ParentPid, string Executable, string? Path, int? Session,
    int Threads, uint? Handles, ulong? WorkingSet, ulong? PrivateBytes, ulong? CpuTicks, ulong? ReadBytes,
    ulong? WriteBytes, bool? Responding, ProcessProtection Protection)
{
    internal double? Cpu { get; init; }
    internal double? ReadRate { get; init; }
    internal double? WriteRate { get; init; }
    internal double? IoRate => ReadRate + WriteRate;
    internal double? Gpu { get; init; }
    internal ProcessGpuMemory? GpuMemory { get; init; }
    internal string? Owner { get; init; }
}

internal sealed record ProcessFrame(DateTimeOffset At, long Stamp, IReadOnlyList<ProcessSample> Samples, bool Complete)
{
    internal bool WindowsRead { get; init; }

    internal ProcessFrame WithRates(ProcessFrame? previous, int processors)
    {
        if (previous is null) return this;
        var seconds = Stopwatch.GetElapsedTime(previous.Stamp, Stamp).TotalSeconds;
        if (seconds is < 0.25 or > 10 || processors <= 0) return this;
        var indexed = previous.Samples.Where(p => p.Id.Verified).ToDictionary(p => p.Id);
        return this with
        {
            Samples = Samples.Select(p => !indexed.TryGetValue(p.Id, out var old) ? p : p with
            {
                Cpu = Rate(old.CpuTicks, p.CpuTicks, seconds * processors * TimeSpan.TicksPerSecond / 100) is <= 105 and { } cpu ? Math.Min(100, cpu) : null,
                ReadRate = Rate(old.ReadBytes, p.ReadBytes, seconds),
                WriteRate = Rate(old.WriteBytes, p.WriteBytes, seconds)
            }).ToArray()
        };
    }

    internal static double? Rate(ulong? previous, ulong? current, double seconds) =>
        double.IsFinite(seconds) && seconds > 0 && previous is { } old && current is { } value && value >= old
            ? (value - old) / seconds : null;
}

internal readonly record struct ProcessInventoryProgress(int Identified, int Examined);

internal interface IProcessInventory
{
    ProcessFrame Read(CancellationToken token, bool includeWindows = true);
    ProcessFrame ReadInitial(CancellationToken token, IProgress<ProcessInventoryProgress> progress) => Read(token);
}

internal sealed class WindowsProcessInventory : IProcessInventory
{
    internal const int MaximumEntries = 16384;

    public ProcessFrame Read(CancellationToken token, bool includeWindows = true) =>
        ReadCore(token, includeWindows, null);

    public ProcessFrame ReadInitial(CancellationToken token, IProgress<ProcessInventoryProgress> progress) =>
        ReadCore(token, true, progress);

    private static ProcessFrame ReadCore(CancellationToken token, bool includeWindows, IProgress<ProcessInventoryProgress>? progress)
    {
        var at = DateTimeOffset.UtcNow;
        var stamp = Stopwatch.GetTimestamp();
        using var snapshot = ProcessNative.Snapshot(2, 0);
        var entry = ProcessNative.Entry.New();
        if (snapshot.IsInvalid || !ProcessNative.First(snapshot, ref entry))
            throw new Win32Exception();
        var complete = true;
        List<ProcessNative.Entry>? entries = null;
        if (progress is not null)
        {
            entries = [];
            do
            {
                token.ThrowIfCancellationRequested();
                if (entries.Count == MaximumEntries)
                {
                    complete = false;
                    break;
                }
                entries.Add(entry);
            }
            while (ProcessNative.Next(snapshot, ref entry));
            complete &= System.Runtime.InteropServices.Marshal.GetLastWin32Error() == 18;
            progress.Report(new(complete ? entries.Count : -1, 0));
        }

        var windowsRead = false;
        var windows = includeWindows ? ProcessNative.GetWindows(token, out windowsRead) : [];
        var samples = entries is null ? new List<ProcessSample>() : new List<ProcessSample>(entries.Count);
        var checkedWindows = 0;
        if (entries is null)
        {
            do
            {
                if (samples.Count == MaximumEntries)
                {
                    complete = false;
                    break;
                }
                Examine(entry);
            }
            while (ProcessNative.Next(snapshot, ref entry));
            complete &= System.Runtime.InteropServices.Marshal.GetLastWin32Error() == 18;
        }
        else
        {
            foreach (var identified in entries)
            {
                Examine(identified);
                if (complete && (samples.Count % 32 == 0 || samples.Count == entries.Count))
                    progress!.Report(new(entries.Count, samples.Count));
            }
        }

        return new(at, stamp, samples, complete) { WindowsRead = windowsRead && checkedWindows == windows.Count };

        void Examine(ProcessNative.Entry process)
        {
            token.ThrowIfCancellationRequested();
            var pid = (int)process.Pid;
            using var handle = ProcessNative.Open(ProcessNative.Query | ProcessNative.Synchronize, false, pid);
            var protection = ProcessProtection.Restricted;
            long created = 0;
            ulong? cpu = null;
            ulong? read = null;
            ulong? write = null;
            ulong? ws = null;
            ulong? privateBytes = null;
            uint? handles = null;
            int? session = null;
            string? owner = null;
            string? path = null;
            bool? responding = null;
            if (!handle.IsInvalid && ProcessNative.Times(handle, out var birth, out _, out var kernel, out var user)
                && birth > 0 && birth <= at.ToFileTime() && ProcessNative.Wait(handle, 0) == ProcessNative.Pending)
            {
                created = birth;
                cpu = kernel + user;
                path = ProcessNative.ImagePath(handle);
                protection = ProcessNative.Protection(handle);
                (owner, session, _) = ProcessNative.Identity(handle);
                if (ProcessNative.Io(handle, out var io))
                {
                    read = io.ReadBytes;
                    write = io.WriteBytes;
                }
                if (ProcessNative.Memory(handle, out var memory, ProcessNative.MemorySize))
                {
                    ws = memory.WorkingSet;
                    privateBytes = memory.PrivateUsage;
                }
                if (ProcessNative.Handles(handle, out var count)) handles = count;
                if (windows.TryGetValue(pid, out var window) && ProcessNative.WindowPid(window) == pid)
                {
                    responding = !ProcessNative.IsHung(window);
                    checkedWindows++;
                }
            }
            samples.Add(new(new(pid, created), (int)process.Parent, process.Executable, path, session, (int)process.Threads,
                handles, ws, privateBytes, cpu, read, write, responding, protection) { Owner = owner });
        }
    }
}

internal sealed class ProcessHierarchy
{
    private readonly ILookup<int, ProcessSample> _children;

    internal ProcessHierarchy(IReadOnlyList<ProcessSample> samples) => _children = samples.ToLookup(p => p.ParentPid);

    internal static bool IsChild(ProcessSample parent, ProcessSample child) =>
        child.ParentPid == parent.Id.Pid && parent.Id.Verified && child.Id.Verified && child.Id.Created > parent.Id.Created;

    internal IEnumerable<ProcessSample> Children(ProcessSample parent) =>
        _children[parent.Id.Pid].Where(child => IsChild(parent, child));

    internal IReadOnlyList<ProcessSample>? Plan(ProcessSample root, int limit)
    {
        var members = new List<ProcessSample> { root };
        var seen = new HashSet<ProcessIdentity> { root.Id };
        for (var index = 0; index < members.Count; index++)
        {
            foreach (var child in _children[members[index].Id.Pid])
            {
                // An older observed process cannot descend from this incarnation of the PID.
                if (child.Id.Verified && child.Id.Created < members[index].Id.Created) continue;
                if (!IsChild(members[index], child) || members.Count >= limit || !seen.Add(child.Id)) return null;
                members.Add(child);
            }
        }
        members.Reverse();
        return members;
    }
}
