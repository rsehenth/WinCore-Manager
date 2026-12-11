using System.Text.Json;
using WinCoreManager.Models;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;
using Xunit.Abstractions;

namespace WinCoreManager.Tests;

public sealed class Rc27RegistryInvestigationTests(ITestOutputHelper output)
{
    private const string Sid = "S-1-5-21-123-456-789-1001";
    private const string Current = @"SOFTWARE\Microsoft\Windows\CurrentVersion";
    private const string Classes = @"SOFTWARE\Classes";
    private const string Vmix = @"D:\Fixture\vMix\vMix64.exe";
    private const string Studio = @"SOFTWARE\StudioCoast";
    private const string Component = "{F669FAB7-89B0-4653-8142-417FAD196942}";
    private const string AppId = "{195C83E0-40CE-42BF-A5B5-A6817EA66BD6}";
    private const string TypeLib = "{55B186A6-1A58-41C3-8ACB-CC6454E71564}";

    [Fact]
    public async Task VMix_after_arp_disappears_adds_shared_value_without_promoting_vendor_or_leaking_data()
    {
        using var paths = new ResidueTestEnvironment("rc27-registry");
        using var legacy = new FakeResidueRegistryReader();
        legacy.Add(ResidueRegistryHive.LocalMachine, Studio, new Dictionary<string, string> { ["InstallPath"] = Vmix });
        var fixture = new RegistryFixture();
        fixture.Add(true, RegistryInvestigationView.Registry32, Studio,
            Text("InstallPath", Vmix), Text("Password", Vmix), Text("RecentFiles", @"C:\Users\Canary\private.pdf"),
            Text("Other", @"D:\Fixture\Other\Other.exe"), Text("Token", "canary"));
        fixture.Add(true, RegistryInvestigationView.Registry32, Studio + @"\Other Product", Text("Path", Vmix));
        fixture.Add(true, RegistryInvestigationView.Registry32, Studio + @"\vMix", Text("InstallLocation", @"D:\Fixture\vMix"));
        fixture.Add(true, RegistryInvestigationView.Registry64, Studio + @"\vMix", Text("InstallLocation", @"D:\Fixture\vMix"));
        fixture.Add(false, RegistryInvestigationView.Shared, @"SOFTWARE\vMixer", Text("Path", @"D:\Fixture\vMixer\wrong.exe"));
        fixture.Add(false, RegistryInvestigationView.Shared, Current + @"\App Paths\vMix64.exe", Text("", Vmix));
        fixture.Add(false, RegistryInvestigationView.Shared, Current + @"\Run", Text("vMix", Vmix + " --secret canary"),
            Text("Other", @"D:\Fixture\vMixer\vMix64.exe"), Text("Wrapper", "cmd.exe /c " + Vmix));

        var app = new InstalledProgram { Name = "vMix 28.0.0.42", Publisher = "StudioCoast" };
        var target = new PostUninstallTarget(app)
        {
            ReferenceExecutable = Vmix,
            IdentitySnapshot = Snapshot(app, new ResidueIdentityObservation(ResidueIdentitySource.Arp, ResidueIdentityKind.RegistryKey,
                $@"HKLM\{Current}\Uninstall\vMix"),
                new ResidueIdentityObservation(ResidueIdentitySource.InstallLocation, ResidueIdentityKind.Directory, @"D:\Fixture\vMix")
                    { DirectoryIdentity = new() }),
        };
        var scanner = new PostUninstallResidues(paths.Rules, legacy, null, _ => false, registryInvestigationReader: fixture);
        var other = new InstalledProgram { Name = "Other Product", Publisher = "StudioCoast", InstallLocation = @"D:\Fixture\Other" };
        var before = scanner.Scan(target, [other], default);
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(other), default);
        var after = Assert.IsType<ResidueRegistryInvestigation>(review.RegistryInvestigation);

        Assert.DoesNotContain(before.Items.Concat(before.NonEligibleItems), item => item.IsRegistry);
        Assert.DoesNotContain(review.Items, item => item.IsRegistry);
        Assert.All(review.NonEligibleItems.Where(item => item.IsRegistry), item => Assert.False(item.IsEligibleForCleanup));
        Assert.Equal(8, after.Findings.Count);
        Assert.Single(after.Findings, item => item.Path == Studio && item.ValueName == "InstallPath" && item.IsProtected);
        Assert.DoesNotContain(after.Findings, item => item.Path == Studio && item.ValueName is null);
        Assert.Equal(2, after.Findings.Count(item => item.Path == Studio + @"\vMix" && item.ValueName is null));
        Assert.Single(after.Findings, item => item.ValueName == "" && item.ValueType == "REG_SZ");
        Assert.DoesNotContain(fixture.RequestedValues, name => name is "Password" or "RecentFiles" or "Token");
        Assert.DoesNotContain("canary", JsonSerializer.Serialize(after.Findings), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(after.Findings, item => item.Path.Contains("Uninstall", StringComparison.OrdinalIgnoreCase));
        Report("vMix", after, before.NonEligibleItems.Count(item => item.IsRegistry));
    }

    [Fact]
    public void Streamlabs_electron_nsis_with_sparse_metadata_uses_verified_alias_and_target_paths()
    {
        var app = new InstalledProgram { Name = "Streamlabs Desktop", Kind = ProgramKind.Nsis };
        const string home = @"D:\Fixture\Streamlabs Desktop";
        var image = home + @"\slobs.exe";
        var snapshot = Snapshot(app,
            new(ResidueIdentitySource.UninstallCommand, ResidueIdentityKind.Installer, home + @"\Uninstall Streamlabs Desktop.exe"),
            new(ResidueIdentitySource.ExecutableMetadata, ResidueIdentityKind.Executable, image)
            {
                FileIdentity = new(), Executable = new("Streamlabs Desktop", "Streamlabs", "slobs.exe", "slobs", null),
            },
            new(ResidueIdentitySource.AppPaths, ResidueIdentityKind.RegistryValue, $@"HKCU\{Current}\App Paths\deleted.exe")
                { ValueName = "", Target = image });
        var fixture = new RegistryFixture();
        fixture.Add(false, RegistryInvestigationView.Shared, @"SOFTWARE\slobs", Text("InstallDir", home));
        fixture.Add(false, RegistryInvestigationView.Shared, Classes + @"\slobs-protocol\shell\open\command", Text("", $"\"{image}\" \"%1\""));
        fixture.Add(false, RegistryInvestigationView.Shared, Classes + @"\slobs-protocol", Text("URL Protocol", ""));
        fixture.Add(false, RegistryInvestigationView.Shared, Current + @"\RunOnce", Text("Preload", $"\"{image}\" --startup"),
            Text("Lookalike", @"D:\Fixture\Streamlabs Desktop Beta\slobs.exe"));
        fixture.Add(false, RegistryInvestigationView.Shared, Current + @"\Run", Text("Slobs", $"\"{image}\""));
        fixture.Add(false, RegistryInvestigationView.Shared, Current + @"\Explorer\StartupApproved\Run",
            new("Slobs", 3, []), new RegistryInvestigationValue("Other", 3, []));

        var result = Scan(fixture, new(app) { IdentitySnapshot = snapshot });
        Assert.Contains(result.Findings, item => item.Path == @"SOFTWARE\slobs" && item.Reasons.Contains(RegistryAssociationBasis.Alias));
        Assert.Contains(result.Findings, item => item.Path == Classes + @"\slobs-protocol" &&
            item.ValueName is null && item.IsProtected && item.Reasons.Contains(RegistryAssociationBasis.CrossReference));
        Assert.Contains(result.Findings, item => item.Path.EndsWith(@"slobs-protocol\shell\open\command") &&
            item.Reasons.Contains(RegistryAssociationBasis.Executable));
        Assert.Contains(result.Findings, item => item.ValueName == "Preload");
        Assert.Contains(result.Findings, item => item.ValueName == "Slobs" && item.ValueType == "REG_BINARY");
        Assert.DoesNotContain(result.Findings, item => item.Path.EndsWith("deleted.exe") || item.ValueName is "Other" or "Lookalike");
        Report("Streamlabs", result);
    }

    [Fact]
    public void Com_associations_and_views_preserve_physical_origin_and_sharing()
    {
        var app = new InstalledProgram { Name = "vMix" };
        const string dll = @"D:\Fixture\vMix\Plugin.dll";
        var snapshot = Snapshot(app, new ResidueIdentityObservation(ResidueIdentitySource.ExecutableMetadata, ResidueIdentityKind.Executable, dll)
            { FileIdentity = new() });
        var fixture = new RegistryFixture();
        var clsid = $@"{Classes}\CLSID\{Component}";
        fixture.Add(false, RegistryInvestigationView.Registry32, clsid, Text("AppID", AppId));
        fixture.Add(false, RegistryInvestigationView.Registry32, clsid + @"\InprocServer32", Text("", dll));
        fixture.Add(false, RegistryInvestigationView.Registry32, clsid + @"\ProgID", Text("", "Studio.Plugin"));
        fixture.Add(false, RegistryInvestigationView.Registry32, clsid + @"\TypeLib", Text("", TypeLib));
        fixture.Alias(false, RegistryInvestigationView.Registry64, RegistryInvestigationView.Registry32, clsid);
        fixture.Add(false, RegistryInvestigationView.Shared, $@"{Classes}\AppID\{AppId}");
        fixture.Add(false, RegistryInvestigationView.Shared, $@"{Classes}\TypeLib\{TypeLib}\1.0\0\win32", Text("", dll));
        fixture.Add(false, RegistryInvestigationView.Shared, $@"{Classes}\Studio.Plugin\CLSID", Text("", Component));
        fixture.Add(false, RegistryInvestigationView.Shared, $@"{Classes}\.fixture", Text("", "Studio.Plugin"));
        fixture.Add(false, RegistryInvestigationView.Shared, $@"{Classes}\.fixture\OpenWithProgids", new RegistryInvestigationValue("Studio.Plugin", 0, []));
        fixture.Add(false, RegistryInvestigationView.Shared, $@"{Classes}\*\shellex\ContextMenuHandlers\Plugin", Text("", Component));
        fixture.Add(true, RegistryInvestigationView.Shared, $@"{Classes}\.fixture", Text("", "Studio.Plugin"));
        fixture.Add(true, RegistryInvestigationView.Registry64, clsid + @"\InprocServer32", Text("", @"D:\Fixture\NotOurs\Plugin.dll"));

        var result = Scan(fixture, new(app) { IdentitySnapshot = snapshot });
        Assert.Single(result.Findings, item => item.Path == clsid + @"\InprocServer32" && item.ValueName == "" &&
            item.Reasons.Contains(RegistryAssociationBasis.Library));
        Assert.Contains(result.Findings, item => item.Path == Classes + @"\.fixture" && item.ValueName == "" &&
            item.PhysicalPath.Contains(Sid + "_Classes"));
        Assert.Contains(result.Findings, item => item.Path.Contains("ContextMenuHandlers") && item.IsProtected);
        Assert.Contains(result.Findings, item => item.Path.Contains(AppId) && item.IsProtected);
        Assert.Contains(result.Findings, item => item.Path.Contains(TypeLib) && item.ValueType == "REG_SZ");
        Assert.Contains(result.Findings, item => item.Path.EndsWith("OpenWithProgids") && item.ValueType == "REG_NONE");
        Assert.DoesNotContain(result.Findings, item => item.Scope.Machine);
        Report("COM", result);
    }

    [Fact]
    public void Msi_msix_services_and_tasks_are_exact_and_restricted()
    {
        var code = Guid.Parse("{ACE5943E-14B8-40F2-B103-F4754EF82193}");
        var app = new InstalledProgram { Name = "vMix", MsiProductCode = code, Kind = ProgramKind.Msi, MsiContext = WindowsMsiInventory.Machine,
            OptionalPackageFamily = "Fixture.Product_0123456789abc" };
        var pfn = app.OptionalPackageFamily!;
        var packed = MsiGuidPacker.ToPackedString(code);
        var fixture = new RegistryFixture();
        fixture.Add(true, RegistryInvestigationView.Shared, $@"{Classes}\Installer\Products\{packed}");
        fixture.Add(false, RegistryInvestigationView.Shared, $@"SOFTWARE\Microsoft\Installer\Products\{packed}");
        fixture.Add(true, RegistryInvestigationView.Registry32, $@"{Current}\Uninstall\{code:B}");
        fixture.Add(false, RegistryInvestigationView.Shared, $@"{Classes}\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Families\{pfn}");
        fixture.Add(true, RegistryInvestigationView.Shared, @"SYSTEM\Select", new RegistryInvestigationValue("Current", 4, [], 1));
        fixture.Add(true, RegistryInvestigationView.Shared, @"SYSTEM\ControlSet001\Services\Vmix", Text("ImagePath", Vmix));
        fixture.Add(true, RegistryInvestigationView.Registry64, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree\Fixture",
            Text("Id", Component));
        fixture.Add(true, RegistryInvestigationView.Registry64,
            $@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tasks\{Component}", Text("Path", @"\Fixture"));
        var snapshot = Snapshot(app, new ResidueIdentityObservation(ResidueIdentitySource.Tasks, ResidueIdentityKind.Task, @"\Fixture")
            { Target = Vmix });

        var result = Scan(fixture, new(app) { ReferenceExecutable = Vmix, IdentitySnapshot = snapshot });
        Assert.Equal(5, result.Findings.Count);
        Assert.All(result.Findings, item => Assert.Contains(RegistryAssociationBasis.Restricted, item.Reasons));
        Assert.Contains(result.Findings, item => item.Source == RegistryInvestigationSource.Services);
        Assert.Contains(result.Findings, item => item.Source == RegistryInvestigationSource.Tasks);
        Assert.DoesNotContain(result.Findings, item => !item.Scope.Machine && item.Source == RegistryInvestigationSource.Msi);
        Report("Identificadores", result);
    }

    [Fact]
    public void Source_faults_are_distinct_and_do_not_discard_prior_or_later_results()
    {
        var clock = new ManualClock();
        var fixture = new RegistryFixture();
        fixture.Add(false, RegistryInvestigationView.Shared, Current + @"\Run", Text("residue", Vmix));
        fixture.Add(false, RegistryInvestigationView.Shared, Current + @"\App Paths\vMix64.exe", Text("", Vmix));
        fixture.Handle = (scope, path) =>
        {
            if (scope.Machine && path == Studio) return RegistryInvestigationIssue.AccessDenied;
            if (scope.Machine && path == Current + @"\Run") return RegistryInvestigationIssue.Changed;
            if (scope.Machine && path == Current + @"\RunOnce") return RegistryInvestigationIssue.Redirected;
            if (path == Classes + @"\CLSID") clock.Advance();
            return null;
        };
        var result = new ResidueRegistryInvestigator(fixture, clock, TimeSpan.FromSeconds(1)).Scan(
            new(new InstalledProgram { Name = "vMix", Publisher = "StudioCoast" }) { ReferenceExecutable = Vmix }, [], null, null, default);
        var issues = result.Coverage.SelectMany(source => source.Issues).ToArray();
        Assert.Contains(RegistryInvestigationIssue.AccessDenied, issues);
        Assert.Contains(RegistryInvestigationIssue.Changed, issues);
        Assert.Contains(RegistryInvestigationIssue.Redirected, issues);
        Assert.Contains(RegistryInvestigationIssue.Timeout, issues);
        Assert.Contains(result.Findings, item => item.ValueName == "residue");
        Assert.Contains(result.Findings, item => item.Path.EndsWith("vMix64.exe"));
        Report("Falhas", result);
    }

    [Fact]
    public void Cancellation_retains_completed_findings_and_another_account_snapshot_is_unavailable()
    {
        var fixture = new RegistryFixture();
        var app = new InstalledProgram { Name = "vMix" };
        using var cancellation = new CancellationTokenSource();
        fixture.Add(false, RegistryInvestigationView.Shared, Current + @"\Run", Text("residue", Vmix));
        fixture.Handle = (scope, path) =>
        {
            if (scope.Machine && path == UninstallRoot) cancellation.Cancel();
            return null;
        };
        var snapshot = Snapshot(app, new ResidueIdentityObservation(ResidueIdentitySource.Arp, ResidueIdentityKind.RegistryKey,
            $@"HKCU\{UninstallRoot}\vMix")) with { OwnerSid = Sid + "-other" };
        var target = new PostUninstallTarget(app) { ReferenceExecutable = Vmix, IdentitySnapshot = snapshot };
        var result = new ResidueRegistryInvestigator(fixture).Scan(target, [], null, null, cancellation.Token);
        Assert.Single(result.Findings, item => item.ValueName == "residue" && item.SnapshotId is null);
        Assert.Contains(result.Coverage, item => item.Issues.Contains(RegistryInvestigationIssue.Canceled));
        Assert.Contains(result.Coverage, item => item.Source == RegistryInvestigationSource.Snapshot &&
            item.Issues.Contains(RegistryInvestigationIssue.Unavailable));
        Assert.All(fixture.AccountReads, account => Assert.Equal(Sid, account));
    }

    private static string UninstallRoot => Current + @"\Uninstall";
    private static ResidueRegistryInvestigation Scan(RegistryFixture fixture, PostUninstallTarget target) =>
        new ResidueRegistryInvestigator(fixture).Scan(target, [], null, null, default);
    private static RegistryInvestigationValue Text(string name, string text) => new(name, 1, [text]);
    private static ResidueIdentitySnapshot Snapshot(InstalledProgram app, params ResidueIdentityObservation[] observations) =>
        new(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(), DateTimeOffset.UtcNow, Sid, app.Name, app.Publisher, null,
            MachineUninstallPolicy.IsMachine(app), app.MsiProductCode, app.MsiContext, observations, []);

    private void Report(string label, ResidueRegistryInvestigation result, int? before = null) => output.WriteLine(JsonSerializer.Serialize(new
    {
        scenario = label,
        before,
        keys = result.Coverage.Sum(source => source.Keys),
        values = result.Coverage.Sum(source => source.Values),
        candidates = result.Findings.Count,
        candidateKeys = result.Findings.Count(item => item.ValueName is null),
        candidateValues = result.Findings.Count(item => item.ValueName is not null),
        ms = result.Duration.TotalMilliseconds,
        partialSources = result.Coverage.Where(source => source.Issues.Count != 0).Select(source => new
            { source = source.Source.ToString(), issues = source.Issues.Select(issue => issue.ToString()) }),
    }));

    private sealed class ManualClock : TimeProvider
    {
        private long _stamp;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _stamp;
        internal void Advance() => _stamp += 2000;
    }

    internal sealed class RegistryFixture(bool supplyFullCounts = false, string sid = Sid) : IRegistryInvestigationReader
    {
        private readonly Dictionary<(bool Machine, RegistryInvestigationView View, string Path), Node> _nodes = [];
        private sealed record Node(string Physical, Dictionary<string, RegistryInvestigationValue> Values, HashSet<string> Children);
        internal Func<RegistryInvestigationScope, string, RegistryInvestigationIssue?>? Handle { get; set; }
        internal List<string> RequestedValues { get; } = [];
        internal List<string?> AccountReads { get; } = [];
        internal Func<string, ServiceRunState>? ServiceState { get; set; }
        public ServiceRunState ReadServiceState(string name) => ServiceState?.Invoke(name) ?? ServiceRunState.Unavailable;
        public bool HasAlternateView => true;
        public string CurrentSid => sid;

        internal void Add(bool machine, RegistryInvestigationView view, string path, params RegistryInvestigationValue[] values)
        {
            var segments = path.Split('\\');
            for (var length = 1; length <= segments.Length; length++)
            {
                var current = string.Join("\\", segments.Take(length));
                var key = (machine, view, current.ToUpperInvariant());
                if (!_nodes.TryGetValue(key, out var node))
                {
                    var physical = machine ? $@"\REGISTRY\MACHINE\{current}" :
                        $@"\REGISTRY\USER\{sid}\{current}";
                    if (!machine && current.StartsWith(Classes + "\\", StringComparison.OrdinalIgnoreCase))
                        physical = $@"\REGISTRY\USER\{sid}_Classes\{current[(Classes.Length + 1)..]}";
                    if (view == RegistryInvestigationView.Registry32)
                        physical = physical.Replace("\\SOFTWARE\\", "\\SOFTWARE\\Wow6432Node\\", StringComparison.OrdinalIgnoreCase);
                    _nodes.Add(key, node = new(physical, new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase)));
                }
                if (length < segments.Length) node.Children.Add(segments[length]);
                else foreach (var value in values) node.Values.Add(value.Name, value);
            }
        }

        internal void Alias(bool machine, RegistryInvestigationView to, RegistryInvestigationView from, string root)
        {
            foreach (var entry in _nodes.Where(entry => entry.Key.Machine == machine && entry.Key.View == from &&
                (entry.Key.Path == root.ToUpperInvariant() || entry.Key.Path.StartsWith(root.ToUpperInvariant() + "\\") ||
                    root.ToUpperInvariant().StartsWith(entry.Key.Path + "\\"))).ToArray())
                _nodes.Add((machine, to, entry.Key.Path), entry.Value);
        }

        public RegistryInvestigationRead Read(RegistryInvestigationScope scope, string path, bool children,
            Func<string, bool>? readValue, Action checkpoint)
        {
            if (!scope.Machine) AccountReads.Add(scope.Sid);
            if (Handle?.Invoke(scope, path) is { } issue) return new(Issue: issue);
            checkpoint();
            if (!_nodes.TryGetValue((scope.Machine, scope.View, path.ToUpperInvariant()), out var node))
                return new(Issue: RegistryInvestigationIssue.Missing);
            var values = node.Values.Values.Where(value => readValue?.Invoke(value.Name) == true).ToArray();
            RequestedValues.AddRange(values.Select(value => value.Name));
            return new(node.Physical, 1234, children ? node.Children.ToArray() : [], values, ValuesExamined: values.Length,
                TotalValues: supplyFullCounts ? (uint)node.Values.Count : null);
        }
    }
}
