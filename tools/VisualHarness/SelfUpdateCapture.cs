using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows.Controls;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task PreviewPrereleaseAsync(Border card, string output)
    {
        var executableFolder = Directory.CreateDirectory(Path.Combine(output, "fixture-portable")).FullName;
        File.WriteAllText(Path.Combine(executableFolder, PortablePackage.Manifest), "");
        var settings = new SettingsService(executableFolder, Path.Combine(output, "fixture-profile"));
        using var http = new HttpClient(new PrereleaseFixture());
        var releases = new GitHubReleases(http, GitHubReleases.OfficialRepository,
            GitHubReleases.OfficialRepositoryId, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        var updater = new SelfUpdateViewModel(settings, releases, new UpdateVersion(0, 2, 0, "rc.4"), executableFolder);
        card.DataContext = updater;
        await updater.CheckCommand.ExecuteAsync(null);
    }

    private sealed class PrereleaseFixture : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string repository = "rsehenth/WinCore-Manager";
            const string tag = "v0.2.0-rc.5";
            const string asset = "WinCoreManager-0.2.0-rc.5-win-x64-portable.zip";
            HttpContent content = request.RequestUri!.AbsolutePath == $"/repos/{repository}"
                ? JsonContent.Create(new { full_name = repository, id = GitHubReleases.OfficialRepositoryId, @private = false, fork = false })
                : JsonContent.Create(new[]
                {
                    new
                    {
                        tag_name = tag, draft = false, prerelease = true, published_at = "2026-11-29T13:54:55Z",
                        body = "Notas de demonstração da pré-release para a captura do atualizador.",
                        assets = new[]
                        {
                            new
                            {
                                name = asset, state = "uploaded", content_type = "application/zip", size = 81_473_746,
                                browser_download_url = $"https://github.com/{repository}/releases/download/{tag}/{asset}",
                                digest = "sha256:" + new string('a', 64),
                            },
                        },
                    },
                });
            return Task.FromResult(new HttpResponseMessage { Content = content });
        }
    }
}
