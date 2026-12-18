using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public sealed partial class DualDistributionTests
{
    private const string Repository = "example-test/wincore-fixture";
    private const string Tag = "v1.0.0";
    private const string Setup = "WinCoreManager-1.0.0-win-x64-setup.exe";
    private const string Portable = "WinCoreManager-1.0.0-win-x64-portable.zip";
    private const string Manifest = "WinCoreManager-1.0.0-win-x64-distribution.txt";
    private const string Commit = "f1a19c19358a58f6a9bbcab9b12a11deda711111";
    private static readonly UpdateVersion Rc = Version("1.0.0-rc.27");
    private static readonly UpdateVersion Stable = Version("1.0.0");

    [Fact]
    public async Task Stable_wins_over_rc27_and_the_release_selects_the_correct_distribution()
    {
        using var fixture = new ReleaseFixture();
        Assert.True(Stable.CompareTo(Rc) > 0);
        var portable = await fixture.Releases.CheckAsync(Rc, UpdateChannel.Prerelease, default);
        var installed = await fixture.Releases.CheckAsync(Rc, UpdateChannel.Prerelease, default,
            distribution: DistributionKind.Installed);
        Assert.Equal(Portable, portable.Offer?.Download.Segments[^1]);
        Assert.Equal(Setup, installed.Offer?.Download.Segments[^1]);
        Assert.True(installed.Offer?.HasSignature);

        fixture.Files.Remove(Setup);
        var incompatible = await fixture.Releases.CheckAsync(Rc, UpdateChannel.Prerelease, default,
            distribution: DistributionKind.Installed);
        Assert.Equal(UpdateState.IncompatiblePackage, incompatible.State);
        Assert.Null(incompatible.Offer);
    }

    [Theory]
    [InlineData(Manifest)]
    [InlineData(Manifest + ".sig")]
    [InlineData(Setup)]
    [InlineData(Setup + ".sig")]
    public async Task Tampering_with_any_installed_update_input_refuses_preparation(string asset)
    {
        using var fixture = new ReleaseFixture();
        using var folder = new Scratch();
        var offer = await fixture.GetInstallerOffer();
        fixture.Files[asset][^1] ^= 0xff;
        var error = await Assert.ThrowsAsync<UpdateException>(() => InstalledUpdate.PrepareAsync(
            fixture.Releases, offer, folder.Path, fixture.PublicKey, null, new Progress<UpdateState>(), default));
        Assert.Equal(UpdateState.VerificationFailed, error.State);
        Assert.Empty(Directory.EnumerateFiles(folder.Path));
    }

    [Fact]
    public async Task Installed_startup_asks_before_downloading_and_declining_keeps_the_panel_offer()
    {
        using var fixture = new ReleaseFixture();
        using var folder = new Scratch();
        var executable = Directory.CreateDirectory(Path.Combine(folder.Path, "installed")).FullName;
        File.WriteAllText(Path.Combine(executable, SetupInstallation.Marker), "");
        var settings = new SettingsService(executable, Path.Combine(folder.Path, "profile"));
        settings.Settings.CheckUpdatesOnStartup = true;
        var vm = new SelfUpdateViewModel(settings, fixture.Releases, Rc, executable, fixture.PublicKey,
            session: new(elevated: false))
        {
            CanCloseApp = () => true,
            ConfirmUpdate = _ => throw new InvalidOperationException("The Panel dialog cannot be used during startup."),
            CloseForUpdate = () => throw new InvalidOperationException("Declining cannot close the app."),
        };
        var confirmations = 0;

        await vm.UpdateOnStartupAsync(_ => { }, default, (version, _) =>
        {
            Assert.Equal(Stable.ToString(), version);
            Assert.Equal(0, fixture.AssetRequests);
            confirmations++;
            return Task.FromResult(false);
        });

        Assert.Equal(1, confirmations);
        Assert.Equal(0, fixture.AssetRequests);
        Assert.True(vm.ShowBanner);
        Assert.True(vm.ApplyUpdateCommand.CanExecute(null));
        Assert.True(settings.Settings.CheckUpdatesOnStartup);
    }

    [Theory]
    [InlineData("current", nameof(UpdateState.Current))]
    [InlineData("disabled", nameof(UpdateState.Idle))]
    [InlineData("offline", nameof(UpdateState.Network))]
    [InlineData("download-offline", nameof(UpdateState.Network))]
    [InlineData("bad-signature", nameof(UpdateState.VerificationFailed))]
    [InlineData("bad-hash", nameof(UpdateState.VerificationFailed))]
    public async Task Installed_startup_preserves_preferences_and_refuses_failed_updates(string scenario, string expected)
    {
        using var fixture = new ReleaseFixture();
        using var folder = new Scratch();
        var executable = Directory.CreateDirectory(Path.Combine(folder.Path, "installed")).FullName;
        File.WriteAllText(Path.Combine(executable, SetupInstallation.Marker), "");
        var settings = new SettingsService(executable, Path.Combine(folder.Path, "profile"));
        settings.Settings.CheckUpdatesOnStartup = scenario != "disabled";
        settings.Settings.UpdateChannel = nameof(UpdateChannel.Stable);
        var vm = new SelfUpdateViewModel(settings, fixture.Releases, scenario == "current" ? Stable : Rc,
            executable, fixture.PublicKey, session: new(elevated: false)) { CanCloseApp = () => true };
        var confirmed = 0;
        if (scenario == "offline") fixture.FailRequest = "/repos/" + Repository;

        await vm.UpdateOnStartupAsync(status => Assert.NotEqual(StartupUpdatePhase.Handoff, status.Phase), default, (_, _) =>
        {
            confirmed++;
            if (scenario == "download-offline") fixture.FailRequest = Setup;
            if (scenario == "bad-hash") fixture.Files[Setup][^1] ^= 0xff;
            if (scenario == "bad-signature") fixture.Files[Setup + ".sig"][^1] ^= 0xff;
            return Task.FromResult(true);
        });

        Assert.Equal(expected, vm.State.ToString());
        Assert.Equal(scenario is "download-offline" or "bad-signature" or "bad-hash" ? 1 : 0, confirmed);
        Assert.Equal(scenario != "disabled", settings.Settings.CheckUpdatesOnStartup);
        Assert.Equal(nameof(UpdateChannel.Stable), settings.Settings.UpdateChannel);
        var updates = Path.Combine(settings.DataDirectory, "Updates");
        Assert.False(Directory.Exists(updates) && Directory.EnumerateFileSystemEntries(updates).Any());
    }

    [Fact]
    public Task Installed_splash_consent_download_progress_and_cancel_use_the_real_window() => WpfTestThread.Run(async () =>
    {
        using var fixture = new ReleaseFixture { PauseInstaller = true };
        using var folder = new Scratch();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var executable = Directory.CreateDirectory(Path.Combine(folder.Path, "installed")).FullName;
        File.WriteAllText(Path.Combine(executable, SetupInstallation.Marker), "");
        var settings = new SettingsService(executable, Path.Combine(folder.Path, "profile"));
        settings.Settings.CheckUpdatesOnStartup = true;
        var packageChanges = new WinGetInterruptionStore(settings.DataDirectory);
        var vm = new SelfUpdateViewModel(settings, fixture.Releases, Rc, executable, fixture.PublicKey,
            session: new(elevated: false))
        {
            CanCloseApp = () => true,
            PackageChangeStore = packageChanges,
            ConfirmUpdate = _ => throw new InvalidOperationException("The Panel dialog cannot be used during startup."),
            CloseForUpdate = () => throw new InvalidOperationException("Canceled download cannot close the app."),
        };
        var loc = LocalizationService.Current;
        var host = SplashHost.Start(() => new SplashWindow(AppTheme.Dark, loc["Shell.Tagline"], Rc.ToString(),
            loc["Splash.Services"]) { CancelStartupUpdate = cancellation.Cancel });
        var splash = Assert.IsType<SplashWindow>(host.Window);
        var partialDownload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = vm.UpdateOnStartupAsync(status =>
        {
            host.ReportUpdate(status);
            if (status.Transfer is { Bytes: > 0, Fraction: < 1 }) partialDownload.TrySetResult();
        }, cancellation.Token, host.ConfirmInstalledUpdateAsync);

        try
        {
            await WaitForConsentAsync(splash, cancellation.Token);
            Assert.Equal(0, fixture.AssetRequests);
            Assert.False(vm.ApplyUpdateCommand.CanExecute(null));
            await vm.UpdateOnStartupAsync(_ => throw new InvalidOperationException("Duplicate boot update."),
                cancellation.Token, host.ConfirmInstalledUpdateAsync);
            await splash.Dispatcher.InvokeAsync(() =>
            {
                Assert.Equal(loc["Updater.DownloadAndUpdate"], splash.AcceptUpdate.Content);
                Assert.Equal(loc["Updater.Later"], splash.DeferUpdate.Content);
                SaveSplashEvidence(splash, "01-consent");
                splash.AcceptUpdate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            await partialDownload.Task.WaitAsync(cancellation.Token);
            Assert.ThrowsAny<IOException>(() => packageChanges.BeginBatch());
            await splash.Dispatcher.InvokeAsync(() =>
            {
                Assert.Equal(Visibility.Collapsed, splash.UpdateChoices.Visibility);
                Assert.InRange(splash.TransferProgress.Value, 0.01, 0.99);
                Assert.Equal(Visibility.Visible, splash.CancelTransfer.Visibility);
                SaveSplashEvidence(splash, "02-download");
                splash.CancelTransfer.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            await update;
            Assert.Equal(UpdateState.Canceled, vm.State);
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(settings.DataDirectory, "Updates")));
            using var availableLease = packageChanges.BeginBatch();
            Assert.True(vm.ApplyUpdateCommand.CanExecute(null));
        }
        finally
        {
            cancellation.Cancel();
            host.Close();
            Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Installed_splash_defer_or_minimize_completes_without_consent(bool minimize) => WpfTestThread.Run(async () =>
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var host = SplashHost.Start(() => new SplashWindow(AppTheme.Light, "WinCore", Rc.ToString(), ""));
        var splash = Assert.IsType<SplashWindow>(host.Window);
        try
        {
            var decision = host.ConfirmInstalledUpdateAsync(Stable.ToString(), cancel.Token);
            await WaitForConsentAsync(splash, cancel.Token);
            await splash.Dispatcher.InvokeAsync(() =>
            {
                if (minimize) splash.WindowState = WindowState.Minimized;
                else splash.DeferUpdate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            Assert.False(await decision.WaitAsync(cancel.Token));
            if (minimize) Assert.False(await host.ConfirmInstalledUpdateAsync(Stable.ToString(), cancel.Token));
        }
        finally
        {
            host.Close();
            Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
        }
    });

    [Fact]
    public async Task Windows_logon_launch_keeps_the_installed_offer_in_the_panel_without_asking()
    {
        Assert.False(App.AsksInstalledUpdateOnSplash([SingleInstanceChannel.WindowsStartupArgument]));
        Assert.True(App.AsksInstalledUpdateOnSplash([]));
        Assert.True(App.AsksInstalledUpdateOnSplash([AdministratorHandoff.StartupOption, "1", Guid.NewGuid().ToString()]));

        using var fixture = new ReleaseFixture();
        using var folder = new Scratch();
        var executable = Directory.CreateDirectory(Path.Combine(folder.Path, "installed")).FullName;
        File.WriteAllText(Path.Combine(executable, SetupInstallation.Marker), "");
        var settings = new SettingsService(executable, Path.Combine(folder.Path, "profile"));
        settings.Settings.CheckUpdatesOnStartup = true;
        var vm = new SelfUpdateViewModel(settings, fixture.Releases, Rc, executable, fixture.PublicKey,
            session: new(elevated: false))
        {
            CanCloseApp = () => true,
            ConfirmUpdate = _ => throw new InvalidOperationException("The Panel dialog cannot be used during startup."),
            CloseForUpdate = () => throw new InvalidOperationException("A logon launch cannot close the app."),
        };

        await vm.UpdateOnStartupAsync(_ => { }, default, App.AsksInstalledUpdateOnSplash(
            [SingleInstanceChannel.WindowsStartupArgument]) ? (_, _) => Task.FromResult(true) : null);

        Assert.Equal(0, fixture.AssetRequests);
        Assert.Equal(UpdateState.Available, vm.State);
        Assert.True(vm.ShowBanner);
        Assert.True(vm.ApplyUpdateCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Installed_splash_deadline_means_not_now_and_never_stops_an_approved_download(bool approve) =>
        WpfTestThread.Run(async () =>
    {
        // Long enough for the approval click to win, short enough to elapse during the paused download.
        var deadline = TimeSpan.FromMilliseconds(approve ? 1500 : 400);
        using var fixture = new ReleaseFixture { PauseInstaller = approve };
        using var folder = new Scratch();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var executable = Directory.CreateDirectory(Path.Combine(folder.Path, "installed")).FullName;
        File.WriteAllText(Path.Combine(executable, SetupInstallation.Marker), "");
        var settings = new SettingsService(executable, Path.Combine(folder.Path, "profile"));
        settings.Settings.CheckUpdatesOnStartup = true;
        var vm = new SelfUpdateViewModel(settings, fixture.Releases, Rc, executable, fixture.PublicKey,
            session: new(elevated: false))
        {
            CanCloseApp = () => true,
            ConfirmUpdate = _ => throw new InvalidOperationException("The Panel dialog cannot be used during startup."),
            CloseForUpdate = () => throw new InvalidOperationException("This test never reaches the handoff."),
        };
        var host = SplashHost.Start(() => new SplashWindow(AppTheme.Light, "WinCore", Rc.ToString(), "")
            { CancelStartupUpdate = cancellation.Cancel, UpdateDecisionTimeout = deadline });
        var splash = Assert.IsType<SplashWindow>(host.Window);
        var partialDownload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = vm.UpdateOnStartupAsync(status =>
        {
            host.ReportUpdate(status);
            if (status.Transfer is { Bytes: > 0, Fraction: < 1 }) partialDownload.TrySetResult();
        }, cancellation.Token, host.ConfirmInstalledUpdateAsync);
        try
        {
            await WaitForConsentAsync(splash, cancellation.Token);
            if (!approve)
            {
                await update.WaitAsync(cancellation.Token);
                Assert.Equal(0, fixture.AssetRequests);
                Assert.Equal(UpdateState.Available, vm.State);
                Assert.True(vm.ShowBanner);
                Assert.False(await splash.Dispatcher.InvokeAsync(() => splash.UpdateChoices.IsVisible));
                return;
            }

            await splash.Dispatcher.InvokeAsync(() => splash.AcceptUpdate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            await partialDownload.Task.WaitAsync(cancellation.Token);
            await Task.Delay(deadline * 3, cancellation.Token);
            Assert.False(update.IsCompleted);
            Assert.Equal(UpdateState.Downloading, vm.State);
            await splash.Dispatcher.InvokeAsync(() => splash.CancelTransfer.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            await update;
            Assert.Equal(UpdateState.Canceled, vm.State);
        }
        finally
        {
            cancellation.Cancel();
            host.Close();
            Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
        }
    });

    [Fact]
    public Task Installed_splash_relaunch_surfaces_pending_consent_without_deciding() => WpfTestThread.Run(async () =>
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var host = SplashHost.Start(() => new SplashWindow(AppTheme.Light, "WinCore", Rc.ToString(), ""));
        var splash = Assert.IsType<SplashWindow>(host.Window);
        try
        {
            var decision = host.ConfirmInstalledUpdateAsync(Stable.ToString(), cancel.Token);
            await WaitForConsentAsync(splash, cancel.Token);
            host.BringToForeground();
            // A queued no-op runs after the posted activation on the Splash dispatcher.
            Assert.True(await splash.Dispatcher.InvokeAsync(() =>
                splash.IsVisible && splash.WindowState == WindowState.Normal && splash.UpdateChoices.IsVisible,
                DispatcherPriority.Normal, cancel.Token));
            Assert.False(decision.IsCompleted);
            await splash.Dispatcher.InvokeAsync(() =>
                splash.DeferUpdate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            Assert.False(await decision.WaitAsync(cancel.Token));
        }
        finally
        {
            host.Close();
            Assert.True(host.WaitForExit(TimeSpan.FromSeconds(5)));
        }
    });

    private static async Task WaitForConsentAsync(SplashWindow splash, CancellationToken token)
    {
        while (!await splash.Dispatcher.InvokeAsync(() => splash.UpdateChoices.IsVisible,
            DispatcherPriority.Normal, token))
            await Task.Delay(20, token);
    }

    private static void SaveSplashEvidence(SplashWindow splash, string name)
    {
        if (Environment.GetEnvironmentVariable("WINCORE_SPLASH_EVIDENCE") is not { Length: > 0 } evidence) return;
        splash.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)splash.ActualWidth, (int)splash.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(splash);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(evidence, name + ".png"));
        png.Save(output);
    }

    [Fact]
    public async Task Installed_update_authenticates_and_cancel_leaves_the_running_copy_untouched()
    {
        using var fixture = new ReleaseFixture();
        using var folder = new Scratch();
        var executable = Directory.CreateDirectory(Path.Combine(folder.Path, "installed")).FullName;
        File.WriteAllText(Path.Combine(executable, SetupInstallation.Marker), "");
        var settings = new SettingsService(executable, Path.Combine(folder.Path, "profile"));
        settings.Settings.CheckUpdatesOnStartup = true;
        var confirmations = 0;
        var vm = new SelfUpdateViewModel(settings, fixture.Releases, Rc, executable, fixture.PublicKey,
            session: new(elevated: false))
        {
            CanCloseApp = () => true,
            ConfirmUpdate = _ => { confirmations++; return false; },
            CloseForUpdate = () => throw new InvalidOperationException("Canceled update cannot close the app."),
        };

        await vm.UpdateOnStartupAsync(_ => { }, default);
        Assert.Equal(UpdateState.Available, vm.State);
        Assert.Equal(0, confirmations);
        await vm.ApplyUpdateCommand.ExecuteAsync(null);
        Assert.Equal(1, confirmations);
        Assert.Equal(UpdateState.Canceled, vm.State);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(settings.DataDirectory, "Updates")));
    }

    // Stable Etapa 09B: the owner kept the direct elevation of the verified installer (B-02 reverted).
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Installed_update_elevates_the_pinned_verified_installer_and_a_refused_uac_keeps_the_app_and_data(
        bool approve, bool startup)
    {
        using var fixture = new ReleaseFixture();
        using var folder = new Scratch();
        var executable = Directory.CreateDirectory(Path.Combine(folder.Path, "installed")).FullName;
        File.WriteAllText(Path.Combine(executable, SetupInstallation.Marker), "");
        var settings = new SettingsService(executable, Path.Combine(folder.Path, "profile"));
        settings.Settings.CheckUpdatesOnStartup = true;
        settings.Save();
        var settingsFile = Path.Combine(settings.DataDirectory, "settings.json");
        var settingsBytes = File.ReadAllBytes(settingsFile);
        var history = Path.Combine(settings.DataDirectory, "history.db");
        File.WriteAllText(history, "user history");
        var closes = 0;
        ProcessStartInfo? request = null;
        var start = InstalledUpdate.StartProcess;
        try
        {
            InstalledUpdate.StartProcess = info =>
            {
                request = info;
                // While UAC decides, the verified image cannot be rewritten, deleted or renamed.
                Assert.ThrowsAny<IOException>(() => File.Open(info.FileName, FileMode.Open, FileAccess.ReadWrite,
                    FileShare.ReadWrite | FileShare.Delete));
                Assert.ThrowsAny<IOException>(() => File.Move(info.FileName, info.FileName + ".moved"));
                Assert.Equal(fixture.Files[Setup], File.ReadAllBytes(info.FileName));
                if (!approve) throw new Win32Exception(1223);
                return Process.GetCurrentProcess();
            };
            var vm = new SelfUpdateViewModel(settings, fixture.Releases, Rc, executable, fixture.PublicKey,
                session: new(elevated: false))
            {
                CanCloseApp = () => true,
                ConfirmUpdate = _ => startup ? throw new InvalidOperationException("Unexpected Panel dialog.") : true,
                CloseForUpdate = () => { closes++; return Task.CompletedTask; },
            };
            await vm.UpdateOnStartupAsync(_ => { }, default, startup ? (_, _) => Task.FromResult(true) : null);
            if (!startup) await vm.ApplyUpdateCommand.ExecuteAsync(null);

            Assert.NotNull(request);
            Assert.Equal(("runas", true), (request!.Verb, request.UseShellExecute));
            Assert.Matches("^/WINCOREUPDATE /NORESTART /LANG=(en|es|ptbr)$", request.Arguments);
            Assert.Equal(Path.Combine(settings.DataDirectory, "Updates"), Path.GetDirectoryName(request.FileName));
            Assert.Equal(approve ? 1 : 0, closes);
            Assert.Equal(approve ? UpdateState.Ready : UpdateState.Canceled, vm.State);
            // A refused prompt removes the prepared copy; an accepted one leaves it to the running Setup.
            Assert.Equal(approve, File.Exists(request.FileName));
            Assert.Equal(settingsBytes, File.ReadAllBytes(settingsFile));
            Assert.Equal("user history", File.ReadAllText(history));
            Assert.True(File.Exists(Path.Combine(executable, SetupInstallation.Marker)));
        }
        finally { InstalledUpdate.StartProcess = start; }
    }

    [Fact]
    public void Installed_settings_ignore_portable_marker_and_open_only_when_setup_releases_its_lease()
    {
        using var folder = new Scratch();
        var executable = Directory.CreateDirectory(Path.Combine(folder.Path, "binaries")).FullName;
        var oldSettings = Path.Combine(executable, "settings.json");
        File.WriteAllText(oldSettings, """{"PortableMode":true}""");
        var profile = Path.Combine(folder.Path, "profile");
        var portable = new SettingsService(executable, profile);
        Assert.True(portable.Settings.PortableMode);

        var marker = Path.Combine(executable, SetupInstallation.Marker);
        using (File.Open(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            Assert.ThrowsAny<Exception>(() => SetupInstallation.AcquireRunLease(executable));
        using (SetupInstallation.AcquireRunLease(executable))
            Assert.ThrowsAny<IOException>(() => File.Open(marker, FileMode.Open, FileAccess.Write, FileShare.None));

        File.WriteAllText(Path.Combine(executable, SetupInstallation.Pending), "interrupted");
        Assert.Throws<UpdateException>(() => SetupInstallation.AcquireRunLease(executable));
        var installed = new SettingsService(executable, profile);
        installed.Settings.PortableMode = true;
        installed.Settings.Language = "en-US";
        installed.Save();
        Assert.False(installed.Settings.PortableMode);
        Assert.Equal(Path.Combine(profile, "Installed"), installed.DataDirectory);
        Assert.Equal("en-US", new SettingsService(executable, profile).Settings.Language);
        Assert.Equal("""{"PortableMode":true}""", File.ReadAllText(oldSettings));
    }

    private static UpdateVersion Version(string text) =>
        UpdateVersion.TryParse(text, out var result) ? result : throw new ArgumentException(text);

    private sealed class Scratch : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("wincore-distribution-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class ReleaseFixture : HttpMessageHandler
    {
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly HttpClient _client;
        private int _assetRequests;
        public int AssetRequests => Volatile.Read(ref _assetRequests);
        public string? FailRequest { get; set; }
        public bool PauseInstaller { get; init; }
        public readonly Dictionary<string, byte[]> Files = new()
        {
            [Setup] = "MZ setup fixture"u8.ToArray(),
            [Portable] = "portable fixture"u8.ToArray(),
        };
        public string PublicKey => Convert.ToBase64String(_signer.ExportSubjectPublicKeyInfo());
        public GitHubReleases Releases { get; }

        public ReleaseFixture()
        {
            Files[Manifest] = Encoding.ASCII.GetBytes(string.Join('\n', "wincore-distribution/1", "version=1.0.0",
                "commit=" + Commit, $"{Hash(Files[Setup])}  {Setup}", $"{Hash(Files[Portable])}  {Portable}",
                $"{new string('0', 64)}  WinCoreManager-1.0.0-source.zip", ""));
            foreach (var name in new[] { Manifest, Setup, Portable })
                Files[name + ".sig"] = _signer.SignData(Files[name], HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            _client = new HttpClient(this, disposeHandler: false);
            Releases = new GitHubReleases(_client, Repository, 123, TimeSpan.FromSeconds(10),
                TimeSpan.FromSeconds(10), publisherKey: PublicKey);
        }

        public async Task<UpdateOffer> GetInstallerOffer() =>
            Assert.IsType<UpdateOffer>((await Releases.CheckAsync(Rc, UpdateChannel.Prerelease, default,
                distribution: DistributionKind.Installed)).Offer);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "github.com") Interlocked.Increment(ref _assetRequests);
            if (FailRequest is not null && uri.AbsolutePath.EndsWith(FailRequest, StringComparison.Ordinal))
                throw new HttpRequestException("Offline fixture");
            HttpContent content = uri.AbsolutePath switch
            {
                "/repos/" + Repository => new StringContent(JsonSerializer.Serialize(new
                {
                    id = 123, full_name = Repository, @private = false, disabled = false, archived = false,
                    html_url = "https://github.com/" + Repository
                })),
                "/repos/" + Repository + "/releases" => new StringContent(JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        tag_name = Tag, draft = false, prerelease = false, published_at = "2026-12-12T00:00:00Z",
                        assets = Files.Select(kv => new
                        {
                            name = kv.Key, state = "uploaded", content_type = "application/octet-stream",
                            size = kv.Value.Length, digest = "sha256:" + Hash(kv.Value),
                            browser_download_url = $"https://github.com/{Repository}/releases/download/{Tag}/{kv.Key}"
                        })
                    }
                })),
                _ when PauseInstaller && uri.Segments[^1] == Setup => new StreamContent(new PausedInstaller(Files[Setup])),
                _ => new ByteArrayContent(Files[uri.Segments[^1]])
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _client.Dispose(); _signer.Dispose(); }
            base.Dispose(disposing);
        }

        private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    }

    private sealed class PausedInstaller(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position > 0) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return await base.ReadAsync(buffer[..Math.Min(buffer.Length, (int)Length / 2)], cancellationToken);
        }
    }
}
