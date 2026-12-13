using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class DualDistributionTests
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
    [InlineData(false)]
    [InlineData(true)]
    public async Task Installed_update_elevates_the_pinned_verified_installer_and_a_refused_uac_keeps_the_app_and_data(bool approve)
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
                ConfirmUpdate = _ => true,
                CloseForUpdate = () => { closes++; return Task.CompletedTask; },
            };
            await vm.UpdateOnStartupAsync(_ => { }, default);
            await vm.ApplyUpdateCommand.ExecuteAsync(null);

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
}
