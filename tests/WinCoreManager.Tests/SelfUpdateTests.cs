using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using WinCoreManager.Components;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed partial class SelfUpdateTests
{
    private const string Repository = "example-test/wincore-fixture";
    private const string AssetName = "WinCoreManager-0.10.0-win-x64-portable.zip";
    private const long RepositoryId = 123;
    private static readonly UpdateVersion Installed = ParseVersion("0.9.0");
    private static readonly byte[] Asset = [10, 20, 30];
    private static readonly string Digest = Convert.ToHexString(SHA256.HashData(Asset));

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, true, "cancel")]
    [InlineData("en-US", AppTheme.Light, true, "fail")]
    [InlineData("pt-BR", AppTheme.Light, false, "finish")]
    public Task Rc19_banner_labels_progress_and_loader_follow_update_state(
        string language, AppTheme theme, bool minimumSize, string outcome) => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply(language);
        ThemeResources.Install(Application.Current.Resources, theme);
        using var temp = new Temp();
        using var body = new PausedDownload(outcome == "fail" ? [30, 20, 10] : Asset);
        using var client = new HttpClient(new Handler((request, _) =>
        {
            var content = request.RequestUri!.AbsolutePath switch
            {
                $"/repos/{Repository}" => (HttpContent)new StringContent(Identity(RepositoryId)),
                $"/repos/{Repository}/releases" => new StringContent("[" + Release("v0.10.0") + "]"),
                $"/{Repository}/releases/download/v0.10.0/{AssetName}" => new StreamContent(body),
                _ => throw new InvalidOperationException(request.RequestUri.AbsoluteUri),
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }));
        var settings = new TestSettings();
        var updater = new SelfUpdateViewModel(settings, Releases(client), Installed, temp.Path,
            isLegacySetup: _ => false, session: new(elevated: false))
        {
            PickSavePath = _ => Path.Combine(temp.Path, "manual.zip"),
        };
        var main = StartupPresentationTests.CreateFixtureMain(new SettingsViewModel(
            settings, new FakeHistoryService(), new StartupPresentationTests.OfflineWinGet(), null, null, updater));
        var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        if (minimumSize)
        {
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
        }
        Task? download = null;
        try
        {
            updater.NotifyUpdatedFrom(ParseVersion("0.8.0"));
            window.Show();
            var banner = Assert.IsType<Border>(window.FindName("SelfUpdateBanner"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var dismiss = StartupPresentationTests.Descendants<Button>(banner)
                .Single(button => button.Command == updater.DismissBannerCommand);
            Assert.Equal(language == "en-US" ? "Close" : "Fechar", dismiss.Content);
            var completion = language == "en-US" ? "WinCore Manager was updated successfully." : "WinCore Manager atualizado com sucesso.";
            Assert.Contains(StartupPresentationTests.Descendants<TextBlock>(banner),
                text => text.IsVisible && text.Text == completion);
            dismiss.Command.Execute(null);
            Assert.False(banner.IsVisible);

            await updater.CheckCommand.ExecuteAsync(null);
            Assert.True(banner.IsVisible && updater.HasOffer);
            Assert.Equal(language == "en-US" ? "Not now" : "Agora não", dismiss.Content);
            var states = new List<UpdateState>();
            var progressReported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            updater.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SelfUpdateViewModel.State)) states.Add(updater.State);
                if (e.PropertyName == nameof(SelfUpdateViewModel.Progress) && updater.Progress > 0)
                    progressReported.TrySetResult();
            };
            Assert.True(updater.DownloadCommand.CanExecute(null));
            download = updater.DownloadCommand.ExecuteAsync(null);
            await progressReported.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var progress = Assert.Single(StartupPresentationTests.Descendants<ProgressBar>(banner));
            Assert.True(progress.IsVisible);
            Assert.False(progress.IsIndeterminate);
            Assert.True(progress.ActualWidth >= 120);
            Assert.Equal(1d / Asset.Length, progress.Value);
            var loader = Assert.Single(StartupPresentationTests.Descendants<WinCoreLoader>(banner), item => item.IsVisible);
            Assert.True(loader.IsVisible);
            Assert.Equal(SystemParameters.ClientAreaAnimation, loader.IsAnimating);
            var status = Assert.Single(StartupPresentationTests.Descendants<TextBlock>(banner),
                text => text.Name == "Downloading");
            Assert.Equal(language == "en-US" ? "Updating..." : "Atualizando...", AutomationProperties.GetName(status));

            if (outcome == "cancel") updater.CancelCommand.Execute(null);
            else body.Resume();
            await download;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(outcome switch
            {
                "cancel" => UpdateState.Canceled,
                "fail" => UpdateState.VerificationFailed,
                _ => UpdateState.Downloaded,
            }, updater.State);
            if (outcome != "cancel") Assert.Contains(UpdateState.Verifying, states);
            Assert.False(progress.IsVisible || loader.IsVisible || loader.IsAnimating);
            Assert.Contains(StartupPresentationTests.Descendants<TextBlock>(banner),
                text => text.IsVisible && text.Text == PresentationText.Translate(updater.SimpleStatusText, LocalizationService.Current.Culture));
        }
        finally
        {
            if (download is { IsCompleted: false })
            {
                updater.CancelCommand.Execute(null);
                await download;
            }
            window.Close();
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
    });

    [Fact]
    public Task Updated_banner_exposes_stable_automation_id_and_semantic_status_in_every_language() =>
        WpfTestThread.Run(async () =>
        {
            var previousLanguage = LocalizationService.Current.CultureName;
            var settings = new TestSettings();
            var updater = new SelfUpdateViewModel(settings, StartupPresentationTests.NoReleaseChecks,
                ParseVersion("1.1.3"), settings.DataDirectory);
            updater.NotifyUpdatedFrom(ParseVersion("1.1.2"));
            var main = StartupPresentationTests.CreateFixtureMain(new SettingsViewModel(
                settings, new FakeHistoryService(), new StartupPresentationTests.OfflineWinGet(), null, null, updater));
            var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            try
            {
                window.Show();
                foreach (var language in new[] { "pt-BR", "en-US", "es-ES" })
                {
                    LocalizationService.Current.Apply(language);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();

                    var banner = Assert.IsType<Border>(window.FindName("SelfUpdateBanner"));
                    Assert.True(banner.IsVisible);
                    Assert.Equal("SelfUpdateBanner", System.Windows.Automation.AutomationProperties.GetAutomationId(banner));
                    Assert.Equal(nameof(UpdateState.Updated), System.Windows.Automation.AutomationProperties.GetItemStatus(banner));

                    var status = Assert.Single(StartupPresentationTests.Descendants<TextBlock>(banner),
                        block => System.Windows.Automation.AutomationProperties.GetAutomationId(block) == "SelfUpdateBannerStatus");
                    Assert.True(status.IsVisible);
                    Assert.Equal(nameof(UpdateState.Updated), System.Windows.Automation.AutomationProperties.GetItemStatus(status));
                    Assert.False(string.IsNullOrWhiteSpace(status.Text));

                    var dismiss = Assert.Single(StartupPresentationTests.Descendants<Button>(banner),
                        button => System.Windows.Automation.AutomationProperties.GetAutomationId(button) == "SelfUpdateBannerDismiss");
                    Assert.True(dismiss.IsVisible && dismiss.IsEnabled);
                    Assert.Equal(UpdateState.Updated, updater.State);
                    Assert.Equal("Updated", updater.AutomationState);
                }
            }
            finally
            {
                window.Close();
                LocalizationService.Current.Apply(previousLanguage);
            }
        });

    [Theory]
    [InlineData("v0.10.0", "0.9.0", 1)]
    [InlineData("0.10.0+build.2", "0.10.0+build.1", 0)]
    [InlineData("1.0.0", "1.0.0-rc.1", 1)]
    [InlineData("1.0.0-rc.10", "1.0.0-rc.9", 1)]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1", -1)]
    [InlineData("1.0.0-1", "1.0.0-beta", -1)]
    public void SemVer_orders_tags_numerically(string left, string right, int result) =>
        Assert.Equal(result, Math.Sign(ParseVersion(left).CompareTo(ParseVersion(right))));

    [Theory]
    [InlineData("01.0.0")]
    [InlineData("1.0.0-01")]
    [InlineData("refs/tags/v1.0.0")]
    [InlineData("1.0")]
    public void Invalid_tags_are_rejected(string version) => Assert.False(UpdateVersion.TryParse(version, out _));

    [Theory]
    [InlineData("v0.9.0", false, false, nameof(UpdateState.Current))]
    [InlineData("v0.8.1", false, false, nameof(UpdateState.Current))]
    [InlineData("v0.10.0", false, false, nameof(UpdateState.Available))]
    [InlineData("v0.10.0", true, false, nameof(UpdateState.ReleaseUnavailable))]
    [InlineData("v0.10.0", false, true, nameof(UpdateState.ReleaseUnavailable))]
    [InlineData("v0.10.0-rc.1", false, false, nameof(UpdateState.ReleaseUnavailable))]
    [InlineData("invalid", false, false, nameof(UpdateState.InvalidResponse))]
    public async Task Only_a_newer_stable_release_is_offered(string tag, bool draft, bool prerelease, string expected)
    {
        using var client = Fake(release: Release(tag, draft, prerelease));
        var result = await Releases(client).CheckAsync(Installed, CancellationToken.None);
        Assert.Equal(expected, result.State.ToString());
        if (result.State == UpdateState.Available)
        {
            Assert.Equal("0.10.0", result.Offer!.Version.ToString());
            Assert.Equal("Synthetic notes.", result.Offer.Notes);
            Assert.Equal(3, result.Offer.Size);
        }
        else
        {
            Assert.Null(result.Offer);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Elevated_update_can_show_notes_but_refuses_unverified_desktop_identity(bool differentUser)
    {
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        WriteRealPortableLayout(temp.Path, signer, incoming: false);
        var signature = signer.SignData(Asset, HashAlgorithmName.SHA256);
        var release = ReleaseWithSignature("v0.10.0", false, AssetName, Asset, signature);
        using var client = Fake(release: release);
        var updater = new SelfUpdateViewModel(new TestSettings(), Releases(client), Installed, temp.Path,
            publisherPublicKey: publicKey, isLegacySetup: _ => false,
            session: new(elevated: true, openDesktopToken: () => throw (differentUser
                ? new WindowsSessionCapabilities.DesktopUserMismatchException()
                : new System.ComponentModel.Win32Exception(1168))))
        {
            PickSavePath = _ => throw new InvalidOperationException("An unverified desktop must not pick a download destination.")
        };

        await updater.CheckCommand.ExecuteAsync(null);
        var expected = differentUser ? UpdateState.DifferentDesktopUser : UpdateState.DesktopSessionUnavailable;
        Assert.Equal(expected, updater.State);
        Assert.True(updater.HasOffer);
        Assert.Equal("0.10.0", updater.AvailableVersion);
        Assert.Equal("Portable release notes.", updater.ReleaseNotes);
        Assert.False(updater.ShowOfficialDownload);
        Assert.False(updater.DownloadCommand.CanExecute(null));
        Assert.False(updater.ApplyUpdateCommand.CanExecute(null));
        await updater.DownloadCommand.ExecuteAsync(null);
        await updater.ApplyUpdateCommand.ExecuteAsync(null);
        Assert.Equal(expected, updater.State);
        Assert.False(Directory.Exists(Path.Combine(temp.Path, PortablePackage.WorkDirectory)));
    }

    [StandardUserFact]
    public async Task A_protected_portable_root_reports_desktop_permissions_before_downloading()
    {
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        using var client = Fake(release: ReleaseWithSignature("v0.10.0", false, AssetName, Asset,
            signer.SignData(Asset, HashAlgorithmName.SHA256)));
        WriteRealPortableLayout(temp.Path, signer, incoming: false);
        var session = new PortableUpdateSession(elevated: true, openDesktopToken: () => null);
        var updater = new SelfUpdateViewModel(new TestSettings(), Releases(client), Installed, temp.Path, key,
            _ => false, session) { CanCloseApp = () => true };
        await updater.CheckCommand.ExecuteAsync(null);
        Assert.True(updater.ApplyUpdateCommand.CanExecute(null));

        var directory = new DirectoryInfo(temp.Path);
        var aclSection = System.Security.AccessControl.AccessControlSections.Access;
        var original = directory.GetAccessControl(aclSection);
        var restricted = directory.GetAccessControl(aclSection);
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        restricted.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(identity.User!,
            System.Security.AccessControl.FileSystemRights.CreateFiles | System.Security.AccessControl.FileSystemRights.CreateDirectories,
            System.Security.AccessControl.AccessControlType.Deny));
        directory.SetAccessControl(restricted);
        try
        {
            await updater.ApplyUpdateCommand.ExecuteAsync(null);
            Assert.Equal(UpdateState.DesktopCannotWrite, updater.State);
            Assert.False(Directory.Exists(Path.Combine(temp.Path, PortablePackage.WorkDirectory)));
        }
        finally
        {
            restricted.SetSecurityDescriptorBinaryForm(original.GetSecurityDescriptorBinaryForm(), aclSection);
            directory.SetAccessControl(restricted);
        }
    }

    [Fact]
    public async Task A_local_build_matching_the_stable_tag_is_not_reported_as_current()
    {
        using var client = Fake(release: Release("v0.9.0"));
        var local = new GitHubReleases(client, Repository, RepositoryId, TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(2), officialBuild: false);
        Assert.Equal(UpdateState.LocalBuild, (await local.CheckAsync(Installed, default)).State);
    }

    [Theory]
    [InlineData("0.2.0-rc.4", "v0.2.0-rc.5", "Available")]
    [InlineData("0.2.0-rc.5", "v0.2.0-rc.5", "Current")]
    [InlineData("0.2.0-rc.10", "v0.2.0-rc.9", "Current")]
    public async Task Rc_versions_are_detected_by_default(string installed, string tag, string expected)
    {
        using var client = Fake(release: Release(tag, prerelease: true,
            asset: $"WinCoreManager-{tag[1..]}-win-x64-portable.zip"));
        var result = await Releases(client).CheckAsync(ParseVersion(installed), default);
        Assert.Equal(expected, result.State.ToString());
    }

    [Theory]
    [InlineData((int)UpdateChannel.Stable, "0.2.1")]
    [InlineData((int)UpdateChannel.Prerelease, "0.3.0-rc.10")]
    public async Task Channel_selects_highest_eligible_version_across_pages(int channel, string expected)
    {
        string Rc(string suffix, bool draft = false) => Release($"v0.3.0-rc.{suffix}", draft, prerelease: true,
            asset: $"WinCoreManager-0.3.0-rc.{suffix}-win-x64-portable.zip");
        using var client = new HttpClient(new Handler((request, _) =>
        {
            var uri = request.RequestUri!;
            Assert.Equal("api.github.com", uri.Host);
            if (uri.AbsolutePath == $"/repos/{Repository}")
                return Task.FromResult(new HttpResponseMessage { Content = new StringContent(Identity(RepositoryId)) });
            Assert.Equal($"/repos/{Repository}/releases", uri.AbsolutePath);
            if (uri.Query.EndsWith("&page=1", StringComparison.Ordinal))
            {
                var first = new HttpResponseMessage { Content = new StringContent($"[{Rc("9")},{Rc("50", draft: true)}]") };
                first.Headers.Add("Link", "<https://ignored.invalid/untrusted>; rel=\"next\"");
                return Task.FromResult(first);
            }
            Assert.EndsWith("&page=2", uri.Query);
            var stable = Release("v0.2.1", asset: "WinCoreManager-0.2.1-win-x64-portable.zip");
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent($"[{stable},{Rc("10")},{Rc("1")}]") });
        }));
        var result = await Releases(client).CheckAsync(ParseVersion("0.2.0-rc.4"), (UpdateChannel)channel, default);
        Assert.Equal(UpdateState.Available, result.State);
        Assert.Equal(expected, result.Offer?.Version.ToString());
        Assert.NotNull(result.Release?.PublishedAt);
    }

    [Fact]
    public async Task A_newer_stable_release_is_accepted_by_the_prerelease_channel()
    {
        var stable = Release("v0.2.0", asset: "WinCoreManager-0.2.0-win-x64-portable.zip");
        var rc = Release("v0.2.0-rc.30", prerelease: true, asset: "WinCoreManager-0.2.0-rc.30-win-x64-portable.zip");
        using var client = Fake(release: $"[{stable},{rc}]");
        var result = await Releases(client).CheckAsync(ParseVersion("0.2.0-rc.5"), default);
        Assert.Equal("0.2.0", result.Offer?.Version.ToString());
    }

    [Fact]
    public async Task Releases_without_expected_win_x64_portable_zip_are_ignored_in_favor_of_highest_compatible_release()
    {
        var setupOnly = Release("v0.3.0-rc.3", prerelease: true, asset: "WinCoreManager-0.3.0-rc.3-win-x64-setup.exe");
        var notesOnly = Release("v0.3.0-rc.2", prerelease: true, asset: null);
        var validPortable = Release("v0.3.0-rc.1", prerelease: true, asset: "WinCoreManager-0.3.0-rc.1-win-x64-portable.zip");
        using var client = Fake(release: $"[{setupOnly},{notesOnly},{validPortable}]");
        var releases = Releases(client);

        var available = await releases.CheckAsync(ParseVersion("0.2.0-rc.6"), UpdateChannel.Prerelease, default);
        Assert.Equal(UpdateState.Available, available.State);
        Assert.Equal("0.3.0-rc.1", available.Offer?.Version.ToString());

        var alreadyCurrent = await releases.CheckAsync(ParseVersion("0.3.0-rc.1"), UpdateChannel.Prerelease, default);
        Assert.Equal(UpdateState.Current, alreadyCurrent.State);
        Assert.Null(alreadyCurrent.Offer);
    }

    [Fact]
    public async Task Commits_and_tags_without_published_releases_do_not_trigger_updates()
    {
        var draft = Release("v0.3.0", draft: true, asset: "WinCoreManager-0.3.0-win-x64-portable.zip");
        using var client = new HttpClient(new Handler((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            Assert.DoesNotContain("/tags", path, StringComparison.Ordinal);
            Assert.DoesNotContain("/commits", path, StringComparison.Ordinal);
            return Task.FromResult(path switch
            {
                $"/repos/{Repository}" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Identity(RepositoryId)) },
                $"/repos/{Repository}/releases" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"[{draft}]") },
                _ => throw new InvalidOperationException(request.RequestUri.AbsoluteUri),
            });
        }));
        var result = await Releases(client).CheckAsync(Installed, UpdateChannel.Stable, default);
        Assert.Equal(UpdateState.ReleaseUnavailable, result.State);
        Assert.Null(result.Offer);
    }

    [StandardUserFact]
    public async Task Channel_and_startup_preferences_persist_and_missing_key_states_exact_requirement()
    {
        using var temp = new Temp();
        var portable = Directory.CreateDirectory(Path.Combine(temp.Path, "portable")).FullName;
        var data = Path.Combine(temp.Path, "profile");
        File.WriteAllText(Path.Combine(portable, PortablePackage.Manifest), "");
        var checkCount = 0;
        using var client = new HttpClient(new Handler((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == $"/repos/{Repository}/releases") checkCount++;
            var body = request.RequestUri.AbsolutePath == $"/repos/{Repository}"
                ? Identity(RepositoryId)
                : "[" + Release("v0.2.0-rc.6", prerelease: true, asset: "WinCoreManager-0.2.0-rc.6-win-x64-portable.zip") + "]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }));
        var installed = ParseVersion("0.2.0-rc.5");
        var vm = new SelfUpdateViewModel(new SettingsService(portable, data), Releases(client), installed, portable,
            publisherPublicKey: null, isLegacySetup: _ => false);

        Assert.True(vm.CheckOnStartup);
        Assert.Equal((int)UpdateChannel.Prerelease, vm.ChannelIndex);
        Assert.Equal((int)UpdateChannel.Stable,
            new SelfUpdateViewModel(new SettingsService(portable, data), Releases(client), ParseVersion("0.2.0"), portable,
                publisherPublicKey: null, isLegacySetup: _ => false).ChannelIndex);

        vm.CheckOnStartup = false;
        var disabledStartup = new SelfUpdateViewModel(new SettingsService(portable, data), Releases(client), installed, portable,
            publisherPublicKey: null, isLegacySetup: _ => false);
        Assert.False(disabledStartup.CheckOnStartup);
        await disabledStartup.UpdateOnStartupAsync(_ => throw new InvalidOperationException(), CancellationToken.None);
        Assert.Equal(0, checkCount);

        vm.CheckOnStartup = true;
        await vm.UpdateOnStartupAsync(_ => { }, CancellationToken.None);
        await vm.UpdateOnStartupAsync(_ => throw new InvalidOperationException(), CancellationToken.None);
        Assert.Equal(1, checkCount);
        Assert.Equal(UpdateState.MissingProductionKey, vm.State);
        Assert.Contains("P-256", WinCoreManager.Localization.PresentationText.Translate(vm.StatusText,
            System.Globalization.CultureInfo.GetCultureInfo("en-US")), StringComparison.Ordinal);
        Assert.Equal("0.2.0-rc.6", vm.AvailableVersion);
        Assert.True(vm.ShowBanner);
        Assert.True(vm.HasManualOffer);
        Assert.True(vm.DownloadCommand.CanExecute(null));
        Assert.False(vm.ApplyUpdateCommand.CanExecute(null));

        vm.ChannelIndex = (int)UpdateChannel.Stable;
        await vm.CheckCommand.ExecutionTask!;
        Assert.Equal(UpdateState.ReleaseUnavailable, vm.State);
        Assert.Equal((int)UpdateChannel.Stable,
            new SelfUpdateViewModel(new SettingsService(portable, data), Releases(client), installed, portable,
                publisherPublicKey: null, isLegacySetup: _ => false).ChannelIndex);
    }

    [Theory]
    [InlineData("{}", true)]
    [InlineData("{\"CheckUpdatesOnStartup\":false}", false)]
    [InlineData("{\"CheckUpdatesOnStartup\":null}", true)]
    public void Startup_update_preference_reads_legacy_settings_and_preserves_other_values(string json, bool expected)
    {
        using var temp = new Temp();
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, "app")).FullName;
        var profile = Path.Combine(temp.Path, "profile");
        File.WriteAllText(Path.Combine(root, "settings.json"),
            "{\"PortableMode\":true,\"Language\":\"en-US\"" + (json == "{}" ? "}" : "," + json[1..]));
        var settings = new SettingsService(root, profile);
        Assert.Equal(expected, settings.Settings.CheckUpdatesOnStartup);
        Assert.Equal("en-US", settings.Settings.Language);
        settings.Save();
        var reopened = new SettingsService(root, profile);
        Assert.Equal(expected, reopened.Settings.CheckUpdatesOnStartup);
        Assert.Equal("en-US", reopened.Settings.Language);
    }

    [Theory]
    [InlineData("current", nameof(StartupUpdatePhase.Current), nameof(UpdateState.Current))]
    [InlineData("empty", nameof(StartupUpdatePhase.Current), nameof(UpdateState.ReleaseUnavailable))]
    [InlineData("missing", nameof(StartupUpdatePhase.CheckFailed), nameof(UpdateState.ReleaseUnavailable))]
    [InlineData("offline", nameof(StartupUpdatePhase.CheckFailed), nameof(UpdateState.Network))]
    [InlineData("timeout", nameof(StartupUpdatePhase.CheckFailed), nameof(UpdateState.Timeout))]
    [InlineData("cancel", null, nameof(UpdateState.Canceled))]
    public async Task Startup_check_distinguishes_results_without_attempting_installation(string scenario, string? phase, string state)
    {
        using var temp = new Temp();
        using var cancellation = new CancellationTokenSource();
        using var client = new HttpClient(new Handler(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath == $"/repos/{Repository}")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Identity(RepositoryId)) };
            switch (scenario)
            {
                case "missing": return new HttpResponseMessage(HttpStatusCode.NotFound);
                case "offline": throw new HttpRequestException("fixture DNS");
                case "cancel":
                    cancellation.Cancel();
                    token.ThrowIfCancellationRequested();
                    break;
                case "timeout": await Task.Delay(Timeout.InfiniteTimeSpan, token); break;
            }
            var content = scenario == "current"
                ? "[" + Release("v0.1.0", prerelease: false, asset: "WinCoreManager-0.1.0-win-x64-portable.zip") + "]" : "[]";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) };
        }));
        var releases = new GitHubReleases(client, Repository, RepositoryId,
            scenario == "timeout" ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        var vm = new SelfUpdateViewModel(new TestSettings(), releases, Installed, temp.Path)
        {
            CanCloseApp = () => throw new InvalidOperationException("Unexpected preparation"),
        };
        var reports = new List<string>();
        await vm.UpdateOnStartupAsync(status => reports.Add(status.Phase.ToString()), cancellation.Token);
        Assert.Equal(state, vm.State.ToString());
        Assert.Equal(phase is null ? ["Checking"] : new[] { "Checking", phase }, reports);
        Assert.True(vm.IsIdle);
        Assert.Equal(phase == nameof(StartupUpdatePhase.CheckFailed), vm.ShowBanner);
        Assert.False(Directory.Exists(Path.Combine(temp.Path, PortablePackage.WorkDirectory)));
    }

    [Fact]
    public void Reopened_and_administrator_handoff_processes_skip_startup_update()
    {
        Assert.True(App.StartupUpdateAllowed([]));
        Assert.False(App.StartupUpdateAllowed([UpdateReadiness.Option, "pipe", "job", "1.0.0-rc.21"]));
        Assert.False(App.StartupUpdateAllowed([UpdateReadiness.ResumePreviousOption]));
        Assert.False(App.StartupUpdateAllowed([AdministratorHandoff.Option]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Banner_publishes_the_new_offer_with_its_own_status_after_a_failed_download(bool elevated)
    {
        using var temp = new Temp();
        string tag = "v0.10.0";
        string asset = AssetName;
        using var client = new HttpClient(new Handler((request, _) =>
        {
            var content = request.RequestUri!.AbsolutePath switch
            {
                $"/repos/{Repository}" => (HttpContent)new StringContent(Identity(RepositoryId)),
                $"/repos/{Repository}/releases" => new StringContent("[" + Release(tag, asset: asset) + "]"),
                var path when path == $"/{Repository}/releases/download/{tag}/{asset}" =>
                    new ByteArrayContent(tag == "v0.10.0" ? [30, 20, 10] : Asset),
                _ => throw new InvalidOperationException(request.RequestUri.AbsoluteUri),
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }));
        var destination = Path.Combine(temp.Path, "manual.zip");
        var vm = new SelfUpdateViewModel(new TestSettings(), Releases(client), Installed, temp.Path,
            publisherPublicKey: null, isLegacySetup: _ => false, session: new(elevated, () => null))
        {
            PickSavePath = _ => destination,
        };

        await vm.CheckCommand.ExecuteAsync(null);
        await vm.DownloadCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.VerificationFailed, vm.State);
        Assert.True(vm.ShowBanner);
        Assert.False(File.Exists(destination));

        tag = "v0.11.0";
        asset = "WinCoreManager-0.11.0-win-x64-portable.zip";
        var seen = new List<(string Version, UpdateState State)>();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SelfUpdateViewModel.ShowBanner) && vm.ShowBanner)
                seen.Add((vm.AvailableVersion, vm.State));
        };
        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal(("0.11.0", UpdateState.MissingProductionKey), Assert.Single(seen));
        Assert.True(vm.HasManualOffer);
        Assert.False(vm.ApplyUpdateCommand.CanExecute(null));
        await vm.DownloadCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.Downloaded, vm.State);
        Assert.Equal(Asset, File.ReadAllBytes(destination));
    }

    [StandardUserFact]
    public async Task Manual_zip_download_without_a_chosen_destination_changes_nothing()
    {
        using var temp = new Temp();
        using var client = Fake(release: Release(), body: Asset);
        var vm = new SelfUpdateViewModel(new TestSettings(), Releases(client), Installed, temp.Path,
            publisherPublicKey: null, isLegacySetup: _ => false)
        {
            PickSavePath = _ => null,
        };

        await vm.CheckCommand.ExecuteAsync(null);
        Assert.True(vm.HasManualOffer);
        var state = vm.State;

        await vm.DownloadCommand.ExecuteAsync(null);

        Assert.Equal(state, vm.State);
        Assert.False(vm.IsBusy);
        Assert.Empty(Directory.GetFiles(temp.Path, "*", SearchOption.AllDirectories));
    }

    [StandardUserFact]
    public Task Manual_zip_is_visible_in_settings_and_cannot_launch_the_installer() => WpfTestThread.Run(async () =>
    {
        using var temp = new Temp();
        using var client = Fake(release: Release(), body: Asset);
        var destination = Path.Combine(temp.Path, "manual.zip");
        var settings = new TestSettings();
        var update = new SelfUpdateViewModel(settings, Releases(client), Installed, temp.Path,
            publisherPublicKey: null, isLegacySetup: _ => false)
        {
            PickSavePath = _ => destination,
        };
        var settingsVm = new SettingsViewModel(settings, new FakeHistoryService(),
            new StartupPresentationTests.OfflineWinGet(), theme: null, advanced: null, selfUpdate: update);
        var main = StartupPresentationTests.CreateFixtureMain(settingsVm);
        var window = new MainWindow(main) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var localization = WinCoreManager.Localization.LocalizationService.Current;
        var previousLanguage = localization.Culture.Name;
        try
        {
            localization.Apply("pt-BR");
            await update.CheckCommand.ExecuteAsync(null);
            window.Show();
            main.OpenSettingsCommand.Execute(null);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();

            var page = Assert.Single(StartupPresentationTests.Descendants<WinCoreManager.Views.SettingsPage>(window));
            var buttons = StartupPresentationTests.Descendants<System.Windows.Controls.Button>(page).ToArray();
            var download = Assert.Single(buttons, button => ReferenceEquals(button.Command, update.DownloadCommand));
            Assert.True(download.IsVisible);
            Assert.True(download.IsEnabled);
            Assert.Equal("Baixar ZIP", download.Content);
            Assert.DoesNotContain(buttons, button => ReferenceEquals(button.Command, update.ApplyUpdateCommand) && button.IsVisible);

            await update.DownloadCommand.ExecuteAsync(null);
            Assert.Equal(UpdateState.Downloaded, update.State);
            Assert.Equal(Asset, File.ReadAllBytes(destination));
            Assert.False(Directory.Exists(Path.Combine(temp.Path, PortablePackage.WorkDirectory)));
        }
        finally
        {
            window.Close();
            localization.Apply(previousLanguage);
        }
    });

    [StandardUserFact]
    public async Task Legacy_setup_installations_are_excluded_from_automatic_zip_updates_and_guided_to_migrate()
    {
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var setupDir = Directory.CreateDirectory(Path.Combine(temp.Path, "legacy-setup")).FullName;
        WriteRealPortableLayout(setupDir, signer, incoming: false);

        var zipBytes = BuildSignedReleaseZip(temp.Path, "0.2.0-rc.6", signer, out var sigBytes);
        var releaseJson = ReleaseWithSignature("v0.2.0-rc.6", prerelease: true,
            asset: "WinCoreManager-0.2.0-rc.6-win-x64-portable.zip", zipBytes, sigBytes);
        using var client = FakeWithSignature("v0.2.0-rc.6", "WinCoreManager-0.2.0-rc.6-win-x64-portable.zip", releaseJson, zipBytes, sigBytes);
        var releases = Releases(client);
        var settings = new SettingsService(setupDir, Path.Combine(temp.Path, "profile"));
        var vm = new SelfUpdateViewModel(settings, releases, ParseVersion("0.2.0-rc.5"), setupDir,
            publisherPublicKey: publicKey, isLegacySetup: _ => true);

        await vm.CheckCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.LegacySetupMigrationRequired, vm.State);
        Assert.False(vm.SupportsAutomaticInstall);
        Assert.False(vm.ApplyUpdateCommand.CanExecute(null));
        Assert.True(vm.DownloadCommand.CanExecute(null));

        var check = await releases.CheckAsync(ParseVersion("0.2.0-rc.5"), UpdateChannel.Prerelease, default);
        var coordinator = new PortableUpdateCoordinator(releases, publicKey, setupDir, _ => true);
        var refused = await Assert.ThrowsAsync<UpdateException>(() =>
            coordinator.PrepareAsync(check.Offer!, new Progress<double>(), CancellationToken.None));
        Assert.Equal(UpdateState.LegacySetupMigrationRequired, refused.State);
    }

    [StandardUserFact]
    public async Task Unsigned_local_manifest_and_unsigned_release_package_report_specific_migration_reasons()
    {
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var portable = Directory.CreateDirectory(Path.Combine(temp.Path, "portable")).FullName;
        WriteRealPortableLayout(portable, signer: null, incoming: false);

        var zipBytes = BuildSignedReleaseZip(temp.Path, "0.2.0-rc.6", signer, out var sigBytes);
        var signedRelease = ReleaseWithSignature("v0.2.0-rc.6", prerelease: true,
            asset: "WinCoreManager-0.2.0-rc.6-win-x64-portable.zip", zipBytes, sigBytes);
        using var signedClient = FakeWithSignature("v0.2.0-rc.6", "WinCoreManager-0.2.0-rc.6-win-x64-portable.zip", signedRelease, zipBytes, sigBytes);
        var vmWithoutLocalSig = new SelfUpdateViewModel(new SettingsService(portable, Path.Combine(temp.Path, "profile")),
            Releases(signedClient), ParseVersion("0.2.0-rc.5"), portable, publisherPublicKey: publicKey, isLegacySetup: _ => false);

        await vmWithoutLocalSig.CheckCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.UnsignedInstalledManifest, vmWithoutLocalSig.State);
        Assert.False(vmWithoutLocalSig.SupportsAutomaticInstall);
        Assert.True(vmWithoutLocalSig.DownloadCommand.CanExecute(null));

        File.WriteAllBytes(Path.Combine(portable, PortablePackage.ManifestSignature),
            signer.SignData(File.ReadAllBytes(Path.Combine(portable, PortablePackage.Manifest)), HashAlgorithmName.SHA256));
        var unsignedRelease = Release("v0.2.0-rc.6", prerelease: true,
            asset: "WinCoreManager-0.2.0-rc.6-win-x64-portable.zip",
            digest: "sha256:" + Convert.ToHexString(SHA256.HashData(zipBytes)), assetSize: zipBytes.Length);
        using var unsignedClient = Fake(release: unsignedRelease);
        var vmWithoutReleaseSig = new SelfUpdateViewModel(new SettingsService(portable, Path.Combine(temp.Path, "profile2")),
            Releases(unsignedClient), ParseVersion("0.2.0-rc.5"), portable, publisherPublicKey: publicKey, isLegacySetup: _ => false);

        await vmWithoutReleaseSig.CheckCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.UnsignedReleasePackage, vmWithoutReleaseSig.State);
        Assert.False(vmWithoutReleaseSig.SupportsAutomaticInstall);
        Assert.True(vmWithoutReleaseSig.DownloadCommand.CanExecute(null));
    }

    [Fact]
    public async Task Late_startup_answer_opens_the_window_and_only_offers_the_update()
    {
        if (Environment.IsPrivilegedProcess) return;
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, "portable")).FullName;
        WriteRealPortableLayout(root, signer, incoming: false);
        var target = GitHubReleases.InstalledVersion;
        var asset = $"WinCoreManager-{target}-win-x64-portable.zip";
        var zipBytes = BuildSignedReleaseZip(temp.Path, target.ToString(), signer, out var sigBytes);
        var answer = new TaskCompletionSource();
        using var client = FakeWithSignature($"v{target}", asset, ReleaseWithSignature($"v{target}", !target.IsStable, asset, zipBytes, sigBytes),
            zipBytes, sigBytes, answer: answer.Task);
        var vm = new SelfUpdateViewModel(new SettingsService(root, temp.Path), Releases(client), ParseVersion("1.0.0-rc.1"), root,
            publisherPublicKey: Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo()), isLegacySetup: _ => false, session: new(false, () => null))
        {
            CanCloseApp = () => throw new InvalidOperationException("The window is in use"),
            LaunchHelper = (_, _) => throw new InvalidOperationException("The window is in use"),
        };
        var phases = new List<StartupUpdatePhase>();
        vm.BeginStartupCheck();
        Assert.False(await vm.WaitForStartupCheckAsync(status => phases.Add(status.Phase), TimeSpan.FromMilliseconds(50), default));
        Assert.Equal([StartupUpdatePhase.Checking], phases);

        var offer = vm.UpdateOnStartupAsync(_ => { }, default, offerOnly: true);
        answer.SetResult();
        await offer;
        Assert.Equal(UpdateState.Available, vm.State);
        Assert.True(vm.ShowBanner);
        Assert.True(vm.ApplyUpdateCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Authenticated_portable_update_applies_automatically_preserves_data_and_reports_result(bool elevated)
    {
        if (Environment.IsPrivilegedProcess) return;
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, "portable")).FullName;
        var profile = Directory.CreateDirectory(Path.Combine(temp.Path, "profile")).FullName;
        WriteRealPortableLayout(root, signer, incoming: false);

        var settingsPath = Path.Combine(root, "settings.json");
        File.WriteAllText(settingsPath, """{"PortableMode":true,"Language":"en-US","Theme":"Light","UpdateChannel":"Prerelease"}""");
        var dataDir = Directory.CreateDirectory(Path.Combine(root, "Data")).FullName;
        var dbPath = Path.Combine(dataDir, "history.db");
        using (var sqlite = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            sqlite.Open();
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "CREATE TABLE history(entry TEXT); INSERT INTO history VALUES('keep-me');";
            cmd.ExecuteNonQuery();
        }
        var profileNote = Path.Combine(profile, "receipt.json");
        File.WriteAllText(profileNote, """{"queued":false}""");
        var originalSettings = File.ReadAllText(settingsPath);
        var originalDbHash = SHA256.HashData(File.ReadAllBytes(dbPath));
        var oldExeHash = SHA256.HashData(File.ReadAllBytes(Path.Combine(root, PortablePackage.Executable)));

        var target = GitHubReleases.InstalledVersion;
        var asset = $"WinCoreManager-{target}-win-x64-portable.zip";
        var zipBytes = BuildSignedReleaseZip(temp.Path, target.ToString(), signer, out var sigBytes);
        var releaseJson = ReleaseWithSignature($"v{target}", !target.IsStable, asset, zipBytes, sigBytes);
        using var client = FakeWithSignature($"v{target}", asset, releaseJson, zipBytes, sigBytes);
        var releases = Releases(client);
        string? launchedRunner = null;
        UpdateVersion? launchedVersion = null;
        var closed = false;
        var launchRefused = true;
        var vm = new SelfUpdateViewModel(new SettingsService(root, profile), releases, ParseVersion("1.0.0-rc.1"), root,
            publisherPublicKey: publicKey, isLegacySetup: _ => false, session: new(elevated, () => null))
        {
            CanCloseApp = () => true,
            ConfirmUpdate = _ => throw new InvalidOperationException("Startup must not ask for confirmation"),
            LaunchHelper = (runner, version) =>
            {
                if (launchRefused) throw new System.ComponentModel.Win32Exception(1223);
                launchedRunner = runner;
                launchedVersion = version;
            },
            CloseForUpdate = () => { closed = true; return Task.CompletedTask; },
        };

        var phases = new List<StartupUpdatePhase>();
        await vm.UpdateOnStartupAsync(status => phases.Add(status.Phase), CancellationToken.None,
            (_, _) => throw new InvalidOperationException("The portable updater cannot ask for installer consent."));
        Assert.Equal(UpdateState.Canceled, vm.State);
        Assert.True(vm.SupportsAutomaticInstall);
        Assert.True(vm.ShowBanner);

        Assert.Contains(StartupUpdatePhase.Checking, phases);
        Assert.Contains(StartupUpdatePhase.Available, phases);
        Assert.Contains(StartupUpdatePhase.Handoff, phases);
        Assert.Null(launchedRunner);
        Assert.False(closed);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(root, PortablePackage.WorkDirectory)));

        launchRefused = false;
        await vm.UpdateOnStartupAsync(_ => throw new InvalidOperationException("Once per startup"), CancellationToken.None);
        Assert.False(closed);

        vm = new SelfUpdateViewModel(new SettingsService(root, profile), releases, ParseVersion("1.0.0-rc.1"), root,
            publisherPublicKey: publicKey, isLegacySetup: _ => false, session: new(elevated, () => null))
        {
            CanCloseApp = () => true,
            ConfirmUpdate = _ => throw new InvalidOperationException("Startup must not ask for confirmation"),
            LaunchHelper = (runner, version) => (launchedRunner, launchedVersion) = (runner, version),
            CloseForUpdate = () => { closed = true; return Task.CompletedTask; },
        };
        await vm.UpdateOnStartupAsync(_ => { }, CancellationToken.None);
        Assert.NotNull(launchedRunner);
        Assert.Equal(target, launchedVersion);
        Assert.True(closed);

        var verifiedHelper = File.ReadAllBytes(launchedRunner);
        File.AppendAllText(launchedRunner, "fixture alteration after staging");
        using (var pins = new PortableFileSystem())
        {
            var error = Assert.Throws<UpdateException>(() =>
                PortableUpdateCoordinator.PinVerifiedRunner(root, launchedRunner, publicKey, pins));
            Assert.Equal(UpdateState.VerificationFailed, error.State);
        }
        File.WriteAllBytes(launchedRunner, verifiedHelper);
        using (var pins = new PortableFileSystem())
        using (PortableUpdateCoordinator.PinVerifiedRunner(root, launchedRunner, publicKey, pins))
        {
            Assert.Throws<IOException>(() => File.OpenWrite(launchedRunner));
        }

        // Simulate helper executing the authenticated transaction on the staged job.
        var work = Path.GetDirectoryName(launchedRunner)!;
        var transaction = new PortableUpdateTransaction(root, work);
        PortablePackage.Extract(Path.Combine(work, "release.zip"), transaction.Staging, CancellationToken.None);
        PortablePackage.VerifyLayout(transaction.Staging, launchedVersion!);
        transaction.Apply(publisherKey: publicKey);
        transaction.Complete();

        Assert.NotEqual(oldExeHash, SHA256.HashData(File.ReadAllBytes(Path.Combine(root, PortablePackage.Executable))));
        Assert.Equal(originalSettings, File.ReadAllText(settingsPath));
        Assert.Equal(originalDbHash, SHA256.HashData(File.ReadAllBytes(dbPath)));
        Assert.Equal("""{"queued":false}""", File.ReadAllText(profileNote));

        // Reopened app reports update outcome clearly and startup auto-check does not erase it.
        var reopened = new SelfUpdateViewModel(new SettingsService(root, profile), releases, target, root,
            publisherPublicKey: publicKey, isLegacySetup: _ => false);
        reopened.NotifyUpdatedFrom(ParseVersion("1.0.0-rc.1"));
        await reopened.UpdateOnStartupAsync(_ => throw new InvalidOperationException(), CancellationToken.None);
        Assert.Equal(UpdateState.Updated, reopened.State);
        Assert.True(reopened.ShowBanner);
        Assert.Contains("1.0.0-rc.1", reopened.StatusText, StringComparison.Ordinal);
        Assert.Contains(target.ToString(), reopened.StatusText, StringComparison.Ordinal);

        // Authenticated job with preserved-*.bin files is pruned after completion.
        PortableUpdateCoordinator.PruneFinalized(root);
        Assert.False(Directory.Exists(work));
    }

    [Fact]
    public Task ApplyUpdate_closes_real_MainWindow_and_confirmation_renders_English() => WpfTestThread.Run(async () =>
    {
        if (Environment.IsPrivilegedProcess) return;
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, "portable")).FullName;
        var profile = Directory.CreateDirectory(Path.Combine(temp.Path, "profile")).FullName;
        WriteRealPortableLayout(root, signer, incoming: false);

        var target = GitHubReleases.InstalledVersion;
        var asset = $"WinCoreManager-{target}-win-x64-portable.zip";
        var zipBytes = BuildSignedReleaseZip(temp.Path, target.ToString(), signer, out var sigBytes);
        var releaseJson = ReleaseWithSignature($"v{target}", !target.IsStable, asset, zipBytes, sigBytes);
        using var client = FakeWithSignature($"v{target}", asset, releaseJson, zipBytes, sigBytes);
        var releases = Releases(client);

        var loc = WinCoreManager.Localization.LocalizationService.Current;
        loc.Apply("en-US");
        var mainVm = StartupPresentationTests.CreateFixtureMain();
        var window = new MainWindow(mainVm) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var previousMain = System.Windows.Application.Current.MainWindow;
        System.Windows.Application.Current.MainWindow = window;
        window.Show();
        var awaitConfirmation = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        try
        {
            string? capturedDialogText = null;
            bool? wasApplyingAtClose = null;
            SelfUpdateViewModel? vm = null;
            vm = new SelfUpdateViewModel(new SettingsService(root, profile), releases, ParseVersion("1.0.0-rc.1"), root,
                publisherPublicKey: publicKey, isLegacySetup: _ => false)
            {
                LaunchHelper = (_, _) => { },
                CloseForUpdate = () =>
                {
                    wasApplyingAtClose = vm!.IsApplying;
                    return window.CloseForUpdateAsync();
                },
            };
            await vm.CheckCommand.ExecuteAsync(null);
            awaitConfirmation.Tick += (_, _) =>
            {
                var dialog = System.Windows.Application.Current.Windows.OfType<WinCoreManager.Views.LocalizedDialog>()
                    .SingleOrDefault(item => item.Owner == window && item.IsVisible);
                if (dialog is null) return;
                awaitConfirmation.Stop();
                capturedDialogText = WinCoreManager.Localization.PresentationText.Translate(dialog.Message, loc.Culture);
                dialog.AcceptButton.RaiseEvent(new System.Windows.RoutedEventArgs(
                    System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            };
            awaitConfirmation.Start();
            await vm.ApplyUpdateCommand.ExecuteAsync(null);
            Assert.False(vm.IsApplying);
            Assert.False(wasApplyingAtClose);
            Assert.NotNull(capturedDialogText);
            Assert.Contains($"The update to {target} is ready", capturedDialogText, StringComparison.Ordinal);
            Assert.DoesNotContain("Baixar e instalar", capturedDialogText, StringComparison.Ordinal);
            Assert.False(window.IsVisible);
        }
        finally
        {
            awaitConfirmation.Stop();
            if (window.IsVisible) window.Close();
            System.Windows.Application.Current.MainWindow = previousMain;
            loc.Apply("pt-BR");
        }
    });

    [Theory]
    [InlineData("tampered-zip-signature")]
    [InlineData("tampered-zip")]
    [InlineData("tampered-manifest-signature")]
    [InlineData("wrong-key")]
    [InlineData("mismatched-prerelease")]
    [InlineData("download-unavailable")]
    [InlineData("insufficient-space")]
    public async Task Failed_portable_update_preparation_leaves_installation_untouched(string mutation)
    {
        if (Environment.IsPrivilegedProcess) return;
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var attacker = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var trustedKey = Convert.ToBase64String((mutation == "wrong-key" ? attacker : signer).ExportSubjectPublicKeyInfo());
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, "portable")).FullName;
        WriteRealPortableLayout(root, mutation == "wrong-key" ? attacker : signer, incoming: false);
        var beforeExe = File.ReadAllBytes(Path.Combine(root, PortablePackage.Executable));

        var actual = GitHubReleases.InstalledVersion;
        var target = actual with { Prerelease = actual.Prerelease + "-different" };
        if (actual.IsStable) target = actual with { Prerelease = "rc.1" };
        var asset = $"WinCoreManager-{target}-win-x64-portable.zip";
        var zipBytes = BuildSignedReleaseZip(temp.Path, target.ToString(), signer, out var sigBytes,
            corruptManifestSig: mutation == "tampered-manifest-signature");
        if (mutation == "tampered-zip-signature") sigBytes[0] ^= 0xFF;
        if (mutation == "tampered-zip") zipBytes[^1] ^= 0xFF;

        var releaseJson = ReleaseWithSignature($"v{target}", !target.IsStable, asset, zipBytes, sigBytes);
        using var client = FakeWithSignature($"v{target}", asset, releaseJson, zipBytes, sigBytes,
            mutation == "download-unavailable" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
        var releases = Releases(client);
        var check = await releases.CheckAsync(Installed, UpdateChannel.Prerelease, default);
        var offer = check.Offer!;
        if (mutation == "insufficient-space") offer = offer with { Size = long.MaxValue / 2 };
        var coordinator = new PortableUpdateCoordinator(releases, trustedKey, root, _ => false);

        var error = await Assert.ThrowsAsync<UpdateException>(() =>
            coordinator.PrepareAsync(offer, new Progress<double>(), CancellationToken.None));
        Assert.Equal(mutation switch
        {
            "mismatched-prerelease" => UpdateState.IncompatiblePackage,
            "download-unavailable" => UpdateState.GitHubUnavailable,
            "insufficient-space" => UpdateState.InsufficientSpace,
            _ => UpdateState.VerificationFailed,
        }, error.State);
        Assert.Equal(beforeExe, File.ReadAllBytes(Path.Combine(root, PortablePackage.Executable)));
        var workRoot = Path.Combine(root, PortablePackage.WorkDirectory);
        Assert.True(!Directory.Exists(workRoot) || Directory.GetFileSystemEntries(workRoot).Length == 0);
    }

    [Fact]
    public async Task Canceling_portable_update_during_preparation_cleans_up_job_and_preserves_data()
    {
        if (Environment.IsPrivilegedProcess) return;
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, "portable")).FullName;
        WriteRealPortableLayout(root, signer, incoming: false);
        File.WriteAllText(Path.Combine(root, "settings.json"), """{"PortableMode":true}""");

        var zipBytes = BuildSignedReleaseZip(temp.Path, "0.2.0-rc.6", signer, out var sigBytes);
        var releaseJson = ReleaseWithSignature("v0.2.0-rc.6", prerelease: true,
            asset: "WinCoreManager-0.2.0-rc.6-win-x64-portable.zip", zipBytes, sigBytes);
        using var client = FakeWithSignature("v0.2.0-rc.6", "WinCoreManager-0.2.0-rc.6-win-x64-portable.zip", releaseJson, zipBytes, sigBytes);
        var releases = Releases(client);
        var vm = new SelfUpdateViewModel(new SettingsService(root, Path.Combine(temp.Path, "profile")),
            releases, ParseVersion("0.2.0-rc.5"), root, publisherPublicKey: publicKey, isLegacySetup: _ => false)
        {
            CanCloseApp = () => true,
            ConfirmUpdate = _ => true,
        };

        await vm.CheckCommand.ExecuteAsync(null);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SelfUpdateViewModel.Progress) && vm.Progress > 0)
                vm.CancelCommand.Execute(null);
        };
        await vm.ApplyUpdateCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.Canceled, vm.State);
        var workRoot = Path.Combine(root, PortablePackage.WorkDirectory);
        Assert.True(!Directory.Exists(workRoot) || Directory.GetFileSystemEntries(workRoot).Length == 0);
        Assert.Equal("""{"PortableMode":true}""", File.ReadAllText(Path.Combine(root, "settings.json")));
    }

    [Fact]
    public void PacoteExigeAssinaturaDoPublicadorERejeitaAlteracao()
    {
        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(publisher.ExportSubjectPublicKeyInfo());
        var signature = publisher.SignData(Asset, HashAlgorithmName.SHA256);
        ReleaseTrust.Verify(new MemoryStream(Asset), new MemoryStream(signature), publicKey);
        Assert.Throws<UpdateException>(() => ReleaseTrust.Verify(new MemoryStream(Asset), new MemoryStream(signature), null));
        Assert.Throws<UpdateException>(() => ReleaseTrust.Verify(new MemoryStream(Asset), new MemoryStream(), publicKey));
        Assert.Throws<UpdateException>(() => ReleaseTrust.Verify(new MemoryStream([1, 2, 3]), new MemoryStream(signature), publicKey));
        Assert.Throws<UpdateException>(() => ReleaseTrust.Verify(new MemoryStream(Asset), new MemoryStream(signature),
            Convert.ToBase64String(other.ExportSubjectPublicKeyInfo())));
        Assert.Null(ReleaseTrust.PublisherPublicKey);
    }

    [Fact]
    public async Task Disabled_or_invalid_configuration_performs_no_request()
    {
        using var client = new HttpClient(new Handler((_, _) => throw new InvalidOperationException("Unexpected request.")));
        Assert.Equal(UpdateState.NotConfigured, (await Releases(client, null).CheckAsync(Installed, CancellationToken.None)).State);
        Assert.Equal(UpdateState.RepositoryUnavailable, (await Releases(client, "../unknown").CheckAsync(Installed, CancellationToken.None)).State);
        Assert.Equal("rsehenth/WinCore-Manager", GitHubReleases.OfficialRepository);
        Assert.Equal(1472964599L, GitHubReleases.OfficialRepositoryId);
    }

    [Fact]
    public async Task Repository_identity_release_absence_and_api_limit_are_distinguished()
    {
        using var missing = Fake(repoStatus: HttpStatusCode.NotFound);
        using var identity = Fake(repoId: 456);
        using var none = Fake(releaseStatus: HttpStatusCode.NotFound);
        using var rate = Fake(releaseStatus: HttpStatusCode.Forbidden);
        using var broken = Fake(release: "{");
        using var unavailable = Fake(releaseStatus: HttpStatusCode.ServiceUnavailable);
        Assert.Equal(UpdateState.RepositoryUnavailable, (await Releases(missing).CheckAsync(Installed, CancellationToken.None)).State);
        Assert.Equal(UpdateState.RepositoryUnavailable, (await Releases(identity).CheckAsync(Installed, CancellationToken.None)).State);
        Assert.Equal(UpdateState.ReleaseUnavailable, (await Releases(none).CheckAsync(Installed, CancellationToken.None)).State);
        Assert.Equal(UpdateState.RateLimited, (await Releases(rate).CheckAsync(Installed, CancellationToken.None)).State);
        Assert.Equal(UpdateState.InvalidResponse, (await Releases(broken).CheckAsync(Installed, CancellationToken.None)).State);
        Assert.Equal("GitHubUnavailable", (await Releases(unavailable).CheckAsync(Installed, CancellationToken.None)).State.ToString());
    }

    [Fact]
    public async Task Timeout_connection_and_user_cancellation_are_distinguished()
    {
        using var dns = new HttpClient(new Handler((_, _) => throw new HttpRequestException("Fixture DNS failure.")));
        Assert.Equal(UpdateState.Network, (await Releases(dns).CheckAsync(Installed, CancellationToken.None)).State);
        using var slow = new HttpClient(new Handler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage();
        }));
        var fastTimeout = new GitHubReleases(slow, Repository, RepositoryId, TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(5));
        Assert.Equal(UpdateState.Timeout, (await fastTimeout.CheckAsync(Installed, CancellationToken.None)).State);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Releases(slow).CheckAsync(Installed, cancel.Token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("WinCoreManager-0.10.0-win-arm64-portable.zip")]
    [InlineData("WinCoreManager-0.10.0-win-x86-portable.zip")]
    [InlineData("WinCoreManager-0.10.0-win-x64-setup.exe")]
    [InlineData("source.zip")]
    public async Task An_incompatible_or_missing_asset_is_refused(string? asset)
    {
        using var client = Fake(release: Release(asset: asset));
        var result = await Releases(client).CheckAsync(Installed, CancellationToken.None);
        Assert.Equal(UpdateState.IncompatiblePackage, result.State);
        Assert.Null(result.Offer);
        Assert.Equal($"https://github.com/{Repository}/releases/tag/v0.10.0", result.ReleasePage!.AbsoluteUri);
    }

    [Fact]
    public async Task Untrusted_asset_url_and_missing_digest_never_offer_installation()
    {
        using var moved = Fake(release: Release(download: "https://example.invalid/other.zip"));
        using var noHash = Fake(release: Release(digest: "unexpected"));
        Assert.Equal(UpdateState.IncompatiblePackage, (await Releases(moved).CheckAsync(Installed, CancellationToken.None)).State);
        Assert.Equal(UpdateState.VerificationFailed, (await Releases(noHash).CheckAsync(Installed, CancellationToken.None)).State);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public async Task Download_validates_size_truncation_and_digest(int scenario, bool accepted)
    {
        using var temp = new Temp();
        var asset = scenario switch { 1 => Asset[..2], 2 => new byte[] { 10, 20, 99 }, _ => Asset };
        using var client = Fake(body: asset);
        var releases = Releases(client);
        var offer = (await releases.CheckAsync(Installed, CancellationToken.None)).Offer!;
        var file = Path.Combine(temp.Path, "fixture.zip");
        if (accepted)
        {
            await releases.DownloadAsync(offer, file, new Progress<double>(), CancellationToken.None);
            Assert.Equal(Asset, File.ReadAllBytes(file));
        }
        else
        {
            var error = await Assert.ThrowsAsync<UpdateException>(() =>
                releases.DownloadAsync(offer, file, new Progress<double>(), CancellationToken.None));
            Assert.Equal(UpdateState.VerificationFailed, error.State);
            Assert.False(File.Exists(file));
        }
    }

    [Fact]
    public async Task Cancellation_during_download_removes_the_partial_file()
    {
        using var temp = new Temp();
        using var client = Fake(body: Asset);
        using var cancel = new CancellationTokenSource();
        var releases = Releases(client);
        var offer = (await releases.CheckAsync(Installed, default)).Offer!;
        var path = Path.Combine(temp.Path, "payload.part");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            releases.DownloadAsync(offer, path, new InlineProgress(cancel.Cancel), cancel.Token));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_local_http_server_serves_synthetic_metadata_to_the_same_client()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server = Task.Run(async () =>
        {
            foreach (var body in new[] { Identity(RepositoryId), "[" + Release() + "]" })
            {
                using var socket = await listener.AcceptTcpClientAsync(stop.Token);
                await using var stream = socket.GetStream();
                using var reader = new StreamReader(stream, leaveOpen: true);
                while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 }) { }
                var data = Encoding.UTF8.GetBytes(body);
                var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: {data.Length}\r\n\r\n");
                await stream.WriteAsync(header, stop.Token);
                await stream.WriteAsync(data, stop.Token);
            }
        }, stop.Token);
        try
        {
            using var transport = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            using var client = new HttpClient(new Handler((request, token) =>
            {
                Assert.Equal("https", request.RequestUri!.Scheme);
                Assert.Equal("api.github.com", request.RequestUri.Host);
                return transport.GetAsync($"http://127.0.0.1:{port}{request.RequestUri.AbsolutePath}", token);
            }));
            Assert.Equal(UpdateState.Available, (await Releases(client).CheckAsync(Installed, stop.Token)).State);
            await server;
        }
        finally
        {
            listener.Stop();
        }
    }

    [Theory]
    [InlineData("../outside.dll", 0)]
    [InlineData("/absolute.dll", 0)]
    [InlineData("C:/outside.dll", 0)]
    [InlineData("en-US/../outside.dll", 0)]
    [InlineData("Data/history.db", 0)]
    [InlineData("CON.dll", 0)]
    [InlineData("WinCoreManager.dll", -1610612736)]
    public void Zip_rejects_unsafe_paths_and_links_before_creating_staging(string name, int attributes)
    {
        using var temp = new Temp();
        var zip = Path.Combine(temp.Path, "fixture.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry(name);
            entry.ExternalAttributes = attributes;
            using var file = new StreamWriter(entry.Open());
            file.Write("fixture");
        }
        var stage = Path.Combine(temp.Path, "incoming");
        Assert.Throws<UpdateException>(() => PortablePackage.Extract(zip, stage, CancellationToken.None));
        Assert.False(Directory.Exists(stage));
    }

    [Fact]
    public void MalformedZipDoesNotCreateTheStagingDirectory()
    {
        using var temp = new Temp();
        var archive = Path.Combine(temp.Path, "malformed.zip");
        var staging = Path.Combine(temp.Path, "staging");
        File.WriteAllText(archive, "this is not ZIP");
        Assert.Throws<InvalidDataException>(() => PortablePackage.Extract(archive, staging, default));
        Assert.False(Directory.Exists(staging));
    }

    [Fact]
    public void Backup_failure_leaves_installation_untouched()
    {
        using var temp = new Temp();
        var (root, update) = SetupTransaction(temp.Path);
        File.WriteAllText(update.Backup, "cannot create backup directory");
        Assert.ThrowsAny<IOException>(() => update.Apply());
        Assert.False(update.Pending);
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(root, PortablePackage.Executable)));
    }

    [Fact]
    public async Task Synthetic_release_runs_from_HTTP_through_verified_archive_to_portable_swap()
    {
        using var temp = new Temp();
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, "portable")).FullName;
        var work = Directory.CreateDirectory(Path.Combine(root, PortablePackage.WorkDirectory, Guid.NewGuid().ToString("N"))).FullName;
        var transaction = new PortableUpdateTransaction(root, work);
        var fixture = Path.Combine(temp.Path, "release");
        WritePackage(root, "old");
        WritePackage(fixture, "new");
        File.WriteAllText(Path.Combine(root, "settings.json"), """{"Language":"en-US","Theme":"Light"}""");
        File.WriteAllText(Path.Combine(fixture, "settings.json"), """{"Language":"pt-BR","Theme":"Dark"}""");

        var archive = Path.Combine(temp.Path, "synthetic.zip");
        ZipFile.CreateFromDirectory(fixture, archive);
        var bytes = File.ReadAllBytes(archive);
        var release = Release(assetSize: bytes.Length, digest: "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)));
        using var client = Fake(release: release, body: bytes);
        var releases = Releases(client);
        var offer = (await releases.CheckAsync(Installed, CancellationToken.None)).Offer!;
        var downloaded = Path.Combine(work, "release.zip");
        await releases.DownloadAsync(offer, downloaded, new Progress<double>(), CancellationToken.None);
        PortablePackage.Extract(downloaded, transaction.Staging, CancellationToken.None);
        Assert.False(File.Exists(Path.Combine(transaction.Staging, "settings.json")));
        transaction.Apply();
        transaction.Complete();
        Assert.Equal("new exe", File.ReadAllText(Path.Combine(root, PortablePackage.Executable)));
        Assert.Equal("""{"Language":"en-US","Theme":"Light"}""", File.ReadAllText(Path.Combine(root, "settings.json")));
    }

    [Fact]
    public void A_locked_obsolete_binary_rolls_back_replacements()
    {
        using var temp = new Temp();
        var (root, update) = SetupTransaction(temp.Path);
        using var lockHandle = File.Open(Path.Combine(root, "old-only.dll"), FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.ThrowsAny<IOException>(() => update.Apply());
        Assert.False(update.Pending);
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(root, PortablePackage.Executable)));
        Assert.False(File.Exists(Path.Combine(root, "new-only.dll")));
    }

    [Theory]
    [InlineData("Dark", "pt-BR", false)]
    [InlineData("Light", "en-US", true)]
    public void Portable_swap_and_rollback_preserve_database_preferences_and_extra_user_files(string theme, string language, bool rollback)
    {
        using var temp = new Temp();
        var (root, update) = SetupTransaction(temp.Path);
        var settings = Path.Combine(root, "settings.json");
        var preferences = JsonSerializer.Serialize(new { Theme = theme, Language = language, PortableMode = true });
        File.WriteAllText(settings, preferences);
        var data = Directory.CreateDirectory(Path.Combine(root, "Data")).FullName;
        var database = Path.Combine(data, "history.db");
        using (var sqlite = new SqliteConnection($"Data Source={database};Pooling=False"))
        {
            sqlite.Open();
            using var command = sqlite.CreateCommand();
            command.CommandText = "CREATE TABLE history(value TEXT); INSERT INTO history VALUES ('fixture');";
            command.ExecuteNonQuery();
        }
        var original = SHA256.HashData(File.ReadAllBytes(database));
        var userBackup = Path.Combine(root, "user-backup.json");
        File.WriteAllText(userBackup, "user owned");

        if (rollback)
        {
            Assert.Throws<IOException>(() => update.Apply(() => throw new IOException("Synthetic replacement failure.")));
            Assert.False(update.Pending);
            Assert.Equal("old exe", File.ReadAllText(Path.Combine(root, PortablePackage.Executable)));
            Assert.True(File.Exists(Path.Combine(root, "old-only.dll")));
            Assert.False(File.Exists(Path.Combine(root, "new-only.dll")));
        }
        else
        {
            update.Apply();
            Assert.True(update.Pending);
            update.Complete();
            Assert.False(update.Pending);
            Assert.Equal("new exe", File.ReadAllText(Path.Combine(root, PortablePackage.Executable)));
            Assert.False(File.Exists(Path.Combine(root, "old-only.dll")));
            Assert.True(File.Exists(Path.Combine(root, "new-only.dll")));
        }

        Assert.Equal(preferences, File.ReadAllText(settings));
        Assert.Equal(original, SHA256.HashData(File.ReadAllBytes(database)));
        Assert.Equal("user owned", File.ReadAllText(userBackup));
    }

    [Fact]
    public void Pending_transaction_can_be_recovered_and_rollback_is_idempotent()
    {
        using var temp = new Temp();
        var (root, update) = SetupTransaction(temp.Path);
        update.Apply();
        Assert.True(update.Pending);
        Assert.Throws<UpdateException>(() => update.Apply());
        update.Rollback();
        update.Rollback();
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(root, PortablePackage.Executable)));
        Assert.False(update.Pending);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Recovery_revalidates_signed_manifest_after_interruption_and_rolls_back_on_failed_startup(bool automatic)
    {
        using var temp = new Temp();
        var (root, transaction) = SetupTransaction(temp.Path);
        var settingsFile = Path.Combine(root, "settings.json");
        File.WriteAllText(settingsFile, $$"""{"PortableMode":true,"CheckUpdatesOnStartup":{{automatic.ToString().ToLowerInvariant()}}}""");
        var work = Path.GetDirectoryName(transaction.Staging)!;
        var archivePath = Path.Combine(work, "release.zip");
        ZipFile.CreateFromDirectory(transaction.Staging, archivePath);
        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = Convert.ToBase64String(publisher.ExportSubjectPublicKeyInfo());
        var archiveBytes = File.ReadAllBytes(archivePath);
        File.WriteAllBytes(archivePath + ".sig", publisher.SignData(archiveBytes, HashAlgorithmName.SHA256));

        FileStream? lockedBackup = null;
        try
        {
            Assert.ThrowsAny<IOException>(() => transaction.Apply(() =>
            {
                lockedBackup = File.Open(Path.Combine(transaction.Backup, "old-only.dll"), FileMode.Open, FileAccess.Read, FileShare.None);
                throw new IOException("Synthetic interruption.");
            }));
        }
        finally { lockedBackup?.Dispose(); }
        Assert.Equal(work, Assert.Single(PortableUpdateCoordinator.FindPending(root)));
        var resumed = new PortableUpdateTransaction(root, work);
        Assert.True(resumed.InstalledManifestMatchesBackup());
        var staged = Path.Combine(transaction.Staging, "new-only.dll");
        File.WriteAllText(staged, "modified synthetic payload");
        Assert.Throws<UpdateException>(() => resumed.VerifyRecoveryEvidence(key));
        File.WriteAllText(staged, "new runtime");
        resumed.VerifyRecoveryEvidence(key);
        resumed.Rollback();
        Assert.Empty(PortableUpdateCoordinator.FindPending(root));
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(root, PortablePackage.Executable)));
        Assert.Equal(automatic, new SettingsService(root, temp.Path).Settings.CheckUpdatesOnStartup);

        var (secondRoot, secondTransaction) = SetupTransaction(Path.Combine(temp.Path, "probe-failure"));
        secondTransaction.Apply();
        Assert.True(secondTransaction.InstalledManifestMatchesIncoming());
        Assert.Throws<IOException>(() => secondTransaction.FinishVerifiedUpdate(_ => throw new IOException("Synthetic probe failure.")));
        Assert.False(secondTransaction.Pending);
        Assert.Equal("old exe", File.ReadAllText(Path.Combine(secondRoot, PortablePackage.Executable)));
    }

    [Fact]
    public void Rollback_retains_conflicting_content_and_pending_evidence()
    {
        using var temp = new Temp();
        var (root, transaction) = SetupTransaction(temp.Path);
        transaction.Apply();
        var conflict = Path.Combine(root, PortablePackage.Executable);
        File.WriteAllText(conflict, "different local file");
        Assert.Throws<UpdateException>(transaction.Rollback);
        Assert.True(transaction.Pending);
        Assert.Equal("different local file", File.ReadAllText(conflict));
        Assert.True(File.Exists(Path.Combine(root, "new-only.dll")));
    }

    [Fact]
    public void Cleanup_prunes_only_finalized_jobs_with_managed_contents()
    {
        using var temp = new Temp();
        var (root, transaction) = SetupTransaction(temp.Path);
        transaction.Apply();
        var folder = Path.GetDirectoryName(transaction.Staging)!;
        PortableUpdateCoordinator.PruneFinalized(root);
        Assert.True(transaction.Pending);
        transaction.Complete();
        var conflict = Path.Combine(folder, "user-note.txt");
        File.WriteAllText(conflict, "preserve");
        PortableUpdateCoordinator.PruneFinalized(root);
        Assert.True(File.Exists(conflict));
        Assert.True(Directory.Exists(transaction.Backup));
        File.Delete(conflict);
        PortableUpdateCoordinator.PruneFinalized(root);
        Assert.False(Directory.Exists(folder));
        Assert.Equal("new exe", File.ReadAllText(Path.Combine(root, PortablePackage.Executable)));
    }

    [Fact]
    public void Lock_serializes_update_against_running_app_and_other_updates()
    {
        using var temp = new Temp();
        using var application = PortableUpdateLease.TryAcquire(temp.Path);
        Assert.NotNull(application);
        PortableUpdateLease? other = null;
        var thread = new Thread(() => other = PortableUpdateLease.TryAcquire(temp.Path));
        thread.Start();
        thread.Join();
        Assert.Null(other);
        Assert.Equal(UpdateState.InsufficientSpace,
            Assert.Throws<UpdateException>(() => PortablePackage.RequireSpace(temp.Path, long.MaxValue)).State);
        Assert.Equal(UpdateState.CannotWrite,
            Assert.Throws<UpdateException>(() => PortablePackage.ResolveRoot(Path.GetPathRoot(temp.Path)!)).State);
    }

    [Fact]
    public void Security_migration_copies_only_data_and_settings_to_a_verified_new_folder()
    {
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var source = Directory.CreateDirectory(Path.Combine(temp.Path, "old")).FullName;
        var template = Path.Combine(temp.Path, "template");
        var target = Path.Combine(temp.Path, "patched");
        var sourceData = Directory.CreateDirectory(Path.Combine(source, "Data", "Backups")).FullName;
        File.WriteAllText(Path.Combine(sourceData, "sample.txt"), "original data");
        File.WriteAllText(Path.Combine(source, "settings.json"), "{\"PortableMode\":true,\"Theme\":\"Dark\"}");
        var oldRecovery = Directory.CreateDirectory(Path.Combine(source, PortablePackage.RecoveryDirectory)).FullName;
        File.WriteAllText(Path.Combine(oldRecovery, PortablePackage.RecoveryHelper), "old recoverer");
        File.WriteAllText(Path.Combine(source, "unexpected.dll"), "old binary");
        WriteRealPortableLayout(template, signer, incoming: false, migration: true);

        PortableSecurityMigration.Create(source, template, target, key, _ => { });

        Assert.Equal("original data", File.ReadAllText(Path.Combine(target, "Data", "Backups", "sample.txt")));
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "settings.json")), File.ReadAllBytes(Path.Combine(target, "settings.json")));
        Assert.Equal(File.ReadAllBytes(Path.Combine(template, PortablePackage.RecoveryDirectory, PortablePackage.RecoveryHelper)),
            File.ReadAllBytes(Path.Combine(target, PortablePackage.RecoveryDirectory, PortablePackage.RecoveryHelper)));
        Assert.Equal("old recoverer", File.ReadAllText(Path.Combine(oldRecovery, PortablePackage.RecoveryHelper)));
        Assert.False(File.Exists(Path.Combine(target, "unexpected.dll")));
        Assert.Throws<IOException>(() => PortableSecurityMigration.Create(source, template, target, key, _ => { }));
    }

    [Fact]
    public void Security_migration_rejects_a_changed_recoverer_before_creating_the_destination()
    {
        using var temp = new Temp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var source = Directory.CreateDirectory(Path.Combine(temp.Path, "old")).FullName;
        var template = Path.Combine(temp.Path, "template");
        var target = Path.Combine(temp.Path, "patched");
        WriteRealPortableLayout(template, signer, incoming: false, migration: true);
        File.AppendAllText(Path.Combine(template, PortablePackage.RecoveryDirectory, PortablePackage.RecoveryHelper), "changed");
        Assert.Throws<UpdateException>(() => PortableSecurityMigration.Create(source, template, target,
            Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo()), _ => { }));
        Assert.False(Directory.Exists(target));
    }

    private static readonly Lazy<(byte[] AppDll, string AppDllHash, byte[] AppExe, string AppExeHash, byte[] IncomingExe, string IncomingExeHash)> CachedBinaries = new(() =>
    {
        var appDllPath = typeof(App).Assembly.Location;
        var appDll = File.ReadAllBytes(appDllPath);
        var appExe = File.ReadAllBytes(Path.ChangeExtension(appDllPath, ".exe"));
        var incomingExe = new byte[appExe.Length + 1];
        Buffer.BlockCopy(appExe, 0, incomingExe, 0, appExe.Length);
        incomingExe[^1] = 0x5A;
        return (appDll, Convert.ToHexString(SHA256.HashData(appDll)),
                appExe, Convert.ToHexString(SHA256.HashData(appExe)),
                incomingExe, Convert.ToHexString(SHA256.HashData(incomingExe)));
    });

    private static void WriteRealPortableLayout(string root, ECDsa? signer, bool incoming, bool migration = false)
    {
        Directory.CreateDirectory(root);
        var bin = CachedBinaries.Value;
        string[] payload = [PortablePackage.Executable, PortablePackage.Helper, "WinCoreManager.dll",
            "WinCoreManager.runtimeconfig.json", "WinCoreManager.deps.json", "en-US/WinCoreManager.resources.dll",
            "coreclr.dll", "hostpolicy.dll", "e_sqlite3.dll"];
        var rows = new List<string>();
        var files = migration ? payload.Append(PortablePackage.MigrationGuide) : payload;
        foreach (var relative in files.Order(StringComparer.Ordinal))
        {
            var destination = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            string hash;
            if (relative == "WinCoreManager.dll")
            {
                File.WriteAllBytes(destination, bin.AppDll);
                hash = bin.AppDllHash;
            }
            else if (relative == PortablePackage.Executable)
            {
                File.WriteAllBytes(destination, incoming ? bin.IncomingExe : bin.AppExe);
                hash = incoming ? bin.IncomingExeHash : bin.AppExeHash;
            }
            else if (relative == PortablePackage.Helper)
            {
                File.WriteAllBytes(destination, bin.AppExe);
                hash = bin.AppExeHash;
            }
            else
            {
                var bytes = Encoding.UTF8.GetBytes(incoming ? "incoming-" + relative : "installed-" + relative);
                File.WriteAllBytes(destination, bytes);
                hash = Convert.ToHexString(SHA256.HashData(bytes));
            }
            rows.Add($"{hash}  {relative}");
        }
        var manifest = Path.Combine(root, PortablePackage.Manifest);
        File.WriteAllLines(manifest, rows, new UTF8Encoding(false));
        if (signer is not null)
        {
            File.WriteAllBytes(manifest + ".sig", signer.SignData(File.ReadAllBytes(manifest), HashAlgorithmName.SHA256));
        }
        var recoveryDir = Directory.CreateDirectory(Path.Combine(root, PortablePackage.RecoveryDirectory)).FullName;
        var recoverer = Path.Combine(recoveryDir, PortablePackage.RecoveryHelper);
        File.WriteAllBytes(recoverer, bin.AppExe);
        if (signer is not null)
        {
            var declaration = Path.Combine(recoveryDir, RecoveryDeclaration.FileName);
            File.WriteAllText(declaration, RecoveryDeclaration.Expected(bin.AppExeHash,
                Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo())));
            File.WriteAllBytes(declaration + ".sig", signer.SignData(File.ReadAllBytes(declaration), HashAlgorithmName.SHA256));
        }
    }

    private static byte[] BuildSignedReleaseZip(string scratch, string version, ECDsa signer, out byte[] signature,
        bool corruptManifestSig = false)
    {
        // Build the release ZIP once in memory (Stored / single-pass) instead of double-compressing 13 MB on disk.
        var bin = CachedBinaries.Value;
        var sep = corruptManifestSig ? "/" : "\\";
        string EntryName(string relative) => "WinCoreManager" + sep + relative.Replace("/", sep, StringComparison.Ordinal);

        string[] payload = [PortablePackage.Executable, PortablePackage.Helper, "WinCoreManager.dll",
            "WinCoreManager.runtimeconfig.json", "WinCoreManager.deps.json", "en-US/WinCoreManager.resources.dll",
            "coreclr.dll", "hostpolicy.dll", "e_sqlite3.dll"];
        var rows = new List<string>();
        var files = new List<(string Relative, byte[] Bytes)>();
        foreach (var relative in payload.Order(StringComparer.Ordinal))
        {
            byte[] content;
            string hash;
            if (relative == "WinCoreManager.dll") { content = bin.AppDll; hash = bin.AppDllHash; }
            else if (relative == PortablePackage.Executable) { content = bin.IncomingExe; hash = bin.IncomingExeHash; }
            else if (relative == PortablePackage.Helper) { content = bin.AppExe; hash = bin.AppExeHash; }
            else
            {
                content = Encoding.UTF8.GetBytes("incoming-" + relative);
                hash = Convert.ToHexString(SHA256.HashData(content));
            }
            rows.Add($"{hash}  {relative}");
            files.Add((relative, content));
        }
        var manifestBytes = new UTF8Encoding(false).GetBytes(string.Join(Environment.NewLine, rows) + Environment.NewLine);
        var manifestSig = signer.SignData(manifestBytes, HashAlgorithmName.SHA256);
        if (corruptManifestSig) manifestSig[0] ^= 0xFF;

        var declarationBytes = Encoding.UTF8.GetBytes(RecoveryDeclaration.Expected(bin.AppExeHash,
            Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo())));
        var declarationSig = signer.SignData(declarationBytes, HashAlgorithmName.SHA256);

        files.Add((PortablePackage.Manifest, manifestBytes));
        files.Add((PortablePackage.ManifestSignature, manifestSig));
        files.Add((PortablePackage.RecoveryDirectory + "/" + PortablePackage.RecoveryHelper, bin.AppExe));
        files.Add((PortablePackage.RecoveryDirectory + "/" + RecoveryDeclaration.FileName, declarationBytes));
        files.Add((PortablePackage.RecoveryDirectory + "/" + RecoveryDeclaration.SignatureName, declarationSig));
        files.Add(("settings.json", Encoding.UTF8.GetBytes("{\"PortableMode\":true}\n")));
        files.Add(("RECUPERACAO-RECOVERY.md", Encoding.UTF8.GetBytes("Recovery guide")));

        using var memory = new MemoryStream(capacity: bin.AppDll.Length + 1024 * 1024);
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (relative, content) in files)
            {
                var entry = archive.CreateEntry(EntryName(relative), CompressionLevel.NoCompression);
                using var stream = entry.Open();
                stream.Write(content, 0, content.Length);
            }
        }
        var bytes = memory.ToArray();
        signature = signer.SignData(bytes, HashAlgorithmName.SHA256);
        return bytes;
    }

    private static string ReleaseWithSignature(string tag, bool prerelease, string asset, byte[] zipBytes, byte[] sigBytes) =>
        JsonSerializer.Serialize(new
        {
            tag_name = tag, draft = false, prerelease, body = "Portable release notes.", published_at = "2026-11-29T12:00:00Z",
            assets = new object[]
            {
                new
                {
                    name = asset, state = "uploaded", content_type = "application/zip", size = zipBytes.Length,
                    browser_download_url = $"https://github.com/{Repository}/releases/download/{tag}/{asset}",
                    digest = "sha256:" + Convert.ToHexString(SHA256.HashData(zipBytes)),
                },
                new
                {
                    name = asset + ".sig", state = "uploaded", content_type = "application/octet-stream", size = sigBytes.Length,
                    browser_download_url = $"https://github.com/{Repository}/releases/download/{tag}/{asset}.sig",
                },
            },
        });

    private static HttpClient FakeWithSignature(string tag, string asset, string releaseJson, byte[] zipBytes, byte[] sigBytes,
        HttpStatusCode downloadStatus = HttpStatusCode.OK, Task? answer = null) =>
        new(new Handler(async (request, _) =>
        {
            if (answer is not null) await answer;
            var response = request.RequestUri!.AbsolutePath switch
            {
                $"/repos/{Repository}" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Identity(RepositoryId)) },
                $"/repos/{Repository}/releases" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[" + releaseJson + "]") },
                var p when p == $"/{Repository}/releases/download/{tag}/{asset}" =>
                    new HttpResponseMessage(downloadStatus) { Content = new ByteArrayContent(zipBytes) },
                var p when p == $"/{Repository}/releases/download/{tag}/{asset}.sig" =>
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sigBytes) },
                _ => throw new InvalidOperationException(request.RequestUri.AbsoluteUri),
            };
            return response;
        }));

    private static (string Root, PortableUpdateTransaction Update) SetupTransaction(string temp)
    {
        var root = Directory.CreateDirectory(Path.Combine(temp, "portable")).FullName;
        var work = Path.Combine(root, PortablePackage.WorkDirectory, Guid.NewGuid().ToString("N"));
        var update = new PortableUpdateTransaction(root, work);
        WritePackage(root, "old");
        WritePackage(update.Staging, "new");
        return (root, update);
    }

    private static void WritePackage(string directory, string value)
    {
        Directory.CreateDirectory(directory);
        var contents = new Dictionary<string, string>
        {
            [PortablePackage.Executable] = value + " exe",
            [PortablePackage.Helper] = value + " helper",
            [value + "-only.dll"] = value + " runtime",
        };
        foreach (var (name, text) in contents)
        {
            File.WriteAllText(Path.Combine(directory, name), text);
        }
        File.WriteAllLines(Path.Combine(directory, PortablePackage.Manifest), contents.Keys.Select(name =>
            $"{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, name))))}  {name}"));
    }

    private static UpdateVersion ParseVersion(string version) =>
        UpdateVersion.TryParse(version, out var parsed) ? parsed : throw new ArgumentException(version);

    private static GitHubReleases Releases(HttpClient client, string? repository = Repository) =>
        new(client, repository, RepositoryId, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5));

    private static string Release(string tag = "v0.10.0", bool draft = false, bool prerelease = false,
        string? asset = AssetName, string? download = null, string? digest = null, int? assetSize = null) => JsonSerializer.Serialize(new
        {
            tag_name = tag, draft, prerelease, body = "Synthetic notes.", published_at = "2026-11-29T12:00:00Z",
            assets = asset is null ? [] : new[]
            {
                new
                {
                    name = asset, state = "uploaded", content_type = asset.EndsWith(".exe", StringComparison.Ordinal) ?
                        "application/x-msdownload" : "application/zip", size = assetSize ?? Asset.Length,
                    browser_download_url = download ?? $"https://github.com/{Repository}/releases/download/{tag}/{asset}",
                    digest = digest ?? "sha256:" + Digest,
                }
            },
        });

    private static string Identity(long id) => JsonSerializer.Serialize(new { full_name = Repository, id, @private = false });

    private static HttpClient Fake(HttpStatusCode repoStatus = HttpStatusCode.OK, long repoId = RepositoryId,
        HttpStatusCode releaseStatus = HttpStatusCode.OK, string? release = null, byte[]? body = null) =>
        new(new Handler((request, _) =>
        {
            Assert.Equal("https", request.RequestUri!.Scheme);
            var response = request.RequestUri.AbsolutePath switch
            {
                $"/repos/{Repository}" => new HttpResponseMessage(repoStatus) { Content = new StringContent(Identity(repoId)) },
                $"/repos/{Repository}/releases" => new HttpResponseMessage(releaseStatus) { Content = new StringContent(
                    release?.StartsWith('[') == true ? release : "[" + (release ?? Release()) + "]") },
                $"/{Repository}/releases/download/v0.10.0/{AssetName}" when body is not null =>
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) },
                _ => throw new InvalidOperationException(request.RequestUri.AbsoluteUri),
            };
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                response.Headers.Add("X-RateLimit-Remaining", "0");
            }
            return Task.FromResult(response);
        }));

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }

    private sealed class PausedDownload(byte[] bytes) : MemoryStream(bytes)
    {
        private readonly TaskCompletionSource _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Resume() => _resume.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == 0) return await base.ReadAsync(buffer[..1], cancellationToken);
            await _resume.Task.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class InlineProgress(Action callback) : IProgress<double>
    {
        public void Report(double _) => callback();
    }

    private sealed class Temp : IDisposable
    {
        public string Path { get; } = Directory.CreateDirectory(new TestSettings().DataDirectory).FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
