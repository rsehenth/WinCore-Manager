using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WinCoreManager.Services.SelfUpdate;

internal enum UpdateState
{
    Idle, Checking, NotConfigured, RepositoryUnavailable, ReleaseUnavailable, Current, Available, LocalBuild, OperationActive,
    RateLimited, Network, Timeout, InvalidResponse, IncompatiblePackage, VerificationFailed,
    Downloading, Canceled, InsufficientSpace, CannotWrite, Ready, Failed, GitHubUnavailable,
    Verifying, TrustUnavailable, MissingProductionKey, UnsignedInstalledManifest, UnsignedReleasePackage,
    LegacySetupMigrationRequired, DifferentDesktopUser, DesktopSessionUnavailable, DesktopCannotWrite,
    HelperStartFailed, FilesInUse, Downloaded, PreferenceSaveFailed, Updated, PreviouslyRolledBack,
}

internal enum UpdateChannel { Stable, Prerelease }
internal sealed record UpdateRelease(UpdateVersion Version, string Notes, Uri Page, DateTimeOffset PublishedAt);
internal sealed record UpdateOffer(UpdateVersion Version, string Notes, Uri ReleasePage, Uri Download, long Size, string Digest,
    DateTimeOffset? PublishedAt = null, bool HasSignature = false,
    DistributionKind Distribution = DistributionKind.Portable);
internal sealed record UpdateCheck(UpdateState State, UpdateOffer? Offer = null, Uri? ReleasePage = null, UpdateRelease? Release = null,
    bool NoEligibleRelease = false);
internal readonly record struct UpdateTransfer(long Bytes, long Total, TimeSpan Elapsed)
{
    internal double Fraction => (double)Bytes / Total;
}

internal sealed partial class GitHubReleases(HttpClient http, string? repository, long? repositoryId, TimeSpan checkTimeout,
    TimeSpan downloadTimeout, bool officialBuild = true, string? publisherKey = null)
{
    internal static readonly string? OfficialRepository = "rsehenth/WinCore-Manager";
    internal static readonly long? OfficialRepositoryId = 1472964599;
    internal static bool OfficialIdentityConfigured => OfficialRepository is not null && OfficialRepositoryId is > 0;
    internal const long MaximumZipBytes = 512L * 1024 * 1024;
    private const int MaximumJsonBytes = 1024 * 1024;
    private const int ReleasesPerPage = 20;
    private const int MaximumReleasePages = 8;

    internal static GitHubReleases Create()
    {
        var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = Timeout.InfiniteTimeSpan,
            DefaultRequestHeaders =
            {
                UserAgent = { new ProductInfoHeaderValue("WinCoreManager", InstalledVersion.ToString()) },
                Accept = { new MediaTypeWithQualityHeaderValue("application/vnd.github+json") },
            },
        };
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return new GitHubReleases(client, OfficialRepository,
            OfficialRepositoryId, TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(10), IsPublishedBuild,
            ReleaseTrust.PublisherPublicKey);
    }

    internal static UpdateVersion InstalledVersion { get; } = UpdateVersion.FromAssembly(typeof(GitHubReleases).Assembly);
    internal static bool IsPublishedBuild { get; } = typeof(GitHubReleases).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Any(a => a.Key == "WinCoreBuildChannel" && a.Value == "Published");
    internal bool IsConfigured => repository is not null;

    internal static UpdateChannel DefaultChannel(UpdateVersion installed) =>
        installed.IsStable ? UpdateChannel.Stable : UpdateChannel.Prerelease;

    public Task<UpdateCheck> CheckAsync(UpdateVersion installed, CancellationToken cancellationToken) =>
        CheckAsync(installed, DefaultChannel(installed), cancellationToken);

    public async Task<UpdateCheck> CheckAsync(UpdateVersion installed, UpdateChannel channel, CancellationToken cancellationToken,
        TimeSpan? startupBudget = null, DistributionKind distribution = DistributionKind.Portable)
    {
        if (repository is null)
        {
            return new(UpdateState.NotConfigured);
        }

        if (!RepositoryPattern().IsMatch(repository) || repositoryId is not > 0)
        {
            return new(UpdateState.RepositoryUnavailable);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(startupBudget is { } budget && budget < checkTimeout ? budget : checkTimeout);
        var token = deadline.Token;
        try
        {
            var api = new Uri($"https://api.github.com/repos/{repository}/");
            using var identity = await http.GetAsync(api.AbsoluteUri.TrimEnd('/'), HttpCompletionOption.ResponseHeadersRead, token);
            if (identity.StatusCode == HttpStatusCode.NotFound)
            {
                return new(UpdateState.RepositoryUnavailable);
            }

            if (MapStatus(identity) is { } identityFailure)
            {
                return new(identityFailure);
            }

            using var repoJson = await ReadJsonAsync(identity.Content, token);
            if (!string.Equals(JsonString(repoJson.RootElement, "full_name"), repository, StringComparison.OrdinalIgnoreCase) ||
                !repoJson.RootElement.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number ||
                !id.TryGetInt64(out var actualId) || actualId != repositoryId ||
                !repoJson.RootElement.TryGetProperty("private", out var isPrivate) || isPrivate.ValueKind != JsonValueKind.False ||
                repoJson.RootElement.TryGetProperty("fork", out var fork) && fork.ValueKind != JsonValueKind.False)
            {
                return new(UpdateState.RepositoryUnavailable);
            }

            var releasesPage = new Uri($"https://github.com/{repository}/releases");
            var seenTags = new Dictionary<UpdateVersion, string>();
            UpdateCheck? bestCompatible = null;
            UpdateCheck? bestRejected = null;
            UpdateCheck? bestSigned = null;
            var invalidTag = false;
            for (var page = 1; ; page++)
            {
                var endpoint = new Uri(api, FormattableString.Invariant($"releases?per_page={ReleasesPerPage}&page={page}"));
                using var response = await http.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, token);
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return new(UpdateState.ReleaseUnavailable, ReleasePage: releasesPage);
                if (MapStatus(response) is { } releaseFailure)
                    return new(releaseFailure, ReleasePage: releasesPage);

                using var releases = await ReadJsonAsync(response.Content, token);
                if (releases.RootElement.ValueKind != JsonValueKind.Array || releases.RootElement.GetArrayLength() > ReleasesPerPage)
                    throw new JsonException();

                foreach (var release in releases.RootElement.EnumerateArray())
                {
                    if (ReadBoolean(release, "draft")) continue;
                    var prerelease = ReadBoolean(release, "prerelease");
                    var tag = JsonString(release, "tag_name");
                    if (!UpdateVersion.TryParse(tag, out var version))
                    {
                        invalidTag = true;
                        continue;
                    }
                    if (prerelease == version.IsStable || prerelease && channel != UpdateChannel.Prerelease) continue;
                    if (!release.TryGetProperty("published_at", out var timestamp) || timestamp.ValueKind != JsonValueKind.String ||
                        !timestamp.TryGetDateTimeOffset(out var published) || published <= DateTimeOffset.UnixEpoch)
                        throw new JsonException();

                    if (seenTags.TryGetValue(version, out var existingTag) && existingTag != tag)
                        throw new JsonException();
                    seenTags[version] = tag!;

                    var notes = JsonString(release, "body") ?? "";
                    var candidate = new UpdateRelease(version, notes.Length > 12_000 ? notes[..12_000] : notes,
                        new Uri($"{releasesPage}/tag/{Uri.EscapeDataString(tag!)}"), published);
                    var assetRoot = new Uri($"{releasesPage}/download/{Uri.EscapeDataString(tag!)}/");
                    var evaluated = InterpretAsset(release, candidate, assetRoot, distribution);
                    if (evaluated.State == UpdateState.Available)
                    {
                        if (version.CompareTo(bestCompatible?.Release?.Version) > 0) bestCompatible = evaluated;
                        if (evaluated.Offer is { HasSignature: true } &&
                            version.CompareTo(bestSigned?.Release?.Version) > 0) bestSigned = evaluated;
                    }
                    else if (version.CompareTo(bestRejected?.Release?.Version) > 0)
                    {
                        bestRejected = evaluated;
                    }
                }

                // Construct the next fixed API endpoint locally. Link may use GitHub's numeric repository route.
                if (!response.Headers.TryGetValues("Link", out var links) ||
                    !links.Any(link => link.Contains("; rel=\"next\"", StringComparison.Ordinal))) break;
                if (page >= MaximumReleasePages) throw new JsonException();
            }

            // F1: for a publisher-pinned installation, a newer release without a signature must
            // not hide the highest signed offer that could still be installed automatically.
            // The unsigned release keeps its manual download path when no signed offer exists.
            if (bestSigned is { Release: { } signed } && publisherKey is not null &&
                signed.Version.CompareTo(installed) > 0)
            {
                return bestSigned;
            }
            if (bestCompatible is { Release: { } compatible })
            {
                return compatible.Version.CompareTo(installed) <= 0
                    ? new(officialBuild ? UpdateState.Current : UpdateState.LocalBuild, ReleasePage: compatible.Page, Release: compatible)
                    : bestCompatible;
            }
            if (bestRejected is { Release: { } rejected })
            {
                return rejected.Version.CompareTo(installed) <= 0
                    ? new(officialBuild ? UpdateState.Current : UpdateState.LocalBuild, ReleasePage: rejected.Page, Release: rejected)
                    : bestRejected;
            }
            return new(invalidTag ? UpdateState.InvalidResponse : UpdateState.ReleaseUnavailable, ReleasePage: releasesPage,
                NoEligibleRelease: !invalidTag);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(UpdateState.Timeout);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new(UpdateState.InvalidResponse);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return new(UpdateState.Network);
        }
    }

    private static UpdateCheck InterpretAsset(JsonElement release, UpdateRelease latest, Uri assetRoot, DistributionKind distribution)
    {
        UpdateCheck Status(UpdateState state) => new(state, ReleasePage: latest.Page, Release: latest);
        var assetName = DistributionManifest.AssetName(latest.Version, distribution);
        var download = new Uri(assetRoot, assetName);
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return Status(UpdateState.InvalidResponse);

        var candidates = assets.EnumerateArray().Where(asset => JsonString(asset, "name") == assetName).ToArray();
        if (candidates.Length != 1 || !TryAsset(candidates[0], download, out var sizeBytes) || sizeBytes is <= 0 or > MaximumZipBytes ||
            !IsAssetContentType(JsonString(candidates[0], "content_type"), distribution))
            return Status(UpdateState.IncompatiblePackage);
        var digest = JsonString(candidates[0], "digest");
        if (digest is null || !DigestPattern().IsMatch(digest))
            return Status(UpdateState.VerificationFailed);

        bool HasAsset(string name, Func<long, bool> sizeMatches)
        {
            var matches = assets.EnumerateArray().Where(asset => JsonString(asset, "name") == name).ToArray();
            return matches.Length == 1 && TryAsset(matches[0], new Uri(assetRoot, name), out var size) && sizeMatches(size);
        }
        static bool SignatureSize(long size) => size == ReleaseTrust.SignatureSize;

        var hasSignature = HasAsset(assetName + ".sig", SignatureSize);
        if (distribution == DistributionKind.Installed)
        {
            var manifest = DistributionManifest.FileName(latest.Version);
            hasSignature = hasSignature && HasAsset(manifest, size => size is > 0 and <= DistributionManifest.MaxBytes) &&
                HasAsset(manifest + ".sig", SignatureSize);
        }
        return new(UpdateState.Available,
            new UpdateOffer(latest.Version, latest.Notes, latest.Page, download, sizeBytes, digest[7..], latest.PublishedAt, hasSignature, distribution),
            latest.Page, latest);
    }

    private static bool TryAsset(JsonElement entry, Uri download, out long sizeBytes)
    {
        sizeBytes = 0;
        return JsonString(entry, "state") == "uploaded" && JsonString(entry, "browser_download_url") == download.AbsoluteUri &&
            entry.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out sizeBytes);
    }

    private static bool IsAssetContentType(string? contentType, DistributionKind distribution) =>
        contentType == "application/octet-stream" || (distribution == DistributionKind.Installed
            ? contentType is "application/x-msdownload" or "application/vnd.microsoft.portable-executable" or "application/x-msdos-program"
            : contentType is "application/zip" or "application/x-zip-compressed");

    public async Task DownloadAsync(UpdateOffer offer, string path, IProgress<double>? progress, CancellationToken cancellationToken,
        IProgress<UpdateState>? phase = null, IProgress<UpdateTransfer>? transfer = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(downloadTimeout);
        var token = deadline.Token;
        var created = false;
        var verified = false;
        try
        {
            using var response = await OpenAssetAsync(offer.Download, token);
            var failure = MapStatus(response);
            if (failure is UpdateState.RateLimited or UpdateState.GitHubUnavailable)
                throw new UpdateException(failure.Value);
            if (response.StatusCode != HttpStatusCode.OK ||
                (response.Content.Headers.ContentLength is long length && length != offer.Size))
            {
                throw new UpdateException(UpdateState.VerificationFailed);
            }

            // The release parser validates the asset size even when the response omits Content-Length.
            transfer?.Report(new UpdateTransfer(0, offer.Size, TimeSpan.Zero));
            await using var input = await response.Content.ReadAsStreamAsync(token);
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true);
            created = true;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[128 * 1024];
            long total = 0;
            var started = Stopwatch.GetTimestamp();
            var lastReport = TimeSpan.Zero;
            int read;
            while ((read = await input.ReadAsync(buffer, token)) > 0)
            {
                total += read;
                if (total > offer.Size)
                {
                    throw new UpdateException(UpdateState.VerificationFailed);
                }

                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), token);
                var elapsed = Stopwatch.GetElapsedTime(started);
                if (total == read || total == offer.Size || elapsed - lastReport >= TimeSpan.FromMilliseconds(125))
                {
                    lastReport = elapsed;
                    var sample = new UpdateTransfer(total, offer.Size, elapsed);
                    progress?.Report(sample.Fraction);
                    transfer?.Report(sample);
                }
            }

            phase?.Report(UpdateState.Verifying);
            if (total != offer.Size || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(offer.Digest)))
            {
                throw new UpdateException(UpdateState.VerificationFailed);
            }

            await output.FlushAsync(token);
            token.ThrowIfCancellationRequested();
            verified = true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UpdateException(UpdateState.Timeout);
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateException(UpdateState.Network, ex);
        }
        catch (HttpIOException ex) when (ex.HttpRequestError == HttpRequestError.ResponseEnded)
        {
            throw new UpdateException(UpdateState.VerificationFailed, ex);
        }
        finally
        {
            if (created && !verified)
            {
                try { File.Delete(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    internal async Task DownloadSignatureAsync(UpdateOffer offer, string path, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(checkTimeout);
        try
        {
            using var response = await OpenAssetAsync(new Uri(offer.Download.AbsoluteUri + ".sig"), deadline.Token);
            if (response.StatusCode != HttpStatusCode.OK)
                throw new UpdateException(MapStatus(response) switch
                {
                    UpdateState.RateLimited => UpdateState.RateLimited,
                    UpdateState.GitHubUnavailable => UpdateState.GitHubUnavailable,
                    _ => UpdateState.VerificationFailed,
                });

            await using var input = await response.Content.ReadAsStreamAsync(deadline.Token);
            var bytes = new byte[ReleaseTrust.SignatureSize + 1];
            if (await input.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, deadline.Token) != ReleaseTrust.SignatureSize)
                throw new UpdateException(UpdateState.VerificationFailed);

            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await output.WriteAsync(bytes.AsMemory(0, ReleaseTrust.SignatureSize), deadline.Token);
            output.Flush(flushToDisk: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UpdateException(UpdateState.Timeout);
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateException(UpdateState.Network, ex);
        }
    }

    internal async Task<(byte[] Manifest, byte[] ManifestSignature, byte[] AssetSignature)>
        DownloadDistributionProofAsync(UpdateOffer offer, CancellationToken token)
    {
        var manifest = new Uri(offer.Download, DistributionManifest.FileName(offer.Version));
        var proof = await ReadProofAsync(manifest, DistributionManifest.MaxBytes, token).ConfigureAwait(false);
        var signature = await ReadProofAsync(new Uri(manifest.AbsoluteUri + ".sig"), ReleaseTrust.SignatureSize, token)
            .ConfigureAwait(false);
        var assetSignature = await ReadProofAsync(new Uri(offer.Download.AbsoluteUri + ".sig"), ReleaseTrust.SignatureSize, token)
            .ConfigureAwait(false);
        return (proof, signature, assetSignature);
    }

    private async Task<byte[]> ReadProofAsync(Uri url, int maximum, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(checkTimeout);
        try
        {
            using var response = await OpenAssetAsync(url, deadline.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
                throw new UpdateException(MapStatus(response) ?? UpdateState.VerificationFailed);
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            var bytes = new byte[maximum + 1];
            var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, deadline.Token).ConfigureAwait(false);
            if (count == 0 || count > maximum) throw new UpdateException(UpdateState.VerificationFailed);
            return bytes[..count];
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new UpdateException(UpdateState.Timeout);
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateException(UpdateState.Network, ex);
        }
    }

    private async Task<HttpResponseMessage> OpenAssetAsync(Uri uri, CancellationToken token)
    {
        for (var redirects = 0; redirects < 4; redirects++)
        {
            var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
            {
                return response;
            }

            var location = response.Headers.Location;
            response.Dispose();
            if (location is null || !location.IsAbsoluteUri || location.Scheme != Uri.UriSchemeHttps ||
                !location.IsDefaultPort || location.UserInfo.Length != 0 ||
                location.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
            {
                break;
            }

            uri = location;
        }

        throw new UpdateException(UpdateState.VerificationFailed);
    }

    private static UpdateState? MapStatus(HttpResponseMessage response) => response.StatusCode switch
    {
        HttpStatusCode.OK => null,
        HttpStatusCode.TooManyRequests => UpdateState.RateLimited,
        HttpStatusCode.Forbidden when response.Headers.RetryAfter is not null ||
            (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.Contains("0")) => UpdateState.RateLimited,
        HttpStatusCode.Forbidden => UpdateState.RepositoryUnavailable,
        >= HttpStatusCode.InternalServerError => UpdateState.GitHubUnavailable,
        _ => UpdateState.Network,
    };

    private static async Task<JsonDocument> ReadJsonAsync(HttpContent content, CancellationToken token)
    {
        if (content.Headers.ContentLength is > MaximumJsonBytes)
        {
            throw new JsonException();
        }

        await using var input = await content.ReadAsStreamAsync(token);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int count;
        while ((count = await input.ReadAsync(chunk, token)) != 0)
        {
            if (buffer.Length + count > MaximumJsonBytes)
            {
                throw new JsonException();
            }
            buffer.Write(chunk, 0, count);
        }

        buffer.Position = 0;
        return await JsonDocument.ParseAsync(buffer, cancellationToken: token);
    }

    private static string? JsonString(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool ReadBoolean(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean() : throw new JsonException();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RepositoryPattern();

    [GeneratedRegex(@"\Asha256:[0-9A-Fa-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex DigestPattern();
}

internal sealed class UpdateException(UpdateState state, Exception? inner = null) : Exception(state.ToString(), inner)
{
    public UpdateState State { get; } = state;
}
