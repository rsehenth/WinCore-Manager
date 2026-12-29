using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Models.Network;
using WinCoreManager.Services;
using WinCoreManager.Services.FixMyPc;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Hardware;
using WinCoreManager.Services.HardwareDiagnosis;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;

namespace WinCoreManager.Tests;

/// <summary>Invented computers for FixMyPC. Everything that a real computer would keep private has SECRET in it. The visual harness compiles this file too.</summary>
internal static class FixMyPcScenarios
{
    internal const string Secret = "SECRET", Folder = @"C:\Users\SECRET-USER\";
    internal static readonly DateTimeOffset At = HardwareDiagnosisScenarios.At;
    private const long MiB = 1L << 20;

    internal static readonly IReadOnlyDictionary<string, Func<FixFacts>> All = new Dictionary<string, Func<FixFacts>>
    {
        ["healthy"] = () => Computer(),
        ["missing-information"] = () => Computer("missing-data") with
        {
            Updates = new(false, [], 0, At), Protections = [new("defender", ProtectionState.Unknown, Secret)], RestorePoint = new(RestoreQueryState.AccessDenied),
            Sources = Sources((FixSourceKind.Startup, ReadingState.TimedOut), (FixSourceKind.Privacy, ReadingState.Restricted)),
        },
        ["failing-disk"] = () => Computer("failing-disk") with
        {
            Hardware = Session("failing-disk", facts => facts with { Volumes = [new("C:", true, 500UL << 30, 200UL << 30, 1, [2])] }),
        },
        ["damaged-volume"] = () => Computer("devices-and-volumes") with { ScanDrives = ["C", "D", "E"], Cleanup = Cleanup((CleanupFiles.UserTemp, 4000 * MiB), (CleanupFiles.UserDumps, 90 * MiB)) },
        ["recurring-shutdowns"] = () => Computer("recurring-events"),
        ["leftover-files"] = () => Computer() with
        {
            Cleanup = Cleanup((CleanupFiles.UserTemp, 900 * MiB), ("WinCore.Chrome", 5000 * MiB), ("WinCore.WerLogs", 20 * MiB), (CleanupService.RecycleBin, 3000 * MiB)),
        },
        ["updates"] = () => Computer() with
        {
            Updates = new(true, [App("One", "1.0", "2.0"), App("Two", "3.1", "3.2"), App("Three", "Unknown", "4.0")], 1, At),
            UpdateHistory = [Update("SECRET-APP", HistoryStatus.Failure, 1), Update("SECRET-APP", HistoryStatus.Failure, 3), Update("SECRET-APP", HistoryStatus.Success, 9),
                Update("Fixed", HistoryStatus.Success, 1), Update("Fixed", HistoryStatus.Failure, 2), Update("Fixed", HistoryStatus.Failure, 4),
                Update("Old", HistoryStatus.Failure, 40), Update("Old", HistoryStatus.Failure, 41)],
        },
        ["startup"] = () => Computer() with
        {
            Startup = [Entry("heavy", impact: StartupImpactLevel.High), Entry("gone"), Entry("twin-a", file: "twin.exe"), Entry("twin-b", file: "twin.exe"),
                Entry("antivirus", impact: StartupImpactLevel.High) with { Protection = "Security" }, Entry("off", StartupStatus.Disabled, StartupImpactLevel.High)],
            MissingStartup = new HashSet<string> { Folder + "gone" },
        },
        ["busy-programs"] = () => Computer() with
        {
            Processes = [new(ProcessResource.Cpu, "SECRET-GAME.exe", 61.4, TimeSpan.FromSeconds(12)), new(ProcessResource.Memory, "SECRET-GAME.exe", 9e9, TimeSpan.FromSeconds(12))],
        },
        ["no-network"] = () => Computer() with { Adapters = [Adapter(OperationalStatus.Down)] },
        ["no-address"] = () => Computer() with { Adapters = [Adapter(address: "169.254.10.20")] },
        ["dns-failing"] = () => Computer() with
        {
            Connectivity = Network((DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Passed), (DiagnosticCheckKind.DnsResolution, DiagnosticCheckState.Failed)),
        },
        ["ping-blocked"] = () => Computer() with
        {
            Connectivity = Network((DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Failed), (DiagnosticCheckKind.DnsResolution, DiagnosticCheckState.Passed),
                (DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Passed)),
        },
        ["protections-off"] = () => Computer() with
        {
            Protections = [new("defender", ProtectionState.Disabled, Secret), new("firewall-public", ProtectionState.Disabled, ""), new("uac", ProtectionState.Disabled, ""),
                new("smartscreen", ProtectionState.Enabled, ""), new("memory-integrity", ProtectionState.Disabled, "")],
            Privacy = [.. PrivacyControls.Catalog.Select(control => new PrivacyControlReading(control, PrivacySignal.On))],
            FileExtensions = Extensions(shown: false), RestorePoint = new(RestoreQueryState.Disabled), Programs = (80, 2),
        },
        ["damaged-windows"] = () => Computer() with
        {
            Checks = new Dictionary<(string, string), MaintenanceDiagnostic>
            {
                [(FixActions.VerifyFiles, FixMyPcRules.Computer)] = new(MaintenanceFinding.SfcViolations), [(FixActions.ScanImage, FixMyPcRules.Computer)] = new(MaintenanceFinding.DismRepairable),
                [(FixActions.VerifyWmi, FixMyPcRules.Computer)] = new(MaintenanceFinding.WmiRepositoryInconsistent), [(FixActions.ScanVolume, "volume/C:")] = new(MaintenanceFinding.DiskOfflineRepair),
            },
        },
    };

    /// <summary>A computer without anything to recommend, seen by the complete profile.</summary>
    internal static FixFacts Computer(string hardware = "healthy") => new(new(FixProfile.Complete, true, true, true), At)
    {
        Hardware = Session(hardware), Cleanup = Cleanup((CleanupFiles.UserTemp, 60 * MiB)), Startup = [Entry("light")], Updates = new(true, [], 0, At),
        Adapters = [Adapter()], Connectivity = Network((DiagnosticCheckKind.Ipv4Connectivity, DiagnosticCheckState.Passed), (DiagnosticCheckKind.DnsResolution, DiagnosticCheckState.Passed),
            (DiagnosticCheckKind.HttpsConnectivity, DiagnosticCheckState.Passed)),
        Protections = [.. new[] { "defender", "firewall-public", "uac", "smartscreen", "memory-integrity" }.Select(id => new ProtectionReading(id, ProtectionState.Enabled, Secret))],
        FileExtensions = Extensions(shown: true), RestorePoint = new(RestoreQueryState.Found, At, Secret), Programs = (80, 0), ScanDrives = ["C"], Sources = Sources(),
    };

    internal static DiagnosticSession Session(string scenario, Func<HardwareFacts, HardwareFacts>? change = null)
    {
        var facts = HardwareDiagnosisScenarios.All[scenario]();
        if (change is not null) facts = change(facts);
        var (results, alerts) = HardwareDiagnosisService.Evaluate(facts);
        return new(Guid.NewGuid(), facts.Profile, DiagnosticOutcome.Completed, At, At, DiagnosticRules.Components(facts), results, alerts, facts.Sources, facts);
    }

    internal static StartupEntry Entry(string id, StartupStatus status = StartupStatus.Enabled, StartupImpactLevel impact = StartupImpactLevel.Low, string? file = null) =>
        new(Folder + id, "SECRET " + id, null, StartupSource.UserRun, status, Folder, Folder + (file ?? id + ".exe"), "", null, Fingerprint: id)
        { Impact = new(impact, impact == StartupImpactLevel.High ? 2400 : 40, 90 * MiB, 6) };

    internal static AdapterInfo Adapter(OperationalStatus status = OperationalStatus.Up, string address = "192.168.77.77") => new()
    {
        Id = "SECRET-ADAPTER", Name = Secret, Description = Secret, MacAddress = "SECRET-MAC", Kind = NetworkAdapterKind.Ethernet, OperationalStatus = status, InterfaceIndex = 7,
        Ipv4Addresses = [new(IPAddress.Parse(address), 24)], Gateways = [IPAddress.Parse("192.168.77.1")], DnsServerAddresses = [IPAddress.Parse("192.168.77.1")],
    };

    private static TweakReading Extensions(bool shown) => new(new(TweakSetting.FileExtensions), "", new(shown ? 1u : 0u), TweakService.ToggleChoices);
    private static WinGetPackage App(string name, string from, string to) => new() { Name = name, Id = "Vendor." + name, InstalledVersion = from, AvailableVersion = to, Source = "winget" };
    private static HistoryRecord Update(string app, HistoryStatus status, int days) => new() { Type = HistoryType.Update, Target = app, Status = status, Timestamp = At.AddDays(-days), Details = Folder };
    private static ConnectivityDiagnosticResult Network(params (DiagnosticCheckKind Kind, DiagnosticCheckState State)[] checks) => new()
    { AdapterId = "SECRET-ADAPTER", AdapterAddress = "192.168.77.77", Checks = [.. checks.Select(check => new DiagnosticCheck(check.Kind, check.State, "", "SECRET-TARGET"))] };

    private static CleanupSnapshot Cleanup(params (string Id, long Bytes)[] categories) => new(null, [.. categories.Select(item => new CleanupCategory(item.Id, CleanupCatalog.Definitions.FirstOrDefault(known => known.Id == item.Id) is { } known ? LocalizationService.Source(known.NameKey) : item.Id, "", item.Bytes, "", "", true, "", 40)
        { FileScan = item.Id == CleanupService.RecycleBin ? null : new(null!, [], [Folder + "file.tmp"], [], [], 40) })], false, "");

    private static IReadOnlyList<FixSource> Sources(params (FixSourceKind Kind, ReadingState State)[] broken) => [.. Enum.GetValues<FixSourceKind>().Select(kind =>
        new FixSource(kind, broken.Where(item => item.Kind == kind).Select(item => (ReadingState?)item.State).FirstOrDefault() ?? ReadingState.Available, TimeSpan.Zero))];
}

/// <summary>The real engine over the real services, with invented tools and a disposable folder. No command, setting or file of this computer is touched.</summary>
internal sealed class FixMyPcBench : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("WinCoreFixMyPcTest-");
    internal List<StartupEntry> StartupItems { get; }

    /// <param name="repairs">Lets the engine run the repairs that the application leaves to the Maintenance page, so that their path stays tested.</param>
    internal FixMyPcBench(string hardware = "healthy", bool repairs = false)
    {
        Hardware = (_, _, _) => Task.FromResult(FixMyPcScenarios.Session(hardware));
        foreach (var number in Enumerable.Range(1, 3)) Dump($"{number}.dmp");
        File.WriteAllText(Path.Combine(Files, "keep.txt"), "personal");
        StartupItems = [FixMyPcScenarios.Entry("heavy", impact: StartupImpactLevel.High), FixMyPcScenarios.Entry("light")];
        var maintenance = new MaintenanceService(History)
        {
            ExecutorOverride = (path, arguments, token) =>
            {
                var command = Path.GetFileNameWithoutExtension(path).ToLowerInvariant() + " " + arguments;
                Commands.Add(command);
                return Answer(command, token);
            },
        };
        var cleanup = new CleanupService(Windows, Windows, History) { DirectFiles = new CleanupFiles([new(CleanupFiles.UserDumps, Files, ".dmp", TimeSpan.Zero, true)]) };
        var tweaks = new TweakService(Windows, Windows, History, Windows);
        Engine = new(new()
        {
            Hardware = (profile, progress, token) => Hardware(profile, progress, token),
            Cleanup = (categories, budget, token) => Facts?.Cleanup is { } files ? Task.FromResult(files) : cleanup.ReadAsync(token, null, only: categories, budget: CleanupBudget ?? budget),
            Startup = _ => Task.FromResult(new StartupInventoryResult([.. Facts is { } facts ? facts.Startup ?? [] : StartupItems], [])),
            RepairsReleased = repairs, WinGet = WinGet, UpdateHistory = () => Task.FromResult(Facts?.UpdateHistory ?? []), Adapters = () => Facts?.Adapters ?? [FixMyPcScenarios.Adapter()],
            Connectivity = (_, _) => { ConnectivityRuns++; return Task.FromResult(Facts?.Connectivity ?? new ConnectivityDiagnosticResult()); },
            Protections = _ => Task.FromResult(Facts?.Protections ?? [new("uac", ProtectionState.Enabled, "")]),
            Privacy = _ => Task.FromResult(Facts?.Privacy ?? []),
            FolderOptions = token => Facts?.FileExtensions is { } shown ? Task.FromResult<IReadOnlyList<TweakReading>>([shown]) : tweaks.ReadFolderOptionsAsync(token),
            RestorePoint = _ => Task.FromResult(Facts?.RestorePoint ?? new RestorePointInfo(RestoreQueryState.Found, FixMyPcScenarios.At)), Processes = new Idle(),
            Programs = _ => Task.FromResult<IReadOnlyList<InstalledProgram>>([]), ScanDrives = () => ["C"],
        }, new(maintenance, cleanup, new Inventory(this), Startup = new(this), tweaks));
    }

    /// <summary>What the sources of the system read, instead of the computer of the bench.</summary>
    internal FixFacts? Facts { get; set; }
    internal TimeSpan? CleanupBudget { get; set; }
    internal string Files => _folder.CreateSubdirectory("CrashDumps").FullName;
    internal FixMyPcEngine Engine { get; }
    internal Records History { get; } = new();
    internal FakeWindows Windows { get; } = new();
    internal FakeWinGet WinGet { get; } = new();
    internal Changes Startup { get; }
    internal int ConnectivityRuns { get; private set; }
    internal List<string> Commands { get; } = [];
    internal Func<DiagnosticProfile, IProgress<DiagnosticProgress>?, CancellationToken, Task<DiagnosticSession>> Hardware { get; set; }
    /// <summary>What Windows would print. The default is a computer without problems.</summary>
    internal Func<string, CancellationToken, Task<ProcessRunResult>> Answer { get; set; } = (command, _) => Task.FromResult(Healthy(command));

    internal static ProcessRunResult Healthy(string command) => Says(command switch
    {
        "sfc /verifyonly" or "sfc /scannow" => "Windows Resource Protection did not find any integrity violations.",
        _ when command.StartsWith("dism", StringComparison.Ordinal) => "No component store corruption detected.",
        _ when command.StartsWith("chkdsk", StringComparison.Ordinal) => "Windows has scanned the file system and found no problems.\nNo further action is required.",
        _ when command.StartsWith("ipconfig", StringComparison.Ordinal) => "Successfully flushed the DNS Resolver Cache.",
        _ => "WMI repository is consistent",
    });

    internal static ProcessRunResult Says(string text, int code = 0) => new() { ExitCode = code, Output = [.. text.Split('\n')] };
    /// <summary>What the runner returns when the person answers no to Windows.</summary>
    internal static ProcessRunResult Refused => new() { Cancelled = true, StartFailed = true, StartErrorCode = 1223 };

    /// <summary>A sparse 60 MiB file, old enough to be offered.</summary>
    internal string Dump(string name)
    {
        var path = Path.Combine(Files, name);
        using (var file = File.Create(path)) file.SetLength(60L << 20);
        File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-8));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-8));
        return path;
    }

    public void Dispose() => _folder.Delete(recursive: true);

    internal sealed class Records : IHistoryService
    {
        internal List<HistoryRecord> Items { get; } = [];
        public Task AddAsync(HistoryRecord record) { Items.Add(record); return Task.CompletedTask; }
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) => Task.FromResult<IReadOnlyList<HistoryRecord>>(Items);
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) => Task.FromResult<IReadOnlyList<HistoryRecord>>(Items);
        public Task<int> ClearAsync() => throw new NotSupportedException();
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => throw new NotSupportedException();
    }

    /// <summary>File extensions start hidden. IgnoreWrite: Windows accepts the change and keeps the old value.</summary>
    internal sealed class FakeWindows : ICleanupPlatform, IWindowsTools, ITweakPlatform, ITweakJournal, IDisposable
    {
        private TweakJournalState _journal = new();
        internal Dictionary<TweakAddress, TweakValue> Values { get; } = [];
        internal int Writes { get; private set; }
        internal bool IgnoreWrite { get; set; }

        public WindowsVolume ReadWindowsVolume() => new(@"C:\", "volume-fixture", 1L << 40, 1L << 39);
        public IReadOnlyList<CleanupCategory> ReadCatalog() => [];
        public RecycleEstimate? QueryRecycleBin(string root) => new(0, 0);
        public WindowsActionResult EmptyRecycleBin(string root, nint owner) => throw new NotSupportedException();
        public bool IsAvailable(WindowsTool tool) => false;
        public WindowsActionResult Open(WindowsTool tool, string? driveRoot = null) => throw new NotSupportedException();
        public Guid ReadActivePlan() => Guid.Empty;
        public bool HasBattery() => false;
        public TweakReading Read(TweakAddress address) => new(address, "", Values.GetValueOrDefault(address) ?? new(0u), TweakService.ToggleChoices);
        public void Write(TweakAddress address, TweakValue before, TweakValue value) { Writes++; if (!IgnoreWrite) Values[address] = value; }
        public IDisposable Lock() => this;
        TweakJournalState ITweakJournal.Read() => _journal;
        public void Save(TweakJournalState state) => _journal = state;
        public void Dispose() { }
    }

    internal sealed class FakeWinGet : IWinGetService
    {
        internal bool Installed { get; set; } = true;
        internal int Detections { get; private set; }
        internal int Scans { get; private set; }
        public string? ExecutablePath => null;
        public WinGetAvailability? LastDetection => null;
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) { Detections++; return Task.FromResult(new WinGetAvailability { IsInstalled = Installed }); }
        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) { Scans++; return Task.FromResult(new WinGetScanResult()); }
        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Inventory(FixMyPcBench bench) : IStartupInventory
    {
        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(new StartupInventoryResult([.. bench.StartupItems], []));
    }

    internal sealed class Changes(FixMyPcBench bench) : IStartupChanges
    {
        internal List<(string Id, bool Enabled)> Done { get; } = [];
        internal StartupChangeStatus? Refusal { get; set; }
        internal Exception? Failure { get; set; }
        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token)
        {
            if (Failure is { } failure) return Task.FromException<StartupChangeResult>(failure);
            if (Refusal is { } refusal) return Task.FromResult(new StartupChangeResult(refusal, ""));
            var index = bench.StartupItems.FindIndex(entry => entry.Id == expected.Id);
            bench.StartupItems[index] = bench.StartupItems[index] with { Status = enabled ? StartupStatus.Enabled : StartupStatus.Disabled };
            Done.Add((expected.Id, enabled));
            return Task.FromResult(new StartupChangeResult(StartupChangeStatus.Applied, ""));
        }
    }

    private sealed class Idle : IProcessInventory
    {
        public ProcessFrame Read(CancellationToken token, bool includeWindows = true) => new(DateTimeOffset.Now, System.Diagnostics.Stopwatch.GetTimestamp(), [], true);
    }
}
