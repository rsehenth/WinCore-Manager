using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.Tests;

public sealed class PortableRecoveryTests
{
    [Theory]
    [InlineData("before")]
    [InlineData("during")]
    [InlineData("after")]
    [InlineData("bad-exe")]
    [InlineData("bad-managed-app")]
    [InlineData("bad-installed-updater")]
    [InlineData("missing-exe")]
    [InlineData("missing-installed-manifest")]
    [InlineData("missing-installed-updater")]
    public void Restores_only_the_authenticated_previous_package(string interrupted)
    {
        using var fixture = new Fixture();
        fixture.Interrupt(interrupted);

        fixture.Recover();
        fixture.AssertRestored();
        if (interrupted == "bad-exe")
        {
            var original = Assert.Single(Directory.GetFiles(fixture.Work, "preserved-main-*.bin"));
            Assert.Equal("corrupt executable fixture", File.ReadAllText(original));
        }
    }

    [Fact]
    public void Transaction_files_beyond_the_classic_path_limit_are_applied_and_recovered()
    {
        using var fixture = new Fixture(Path.Combine(new string('a', 90), new string('b', 60)));
        Assert.True(Path.Combine(fixture.Transaction.Staging, PortablePackage.Manifest).Length > 260);

        fixture.Interrupt("after");
        fixture.Recover();

        fixture.AssertRestored();
    }

    [Theory]
    [InlineData("installed-manifest")]
    [InlineData("incoming-manifest")]
    [InlineData("previous-manifest-signature")]
    [InlineData("incoming-manifest-signature")]
    [InlineData("zip-signature")]
    [InlineData("backup-hash")]
    [InlineData("incoming-hash")]
    [InlineData("partial-backup")]
    [InlineData("unknown-installed")]
    [InlineData("missing-authorization")]
    [InlineData("corrupt-authorization")]
    [InlineData("different-transaction")]
    [InlineData("already-finalized")]
    public void Refuses_uncertain_evidence_before_modifying_any_installation_file(string invalid)
    {
        using var fixture = new Fixture();
        fixture.Interrupt("after");
        var path = invalid switch
        {
            "installed-manifest" => Path.Combine(fixture.Root, PortablePackage.Manifest),
            "incoming-manifest" => Path.Combine(fixture.Transaction.Staging, PortablePackage.Manifest),
            "previous-manifest-signature" => Path.Combine(fixture.Transaction.Backup, PortablePackage.ManifestSignature),
            "incoming-manifest-signature" => Path.Combine(fixture.Transaction.Staging, PortablePackage.ManifestSignature),
            "zip-signature" => Path.Combine(fixture.Work, "release.zip.sig"),
            "backup-hash" or "partial-backup" => Path.Combine(fixture.Transaction.Backup, "old-only.dll"),
            "incoming-hash" => Path.Combine(fixture.Transaction.Staging, "new-only.dll"),
            "unknown-installed" => Path.Combine(fixture.Root, "fixture.dll"),
            "already-finalized" => Path.Combine(fixture.Work, PortableUpdateTransaction.CompleteFile),
            _ => Path.Combine(fixture.Work, RecoveryAuthorization.FileName),
        };
        if (invalid is "partial-backup" or "missing-authorization") File.Delete(path);
        else if (invalid is "previous-manifest-signature" or "incoming-manifest-signature" or "zip-signature")
            File.WriteAllBytes(path, new byte[64]);
        else if (invalid == "already-finalized") File.WriteAllBytes(path, []);
        else if (invalid == "different-transaction")
        {
            using var other = new Fixture();
            other.Interrupt("after");
            File.Copy(Path.Combine(other.Work, RecoveryAuthorization.FileName), path, overwrite: true);
        }
        else File.WriteAllText(path, "invalid synthetic record");

        var before = fixture.LiveFiles();
        var error = Record.Exception(fixture.Recover);
        Assert.True(error is UpdateException or IOException or InvalidDataException, error?.ToString());
        Assert.Equal(before, fixture.LiveFiles());
        Assert.True(fixture.Transaction.Pending);
    }

    [Fact]
    public void Detects_a_locked_file_and_recovers_after_it_is_released()
    {
        using var fixture = new Fixture();
        fixture.Interrupt("after");
        var file = Path.Combine(fixture.Root, "fixture.dll");
        var before = fixture.LiveFiles();
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(fixture.Recover);
        Assert.True(fixture.Transaction.Pending);
        Assert.Equal(before, fixture.LiveFiles());

        fixture.Recover();
        fixture.AssertRestored();
    }

    [Fact]
    public void Insufficient_space_is_refused_before_the_first_mutation()
    {
        using var fixture = new Fixture();
        fixture.Interrupt("after");
        var before = fixture.LiveFiles();

        var error = Assert.Throws<UpdateException>(() => fixture.Transaction.RollbackAuthenticated(fixture.PublicKey,
            requireSpace: needed =>
            {
                var changed = Directory.GetFiles(fixture.Transaction.Backup).Select(backup =>
                {
                    var live = Path.Combine(fixture.Root, Path.GetFileName(backup));
                    return File.Exists(live) && File.ReadAllBytes(live).SequenceEqual(File.ReadAllBytes(backup))
                        ? 0 : new FileInfo(backup).Length;
                }).ToArray();
                Assert.True(changed.Count(size => size > 0) > 1);
                Assert.Equal(changed.Sum(), needed);
                throw new UpdateException(UpdateState.InsufficientSpace);
            }));

        Assert.Equal(UpdateState.InsufficientSpace, error.State);
        Assert.True(fixture.Transaction.Pending);
        Assert.Equal(before, fixture.LiveFiles());
        fixture.Recover();
        fixture.AssertRestored();
    }

    [Fact]
    public void Rollback_can_resume_after_a_failed_swap_with_the_original_files_retained()
    {
        using var fixture = new Fixture();
        fixture.Interrupt("after");
        FileStream? locked = null;
        try
        {
            Assert.ThrowsAny<IOException>(() => fixture.Transaction.RollbackAuthenticated(fixture.PublicKey,
                afterReplacement: () => locked ??= File.Open(Path.Combine(fixture.Root, "fixture.dll"),
                    FileMode.Open, FileAccess.Read, FileShare.Read)));
            Assert.True(fixture.Transaction.Pending);
            Assert.NotEmpty(Directory.GetFiles(fixture.Work, "preserved-incoming-*.bin"));
        }
        finally { locked?.Dispose(); }

        fixture.Recover();
        fixture.AssertRestored();
    }

    [Fact]
    public void Repeated_interruptions_preserve_the_journal_and_converge_on_one_rollback()
    {
        using var fixture = new Fixture();
        fixture.Interrupt("after");
        for (var stop = 0; stop < 3; stop++)
        {
            Assert.Throws<IOException>(() => fixture.Transaction.RollbackAuthenticated(fixture.PublicKey,
                afterReplacement: () => throw new IOException("Synthetic interruption after a durable replacement.")));
            Assert.True(fixture.Transaction.Pending);
        }

        fixture.Recover();
        var first = fixture.LiveFiles();
        fixture.Recover();
        fixture.Recover();
        Assert.Equal(first, fixture.LiveFiles());
        fixture.AssertRestored();
    }

    [Fact]
    public void SQLite_settings_and_user_files_are_preserved_byte_for_byte()
    {
        using var fixture = new Fixture();
        var settings = Path.Combine(fixture.Root, "settings.json");
        File.WriteAllText(settings, """{"Language":"en-US","Theme":"Light","PortableMode":true}""");
        var data = Directory.CreateDirectory(Path.Combine(fixture.Root, "Data")).FullName;
        var database = Path.Combine(data, "history.db");
        using var sqlite = new SqliteConnection($"Data Source={database};Pooling=False");
        sqlite.Open();
        using var command = sqlite.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE records(value TEXT); INSERT INTO records VALUES('fixture');";
        command.ExecuteNonQuery();
        var user = Path.Combine(fixture.Root, "user-notes.txt");
        File.WriteAllText(user, "keep this file");
        var files = new[] { settings, database, database + "-wal", database + "-shm", user };
        var before = files.Select(ReadShared).ToArray();

        fixture.Interrupt("bad-exe");
        fixture.Recover();

        Assert.Equal(before, files.Select(ReadShared).ToArray());
        command.CommandText = "SELECT value FROM records";
        Assert.Equal("fixture", command.ExecuteScalar());
    }

    // F2: the transaction stays pending until the confirmation callback writes the final marker.
    [Fact]
    public void Unconfirmed_interface_rolls_back_and_preserves_user_data()
    {
        using var fixture = new Fixture();
        var (files, before, sqlite) = fixture.CreateUserData();
        using (sqlite)
        {
            fixture.Transaction.Apply(publisherKey: fixture.PublicKey);
            Assert.Throws<UpdateException>(() => fixture.Transaction.FinishVerifiedUpdate(
                _ => throw new UpdateException(UpdateState.Failed), fixture.PublicKey));

            fixture.AssertRestored();
            Assert.Equal(before, files.Select(ReadShared).ToArray());
        }
    }

    [Fact]
    public void Readiness_that_never_commits_is_a_failure_and_rolls_back()
    {
        using var fixture = new Fixture();
        fixture.Transaction.Apply(publisherKey: fixture.PublicKey);

        Assert.Throws<UpdateException>(() => fixture.Transaction.FinishVerifiedUpdate(_ => { }, fixture.PublicKey));
        fixture.AssertRestored();
    }

    [Fact]
    public void Transaction_stays_pending_until_the_commit_callback_writes_the_final_marker()
    {
        using var fixture = new Fixture();
        fixture.Transaction.Apply(publisherKey: fixture.PublicKey);

        fixture.Transaction.FinishVerifiedUpdate(commit =>
        {
            Assert.True(fixture.Transaction.Pending);
            Assert.False(PortableUpdateTransaction.HasMarker(fixture.Work, PortableUpdateTransaction.CompleteFile));
            commit();
            Assert.False(fixture.Transaction.Pending);
        }, fixture.PublicKey);

        Assert.True(PortableUpdateTransaction.HasMarker(fixture.Work, PortableUpdateTransaction.CompleteFile));
        Assert.True(fixture.Transaction.InstalledManifestMatchesIncoming());
    }

    [Fact]
    public void Interruption_after_the_final_marker_keeps_the_confirmed_update()
    {
        using var fixture = new Fixture();
        fixture.Transaction.Apply(publisherKey: fixture.PublicKey);

        Assert.Throws<IOException>(() => fixture.Transaction.FinishVerifiedUpdate(commit =>
        {
            commit();
            throw new IOException("synthetic lost acknowledgement");
        }, fixture.PublicKey));

        Assert.True(PortableUpdateTransaction.HasMarker(fixture.Work, PortableUpdateTransaction.CompleteFile));
        Assert.False(PortableUpdateTransaction.HasMarker(fixture.Work, PortableUpdateTransaction.RolledBackFile));
        Assert.True(fixture.Transaction.InstalledManifestMatchesIncoming());
    }

    [Fact]
    public void Interruption_before_the_final_marker_leaves_a_recoverable_pending_transaction()
    {
        using var fixture = new Fixture();
        fixture.Transaction.Apply(publisherKey: fixture.PublicKey);
        using (File.Open(Path.Combine(fixture.Root, "fixture.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => fixture.Transaction.FinishVerifiedUpdate(
                _ => throw new UpdateException(UpdateState.Failed), fixture.PublicKey));
        }
        Assert.True(fixture.Transaction.Pending);
        Assert.False(PortableUpdateTransaction.HasMarker(fixture.Work, PortableUpdateTransaction.CompleteFile));

        fixture.Recover();
        fixture.AssertRestored();
    }

    // S4: the fixed recoverer is trusted only through a publisher-signed declaration checked by an already trusted verifier.
    [Fact]
    public void Legitimate_recoverer_survives_update_and_rollback_and_stays_verifiable()
    {
        using var fixture = new Fixture();
        fixture.WriteRecoverer();
        RecoveryDeclaration.VerifyInstalled(fixture.Root, fixture.PublicKey);
        var before = fixture.RecoveryFiles();

        fixture.Interrupt("after");
        RecoveryDeclaration.VerifyInstalled(fixture.Root, fixture.PublicKey);
        fixture.Recover();

        fixture.AssertRestored();
        RecoveryDeclaration.VerifyInstalled(fixture.Root, fixture.PublicKey);
        Assert.Equal(before, fixture.RecoveryFiles());
    }

    [Theory]
    [InlineData("flipped-byte")]
    [InlineData("replaced-signed-executable")]
    [InlineData("bad-signature")]
    [InlineData("missing-declaration")]
    [InlineData("missing-signature")]
    [InlineData("missing-executable")]
    [InlineData("other-publisher")]
    [InlineData("incompatible-contract")]
    [InlineData("extra-field")]
    public void Tampered_or_unproven_recoverer_is_refused(string tamper)
    {
        using var fixture = new Fixture();
        fixture.WriteRecoverer();
        var recovery = Path.Combine(fixture.Root, PortablePackage.RecoveryDirectory);
        var executable = Path.Combine(recovery, PortablePackage.RecoveryHelper);
        var declaration = Path.Combine(recovery, RecoveryDeclaration.FileName);
        switch (tamper)
        {
            case "flipped-byte":
                var bytes = File.ReadAllBytes(executable);
                bytes[^16] ^= 0x01;
                File.WriteAllBytes(executable, bytes);
                PortablePackage.VerifyExecutable(executable); // the PE structure alone still passes
                break;
            case "replaced-signed-executable": File.Copy(Environment.ProcessPath!, executable, overwrite: true); break;
            case "bad-signature": File.WriteAllBytes(declaration + ".sig", new byte[64]); break;
            case "missing-declaration": File.Delete(declaration); break;
            case "missing-signature": File.Delete(declaration + ".sig"); break;
            case "missing-executable": File.Delete(executable); break;
            case "other-publisher":
                using (var other = ECDsa.Create(ECCurve.NamedCurves.nistP256))
                    fixture.WriteRecoverer(other);
                break;
            case "incompatible-contract": fixture.WriteRecoverer(contract: RecoveryDeclaration.Contract + 1); break;
            case "extra-field": fixture.WriteRecoverer(suffix: "note=unreviewed\n"); break;
        }

        Assert.Throws<UpdateException>(() => RecoveryDeclaration.VerifyInstalled(fixture.Root, fixture.PublicKey));
        Assert.False(RecoveryDeclaration.IsTrusted(fixture.Root, fixture.PublicKey));
    }

    [Fact]
    public void Recoverer_proof_and_rollback_do_not_depend_on_the_main_executable()
    {
        using var fixture = new Fixture();
        fixture.WriteRecoverer();
        fixture.Interrupt("missing-exe");

        RecoveryDeclaration.VerifyInstalled(fixture.Root, fixture.PublicKey);
        fixture.Recover();
        fixture.AssertRestored();
    }

    [Fact]
    public void Physical_root_from_ancestral_junction_shares_the_same_nonblocking_lease()
    {
        using var fixture = new Fixture();
        var alias = fixture.CreateJunction("alias", fixture.RealParent);
        try
        {
            var throughAlias = PortableFileSystem.ResolveRoot(Path.Combine(alias, Path.GetFileName(fixture.Root)));
            Assert.Equal(fixture.Root, throughAlias, ignoreCase: true);
            using (var lease = PortableUpdateLease.TryAcquire(fixture.Root))
            {
                Assert.NotNull(lease);
                var contender = new Thread(() =>
                {
                    using var second = PortableUpdateLease.TryAcquire(throughAlias);
                    Assert.Null(second);
                });
                contender.Start();
                contender.Join();
            }
            fixture.Interrupt("after");
            new PortableUpdateTransaction(throughAlias, fixture.Work).RollbackAuthenticated(fixture.PublicKey);
            fixture.AssertRestored();
        }
        finally { Directory.Delete(alias); }
    }

    [Fact]
    public void Reparse_point_inside_package_is_refused_and_external_fixture_is_preserved()
    {
        using var fixture = new Fixture();
        fixture.Interrupt("after");
        var external = Directory.CreateDirectory(Path.Combine(fixture.Scratch, "outside")).FullName;
        var sentinel = Path.Combine(external, "empty.txt");
        File.WriteAllText(sentinel, "external disposable fixture");
        var packageFolder = Path.Combine(fixture.Root, "en-US");
        File.Delete(Path.Combine(packageFolder, "fixture.resources.dll"));
        Directory.Delete(packageFolder);
        var internalLink = fixture.CreateJunction(Path.Combine(fixture.Root, "en-US"), external);
        try
        {
            Assert.Throws<UpdateException>(fixture.Recover);
            Assert.Equal("external disposable fixture", File.ReadAllText(sentinel));
            Assert.True(fixture.Transaction.Pending);
        }
        finally { Directory.Delete(internalLink); }
    }

    private static byte[] ReadShared(string path)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var data = new MemoryStream();
        file.CopyTo(data);
        return data.ToArray();
    }

    [Fact]
    public void Directory_handle_denies_renaming_the_directory_until_it_is_released()
    {
        using var fixture = new Fixture();
        var directory = Directory.CreateDirectory(Path.Combine(fixture.Root, "locked-dir")).FullName;
        var moved = directory + "-moved";
        using (var paths = new PortableFileSystem())
        {
            paths.PinDirectory(directory);
            Assert.ThrowsAny<IOException>(() => Directory.Move(directory, moved));
        }
        Directory.Move(directory, moved);
        Assert.True(Directory.Exists(moved));
    }

    [Fact]
    public void Lease_is_exclusive_on_the_same_thread_and_uses_the_installation_directory()
    {
        using var fixture = new Fixture();
        using (var first = PortableUpdateLease.TryAcquire(fixture.Root))
        {
            Assert.NotNull(first);
            Assert.True(File.Exists(Path.Combine(fixture.Root, ".wincore-portable.lock")));
            using var second = PortableUpdateLease.TryAcquire(fixture.Root);
            Assert.Null(second);
        }
        using var recovery = PortableUpdateLease.TryAcquire(fixture.Root);
        Assert.NotNull(recovery);
    }

    [Fact]
    public void Lease_refuses_a_redirected_lock_without_touching_its_target()
    {
        using var fixture = new Fixture();
        var outside = Directory.CreateDirectory(Path.Combine(fixture.Scratch, "outside-lease")).FullName;
        var sentinel = Path.Combine(outside, "sentinel.txt");
        File.WriteAllText(sentinel, "keep outside the installation");
        var alias = fixture.CreateJunction(Path.Combine(fixture.Root, ".wincore-portable.lock"), outside);
        try
        {
            Assert.Throws<UpdateException>(() => PortableUpdateLease.TryAcquire(fixture.Root));
            Assert.Equal("keep outside the installation", File.ReadAllText(sentinel));
        }
        finally { Directory.Delete(alias); }
    }

    [Fact]
    public void Lease_preserves_nonempty_content_at_the_reserved_path()
    {
        using var fixture = new Fixture();
        var path = Path.Combine(fixture.Root, ".wincore-portable.lock");
        File.WriteAllText(path, "preserve unexpected content");

        Assert.Throws<UpdateException>(() => PortableUpdateLease.TryAcquire(fixture.Root));
        Assert.Equal("preserve unexpected content", File.ReadAllText(path));
    }

    [Fact]
    public async Task Public_update_preparation_refuses_a_direct_service_call_with_no_trusted_channel()
    {
        using var client = new HttpClient();
        var unconfigured = new GitHubReleases(client, null, null, TimeSpan.Zero, TimeSpan.Zero);
        var unused = new Uri("https://example.invalid/");
        var offer = new UpdateOffer(new UpdateVersion(1, 0, 0, ""), "", unused, unused, 0, "");
        var error = await Assert.ThrowsAsync<UpdateException>(() =>
            new PortableUpdateCoordinator(unconfigured).PrepareAsync(offer, new Progress<double>(), CancellationToken.None));
        Assert.Equal(UpdateState.NotConfigured, error.State);
        Assert.True(GitHubReleases.OfficialIdentityConfigured);
        Assert.Null(ReleaseTrust.PublisherPublicKey);
        var official = await Assert.ThrowsAsync<UpdateException>(() =>
            new PortableUpdateCoordinator(GitHubReleases.Create()).PrepareAsync(offer, new Progress<double>(), CancellationToken.None));
        Assert.Equal(error.State, official.State);
        await Assert.ThrowsAsync<UpdateException>(() => new PortableUpdateCoordinator(unconfigured)
            .LaunchAsync("unused", offer.Version, CancellationToken.None));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly string[] _previousNames =
            [PortablePackage.Executable, PortablePackage.Helper, "WinCoreManager.dll", "fixture.dll", "old-only.dll"];
        private readonly string[] _newNames =
            [PortablePackage.Executable, PortablePackage.Helper, "WinCoreManager.dll", "fixture.dll", "new-only.dll", "en-US/fixture.resources.dll"];
        private readonly Dictionary<string, string> _previousHashes;
        public string Scratch { get; } = Directory.CreateTempSubdirectory("wincore-recovery-").FullName;
        public string RealParent { get; }
        public string Root { get; }
        public string Work { get; }
        public PortableUpdateTransaction Transaction { get; }
        public string PublicKey => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());

        // Package files are built once per test process and never handed to the code under test. Each fixture copies
        // them and signs them with its own key inside its own transaction directory, as a freshly built fixture would.
        private static readonly Lazy<Fixture> Template = new(() =>
        {
            var template = new Fixture(null, "portable");
            AppDomain.CurrentDomain.ProcessExit += (_, _) => template.Dispose();
            return template;
        });

        public Fixture(string folder = "portable") : this(Template.Value, folder) { }

        private Fixture(Fixture? template, string folder)
        {
            RealParent = Path.Combine(Scratch, "real");
            Root = Path.Combine(RealParent, folder);
            Work = Path.Combine(Root, PortablePackage.WorkDirectory, Guid.NewGuid().ToString("N"));
            Transaction = new PortableUpdateTransaction(Root, Work);
            var zip = Path.Combine(Work, "release.zip");
            if (template is null)
            {
                Directory.CreateDirectory(Work);
                WritePackage(Root, _previousNames, incoming: false);
                WritePackage(Transaction.Staging, _newNames, incoming: true);
                ZipFile.CreateFromDirectory(Transaction.Staging, zip);
            }
            else
            {
                CopyTree(template.Root, Root);
                Directory.Move(Path.Combine(Root, PortablePackage.WorkDirectory, Path.GetFileName(template.Work)), Work);
                foreach (var manifest in new[] { Path.Combine(Root, PortablePackage.Manifest), Path.Combine(Transaction.Staging, PortablePackage.Manifest) })
                    Sign(manifest, manifest + ".sig");
            }
            _previousHashes = PortablePackage.ReadManifest(Root);
            Sign(zip, zip + ".sig");
        }

        private static void CopyTree(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            foreach (var directory in Directory.GetDirectories(source)) CopyTree(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }

        public void Interrupt(string point)
        {
            Transaction.Apply(publisherKey: PublicKey);
            if (point is "before" or "during")
            {
                foreach (var name in _previousNames.Append(PortablePackage.ManifestSignature).Append(PortablePackage.Manifest))
                {
                    if (point == "during" && name == PortablePackage.Executable) continue;
                    File.Copy(Path.Combine(Transaction.Backup, name), Path.Combine(Root, name), overwrite: true);
                }
                foreach (var name in _newNames.Except(_previousNames)) File.Delete(Path.Combine(Root, name));
            }
            if (point == "bad-exe") File.WriteAllText(Path.Combine(Root, PortablePackage.Executable), "corrupt executable fixture");
            if (point == "bad-managed-app") File.WriteAllText(Path.Combine(Root, "WinCoreManager.dll"), "corrupt assembly fixture");
            if (point == "bad-installed-updater") File.WriteAllText(Path.Combine(Root, PortablePackage.Helper), "corrupt updater fixture");
            if (point == "missing-exe") File.Delete(Path.Combine(Root, PortablePackage.Executable));
            if (point == "missing-installed-manifest") File.Delete(Path.Combine(Root, PortablePackage.Manifest));
            if (point == "missing-installed-updater") File.Delete(Path.Combine(Root, PortablePackage.Helper));
            Assert.True(Transaction.Pending);
        }

        public void Recover() => Transaction.RollbackAuthenticated(PublicKey);

        public void AssertRestored()
        {
            Assert.False(Transaction.Pending);
            Assert.True(File.Exists(Path.Combine(Work, PortableUpdateTransaction.RolledBackFile)));
            var installed = PortablePackage.ReadSignedManifest(Root, PublicKey);
            Assert.Equal(_previousHashes, installed.Files);
            PortablePackage.VerifyFiles(Root, installed.Files);
            Assert.False(File.Exists(Path.Combine(Root, "new-only.dll")));
            Assert.False(File.Exists(Path.Combine(Root, "en-US", "fixture.resources.dll")));
        }

        public string[] LiveFiles() => Directory.GetFiles(Root).Order(StringComparer.Ordinal)
            .Select(path => Path.GetFileName(path) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))
            .ToArray();

        public string CreateJunction(string relative, string target)
        {
            var path = Path.Combine(Scratch, relative);
            var cmd = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c mklink /J \"{path}\" \"{target}\"")
            {
                UseShellExecute = false, CreateNoWindow = true,
            };
            using var process = Process.Start(cmd)!;
            Assert.True(process.WaitForExit(10_000));
            Assert.Equal(0, process.ExitCode);
            return path;
        }

        private void WritePackage(string root, IEnumerable<string> names, bool incoming)
        {
            Directory.CreateDirectory(root);
            var lines = new List<string>();
            foreach (var name in names)
            {
                var file = Path.Combine(root, name);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if (name == "WinCoreManager.dll")
                    File.Copy(typeof(WinCore.SensorContracts.SensorProtocol).Assembly.Location, file); // tiny valid managed PE DLL (avoids 13 MB x 50 copies)
                else if (name is PortablePackage.Executable or PortablePackage.Helper)
                {
                    File.Copy(Path.ChangeExtension(typeof(App).Assembly.Location, ".exe"), file);
                    if (incoming && name == PortablePackage.Executable)
                    {
                        using var content = File.Open(file, FileMode.Append);
                        content.WriteByte(123);
                    }
                }
                else File.WriteAllText(file, incoming ? "new disposable payload" : "old disposable payload");
                lines.Add($"{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}  {name}");
            }
            var manifest = Path.Combine(root, PortablePackage.Manifest);
            File.WriteAllLines(manifest, lines);
            Sign(manifest, manifest + ".sig");
        }

        public void WriteRecoverer(ECDsa? signer = null, int contract = RecoveryDeclaration.Contract, string suffix = "")
        {
            signer ??= _key;
            var recovery = Directory.CreateDirectory(Path.Combine(Root, PortablePackage.RecoveryDirectory)).FullName;
            var executable = Path.Combine(recovery, PortablePackage.RecoveryHelper);
            File.Copy(Path.ChangeExtension(typeof(App).Assembly.Location, ".exe"), executable, overwrite: true);
            var key = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
            var text = RecoveryDeclaration.Expected(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(executable))), key, contract) + suffix;
            var declaration = Path.Combine(recovery, RecoveryDeclaration.FileName);
            File.WriteAllText(declaration, text);
            File.WriteAllBytes(declaration + ".sig", signer.SignData(File.ReadAllBytes(declaration), HashAlgorithmName.SHA256));
        }

        public string[] RecoveryFiles() => Directory.GetFiles(Path.Combine(Root, PortablePackage.RecoveryDirectory))
            .Order(StringComparer.Ordinal)
            .Select(path => Path.GetFileName(path) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))
            .ToArray();

        public (string[] Files, byte[][] Before, SqliteConnection Sqlite) CreateUserData()
        {
            var settings = Path.Combine(Root, "settings.json");
            File.WriteAllText(settings, """{"Language":"en-US","Theme":"Light","PortableMode":true}""");
            var database = Path.Combine(Directory.CreateDirectory(Path.Combine(Root, "Data")).FullName, "history.db");
            var sqlite = new SqliteConnection($"Data Source={database};Pooling=False");
            sqlite.Open();
            using var command = sqlite.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE records(value TEXT); INSERT INTO records VALUES('fixture');";
            command.ExecuteNonQuery();
            var files = new[] { settings, database, database + "-wal", database + "-shm" };
            return (files, files.Select(ReadShared).ToArray(), sqlite);
        }

        private void Sign(string file, string signature) =>
            File.WriteAllBytes(signature, _key.SignData(File.ReadAllBytes(file), HashAlgorithmName.SHA256));

        public void Dispose()
        {
            _key.Dispose();
            // SQLite and the portable transaction have released all of the fixture's handles.
            // The filesystem can briefly hold a sidecar while its deletion is being finalized.
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    Directory.Delete(Scratch, recursive: true);
                    break;
                }
                catch (IOException error) when (attempt < 3 && (error.HResult & 0xFFFF) is 32 or 33)
                {
                    Thread.Sleep(50);
                }
            }
        }
    }
}
