using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WinCoreManager.Services.Tools;

internal enum PowerAction { ShutDown, Restart, Sleep, Hibernate, SignOut, Lock }

internal enum PowerSupport { Available, NotSupported, HibernationOff, NotAllowed }

/// <summary>Waiting for the time, warning before it, or waiting for an operation of WinCore to end.</summary>
internal enum PowerStage { Idle, Waiting, Warning, Postponed, Running }

/// <summary>How the last schedule ended.</summary>
internal enum PowerEnd { None, Requested, Cancelled, Missed, StillBusy, Failed }

internal interface IPowerSystem
{
    DateTimeOffset UtcNow { get; }
    /// <summary>Milliseconds since Windows started. They keep counting while the computer sleeps and ignore changes to the clock.</summary>
    long Ticks { get; }
    TimeZoneInfo Zone { get; }
    PowerSupport Support(PowerAction action);
    /// <summary>Zero when Windows accepted the request, or its error.</summary>
    int Run(PowerAction action);
    void KeepAwake(bool on);
}

/// <summary>
/// One power action for later, kept only in memory. It counts nothing by itself: whoever owns it calls <see cref="Tick"/>. It always warns before
/// acting, never runs late and never asks Windows to force programs to close.
/// </summary>
internal sealed class PowerSchedule(IPowerSystem system, Func<bool> busy)
{
    internal static readonly TimeSpan Shortest = TimeSpan.FromMinutes(1), Longest = TimeSpan.FromHours(24);
    internal static readonly TimeSpan WarningTime = TimeSpan.FromSeconds(60), ShortestWarning = TimeSpan.FromSeconds(15);
    /// <summary>Beyond this the moment has passed: the computer was asleep or its clock moved.</summary>
    internal static readonly TimeSpan Late = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan LongestPostponement = TimeSpan.FromHours(2);

    private long _ticks;
    private long _postponedAt;

    internal PowerAction Action { get; private set; }
    internal PowerStage Stage { get; private set; }
    internal PowerEnd End { get; private set; }
    internal int Error { get; private set; }
    /// <summary>The moment chosen as a time of day. Null for a duration, which does not follow the clock.</summary>
    internal DateTimeOffset? Moment { get; private set; }
    internal bool IsActive => Stage != PowerStage.Idle;
    internal event Action? Changed;

    internal TimeSpan Remaining => Stage switch
    {
        PowerStage.Waiting when Moment is { } moment => moment - system.UtcNow,
        PowerStage.Waiting or PowerStage.Warning => TimeSpan.FromMilliseconds(_ticks - system.Ticks),
        _ => TimeSpan.Zero,
    };

    /// <summary>When the action is expected, on the clock of the computer.</summary>
    internal DateTimeOffset Expected => TimeZoneInfo.ConvertTime(system.UtcNow + Remaining, system.Zone);

    internal bool Start(PowerAction action, TimeSpan after)
    {
        if (after < Shortest || after > Longest) return false;
        return Begin(action, null, system.Ticks + (long)after.TotalMilliseconds);
    }

    internal bool Start(PowerAction action, TimeOnly time) => Next(time, system.UtcNow, system.Zone) is { } moment && Begin(action, moment, 0);

    private bool Begin(PowerAction action, DateTimeOffset? moment, long ticks)
    {
        if (IsActive || system.Support(action) != PowerSupport.Available) return false;
        (Action, Moment, _ticks, End, Error) = (action, moment, ticks, PowerEnd.None, 0);
        system.KeepAwake(true);
        Move(PowerStage.Waiting);
        return true;
    }

    /// <summary>The next time the clock shows this hour. Null when it does not exist that day because the clock is put forward.</summary>
    internal static DateTimeOffset? Next(TimeOnly time, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        for (var day = 0; day < 2; day++)
        {
            var wanted = DateOnly.FromDateTime(local.DateTime).AddDays(day).ToDateTime(time);
            if (zone.IsInvalidTime(wanted))
            {
                if (wanted > local.DateTime) return null;
                continue;
            }
            // An hour that happens twice counts the first time, which has the larger offset, unless that one has passed.
            TimeSpan[] offsets = zone.IsAmbiguousTime(wanted) ? [.. zone.GetAmbiguousTimeOffsets(wanted).OrderDescending()] : [zone.GetUtcOffset(wanted)];
            foreach (var offset in offsets)
                if (new DateTimeOffset(wanted, offset) is var moment && moment > now) return moment;
        }
        return null;
    }

    internal void Cancel() { if (Stage != PowerStage.Running) Finish(PowerEnd.Cancelled); }

    /// <summary>Looks at the time once. Called every second while there is a schedule.</summary>
    internal async Task Tick()
    {
        switch (Stage)
        {
            case PowerStage.Waiting:
                if (Remaining is var left && left < -Late) Finish(PowerEnd.Missed);
                else if (left <= WarningTime) Warn(left);
                break;
            case PowerStage.Warning when Remaining < -Late:
                Finish(PowerEnd.Missed);
                break;
            case PowerStage.Warning when Remaining <= TimeSpan.Zero:
                if (!Blocked()) await RunAsync();
                else
                {
                    if (_postponedAt == 0) _postponedAt = system.Ticks;
                    Move(PowerStage.Postponed);
                }
                break;
            case PowerStage.Postponed:
                if (system.Ticks - _postponedAt > LongestPostponement.TotalMilliseconds) Finish(PowerEnd.StillBusy);
                // Whoever is there gets the whole warning again.
                else if (!Blocked()) Warn(WarningTime);
                break;
        }
    }

    // Locking interrupts nothing.
    private bool Blocked() => Action != PowerAction.Lock && busy();

    private void Warn(TimeSpan left)
    {
        _ticks = system.Ticks + (long)Math.Clamp(left.TotalMilliseconds, ShortestWarning.TotalMilliseconds, WarningTime.TotalMilliseconds);
        Move(PowerStage.Warning);
    }

    private async Task RunAsync()
    {
        Move(PowerStage.Running);
        // Sleeping only returns when the computer wakes up.
        var error = await Task.Run(() => system.Run(Action));
        Error = error;
        Finish(error == 0 ? PowerEnd.Requested : PowerEnd.Failed);
    }

    private void Move(PowerStage stage)
    {
        Stage = stage;
        Changed?.Invoke();
    }

    private void Finish(PowerEnd end)
    {
        if (Stage == PowerStage.Idle) return;
        End = end;
        _postponedAt = 0;
        system.KeepAwake(false);
        Move(PowerStage.Idle);
    }
}

internal sealed class WindowsPowerSystem : IPowerSystem
{
    private const int NotAllAssigned = 1300;

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    public long Ticks => Environment.TickCount64;
    public TimeZoneInfo Zone
    {
        // The person can change the time zone while the app runs.
        get { TimeZoneInfo.ClearCachedData(); return TimeZoneInfo.Local; }
    }

    public PowerSupport Support(PowerAction action)
    {
        if (action is PowerAction.Lock or PowerAction.SignOut) return PowerSupport.Available;
        if (action is PowerAction.Sleep or PowerAction.Hibernate)
        {
            if (!GetPwrCapabilities(out var power)) return PowerSupport.NotSupported;
            // SetSuspendState is for S1 to S3. A computer with Modern Standby has none of them.
            if (action == PowerAction.Sleep && power.S1 + power.S2 + power.S3 == 0 || action == PowerAction.Hibernate && power.S4 == 0) return PowerSupport.NotSupported;
            if (action == PowerAction.Hibernate && power.HibernationFile == 0) return PowerSupport.HibernationOff;
        }
        return Privileged(() => 0) == 0 ? PowerSupport.Available : PowerSupport.NotAllowed;
    }

    public int Run(PowerAction action)
    {
        const uint planned = 0x80000000; // SHTDN_REASON_FLAG_PLANNED, with no other reason.
        return action switch
        {
            PowerAction.ShutDown or PowerAction.Restart => Privileged(() => Result(ExitWindowsEx(ExitFlags(action), planned))),
            PowerAction.SignOut => Result(ExitWindowsEx(ExitFlags(action), planned)),
            PowerAction.Sleep => Privileged(() => Result(SetSuspendState(false, false, false))),
            PowerAction.Hibernate => Privileged(() => Result(SetSuspendState(true, false, false))),
            _ => Result(LockWorkStation()),
        };
        static int Result(bool accepted) => accepted ? 0 : Marshal.GetLastPInvokeError() is var error && error != 0 ? error : 1;
    }

    /// <summary>EWX_POWEROFF, EWX_REBOOT or EWX_LOGOFF. Never EWX_FORCE or EWX_FORCEIFHUNG, so programs can still ask to save.</summary>
    internal static uint ExitFlags(PowerAction action) => action switch { PowerAction.ShutDown => 0x8, PowerAction.Restart => 0x2, _ => 0 };

    public void KeepAwake(bool on)
    {
        const uint continuous = 0x80000000, system = 0x1;
        _ = SetThreadExecutionState(on ? continuous | system : continuous);
    }

    /// <summary>Turns the shutdown privilege on only while <paramref name="request"/> runs.</summary>
    private static int Privileged(Func<int> request)
    {
        const uint query = 0x8, adjust = 0x20, enabled = 0x2;
        if (!OpenProcessToken(GetCurrentProcess(), query | adjust, out var token)) return Marshal.GetLastPInvokeError();
        using (token)
        {
            if (!LookupPrivilegeValueW(null, "SeShutdownPrivilege", out var id)) return Marshal.GetLastPInvokeError();
            var wanted = new Privileges { Count = 1, Id = id, Attributes = enabled };
            if (!AdjustTokenPrivileges(token, false, in wanted, (uint)Marshal.SizeOf<Privileges>(), out var before, out _)) return Marshal.GetLastPInvokeError();
            if (Marshal.GetLastPInvokeError() == NotAllAssigned) return NotAllAssigned;
            try { return request(); }
            finally { if (before.Count > 0) _ = AdjustTokenPrivileges(token, false, in before, (uint)Marshal.SizeOf<Privileges>(), out _, out _); }
        }
    }

    // SYSTEM_POWER_CAPABILITIES, winnt.h. All fields before BatteryScale are 1-byte values.
    [StructLayout(LayoutKind.Explicit, Size = 76)]
    private struct PowerCapabilities
    {
        [FieldOffset(3)] internal byte S1;
        [FieldOffset(4)] internal byte S2;
        [FieldOffset(5)] internal byte S3;
        [FieldOffset(6)] internal byte S4;
        [FieldOffset(8)] internal byte HibernationFile;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Privileges
    {
        internal uint Count;
        internal long Id;
        internal uint Attributes;
    }

    [DllImport("powrprof.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool GetPwrCapabilities(out PowerCapabilities capabilities);

    [DllImport("powrprof.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool wakeupEventsDisabled);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ExitWindowsEx(uint flags, uint reason);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint SetThreadExecutionState(uint state);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(nint process, uint access, out Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValueW(string? system, string name, out long id);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token, [MarshalAs(UnmanagedType.Bool)] bool disableAll,
        in Privileges wanted, uint size, out Privileges previous, out uint needed);
}
