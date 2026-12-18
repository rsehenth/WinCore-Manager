using WinCoreManager.Services.Startup;

namespace WinCoreManager.Tests;

[Collection("StartupStoreTaskSequential")]
public sealed partial class StartupStoreTaskTests
{
    private const string Family = "Claude_pzs8sxrjxfjjc";

    private static StartupEntry Entry(int? state)
    {
        var (status, fingerprint, policy) = StartupStoreTaskSource.Evaluate(state);
        return new($"store:{Family}!App:ClaudeStartup", "Claude", null, StartupSource.StoreTask, status, Family, null, null, null,
            Protection: policy ? "policy" : null, Fingerprint: fingerprint);
    }

    private static StartupChangeResult Toggle(StartupEntry expected, bool enabled, Dictionary<string, int> registry)
    {
        var (read, write) = (StartupStoreTaskSource.ReadState, StartupStoreTaskSource.CompareState);
        StartupStoreTaskSource.ReadState = (family, task) => registry.TryGetValue($"{family}\\{task}", out var v) ? v : null;
        StartupStoreTaskSource.CompareState = (family, task, before, after, _) =>
        {
            var key = $"{family}\\{task}";
            if (!registry.TryGetValue(key, out var value) || value != before) return false;
            registry[key] = after;
            return true;
        };
        try { return StartupStoreTaskSource.SetEnabled(expected, enabled, () => new(StartupChangeStatus.Conflict, "conflict")); }
        finally { (StartupStoreTaskSource.ReadState, StartupStoreTaskSource.CompareState) = (read, write); }
    }

    [Theory]
    [InlineData(null, StartupStatus.Unknown, false)]
    [InlineData(0, StartupStatus.Disabled, true)]
    [InlineData(1, StartupStatus.Disabled, true)]
    [InlineData(2, StartupStatus.Enabled, true)]
    [InlineData(3, StartupStatus.Disabled, false)]
    [InlineData(4, StartupStatus.Enabled, false)]
    public void Store_task_state_maps_to_a_switch_unless_policy_owns_it(int? state, StartupStatus status, bool canChange)
    {
        var entry = Entry(state);
        Assert.Equal(status, entry.Status);
        Assert.Equal(canChange, entry.CanChange);
    }

    [Theory]
    [InlineData(3, true, false, false, "Startup.StoreTaskPolicy")]
    [InlineData(4, false, false, true, "Startup.StoreTaskPolicy")]
    [InlineData(null, false, false, false, "Startup.StoreTaskNotRegistered")]
    [InlineData(-1, false, false, false, "Startup.StoreTaskStateUnavailable")]
    [InlineData(1, true, false, false, "Startup.StoreTaskStandardSession")]
    [InlineData(1, false, false, false, "Startup.StoreTaskAccessDenied")]
    [InlineData(2, false, true, true, "Startup.StoreTaskAmbiguous")]
    [InlineData(2, false, false, true, null)]
    public void Store_task_explains_the_specific_control_limitation(
        int? state, bool elevated, bool duplicate, bool writable, string? reason)
        => Assert.Equal(reason, StartupStoreTaskSource.ProtectionKey(state, elevated, duplicate, writable));

    [Theory]
    [InlineData("electron.app.CurseForge", null, "CurseForge")]
    [InlineData("electron.app.curseforge", "CurseForge", "CurseForge")]
    [InlineData("electron.app.CurseForge", "Electron", "CurseForge")]
    [InlineData("electron.app.unknown.path", "Wrong", "electron.app.unknown.path")]
    [InlineData("SecurityAgent", "Browser", "SecurityAgent")]
    public void Technical_run_names_have_a_safe_display_name(string registration, string? product, string display)
    {
        var entry = new StartupEntry("identity", registration, null, StartupSource.UserRun, StartupStatus.Enabled,
            "HKCU", null, null, null) { DisplayName = StartupRunSource.DisplayName(registration, product) };
        Assert.Equal(registration, entry.Name);
        Assert.Equal(display, new WinCoreManager.ViewModels.StartupRow(entry).Name);
    }

    [StandardUserFact]
    public void Store_task_switch_writes_the_task_manager_state_and_confirms_it()
    {
        var registry = new Dictionary<string, int> { [$"{Family}\\ClaudeStartup"] = 0, [$"{Family}\\OtherStartup"] = 4 };
        Assert.Equal(StartupChangeStatus.Applied, Toggle(Entry(0), enabled: true, registry).Status);
        Assert.Equal(2, registry[$"{Family}\\ClaudeStartup"]);

        Assert.Equal(StartupChangeStatus.Applied, Toggle(Entry(2), enabled: false, registry).Status);
        Assert.Equal(1, registry[$"{Family}\\ClaudeStartup"]);

        var manifestDefault = new Dictionary<string, int>();
        Assert.Equal(StartupChangeStatus.Protected, Toggle(Entry(null), enabled: true, manifestDefault).Status);
        Assert.Empty(manifestDefault);
        Assert.Equal(4, registry[$"{Family}\\OtherStartup"]);
    }

    [Fact]
    public void Store_task_switch_never_overwrites_a_change_made_elsewhere_or_by_policy()
    {
        var changed = new Dictionary<string, int> { [$"{Family}\\ClaudeStartup"] = 2 };
        Assert.Equal(StartupChangeStatus.Conflict, Toggle(Entry(0), enabled: true, changed).Status);
        Assert.Equal(2, changed[$"{Family}\\ClaudeStartup"]);

        var policy = new Dictionary<string, int> { [$"{Family}\\ClaudeStartup"] = 3 };
        Assert.Equal(StartupChangeStatus.Protected, Toggle(Entry(3), enabled: true, policy).Status);
        Assert.Equal(3, policy[$"{Family}\\ClaudeStartup"]);

        var forged = Entry(0) with { Id = $"store:{Family}!App:..\\Run" };
        Assert.Equal(StartupChangeStatus.Protected, Toggle(forged, enabled: true, changed).Status);
    }
}
