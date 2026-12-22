using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services.ProcessMonitor;

internal enum ProcessAction { Close, Terminate, Tree }
internal enum ProcessOutcome
{
    Ready, Closed, Terminated, AlreadyExited, Blocked, AccessDenied, Changed, Busy, NoWindow, Unresponsive,
    Unconfirmed, Failed, Cancelled, Partial, Skipped, IntegrityMismatch, ImageUnverified, DifferentOwner, DifferentSession, ElevatedTarget, SecurityUnverified, SecurityComponent
}

internal sealed record ProcessActionResult(ProcessSample Target, ProcessOutcome Outcome);
internal sealed record ProcessPlan(ProcessAction Action, ProcessIdentity Root, IReadOnlyList<ProcessSample> Members)
{
    internal IReadOnlyDictionary<ProcessIdentity, ProcessTargetStamp>? Targets { get; init; }
    // Tree members the policy will not end (protected, inaccessible or below such a member), with the reason.
    internal IReadOnlyList<ProcessActionResult> Kept { get; init; } = [];
}

internal readonly record struct ProcessTargetStamp(ProcessImageStamp Image, string Owner, int Session, uint Integrity);

internal sealed record ProcessPreparation(ProcessPlan? Plan, ProcessOutcome Outcome)
{
    internal ProcessSample? BlockedMember { get; init; }
}

internal interface IProcessActionRuntime
{
    (IProcessTargetHandle? Handle, int ErrorCode) OpenProcess(uint rights, int pid);
    uint WaitExited(IProcessTargetHandle handle, uint milliseconds);
    bool TryReadCreated(IProcessTargetHandle handle, out long created);
    string? ReadImagePath(IProcessTargetHandle handle);
    ProcessProtection ReadProtection(IProcessTargetHandle handle);
    (string? Owner, int? Session, bool? Elevated) ReadCurrentIdentity();
    (string? Owner, int? Session, bool? Elevated) ReadTargetIdentity(IProcessTargetHandle handle);
    (uint? Current, uint? Target) ReadIntegrity(IProcessTargetHandle handle);
    IReadOnlyCollection<string>? ReadSecurityDirectories(CancellationToken token);
    (IDisposable? ImagePin, FileMetadata? Metadata) OpenAndIdentifyImage(IProcessTargetHandle handle, ProcessIdentity id, string path, ProcessMetadata metadata, CancellationToken token);
    nint FindWindow(int pid, CancellationToken token);
    bool IsWindowAliveForPid(nint window, int pid);
    bool IsWindowHung(nint window);
    bool RequestClose(nint window, out int errorCode);
    bool Terminate(IProcessTargetHandle handle, out int errorCode);
}

internal interface IProcessTargetHandle : IDisposable;

internal sealed class WindowsProcessActionRuntime : IProcessActionRuntime
{
    internal static WindowsProcessActionRuntime Instance { get; } = new();

    private sealed class NativeHandle(SafeProcessHandle raw) : IProcessTargetHandle
    {
        internal SafeProcessHandle Raw { get; } = raw;
        public void Dispose() => Raw.Dispose();
    }

    private static SafeProcessHandle Unwrap(IProcessTargetHandle handle) => ((NativeHandle)handle).Raw;

    public (IProcessTargetHandle? Handle, int ErrorCode) OpenProcess(uint rights, int pid)
    {
        var handle = ProcessNative.Open(rights, false, pid);
        if (!handle.IsInvalid) return (new NativeHandle(handle), 0);
        var error = Marshal.GetLastWin32Error();
        handle.Dispose();
        return (null, error);
    }

    public uint WaitExited(IProcessTargetHandle handle, uint milliseconds) => ProcessNative.Wait(Unwrap(handle), milliseconds);

    public bool TryReadCreated(IProcessTargetHandle handle, out long created) =>
        ProcessNative.Times(Unwrap(handle), out created, out _, out _, out _);

    public string? ReadImagePath(IProcessTargetHandle handle) => ProcessNative.ImagePath(Unwrap(handle));
    public ProcessProtection ReadProtection(IProcessTargetHandle handle) => ProcessNative.Protection(Unwrap(handle));

    public (string? Owner, int? Session, bool? Elevated) ReadCurrentIdentity()
    {
        using var current = ProcessNative.Open(ProcessNative.Query, false, Environment.ProcessId);
        return current.IsInvalid ? (null, null, null) : ProcessNative.Identity(current);
    }

    public (string? Owner, int? Session, bool? Elevated) ReadTargetIdentity(IProcessTargetHandle handle) =>
        ProcessNative.Identity(Unwrap(handle));

    public (uint? Current, uint? Target) ReadIntegrity(IProcessTargetHandle handle)
    {
        using var current = ProcessNative.Open(ProcessNative.Query, false, Environment.ProcessId);
        return (current.IsInvalid ? null : ProcessNative.Integrity(current), ProcessNative.Integrity(Unwrap(handle)));
    }

    public IReadOnlyCollection<string>? ReadSecurityDirectories(CancellationToken token) =>
        ProcessSecurity.ReadRegisteredDirectories(token);

    public (IDisposable? ImagePin, FileMetadata? Metadata) OpenAndIdentifyImage(IProcessTargetHandle handle,
        ProcessIdentity id, string path, ProcessMetadata metadata, CancellationToken token)
    {
        var packageDirectory = ProcessKnowledge.IsDefaultWindowsAppsPath(path)
            ? ProcessNative.PackageDirectory(Unwrap(handle)) : null;
        var image = ProcessMetadata.LocalImage.Open(path, token, packageDirectory);
        if (image is null) return (null, null);
        try { return (image, metadata.Read(id, path, token, image)); }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    public nint FindWindow(int pid, CancellationToken token) => ProcessNative.GetWindows(token).GetValueOrDefault(pid);

    public bool IsWindowAliveForPid(nint window, int pid) =>
        ProcessNative.WindowPid(window) == pid && ProcessNative.IsWindowVisible(window);

    public bool IsWindowHung(nint window) => ProcessNative.IsHung(window);

    public bool RequestClose(nint window, out int errorCode)
    {
        var ok = ProcessNative.RequestClose(window);
        errorCode = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }

    public bool Terminate(IProcessTargetHandle handle, out int errorCode)
    {
        var ok = ProcessNative.TerminateProcess(Unwrap(handle), 1);
        errorCode = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }
}

internal sealed class ProcessActions(IProcessInventory inventory, ProcessMetadata metadata, IProcessActionRuntime? runtime = null)
{
    private readonly IProcessActionRuntime _runtime = runtime ?? WindowsProcessActionRuntime.Instance;
    internal const int MaximumTree = 32;

    internal ProcessPreparation Prepare(ProcessSample selected, ProcessAction action,
        CancellationToken token)
    {
        if (!selected.Id.Verified) return new(null, ProcessOutcome.Blocked);
        var state = Capture(selected.Id, action, token);
        if (state.Outcome != ProcessOutcome.Ready) return new(null, state.Outcome);
        var plan = state.Plan!;
        if (!string.Equals(plan.Members[^1].Path, selected.Path, StringComparison.OrdinalIgnoreCase))
            return new(null, ProcessOutcome.Changed);
        var securityDirectories = new Lazy<IReadOnlyCollection<string>?>(() => _runtime.ReadSecurityDirectories(token));
        var targets = new Dictionary<ProcessIdentity, ProcessTargetStamp>(plan.Members.Count);
        var kept = new List<ProcessActionResult>();
        var keptPids = new HashSet<int>();
        // Parents first (the plan lists children first), so a kept member's descendants are kept with it.
        for (var index = plan.Members.Count - 1; index >= 0; index--)
        {
            var member = plan.Members[index];
            var isRoot = index == plan.Members.Count - 1;
            if (!isRoot && keptPids.Contains(member.ParentPid))
            {
                kept.Add(new(member, ProcessOutcome.Blocked));
                keptPids.Add(member.Id.Pid);
                continue;
            }
            var (lease, outcome) = Open(member, action, securityDirectories, token);
            using (lease)
            {
                if (lease is not null) { targets.Add(member.Id, lease.Stamp); continue; }
                // The selected process itself and identity changes still refuse the whole action.
                if (isRoot || outcome == ProcessOutcome.Changed) return new(null, outcome) { BlockedMember = member };
                kept.Add(new(member, outcome));
                keptPids.Add(member.Id.Pid);
            }
        }
        return new(plan with { Targets = targets, Kept = kept }, ProcessOutcome.Ready);
    }

    // 'dispatch' runs the short decision and native request on the same Dispatcher that starts WinCore operations.
    internal async Task<IReadOnlyList<ProcessActionResult>> ExecuteAsync(ProcessPlan plan,
        Func<Func<IReadOnlyList<ProcessActionResult>>, Task<IReadOnlyList<ProcessActionResult>>> dispatch,
        Func<bool> operationsIdle, CancellationToken token)
    {
        var target = plan.Members[^1];
        var state = Capture(plan.Root, plan.Action, token);
        if (state.Outcome != ProcessOutcome.Ready) return [new(target, state.Outcome)];
        if (plan.Targets is not { } approved || !Covers(state.Plan!, plan)) return [new(target, ProcessOutcome.Changed)];

        var securityDirectories = new Lazy<IReadOnlyCollection<string>?>(() => _runtime.ReadSecurityDirectories(token));
        var leases = new List<(ProcessSample Member, TargetLease Lease)>();
        var kept = plan.Kept.ToList();
        var results = new List<ProcessActionResult>();
        try
        {
            // A helper that ended while the person was confirming is done; its own children are still approved by identity.
            foreach (var member in plan.Members.Where(member => approved.ContainsKey(member.Id)))
            {
                if (!state.Live!.Contains(member.Id))
                {
                    results.Add(new(member, ProcessOutcome.AlreadyExited));
                    continue;
                }
                var (lease, outcome) = Open(member, plan.Action, securityDirectories, token);
                if (lease is null)
                {
                    if (outcome != ProcessOutcome.AlreadyExited || member.Id == plan.Root) return [new(member, outcome)];
                    results.Add(new(member, outcome));
                    continue;
                }
                leases.Add((member, lease));
                if (approved[member.Id] != lease.Stamp) return [new(member, ProcessOutcome.Changed)];
            }
            if (plan.Action == ProcessAction.Tree)
            {
                var last = Capture(plan.Root, plan.Action, token);
                if (last.Outcome != ProcessOutcome.Ready) return [new(target, last.Outcome)];
                if (!Covers(last.Plan!, plan)) return [new(target, ProcessOutcome.Changed)];
            }
            token.ThrowIfCancellationRequested();
            var ended = await EndAsync([.. leases]).ConfigureAwait(false);
            // Nothing was ended: the reason stands alone.
            if (!ended.Any(result => Gone(result) || result.Outcome == ProcessOutcome.Unconfirmed)) return [.. ended, .. plan.Kept];
            results.AddRange(ended);

            // Apps such as Electron replace helpers while they are being ended. The leases keep every ended PID reserved,
            // so a child found under one was born inside the approved tree. Three rounds bound a tree that keeps growing.
            for (var round = 0; round < 3 && plan.Action == ProcessAction.Tree && !token.IsCancellationRequested &&
                results.Any(result => result.Target.Id == plan.Root && Gone(result)); round++)
            {
                var late = LateMembers();
                if (late.Count == 0) break;
                var batch = new List<(ProcessSample Member, TargetLease Lease)>();
                var refused = new HashSet<int>();
                try
                {
                    // Parents first, so what a refused process started is kept with it, as in the preparation.
                    foreach (var member in late)
                    {
                        var below = refused.Contains(member.ParentPid);
                        var (lease, outcome) = below ? (null, ProcessOutcome.Blocked) : Open(member, plan.Action, securityDirectories, token);
                        if (lease is not null)
                        {
                            leases.Add((member, lease));
                            batch.Insert(0, (member, lease));
                        }
                        else if (outcome != ProcessOutcome.AlreadyExited)
                        {
                            refused.Add(member.Id.Pid);
                            kept.Add(new(member, outcome));
                        }
                    }
                }
                catch (OperationCanceledException) { break; } // What already ended is still reported.
                if (batch.Count > 0) results.AddRange(await EndAsync(batch).ConfigureAwait(false));
            }
            return [.. results, .. kept];
        }
        finally
        {
            foreach (var (_, lease) in leases) lease.Dispose();
        }

        static bool Gone(ProcessActionResult result) => result.Outcome is ProcessOutcome.Terminated or ProcessOutcome.AlreadyExited;

        // Only the program the person confirmed: anything else it managed to start meanwhile was never shown to them.
        List<ProcessSample> LateMembers()
        {
            ProcessFrame frame;
            try { frame = inventory.Read(token, includeWindows: false); }
            catch (Exception error) when (error is Win32Exception or OperationCanceledException) { return []; }
            if (!frame.Complete) return [];
            var hierarchy = new ProcessHierarchy(frame.Samples);
            var images = ApprovedImages(plan);
            var known = results.Concat(kept).Select(result => result.Target.Id).ToHashSet();
            var parents = new Queue<ProcessSample>(leases.Select(pair => pair.Member)
                .Where(member => results.Any(result => result.Target.Id == member.Id && Gone(result))));
            var late = new List<ProcessSample>();
            while (parents.TryDequeue(out var parent))
                foreach (var child in hierarchy.Children(parent))
                {
                    if (late.Count >= MaximumTree || child.Path is null || !images.Contains(child.Path) || !known.Add(child.Id)) continue;
                    late.Add(child);
                    parents.Enqueue(child);
                }
            return late;
        }

        async Task<IReadOnlyList<ProcessActionResult>> EndAsync(IReadOnlyList<(ProcessSample Member, TargetLease Lease)> batch)
        {
            var requests = await dispatch(() =>
            {
                if (token.IsCancellationRequested) return [new(batch[^1].Member, ProcessOutcome.Cancelled)];
                if (!operationsIdle()) return [new(batch[^1].Member, ProcessOutcome.Busy)];
                // Refuse before the first action if any view of the bound handles has changed. Having ended is not a change.
                foreach (var (member, lease) in batch)
                    if (RecheckLease(lease, member) is var eligibility and not (ProcessOutcome.Ready or ProcessOutcome.AlreadyExited))
                        return [new(member, eligibility)];

                var requested = new List<ProcessActionResult>(batch.Count);
                var proceed = true;
                foreach (var (member, lease) in batch)
                {
                    var outcome = proceed ? Request(lease, member, plan.Action) : ProcessOutcome.Skipped;
                    // Ending one helper often takes others with it; that must not spare the rest of the tree.
                    proceed &= outcome is ProcessOutcome.Unconfirmed or ProcessOutcome.AlreadyExited;
                    requested.Add(new(member, outcome));
                }
                return requested;
            }).ConfigureAwait(false);

            // Waiting for real exit is bounded and happens after the dispatch, including on navigation away.
            return await Task.WhenAll(requests.Select(result => result.Outcome == ProcessOutcome.Unconfirmed
                ? WatchAsync(result, batch.First(pair => pair.Member.Id == result.Target.Id).Lease.Handle, plan.Action)
                : Task.FromResult(result))).ConfigureAwait(false);
        }
    }

    private (ProcessPlan? Plan, ProcessOutcome Outcome, HashSet<ProcessIdentity>? Live) Capture(ProcessIdentity id, ProcessAction action,
        CancellationToken token, int attempts = 4)
    {
        ProcessFrame frame;
        try { frame = inventory.Read(token, includeWindows: false); }
        catch (Win32Exception) { return (null, ProcessOutcome.Failed, null); }
        if (!frame.Complete) return (null, ProcessOutcome.Blocked, null);
        var root = frame.Samples.FirstOrDefault(p => p.Id.Pid == id.Pid);
        if (root is null) return (null, ProcessOutcome.AlreadyExited, null);
        if (root.Id != id) return (null, root.Id.Verified ? ProcessOutcome.Changed : ProcessOutcome.AccessDenied, null);
        var members = action == ProcessAction.Tree ? new ProcessHierarchy(frame.Samples).Plan(root, MaximumTree) : [root];
        if (members is null)
        {
            // A child caught while starting or ending has no readable identity yet; a moment later it has one or is gone.
            if (attempts <= 1) return (null, ProcessOutcome.Blocked, null);
            token.WaitHandle.WaitOne(50);
            token.ThrowIfCancellationRequested();
            return Capture(id, action, token, attempts - 1);
        }
        var byPid = new Dictionary<int, ProcessSample>(frame.Samples.Count);
        foreach (var sample in frame.Samples)
            if (!byPid.TryAdd(sample.Id.Pid, sample)) return (null, ProcessOutcome.Blocked, null);
        // Protect the launcher chain too. Stop at a demonstrably newer use of a PID.
        var ancestors = new HashSet<int>();
        if (byPid.TryGetValue(Environment.ProcessId, out var own))
        {
            while (byPid.TryGetValue(own.ParentPid, out var parent) &&
                (!parent.Id.Verified || !own.Id.Verified || parent.Id.Created <= own.Id.Created) &&
                ancestors.Add(parent.Id.Pid))
                own = parent;
        }
        foreach (var member in members)
        {
            if (ancestors.Contains(member.Id.Pid)) return (null, ProcessOutcome.Blocked, null);
            var current = member;
            while (byPid.TryGetValue(current.ParentPid, out var parent) && ProcessHierarchy.IsChild(parent, current))
            {
                if (parent.Id.Pid == Environment.ProcessId || ProtectedExecutable(parent.Executable))
                    return (null, ProcessOutcome.Blocked, null);
                current = parent;
            }
        }
        return (new(action, id, members), ProcessOutcome.Ready, frame.Samples.Select(sample => sample.Id).ToHashSet());
    }

    /// <summary>Whether everything in the tree now was approved: the listed identities, or a helper of the same program that
    /// one of them started since. A reused PID, another program or a changed image is never covered.</summary>
    internal static bool Covers(ProcessPlan current, ProcessPlan approved)
    {
        if (current.Root != approved.Root || current.Action != approved.Action) return false;
        var listed = approved.Members.ToDictionary(member => member.Id);
        var images = ApprovedImages(approved);
        return current.Members.All(member => listed.TryGetValue(member.Id, out var known)
            ? (known.ParentPid, known.Path) == (member.ParentPid, member.Path)
            : approved.Action == ProcessAction.Tree && member.Path is { } path && images.Contains(path));
    }

    private static HashSet<string> ApprovedImages(ProcessPlan plan)
    {
        var kept = plan.Kept.Select(result => result.Target.Id).ToHashSet();
        return plan.Members.Where(member => member.Path is not null && !kept.Contains(member.Id))
            .Select(member => member.Path!).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    internal static bool ProtectedExecutable(string name) =>
        name.StartsWith("WinCore", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("SensorHost.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("PortableUpdater.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("MsMpEng.exe", StringComparison.OrdinalIgnoreCase);

    internal static ProcessOutcome Decide(ProcessSample member, string? livePath, ProcessProtection protection,
        (string? Owner, int? Session, bool? Elevated) current, (string? Owner, int? Session, bool? Elevated) target)
    {
        if (protection == ProcessProtection.Restricted) return ProcessOutcome.AccessDenied;
        if (!member.Id.Verified || protection != ProcessProtection.Candidate) return ProcessOutcome.Blocked;
        if (current.Owner is null || current.Session is null || target.Owner is null ||
            target.Session is null || target.Elevated is null) return ProcessOutcome.AccessDenied;
        if (target.Owner != current.Owner) return ProcessOutcome.DifferentOwner;
        // Session 0 hosts services; another interactive session of the same user is still that user's process.
        if (target.Session == 0) return ProcessOutcome.DifferentSession;
        // Elevation is only an obstacle when WinCore itself is not elevated: Windows would deny it anyway.
        if (target.Elevated == true && current.Elevated != true) return ProcessOutcome.ElevatedTarget;
        if (member.Id.Pid == Environment.ProcessId || member.IsMemoryCompression ||
            ProtectedExecutable(member.Executable) || ProcessKnowledge.IsWindowsPath(livePath))
            return ProcessOutcome.Blocked;
        if (member.Path is null || livePath is null) return ProcessOutcome.ImageUnverified;
        if (!string.Equals(member.Path, livePath, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileName(livePath), member.Executable, StringComparison.OrdinalIgnoreCase))
            return ProcessOutcome.Changed;
        return ProcessOutcome.Ready;
    }

    private ProcessOutcome Recheck(IProcessTargetHandle handle, ProcessSample member, out ProcessTargetStamp stamp)
    {
        stamp = default;
        var wait = _runtime.WaitExited(handle, 0);
        if (wait == 0) return ProcessOutcome.AlreadyExited;
        if (wait != ProcessNative.Pending || !_runtime.TryReadCreated(handle, out var created))
            return ProcessOutcome.AccessDenied;
        if (created != member.Id.Created) return ProcessOutcome.Changed;
        var identity = _runtime.ReadTargetIdentity(handle);
        var decision = Decide(member, _runtime.ReadImagePath(handle), _runtime.ReadProtection(handle),
            _runtime.ReadCurrentIdentity(), identity);
        if (decision != ProcessOutcome.Ready) return decision;
        var (own, target) = _runtime.ReadIntegrity(handle);
        // High integrity (0x3000) is fine at or below the own level; System integrity (0x4000) is never a target.
        if (own is null || target is null || target >= 0x4000 || target > own) return ProcessOutcome.IntegrityMismatch;
        stamp = new(default, identity.Owner!, identity.Session!.Value, target.Value);
        return ProcessOutcome.Ready;
    }

    private ProcessOutcome RecheckLease(TargetLease lease, ProcessSample member)
    {
        var outcome = Recheck(lease.Handle, member, out var stamp);
        if (outcome != ProcessOutcome.Ready) return outcome;
        return lease.Stamp == (stamp with { Image = lease.Stamp.Image }) ? ProcessOutcome.Ready : ProcessOutcome.Changed;
    }

    internal (ProcessOutcome Close, ProcessOutcome Terminate) CheckTarget(ProcessSample member, CancellationToken token)
    {
        var securityDirectories = new Lazy<IReadOnlyCollection<string>?>(() => _runtime.ReadSecurityDirectories(token));
        var (terminate, terminateOutcome) = Open(member, ProcessAction.Terminate, securityDirectories, token);
        using (terminate)
        {
            // The same successful query authorizes evaluation of the window. If terminate
            // access was denied, the less privileged close action can still be evaluated.
            if (terminate is not null) return (CheckWindow(terminate, member, token), terminateOutcome);
            if (terminateOutcome != ProcessOutcome.AccessDenied) return (terminateOutcome, terminateOutcome);
            var (close, closeOutcome) = Open(member, ProcessAction.Close, securityDirectories, token);
            using (close) return (closeOutcome, closeOutcome is ProcessOutcome.ElevatedTarget or ProcessOutcome.IntegrityMismatch or
                    ProcessOutcome.DifferentOwner or ProcessOutcome.DifferentSession or ProcessOutcome.Blocked
                        ? closeOutcome : terminateOutcome);
        }
    }

    private ProcessOutcome CheckWindow(TargetLease lease, ProcessSample member, CancellationToken token)
    {
        lease.Window = _runtime.FindWindow(member.Id.Pid, token);
        if (lease.Window == 0) return ProcessOutcome.NoWindow;
        return _runtime.IsWindowHung(lease.Window) ? ProcessOutcome.Unresponsive : ProcessOutcome.Ready;
    }

    private (TargetLease? Lease, ProcessOutcome Outcome) Open(ProcessSample member, ProcessAction action,
        Lazy<IReadOnlyCollection<string>?> securityDirectories, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var rights = ProcessNative.Query | ProcessNative.Synchronize | (action == ProcessAction.Close ? 0 : ProcessNative.TerminateRight);
        var (handle, error) = _runtime.OpenProcess(rights, member.Id.Pid);
        if (handle is null) return (null, error == 87 ? ProcessOutcome.AlreadyExited : NativeError(error));
        var lease = new TargetLease(handle);
        var keep = false;
        try
        {
            var eligible = Recheck(handle, member, out var stamp);
            if (eligible != ProcessOutcome.Ready) return (null, eligible);
            if (securityDirectories.Value is not { } registered) return (null, ProcessOutcome.SecurityUnverified);
            if (ProcessSecurity.IsSecurityDirectory(member.Path!, registered)) return (null, ProcessOutcome.SecurityComponent);
            var (imagePin, fileMeta) = _runtime.OpenAndIdentifyImage(handle, member.Id, member.Path!, metadata, token);
            lease.Image = imagePin;
            if (lease.Image is null || fileMeta is null) return (null, ProcessOutcome.ImageUnverified);
            if (ProcessSecurity.IsKnownSecurityProduct(fileMeta)) return (null, ProcessOutcome.SecurityComponent);
            if (!ProcessKnowledge.HasExpectedDesktopPublisher(member.Executable, fileMeta))
                return (null, ProcessOutcome.ImageUnverified);

            lease.Stamp = stamp with { Image = fileMeta.Stamp };
            if (action == ProcessAction.Close && CheckWindow(lease, member, token) is var window && window != ProcessOutcome.Ready)
                return (null, window);
            keep = true;
            return (lease, ProcessOutcome.Ready);
        }
        finally
        {
            if (!keep) lease.Dispose();
        }
    }

    private ProcessOutcome Request(TargetLease lease, ProcessSample member, ProcessAction action)
    {
        var outcome = RecheckLease(lease, member);
        if (outcome != ProcessOutcome.Ready) return outcome;
        int error;
        if (action == ProcessAction.Close)
        {
            if (!_runtime.IsWindowAliveForPid(lease.Window, member.Id.Pid))
                return ProcessOutcome.NoWindow;
            if (_runtime.IsWindowHung(lease.Window)) return ProcessOutcome.Unresponsive;
            if (_runtime.RequestClose(lease.Window, out error)) return ProcessOutcome.Unconfirmed;
        }
        else if (_runtime.Terminate(lease.Handle, out error)) return ProcessOutcome.Unconfirmed;
        // Windows answers "access denied" for a process that is already on its way out, even with the right granted.
        return _runtime.WaitExited(lease.Handle, error == 5 ? 250u : 0) == 0 ? ProcessOutcome.AlreadyExited : NativeError(error);
    }

    private static ProcessOutcome NativeError(int error) => error switch
    {
        5 => ProcessOutcome.AccessDenied,
        _ => ProcessOutcome.Failed
    };

    private async Task<ProcessActionResult> WatchAsync(ProcessActionResult result, IProcessTargetHandle handle,
        ProcessAction action)
    {
        for (var i = 0; i < 16; i++)
        {
            if (_runtime.WaitExited(handle, 0) == 0)
                return result with { Outcome = action == ProcessAction.Close ? ProcessOutcome.Closed : ProcessOutcome.Terminated };
            await Task.Delay(125).ConfigureAwait(false);
        }
        return result;
    }

    private sealed class TargetLease(IProcessTargetHandle handle) : IDisposable
    {
        internal IProcessTargetHandle Handle { get; } = handle;
        internal IDisposable? Image { get; set; }
        internal nint Window { get; set; }
        internal ProcessTargetStamp Stamp { get; set; }
        public void Dispose()
        {
            Image?.Dispose();
            Handle.Dispose();
        }
    }
}
