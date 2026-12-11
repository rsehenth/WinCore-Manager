using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

[Collection("StartupStoreTaskSequential")]
public sealed class PostRc25Etapa1StartupTests
{
    private const string ClaudeFamily = "Claude_pzs8sxrjxfjjc";
    private const string ChatGptFamily = "OpenAI.Codex_2p2nqsd0c76g0";
    private const string CanonPrintFamily = "34791E63.CanonInkjetSmartConnect_6e5tt8cgb93ep";
    private const string CopilotFamily = "Microsoft.MicrosoftOfficeHub_8wekyb3d8bbwe";
    private const string StateRoot = @"Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";

    [Theory]
    [InlineData(0, false, false, true, false, null)]
    [InlineData(1, false, false, true, false, null)]
    [InlineData(2, false, false, true, false, null)]
    [InlineData(0, true, false, true, true, null)]
    [InlineData(1, true, false, true, true, null)]
    [InlineData(2, true, false, true, true, null)]
    [InlineData(1, true, false, true, false, "Startup.StoreTaskStandardSession")]
    [InlineData(2, true, false, true, false, "Startup.StoreTaskStandardSession")]
    [InlineData(3, true, false, true, true, "Startup.StoreTaskPolicy")]
    [InlineData(4, true, false, true, true, "Startup.StoreTaskPolicy")]
    [InlineData(2, true, false, false, true, "Startup.StoreTaskAccessDenied")]
    [InlineData(null, true, false, true, true, "Startup.StoreTaskNotRegistered")]
    [InlineData(2, true, true, true, true, "Startup.StoreTaskAmbiguous")]
    public void Store_task_eligibility_allows_standard_and_same_user_elevated_and_blocks_different_user_or_policy(
        int? state, bool elevated, bool duplicate, bool writable, bool matchesDesktopUser, string? expectedReason)
    {
        var actual = StartupStoreTaskSource.ProtectionKey(state, elevated, duplicate, writable, matchesDesktopUser);
        Assert.Equal(expectedReason, actual);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Store_tasks_Claude_ChatGPT_CanonPrint_Copilot_toggle_confirm_and_revert_in_standard_and_same_user_admin(
        bool elevated, bool matchesDesktopUser)
    {
        var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{ClaudeFamily}\\ClaudeStartup"] = 0,
            [$"{ChatGptFamily}\\App"] = 1,
            [$"{CanonPrintFamily}\\CanonPRINT"] = 2,
            [$"{CopilotFamily}\\WebViewHostStartupId"] = 1,
        };

        WithStoreHooks(elevated, matchesDesktopUser,
            read: (family, task) => state.TryGetValue($"{family}\\{task}", out var value) ? value : null,
            compare: (family, task, before, after, _) =>
            {
                var key = $"{family}\\{task}";
                if (!state.TryGetValue(key, out var current) || current != before) return false;
                state[key] = after;
                return true;
            },
            () =>
            {
                var claude = MakeStoreEntry(ClaudeFamily, "Claude", "ClaudeStartup", "Claude", state[$"{ClaudeFamily}\\ClaudeStartup"], elevated, matchesDesktopUser);
                var chatGpt = MakeStoreEntry(ChatGptFamily, "App", "App", "ChatGPT", state[$"{ChatGptFamily}\\App"], elevated, matchesDesktopUser);
                var canon = MakeStoreEntry(CanonPrintFamily, "App", "CanonPRINT", "Canon PRINT", state[$"{CanonPrintFamily}\\CanonPRINT"], elevated, matchesDesktopUser);
                var copilot = MakeStoreEntry(CopilotFamily, "IdentityHelper", "WebViewHostStartupId", "Copilot", state[$"{CopilotFamily}\\WebViewHostStartupId"], elevated, matchesDesktopUser);

                Assert.All([claude, chatGpt, canon, copilot], entry => Assert.True(entry.CanChange));

                Assert.Equal(StartupChangeStatus.Applied, SetStore(claude, true).Status);
                Assert.Equal(2, state[$"{ClaudeFamily}\\ClaudeStartup"]);

                Assert.Equal(StartupChangeStatus.Applied, SetStore(chatGpt, true).Status);
                Assert.Equal(2, state[$"{ChatGptFamily}\\App"]);

                Assert.Equal(StartupChangeStatus.Applied, SetStore(canon, false).Status);
                Assert.Equal(1, state[$"{CanonPrintFamily}\\CanonPRINT"]);

                Assert.Equal(StartupChangeStatus.Applied, SetStore(copilot, true).Status);
                Assert.Equal(2, state[$"{CopilotFamily}\\WebViewHostStartupId"]);

                // Revert each back to the opposite state and verify persistence.
                var claudeEnabled = MakeStoreEntry(ClaudeFamily, "Claude", "ClaudeStartup", "Claude", 2, elevated, matchesDesktopUser);
                var canonDisabled = MakeStoreEntry(CanonPrintFamily, "App", "CanonPRINT", "Canon PRINT", 1, elevated, matchesDesktopUser);
                Assert.Equal(StartupChangeStatus.Applied, SetStore(claudeEnabled, false).Status);
                Assert.Equal(1, state[$"{ClaudeFamily}\\ClaudeStartup"]);
                Assert.Equal(StartupChangeStatus.Applied, SetStore(canonDisabled, true).Status);
                Assert.Equal(2, state[$"{CanonPrintFamily}\\CanonPRINT"]);
            });
    }

    [Fact]
    public void Store_task_blocks_over_the_shoulder_elevation_for_different_desktop_user()
    {
        var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{ClaudeFamily}\\ClaudeStartup"] = 0,
        };
        var writes = 0;

        WithStoreHooks(elevated: true, matchesDesktopUser: false,
            read: (family, task) => state.TryGetValue($"{family}\\{task}", out var value) ? value : null,
            compare: (_, _, _, _, _) => { writes++; return true; },
            () =>
            {
                var entry = MakeStoreEntry(ClaudeFamily, "Claude", "ClaudeStartup", "Claude", 0, elevated: true, matchesDesktopUser: false);
                Assert.False(entry.CanChange);
                Assert.Equal(LocalizationService.Source("Startup.StoreTaskStandardSession"), entry.Protection);

                // Even a forged CanChange entry is rejected at the write boundary.
                var forged = entry with { Protection = null };
                var result = SetStore(forged, true);
                Assert.Equal(StartupChangeStatus.Protected, result.Status);
                Assert.Equal(LocalizationService.Source("Startup.StoreTaskStandardSession"), result.Message);
                Assert.Equal(0, writes);
                Assert.Equal(0, state[$"{ClaudeFamily}\\ClaudeStartup"]);
            });
    }

    [Fact]
    public void Store_task_handles_unconfirmed_commit_external_modification_app_removal_and_access_denied()
    {
        var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{ClaudeFamily}\\ClaudeStartup"] = 0,
        };

        // 1. Commit flush error -> Unconfirmed with explicit unconfirmed message (never Applied, never Failed).
        WithStoreHooks(elevated: true, matchesDesktopUser: true,
            read: (family, task) => state.TryGetValue($"{family}\\{task}", out var value) ? value : null,
            compare: (_, _, _, _, _) => throw new StartupRunCommitException(new IOException("flush failed")),
            () =>
            {
                var entry = MakeStoreEntry(ClaudeFamily, "Claude", "ClaudeStartup", "Claude", 0, elevated: true, matchesDesktopUser: true);
                var result = SetStore(entry, true);
                Assert.Equal(StartupChangeStatus.Unconfirmed, result.Status);
                Assert.Equal(LocalizationService.Source("Message.TheValueWasWrittenButItsFinalState"), result.Message);
            });

        // 2. Write reports true, but reread still shows old state -> Unconfirmed with explicit unconfirmed message.
        WithStoreHooks(elevated: false, matchesDesktopUser: true,
            read: (family, task) => state.TryGetValue($"{family}\\{task}", out var value) ? value : null,
            compare: (_, _, _, _, _) => true,
            () =>
            {
                var entry = MakeStoreEntry(ClaudeFamily, "Claude", "ClaudeStartup", "Claude", 0, elevated: false, matchesDesktopUser: true);
                var result = SetStore(entry, true);
                Assert.Equal(StartupChangeStatus.Unconfirmed, result.Status);
                Assert.Equal(LocalizationService.Source("Message.TheValueWasWrittenButItsFinalState"), result.Message);
            });

        // 3. App/key removed after scan -> Conflict.
        WithStoreHooks(elevated: false, matchesDesktopUser: true,
            read: (_, _) => null,
            compare: (_, _, _, _, _) => true,
            () =>
            {
                var entry = MakeStoreEntry(ClaudeFamily, "Claude", "ClaudeStartup", "Claude", 0, elevated: false, matchesDesktopUser: true);
                Assert.Equal(StartupChangeStatus.Conflict, SetStore(entry, true).Status);
            });

        // 4. Access denied -> AccessDenied with specific message.
        WithStoreHooks(elevated: false, matchesDesktopUser: true,
            read: (family, task) => state.TryGetValue($"{family}\\{task}", out var value) ? value : null,
            compare: (_, _, _, _, _) => throw new UnauthorizedAccessException(),
            () =>
            {
                var entry = MakeStoreEntry(ClaudeFamily, "Claude", "ClaudeStartup", "Claude", 0, elevated: false, matchesDesktopUser: true);
                var result = SetStore(entry, true);
                Assert.Equal(StartupChangeStatus.AccessDenied, result.Status);
                Assert.Equal(LocalizationService.Source("Startup.StoreTaskAccessDenied"), result.Message);
            });
    }

    [Theory]
    [InlineData("precondition", StartupChangeStatus.Conflict, 1, null)]
    [InlineData("first-write", StartupChangeStatus.AccessDenied, 0, null)]
    [InlineData("state-delete", StartupChangeStatus.AccessDenied, 0, null)]
    [InlineData("state-restore", StartupChangeStatus.AccessDenied, 0, 7)]
    [InlineData("rollback-error", StartupChangeStatus.Unconfirmed, 0, 1)]
    [InlineData("rollback-concurrent", StartupChangeStatus.Unconfirmed, 0, 7)]
    [InlineData("flush-error", StartupChangeStatus.Unconfirmed, 2, 1)]
    [InlineData("reread-state", StartupChangeStatus.Unconfirmed, 1, 1)]
    [InlineData("reread-marker", StartupChangeStatus.Unconfirmed, 2, 7)]
    public void Store_task_fallback_reports_real_partial_writes_in_an_isolated_hive(
        string scenario, StartupChangeStatus expected, int finalState, int? finalMarker)
    {
        var directory = CreateIsolatedTempDir("store-fallback");
        try
        {
            Assert.Equal(0, RegLoadAppKeyW(Path.Combine(directory, "store.hive"), out var handle, 0xF003F, 1, 0));
            using (handle)
            {
                using var root = RegistryKey.FromHandle(handle);
                var relative = $@"{StateRoot}\{ClaudeFamily}\ClaudeStartup";
                using var key = root.CreateSubKey(relative, writable: true)!;
                key.SetValue("State", 0, RegistryValueKind.DWord);
                if (scenario == "state-restore") key.SetValue("UserEnabledStartupOnce", 7, RegistryValueKind.DWord);
                var trace = new List<string>();
                var writes = new WindowsStartupRunRegistry.StoreTaskWrites(
                    (target, name, type, bytes) =>
                    {
                        trace.Add(name);
                        if (scenario == "first-write" && name == "UserEnabledStartupOnce") return 5;
                        if (name == "State" && scenario is "state-delete" or "state-restore" or "rollback-error" or "rollback-concurrent")
                        {
                            if (scenario == "rollback-concurrent") key.SetValue("UserEnabledStartupOnce", 7, RegistryValueKind.DWord);
                            return 5;
                        }
                        return WindowsStartupRunRegistry.SetRawValue(target, name, type, bytes);
                    },
                    (target, name) =>
                    {
                        trace.Add("delete " + name);
                        return scenario == "rollback-error" ? 5 : WindowsStartupRunRegistry.DeleteRawValue(target, name);
                    },
                    target =>
                    {
                        trace.Add("flush");
                        if (scenario == "flush-error") return 5;
                        if (scenario == "reread-state") key.SetValue("State", 1, RegistryValueKind.DWord);
                        if (scenario == "reread-marker") key.SetValue("UserEnabledStartupOnce", 7, RegistryValueKind.DWord);
                        return WindowsStartupRunRegistry.FlushKey(target);
                    });
                WithStoreHooks(elevated: false, matchesDesktopUser: true,
                    read: (_, _) => WindowsStartupRunRegistry.ReadStoreTaskState(handle, relative),
                    compare: (_, _, before, after, token) =>
                    {
                        if (scenario == "precondition") key.SetValue("State", 1, RegistryValueKind.DWord);
                        return WindowsStartupRunRegistry.CompareStoreTaskState(handle, relative, before, after, token, writes);
                    },
                    () => Assert.Equal(expected, SetStore(
                        MakeStoreEntry(ClaudeFamily, "Claude", "ClaudeStartup", "Claude", 0, elevated: false, matchesDesktopUser: true), true).Status));
                string[] expectedTrace = scenario switch
                {
                    "precondition" => [],
                    "first-write" => ["UserEnabledStartupOnce"],
                    "state-delete" or "rollback-error" => ["UserEnabledStartupOnce", "State", "delete UserEnabledStartupOnce"],
                    "state-restore" => ["UserEnabledStartupOnce", "State", "UserEnabledStartupOnce"],
                    "rollback-concurrent" => ["UserEnabledStartupOnce", "State"],
                    _ => ["UserEnabledStartupOnce", "State", "flush"],
                };
                Assert.Equal(expectedTrace, trace);
                Assert.Equal(finalState, key.GetValue("State"));
                Assert.Equal(finalMarker, (int?)key.GetValue("UserEnabledStartupOnce"));
            }
        }
        finally { DeleteTempDir(directory); }
    }

    [Fact]
    public void Store_task_real_registry_cas_writes_state_and_UserEnabledStartupOnce_in_isolated_hive_and_persists()
    {
        var directory = CreateIsolatedTempDir("store-hive");
        try
        {
            var hivePath = Path.Combine(directory, "usrclass-store-task.hive");
            var status = RegLoadAppKeyW(hivePath, out var handle, 0xF003F, 1, 0);
            Assert.Equal(0, status);
            using (handle)
            {
                using var root = RegistryKey.FromHandle(handle);
                var relative = $@"{StateRoot}\{ClaudeFamily}\ClaudeStartup";
                using (var key = root.CreateSubKey(relative, writable: true)!)
                {
                    key.SetValue("State", 0, RegistryValueKind.DWord);
                    key.SetValue("UserEnabledStartupOnce", 0, RegistryValueKind.DWord);
                }

                // Compare-and-swap rejects mismatched expected state.
                Assert.False(WindowsStartupRunRegistry.CompareStoreTaskState(handle, relative, before: 1, after: 2, default));
                Assert.Equal(0, WindowsStartupRunRegistry.ReadStoreTaskState(handle, relative));

                // Enable 0 -> 2 writes State=2 and UserEnabledStartupOnce=1 and flushes.
                Assert.True(WindowsStartupRunRegistry.CompareStoreTaskState(handle, relative, before: 0, after: 2, default));
                Assert.Equal(2, WindowsStartupRunRegistry.ReadStoreTaskState(handle, relative));
                using (var verify = root.OpenSubKey(relative)!)
                {
                    Assert.Equal(2, verify.GetValue("State"));
                    Assert.Equal(1, verify.GetValue("UserEnabledStartupOnce"));
                }

                // Disable 2 -> 1 persists DisabledByUser and preserves UserEnabledStartupOnce.
                Assert.True(WindowsStartupRunRegistry.CompareStoreTaskState(handle, relative, before: 2, after: 1, default));
                Assert.Equal(1, WindowsStartupRunRegistry.ReadStoreTaskState(handle, relative));
                using (var verify = root.OpenSubKey(relative)!)
                {
                    Assert.Equal(1, verify.GetValue("State"));
                    Assert.Equal(1, verify.GetValue("UserEnabledStartupOnce"));
                }

                // Re-enable 1 -> 2 works cleanly.
                Assert.True(WindowsStartupRunRegistry.CompareStoreTaskState(handle, relative, before: 1, after: 2, default));
                Assert.Equal(2, WindowsStartupRunRegistry.ReadStoreTaskState(handle, relative));

                // Key without UserEnabledStartupOnce: concurrent mismatch leaves it absent; valid enable creates it consistently.
                var absentOnceRel = $@"{StateRoot}\{ChatGptFamily}\App";
                using (var key2 = root.CreateSubKey(absentOnceRel, writable: true)!)
                {
                    key2.SetValue("State", 1, RegistryValueKind.DWord);
                }
                Assert.False(WindowsStartupRunRegistry.CompareStoreTaskState(handle, absentOnceRel, before: 0, after: 2, default));
                using (var verifyMismatch = root.OpenSubKey(absentOnceRel)!)
                {
                    Assert.Equal(1, verifyMismatch.GetValue("State"));
                    Assert.Null(verifyMismatch.GetValue("UserEnabledStartupOnce"));
                }
                Assert.True(WindowsStartupRunRegistry.CompareStoreTaskState(handle, absentOnceRel, before: 1, after: 2, default));
                using (var verifyMatch = root.OpenSubKey(absentOnceRel)!)
                {
                    Assert.Equal(2, verifyMatch.GetValue("State"));
                    Assert.Equal(1, verifyMatch.GetValue("UserEnabledStartupOnce"));
                }
            }
        }
        finally { DeleteTempDir(directory); }
    }

    [Fact]
    public async Task Firefox_HKCU_Run_supports_enable_external_disable_reenable_and_06_07_exact_restore()
    {
        using var env = new IsolatedStartupFixture();
        var firefoxExe = env.CreateExe("firefox.exe");
        env.Products.Set(firefoxExe, new("Firefox", "Mozilla Corporation", "firefox.exe"), "Mozilla Corporation");
        var raw = new StartupRunValue("Mozilla-Firefox-308046B0AF4A39CB", 1,
            Encoding.Unicode.GetBytes($"\"{firefoxExe}\" -os-autostart\0"));
        env.UserRunRegistry.Value = raw;
        byte[] initialDisabled = [7, 0, 0, 0, 0x69, 0xA2, 0x53, 0xDA, 0xE8, 0xE7, 0xDC, 0x01];
        env.Registry.Put(RegistryHive.CurrentUser, RegistryView.Registry64,
            FakeStartupRegistry.ApprovalPrefix + "Run", raw.Name, initialDisabled);

        // 07... Disabled state is eligible and restores exact 12 bytes on revert.
        var entry = Assert.Single((await env.UserRunInventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Disabled, entry.Status);
        Assert.True(entry.CanChange);

        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(entry, true, default)).Status);
        var enabled = Assert.Single((await env.UserRunInventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Enabled, enabled.Status);
        Assert.Equal(StartupApproval.EnabledBytes, env.ReadApproval(RegistryHive.CurrentUser, "Run", raw.Name));

        // Revert restores exact original 07... bytes.
        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(enabled, false, default)).Status);
        Assert.Equal(initialDisabled, env.ReadApproval(RegistryHive.CurrentUser, "Run", raw.Name));

        // Enable again, then simulate Windows disabling it externally with a brand new timestamp.
        var disabledAgain = Assert.Single((await env.UserRunInventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(disabledAgain, true, default)).Status);
        byte[] externalDisabled = [3, 0, 0, 0, 0x99, 0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22];
        env.Registry.Put(RegistryHive.CurrentUser, RegistryView.Registry64,
            FakeStartupRegistry.ApprovalPrefix + "Run", raw.Name, externalDisabled);

        // Must NOT be bricked by a conflicting approval journal; can enable cleanly again.
        var afterExternal = Assert.Single((await env.UserRunInventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Disabled, afterExternal.Status);
        Assert.True(afterExternal.CanChange);
        Assert.Null(afterExternal.Protection);
        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(afterExternal, true, default)).Status);
        Assert.Equal(StartupStatus.Enabled, Assert.Single((await env.UserRunInventory.LoadAsync(default)).Entries).Status);
        Assert.True(raw.Matches(env.UserRunRegistry.Value));
    }

    [Fact]
    public async Task Canon_IJNetworkScanner_with_Microsoft_Windows_in_ProductName_is_eligible_while_real_security_and_OS_stay_protected()
    {
        using var env = new IsolatedStartupFixture();
        var canonExe = env.CreateExe("CNMNSST2.exe");
        env.Products.Set(canonExe, new("Canon IJ Network Scanner Selector EX2 for Microsoft Windows", "CANON INC.", "CNMSST2.EXE"), "CANON INC.");
        var canonVal = new StartupRunValue("IJNetworkScannerSelectorEX2", 1, Encoding.Unicode.GetBytes($"{canonExe} /FORCE\0"));
        env.MachineRun32Registry.Value = canonVal;
        byte[] enabled06 = [6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        env.Registry.Put(RegistryHive.LocalMachine, RegistryView.Registry64,
            FakeStartupRegistry.ApprovalPrefix + "Run32", canonVal.Name, enabled06);

        var canon = Assert.Single((await env.Machine32Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupSource.MachineRun32, canon.Source);
        Assert.Equal(StartupStatus.Enabled, canon.Status);
        Assert.True(canon.CanChange);
        Assert.Null(canon.Protection);

        // Toggle off and back on -> restores exact original 06... bytes without deleting HKLM Run32 value.
        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(canon, false, default)).Status);
        Assert.Equal(3, env.ReadApproval(RegistryHive.LocalMachine, "Run32", canonVal.Name)![0]);
        var disabled = Assert.Single((await env.Machine32Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupChangeStatus.Applied, (await env.Changes.SetEnabledAsync(disabled, true, default)).Status);
        Assert.Equal(enabled06, env.ReadApproval(RegistryHive.LocalMachine, "Run32", canonVal.Name));
        Assert.True(canonVal.Matches(env.MachineRun32Registry.Value));

        // Protected OS, antivirus, password manager, driver/service remain strictly protected.
        var policy = new StartupPolicy(env.Products);
        Assert.NotNull(policy.RegistryProtection(new("Microsoft® Windows® Operating System", "Microsoft Corporation", "SecurityHealthSystray.exe"),
            "SecurityHealth", @"%windir%\system32\SecurityHealthSystray.exe"));
        Assert.NotNull(policy.RegistryProtection(new("Realtek HD Audio Universal Service", "Realtek Semiconductor", "RtkAudUService.exe"),
            "RtkAudUService", @"C:\WINDOWS\System32\DriverStore\FileRepository\realtek\RtkAudUService64.exe -background"));
        Assert.NotNull(policy.RegistryProtection(new("Kaspersky Password Manager", "AO Kaspersky Lab", "kpm.exe"),
            "kpm", @"C:\Program Files (x86)\Kaspersky Lab\kpm.exe autoStart"));
        Assert.NotNull(policy.RegistryProtection(new("Windows Defender Core", "Microsoft Corporation", "MsMpEng.exe"),
            "Defender", @"C:\Program Files\Defender\MsMpEng.exe"));
    }

    [Fact]
    public async Task MachineRun32_with_HKCU_disabled_override_uses_user_backup_store_without_requiring_elevation()
    {
        using var env = new IsolatedStartupFixture(machineScopedBackups: true);
        var lightshotExe = env.CreateExe("Lightshot.exe");
        env.Products.Set(lightshotExe, new("Lightshot", "Skillbrains", "Lightshot.exe"), "Skillbrains");
        var raw = new StartupRunValue("Lightshot", 1, Encoding.Unicode.GetBytes(lightshotExe + "\0"));
        env.MachineRun32Registry.Value = raw;
        env.MachineRun32Registry.SimulateRequiresElevation = true;
        env.Registry.Approve(RegistryHive.CurrentUser, "Run32", "Lightshot", 3);
        env.Registry.Approve(RegistryHive.LocalMachine, "Run32", "Lightshot", 2);

        var entry = Assert.Single((await env.Machine32Inventory.LoadAsync(default)).Entries);
        Assert.Equal(StartupStatus.Disabled, entry.Status);
        Assert.True(entry.CanChange);
        Assert.False(entry.RequiresElevation); // Target hive is HKCU, so no UAC required.

        // Even with machineScoped=true on the machine backup store, enabling uses userApprovalBackups cleanly.
        var result = await env.Changes.SetEnabledAsync(entry, true, default);
        Assert.Equal(StartupChangeStatus.Applied, result.Status);
        Assert.Equal(StartupApproval.EnabledBytes, env.ReadApproval(RegistryHive.CurrentUser, "Run32", "Lightshot"));
    }

    [Fact]
    public void ScheduledTask_recognizes_current_user_by_domain_username_in_addition_to_SID()
    {
        using var env = new IsolatedStartupFixture();
        var appExe = env.CreateExe("UserAgent.exe");
        env.Products.Set(appExe, new("Vendor Helper", "Vendor Inc", "UserAgent.exe"), "Vendor Inc");
        using var identity = WindowsIdentity.GetCurrent();
        var userName = identity.Name;
        var xml = $"""
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Principals><Principal id="Author"><UserId>{userName}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
              <Triggers><LogonTrigger><UserId>{userName}</UserId></LogonTrigger></Triggers>
              <Actions Context="Author"><Exec><Command>{appExe}</Command></Exec></Actions>
            </Task>
            """;

        var parsed = env.Tasks.Parse(@"\Vendor\UserAgent", "UserAgent", true, xml);
        Assert.NotNull(parsed);
        Assert.True(parsed!.CanChange);
        Assert.False(parsed.RequiresElevation);
    }

    [StandardUserFact]
    public async Task Batch_apply_consolidates_elevated_items_into_one_call_handles_partial_failure_discard_and_uac_cancel()
    {
        using var env = new IsolatedStartupFixture();
        var firefoxExe = env.CreateExe("firefox.exe");
        env.Products.Set(firefoxExe, new("Firefox", "Mozilla Corporation", "firefox.exe"), "Mozilla Corporation");
        var firefoxRaw = new StartupRunValue("Mozilla-Firefox", 1, Encoding.Unicode.GetBytes($"\"{firefoxExe}\" -os-autostart\0"));
        env.UserRunRegistry.Value = firefoxRaw;
        env.Registry.Approve(RegistryHive.CurrentUser, "Run", firefoxRaw.Name, 3);

        var canonExe = env.CreateExe("CNMNSST2.exe");
        env.Products.Set(canonExe, new("Canon IJ for Microsoft Windows", "CANON INC.", "CNMNSST2.exe"), "CANON INC.");
        var canonRaw = new StartupRunValue("IJNetworkScannerSelectorEX2", 1, Encoding.Unicode.GetBytes(canonExe + "\0"));
        env.MachineRun32Registry.Value = canonRaw;
        env.MachineRun32Registry.SimulateRequiresElevation = true;
        env.Registry.Approve(RegistryHive.LocalMachine, "Run32", canonRaw.Name, 2);

        var wavesExe = env.CreateExe("WavesLocalServer.exe");
        env.Products.Set(wavesExe, new("WavesLocalServer", "Waves Audio Ltd.", "WavesLocalServer.exe"), "Waves Inc");
        env.CreateCommonShortcut("WavesLocalServer.lnk", wavesExe);
        env.ApprovalStore.SimulateCommonRequiresElevation = true;
        env.Registry.Approve(RegistryHive.LocalMachine, "StartupFolder", "WavesLocalServer.lnk", 2);

        var executor = new BatchRecordingElevatedExecutor();
        var changes = env.CreateChanges(executor);
        var inventory = new StartupInventory([env.UserRun, env.MachineRun32, env.Folders]);
        var confirmation = new AutoConfirm { Approved = true };
        var vm = new StartupViewModel(inventory, changes, confirmation, new NoOpExternalNavigation());
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.TotalCount);

        // Stage all 3 and discard -> nothing written, pending cleared.
        foreach (var row in vm.Rows) vm.StageChangeCommand.Execute(row);
        Assert.Equal(3, vm.PendingCount);
        vm.DiscardCommand.Execute(null);
        Assert.Equal(0, vm.PendingCount);
        Assert.Empty(executor.Batches);

        // Stage all 3 and apply with partial elevated failure (1 Applied, 1 Unconfirmed) + 1 local Applied.
        foreach (var row in vm.Rows) vm.StageChangeCommand.Execute(row);
        executor.BatchResponder = batch => batch.Select((intent, idx) => idx == 0
            ? new StartupChangeResult(StartupChangeStatus.Applied, LocalizationService.Source("Startup.ApprovalDisabled"))
            : new StartupChangeResult(StartupChangeStatus.Unconfirmed, LocalizationService.Source("Startup.ElevatedChangeUnconfirmed"))).ToArray();

        await vm.ApplyCommand.ExecuteAsync(null);
        // Consolidated elevation: 2 elevated entries went in a SINGLE batch call (one UAC prompt).
        var singleBatch = Assert.Single(executor.Batches);
        Assert.Equal(2, singleBatch.Count);
        Assert.Equal(0, vm.PendingCount);
        Assert.Contains("2", vm.Message, StringComparison.Ordinal);
        Assert.Contains("3", vm.Message, StringComparison.Ordinal);
        Assert.Equal(StartupStatus.Enabled, vm.Rows.Single(r => r.Entry.Name == firefoxRaw.Name).Entry.Status);
        Assert.Contains(env.History.Records, r => r.Status == HistoryStatus.Interrupted);
        Assert.Equal(2, env.History.Records.Count(r => r.Status == HistoryStatus.Success));

        // UAC cancel on elevated items leaves non-elevated items untouched when cancelled by user token.
        executor.Batches.Clear();
        executor.BatchResponder = batch => batch.Select(_ =>
            new StartupChangeResult(StartupChangeStatus.Cancelled, LocalizationService.Source("Message.AdministratorApprovalWasCanceled"))).ToArray();
        var canonRow = vm.Rows.Single(r => r.Entry.Name == canonRaw.Name);
        vm.StageChangeCommand.Execute(canonRow);
        var historyBefore = env.History.Records.Count;
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Single(executor.Batches);
        Assert.Equal(historyBefore, env.History.Records.Count); // UAC cancel does not pollute History with failure.
    }

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("pt-BR", AppTheme.Light)]
    [InlineData("en-US", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    public Task Startup_page_renders_Store_Run_and_protected_entries_in_PT_BR_EN_US_Dark_and_Light(string language, AppTheme theme) =>
        WpfTestThread.Run(async () =>
        {
            var previousLanguage = LocalizationService.Current.Culture.Name;
            var themes = new ThemeService(new StubSettingsService(), Application.Current);
            LocalizationService.Current.Apply(language);
            themes.Apply(theme);

            var claude = MakeStoreEntry(ClaudeFamily, "Claude", "ClaudeStartup", "Claude", 0, elevated: true, matchesDesktopUser: true);
            var differentUserStore = MakeStoreEntry(CopilotFamily, "IdentityHelper", "WebViewHostStartupId", "Copilot", 1, elevated: true, matchesDesktopUser: false);
            var protectedSecurity = new StartupEntry("MachineRun64:SECURITYHEALTH", "SecurityHealth", "Microsoft Corporation",
                StartupSource.MachineRun64, StartupStatus.Enabled, "HKLM Run · SecurityHealth",
                @"C:\Windows\System32\SecurityHealthSystray.exe", null, null,
                Protection: LocalizationService.Source("Message.TheEntryIsAssociatedWithSecurityAuthenticationOr"), Fingerprint: "sec");

            var inventory = new StaticStartupInventory([claude, differentUserStore, protectedSecurity]);
            var vm = new StartupViewModel(inventory, new NoOpStartupChanges(), new AutoConfirm(), new NoOpExternalNavigation(), new StubWindowsTools());
            await vm.RefreshCommand.ExecuteAsync(null);

            Assert.Equal(3, vm.TotalCount);
            Assert.Equal(1, vm.EnabledCount);
            Assert.Equal(2, vm.DisabledCount);
            Assert.True(vm.Rows.Single(r => r.Name == "Claude").Entry.CanChange);
            Assert.True(vm.Rows.Single(r => r.Name == "Copilot").CanManageInWindows);
            Assert.False(vm.Rows.Single(r => r.Name == "SecurityHealth").CanManageInWindows);

            var expectedDiffUser = PresentationText.Translate(LocalizationService.Source("Startup.StoreTaskStandardSession"),
                CultureInfo.GetCultureInfo(language));
            Assert.False(string.IsNullOrWhiteSpace(expectedDiffUser));
            Assert.NotEqual("Startup.StoreTaskStandardSession", expectedDiffUser);

            var page = new StartupPage { DataContext = vm };
            var window = new Window { Width = 1080, Height = 760, Content = page };
            window.Show();
            try
            {
                window.UpdateLayout();
                var grid = page.FindName("StartupGrid") as DataGrid;
                Assert.NotNull(grid);
                Assert.Equal(3, grid!.Items.Count);
            }
            finally
            {
                window.Close();
                LocalizationService.Current.Apply(previousLanguage);
                themes.Apply(AppTheme.Light);
            }
        });

    [Fact]
    public Task Capture_etapa1_visual_evidence_when_explicitly_enabled() => WpfTestThread.Run(async () =>
    {
        var outputDir = Environment.GetEnvironmentVariable("WINCORE_CAPTURE_ETAPA1_EVIDENCE");
        if (string.IsNullOrWhiteSpace(outputDir)) return;
        Directory.CreateDirectory(outputDir);

        var previousLanguage = LocalizationService.Current.Culture.Name;
        var themes = new ThemeService(new StubSettingsService(), Application.Current);
        try
        {
            // 1. Standard mode (PT-BR, Dark) — Store switches + UAC-eligible machine entry selected + protected entries.
            await RenderCaptureAsync(outputDir, "01-standard-mode-ptBR-dark.png", "pt-BR", AppTheme.Dark,
                BuildShowcaseEntries(adminMode: false), selectName: "IJNetworkScannerSelectorEX2");

            // 2. Administrator mode (PT-BR, Dark) — Store apps keep switches (same interactive user) + policy/protected contrast.
            await RenderCaptureAsync(outputDir, "02-admin-mode-ptBR-dark.png", "pt-BR", AppTheme.Dark,
                BuildShowcaseEntries(adminMode: true), selectName: "Claude");

            // 3. Pending changes (PT-BR, Light) — 4 staged changes ready for batch apply/discard.
            await RenderCaptureAsync(outputDir, "03-pending-changes-ptBR-light.png", "pt-BR", AppTheme.Light,
                BuildShowcaseEntries(adminMode: true), selectName: "ChatGPT",
                stageNames: ["Claude", "ChatGPT", "Canon PRINT", "Mozilla-Firefox-308046B0AF4A39CB"]);

            // 4. Batch apply with confirmed + unconfirmed results (PT-BR, Dark) — Copilot Unconfirmed visible in BatchDetails.
            await RenderCaptureAsync(outputDir, "04-batch-confirmed-unconfirmed-ptBR-dark.png", "pt-BR", AppTheme.Dark,
                BuildShowcaseEntries(adminMode: true), selectName: "Copilot",
                stageNames: ["Claude", "Copilot", "Canon PRINT"], applyBatchWithUnconfirmedName: "Copilot");

            // 5. Administrator mode (EN-US, Light).
            await RenderCaptureAsync(outputDir, "05-admin-mode-enUS-light.png", "en-US", AppTheme.Light,
                BuildShowcaseEntries(adminMode: true), selectName: "Claude");

            // 6. Batch apply confirmed + unconfirmed (EN-US, Dark).
            await RenderCaptureAsync(outputDir, "06-batch-unconfirmed-enUS-dark.png", "en-US", AppTheme.Dark,
                BuildShowcaseEntries(adminMode: true), selectName: "Copilot",
                stageNames: ["Claude", "Copilot", "Canon PRINT"], applyBatchWithUnconfirmedName: "Copilot");

            // 7. Protected entries & Windows-policy Store entry (PT-BR, Dark) — filter Protected visible on screen.
            await RenderCaptureAsync(outputDir, "07-protected-entries-ptBR-dark.png", "pt-BR", AppTheme.Dark,
                BuildShowcaseEntries(adminMode: true), selectName: "SecurityHealth", statusFilter: StartupFilter.Protected);
        }
        finally
        {
            LocalizationService.Current.Apply(previousLanguage);
            themes.Apply(AppTheme.Light);
        }

        async Task RenderCaptureAsync(string dir, string fileName, string language, AppTheme theme,
            List<StartupEntry> entries, string? selectName = null, string[]? stageNames = null,
            string? applyBatchWithUnconfirmedName = null, StartupFilter? statusFilter = null)
        {
            LocalizationService.Current.Apply(language);
            themes.Apply(theme);

            var liveEntries = entries.ToList();
            var inventory = new MutableStartupInventory(liveEntries);
            var changes = new ShowcaseBatchChanges(liveEntries, applyBatchWithUnconfirmedName);
            var vm = new StartupViewModel(inventory, changes, new AutoConfirm { Approved = true },
                new NoOpExternalNavigation(), new StubWindowsTools());
            await vm.RefreshCommand.ExecuteAsync(null);

            if (stageNames is not null)
            {
                foreach (var name in stageNames)
                {
                    var row = vm.Rows.First(r => r.Name == name);
                    vm.StageChangeCommand.Execute(row);
                }
            }

            if (applyBatchWithUnconfirmedName is not null)
                await vm.ApplyCommand.ExecuteAsync(null);

            if (statusFilter is { } filter)
                vm.SelectedStatus = vm.StatusOptions.First(option => option.Value == filter);

            if (selectName is not null)
                vm.SelectedRow = vm.Rows.FirstOrDefault(r => r.Name == selectName);

            var page = new StartupPage { DataContext = vm };
            var surface = new Border
            {
                Background = (Brush)Application.Current.Resources["WindowBgBrush"],
                Child = page,
            };
            var window = new Window
            {
                Width = 1220,
                Height = 840,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Left = -2400,
                Top = 0,
                Content = surface,
                Background = (Brush)Application.Current.Resources["WindowBgBrush"],
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Render);
                await Task.Delay(80);
                window.UpdateLayout();

                var width = Math.Max(1, (int)Math.Ceiling(surface.ActualWidth));
                var height = Math.Max(1, (int)Math.Ceiling(surface.ActualHeight));
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                await using var stream = File.Create(Path.Combine(dir, fileName));
                encoder.Save(stream);
            }
            finally { window.Close(); }
        }
    });

    private static List<StartupEntry> BuildShowcaseEntries(bool adminMode) =>
    [
        MakeStoreEntry(ClaudeFamily, "Claude", "ClaudeStartup", "Claude", 0, elevated: adminMode, matchesDesktopUser: true),
        MakeStoreEntry(ChatGptFamily, "App", "App", "ChatGPT", 1, elevated: adminMode, matchesDesktopUser: true),
        MakeStoreEntry(CanonPrintFamily, "App", "CanonPRINT", "Canon PRINT", 2, elevated: adminMode, matchesDesktopUser: true),
        MakeStoreEntry(CopilotFamily, "IdentityHelper", "WebViewHostStartupId", "Copilot", 1, elevated: adminMode, matchesDesktopUser: true),
        new("UserRun:MOZILLA-FIREFOX-308046B0AF4A39CB", "Mozilla-Firefox-308046B0AF4A39CB", "Mozilla Corporation",
            StartupSource.UserRun, StartupStatus.Disabled, "HKCU Run · Mozilla-Firefox-308046B0AF4A39CB",
            @"C:\Program Files\Mozilla Firefox\firefox.exe", "-os-autostart", null, Recognized: false,
            Protection: null, Fingerprint: "fp-firefox"),
        new("MachineRun32:IJNETWORKSCANNERSELECTOREX2", "IJNetworkScannerSelectorEX2", "CANON INC.",
            StartupSource.MachineRun32, StartupStatus.Enabled, "HKLM Run (32 bits) · IJNetworkScannerSelectorEX2",
            @"C:\Program Files (x86)\Canon\IJ Network Scanner Selector EX2\CNMNSST2.exe", "/FORCE", null,
            Protection: null, Fingerprint: "fp-canon-ij")
        {
            RequiresElevation = !adminMode,
        },
        new("CommonFolder:WAVESLOCALSERVER.LNK", "WavesLocalServer", "Waves Audio Ltd.",
            StartupSource.CommonFolder, StartupStatus.Enabled, @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Startup\WavesLocalServer.lnk",
            @"C:\ProgramData\Waves Audio\WavesLocalServer\WavesLocalServer.exe", null, null,
            Protection: null, Fingerprint: "fp-waves")
        {
            RequiresElevation = !adminMode,
        },
        new("task:\\Microsoft\\Office\\Office Feature Updates Logon", "Office Feature Updates Logon", "Microsoft Corporation",
            StartupSource.ScheduledTask, StartupStatus.Enabled, @"\Microsoft\Office\Office Feature Updates Logon",
            @"C:\Program Files\Microsoft Office\root\Office16\sdxhelper.exe", "/onlogon", null,
            Protection: null, Fingerprint: "fp-office")
        {
            RequiresElevation = !adminMode,
            ChangeNote = LocalizationService.Source("Startup.TaskMultipleTriggersNote"),
        },
        MakeStoreEntry("PolicyManaged.CorpAgent_8wekyb3d8bbwe", "App", "CorpTask", "Corporate Policy Agent", 3, elevated: adminMode, matchesDesktopUser: true),
        new("MachineRun64:SECURITYHEALTH", "SecurityHealth", "Microsoft Corporation",
            StartupSource.MachineRun64, StartupStatus.Enabled, "HKLM Run (64 bits) · SecurityHealth",
            @"C:\Windows\System32\SecurityHealthSystray.exe", null, null,
            Protection: LocalizationService.Source("Message.TheEntryIsAssociatedWithSecurityAuthenticationOr"), Fingerprint: "fp-sec"),
        new("UserRun:KPM", "kpm", "AO Kaspersky Lab",
            StartupSource.UserRun, StartupStatus.Enabled, "HKCU Run · kpm",
            @"C:\Program Files (x86)\Kaspersky Lab\kpm.exe", "autoStart", null,
            Protection: LocalizationService.Source("Message.TheEntryIsAssociatedWithSecurityAuthenticationOr"), Fingerprint: "fp-kpm"),
    ];

    private sealed class MutableStartupInventory(List<StartupEntry> entries) : IStartupInventory
    {
        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new StartupInventoryResult(entries.ToArray(), []));
    }

    private sealed class ShowcaseBatchChanges(List<StartupEntry> entries, string? unconfirmedName) : IStartupChanges
    {
        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token)
        {
            if (string.Equals(expected.DisplayName ?? expected.Name, unconfirmedName, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new StartupChangeResult(StartupChangeStatus.Unconfirmed,
                    LocalizationService.Source("Message.TheValueWasWrittenButItsFinalState")));
            }

            var index = entries.FindIndex(item => item.Id == expected.Id);
            if (index >= 0)
            {
                entries[index] = entries[index] with
                {
                    Status = enabled ? StartupStatus.Enabled : StartupStatus.Disabled,
                    Stored = !enabled,
                    Fingerprint = $"{entries[index].Fingerprint}-{(enabled ? "on" : "off")}",
                };
            }
            return Task.FromResult(new StartupChangeResult(StartupChangeStatus.Applied,
                LocalizationService.Source("Message.ChangesTakeEffectAtTheNextSignIn")));
        }
    }

    private static StartupEntry MakeStoreEntry(string family, string appId, string taskId, string displayName, int? state,
        bool elevated, bool matchesDesktopUser)
    {
        var (status, fingerprint, _) = StartupStoreTaskSource.Evaluate(state);
        var protectionKey = StartupStoreTaskSource.ProtectionKey(state, elevated, duplicate: false, writable: true, matchesDesktopUser: matchesDesktopUser);
        return new($"store:{family}!{appId}:{taskId}", displayName, null, StartupSource.StoreTask, status, family, null, null, null,
            Protection: protectionKey is null ? null : LocalizationService.Source(protectionKey), Fingerprint: fingerprint);
    }

    private static StartupChangeResult SetStore(StartupEntry entry, bool enabled) =>
        StartupStoreTaskSource.SetEnabled(entry, enabled, () => new(StartupChangeStatus.Conflict, "conflict"));

    private static void WithStoreHooks(bool elevated, bool matchesDesktopUser,
        Func<string, string, int?> read, Func<string, string, int, int, CancellationToken, bool> compare, Action action)
    {
        var oldRead = StartupStoreTaskSource.ReadState;
        var oldCompare = StartupStoreTaskSource.CompareState;
        var oldElevated = StartupStoreTaskSource.IsElevatedSession;
        var oldDesktop = StartupStoreTaskSource.MatchesInteractiveDesktopUser;
        StartupStoreTaskSource.ReadState = read;
        StartupStoreTaskSource.CompareState = compare;
        StartupStoreTaskSource.IsElevatedSession = () => elevated;
        StartupStoreTaskSource.MatchesInteractiveDesktopUser = () => matchesDesktopUser;
        try { action(); }
        finally
        {
            StartupStoreTaskSource.ReadState = oldRead;
            StartupStoreTaskSource.CompareState = oldCompare;
            StartupStoreTaskSource.IsElevatedSession = oldElevated;
            StartupStoreTaskSource.MatchesInteractiveDesktopUser = oldDesktop;
        }
    }

    private static string CreateIsolatedTempDir(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), "WinCorePostRc25Etapa1Tests", $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteTempDir(string path)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); return; }
            catch (IOException) when (attempt < 5) { Thread.Sleep(100); }
        }
    }

    private sealed class IsolatedStartupFixture : IDisposable
    {
        public string Root { get; } = CreateIsolatedTempDir("fixture");
        public string Personal => Path.Combine(Root, "personal");
        public string Common => Path.Combine(Root, "common");
        public FakeStartupRegistry Registry { get; } = new();
        public MapProducts Products { get; } = new();
        public FakeHistoryService History { get; } = new();
        public FlexibleApprovalStore ApprovalStore { get; }
        public FlexibleRunRegistry UserRunRegistry { get; }
        public FlexibleRunRegistry MachineRun32Registry { get; }
        public StartupBackupStore LegacyBackups { get; }
        public StartupFolderSource Folders { get; }
        public StartupRunSource UserRun { get; }
        public StartupRunSource MachineRun32 { get; }
        public StartupTaskSource Tasks { get; }
        public IStartupInventory UserRunInventory { get; }
        public IStartupInventory Machine32Inventory { get; }
        public StartupChanges Changes { get; }

        public IsolatedStartupFixture(bool machineScopedBackups = false)
        {
            Directory.CreateDirectory(Personal);
            Directory.CreateDirectory(Common);
            ApprovalStore = new(Registry);
            UserRunRegistry = new(Registry, StartupSource.UserRun);
            MachineRun32Registry = new(Registry, StartupSource.MachineRun32);
            LegacyBackups = new(Path.Combine(Root, "legacy-backups"));
            var policy = new StartupPolicy(Products);
            Folders = new(Personal, Common, Registry, new SimpleLinks(), Products, policy, LegacyBackups,
                ApprovalStore,
                new FunctionalStateStore(Path.Combine(Root, "user-folder-approval")),
                new FunctionalStateStore(Path.Combine(Root, "common-folder-approval")));
            UserRun = new(UserRunRegistry, Registry, Products, policy,
                new StartupRunBackups(Path.Combine(Root, "user-run-backups")), StartupSource.UserRun);
            MachineRun32 = new(MachineRun32Registry, Registry, Products, policy,
                new StartupRunBackups(Path.Combine(Root, "machine-run32-backups"), machineScoped: machineScopedBackups),
                StartupSource.MachineRun32,
                new StartupRunBackups(Path.Combine(Root, "user-override-run32-backups")));
            Tasks = new(Products, policy,
                new FunctionalStateStore(Path.Combine(Root, "user-task-backups")),
                new FunctionalStateStore(Path.Combine(Root, "machine-task-backups")),
                static () => true);
            UserRunInventory = new StartupInventory([UserRun]);
            Machine32Inventory = new StartupInventory([MachineRun32]);
            Changes = CreateChanges();
        }

        public StartupChanges CreateChanges(IElevatedStartupExecutor? elevated = null) =>
            new(Folders, LegacyBackups, new WindowsStartupFileMove(), History,
                run: UserRun, machine: new MachineStartupSources(MachineRun32, MachineRun32), tasks: Tasks, elevated: elevated);

        public string CreateExe(string name)
        {
            var path = Path.Combine(Root, name);
            File.WriteAllText(path, "synthetic");
            return path;
        }

        public string CreateCommonShortcut(string name, string target)
        {
            var path = Path.Combine(Common, name);
            File.WriteAllText(path, target);
            return path;
        }

        public byte[]? ReadApproval(RegistryHive hive, string kind, string name)
        {
            var map = Registry.Read(hive, RegistryView.Registry64, FakeStartupRegistry.ApprovalPrefix + kind);
            return map.TryGetValue(name, out var value) ? value as byte[] : null;
        }

        public void Dispose() => DeleteTempDir(Root);
    }

    private sealed class SimpleLinks : IStartupShortcutReader
    {
        public StartupTarget Read(string path) => StartupPaths.Executable(File.ReadAllText(path), null, expand: false);
    }

    private sealed class MapProducts : IStartupProductReader
    {
        private readonly Dictionary<string, (StartupProduct Product, string? Signer)> _map = new(StringComparer.OrdinalIgnoreCase);
        public void Set(string path, StartupProduct product, string? signer) => _map[path] = (product, signer);
        public StartupProduct? Read(string? path) => path is not null && _map.TryGetValue(path, out var entry) ? entry.Product : null;
        public string? VerifiedPublisher(string path) => _map.TryGetValue(path, out var entry) ? entry.Signer : null;
    }

    private sealed class FlexibleApprovalStore(FakeStartupRegistry registry) : IStartupApprovalStore
    {
        public bool SimulateCommonRequiresElevation { get; set; }

        public bool CanModify(RegistryHive hive, string kind, out bool requiresElevation)
        {
            requiresElevation = hive == RegistryHive.LocalMachine && SimulateCommonRequiresElevation;
            return true;
        }

        public bool CompareExchange(RegistryHive hive, string kind, string name, byte[]? expected, byte[]? replacement, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var key = FakeStartupRegistry.ApprovalPrefix + kind;
            var map = registry.Read(hive, RegistryView.Registry64, key);
            var current = map.TryGetValue(name, out var val) ? val as byte[] : null;
            if (expected is null ? current is not null : current is null || !current.AsSpan().SequenceEqual(expected))
                return false;
            if (replacement is null)
            {
                if (map is Dictionary<string, object> mutable) mutable.Remove(name);
            }
            else
            {
                registry.Put(hive, RegistryView.Registry64, key, name, replacement.ToArray());
            }
            return true;
        }
    }

    private sealed class FlexibleRunRegistry(FakeStartupRegistry approvals, StartupSource scope) : IStartupRunRegistry
    {
        public StartupRunValue? Value { get; set; }
        public bool SimulateRequiresElevation { get; set; }
        public bool SupportsApprovalChanges => true;
        public bool CanElevate => true;
        public bool RequiresElevation => SimulateRequiresElevation;
        public IReadOnlyList<StartupRunValue> Read() => Value is { } value ? [value] : [];
        public string? WriteRestriction() => null;

        public bool CompareApproval(StartupRunValue expected, RegistryHive targetHive, byte[]? before, byte[]? after, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!expected.Matches(Value)) return false;
            var kind = scope == StartupSource.MachineRun32 ? "Run32" : "Run";
            return new FlexibleApprovalStore(approvals).CompareExchange(targetHive, kind, expected.Name, before, after, token);
        }

        public bool CompareExchange(string name, StartupRunValue? expected, StartupRunValue? replacement, string approval, CancellationToken token) =>
            throw new InvalidOperationException("Native StartupApproved should be used.");
    }

    private sealed class BatchRecordingElevatedExecutor : IElevatedStartupExecutor
    {
        public List<IReadOnlyList<StartupIntent>> Batches { get; } = [];
        public Func<IReadOnlyList<StartupIntent>, IReadOnlyList<StartupChangeResult>>? BatchResponder { get; set; }

        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token) =>
            Task.FromResult(new StartupChangeResult(StartupChangeStatus.Applied, "ok"));

        public Task<IReadOnlyList<StartupChangeResult>> ApplyBatchAsync(IReadOnlyList<StartupIntent> intents, CancellationToken token)
        {
            Batches.Add(intents.ToArray());
            var results = BatchResponder?.Invoke(intents)
                ?? intents.Select(_ => new StartupChangeResult(StartupChangeStatus.Applied, "ok")).ToArray();
            return Task.FromResult(results);
        }
    }

    private sealed class AutoConfirm : IStartupConfirmation
    {
        public bool Approved { get; set; } = true;
        public bool Confirm(string name, bool enable) => Approved;
        public bool ConfirmBatch(IReadOnlyList<StartupIntent> intents) => Approved;
    }

    private sealed class NoOpExternalNavigation : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => true;
        public bool OpenFileLocation(string path) => true;
    }

    private sealed class StaticStartupInventory(IReadOnlyList<StartupEntry> entries) : IStartupInventory
    {
        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new StartupInventoryResult(entries, []));
    }

    private sealed class NoOpStartupChanges : IStartupChanges
    {
        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token) =>
            Task.FromResult(new StartupChangeResult(StartupChangeStatus.Applied, "ok"));
    }

    private sealed class StubWindowsTools : IWindowsTools
    {
        public bool IsAvailable(WindowsTool tool) => true;
        public WindowsActionResult Open(WindowsTool tool, string? driveRoot = null) => new(true, "opened");
    }

    private sealed class StubSettingsService : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory => "";
        public string HistoryDatabasePath => "";
        public void Load() { }
        public void Save() { }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegLoadAppKeyW(string file, out SafeRegistryHandle result, uint samDesired, uint options, uint reserved);
}
