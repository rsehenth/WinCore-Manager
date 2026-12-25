using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services;

/// <summary>
/// App Installer (WinGet) as published by Microsoft in github.com/microsoft/winget-cli, for a Windows that has no copy to register.
/// Same packages as Microsoft's own Repair-WinGetPackageManager, installed for the current user only and without elevation.
/// </summary>
internal sealed partial class AppInstallerPackage(string folder,
    Func<string, Action<string>?, WinGetProcessControl, CancellationToken, Task<ProcessRunResult>> install,
    HttpClient? http = null, Func<string, bool>? isSignedByMicrosoft = null)
{
    internal const string BundleName = WinGetTrust.AppInstallerFamily + ".msixbundle";
    private const string DependenciesName = "DesktopAppInstaller_Dependencies.zip";
    private const long MaximumAsset = 1L << 30, MaximumDependency = 256L << 20;
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);
    private static readonly Uri LatestRelease = new("https://api.github.com/repos/microsoft/winget-cli/releases/latest");
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.None,
    }) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 4 << 20 };

    private sealed record Asset(string Name, Uri Download, long Size, byte[] Digest);

    /// <summary>Null when every package is on disk and verified; otherwise the reason nothing can be installed.</summary>
    /// <param name="confirm">Receives the published size in bytes before the download starts.</param>
    internal async Task<WinGetComponentOutcome?> DownloadAsync(Func<long, Task<bool>> confirm, Action<double> progress, CancellationToken token)
    {
        if (RuntimeInformation.OSArchitecture != Architecture.X64) return WinGetComponentOutcome.RegistrationUnavailable;
        try
        {
            Discard();
            Directory.CreateDirectory(folder);
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
            stall.CancelAfter(StallLimit);
            var assets = await ReadReleaseAsync(stall.Token).ConfigureAwait(false);
            var total = assets.Sum(asset => asset.Size);
            stall.CancelAfter(Timeout.InfiniteTimeSpan);
            if (!await confirm(total).ConfigureAwait(false)) return WinGetComponentOutcome.Cancelled;
            stall.CancelAfter(StallLimit);
            progress(0);
            long done = 0;
            var percent = 0;
            foreach (var asset in assets)
                await DownloadAsync(asset, count =>
                {
                    stall.CancelAfter(StallLimit);
                    done += count;
                    var now = (int)(100 * done / total);
                    if (now == percent) return;
                    percent = now;
                    progress((double)done / total);
                }, stall.Token).ConfigureAwait(false);
            stall.CancelAfter(Timeout.InfiniteTimeSpan);

            var archive = Path.Combine(folder, DependenciesName);
            using (var zip = ZipFile.OpenRead(archive))
                foreach (var entry in zip.Entries.Where(entry => DependencyPattern().IsMatch(entry.FullName)))
                {
                    if (entry.Length > MaximumDependency) throw new InvalidDataException("Unexpected dependency size.");
                    entry.ExtractToFile(Path.Combine(folder, entry.Name));
                }
            File.Delete(archive);
            token.ThrowIfCancellationRequested();
            return Verified(folder, isSignedByMicrosoft) ? null : WinGetComponentOutcome.VerificationFailed;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return WinGetComponentOutcome.Offline; }
        catch (HttpRequestException ex) { return Failed(ex, WinGetComponentOutcome.Offline); }
        catch (HttpIOException ex) { return Failed(ex, WinGetComponentOutcome.Offline); }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or KeyNotFoundException or FormatException)
        { return Failed(ex, WinGetComponentOutcome.VerificationFailed); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return Failed(ex, WinGetComponentOutcome.Failed); }

        static WinGetComponentOutcome Failed(Exception error, WinGetComponentOutcome outcome)
        {
            DiagnosticTrace.Operation("winget.app-installer-package", error, "nothing was installed");
            return outcome;
        }
    }

    internal Task<ProcessRunResult> InstallAsync(Action<string>? output, WinGetProcessControl control, CancellationToken token) =>
        install(folder, output, control, token);

    internal void Discard()
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { DiagnosticTrace.Operation("winget.app-installer-package", ex, "package cache could not be cleared"); }
    }

    /// <summary>The bundle and every dependency must exist and carry a valid Microsoft signature. Windows checks them again.</summary>
    internal static bool Verified(string folder, Func<string, bool>? isSignedByMicrosoft = null)
    {
        isSignedByMicrosoft ??= static path => StartupSignature.VerifiedPublisher(path) == "Microsoft Corporation";
        var dependencies = Dependencies(folder);
        var bundle = Path.Combine(folder, BundleName);
        return dependencies.Length > 0 && File.Exists(bundle) && dependencies.Append(bundle).All(isSignedByMicrosoft);
    }

    internal static string[] Dependencies(string folder) => Directory.GetFiles(folder, "*_x64.appx");

    private async Task<Asset[]> ReadReleaseAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestRelease);
        request.Headers.UserAgent.ParseAdd("WinCoreManager");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await (http ?? Client).SendAsync(request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var release = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        var root = release.RootElement;
        var tag = root.GetProperty("tag_name").GetString();
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("Unexpected App Installer release.");
        return [.. new[] { BundleName, DependenciesName }.Select(name =>
        {
            var asset = root.GetProperty("assets").EnumerateArray().Single(item => item.GetProperty("name").GetString() == name);
            var size = asset.GetProperty("size").GetInt64();
            var download = new Uri(asset.GetProperty("browser_download_url").GetString()!);
            if (asset.GetProperty("digest").GetString() is not { Length: 71 } digest || !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                size is <= 0 or > MaximumAsset ||
                download.AbsoluteUri != $"https://github.com/microsoft/winget-cli/releases/download/{tag}/{name}")
                throw new InvalidDataException("Unexpected App Installer asset.");
            return new Asset(name, download, size, Convert.FromHexString(digest.AsSpan(7)));
        })];
    }

    private async Task DownloadAsync(Asset asset, Action<int> received, CancellationToken token)
    {
        var uri = asset.Download;
        for (var hop = 0; hop < 4; hop++)
        {
            using var response = await (http ?? Client).GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } redirect)
            {
                uri = new(uri, redirect);
                if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                    uri.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw new InvalidDataException("Unexpected App Installer redirect.");
                continue;
            }
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using var output = new FileStream(Path.Combine(folder, asset.Name), FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 128 * 1024, useAsync: true);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[128 * 1024];
            long total = 0;
            while (await input.ReadAsync(buffer, token).ConfigureAwait(false) is var count && count > 0)
            {
                if ((total += count) > asset.Size) break;
                hash.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                received(count);
            }
            if (total != asset.Size || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), asset.Digest))
                throw new InvalidDataException("App Installer download does not match the published SHA-256.");
            return;
        }
        throw new InvalidDataException("App Installer download did not resolve to a file.");
    }

    [GeneratedRegex(@"\Ax64[\\/]Microsoft\.[A-Za-z0-9.]+_[0-9.]+_x64\.appx\z", RegexOptions.CultureInvariant)]
    private static partial Regex DependencyPattern();
}
