using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureRc21UpdaterAsync(MainWindow window, MainViewModel vm, string output, string tag, double scale)
    {
        var fixture = Path.GetFullPath(Args["rc21-updater"]);
        var root = Path.Combine(fixture, "old");
        var key = File.ReadAllText(Path.Combine(fixture, "test-spki.txt"));
        var package = Path.Combine(fixture, "WinCoreManager-1.0.0-rc.22-win-x64-portable.zip");
        var handler = new Rc21UpdateFixture(package);
        using var http = new HttpClient(handler);
        var releases = new GitHubReleases(http, GitHubReleases.OfficialRepository, GitHubReleases.OfficialRepositoryId,
            TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(2), publisherKey: key);
        vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, vm.Settings)).IsSelected = true;
        await Settle(100);
        var page = Descendant<SettingsPage>(window);
        var card = Descendants<Border>(page).First(item => item.DataContext is SelfUpdateViewModel);
        var results = new List<string>();

        async Task<SelfUpdateViewModel> OfferAsync(PortableUpdateSession session, UpdateState state)
        {
            var updater = new SelfUpdateViewModel(new SettingsService(output, Path.Combine(output, "profile")), releases,
                new UpdateVersion(1, 0, 0, "rc.21"), root, key, _ => false, session) { CanCloseApp = () => true };
            card.DataContext = updater;
            await updater.CheckCommand.ExecuteAsync(null);
            if (updater.State != state || !updater.HasReleaseNotes || updater.AvailableVersion != "1.0.0-rc.22" ||
                updater.ApplyUpdateCommand.CanExecute(null) != (state == UpdateState.Available))
                throw new InvalidOperationException($"Unexpected offer: {updater.State}.");
            return updater;
        }

        async Task CaptureAsync(SelfUpdateViewModel updater, string name)
        {
            card.BringIntoView();
            await Settle(100);
            Shot((FrameworkElement)window.Content, Path.Combine(output, $"{tag}-{name}.png"), scale);
            results.Add($"{name}: {updater.State} | {PresentationText.Translate(updater.SimpleStatusText, LocalizationService.Current.Culture)}");
        }

        var normal = await OfferAsync(new(elevated: false), UpdateState.Available);
        await CaptureAsync(normal, "01-standard-offer");
        var elevated = await OfferAsync(new(elevated: true, openDesktopToken: () => null), UpdateState.Available);
        var notes = Descendants<Expander>(card).Single(item => Equals(item.Header, LocalizationService.Current["Updater.ReleaseNotes"]));
        notes.IsExpanded = true;
        await CaptureAsync(elevated, "02-elevated-offer-notes");
        notes.IsExpanded = false;
        var install = Descendants<Button>(card).Single(button => button.Command == elevated.ApplyUpdateCommand);
        if (!install.IsEnabled || !install.Focusable || !install.IsTabStop)
            throw new InvalidOperationException("Update button is unavailable to keyboard users.");

        handler.PauseDownload = true;
        var applying = elevated.ApplyUpdateCommand.ExecuteAsync(null);
        if (await Task.WhenAny(handler.DownloadPaused.Task, applying).WaitAsync(TimeSpan.FromSeconds(30)) == applying)
            throw new InvalidOperationException($"Download ended early: {elevated.State}.");
        try { await CaptureAsync(elevated, "03-progress"); }
        finally { elevated.CancelCommand.Execute(null); await applying; }
        if (elevated.State != UpdateState.Canceled) throw new InvalidOperationException("Download did not cancel.");
        await CaptureAsync(elevated, "04-canceled");

        handler.PauseDownload = false;
        var dialogCaptured = false;
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            if (Application.Current.Windows.OfType<LocalizedDialog>().SingleOrDefault(dialog => dialog.IsVisible) is not { } dialog) return;
            try
            {
                Shot(dialog, Path.Combine(output, $"{tag}-05-verified-confirmation.png"), scale);
                dialogCaptured = elevated.State == UpdateState.Ready;
            }
            finally { dialog.DialogResult = false; }
        };
        timer.Start();
        try { await elevated.ApplyUpdateCommand.ExecuteAsync(null); }
        finally { timer.Stop(); }
        if (!dialogCaptured || elevated.State != UpdateState.Canceled)
            throw new InvalidOperationException($"Verified confirmation did not open and cancel: {elevated.State}.");
        results.Add("05-verified-confirmation: Ready; dialog declined");

        var wrongUser = await OfferAsync(new(true, () => throw new WindowsSessionCapabilities.DesktopUserMismatchException()),
            UpdateState.DifferentDesktopUser);
        await CaptureAsync(wrongUser, "06-different-user");
        var noDesktop = await OfferAsync(new(true, () => throw new Win32Exception(1168)), UpdateState.DesktopSessionUnavailable);
        await CaptureAsync(noDesktop, "07-no-desktop");
        File.WriteAllLines(Path.Combine(output, $"{tag}-states.txt"), results);
    }

    private sealed class Rc21UpdateFixture(string package) : HttpMessageHandler
    {
        private const string Tag = "v1.0.0-rc.22";
        internal bool PauseDownload { get; set; }
        internal TaskCompletionSource DownloadPaused { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly string _digest = PackageDigest(package);

        private static string PackageDigest(string path)
        {
            using var input = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var repo = GitHubReleases.OfficialRepository;
            var asset = Path.GetFileName(package);
            var url = $"https://github.com/{repo}/releases/download/{Tag}/{asset}";
            HttpContent content = request.RequestUri!.AbsolutePath switch
            {
                var path when path == $"/repos/{repo}" => JsonContent.Create(new
                    { full_name = repo, id = GitHubReleases.OfficialRepositoryId, @private = false, fork = false }),
                var path when path == $"/repos/{repo}/releases" => JsonContent.Create(new[] { new
                {
                    tag_name = Tag, draft = false, prerelease = true, published_at = "2026-12-04T00:00:00Z",
                    body = "Atualização portátil de laboratório.\nDisposable portable update fixture.",
                    assets = new[] {
                        new { name = asset, state = "uploaded", content_type = "application/zip", size = new FileInfo(package).Length,
                            browser_download_url = url, digest = "sha256:" + _digest },
                        new { name = asset + ".sig", state = "uploaded", content_type = "application/octet-stream", size = 64L,
                            browser_download_url = url + ".sig", digest = "" },
                    },
                } }),
                _ when request.RequestUri.AbsoluteUri == url => new StreamContent(PauseDownload
                    ? new PausedArchive(package, DownloadPaused) : File.OpenRead(package)),
                _ when request.RequestUri.AbsoluteUri == url + ".sig" => new StreamContent(File.OpenRead(package + ".sig")),
                _ => throw new InvalidOperationException(request.RequestUri.AbsoluteUri),
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class PausedArchive(string path, TaskCompletionSource paused) : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position >= Length / 4)
            {
                paused.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }
            return await base.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
    }
}
