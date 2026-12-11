using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

public sealed class Rc27ResidueIdentityTests : IDisposable
{
    private const string Product = "Orbital Edit";
    private const string Arp = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Orbital";
    private const string Run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private readonly ResidueTestEnvironment _paths = new("rc27-identity");
    private readonly FakeResidueRegistryReader _registry = new();

    [Fact]
    public async Task Commands_and_independent_references_survive_arp_removal_and_store_reopening()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_paths.ProgramFilesX86, Product)).FullName;
        var executable = CopyExecutable(directory, "Orbital Edit.exe");
        var uninstaller = CopyExecutable(directory, "Update.exe");
        var quietUninstaller = CopyExecutable(directory, "maintenance.exe");
        const string privateArgument = "fixture_secret_token";
        const string privateUnrelatedValue = "unrelated-fixture-value";
        const string appPaths = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\Orbital Edit.exe";
        _registry.Add(ResidueRegistryHive.CurrentUser, Run, new Dictionary<string, string> {
            ["Orbital"] = $"\"{executable}\" --token {privateArgument}",
            ["Other"] = privateUnrelatedValue,
        });
        _registry.Add(ResidueRegistryHive.LocalMachine, appPaths, new Dictionary<string,string> { [""] = $"\"{executable}\"" });
        _registry.Add(ResidueRegistryHive.LocalMachine, @"SYSTEM\Select", new Dictionary<string,object> { ["Current"] = 1 });
        _registry.Add(ResidueRegistryHive.LocalMachine, @"SYSTEM\ControlSet001\Services\Orbital",
            new Dictionary<string,string> { ["ImagePath"] = $"\"{executable}\" --service" });
        _registry.Add(ResidueRegistryHive.CurrentUser, @"SOFTWARE\Orbital Edit", new Dictionary<string,string>());
        _registry.UnreadableKeys.Add(@"SOFTWARE\Orbital Edit");
        var source = new TestTaskSource(executable);
        var program = new InstalledProgram
        {
            Name = Product, RegistryPath = Arp, UninstallString = $"\"{uninstaller}\" --uninstall {privateArgument}",
            QuietUninstallString = $"\"{quietUninstaller}\" --quiet", WinGetPackageIdentifier = "Fixture.Orbital",
        };
        var snapshotDir = Path.Combine(_paths.Root, "Snapshots");
        var store = new ResidueIdentitySnapshotStore(snapshotDir);
        var scanner = new PostUninstallResidues(_paths.Rules, _registry, new FakeQuarantineService(), _ => false,
            startupSources: [source], snapshotStore: store);

        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var id = Assert.IsType<Guid>(target.SavedSnapshotId);
        Assert.Null(target.Location);
        _registry.Remove(ResidueRegistryHive.CurrentUser, Run);
        _registry.Remove(ResidueRegistryHive.LocalMachine, appPaths);
        File.Delete(executable);
        var resumed = Assert.IsType<ResidueIdentitySnapshot>(new ResidueIdentitySnapshotStore(snapshotDir).Load(id));

        Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.Arp && item.Location == Arp);
        Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.UninstallCommand &&
            item.Kind == ResidueIdentityKind.Installer && item.Location == uninstaller);
        Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.QuietUninstallCommand && item.Location == quietUninstaller);
        Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.ExecutableMetadata &&
            item.Location == executable && item.FileIdentity.HasValue && item.Executable?.OriginalFileName is not null);
        Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.KnownDirectory &&
            item.Location == directory && item.DirectoryIdentity.HasValue);
        Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.Startup && item.ValueName == "Orbital" && item.Target == executable);
        Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.AppPaths && item.ValueName == "" && item.Is64BitView);
        if (Environment.Is64BitOperatingSystem)
            Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.AppPaths && !item.Is64BitView);
        Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.Tasks && item.Target == executable);
        Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.Services && item.Target == executable);
        Assert.Contains(resumed.Observations, item => item.Source == ResidueIdentitySource.WinGetRegistration && item.Location == "Fixture.Orbital");
        Assert.Contains(resumed.Limitations, item => item.Source == ResidueIdentitySource.Configuration);
        var json = JsonSerializer.Serialize(resumed);
        Assert.DoesNotContain(privateArgument, json);
        Assert.DoesNotContain(privateUnrelatedValue, json);
        Assert.Empty(scanner.Scan(target, [], default).Items);
    }

    [Fact]
    public async Task Short_identity_without_arp_is_captured_but_does_not_authorize_cleaning()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_paths.Roaming, "R-2")).FullName;
        var scanner = new PostUninstallResidues(_paths.Rules, _registry, null, _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([new InstalledProgram { Name = "R-2" }], default));
        Assert.Contains(target.IdentitySnapshot!.Observations, item => item.Location == directory && item.DirectoryIdentity.HasValue);
        Assert.Empty(scanner.Scan(target, [], default).Items);
    }

    [Theory]
    [InlineData(WindowsMsiInventory.Machine)]
    [InlineData(WindowsMsiInventory.ManagedUser)]
    [InlineData(WindowsMsiInventory.UnmanagedUser)]
    public async Task Snapshot_preserves_msi_scope_and_does_not_infer_winget(uint context)
    {
        var code = Guid.NewGuid();
        var program = new InstalledProgram { Name = Product, Kind = ProgramKind.Msi, MsiProductCode = code, MsiContext = context };
        var scanner = new PostUninstallResidues(_paths.Rules, _registry, null, _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var identity = Assert.IsType<ResidueIdentitySnapshot>(target.IdentitySnapshot);
        Assert.Equal(code, identity.ProductCode);
        Assert.Equal(context, identity.MsiContext);
        Assert.Equal(context == WindowsMsiInventory.Machine, identity.Machine);
        Assert.DoesNotContain(identity.Observations, item => item.Source == ResidueIdentitySource.WinGetRegistration);
    }

    [Fact]
    public async Task Snapshot_uses_official_msix_identity()
    {
        var program = new InstalledProgram
        {
            Name = Product, Kind = ProgramKind.StoreApp, OptionalPackageFullName = "Fixture.Orbital_1.2.3.0_x64__fixture",
            OptionalPackageFamily = "Fixture.Orbital_fixture",
        };
        var scanner = new PostUninstallResidues(_paths.Rules, _registry, null, _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var item = Assert.Single(target.IdentitySnapshot!.Observations);
        Assert.Equal(ResidueIdentitySource.Msix, item.Source);
        Assert.Equal(program.OptionalPackageFullName, item.Location);
        Assert.Equal(program.OptionalPackageFamily, item.Target);
    }

    [Fact]
    public void Store_rejects_wrong_account_expiration_tampering_or_future_schema()
    {
        var directory = Path.Combine(_paths.Root, "Snapshots");
        var clock = new TestClock();
        var account = WindowsSessionCapabilities.CurrentUserSid();
        var store = new ResidueIdentitySnapshotStore(directory, clock, () => account);
        var snapshot = new ResidueIdentitySnapshot(1, Guid.NewGuid(), clock.GetUtcNow(), account, Product, null,
            null, false, Guid.Empty, 0, [], []);
        Assert.True(store.Save(snapshot));
        var file = Path.Combine(directory, $"{snapshot.Id:N}.snapshot");
        var bytes = File.ReadAllBytes(file);
        Assert.DoesNotContain(Product, Encoding.UTF8.GetString(bytes));
        Assert.Null(new ResidueIdentitySnapshotStore(directory, clock, () => account + "-1").Load(snapshot.Id));
        Assert.Null(new ResidueIdentitySnapshotStore(directory, new TestClock(8), () => account).Load(snapshot.Id));

        var relocated = Guid.NewGuid();
        File.WriteAllBytes(Path.Combine(directory, $"{relocated:N}.snapshot"), bytes);
        Assert.Null(store.Load(relocated));
        File.WriteAllBytes(file, bytes[..(bytes.Length / 2)]);
        Assert.Null(store.Load(snapshot.Id));

        var future = snapshot with { Version = 2, Id = Guid.NewGuid() };
        var forged = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(future), future.Id.ToByteArray(), DataProtectionScope.CurrentUser);
        File.WriteAllBytes(Path.Combine(directory, $"{future.Id:N}.snapshot"), forged);
        Assert.Null(store.Load(future.Id));
    }

    [Fact]
    public async Task Cancellation_does_not_persist_a_new_snapshot()
    {
        var directory = Path.Combine(_paths.Root, "Snapshots");
        var scanner = new PostUninstallResidues(_paths.Rules, _registry, null, _ => false,
            snapshotStore: new ResidueIdentitySnapshotStore(directory));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scanner.CaptureAsync(
            [new InstalledProgram { Name = Product, RegistryPath = Arp }], cancellation.Token));
        Assert.False(Directory.Exists(directory));
    }

    private static string CopyExecutable(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), path);
        return path;
    }

    private sealed class TestTaskSource(string executable) : IStartupSource
    {
        public string Label => "fixture";

        public void Read(List<StartupEntry> entries, List<string> warnings, CancellationToken token) =>
            entries.Add(new("orbital", "Orbital", null, StartupSource.ScheduledTask, StartupStatus.Enabled, @"\Fixture\Orbital",
                executable, "--ignored", null));
    }

    private sealed class TestClock(int days = 0) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero).AddDays(days);
    }

    public void Dispose() => _paths.Dispose();
}
