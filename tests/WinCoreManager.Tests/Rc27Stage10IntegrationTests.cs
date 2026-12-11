using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using Xunit.Abstractions;

namespace WinCoreManager.Tests;

public sealed class Rc27Stage10IntegrationTests(ITestOutputHelper output) : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("rc27-stage10");

    [Theory]
    [InlineData("Streamlabs", true)]
    [InlineData("vMix", false)]
    public Task NativeFixtureFlowsFromInventoryThroughHistoryAndExplicitDiscard(string family, bool electron) =>
        WpfTestThread.Run(async () =>
    {
        var name = family + " Lab " + Guid.NewGuid().ToString("N")[..8] + " Fixture";
        var settings = new FixtureSettings(Path.Combine(_env.Root, "Data"));
        var history = new HistoryService(settings);
        using var registry = new FakeResidueRegistryReader();
        var writer = new FakeResidueRegistryWriter();
        var quarantine = new ResidueQuarantineService(Path.Combine(settings.DataDirectory, "Quarantine"), registry, writer, _env.Rules);
        var backups = new ResidueBackupInventory(quarantine, settings, _env.Rules);
        var journal = new SelectiveResidueJournal(Path.Combine(settings.DataDirectory, "Quarantine", "Selective"), null);
        var mutation = new ResidueRegistryMutation(_env.Rules);
        var executor = new SelectiveResidueExecution(journal, _env.Rules, mutation, history, (_, _) => true);
        var install = Directory.CreateDirectory(Path.Combine(_env.Local, "Programs", name)).FullName;
        var marker = Path.Combine(install, "synthetic-registration");
        File.WriteAllText(marker, "installed");
        foreach (var path in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "WinGetFixture")))
            File.Copy(path, Path.Combine(install, Path.GetFileName(path)));
        var image = Path.Combine(install, "WinGetFixture.exe");
        var application = Path.Combine(install, family + ".exe");
        var canary = Path.Combine(install, "personal.pdf");
        File.WriteAllText(application, "application fixture");
        File.WriteAllText(canary, "personal fixture");
        var menu = Directory.CreateDirectory(Path.Combine(_env.Root, "Menu")).FullName;
        var link = Path.Combine(menu, name + ".lnk");
        Rc27FileInvestigationTests.CreateShortcut(link, application);

        var appData = Directory.CreateDirectory(Path.Combine(_env.Roaming, name + "-data")).FullName;
        var prefs = Path.Combine(appData, "Preferences");
        if (electron)
        {
            var resources = Directory.CreateDirectory(Path.Combine(install, "resources", "app")).FullName;
            File.WriteAllText(Path.Combine(resources, "package.json"),
                JsonSerializer.Serialize(new { name = Path.GetFileName(appData), productName = name }));
            File.WriteAllText(prefs, "{}");
        }

        var keyPath = @"SOFTWARE\" + name;
        using var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        using (var fixtureKey = hkcu.CreateSubKey(keyPath))
            fixtureKey.SetValue("InstallPath", application, RegistryValueKind.String);

        try
        {
            const string arp = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";
            var fields = new Dictionary<string, object>
            {
                ["DisplayName"] = name, ["DisplayVersion"] = "1.2.3", ["Publisher"] = "WinCore Lab",
                ["DisplayIcon"] = application, ["UninstallString"] = $"\"{image}\" uninstall-fixture remove",
                ["InstallLocation"] = install,
            };
            if (electron) fields["NSIS: Installer"] = "2.0";
            else fields["Inno Setup: App Path"] = install;
            using var view = new MarkerRegistration(marker, new FakeRegistryKey(name, arp + name, true, fields));
            var inventory = new RegistryProgramScanner(view, includeWindowsInstaller: false);
            var native = new ProcessUninstallExecutor(_ => File.Exists(marker), _ => throw new InvalidOperationException(),
                _ => File.Exists(marker));
            var planner = new UninstallPlanner();
            var batch = new UninstallBatchRunner(planner, native, history);
            var store = new ResidueIdentitySnapshotStore(Path.Combine(settings.DataDirectory, "Snapshots"));
            var registryReader = new FixtureRegistryReader(keyPath);
            var scanner = new PostUninstallResidues(_env.Rules, registry, quarantine, _ => File.Exists(marker),
                shortcutRoots: [new(menu, "Uninstaller.Residue.StartMenuSource")], snapshotStore: store,
                registryInvestigationReader: registryReader);

            var programs = await inventory.GetInstalledProgramsAsync();
            var program = Assert.Single(programs);
            Assert.Equal(name, program.Name);
            Assert.Equal(electron ? ProgramKind.Nsis : ProgramKind.InnoSetup, program.Kind);
            var clock = Stopwatch.StartNew();
            var target = Assert.Single(await scanner.CaptureAsync(programs, default));
            var captureMs = clock.Elapsed.TotalMilliseconds;
            var snapshot = Assert.IsType<ResidueIdentitySnapshot>(target.IdentitySnapshot);
            var savedSnapshot = Assert.IsType<ResidueIdentitySnapshot>(store.Load(snapshot.Id));
            Assert.Equal(WindowsSessionCapabilities.CurrentUserSid(), snapshot.OwnerSid);

            var plan = planner.CreatePlan(program, silentPreferred: false);
            Assert.Empty(await batch.CheckConsentPlansAsync([plan]));
            plan.ConsentGranted = true;
            var result = await batch.RunAsync(programs, null, null, default, reviewConfirmed: true, reservation: null,
                confirmedPlans: [plan], residueSnapshots: new Dictionary<InstalledProgram, Guid> { [program] = snapshot.Id });
            Assert.Equal(UninstallOutcome.Success, Assert.Single(result.Results).Outcome);
            Assert.False(File.Exists(marker));
            Assert.Empty(await inventory.GetInstalledProgramsAsync());

            clock.Restart();
            var review = await scanner.ScanAsync(target, inventory, default);
            var reviewMs = clock.Elapsed.TotalMilliseconds;
            Assert.True(review.AbsenceVerified, review.Limitation);
            Assert.Contains(review.Investigation!.Candidates, candidate => candidate.Path == link);
            Assert.Contains(review.NonEligibleItems, item => item.Location == canary);
            if (electron) Assert.Contains(review.Items, item => item.Location == prefs);

            clock.Restart();
            var fileInvestigation = Assert.IsType<ResidueFileInvestigation>(review.Investigation);
            var registryInvestigation = Assert.IsType<ResidueRegistryInvestigation>(review.RegistryInvestigation);
            var policy = new ResidueOwnershipPolicy(target, _env.Rules, fileInvestigation, snapshot.OwnerSid, true, false, DateTimeOffset.UtcNow);
            var classifications = policy.ClassifyFiles(registryInvestigation, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            var registryClassifications = registryInvestigation.Findings.Select(policy.ClassifyRegistry).ToArray();
            var classificationMs = clock.Elapsed.TotalMilliseconds;
            Assert.Equal(fileInvestigation.Candidates.Count, classifications.Count);
            Assert.Contains(registryClassifications, item => item.Classification == ResiduePolicyClass.Review);
            var key = Assert.Single(review.Items, item => item.Category == ResidueCategory.RegistryKey);
            Assert.Equal(ResiduePolicyClass.Review, key.Policy?.Classification);
            var app = Assert.Single(review.Items, item => item.Location == application);
            Assert.Equal(ResiduePolicyClass.Exclusive, app.Policy?.Classification);
            var consent = new ResidueConsentSession();
            Assert.False(consent.Grant(key));
            Assert.True(consent.Grant(key, additionalConsent: true));
            Assert.True(consent.Grant(app));

            var analysis = new FakeResidueAnalysisService();
            var vm = new ResidueScanViewModel(program, [], analysis, new(analysis), new(quarantine, registry, writer, history), quarantine)
            { SelectiveExecution = executor };
            vm.InitializePostUninstallReview(review, token => scanner.ScanAsync(target, inventory, token), null);
            vm.SelectEligible(true);
            // SelectEligible operates on the visible category and never grants individual consent.
            Assert.True(Assert.Single(vm.Rows, row => row.Item == app).IsSelected);
            Assert.False(Assert.Single(vm.Rows, row => row.Item == key).IsSelected);
            vm.ConfirmAdditionalConsent = row => row.Item == key;
            Assert.Single(vm.Rows, row => row.Item == key).IsSelected = true;
            Assert.Equal(2, new[] { app, key }.Count(item => vm.Rows.Any(row => row.Item == item && row.IsSelected)));

            var selected = new[] { key, app }.Select(item => new ReviewedResidueSelection(target, item, consent.Authorizes(item, item))).ToArray();
            clock.Restart();
            var validations = new List<PostUninstallReview?>();
            PostUninstallReview? lastValidation = null;
            var cleanup = await executor.ExecuteAsync(selected, async (item, token) =>
                lastValidation = await scanner.ScanAsync(item, inventory, token),
                (_, _, _) => throw new InvalidOperationException("Unexpected legacy mutation."),
                _ =>
                {
                    validations.Add(lastValidation);
                    lastValidation = null;
                }, default);
            var cleanupMs = clock.Elapsed.TotalMilliseconds;
            if (!cleanup.IsFullSuccess)
            {
                for (var i = 0; i < cleanup.Results.Count; i++)
                {
                    var itemResult = cleanup.Results[i];
                    var validated = validations.ElementAtOrDefault(i);
                    var comparable = validated?.Items.Concat(validated.NonEligibleItems)
                        .FirstOrDefault(item => item.Location == itemResult.Item.Location && item.ValueName == itemResult.Item.ValueName);
                    output.WriteLine(JsonSerializer.Serialize(new
                    {
                        itemResult.Item.Category, itemResult.Outcome, itemResult.Message, validated?.Limitation,
                        matchingRevision = comparable?.Policy?.Revision == itemResult.Item.Policy?.Revision,
                        actual = comparable?.Policy?.Reason,
                        before = itemResult.Item.Investigation?.FileIdentity, after = comparable?.Investigation?.FileIdentity,
                        coverage = validated?.Investigation?.Coverage.Where(source => source.State != ResidueSourceState.Completed)
                            .Select(source => new { source.Source, source.State, source.Probes }),
                    }));
                }
            }
            Assert.True(cleanup.IsFullSuccess, string.Join(" | ", cleanup.Results.Select(item => $"{item.Outcome} {item.Item.Category}: {item.Message}")));
            Assert.False(File.Exists(application));
            using (var absent = hkcu.OpenSubKey(keyPath)) Assert.Null(absent);
            Assert.True(File.Exists(link));
            Assert.Equal("personal fixture", File.ReadAllText(canary));
            if (electron) Assert.Equal("{}", File.ReadAllText(prefs));

            clock.Restart();
            var inventoryReport = backups.Enumerate();
            var backupInventoryMs = clock.Elapsed.TotalMilliseconds;
            Assert.Equal(2, inventoryReport.AvailableCount);
            var reopenedHistory = new HistoryService(settings);
            var records = await reopenedHistory.RecentAsync(10);
            Assert.Contains(records, entry => entry.Type == HistoryType.Uninstall && entry.ResidueSnapshotId == snapshot.Id);
            Assert.Contains(records, entry => entry.Type == HistoryType.ResidueCleanup && entry.Status == HistoryStatus.Success);
            var reopened = new SelectiveResidueExecution(journal, _env.Rules, mutation, reopenedHistory, (_, _) => true);

            clock.Restart();
            foreach (var receipt in reopened.GetReceipts())
            {
                var restored = await reopened.RestoreWithHistoryAsync(receipt.Id, program.Name, default);
                Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
            }
            var recoveryMs = clock.Elapsed.TotalMilliseconds;
            Assert.Equal("application fixture", File.ReadAllText(application));
            using (var recovered = hkcu.OpenSubKey(keyPath)!)
                Assert.Equal(application, recovered.GetValue("InstallPath"));
            var historical = await scanner.ReviewHistoricalUserAsync(savedSnapshot, inventory, default);
            if (electron)
            {
                Assert.NotNull(historical);
                Assert.True(historical.AbsenceVerified);
                Assert.Contains(historical.Items, item => item.Location == prefs);
            }
            else Assert.Null(historical); // The vMix fixture's executable has no corroborating product metadata.
            Assert.Null(await scanner.ReviewHistoricalUserAsync(snapshot with { OwnerSid = "S-1-5-18" }, inventory, default));

            var backupVm = new ResidueBackupViewModel(backups) { ConfirmDiscard = (_, _, _) => Task.FromResult(true) };
            await backupVm.LoadAsync();
            backupVm.SelectAllDiscardable = true;
            Assert.Equal(2, backupVm.SelectedCount);
            await backupVm.DiscardSelectedCommand.ExecuteAsync(null);
            Assert.Empty(backups.Enumerate().Entries);
            Assert.Equal("application fixture", File.ReadAllText(application));
            output.WriteLine(JsonSerializer.Serialize(new
            {
                family, captureMs, reviewMs, classificationMs, registryMs = registryInvestigation.Duration.TotalMilliseconds,
                cleanupAndQuarantineMs = cleanupMs, recoveryMs, backupInventoryMs,
                candidates = review.Items.Count + review.NonEligibleItems.Count,
                registryCandidates = review.RegistryInvestigation.Findings.Count,
            }));
        }
        finally { hkcu.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false); }
    });

    [Fact]
    public void KtmProbeReportsNativeProfileAndMachineHiveSeparately()
    {
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var userSoftware = user.OpenSubKey("SOFTWARE")!;
        using var machineSoftware = machine.OpenSubKey("SOFTWARE")!;
        var profileStatus = Rc27SelectiveExecutionTests.ProbeKtm(userSoftware.Handle, "");
        var machineStatus = Rc27SelectiveExecutionTests.ProbeKtm(machineSoftware.Handle, "");
        output.WriteLine($"HKCU SOFTWARE read-only KTM={profileStatus}; HKLM SOFTWARE read-only KTM={machineStatus}");
        Assert.True(profileStatus is 0 or 6801);
        Assert.True(machineStatus is 0 or 6801);
    }

    public void Dispose() => _env.Dispose();

    private sealed class MarkerRegistration(string marker, FakeRegistryKey key) : IUninstallRegistryView
    {
        public IReadOnlyList<IUninstallRegistryKey> GetUninstallKeys() => File.Exists(marker) ? [key] : [];
        public bool KeyExists(string hiveName, string subKeyPath, bool is64BitView) =>
            File.Exists(marker) && key.Is64BitView == is64BitView && key.FullName == $@"{hiveName}\{subKeyPath}";
        public void Dispose() { }
    }

    private sealed class FixtureRegistryReader(string keyPath) : IRegistryInvestigationReader
    {
        private readonly WindowsRegistryInvestigationReader _reader = new();
        public string? CurrentSid => _reader.CurrentSid;
        public bool HasAlternateView => false;

        public RegistryInvestigationRead Read(RegistryInvestigationScope scope, string path, bool children,
            Func<string, bool>? readValue, Action checkpoint) =>
            !scope.Machine && path.Equals(keyPath, StringComparison.OrdinalIgnoreCase)
                ? _reader.Read(scope, path, children, readValue, checkpoint)
                : new(Issue: RegistryInvestigationIssue.Missing);
    }

    private sealed class FixtureSettings(string directory) : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory { get; } = directory;
        public string HistoryDatabasePath => Path.Combine(DataDirectory, "history.db");
        public void Save() { }
    }
}
