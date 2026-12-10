using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using Xunit;

namespace WinCoreManager.Tests;

public sealed partial class FunctionalRc4OperationsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WinCore.Functional." + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task App_queue_runs_in_order_skips_installed_and_persists_only_confirmed_completion()
    {
        var store = new WinGetInterruptionStore(_root);
        var history = new History();
        var platform = new Apps { Installed = { "git" } };
        var service = new AppCenter(platform, history);
        var progress = new List<AppInstallProgress>();
        var report = await service.RunAsync(["git", "vscode", "winrar"], selection =>
        {
            Assert.Equal(["Git.Git", "Microsoft.VisualStudioCode", "RARLab.WinRAR"], selection.Select(x => x.Id));
            return true;
        }, Reserve(store), progress.Add, CancellationToken.None);

        Assert.Equal(["vscode", "winrar"], platform.Runs);
        Assert.Equal([AppInstallState.AlreadyInstalled, AppInstallState.Installed, AppInstallState.Installed],
            report.Results.Select(x => x.State));
        Assert.Contains(progress, item => item is { AppId: "vscode", Percent: 50 });
        Assert.All(history.Records, item => Assert.Equal(HistoryType.AppInstall, item.Type));
        Assert.False(report.QueueBlocked);
        Assert.False(store.HasReceipt);
    }

    [Fact]
    public async Task Queue_cancels_and_preserves_receipt_if_active_install_cannot_be_confirmed()
    {
        var platform = new Apps();
        var store = new WinGetInterruptionStore(_root);
        using var cancel = new CancellationTokenSource();
        platform.OnStart = control =>
        {
            cancel.Cancel();
            Assert.True(control.BatchStopRequested);
        };
        var service = new AppCenter(platform, new History());
        var report = await service.RunAsync(["git", "vscode"], _ => true, Reserve(store), _ => { }, cancel.Token);
        Assert.Equal(["git"], platform.Runs);
        Assert.Equal([AppInstallState.Interrupted, AppInstallState.Waiting], report.Results.Select(item => item.State));
        Assert.True(report.QueueBlocked);
        using var recovery = store.OpenForReview();
        Assert.Equal(PackageChangeKind.AppInstall, recovery.Kind);
        Assert.Equal("Git.Git", recovery.Target);
        Assert.NotNull(recovery.Identity);
        Assert.True(recovery.Outcome?.Interrupted);
        Assert.Equal(HistoryType.AppInstall, PackageChangeReview.HistoryTypeFor(recovery.Kind));
    }

    [Fact]
    public async Task Queue_keeps_safe_failures_separate_and_blocks_following_attempts_on_restart()
    {
        var platform = new Apps { ExitCodes = { ["git"] = 5, ["vscode"] = 3010 } };
        var store = new WinGetInterruptionStore(_root);
        var report = await new AppCenter(platform, new History()).RunAsync(["git", "vscode", "winrar"], _ => true,
            Reserve(store), _ => { }, CancellationToken.None);
        Assert.Equal([AppInstallState.Failed, AppInstallState.RestartRequired, AppInstallState.Waiting], report.Results.Select(item => item.State));
        Assert.Equal(["git", "vscode"], platform.Runs);
        using var recovery = store.OpenForReview();
        Assert.Equal("Microsoft.VisualStudioCode", recovery.Target);
        Assert.True(recovery.Outcome?.RestartRequired);
    }

    [Fact]
    public async Task Declined_apps_never_reserve_or_launch()
    {
        var service = new AppCenter(new Apps(), new History());
        var report = await service.RunAsync(["git"], _ => false,
            (PackageChangeKind _, string _, out PackageChangeReservation? lease) => throw new InvalidOperationException(),
            _ => { }, CancellationToken.None);
        Assert.Empty(report.Results);
    }

    [Fact]
    public async Task Privacy_backs_up_before_writing_and_undo_survives_new_service_instance()
    {
        var platform = new PrivacyPlatform();
        var key = "tailored-experiences";
        var service = Privacy(platform);
        platform.BeforeWrite = () => Assert.True(File.Exists(Path.Combine(_root, "user", key + ".json")));

        Assert.Equal(PrivacyChangeStatus.Cancelled, await service.ChangeAsync(key, false, (_, _) => false, CancellationToken.None));
        Assert.Empty(platform.Values);
        Assert.Equal(PrivacyChangeStatus.Applied, await service.ChangeAsync(key, false, (_, _) => true, CancellationToken.None));
        service = Privacy(platform);
        var state = Assert.Single(await service.ReadAsync(CancellationToken.None), row => row.Option.Id == key);
        Assert.True(state.CanUndo);
        Assert.Equal(PrivacyPolicyState.Restricted, state.State);
        Assert.Equal(PrivacyChangeStatus.Undone, await service.ChangeAsync(key, true, (_, _) => true, CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(_root, "user", key + ".json")));
        Assert.Empty(platform.Values);
    }

    [Fact]
    public async Task Privacy_keeps_ownership_visible_when_write_access_is_unavailable()
    {
        const string key = "tailored-experiences";
        var platform = new PrivacyPlatform();
        var service = Privacy(platform);
        Assert.Equal(PrivacyChangeStatus.Applied, await service.ChangeAsync(key, false, (_, _) => true, CancellationToken.None));
        platform.Writable = false;
        var reading = Assert.Single(await service.ReadAsync(CancellationToken.None), row => row.Option.Id == key);
        Assert.Equal(PrivacyPolicyState.Restricted, reading.State);
        Assert.False(reading.CanUndo);
    }

    [Fact]
    public async Task Privacy_distinguishes_an_external_restriction_from_one_recorded_by_WinCore()
    {
        const string key = "advertising-id";
        var platform = new PrivacyPlatform { Values = { [key] = 1 } };
        var service = Privacy(platform);
        var reading = Assert.Single(await service.ReadAsync(CancellationToken.None), row => row.Option.Id == key);
        Assert.Equal(PrivacyPolicyState.ConfiguredExternally, reading.State);
        Assert.False(reading.CanApply);
        Assert.False(reading.CanUndo);
        Assert.Equal(PrivacyChangeStatus.Conflict, await service.ChangeAsync(key, true, (_, _) => true, CancellationToken.None));
        Assert.Equal(1, platform.Values[key]);
    }

    [Fact]
    public async Task Privacy_rejects_external_policy_and_keeps_backup_after_uncertain_write()
    {
        const string key = "advertising-id";
        var platform = new PrivacyPlatform { Values = { [key] = 0 } };
        var service = Privacy(platform);
        Assert.Equal(PrivacyChangeStatus.Conflict, await service.ChangeAsync(key, false, (_, _) => true, CancellationToken.None));
        Assert.Equal(0, platform.Values[key]);
        platform.Values.Clear();
        platform.ThrowAfterWrite = true;
        Assert.Equal(PrivacyChangeStatus.Unconfirmed, await service.ChangeAsync(key, false, (_, _) => true, CancellationToken.None));
        Assert.Equal(1, platform.Values[key]);
        Assert.True(File.Exists(Path.Combine(_root, "machine", key + ".json")));
        platform.ThrowAfterWrite = false;
        platform.Values[key] = 9;
        Assert.Equal(PrivacyChangeStatus.Conflict, await Privacy(platform).ChangeAsync(key, true, (_, _) => true, CancellationToken.None));
        Assert.Equal(9, platform.Values[key]);
    }

    [Fact]
    public async Task Privacy_rejects_a_concurrent_policy_before_applying()
    {
        const string key = "advertising-id";
        var platform = new PrivacyPlatform();
        platform.BeforeWrite = () => platform.Values[key] = 9;
        var service = Privacy(platform);

        Assert.Equal(PrivacyChangeStatus.Conflict, await service.ChangeAsync(key, false, (_, _) => true, CancellationToken.None));
        Assert.Equal(9, platform.Values[key]);
        Assert.False(File.Exists(Path.Combine(_root, "machine", key + ".json")));
    }

    [Fact]
    public async Task Privacy_preserves_backup_when_policy_changes_during_restore()
    {
        const string key = "advertising-id";
        var platform = new PrivacyPlatform();
        var service = Privacy(platform);
        Assert.Equal(PrivacyChangeStatus.Applied, await service.ChangeAsync(key, false, (_, _) => true, CancellationToken.None));
        platform.BeforeWrite = () => platform.Values[key] = 9;

        Assert.Equal(PrivacyChangeStatus.Unconfirmed, await service.ChangeAsync(key, true, (_, _) => true, CancellationToken.None));
        Assert.Equal(9, platform.Values[key]);
        Assert.True(File.Exists(Path.Combine(_root, "machine", key + ".json")));
        Assert.Equal(PrivacyPolicyState.PendingRecovery, Assert.Single(await service.ReadAsync(CancellationToken.None), row => row.Option.Id == key).State);
    }

    [Fact]
    public async Task Corrupt_or_unwritable_backup_prevents_privacy_write()
    {
        var platform = new PrivacyPlatform();
        var directory = Path.Combine(_root, "machine");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "advertising-id.json"), "{corrupt");
        var service = Privacy(platform);
        Assert.Equal(PrivacyChangeStatus.Failed, await service.ChangeAsync("advertising-id", false, (_, _) => true, CancellationToken.None));
        Assert.Empty(platform.Values);
        using var token = new CancellationTokenSource();
        token.Cancel();
        Assert.Equal(PrivacyChangeStatus.Cancelled, await service.ChangeAsync("clipboard-sync", false, (_, _) => true, token.Token));
        Assert.Empty(platform.Values);
    }

    [Fact]
    public async Task Drivers_build_plan_and_export_only_whitelisted_registered_inf_to_private_fixture()
    {
        var platform = new Drivers();
        var service = new DriverUpdateService(platform, _root);
        var updates = await service.SearchAsync(CancellationToken.None);
        var installed = await service.InventoryAsync(CancellationToken.None);
        var plan = DriverUpdateService.Prepare(updates, [updates.Candidates[0].Id], installed);
        Assert.Equal(["oem42.inf"], plan.BackupEligibleInf);
        Assert.True(plan.MayRequireRestart);
        Assert.False(plan.ExecutorEnabled);
        await Assert.ThrowsAsync<ArgumentException>(() => service.BackupAsync(["../oem42.inf"], _ => true, CancellationToken.None));
        Assert.Null(await service.BackupAsync(["oem11.inf"], _ => true, CancellationToken.None));
        Assert.Null(await service.BackupAsync(plan.BackupEligibleInf, _ => false, CancellationToken.None));
        Assert.Empty(platform.Operations);

        var backup = await service.BackupAsync(plan.BackupEligibleInf, _ => true, CancellationToken.None);
        Assert.NotNull(backup);
        Assert.Equal(["oem42.inf"], backup.Exported);
        Assert.True(File.Exists(Path.Combine(backup.Directory, "backup.json")));
        Assert.Equal(["oem42.inf"], platform.Operations);
    }

    [Fact]
    public async Task Driver_search_cancellation_leaves_only_one_native_search_in_flight()
    {
        var platform = new Drivers { Finish = new() };
        var service = new DriverUpdateService(platform, _root);
        using var cancel = new CancellationTokenSource();
        var first = service.SearchAsync(cancel.Token);
        await platform.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        try
        {
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(3)));
            var second = service.SearchAsync(CancellationToken.None);
            Assert.False(second.IsCompleted);
            platform.Finish.SetResult();
            await second.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally { platform.Finish.TrySetResult(); }
        Assert.Equal(2, platform.Searches);
    }

    [Fact]
    public void Inventory_excludes_frameworks_and_refuses_ambiguous_or_non_catalog_removal()
    {
        var def = OptionalWindowsApps.Catalog[0];
        var identity = def.Family.Split('_');
        var main = new OptionalPackage(def.Family, $"{identity[0]}_1.0.0.0_x64__{identity[1]}", "Microsoft", "1.0.0.0", true);
        var framework = new OptionalPackage("Microsoft.Framework_abc", "Microsoft.Framework_1.0.0.0_x64__abc",
            "Microsoft", "1.0.0.0", false, false, "Framework");
        Assert.True(Assert.Single(OptionalWindowsApps.Describe([main, framework, main])).CanRemove);
        var secondVersion = main with { FullName = main.FullName.Replace("1.0.0.0", "2.0.0.0", StringComparison.Ordinal) };
        Assert.Equal("Ambiguous", Assert.Single(OptionalWindowsApps.Describe([main, secondVersion])).ProtectionReason);
        Assert.Throws<ArgumentException>(() => OfficialAppx.Removal(new()
        {
            Name = "Test", Kind = ProgramKind.StoreApp, OptionalPackageFamily = framework.Family, OptionalPackageFullName = framework.FullName,
        }));
    }

    [Fact]
    public void Scheduled_task_change_backs_up_before_writing_and_restores_previous_state()
    {
        var store = new FunctionalStateStore(_root);
        using var held = store.Lock();
        var task = SimulatedTask();
        StartupEntry Read() => task;
        void Write(bool enabled)
        {
            Assert.True(File.Exists(Path.Combine(_root, "task.json")));
            task = task with { Status = enabled ? StartupStatus.Enabled : StartupStatus.Disabled };
        }
        var changed = StartupTaskSource.ApplyTaskState(store, "task", task, false, Read, Write, CancellationToken.None);
        Assert.Equal(StartupChangeStatus.Applied, changed.Status);
        Assert.Equal(StartupStatus.Disabled, task.Status);
        var restored = StartupTaskSource.ApplyTaskState(store, "task", task, true, Read, Write, CancellationToken.None);
        Assert.Equal(StartupChangeStatus.Applied, restored.Status);
        Assert.Equal(StartupStatus.Enabled, task.Status);
        Assert.False(File.Exists(Path.Combine(_root, "task.json")));
    }

    [Fact]
    public void Scheduled_task_preserves_backup_when_the_scheduler_does_not_confirm()
    {
        var store = new FunctionalStateStore(_root);
        using var held = store.Lock();
        var task = SimulatedTask();
        var conflict = StartupTaskSource.ApplyTaskState(store, "task", task, false, () => task with { Fingerprint = "changed" },
            _ => throw new InvalidOperationException(), CancellationToken.None);
        Assert.Equal(StartupChangeStatus.Conflict, conflict.Status);
        var pending = StartupTaskSource.ApplyTaskState(store, "task", task, false, () => task, _ => { }, CancellationToken.None);
        Assert.Equal(StartupChangeStatus.Unconfirmed, pending.Status);
        Assert.True(File.Exists(Path.Combine(_root, "task.json")));
    }

    private static StartupEntry SimulatedTask() => new("task:vendor", "Vendor", null, StartupSource.ScheduledTask,
        StartupStatus.Enabled, @"\Vendor\App", null, null, null, Fingerprint: "fixture");

    [Theory]
    [InlineData(@"\Microsoft\Windows\Defender", false)]
    [InlineData(@"\Microsoft\OneCore\SystemTask", false)]
    [InlineData(@"\Microsoft\XblGameSave\XblGameSaveTask", false)]
    [InlineData(@"\Microsoft\Office\Office Automatic Updates 2.0", true)]
    [InlineData(@"\Microsoft\Office\Office Feature Updates Logon", true)]
    [InlineData(@"\Vendor\Startup", true)]
    [InlineData(@"\Vendor\..\Startup", false)]
    public void Scheduled_tasks_exclude_protected_or_ambiguous_paths(string path, bool allowed) =>
        Assert.Equal(allowed, StartupTaskSource.ValidPath(path));

    [Theory]
    [InlineData("\"C:\\Program Files\\Test\\a.exe\",-7", true, -7)]
    [InlineData(@"\\server\share\a.exe,0", false, 0)]
    [InlineData(@"C:\tmp\a.exe:stream", false, 0)]
    [InlineData(@"C:\tmp\a.cmd", false, 0)]
    public void Registered_icon_requires_local_supported_file_without_command_line(string icon, bool accepted, int index)
    {
        Assert.Equal(accepted, RegisteredProgramIcon.TryParse(icon, out _, out var parsed));
        if (accepted) Assert.Equal(index, parsed);
    }

    [Fact]
    public async Task Icon_cache_uses_vendor_identity_and_reopens_normalized_image_without_network()
    {
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8)));
        encoder.Save(png);
        using var handler = new IconResponse(png.ToArray());
        using var http = new HttpClient(handler);
        var store = new FunctionalStateStore(_root);
        var cache = new AppCenterIcons(store, http);

        Assert.Null(await cache.ReadAsync("https://unknown.invalid/icon.png", CancellationToken.None));
        var icon = await cache.ReadAsync("git", CancellationToken.None);
        Assert.True(icon is { IsFrozen: true, PixelWidth: 2 });
        Assert.Same(icon, await cache.ReadAsync("git", CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(_root, "git.json")));
        Assert.NotNull(await new AppCenterIcons(store, http).ReadAsync("git", CancellationToken.None));
        Assert.Equal(1, handler.Requests);
    }

    private sealed class IconResponse(byte[] png) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Assert.Equal("git-scm.com", request.RequestUri?.Host);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(png) });
        }
    }

    [Fact]
    public void Kits_round_trip_without_importing_commands()
    {
        var store = new AppKitStore(new FunctionalStateStore(_root));
        Assert.Equal(["git", "vscode"], Assert.Single(store.Save("Development", ["git", "vscode", "git"])).AppIds);
        Assert.Equal("Development", Assert.Single(new AppKitStore(new FunctionalStateStore(_root)).Read()).Name);
        Assert.Throws<ArgumentException>(() => store.Save("Invalid", ["C:/fake.exe"]));
        Assert.Empty(store.Delete("development"));
    }

    private PrivacyService Privacy(PrivacyPlatform platform) => new(platform,
        new FunctionalStateStore(Path.Combine(_root, "user")), new FunctionalStateStore(Path.Combine(_root, "machine")));

    private static WinCoreManager.ViewModels.TryReserveOperation Reserve(WinGetInterruptionStore store) =>
        (PackageChangeKind kind, string name, out PackageChangeReservation? reservation) =>
        {
            reservation = new(store.BeginExternal(kind, name), () => { });
            return true;
        };

    public void Dispose()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException) { return; }
            catch (IOException ex) when (attempt < 4 && (ex.HResult & 0xFFFF) is 32 or 33)
            {
                // Windows can briefly retain a handle to the fixture's atomic journal rename.
                Thread.Sleep(TimeSpan.FromMilliseconds(50 * (attempt + 1)));
            }
        }
    }

    private sealed class Apps : IAppWinGet
    {
        public HashSet<string> Installed { get; } = [];
        public List<string> Runs { get; } = [];
        public Dictionary<string, int> ExitCodes { get; } = [];
        public Action<WinGetProcessControl>? OnStart;
        public Func<Task>? BeforeStart;
        public Task<EssentialDetection> DetectAppAsync(string id, CancellationToken token) =>
            Task.FromResult(new EssentialDetection(Installed.Contains(id) ? EssentialState.Installed : EssentialState.NotInstalled));

        public async Task<ProcessRunResult> InstallAppAsync(string id, Action<string, double?> stage,
            WinGetProcessControl control, CancellationToken token)
        {
            if (BeforeStart is not null) await BeforeStart();
            Runs.Add(id);
            control.PersistLaunchIntent?.Invoke();
            control.RootIdentity = new(900_000, 1234L);
            OnStart?.Invoke(control);
            stage("UpdateOperation.Downloading", 50);
            var exit = ExitCodes.GetValueOrDefault(id);
            if (exit == 0 && !token.IsCancellationRequested) Installed.Add(id);
            return new ProcessRunResult
            {
                ExitCode = exit,
                Interrupted = token.IsCancellationRequested,
                Observation = new(ControlledProcessState.Exited, DelegatedProcessState.Possible),
            };
        }
    }

    private sealed class History : IHistoryService
    {
        public List<HistoryRecord> Records { get; } = [];
        public Task AddAsync(HistoryRecord record) { Records.Add(record); return Task.CompletedTask; }
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) =>
            Task.FromResult<IReadOnlyList<HistoryRecord>>(Records.Where(x => x.Type == filter.Type).ToArray());
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) => throw new NotSupportedException();
        public Task<int> ClearAsync() => throw new NotSupportedException();
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => throw new NotSupportedException();
    }

    private sealed class PrivacyPlatform : IPrivacyPlatform
    {
        public Dictionary<string, int> Values { get; } = [];
        public Action? BeforeWrite;
        public bool ThrowAfterWrite;
        public bool Writable = true;
        public bool CanWrite(PrivacyOption option) => Writable;
        public ManagementAuthority ReadAuthority() => ManagementAuthority.Local;
        public int? Read(PrivacyOption option) => Values.TryGetValue(option.Id, out var value) ? value : null;
        public bool CompareExchange(PrivacyOption option, int? expected, int? desired)
        {
            BeforeWrite?.Invoke();
            if (Read(option) != expected) return false;
            if (desired is int value) Values[option.Id] = value;
            else Values.Remove(option.Id);
            if (ThrowAfterWrite) throw new IOException("Fixture failure after write.");
            return true;
        }
    }

    private sealed class Drivers : IDriverPlatform
    {
        private readonly Guid _id = Guid.NewGuid();
        public List<string> Operations { get; } = [];
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? Finish;
        public int Searches;
        public bool CanExport => true;
        public IReadOnlyList<InstalledDriver> Inventory(CancellationToken token) =>
            [new("device", "Adapter", "Maker", "Provider", "1.2.0", "oem42.inf", "hw-1", true, "Signer")];

        public DriverSearch Search(CancellationToken token)
        {
            Interlocked.Increment(ref Searches);
            Entered.TrySetResult();
            Finish?.Task.GetAwaiter().GetResult();
            return new([new(_id, 1, "Adapter 2.1.0", "Maker", "Provider", "hw-1", "2.1.0", null, DriverRebootBehavior.MayRequire)],
                false, false);
        }

        public IReadOnlyList<DriverHistoryEntry> History(CancellationToken token) => [];

        public Task<bool> ExportAsync(string inf, string directory, CancellationToken token)
        {
            Operations.Add(inf);
            File.WriteAllText(Path.Combine(directory, inf), "Synthetic driver package");
            return Task.FromResult(true);
        }
    }
}
