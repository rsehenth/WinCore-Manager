using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed class PostRc22Etapa3Tests
{
    private static string UniquePipeName() => $"WinCore.Manager.Test.{Guid.NewGuid():N}";

    [Fact]
    public async Task Single_instance_server_accepts_trusted_activation_and_disposes_pipe_cleanly()
    {
        var pipeName = UniquePipeName();
        var activations = 0;
        using (var server = SingleInstanceChannel.StartServer(
            pipeName,
            () => Interlocked.Increment(ref activations),
            () => false,
            isTrustedClient: _ => true))
        {
            using var peer = StartProbe(pipeName, "activate");
            await peer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, peer.ExitCode);
            Assert.Equal(1, activations);
        }

        // After disposal the pipe name is released and can be bound again immediately.
        using var rebound = SingleInstanceChannel.StartServer(
            pipeName,
            () => { },
            () => false,
            isTrustedClient: _ => true);
        using var peer2 = StartProbe(pipeName, "activate");
        await peer2.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, peer2.ExitCode);
    }

    [Fact]
    public async Task Single_instance_server_rejects_untrusted_image_invalid_commands_and_slow_clients()
    {
        var pipeName = UniquePipeName();
        var activations = 0;

        // Strict production peer validation rejects WinGetFixture.exe because its image != testhost.exe.
        using (var strictServer = SingleInstanceChannel.StartServer(
            pipeName,
            () => Interlocked.Increment(ref activations),
            () => false))
        {
            using var untrustedPeer = StartProbe(pipeName, "activate");
            await untrustedPeer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotEqual(0, untrustedPeer.ExitCode);
            Assert.Equal(0, activations);
        }

        // The synthetic EXE bypasses the image check. The pipe still validates the Windows user and session.
        using var server = SingleInstanceChannel.StartServer(
            pipeName,
            () => Interlocked.Increment(ref activations),
            () => false,
            isTrustedClient: _ => true);

        foreach (var mode in new[] { "invalid-command", "trailing-command", "oversized", "unterminated" })
        {
            using var badCmdPeer = StartProbe(pipeName, mode);
            await badCmdPeer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, badCmdPeer.ExitCode);
            Assert.Equal(0, activations);
        }

        // Silent external client hits server read timeout and is disconnected without blocking subsequent valid clients.
        using var silentPeer = StartProbe(pipeName, "silent");
        await silentPeer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, silentPeer.ExitCode);
        Assert.Equal(0, activations);

        using var validPeer = StartProbe(pipeName, "activate");
        await validPeer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, validPeer.ExitCode);
        Assert.Equal(1, activations);
    }

    [Fact]
    public async Task Single_instance_server_handles_concurrent_activation_requests()
    {
        var pipeName = UniquePipeName();
        var activations = 0;
        using var server = SingleInstanceChannel.StartServer(
            pipeName,
            () => Interlocked.Increment(ref activations),
            () => false,
            isTrustedClient: _ => true);

        var tasks = Enumerable.Range(0, 6).Select(async _ =>
        {
            using var peer = StartProbe(pipeName, "activate");
            await peer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            return peer.ExitCode;
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        Assert.All(results, code => Assert.Equal(0, code));
        Assert.Equal(6, activations);
    }

    [Fact]
    public async Task Single_instance_server_reports_shutting_down_without_reactivating()
    {
        var pipeName = UniquePipeName();
        var activations = 0;
        using var server = SingleInstanceChannel.StartServer(
            pipeName,
            () => Interlocked.Increment(ref activations),
            () => true,
            isTrustedClient: _ => true);

        using var peer = StartProbe(pipeName, "activate");
        await peer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, peer.ExitCode);
        Assert.Equal(0, activations);
    }

    [Fact]
    public async Task Single_instance_client_handles_missing_pipe_and_untrusted_server()
    {
        var missing = await SingleInstanceChannel.SendActivationAsync(UniquePipeName(), TimeSpan.FromMilliseconds(200));
        Assert.Equal(ActivationSendResult.TimeoutOrUnavailable, missing);

        var pipeName = UniquePipeName();
        using var rogue = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
        var accept = rogue.WaitForConnectionAsync();
        var result = await SingleInstanceChannel.SendActivationAsync(
            pipeName,
            TimeSpan.FromSeconds(2),
            isTrustedServer: _ => false);
        await accept.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(ActivationSendResult.InvalidServer, result);

        // Oversized line (> 32 bytes) is rejected by ReadLineAsync without allocating or activating.
        using var oversizedStream = new MemoryStream(Encoding.ASCII.GetBytes(new string('A', 40) + "\n"));
        Assert.Null(await SingleInstanceChannel.ReadLineAsync(oversizedStream, CancellationToken.None));
    }

    [Fact]
    public async Task Single_instance_client_does_not_send_to_a_different_executable_that_reserved_the_pipe()
    {
        var pipeName = UniquePipeName();
        var start = WinGetCancellationTests.Fixture("single-instance-probe");
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = true;
        start.ArgumentList.Add(pipeName);
        start.ArgumentList.Add("different-image-server");
        using var peer = Process.Start(start)!;
        Assert.Equal("ready", await peer.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Throws<System.ComponentModel.Win32Exception>(() =>
            SingleInstanceChannel.StartServer(pipeName, () => { }, () => false));
        var result = await SingleInstanceChannel.SendActivationAsync(pipeName, TimeSpan.FromSeconds(2),
            allowForeground: _ => throw new InvalidOperationException("Untrusted server received foreground permission."));

        Assert.Equal(ActivationSendResult.InvalidServer, result);
        await peer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, peer.ExitCode);
    }

    [Theory]
    [InlineData(PipeAccessRights.ChangePermissions)]
    [InlineData(PipeAccessRights.TakeOwnership)]
    public async Task Single_instance_pipe_denies_client_control_rights(PipeAccessRights controlRight)
    {
        var pipeName = UniquePipeName();
        using var server = SingleInstanceChannel.StartServer(pipeName,
            () => throw new InvalidOperationException("Unexpected activation."), () => false);
        using var client = new NamedPipeClientStream(".", pipeName, PipeAccessRights.ReadData | controlRight,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.ConnectAsync(1000));
    }

    [Fact]
    public async Task Single_instance_pipe_acl_limits_account_and_denies_anonymous_and_low_integrity_tokens()
    {
        var pipeName = UniquePipeName();
        using var server = SingleInstanceChannel.CreateServerPipe(pipeName);
        using var current = WindowsIdentity.GetCurrent();
        var acl = server.GetAccessControl();
        Assert.True(acl.AreAccessRulesProtected);
        var entries = acl.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>();
        var user = Assert.Single(entries, entry => entry.IdentityReference.Equals(current.User));
        Assert.Equal(PipeAccessRights.ReadData | PipeAccessRights.WriteData | PipeAccessRights.ReadAttributes |
            PipeAccessRights.ReadPermissions | PipeAccessRights.Synchronize, user.PipeAccessRights);
        var ownerRights = Assert.Single(entries, entry => !entry.IdentityReference.Equals(current.User));
        Assert.Equal(new SecurityIdentifier("S-1-3-4"), ownerRights.IdentityReference);
        Assert.Equal(PipeAccessRights.ReadPermissions, ownerRights.PipeAccessRights);

        foreach (var mode in new[] { "anonymous-client", "low-integrity-client" })
        {
            using var peer = StartProbe(pipeName, mode);
            await peer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(peer.ExitCode == 0, $"{mode} exited {peer.ExitCode}");
        }
    }

    [Fact]
    public void Secondary_instance_does_not_take_a_free_instance_lock_during_admin_handoff()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        using (var handoff = WinCoreInstanceLease.TryAcquire(root, transition: true))
        {
            Assert.NotNull(handoff);
            var reacquired = false;
            var contender = new Thread(() =>
            {
                using var retry = WinCoreInstanceLease.TryReacquire(root, TimeSpan.Zero);
                reacquired = retry is not null;
            });
            contender.Start();
            contender.Join();
            Assert.False(reacquired);
        }
        using var next = WinCoreInstanceLease.TryReacquire(root, TimeSpan.Zero);
        Assert.NotNull(next);
    }

    [Fact]
    public void Instance_identity_and_lease_isolate_paths_sessions_and_abandoned_mutexes()
    {
        var dirA = Path.Combine(Path.GetTempPath(), "WinCoreLeaseA-" + Guid.NewGuid().ToString("N"));
        var dirB = Path.Combine(Path.GetTempPath(), "WinCoreLeaseB-" + Guid.NewGuid().ToString("N"));
        var idA = InstanceIdentity.ForCurrentProcess(dirA);
        var idB = InstanceIdentity.ForCurrentProcess(dirB);
        Assert.NotEqual(idA.Key, idB.Key);
        Assert.NotEqual(idA.PipeName, idB.PipeName);
        Assert.Contains($".{Process.GetCurrentProcess().SessionId}.", idA.PipeName);

        var (lease1, failure1) = WinCoreInstanceLease.TryAcquireDetailed(dirA, transition: false, TimeSpan.Zero);
        Assert.NotNull(lease1);
        Assert.Equal(InstanceAcquireFailure.None, failure1);
        using (lease1)
        {
            // Mutex ownership is per-thread on Windows; verify contention from another thread.
            (WinCoreInstanceLease? Lease, InstanceAcquireFailure Failure) contender = default;
            var contenderThread = new Thread(() =>
                contender = WinCoreInstanceLease.TryAcquireDetailed(dirA, transition: false, TimeSpan.Zero));
            contenderThread.Start();
            contenderThread.Join();
            Assert.Null(contender.Lease);
            Assert.Equal(InstanceAcquireFailure.AlreadyHeld, contender.Failure);
        }

        // Re-acquirable once disposed (simulates normal or unexpected process exit releasing mutex handle).
        var (lease3, failure3) = WinCoreInstanceLease.TryAcquireDetailed(dirA, transition: false, TimeSpan.Zero);
        Assert.NotNull(lease3);
        Assert.Equal(InstanceAcquireFailure.None, failure3);
        lease3!.Dispose();

        // Abandoned mutex (thread exits without releasing) is safely recovered by the next instance.
        var dirAbandon = Path.Combine(Path.GetTempPath(), "WinCoreLeaseAbandon-" + Guid.NewGuid().ToString("N"));
        var abandonName = InstanceIdentity.ForCurrentProcess(dirAbandon).MutexName(transition: false);
        var t = new Thread(() =>
        {
            var m = new Mutex(false, abandonName);
            m.WaitOne(0);
            // Intentionally exit thread without ReleaseMutex to simulate crash/abandoned mutex.
        });
        t.Start();
        t.Join();
        var (recovered, recoveredFailure) = WinCoreInstanceLease.TryAcquireDetailed(dirAbandon, transition: false, TimeSpan.Zero);
        Assert.NotNull(recovered);
        Assert.Equal(InstanceAcquireFailure.None, recoveredFailure);
        recovered!.Dispose();
    }

    [Fact]
    public void Settings_start_with_windows_is_disabled_by_default_and_never_auto_enabled_from_imported_settings()
    {
        var root = Directory.CreateTempSubdirectory("wincore-startup-opt-").FullName;
        try
        {
            var localData = Path.Combine(root, "local");
            var portableDir = Path.Combine(root, "portable");
            Directory.CreateDirectory(portableDir);

            // Fresh settings: disabled by default.
            var fresh = new SettingsService(portableDir, localData);
            Assert.False(fresh.Settings.StartWithWindows);

            // Imported/copied settings.json with StartWithWindows=true, but no Windows Run registration.
            Directory.CreateDirectory(localData);
            File.WriteAllText(Path.Combine(localData, "settings.json"),
                """{"StartWithWindows":true,"AskBeforeClosing":false}""");
            var imported = new SettingsService(portableDir, localData);
            Assert.True(imported.Settings.StartWithWindows);
            Assert.False(imported.Settings.AskBeforeClosing);

            var store = new MemoryRunKeyStore();
            const string currentExe = @"D:\Apps\WinCore\WinCoreManager.exe";
            var reg = CreateRegistration(store, currentExe,
                path => string.Equals(path, currentExe, StringComparison.OrdinalIgnoreCase));
            var vm = new SettingsViewModel(imported, new EmptyHistoryService(), new OfflineWinGet(),
                null, null, new SelfUpdateViewModel(imported), reg);

            Assert.False(vm.StartWithWindows);
            Assert.Null(store.RunValue);
            Assert.True(vm.HasWindowsStartupNote);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Windows_startup_registration_handles_enable_disable_spaces_unicode_and_portable_update()
    {
        var unicodeDir = @"D:\Programas Test\WinCore Açãõ 日本語";
        var exe = Path.Combine(unicodeDir, "WinCoreManager.exe");
        var store = new MemoryRunKeyStore();
        var existingFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { exe };
        var reg = CreateRegistration(store, exe, path => existingFiles.Contains(path));

        Assert.Equal(WindowsStartupState.Disabled, reg.Inspect().State);

        var enableResult = reg.SetEnabled(true);
        Assert.True(enableResult.Success);
        Assert.Equal(WindowsStartupState.Enabled, enableResult.Status.State);
        Assert.Equal($"\"{exe}\" --windows-startup", store.RunValue?.Value);
        Assert.Equal(RegistryValueKind.String, store.RunValue?.Kind);

        // Simulated portable update in same folder preserves registration.
        var afterUpdate = reg.Inspect();
        Assert.Equal(WindowsStartupState.Enabled, afterUpdate.State);

        var disableResult = reg.SetEnabled(false);
        Assert.True(disableResult.Success);
        Assert.Equal(WindowsStartupState.Disabled, disableResult.Status.State);
        Assert.Null(store.RunValue);
    }

    [Fact]
    public void Windows_startup_registration_respects_external_disable_removal_stale_other_copy_and_invalid_entries()
    {
        const string exeA = @"D:\CopyA\WinCoreManager.exe";
        const string exeB = @"D:\CopyB\WinCoreManager.exe";
        var store = new MemoryRunKeyStore();
        var existingFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { exeA, exeB };
        var regA = CreateRegistration(store, exeA, path => existingFiles.Contains(path));
        var regB = CreateRegistration(store, exeB, path => existingFiles.Contains(path));

        Assert.True(regA.SetEnabled(true).Success);

        // 1. Disabled externally in Windows Task Manager (StartupApproved\Run = 03...)
        store.ApprovalBytes = [3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8];
        var disabledByWin = regA.Inspect();
        Assert.Equal(WindowsStartupState.DisabledByWindows, disabledByWin.State);
        // Inspect never silently re-enables!
        Assert.Equal(3, store.ApprovalBytes[0]);

        // Explicit user re-enable clears external disabled flag.
        Assert.True(regA.SetEnabled(true).Success);
        Assert.Equal(WindowsStartupState.Enabled, regA.Inspect().State);

        // 2. Another existing copy does NOT hijack CopyA's entry.
        var otherStatus = regB.Inspect();
        Assert.Equal(WindowsStartupState.AnotherCopyRegistered, otherStatus.State);
        var hijackAttempt = regB.SetEnabled(true);
        Assert.False(hijackAttempt.Success);
        Assert.Contains(exeA, store.RunValue?.Value?.ToString(), StringComparison.OrdinalIgnoreCase);

        // 3. Moved portable executable: CopyA no longer exists on disk -> StaleMissingExecutable.
        existingFiles.Remove(exeA);
        var staleStatus = regB.Inspect();
        Assert.Equal(WindowsStartupState.StaleMissingExecutable, staleStatus.State);
        // Removing stale entry clears it cleanly; enabling updates it to CopyB.
        Assert.True(regB.RemoveStaleEntry().Success);
        Assert.Equal(WindowsStartupState.Disabled, regB.Inspect().State);

        // 4. Non-WinCore entry in Run\WinCoreManager is never modified or deleted.
        store.RunValue = new(RegistryValueKind.String, "\"C:\\Tools\\OtherApp.exe\"");
        Assert.Equal(WindowsStartupState.InvalidOrOtherEntry, regB.Inspect().State);
        Assert.False(regB.SetEnabled(true).Success);
        Assert.False(regB.SetEnabled(false).Success);
        Assert.Equal("\"C:\\Tools\\OtherApp.exe\"", store.RunValue?.Value);
    }

    [Fact]
    public void Windows_startup_registration_handles_user_contexts_elevation_failures_and_updater_paths()
    {
        const string exe = @"D:\Apps\WinCore\WinCoreManager.exe";
        var store = new MemoryRunKeyStore();

        // Alternate admin credentials (shell user != elevated token user): refused!
        var mismatched = new WindowsStartupRegistration(
            store, () => exe, _ => true, () => new(false, true, null));
        Assert.Equal(WindowsStartupState.DifferentDesktopUser, mismatched.Inspect().State);
        Assert.False(mismatched.SetEnabled(true).Success);
        Assert.Null(store.RunValue);

        // Same-user elevated token: allowed and targets desktop user's SID.
        var sameUserElevated = CreateRegistration(store, exe);
        Assert.True(sameUserElevated.SetEnabled(true).Success);

        // Access denied on registry write.
        store.DenyWrites = true;
        var deniedResult = sameUserElevated.SetEnabled(false);
        Assert.False(deniedResult.Success);
        Assert.Equal(WindowsStartupState.AccessDenied, deniedResult.Status.State);
        store.DenyWrites = false;

        // Access denied on registry read.
        store.DenyReads = true;
        Assert.Equal(WindowsStartupState.AccessDenied, sameUserElevated.Inspect().State);
        store.DenyReads = false;

        // Temporary / updater paths are rejected.
        Assert.Null(WindowsStartupRegistration.ResolveProductionExecutablePath(
            @"D:\Apps\WinCore", @"D:\Apps\WinCore\WinCoreManager.Update.exe"));
        Assert.True(WindowsStartupRegistration.IsTemporaryOrUpdaterPath(
            @"D:\Apps\WinCore\.wincore-update\1234\incoming\WinCoreManager.exe"));
        Assert.True(WindowsStartupRegistration.IsTemporaryOrUpdaterPath(
            Path.Combine(Path.GetTempPath(), "WinCore", "WinCoreManager.exe")));
    }

    [Fact]
    public void Settings_view_model_rolls_back_registry_if_settings_persistence_fails()
    {
        var root = Directory.CreateTempSubdirectory("wincore-startup-rollback-").FullName;
        try
        {
            var localData = Path.Combine(root, "local");
            var portableDir = Path.Combine(root, "portable");
            Directory.CreateDirectory(portableDir);
            var settings = new SettingsService(portableDir, localData);
            var store = new MemoryRunKeyStore();
            const string currentExe = @"D:\Apps\WinCore\WinCoreManager.exe";
            var reg = CreateRegistration(store, currentExe,
                path => string.Equals(path, currentExe, StringComparison.OrdinalIgnoreCase));
            var vm = new SettingsViewModel(settings, new EmptyHistoryService(), new OfflineWinGet(),
                null, null, new SelfUpdateViewModel(settings), reg);

            // Force settings.json write failure by creating a directory where settings.json would be moved.
            Directory.CreateDirectory(Path.Combine(localData, "settings.json"));
            vm.StartWithWindows = true;

            Assert.False(vm.StartWithWindows);
            Assert.Null(store.RunValue);
            Assert.False(settings.Settings.StartWithWindows);
            Assert.True(vm.HasWindowsStartupNote);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Windows_startup_registration_works_against_isolated_application_registry_hive()
    {
        var directory = Directory.CreateTempSubdirectory("wincore-startup-hive-").FullName;
        try
        {
            var status = RegLoadAppKeyW(Path.Combine(directory, "startup-etapa3.hive"), out var handle, 0xF003F, 1, 0);
            Assert.Equal(0, status);
            using (handle)
            {
                var store = new WindowsRunKeyStore(handle);
                const string exe = @"D:\Portable\WinCore Manager\WinCoreManager.exe";
                var reg = CreateRegistration(store, exe);
                Assert.Equal(WindowsStartupState.Disabled, reg.Inspect().State);
                Assert.True(reg.SetEnabled(true).Success);
                Assert.Equal(WindowsStartupState.Enabled, reg.Inspect().State);
                Assert.True(reg.SetEnabled(false).Success);
                Assert.Equal(WindowsStartupState.Disabled, reg.Inspect().State);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, 840, 420)]
    [InlineData("pt-BR", AppTheme.Light, 1060, 620)]
    [InlineData("en-US", AppTheme.Dark, 1280, 820)]
    [InlineData("en-US", AppTheme.Light, 840, 420)]
    public Task Settings_page_renders_start_with_windows_in_expected_order_and_locales(
        string language, AppTheme theme, double width, double height) => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        loc.Apply(language);
        var root = Directory.CreateTempSubdirectory("wincore-settings-ui-").FullName;
        try
        {
            var settings = new SettingsService(Path.Combine(root, "p"), Path.Combine(root, "l"));
            var store = new MemoryRunKeyStore();
            const string currentExe = @"D:\Apps\WinCore\WinCoreManager.exe";
            var reg = CreateRegistration(store, currentExe,
                path => string.Equals(path, currentExe, StringComparison.OrdinalIgnoreCase));
            var vm = new SettingsViewModel(settings, new EmptyHistoryService(), new OfflineWinGet(),
                null, null, new SelfUpdateViewModel(settings), reg);

            var page = new SettingsPage { DataContext = vm, Width = width, Height = height };
            ThemeResources.Install(page.Resources, theme);
            page.Measure(new Size(width, height));
            page.Arrange(new Rect(0, 0, width, height));
            page.UpdateLayout();

            var toggle = Assert.IsType<CheckBox>(page.FindName("StartWithWindowsToggle"));
            var expectedLabel = language == "pt-BR"
                ? "Iniciar o WinCore Manager com o Windows"
                : "Start WinCore Manager with Windows";
            Assert.Equal(expectedLabel, toggle.Content);
            Assert.False(toggle.IsChecked);

            // Verify dynamic translation of stale entry notice via PresentationText/loc:Localized.
            store.RunValue = new(RegistryValueKind.String, "\"D:\\Missing\\WinCoreManager.exe\" --windows-startup");
            vm.RefreshWindowsStartup();
            page.UpdateLayout();
            var banner = Assert.IsType<Border>(page.FindName("StartWithWindowsNoticeBanner"));
            Assert.Equal(Visibility.Visible, banner.Visibility);
            var noticeText = Assert.IsType<TextBlock>(((StackPanel)banner.Child).Children[0]);
            Assert.Contains(language == "pt-BR" ? "registro antigo" : "obsolete startup entry", noticeText.Text);

            // Approved order: ExecutionMode -> Appearance -> MonitoringWidget -> StartupBehaviorSettings.
            var execution = (FrameworkElement)page.FindName("ExecutionModeSettings");
            var widget = (FrameworkElement)page.FindName("MonitoringWidgetSettings");
            var behavior = (FrameworkElement)page.FindName("StartupBehaviorSettings");
            var executionY = execution.TransformToAncestor(page).Transform(new Point(0, 0)).Y;
            var widgetY = widget.TransformToAncestor(page).Transform(new Point(0, 0)).Y;
            var behaviorY = behavior.TransformToAncestor(page).Transform(new Point(0, 0)).Y;
            Assert.True(executionY < widgetY && widgetY < behaviorY);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
        return Task.CompletedTask;
    });

    internal static WindowsStartupRegistration CreateRegistration(
        IRunKeyStore store,
        string executablePath,
        Func<string, bool>? fileExists = null) =>
        new(store, () => executablePath, fileExists ?? (_ => true), () => new(true, false, "S-1-5-21-1001"));

    internal static Process StartProbe(string pipeName, string mode)
    {
        var start = WinGetCancellationTests.Fixture("single-instance-probe");
        start.CreateNoWindow = true;
        start.ArgumentList.Add(pipeName);
        start.ArgumentList.Add(mode);
        return Process.Start(start)!;
    }

    private sealed class MemoryRunKeyStore : IRunKeyStore
    {
        public RunEntryValue? RunValue { get; set; }
        public byte[]? ApprovalBytes { get; set; }
        public bool DenyReads { get; set; }
        public bool DenyWrites { get; set; }

        public bool TryReadRunValue(string userSid, string valueName, out RunEntryValue? entry, out bool accessDenied)
        {
            accessDenied = DenyReads;
            entry = DenyReads ? null : RunValue;
            return !DenyReads;
        }

        public bool TryWriteRunValue(string userSid, string valueName, string command, out bool accessDenied)
        {
            accessDenied = DenyWrites;
            if (DenyWrites) return false;
            RunValue = new(RegistryValueKind.String, command);
            return true;
        }

        public bool TryDeleteRunValue(string userSid, string valueName, out bool accessDenied)
        {
            accessDenied = DenyWrites;
            if (DenyWrites) return false;
            RunValue = null;
            return true;
        }

        public bool TryReadApprovalBytes(string userSid, string valueName, out byte[]? bytes, out bool accessDenied)
        {
            accessDenied = DenyReads;
            bytes = DenyReads ? null : ApprovalBytes;
            return !DenyReads;
        }

        public bool TryWriteApprovalBytes(string userSid, string valueName, byte[] bytes, out bool accessDenied)
        {
            accessDenied = DenyWrites;
            if (DenyWrites) return false;
            ApprovalBytes = bytes.ToArray();
            return true;
        }

        public bool TryDeleteApprovalValue(string userSid, string valueName, out bool accessDenied)
        {
            accessDenied = DenyWrites;
            if (DenyWrites) return false;
            ApprovalBytes = null;
            return true;
        }
    }

    private sealed class TestTray : ISystemTray
    {
        public bool TryRegister() => true;
        public void RequestBackgroundNotification() { }
        public void Dispose() { }
    }

    private sealed class EmptyHistoryService : IHistoryService
    {
        public Task AddAsync(HistoryRecord record) => Task.CompletedTask;
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) =>
            Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) =>
            Task.FromResult<IReadOnlyList<HistoryRecord>>([]);
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => Task.FromResult(0);
        public Task<int> ClearAsync() => Task.FromResult(0);
    }

    private sealed class OfflineWinGet : IWinGetService
    {
        public string ExecutablePath => @"C:\WindowsApps\winget.exe";
        public WinGetAvailability LastDetection => new() { IsInstalled = true, Version = "1.12.0", ExecutablePath = ExecutablePath };
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) => Task.FromResult(LastDetection);
        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetScanResult { Packages = [] });
        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RegLoadAppKeyW(string file, out SafeRegistryHandle result, uint samDesired, uint options, uint reserved);
}

public sealed partial class StartupPresentationTests
{
    [Fact]
    public Task Activation_restores_visible_minimized_maximized_tray_and_preserves_page_widget_and_operations() => WpfTestThread.Run(async () =>
    {
        var (fixture, update) = await Rc22QueueWithScheduleAsync();
        var window = fixture.Window;
        var tray = new FakeTray();
        var creations = 0;
        window.EnableBackground(() => { creations++; return tray; });
        window.Show();
        try
        {
            fixture.Main.OpenSensors();
            var activePage = fixture.Main.CurrentViewModel;
            window.ExecuteTrayCommand(TrayCommand.ToggleWidget);
            var widget = Assert.Single(Application.Current.Windows.OfType<MonitoringWidget>());

            // 1. Visible -> Restore preserves page, widget, and operation.
            window.RestoreFromBackground();
            Assert.True(window.IsVisible && window.ShowInTaskbar);
            Assert.Same(activePage, fixture.Main.CurrentViewModel);
            Assert.Same(widget, Assert.Single(Application.Current.Windows.OfType<MonitoringWidget>()));
            Assert.False(fixture.Token("update").IsCancellationRequested);

            // 2. Minimized from Normal -> restores to Normal.
            window.WindowState = WindowState.Normal;
            window.WindowState = WindowState.Minimized;
            window.RestoreFromBackground();
            Assert.Equal(WindowState.Normal, window.WindowState);

            // 3. Minimized from Maximized -> preserves Maximized state!
            window.WindowState = WindowState.Maximized;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.WindowState = WindowState.Minimized;
            window.RestoreFromBackground();
            Assert.Equal(WindowState.Maximized, window.WindowState);
            window.WindowState = WindowState.Normal;

            // 4. Hidden in tray -> IPC signal restores window, taskbar, preserves tray icon, page, widget & operation.
            window.ChooseWindowCloseAction = _ => ShutdownPlan.RunInBackground;
            window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(window.IsInBackground);
            Assert.False(window.IsVisible || window.ShowInTaskbar);

            var pipeName = $"WinCore.Manager.Test.{Guid.NewGuid():N}";
            using var server = SingleInstanceChannel.StartServer(
                pipeName,
                () => _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(window.RestoreFromBackground)),
                () => window.ShutdownPending,
                isTrustedClient: _ => true);

            using var peer = PostRc22Etapa3Tests.StartProbe(pipeName, "activate");
            await peer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, peer.ExitCode);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            Assert.False(window.IsInBackground);
            Assert.True(window.IsVisible && window.ShowInTaskbar);
            Assert.Same(activePage, fixture.Main.CurrentViewModel);
            Assert.Equal(1, creations);
            Assert.Same(widget, Assert.Single(Application.Current.Windows.OfType<MonitoringWidget>()));
            Assert.False(fixture.Token("update").IsCancellationRequested);
        }
        finally
        {
            fixture.ReleaseAll();
            await update;
            CloseFixtureWindow(window);
        }
    });
}
