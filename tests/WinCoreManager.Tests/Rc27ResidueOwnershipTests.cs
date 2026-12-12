using System.Diagnostics;
using System.Text.Json;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using Xunit.Abstractions;

namespace WinCoreManager.Tests;

public sealed class Rc27ResidueOwnershipTests(ITestOutputHelper output) : IDisposable
{
    private const string Studio = @"SOFTWARE\StudioCoast";
    private const string Command = @"SOFTWARE\Classes\Applications\vMix64.exe\shell\Open\command";
    private readonly ResidueTestEnvironment _paths = new("rc27-ownership");
    private readonly FakeResidueRegistryReader _legacy = new();

    [Theory]
    [InlineData("machine")]
    [InlineData("programdata")]
    [InlineData("appdata")]
    [InlineData("custom")]
    public async Task Verified_installation_and_product_PE_allow_a_complete_directory(string scope)
    {
        var root = scope switch
        {
            "machine" => _paths.ProgramFilesX86,
            "programdata" => _paths.ProgramData,
            "appdata" => _paths.Local,
            _ => Folder(_paths.Root, "CustomInstall"),
        };
        var image = typeof(ResidueItem).Assembly.Location;
        var metadata = FileVersionInfo.GetVersionInfo(image);
        var programName = Assert.IsType<string>(metadata.ProductName);
        var install = Folder(root, programName);
        var executable = Write(install, "FixtureImage.exe", "registered product image");
        var library = Path.Combine(install, "FixtureLibrary.dll");
        File.Copy(image, library);
        var program = Program(programName, install, executable, metadata.CompanyName ?? "");
        var (scanner, target) = await Capture(program);
        var result = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

        Assert.All(new[] { install, executable, library }, path =>
        {
            var item = At(result, path);
            Assert.Equal(ResiduePolicyClass.Exclusive, item.Policy?.Classification);
            Assert.True(item.IsSelectable);
            Assert.False(item.IsEligibleForCleanup);
        });
        Report(scope, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stage07C_FreshInvestigationFeedsSelectiveTreeExecution(bool mixed)
    {
        var image = typeof(ResidueItem).Assembly.Location;
        var metadata = FileVersionInfo.GetVersionInfo(image);
        var name = Assert.IsType<string>(metadata.ProductName);
        var install = Folder(_paths.Local, name);
        var executable = Write(install, "FixtureImage.exe", "registered fixture image");
        var library = Path.Combine(Folder(install, "Bin"), "FixtureLibrary.dll");
        File.Copy(image, library);
        var canary = Path.Combine(install, "family.pdf");
        if (mixed) File.WriteAllText(canary, "keep");
        var program = new InstalledProgram
        {
            Name = name, InstallLocation = install, DisplayIconRegistration = executable,
            Publisher = metadata.CompanyName ?? "",
            RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Stage07C",
            RegistryKeyName = "Stage07C", DisplayVersion = "1.0",
        };
        var (scanner, target) = await Capture(program);
        var emptyInventory = new FakeProgramInventory();
        var scan = await scanner.ScanAsync(target, emptyInventory, default);
        var root = At(scan, install);
        Assert.Equal(!mixed, root.IsSelectable);
        var selected = mixed ? At(scan, library) : root;
        var journal = new SelectiveResidueJournal(Path.Combine(_paths.Root, "Stage07C"), null);
        var executor = new SelectiveResidueExecution(journal, _paths.Rules, new ResidueRegistryMutation(_paths.Rules),
            new FakeHistoryService(), (_, _) => true);

        PostUninstallReview? currentReview = null;
        var report = await executor.ExecuteAsync([new(target, selected, true)],
            async (candidate, token) => currentReview = await scanner.ScanAsync(candidate, emptyInventory, token),
            (_, _, _) => throw new InvalidOperationException(), _ => { }, default);
        var result = Assert.Single(report.Results);
        if (!report.IsFullSuccess)
        {
            output.WriteLine(JsonSerializer.Serialize(new
            {
                result.Outcome, currentReview?.Limitation,
                before = Candidates(scan), after = currentReview is null ? null : Candidates(currentReview),
            }));
        }
        Assert.True(report.IsFullSuccess, $"{result.Outcome}: {result.Message}");

        object Candidates(PostUninstallReview review) => new
        {
            sources = review.Investigation?.Coverage.Where(source => source.State != ResidueSourceState.Completed)
                .Select(source => new { source.Source, source.State, source.Probes }),
            items = review.Items.Concat(review.NonEligibleItems).Select(item => new
            {
                name = Path.GetFileName(item.Location), item.Policy?.Reason, item.Policy?.Revision,
                item.Investigation?.FileIdentity, item.Investigation?.DirectoryIdentity,
                item.Investigation?.Flags, item.Investigation?.EmptyDirectoryFingerprint,
            }),
        };
        Assert.False(File.Exists(library));
        Assert.Equal(mixed, Directory.Exists(install));
        if (mixed) Assert.Equal("keep", File.ReadAllText(canary));
        var restored = executor.Restore(Assert.Single(executor.GetReceipts()).Id, default);
        Assert.True(restored.Status == QuarantineRestoreStatus.Restored, restored.Message);
        Assert.Equal(File.ReadAllBytes(image), File.ReadAllBytes(library));
    }

    [Fact]
    public async Task PhysicalRegistryValuesAndCompleteLeavesAreSelectableWithoutPromotingVendorOrSystemKeys()
    {
        var install = Folder(_paths.ProgramFilesX86, "vMix");
        var binary = Write(install, "vMix64.exe");
        var config = Write(Folder(_paths.ProgramData, "vMix"), "preferences.json");
        var driver = Write(Folder(install, "drivers"), "active.sys");
        var driverDirectory = Folder(install, "drivers");
        var boundDriver = Write(driverDirectory, "bound.sys");
        var unknownDriver = Write(driverDirectory, "unknown.sys");
        var package = Write(driverDirectory, "package.inf");
        var unrelated = Write(install, "family.pdf");
        var shared = Write(install, "shared.dll");
        var app = Program("vMix", install, binary);
        var fixture = new Rc27RegistryInvestigationTests.RegistryFixture(true, WindowsSessionCapabilities.CurrentUserSid())
        {
            ServiceState = name => name == "FixtureDriver" ? ServiceRunState.Running : ServiceRunState.Unavailable,
        };
        fixture.Add(true, RegistryInvestigationView.Registry32, Studio, Text("InstallPath", binary), Text("Other", @"D:\Other\App.exe"));
        fixture.Add(true, RegistryInvestigationView.Registry32, Studio + @"\vMix", Text("InstallLocation", install));
        fixture.Add(true, RegistryInvestigationView.Registry64, Studio + @"\vMix", Text("InstallLocation", install));
        fixture.Add(false, RegistryInvestigationView.Shared, Studio + @"\vMix\Integration", Text("Executable", binary));
        fixture.Add(false, RegistryInvestigationView.Shared, Studio + @"\vMix\Hidden", Text("Executable", binary),
            Text("Password", "sensitive-fixture"));
        fixture.Add(true, RegistryInvestigationView.Shared, Command, Text("", $"\"{binary}\" \"%1\""));
        fixture.Add(false, RegistryInvestigationView.Shared, Command, Text("", binary));
        fixture.Add(true, RegistryInvestigationView.Shared, @"SYSTEM\Select", new RegistryInvestigationValue("Current", 4, [], 1));
        fixture.Add(true, RegistryInvestigationView.Shared, @"SYSTEM\ControlSet001\Services\FixtureDriver", Text("ImagePath", $"\"{driver}\""));
        fixture.Add(true, RegistryInvestigationView.Shared, @"SYSTEM\ControlSet001\Services\BoundDriver", Text("ImagePath", boundDriver));
        fixture.Add(true, RegistryInvestigationView.Shared, @"SYSTEM\ControlSet001\Services\BoundDriver\Enum",
            new RegistryInvestigationValue("Count", 4, [], 1));
        fixture.Add(true, RegistryInvestigationView.Shared, @"SYSTEM\ControlSet001\Services\SharedService\Parameters", Text("ServiceDll", shared));
        fixture.Handle = (scope, path) => scope.Machine && path == @"SOFTWARE\RegisteredApplications"
            ? RegistryInvestigationIssue.AccessDenied : null;
        var (scanner, target) = await Capture(app, fixture);
        var result = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

        var choices = result.Items.Where(item => item.IsRegistry).ToArray();
        Assert.All(choices, item => Assert.Equal(ResiduePolicyClass.Review, item.Policy?.Classification));
        var vendorValue = Assert.Single(choices, item => item.Location.EndsWith(Studio) && item.ValueName == "InstallPath");
        Assert.Equal(RegistryInvestigationView.Registry32, vendorValue.RegistryInvestigation!.Scope.View);
        Assert.DoesNotContain(result.Items.Concat(result.NonEligibleItems), item => item.Location.EndsWith(Studio) && item.ValueName is null);
        Assert.Equal(2, choices.Count(item => item.Location.EndsWith(Studio + @"\vMix") && item.ValueName is null));
        Assert.Contains(choices, item => item.Location.EndsWith(@"\Integration") && item.ValueName is null);
        Assert.Contains(choices, item => item.Location.EndsWith(@"\Hidden") && item.ValueName == "Executable");
        Assert.DoesNotContain(choices, item => item.Location.EndsWith(@"\Hidden") && item.ValueName is null);
        var defaults = choices.Where(item => item.Location.EndsWith(Command) && item.ValueName == "").ToArray();
        Assert.Equal(2, defaults.Length);
        Assert.All(defaults, item => Assert.Equal("REG_SZ", item.ValueType));
        Assert.Contains(defaults, item => item.RegistryInvestigation!.PhysicalPath.Contains("_Classes") &&
            item.RegistryInvestigation.Scope.Sid == WindowsSessionCapabilities.CurrentUserSid());
        Assert.False(ResidueOwnershipPolicy.Overlaps(defaults[0], defaults[1]));
        Assert.DoesNotContain("sensitive-fixture", JsonSerializer.Serialize(result.RegistryInvestigation!.Findings));
        Assert.True(result.RegistryInvestigation.Partial);
        output.WriteLine(string.Join("\n", result.RegistryInvestigation.Findings.Where(f => f.Source == RegistryInvestigationSource.Services)
            .Select(f => $"{f.Path} | {f.ReferencePath} | {string.Join(",", f.Reasons)}")));
        output.WriteLine(string.Join("\n", result.RegistryInvestigation.Coverage.Where(f => f.Source == RegistryInvestigationSource.Services)
            .Select(f => $"Services keys={f.Keys} values={f.Values} candidates={f.Candidates} issues={string.Join(",", f.Issues)}")));
        Assert.Contains(result.RegistryInvestigation.Findings, finding => finding.Source == RegistryInvestigationSource.Services &&
            finding.ReferencePath == driver);
        Assert.Equal(ResiduePolicyReason.DriverActive, At(result, driver).Policy?.Reason);
        Assert.Equal(ResiduePolicyReason.DriverDevice, At(result, boundDriver).Policy?.Reason);
        Assert.Equal(ResiduePolicyReason.DriverUnknown, At(result, unknownDriver).Policy?.Reason);
        Assert.False(At(result, package).IsSelectable);
        Assert.Equal(ResiduePolicyReason.ActiveReference, At(result, shared).Policy?.Reason);
        Assert.Equal(ResiduePolicyReason.Personal, At(result, unrelated).Policy?.Reason);
        Assert.True(File.Exists(unrelated));
        Assert.True(At(result, binary).IsSelectable);
        Assert.True(At(result, config).IsSelectable);
        Assert.DoesNotContain(result.Items, item => item.Location.Contains(@"\Services\"));
        Report("vMix Registry physical views", result);

        var installed = await scanner.ScanAsync(target, new FakeProgramInventory(app), default);
        Assert.Empty(installed.Items);
        Assert.All(installed.NonEligibleItems.Where(item => item.Location.EndsWith(Command)),
            item => Assert.Equal(ResiduePolicyReason.Installed, item.Policy?.Reason));
    }

    [Fact]
    public async Task CompetitorScopeAndSameProductVersionStayProtected()
    {
        var install = Folder(_paths.ProgramFilesX86, "vMix");
        var binary = Write(install, "vMix64.exe");
        var company = Folder(install, "Separate Product");
        var foreign = Write(company, "settings.xml");
        var neighbor = Write(Folder(_paths.ProgramData, "vMixer"), "settings.json");
        var product = Program("vMix", install, binary);
        var other = Program("Separate Product", company, "", "Other Vendor");
        var (scanner, target) = await Capture(product);
        var result = await scanner.ScanAsync(target, new FakeProgramInventory(other), default);
        Assert.True(At(result, binary).IsSelectable);
        Assert.DoesNotContain(result.Items, item => item.Location == company || item.Location == foreign || item.Location == neighbor);
        Assert.Equal(ResiduePolicyReason.OtherProduct, At(result, company).Policy?.Reason);
        Assert.True(File.Exists(foreign));
        Assert.True(File.Exists(neighbor));

        var update = Program("vMix 30.1.0.0", Folder(_paths.ProgramFilesX86, "vMix 30"), "");
        var upgraded = await scanner.ScanAsync(target, new FakeProgramInventory(update), default);
        Assert.Empty(upgraded.Items);
        Assert.Equal(ResiduePolicyReason.Installed, At(upgraded, binary).Policy?.Reason);
    }

    [Fact]
    public async Task SessionConsentRevokesAndInvalidatesOnConcurrentChangesOrExpiration()
    {
        var install = Folder(_paths.ProgramFilesX86, "vMix");
        var binary = Write(install, "vMix64.exe");
        var config = Write(install, "settings.json");
        var (scanner, target) = await Capture(Program("vMix", install, binary));
        var result = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
        var item = At(result, config);
        var consent = new ResidueConsentSession();
        Assert.False(consent.Authorizes(item, item));
        Assert.False(consent.Grant(item));
        Assert.True(consent.Grant(item, additionalConsent: true));

        var same = At(await scanner.ScanAsync(target, new FakeProgramInventory(), default), config);
        Assert.True(consent.Authorizes(item, same));
        Assert.Single(result.Intersect(await scanner.ScanAsync(target, new FakeProgramInventory(), default)).Items,
            candidate => candidate.Location == config);
        consent.Revoke(item);
        Assert.False(consent.Authorizes(item, same));
        Assert.True(consent.Grant(item, additionalConsent: true));
        File.AppendAllText(config, "changed concurrently");
        var changed = At(await scanner.ScanAsync(target, new FakeProgramInventory(), default), config);
        Assert.False(consent.Authorizes(item, changed));
        Assert.Equal(ResiduePolicyReason.Changed, At(result.Intersect(await scanner.ScanAsync(target,
            new FakeProgramInventory(), default)), config).Policy?.Reason);
        Assert.False(consent.Authorizes(item, At(result, binary)));
        Assert.False(consent.Authorizes(item, At(result, install)));

        var identity = target.IdentitySnapshot!;
        var expiredTarget = target with { IdentitySnapshot = identity with { CapturedAt = identity.CapturedAt.AddDays(-8) } };
        var expired = await scanner.ScanAsync(expiredTarget, new FakeProgramInventory(), default);
        Assert.Empty(expired.Items);
        Assert.Equal(ResiduePolicyReason.SnapshotUnavailable, At(expired, config).Policy?.Reason);
        Assert.False(consent.Grant(At(expired, config)));
        var lateConsent = new ResidueConsentSession(new FixedTime(item.Policy!.ExpiresAt));
        Assert.False(lateConsent.Grant(item, additionalConsent: true));
        Assert.False(lateConsent.Authorizes(item, item));
    }

    [Fact]
    public async Task BulkSelectionUsesClassAAndIndividualConsentDoesNotReachLegacyExecutor()
    {
        var install = Folder(_paths.ProgramFilesX86, "vMix");
        var binary = Write(install, "vMix64.exe");
        var config = Write(install, "settings.json");
        var (scanner, target) = await Capture(Program("vMix", install, binary));
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
        var analysis = new FakeResidueAnalysisService();
        var planner = new ResidueCleanupPlanner(analysis);
        var quarantine = new FakeQuarantineService();
        var executor = new ResidueCleanupExecutor(quarantine, _legacy, new FakeResidueRegistryWriter(), new FakeHistoryService());
        var vm = new ResidueScanViewModel(target.Program, [], analysis, planner, executor, quarantine);
        vm.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
        var file = vm.Rows.Single(row => row.Item.Location == binary);
        var data = vm.Rows.Single(row => row.Item.Location == config);
        var directory = vm.Rows.Single(row => row.Item.Location == install);
        Assert.All(vm.Rows, row => Assert.False(row.IsSelected));
        vm.SelectEligible(true);
        Assert.True(file.IsSelected);
        Assert.False(data.IsSelected);
        Assert.False(directory.IsSelected);
        data.IsSelected = true;
        Assert.False(data.IsSelected);
        vm.ConfirmAdditionalConsent = row => row == data || row == directory;
        data.IsSelected = true;
        Assert.True(data.Authorizes(data.Item));
        directory.IsSelected = true;
        Assert.True(directory.Authorizes(directory.Item));
        Assert.False(data.IsSelected);
        Assert.False(data.Authorizes(data.Item));
        Assert.False(file.IsSelected);
        file.IsSelected = true;
        Assert.False(directory.IsSelected);
        Assert.False(vm.CleanupSelectedCommand.CanExecute(null));
        Assert.Equal(0, vm.ExecutableSelectionCount);
        vm.ShowRegistryTab(true);
        Assert.True(file.IsSelected);
        Assert.Equal(1, vm.SelectedCount);
        Assert.Contains("1", vm.SelectionSummary);
        vm.ClearSelectionCommand.Execute(null);
        Assert.False(file.IsSelected);
        Assert.False(file.Authorizes(file.Item));
        Assert.Equal(0, vm.SelectedCount);

        var selected = new[] { file.Item, data.Item };
        var plan = await planner.BuildPlanAsync(target.Program, [], selected, default, _ => Task.FromResult(review));
        Assert.Empty(plan.Approved);
        Assert.Equal(2, plan.Blocked.Count);
        Assert.Equal(0, analysis.DetectCalls);
        var injectedPlan = new ResidueCleanupPlan { OperationId = Guid.NewGuid(), Program = target.Program, Approved = selected };
        var report = await executor.ExecuteAsync(injectedPlan);
        Assert.Equal(0, report.SuccessCount);
        Assert.All(report.Results, result => Assert.Equal(ResidueCleanupItemOutcome.SkippedInvalid, result.Outcome));
        Assert.Empty(quarantine.Entries);
        Assert.True(File.Exists(binary));
        Assert.True(File.Exists(config));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void MissingOrUnsafeLocationsAreNeverOpened()
    {
        var navigation = new WinCoreManager.Services.WindowsExternalNavigation();
        var missing = Path.Combine(_paths.ProgramFilesX86, Guid.NewGuid().ToString("N"));
        Assert.False(navigation.OpenFolder(missing));
        Assert.False(navigation.OpenFileLocation(missing));
        Assert.False(navigation.OpenFolder("cmd.exe /c start calc.exe"));
    }

    private async Task<(PostUninstallResidues Scanner, PostUninstallTarget Target)> Capture(InstalledProgram program,
        IRegistryInvestigationReader? registry = null)
    {
        var scanner = new PostUninstallResidues(_paths.Rules, _legacy, new FakeQuarantineService(), _ => false,
            registryInvestigationReader: registry);
        return (scanner, Assert.Single(await scanner.CaptureAsync([program], default)));
    }

    private static InstalledProgram Program(string name, string location, string image, string publisher = "StudioCoast") =>
        new()
        {
            Name = name, Publisher = publisher, InstallLocation = location, DisplayIconRegistration = image,
            RegistryPath = $@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{name}",
        };

    private static ResidueItem At(PostUninstallReview review, string path) =>
        Assert.Single(review.Items.Concat(review.NonEligibleItems), item => item.Location == path);

    private static string Folder(string parent, string name) => Directory.CreateDirectory(Path.Combine(parent, name)).FullName;

    private static string Write(string parent, string name, string text = "fixture")
    {
        var path = Path.Combine(parent, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static RegistryInvestigationValue Text(string name, string value) => new(name, 1, [value]);

    private void Report(string scenario, PostUninstallReview review) => output.WriteLine(JsonSerializer.Serialize(new
    {
        scenario,
        files = review.Items.Concat(review.NonEligibleItems).Where(item => !item.IsRegistry)
            .GroupBy(item => item.Policy?.Classification.ToString() ?? "Legacy").ToDictionary(group => group.Key, group => group.Count()),
        registry = review.Items.Concat(review.NonEligibleItems).Where(item => item.IsRegistry)
            .GroupBy(item => item.Policy?.Classification.ToString() ?? "Legacy").ToDictionary(group => group.Key, group => group.Count()),
        decisions = review.Items.Concat(review.NonEligibleItems).Select(item => new
        {
            item.Category, item.ValueName, item.ValueType, classification = item.Policy?.Classification.ToString(),
            reason = item.Policy?.Reason.ToString(), item.IsSelectable, item.IsEligibleForCleanup,
        }),
    }));

    public void Dispose()
    {
        _legacy.Dispose();
        _paths.Dispose();
    }
}
