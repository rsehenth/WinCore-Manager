using WinCoreManager.Services.Tools;

namespace WinCoreManager.Tests;

/// <summary>An invented computer. Its clock only moves when a test moves it, and nothing reaches Windows.</summary>
internal sealed class FakePower : IPowerSystem
{
    internal static readonly DateTimeOffset Noon = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
    public DateTimeOffset UtcNow { get; set; } = Noon;
    public long Ticks { get; private set; } = 1000;
    public TimeZoneInfo Zone => TimeZoneInfo.Utc;
    internal PowerAction? Unsupported { get; init; }
    internal int Answer { get; init; }
    internal bool Awake { get; private set; }
    internal List<PowerAction> Ran { get; } = [];

    internal void Sleep(TimeSpan time) { Ticks += (long)time.TotalMilliseconds; UtcNow += time; }
    public PowerSupport Support(PowerAction action) => action == Unsupported ? PowerSupport.NotSupported : PowerSupport.Available;
    public int Run(PowerAction action) { Ran.Add(action); return Answer; }
    public void KeepAwake(bool on) => Awake = on;
}
