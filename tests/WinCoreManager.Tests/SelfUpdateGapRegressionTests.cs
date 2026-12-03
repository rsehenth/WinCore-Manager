using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Tests;

// Regression tests for the updater gaps confirmed during the P-256 lab homologation:
// F1 — a newer unsigned release must not hide the highest signed offer for pinned clients;
// F3 — the destructive swap phase must reserve space for every new or changed file, not only
//      the largest one;
// F4 — jobs abandoned before the pending marker (no backup evidence) must be pruned by a later
//      prepare, while pending transactions and backup evidence stay untouched.
public sealed class SelfUpdateGapRegressionTests
{
    private const string Repository = "example-test/wincore-fixture";
    private const long RepositoryId = 123;

    private static UpdateVersion ParseVersion(string version) =>
        UpdateVersion.TryParse(version, out var parsed) ? parsed : throw new ArgumentException(version);

    private static string RcRelease(string tag, bool withSignature, byte[]? signature = null) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            tag_name = tag, draft = false, prerelease = true, body = "Lab gap regression.", published_at = "2026-11-29T12:00:00Z",
            assets = withSignature
                ? new object[]
                {
                    new
                    {
                        name = $"WinCoreManager-{tag[1..]}-win-x64-portable.zip", state = "uploaded",
                        content_type = "application/zip", size = 3,
                        browser_download_url = $"https://github.com/{Repository}/releases/download/{tag}/WinCoreManager-{tag[1..]}-win-x64-portable.zip",
                        digest = "sha256:" + Convert.ToHexString(SHA256.HashData([10, 20, 30])),
                    },
                    new
                    {
                        name = $"WinCoreManager-{tag[1..]}-win-x64-portable.zip.sig", state = "uploaded",
                        content_type = "application/octet-stream", size = (signature ?? new byte[64]).Length,
                        browser_download_url = $"https://github.com/{Repository}/releases/download/{tag}/WinCoreManager-{tag[1..]}-win-x64-portable.zip.sig",
                    },
                }
                : new object[]
                {
                    new
                    {
                        name = $"WinCoreManager-{tag[1..]}-win-x64-portable.zip", state = "uploaded",
                        content_type = "application/zip", size = 3,
                        browser_download_url = $"https://github.com/{Repository}/releases/download/{tag}/WinCoreManager-{tag[1..]}-win-x64-portable.zip",
                        digest = "sha256:" + Convert.ToHexString(SHA256.HashData([10, 20, 30])),
                    },
                },
        });

    private static HttpClient FakeReleases(params string[] releases) => new(new LambdaHandler((request, _) =>
    {
        var response = request.RequestUri!.AbsolutePath switch
        {
            $"/repos/{Repository}" => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(
                    new { full_name = Repository, id = RepositoryId, @private = false })),
            },
            $"/repos/{Repository}/releases" => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[" + string.Join(",", releases) + "]"),
            },
            _ => throw new InvalidOperationException(request.RequestUri.AbsoluteUri),
        };
        return Task.FromResult(response);
    }));

    [Fact]
    public async Task A_newer_unsigned_release_does_not_hide_the_highest_signed_offer_for_pinned_clients()
    {
        var signed = RcRelease("v1.0.0-rc.9002", withSignature: true);
        var unsigned = RcRelease("v1.0.0-rc.9003", withSignature: false);
        using var client = FakeReleases(unsigned, signed);
        var pinned = new GitHubReleases(client, Repository, RepositoryId, TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(5), publisherKey: "pin");
        var result = await pinned.CheckAsync(ParseVersion("1.0.0-rc.9001"), CancellationToken.None);
        Assert.Equal(UpdateState.Available, result.State);
        Assert.Equal("1.0.0-rc.9002", result.Offer!.Version.ToString());
        Assert.True(result.Offer.HasSignature);
    }

    [Fact]
    public async Task Unpinned_clients_keep_the_newest_release_even_without_a_signature()
    {
        var signed = RcRelease("v1.0.0-rc.9002", withSignature: true);
        var unsigned = RcRelease("v1.0.0-rc.9003", withSignature: false);
        using var client = FakeReleases(unsigned, signed);
        var unpinned = new GitHubReleases(client, Repository, RepositoryId, TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(5));
        var result = await unpinned.CheckAsync(ParseVersion("1.0.0-rc.9001"), CancellationToken.None);
        Assert.Equal("1.0.0-rc.9003", result.Offer!.Version.ToString());
        Assert.False(result.Offer.HasSignature);
    }

    [Fact]
    public async Task A_signed_release_that_is_not_newer_than_installed_is_never_preferred_over_a_newer_unsigned_one()
    {
        var signedButOld = RcRelease("v1.0.0-rc.9001", withSignature: true);
        var unsigned = RcRelease("v1.0.0-rc.9003", withSignature: false);
        using var client = FakeReleases(unsigned, signedButOld);
        var pinned = new GitHubReleases(client, Repository, RepositoryId, TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(5), publisherKey: "pin");
        var result = await pinned.CheckAsync(ParseVersion("1.0.0-rc.9002"), CancellationToken.None);
        Assert.Equal("1.0.0-rc.9003", result.Offer!.Version.ToString());
    }

    [Fact]
    public void Swap_space_requirement_covers_every_new_or_changed_file_instead_of_only_the_largest()
    {
        using var temp = new TestTemp();
        var root = Path.Combine(temp.Path, "portable");
        var work = Path.Combine(root, PortablePackage.WorkDirectory, Guid.NewGuid().ToString("N"));
        var update = new PortableUpdateTransaction(root, work);
        WritePackage(root, "old");
        WritePackage(update.Staging, "new");

        var current = PortablePackage.ReadManifest(root);
        var incoming = PortablePackage.ReadManifest(update.Staging);
        long changedBytes = 0;
        foreach (var (name, digest) in incoming)
        {
            if (!current.TryGetValue(name, out var existing) || existing != digest)
            {
                changedBytes += new FileInfo(PortablePackage.PayloadPath(update.Staging, name)).Length;
            }
        }

        Assert.Equal(changedBytes, PortableUpdateTransaction.EstimateSwapBytes(current, incoming, update.Staging));
    }

    [Fact]
    public void Apply_reserves_the_full_swap_peak_before_writing_any_backup_or_marker()
    {
        using var temp = new TestTemp();
        var root = Path.Combine(temp.Path, "portable");
        var work = Path.Combine(root, PortablePackage.WorkDirectory, Guid.NewGuid().ToString("N"));
        var update = new PortableUpdateTransaction(root, work);
        WritePackage(root, "old");
        WritePackage(update.Staging, "new");

        long requested = 0;
        var current = PortablePackage.ReadManifest(root);
        var incoming = PortablePackage.ReadManifest(update.Staging);
        long oldBytes = current.Keys.Sum(name => new FileInfo(PortablePackage.PayloadPath(root, name)).Length);
        long changedBytes = 0;
        foreach (var (name, digest) in incoming)
        {
            if (!current.TryGetValue(name, out var existing) || existing != digest)
            {
                changedBytes += new FileInfo(PortablePackage.PayloadPath(update.Staging, name)).Length;
            }
        }

        update.Apply(requireSpace: bytes => requested = bytes);

        Assert.Equal(checked(oldBytes + changedBytes + 2 * 1024 * 1024), requested);
        Assert.True(requested > oldBytes + IncomingLargestFile(update.Staging) + 2 * 1024 * 1024,
            "the requirement must exceed the previous largest-file-only estimate for this fixture");
    }

    [Fact]
    public void PruneFinalized_removes_abandoned_pre_pending_jobs_without_touching_pending_or_backup_evidence()
    {
        using var temp = new TestTemp();
        var baseWork = Path.Combine(temp.Path, "portable", PortablePackage.WorkDirectory);
        var abandoned = Path.Combine(baseWork, Guid.NewGuid().ToString("N"));
        var pending = Path.Combine(baseWork, Guid.NewGuid().ToString("N"));
        var backupWithoutMarker = Path.Combine(baseWork, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(abandoned);
        Directory.CreateDirectory(Path.Combine(pending, "previous"));
        Directory.CreateDirectory(Path.Combine(pending, "incoming"));
        Directory.CreateDirectory(Path.Combine(backupWithoutMarker, "previous"));
        File.WriteAllBytes(Path.Combine(abandoned, "release.zip"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(abandoned, "release.zip.sig"), new byte[64]);
        File.WriteAllBytes(Path.Combine(abandoned, PortablePackage.Helper), [4, 5, 6]);
        File.WriteAllText(Path.Combine(pending, PortableUpdateTransaction.PendingFile), "");
        File.WriteAllText(Path.Combine(backupWithoutMarker, "previous", "keep.bin"), "backup evidence");

        PortableUpdateCoordinator.PruneFinalized(Path.Combine(temp.Path, "portable"));

        Assert.False(Directory.Exists(abandoned), "an abandoned pre-pending job must be pruned");
        Assert.True(Directory.Exists(pending), "a pending transaction is never pruned");
        Assert.True(Directory.Exists(backupWithoutMarker), "backup evidence without a marker is preserved");
    }

    [Fact]
    public void A_payload_swap_without_a_new_internal_signature_is_refused_by_the_extraction_checks()
    {
        // S3 layers: the external signature binds the exact ZIP bytes, the internal manifest
        // signature (pinned key) binds the manifest, and the manifest binds every payload hash.
        // A swap between the isolated verifier's signature check and its extraction can only
        // introduce bytes that the internal layers refuse — and the S3 fix (pinning the verified
        // handle, as the integrated helper does) removes the window entirely.
        using var temp = new TestTemp();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pin = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var packageDir = BuildSignedPackage(temp.Path, signer);
        var zipA = ZipDirectory(temp.Path, packageDir);
        var signatureA = signer.SignData(zipA, HashAlgorithmName.SHA256);

        // Swap: payload bytes change after signing while the internal manifest and its signature
        // stay as the authenticated package shipped them.
        var tampered = Directory.CreateDirectory(Path.Combine(temp.Path, "tampered-" + Guid.NewGuid().ToString("N"))).FullName;
        foreach (var file in Directory.EnumerateFiles(packageDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(packageDir, file);
            var destination = Path.Combine(tampered, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
        File.WriteAllText(Path.Combine(tampered, "WinCoreManager.dll"), "dll swapped after signing");
        var swapped = ZipDirectory(temp.Path, tampered);

        using (var input = new MemoryStream(swapped))
        using (var proof = new MemoryStream(signatureA))
        {
            Assert.ThrowsAny<UpdateException>(() => ReleaseTrust.Verify(input, proof, pin));
        }

        var swappedPath = Path.Combine(temp.Path, "swapped.zip");
        File.WriteAllBytes(swappedPath, swapped);
        var staging = Path.Combine(temp.Path, "staging-" + Guid.NewGuid().ToString("N"));
        Assert.ThrowsAny<UpdateException>(() => PortablePackage.Extract(swappedPath, staging, CancellationToken.None));
    }

    [Fact]
    public void A_read_only_handle_pins_the_verified_zip_against_writers_until_released()
    {
        using var temp = new TestTemp();
        var zip = Path.Combine(temp.Path, "WinCoreManager-pinned.zip");
        File.WriteAllBytes(zip, [1, 2, 3]);
        using (var pinned = File.OpenRead(zip))
        {
            Assert.ThrowsAny<IOException>(() =>
                File.Open(zip, FileMode.Open, FileAccess.Write, FileShare.None).Dispose());
        }
        using (File.Open(zip, FileMode.Open, FileAccess.Write, FileShare.None)) { }
    }

    private static string BuildSignedPackage(string scratch, ECDsa signer)
    {
        var parent = Directory.CreateDirectory(Path.Combine(scratch, "pkg-" + Guid.NewGuid().ToString("N"))).FullName;
        var package = Directory.CreateDirectory(Path.Combine(parent, "WinCoreManager")).FullName;
        File.WriteAllText(Path.Combine(package, PortablePackage.Executable), "app fixture");
        File.WriteAllText(Path.Combine(package, "WinCoreManager.dll"), "dll fixture");
        File.WriteAllText(Path.Combine(package, PortablePackage.Helper), "helper fixture");
        File.WriteAllText(Path.Combine(package, "settings.json"), "settings fixture");
        var rows = new[] { PortablePackage.Executable, "WinCoreManager.dll", PortablePackage.Helper }.Select(name =>
            $"{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(package, name))))}  {name}");
        File.WriteAllLines(Path.Combine(package, PortablePackage.Manifest), rows, new UTF8Encoding(false));
        var manifestSignature = signer.SignData(File.ReadAllBytes(Path.Combine(package, PortablePackage.Manifest)),
            HashAlgorithmName.SHA256);
        File.WriteAllBytes(Path.Combine(package, PortablePackage.ManifestSignature), manifestSignature);
        return package;
    }

    private static byte[] ZipDirectory(string scratch, string directory)
    {
        var zipPath = Path.Combine(scratch, $"zip-{Guid.NewGuid():N}.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                archive.CreateEntryFromFile(file, Path.GetRelativePath(directory, file).Replace('\\', '/'),
                    CompressionLevel.Optimal);
            }
        }
        var bytes = File.ReadAllBytes(zipPath);
        File.Delete(zipPath);
        return bytes;
    }

    private static long IncomingLargestFile(string staging) =>
        PortablePackage.ReadManifest(staging).Keys
            .Max(name => new FileInfo(PortablePackage.PayloadPath(staging, name)).Length);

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

    private sealed class TestTemp : IDisposable
    {
        public string Path { get; } = Directory.CreateDirectory(
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wincore-gap-" + Guid.NewGuid().ToString("N"))).FullName;

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class LambdaHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}
