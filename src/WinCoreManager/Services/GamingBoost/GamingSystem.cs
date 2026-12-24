using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>A failure explained by a localization key.</summary>
internal sealed class GamingBoostException(string reasonKey, Exception? inner = null) : Exception(reasonKey, inner)
{
    internal string ReasonKey { get; } = reasonKey;
}

internal sealed record PowerPlanChoice(Guid Id, string Name);

/// <summary>A program with a window, offered when the user picks a process or an app to close.</summary>
internal sealed record RunningApp(ProcessIdentity Id, string Path)
{
    internal string Executable => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// One running process, held open. While the handle lives Windows cannot give its number to another process, so every
/// later read or change reaches the same program.
/// </summary>
internal interface IGameProcess : IDisposable
{
    ProcessIdentity Id { get; }
    string Path { get; }
    bool HasExited { get; }
    /// <summary>Completes when the process ends. It waits on the handle and does not poll.</summary>
    Task WaitForExitAsync(CancellationToken cancellation);
    ProcessPriorityClass? Priority { get; }
    /// <summary>False when Windows or the game refuses the change.</summary>
    bool TrySetPriority(ProcessPriorityClass priority);
}

/// <summary>The few things a session reads or changes in Windows. Tests replace it, so they never touch the real settings.</summary>
internal interface IGamingSystem
{
    IReadOnlyList<PowerPlanChoice> PowerPlans();
    Guid ActivePlan();
    /// <summary>Changes the plan only when the current one is still <paramref name="before"/>.</summary>
    void SetPlan(Guid before, Guid after);
    IGameProcess? Find(string executable);
    IGameProcess? Open(ProcessIdentity id);
    /// <summary>The process that owns a window, to see whether it is a game.</summary>
    IGameProcess? Front(int pid) => null;
    /// <summary>Programs Windows itself has marked as games (Game Bar list).</summary>
    IReadOnlyCollection<string> WindowsGames() => [];
    IReadOnlyList<RunningApp> Apps(CancellationToken cancellation);
    Task<ProcessOutcome> CloseAsync(string executable, CancellationToken cancellation);
    void Launch(LibraryGame game);
}

internal sealed class WindowsGamingSystem : IGamingSystem
{
    private readonly Lazy<(WindowsProcessInventory Inventory, ProcessActions Actions)> _processes = new(() =>
    {
        var inventory = new WindowsProcessInventory();
        return (inventory, new ProcessActions(inventory, new ProcessMetadata()));
    });
    private static readonly TweakAddress ActivePlanAddress = new(TweakSetting.ActivePlan);

    public IReadOnlyList<PowerPlanChoice> PowerPlans() =>
        WindowsPowerSettings.Read(ActivePlanAddress).Choices.Select(choice => new PowerPlanChoice(choice.Value.Plan!.Value, choice.Label)).ToArray();

    public Guid ActivePlan() => WindowsPowerSettings.ReadActivePlan();

    public void SetPlan(Guid before, Guid after) => WindowsPowerSettings.Write(ActivePlanAddress, TweakValue.ForPlan(before), TweakValue.ForPlan(after));

    public IGameProcess? Find(string executable)
    {
        var name = Path.GetFileName(executable);
        IGameProcess? oldest = null;
        foreach (var pid in Pids(name))
        {
            if (GameProcess.Open(pid) is not { } process) continue;
            // A game that starts copies of itself is followed through its first process.
            if (IsSameFile(process.Path, executable) && (oldest is null || process.Id.Created < oldest.Id.Created))
            {
                oldest?.Dispose();
                oldest = process;
            }
            else process.Dispose();
        }
        return oldest;
    }

    public IGameProcess? Front(int pid)
    {
        if (pid == 0 || pid == Environment.ProcessId || GameProcess.Open(pid) is not { } process) return null;
        if (!ProcessKnowledge.IsWindowsPath(process.Path)) return process;
        process.Dispose();
        return null;
    }

    // Read only. Windows keeps here the executables it treats as games, including the ones the user marked in Game Bar.
    public IReadOnlyCollection<string> WindowsGames()
    {
        var games = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var children = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
            foreach (var name in children?.GetSubKeyNames() ?? [])
            {
                using var key = children!.OpenSubKey(name);
                if (key?.GetValue("MatchedExeFullPath") is string path) games.Add(path);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            DiagnosticTrace.Operation("gamingboost.windowsgames", error, "Windows game list not read");
        }
        return games;
    }

    public IGameProcess? Open(ProcessIdentity id)
    {
        if (!id.Verified || GameProcess.Open(id.Pid) is not { } process) return null;
        if (process.Id == id) return process;
        process.Dispose();
        return null;
    }

    public IReadOnlyList<RunningApp> Apps(CancellationToken cancellation)
    {
        var apps = new List<RunningApp>();
        foreach (var pid in ProcessNative.GetWindows(cancellation).Keys)
        {
            if (pid == Environment.ProcessId) continue;
            using var process = GameProcess.Open(pid);
            if (process is not null && !ProcessKnowledge.IsWindowsPath(process.Path)) apps.Add(new(process.Id, process.Path));
        }
        return apps;
    }

    // The checks and the polite close request are the ones Process Monitor uses: same user, never Windows, security or WinCore programs.
    public async Task<ProcessOutcome> CloseAsync(string executable, CancellationToken cancellation)
    {
        var (inventory, actions) = _processes.Value;
        var windows = ProcessNative.GetWindows(cancellation);
        var targets = inventory.Read(cancellation, includeWindows: false).Samples
            .Where(sample => string.Equals(sample.Executable, executable, StringComparison.OrdinalIgnoreCase) && windows.ContainsKey(sample.Id.Pid)).ToArray();
        var outcome = ProcessOutcome.NoWindow;
        foreach (var target in targets)
        {
            var prepared = actions.Prepare(target, ProcessAction.Close, cancellation);
            var result = prepared.Plan is null ? prepared.Outcome
                : (await actions.ExecuteAsync(prepared.Plan, request => Task.FromResult(request()), () => true, cancellation).ConfigureAwait(false))[0].Outcome;
            if (result == ProcessOutcome.AlreadyExited) result = ProcessOutcome.Closed;
            // One window left open is what the user needs to know.
            if (outcome is ProcessOutcome.NoWindow or ProcessOutcome.Closed) outcome = result;
        }
        return outcome;
    }

    public void Launch(LibraryGame game)
    {
        if (GameLibrary.LaunchAddress(game) is { } address)
        {
            if (!WindowsExternalNavigation.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true }))
                throw new GamingBoostException("GamingBoost.Session.Error.Store");
            return;
        }
        if (game.Executable is not { } executable || !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(executable))
            throw new GamingBoostException("GamingBoost.Session.Error.Executable");
        try
        {
            var folder = Path.GetDirectoryName(executable)!;
            // An elevated WinCore never passes its rights on to a game.
            using var process = WindowsSessionCapabilities.IsAdministrator
                ? WindowsSessionCapabilities.LaunchStandardProcess(executable, "", folder)
                : Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true, WorkingDirectory = folder });
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException or ArgumentException or UnauthorizedAccessException)
        {
            throw new GamingBoostException("GamingBoost.Session.Error.Launch", error);
        }
    }

    /// <summary>Opens one official Settings page for what has no documented way to be changed by a program.</summary>
    internal static bool OpenSettings(string page) =>
        page is "gaming-gamemode" or "display-advancedgraphics" or "powersleep" &&
        WindowsExternalNavigation.Start(new ProcessStartInfo("ms-settings:" + page) { UseShellExecute = true });

    private static List<int> Pids(string executable)
    {
        var pids = new List<int>();
        using var snapshot = ProcessNative.Snapshot(2, 0);
        var entry = ProcessNative.Entry.New();
        if (snapshot.IsInvalid || !ProcessNative.First(snapshot, ref entry)) return pids;
        do
        {
            if (string.Equals(entry.Executable, executable, StringComparison.OrdinalIgnoreCase)) pids.Add((int)entry.Pid);
        }
        while (ProcessNative.Next(snapshot, ref entry));
        return pids;
    }

    // Windows reports the real path; the library may have been reached through a junction.
    private static bool IsSameFile(string running, string executable) =>
        GameLibrary.SamePath(running, executable) || Uninstaller.ResidueFileGuard.ResolveLocalDirectory(Path.GetDirectoryName(executable)!) is { } folder &&
        GameLibrary.SamePath(running, Path.Combine(folder, Path.GetFileName(executable)));

    private sealed class GameProcess : IGameProcess
    {
        private const uint SetInformation = 0x0200;
        private readonly SafeProcessHandle _handle;

        private GameProcess(SafeProcessHandle handle, ProcessIdentity id, string path) => (_handle, Id, Path) = (handle, id, path);

        public ProcessIdentity Id { get; }
        public string Path { get; }
        public bool HasExited => ProcessNative.Wait(_handle, 0) != ProcessNative.Pending;

        internal static GameProcess? Open(int pid)
        {
            var handle = ProcessNative.Open(ProcessNative.Query | ProcessNative.Synchronize, false, pid);
            if (!handle.IsInvalid && ProcessNative.Times(handle, out var created, out _, out _, out _) &&
                ProcessNative.Wait(handle, 0) == ProcessNative.Pending && ProcessNative.ImagePath(handle) is { } path)
                return new(handle, new(pid, created), path);
            handle.Dispose();
            return null;
        }

        public async Task WaitForExitAsync(CancellationToken cancellation)
        {
            var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var signal = new ManualResetEvent(false);
            signal.SafeWaitHandle.Dispose();
            signal.SafeWaitHandle = new SafeWaitHandle(_handle.DangerousGetHandle(), ownsHandle: false);
            var wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => ended.TrySetResult(), null, Timeout.Infinite, executeOnlyOnce: true);
            try { await ended.Task.WaitAsync(cancellation).ConfigureAwait(false); }
            finally { wait.Unregister(null); }
        }

        public ProcessPriorityClass? Priority => ProcessNative.GetPriorityClass(_handle) is var value and not 0 ? (ProcessPriorityClass)value : null;

        public bool TrySetPriority(ProcessPriorityClass priority)
        {
            if (priority is ProcessPriorityClass.RealTime || ProcessNative.Protection(_handle) != ProcessProtection.Candidate) return false;
            // The first handle keeps the process number reserved, so this opens the same process.
            using var writable = ProcessNative.Open(ProcessNative.Query | SetInformation, false, Id.Pid);
            return !writable.IsInvalid && ProcessNative.SetPriorityClass(writable, (uint)priority) && Priority == priority;
        }

        public void Dispose() => _handle.Dispose();
    }
}
