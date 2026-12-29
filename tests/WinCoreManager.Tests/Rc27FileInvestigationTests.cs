using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using WinCoreManager.Models;
using WinCoreManager.Services.Uninstaller;
using Xunit.Abstractions;

namespace WinCoreManager.Tests;

public sealed class Rc27FileInvestigationTests(ITestOutputHelper output) : IDisposable
{
    private const string Key = "Uninstaller.Investigation.";
    private readonly ResidueTestEnvironment _paths = new("rc27-files");

    [Fact]
    public async Task VMixLike_DisplaysMixedContentAndSelectsOnlyIndividuallyProvenChildren()
    {
        var install = Folder(_paths.ProgramFilesX86, "vMix");
        var data = Folder(_paths.ProgramData, "vMix");
        var executable = FileAt(install, "vMix64.exe");
        var dll = FileAt(install, "vMixEngine.dll");
        var driver = FileAt(Folder(install, "drivers"), "video.sys");
        var configuration = FileAt(data, "settings.xml");
        var license = FileAt(data, "license.dat");
        var backup = FileAt(Folder(data, "settingbackups"), "settings.bak");
        var log = FileAt(data, "session.log");
        var unknown = FileAt(data, "unknown.bin");
        var personal = FileAt(Folder(_paths.Rules.UserProfile, "Documents"), "family.pdf");

        var scanner = Scanner();
        var program = Program("vMix 28.0.0.42", install, icon: executable);
        var snapshot = Assert.Single(await scanner.CaptureAsync([program], default));
        var before = Stopwatch.StartNew();
        var baseline = scanner.Scan(snapshot, [], default);
        before.Stop();
        var review = await scanner.ScanAsync(snapshot, new FakeProgramInventory(), default);
        var result = Assert.IsType<ResidueFileInvestigation>(review.Investigation);
        var map = result.Candidates.ToDictionary(item => item.Path);

        Assert.Equal(2, baseline.NonEligibleItems.Count);
        Assert.Equal(12, review.Items.Count + review.NonEligibleItems.Count);
        Assert.Contains(review.Items, item => item.Location == executable && item.Policy?.Classification == ResiduePolicyClass.Exclusive);
        Assert.All(new[] { configuration, license, log }, path => Assert.Contains(review.Items,
            item => item.Location == path && item.Policy?.Classification == ResiduePolicyClass.AppData));
        Assert.Contains(review.NonEligibleItems, item => item.Location == backup &&
            item.Policy?.Reason == ResiduePolicyReason.Personal);
        Assert.Contains(review.Items, item => item.Location == dll &&
            item.Policy is { Classification: ResiduePolicyClass.Inconclusive, RequiresAdditionalConsent: true });
        Assert.Contains(review.Items, item => item.Location == unknown &&
            item.Policy is { Classification: ResiduePolicyClass.Inconclusive, RequiresAdditionalConsent: true });
        Assert.Contains(review.NonEligibleItems, item => item.Location == driver &&
            item.Policy?.Reason == ResiduePolicyReason.DriverUnknown);
        Assert.Contains(review.NonEligibleItems, item => item.Location == install &&
            item.Policy?.Reason == ResiduePolicyReason.Mixed);
        Assert.All(review.Items, item => Assert.False(item.IsEligibleForCleanup));
        PolicyMetrics("vMix", review, previouslyBlocked: 12);
        Assert.Equal(12, map.Count);
        Assert.Equal(executable, map[install].Children.Single(path => path == executable));
        Assert.Equal(install, map[dll].Parent);
        Assert.True(map[install].Flags.HasFlag(ResidueInspectionFlags.Mixed));
        Assert.True(map[data].Flags.HasFlag(ResidueInspectionFlags.Mixed));
        Assert.True(map[license].Flags.HasFlag(ResidueInspectionFlags.Sensitive));
        Assert.Equal(ResidueContentKind.Driver, map[driver].Content);
        Assert.Equal(ResidueContentKind.Configuration, map[configuration].Content);
        Assert.Equal(ResidueContentKind.Backup, map[backup].Content);
        Assert.Equal(ResidueContentKind.Log, map[log].Content);
        Assert.Equal(ResidueContentKind.Unknown, map[unknown].Content);
        Assert.Equal(8 * 9L, review.Items.Concat(review.NonEligibleItems).Sum(item => item.SizeBytes));
        Assert.DoesNotContain(personal, map.Keys);
        Assert.True(File.Exists(personal));
        Assert.All(review.NonEligibleItems, item => Assert.False(item.IsEligibleForCleanup));
        Assert.Contains(map[install].Associations, evidence => evidence.Basis == ResidueDiscoveryBasis.HistoricalIdentity);
        Metrics("vMix-fixture", before.Elapsed, baseline, result);
    }

    [Fact]
    public async Task StreamlabsLike_CommandRecoversAliasAndElectronManifestFindsDataDirectories()
    {
        var install = Folder(_paths.Local, "Programs", "streamlabs-obs");
        var uninstaller = FileAt(install, "Uninstall Streamlabs Desktop.exe");
        var application = FileAt(install, "Streamlabs OBS.exe");
        var manifest = FileAt(Folder(install, "resources", "app"), "package.json",
            """{"name":"slobs-client","productName":"Streamlabs Desktop"}""");
        var preferences = FileAt(Folder(_paths.Roaming, "slobs-client"), "preferences.json");
        var localLow = FileAt(Folder(_paths.Rules.UserProfile, "AppData", "LocalLow", "streamlabs-obs"), "logs.txt");
        var neighbor = FileAt(Folder(_paths.Roaming, "slobs-client-extra"), "unknown.txt");
        var launcherCache = FileAt(Folder(_paths.Local, "Temp"), "setup.exe");
        var program = Program("Streamlabs Desktop 1.22.6", command: Quote(uninstaller), quiet: Quote(launcherCache), kind: ProgramKind.Nsis);
        var scanner = Scanner();
        var snapshot = Assert.Single(await scanner.CaptureAsync([program], default));
        Assert.Null(snapshot.Location);
        var before = Stopwatch.StartNew();
        var baseline = scanner.Scan(snapshot, [], default);
        before.Stop();
        var review = await scanner.ScanAsync(snapshot, new FakeProgramInventory(), default);
        var result = Assert.IsType<ResidueFileInvestigation>(review.Investigation);

        Assert.Empty(baseline.NonEligibleItems);
        Assert.Contains(review.Items, item => item.Location == preferences && item.Policy?.Classification == ResiduePolicyClass.AppData);
        Assert.Contains(review.Items, item => item.Location == uninstaller && item.Policy?.Classification == ResiduePolicyClass.Review);
        Assert.Contains(review.Items, item => item.Location == application &&
            item.Policy is { Classification: ResiduePolicyClass.Inconclusive, RequiresAdditionalConsent: true });
        PolicyMetrics("Streamlabs", review, previouslyBlocked: 10);
        var map = result.Candidates.ToDictionary(item => item.Path);
        Assert.Equal(ResidueContentKind.Installer, map[uninstaller].Content);
        Assert.Equal(ResidueContentKind.Executable, map[application].Content);
        Assert.Contains(map[manifest].Associations, basis => basis.Basis == ResidueDiscoveryBasis.ElectronManifest);
        Assert.Contains(preferences, map.Keys);
        Assert.Contains(localLow, map.Keys);
        Assert.DoesNotContain(neighbor, map.Keys);
        Assert.DoesNotContain(launcherCache, map.Keys);
        Assert.Contains(result.Coverage, source => source.State == ResidueSourceState.Unavailable);
        Metrics("Streamlabs-fixture", before.Elapsed, baseline, result);
    }

    [Fact]
    public void MsixAndWinGetUseDeclaredIdentifiersAndLeaveTheirNeighborsAlone()
    {
        const string family = "Studio.Mixer_123456789abcd";
        const string winget = "Studio.Mixer";
        var package = FileAt(Folder(_paths.Local, "Packages", family, "LocalState"), "settings.json");
        var wrongFamily = FileAt(Folder(_paths.Local, "Packages", family + "z"), "settings.json");
        var winGet = FileAt(Folder(_paths.Local, "Microsoft", "WinGet", "Packages",
            winget + "_Microsoft.Winget.Source_8wekyb3d8bbwe"), "settings.json");
        var wrongWinGet = FileAt(Folder(_paths.Local, "Microsoft", "WinGet", "Packages",
            winget + "Extra_Microsoft.Winget.Source_8wekyb3d8bbwe"), "settings.json");
        var program = new InstalledProgram { Name = "Mixer", OptionalPackageFamily = family, WinGetPackageIdentifier = winget };

        var scan = Investigate(new(program));
        Assert.Contains(scan.Candidates, item => item.Path == package);
        Assert.Contains(scan.Candidates, item => item.Path == winGet);
        Assert.DoesNotContain(scan.Candidates, item => item.Path == wrongFamily || item.Path == wrongWinGet);
    }

    [Fact]
    public void RealVersionResourceProvidesAnInternalAliasWithTraceableOrigin()
    {
        var image = typeof(ResidueItem).Assembly.Location;
        var metadata = FileVersionInfo.GetVersionInfo(image);
        var name = Assert.IsType<string>(metadata.ProductName);
        var internalName = Path.GetFileNameWithoutExtension(Assert.IsType<string>(metadata.InternalName));
        var install = Folder(_paths.Local, "engine-app");
        var executable = Path.Combine(install, "engine.exe");
        File.Copy(image, executable);
        var data = Folder(_paths.Roaming, internalName);
        var settings = FileAt(data, "settings.json");
        var program = new InstalledProgram { Name = name, Publisher = metadata.CompanyName ?? "", DisplayIconRegistration = executable };

        var result = Investigate(new(program));
        Assert.Equal(name, At(result, executable).Executable?.Product);
        Assert.Contains(At(result, data).Associations, association => association.Basis == ResidueDiscoveryBasis.BinaryMetadata &&
            association.Reference == executable);
        Assert.Contains(result.Candidates, item => item.Path == settings);
    }

    [Fact]
    public async Task VersionedNamesAndVariantsAreOfferedForManualReviewButNameAloneNeverConfirmsOwnership()
    {
        var roaming = Folder(_paths.Roaming, "Fixture Engine");
        FileAt(roaming, "settings.json");
        var local = Folder(_paths.Local, "Fixture Engine");
        FileAt(local, "cache.bin");
        var localLow = Folder(_paths.Rules.UserProfile, "AppData", "LocalLow", "Fixture Engine");
        FileAt(localLow, "prefs.dat");
        var variant = Folder(_paths.Roaming, "fixture-engine");
        FileAt(variant, "prefs.json");
        var unrelated = Folder(_paths.Roaming, "Fixture Engine Helper");
        FileAt(unrelated, "helper.json");
        var shared = Folder(_paths.ProgramData, "StudioCoast", "Shared");
        FileAt(shared, "common.dat");
        var other = Program("StudioCoast Other Tool", location: shared);
        var scanner = Scanner();
        // A display name whose version ends in a letter used to hide every "<root>\Fixture Engine" folder.
        var target = Assert.Single(await scanner.CaptureAsync([Program("Fixture Engine 6000.6.2f1")], default));
        // Created after the capture: only its exact name in a known root links it to the app.
        var lateData = Folder(_paths.ProgramData, "Fixture Engine");
        FileAt(lateData, "state.db");
        var review = await scanner.ScanAsync(target with { InventoryBeforeUninstall = [target.Program, other] },
            new FakeProgramInventory(other), default);

        var found = review.Items.Concat(review.NonEligibleItems).ToDictionary(item => item.Location, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(roaming, found.Keys);
        Assert.Contains(local, found.Keys);
        Assert.DoesNotContain(unrelated, found.Keys);
        Assert.DoesNotContain(found.Keys, path => ResiduePathRules.IsSameOrUnder(path, Path.GetDirectoryName(shared)!));
        Assert.All(found.Values, item => Assert.NotEqual(ResidueOwnership.Exclusive, item.Policy?.Ownership));
        Assert.All(found.Values, item => Assert.False(item.Policy?.CanSelectInBulk == true));
        // LocalLow data captured before the uninstall is a probable residue, like Local and Roaming.
        Assert.Equal(ResiduePolicyReason.PlausibleAppData, found[localLow].Policy?.Reason);
        Assert.Equal(ResiduePolicyReason.PlausibleAppData, found[roaming].Policy?.Reason);
        // A name alone allows manual review with explicit consent, never bulk or automatic selection.
        foreach (var path in new[] { variant, lateData })
        {
            var decision = found[path].Policy!;
            Assert.Equal(ResiduePolicyReason.PlausibleName, decision.Reason);
            Assert.Equal(ResiduePolicyClass.Inconclusive, decision.Classification);
            Assert.True(decision.CanSelect);
            Assert.True(decision.RequiresAdditionalConsent);
            Assert.Equal(ResidueRemovalRisk.DataLoss, decision.Risk);
            Assert.False(new ResidueConsentSession().Grant(found[path]));
            Assert.True(new ResidueConsentSession().Grant(found[path], additionalConsent: true));
        }
        Assert.Contains(WinCoreManager.Localization.LocalizationService.Current["Uninstaller.Investigation.NoneConfirmed"], review.Status);
    }

    [Fact]
    public async Task MultiWordNameVariationsAndTrimmedPublisherSubfoldersAreDiscoveredWithoutTouchingOtherApps()
    {
        var hyphen = Folder(_paths.Local, "visual-studio-fixture");
        FileAt(hyphen, "settings.json");
        var collapsed = Folder(_paths.Roaming, "VisualStudioFixture");
        FileAt(collapsed, "state.bin");
        var publisherProduct = Folder(_paths.ProgramData, "Acme", "Visual Studio Fixture");
        FileAt(publisherProduct, "config.json");
        var otherApp = Folder(_paths.ProgramData, "Acme", "Other Tool");
        FileAt(otherApp, "other.json");
        var other = new InstalledProgram
        {
            Name = "Other Tool", Publisher = "Acme Corp", InstallLocation = otherApp,
            RegistryPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\OtherTool",
            RegistryKeyName = "OtherTool", Is64Bit = true,
        };
        var program = new InstalledProgram
        {
            Name = "Visual Studio Fixture 2.4.1-beta2", Publisher = "Acme Corp",
            RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\VSFixture",
            RegistryKeyName = "VSFixture", Is64Bit = true,
        };
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var review = await scanner.ScanAsync(target with { InventoryBeforeUninstall = [program, other] },
            new FakeProgramInventory(other), default);
        var found = review.Items.Concat(review.NonEligibleItems).ToDictionary(item => item.Location, StringComparer.OrdinalIgnoreCase);

        Assert.Equal(ResiduePolicyReason.PlausibleName, found[hyphen].Policy?.Reason);
        Assert.True(found[hyphen].IsSelectable);
        Assert.Equal(ResiduePolicyReason.PlausibleName, found[collapsed].Policy?.Reason);
        Assert.True(found[collapsed].IsSelectable);
        Assert.Equal(ResiduePolicyReason.PlausibleAppData, found[publisherProduct].Policy?.Reason);
        Assert.True(found[publisherProduct].IsSelectable);
        Assert.DoesNotContain(otherApp, found.Keys);
    }

    [Fact]
    public async Task InUseFileAndAccessDeniedSubfolderReportSpecificReasonsWhileSiblingsStaySelectable()
    {
        var root = Folder(_paths.Roaming, "LockFixture");
        var okFile = FileAt(root, "prefs.json", "ok");
        var lockedExe = FileAt(root, "worker.exe", "MZ");
        var deniedDir = Folder(root, "Denied");
        FileAt(deniedDir, "secret.dat", "secret");
        var info = new DirectoryInfo(deniedDir);
        using var current = WindowsIdentity.GetCurrent();
        var acl = info.GetAccessControl();
        var deny = new FileSystemAccessRule(current.User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        acl.AddAccessRule(deny);
        info.SetAccessControl(acl);
        try
        {
            using var exclusiveLock = new FileStream(lockedExe, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var scanner = Scanner();
            var target = Assert.Single(await scanner.CaptureAsync([Program("LockFixture")], default));
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var found = review.Items.Concat(review.NonEligibleItems).ToDictionary(item => item.Location, StringComparer.OrdinalIgnoreCase);

            Assert.True(found[okFile].IsSelectable);
            Assert.Equal(ResiduePolicyReason.InUse, found[lockedExe].Policy?.Reason);
            Assert.Equal(ResiduePolicyClass.Unavailable, found[lockedExe].Policy?.Classification);
            Assert.Equal(ResiduePolicyReason.AccessDenied, found[deniedDir].Policy?.Reason);
            Assert.Equal(ResiduePolicyClass.Unavailable, found[deniedDir].Policy?.Classification);
            Assert.Equal(ResiduePolicyReason.Mixed, found[root].Policy?.Reason);
            Assert.False(found[root].IsSelectable);
        }
        finally
        {
            acl.RemoveAccessRuleSpecific(deny);
            info.SetAccessControl(acl);
        }
    }

    [Fact]
    public async Task MsiProductCodeRecoversCustomInstallOnAssociatedVolume()
    {
        var secondVolume = Environment.GetEnvironmentVariable("WINCORE_INVESTIGATION_SECOND_VOLUME");
        if (secondVolume is not null)
            Assert.NotEqual(Path.GetPathRoot(_paths.Root), Path.GetPathRoot(Path.GetFullPath(secondVolume)));
        else
            output.WriteLine("Single-volume run. Set WINCORE_INVESTIGATION_SECOND_VOLUME for the associated-volume probe.");
        var sandbox = Folder(secondVolume ?? _paths.Root, "rc27-" + Guid.NewGuid().ToString("N"));
        try
        {
            var install = Folder(sandbox, "Custom Audio Kit");
            var binary = FileAt(install, "core.dll");
            var productCode = Guid.NewGuid();
            var program = new InstalledProgram { Name = "Mixing Desk", Kind = ProgramKind.Msi, MsiProductCode = productCode, MsiContext = 4 };
            var investigator = new ResidueFileInvestigator(_paths.Rules, [], readMsiLocation: (code, context) =>
            {
                Assert.Equal(productCode, code);
                Assert.Equal(4u, context);
                return install;
            });
            var result = await Task.Run(() => investigator.Scan(new(program), [], null, default));
            Assert.Contains(result.Candidates, item => item.Path == binary && item.ProductCode == productCode);
            Assert.Contains(At(result, install).Associations, evidence => evidence.OriginalSource == ResidueIdentitySource.WindowsInstaller);
        }
        finally { Directory.Delete(sandbox, recursive: true); }
    }

    [Theory]
    [InlineData(ProgramKind.InnoSetup, "unins000.exe", "Vendor Custom", "resources")]
    [InlineData(ProgramKind.Executable, "Update.exe", "MusicBox", "app-2.0.1")]
    public void RecognizedInstallerLayoutsRemainDistinctFromProductBinaries(ProgramKind kind, string image, string directory, string subdirectory)
    {
        var location = Folder(_paths.Local, "Programs", directory);
        var installer = FileAt(location, image);
        var binary = FileAt(Folder(location, subdirectory), "MusicBox.exe");
        var result = Investigate(new(Program("MusicBox", command: Quote(installer), kind: kind)));
        Assert.Equal(ResidueContentKind.Installer, At(result, installer).Content);
        Assert.Equal(ResidueContentKind.Executable, At(result, binary).Content);
        Assert.Contains(At(result, location).Associations, basis => basis.Basis == ResidueDiscoveryBasis.ContainingDirectory);
    }

    [Fact]
    public async Task FindsDirectBrokenShortcutInNestedStartMenuAndKeepsOtherProductOutsideTheResults()
    {
        var install = Folder(_paths.Local, "MusicBox");
        var executable = FileAt(install, "MusicBox.exe");
        var other = FileAt(Folder(_paths.Local, "MusicBox Studio"), "MusicBox Studio.exe");
        var menu = Folder(_paths.Root, "Start Menu");
        var deep = Folder(menu, "Publisher", "Multimedia", "tools");
        var linked = Path.Combine(deep, "Mixer.lnk");
        var neighbor = Path.Combine(deep, "Neighbor.lnk");
        CreateShortcut(linked, executable);
        CreateShortcut(neighbor, other);

        var program = Program("MusicBox", install, icon: executable);
        var scanner = Scanner(new PostUninstallShortcutRoot(menu, "Uninstaller.Residue.StartMenuSource"));
        var captured = Assert.Single(await scanner.CaptureAsync([program], default));
        File.Delete(executable);
        var review = await scanner.ScanAsync(captured, new FakeProgramInventory(), default);
        var result = Assert.IsType<ResidueFileInvestigation>(review.Investigation);
        Assert.Contains(review.Items, item => item.Location == linked && item.Policy?.Classification == ResiduePolicyClass.Review);
        Assert.Equal(executable, At(result, linked).ShortcutTarget, ignoreCase: true);
        Assert.DoesNotContain(result.Candidates, item => item.Path == neighbor);
    }

    [Fact]
    public void SharedParentKeepsItsOwnFilesAndTreatsOtherProductDescendantsIndividually()
    {
        var install = Folder(_paths.ProgramFiles, "Acme", "Audio Workshop");
        var nextProduct = Folder(install, "Video Workshop");
        var nextFile = FileAt(nextProduct, "Video.exe");
        var library = FileAt(install, "audio.dll");
        var similarlyNamed = FileAt(Folder(_paths.ProgramFiles, "Acme", "Audio Worksh0p"), "not-ours.exe");
        var current = Program("Audio Workshop", install);
        var other = Program("Video Workshop", nextProduct);
        var result = Investigate(new(current), [other]);
        Assert.True(At(result, install).Flags.HasFlag(ResidueInspectionFlags.ContainsOtherProduct));
        Assert.True(At(result, nextProduct).Flags.HasFlag(ResidueInspectionFlags.OtherProduct));
        Assert.False(At(result, library).Flags.HasFlag(ResidueInspectionFlags.OtherProduct));
        Assert.DoesNotContain(result.Candidates, item => item.Path == nextFile || item.Path == similarlyNamed);
    }

    [Fact]
    public async Task JunctionAndSymlinkAreObservedWithoutVisitingTheirTargets()
    {
        var install = Folder(_paths.Local, "MusicBox");
        var outside = Folder(_paths.Root, "Private");
        var canary = FileAt(outside, "private.txt");
        var junction = Path.Combine(install, "junction");
        var symlink = Path.Combine(install, "symlink");
        using (var cmd = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/d /c mklink /J \"{junction}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false })!)
        {
            cmd.WaitForExit();
            Assert.Equal(0, cmd.ExitCode);
        }
        try
        {
            var symlinkCreated = TryCreateSymlink(symlink, outside);
            var executable = FileAt(install, "MusicBox.exe");
            var scanner = Scanner();
            var target = Assert.Single(await scanner.CaptureAsync([Program("MusicBox", install, executable)], default));
            var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
            var scan = Assert.IsType<ResidueFileInvestigation>(review.Investigation);
            Assert.Contains(review.NonEligibleItems, item => item.Location == junction && item.Policy?.Reason == ResiduePolicyReason.Indirect);
            Assert.Contains(review.Items, item => item.Location == executable);
            Assert.DoesNotContain(review.Items, item => item.Location == install || item.Location == symlink);
            Assert.True(At(scan, junction).Flags.HasFlag(ResidueInspectionFlags.Indirect));
            if (symlinkCreated)
            {
                Assert.True(At(scan, symlink).Flags.HasFlag(ResidueInspectionFlags.Indirect));
                Assert.Contains(review.NonEligibleItems, item => item.Location == symlink && item.Policy?.Reason == ResiduePolicyReason.Indirect);
            }
            Assert.DoesNotContain(scan.Candidates, item => item.Path.EndsWith("private.txt", StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(canary));
        }
        finally
        {
            if (Directory.Exists(symlink)) Directory.Delete(symlink);
            else if (File.Exists(symlink)) File.Delete(symlink);
            Directory.Delete(junction);
        }
    }

    private bool TryCreateSymlink(string path, string target)
    {
        try { Directory.CreateSymbolicLink(path, target); return true; }
        catch (IOException error) when ((error.HResult & 0xffff) == 1314)
        {
            var distro = Environment.GetEnvironmentVariable("WINCORE_INVESTIGATION_WSL");
            if (distro is null)
            {
                output.WriteLine("Native Win32 symlink creation unavailable (Win32 1314). Junction probe executed.");
                return false;
            }
            var command = new ProcessStartInfo("wsl.exe") { CreateNoWindow = true, UseShellExecute = false };
            foreach (var argument in new[] { "--distribution", distro, "--exec", "ln", "-s", WslPath(target), WslPath(path) })
                command.ArgumentList.Add(argument);
            using var process = Process.Start(command)!;
            Assert.True(process.WaitForExit(15000));
            Assert.Equal(0, process.ExitCode);
            output.WriteLine("Native Win32 creation denied (1314). Exercised a real DrvFs symbolic link on NTFS.");
            return true;
        }

        static string WslPath(string windows) => $"/mnt/{char.ToLowerInvariant(windows[0])}{windows[2..].Replace('\\', '/')}";
    }

    [Fact]
    public void AccessDeniedDoesNotHideOtherRoot()
    {
        var excluded = Folder(_paths.ProgramData, "MusicBox");
        var visible = FileAt(Folder(_paths.Roaming, "MusicBox"), "config.json");
        var directory = new DirectoryInfo(excluded);
        using var current = WindowsIdentity.GetCurrent();
        var access = directory.GetAccessControl();
        var denied = new FileSystemAccessRule(current.User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        access.AddAccessRule(denied);
        directory.SetAccessControl(access);
        try
        {
            var scan = Investigate(new(Program("MusicBox")));
            Assert.Contains(scan.Coverage, entry => entry.Source == Key + "ProgramData" && entry.State == ResidueSourceState.AccessDenied);
            Assert.Contains(scan.Candidates, item => item.Path == visible);
        }
        finally
        {
            access.RemoveAccessRuleSpecific(denied);
            directory.SetAccessControl(access);
        }
        Assert.Empty(directory.EnumerateFileSystemInfos());
    }

    [Fact]
    public void HardLinkAliasesAreProtectedAndDoNotInflateBytes()
    {
        var install = Folder(_paths.Local, "MusicBox");
        var original = FileAt(install, "original.bin");
        var alias = Path.Combine(install, "alias.bin");
        Assert.True(CreateHardLink(alias, original, IntPtr.Zero));
        var scan = Investigate(new(Program("MusicBox", install)));
        foreach (var path in new[] { original, alias })
        {
            var item = At(scan, path);
            Assert.True(item.Flags.HasFlag(ResidueInspectionFlags.Shared));
            Assert.Null(item.Length);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newPath, string existingPath, IntPtr securityAttributes);

    [Fact]
    public async Task CancelAfterFirstSourceKeepsFindingsAndDropsSelection()
    {
        var install = Folder(_paths.ProgramFilesX86, "MusicBox");
        var binary = FileAt(install, "MusicBox.exe");
        var scanner = Scanner();
        var target = new PostUninstallTarget(Program("MusicBox", install));
        using var cancellation = new CancellationTokenSource();
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), progress =>
        {
            if (progress.Location == _paths.ProgramFilesX86 && progress.Phase == ResidueScanPhase.Files) cancellation.Cancel();
        }, cancellation.Token);
        Assert.Equal("Uninstaller.Residue.Canceled", review.Limitation);
        Assert.Empty(review.Items);
        Assert.Contains(review.NonEligibleItems, item => item.Location == binary);
        Assert.Equal(ResidueInvestigationState.Canceled, review.Investigation!.State);
    }

    [Fact]
    public void TimeoutIsIndependentAndPreservesEarlierAndLaterRoots()
    {
        var early = FileAt(Folder(_paths.ProgramFilesX86, "MusicBox"), "earlier.exe");
        var later = FileAt(Folder(_paths.Roaming, "MusicBox"), "later.log");
        var clock = new ManualClock();
        var investigator = new ResidueFileInvestigator(_paths.Rules, [], TimeSpan.FromSeconds(1), clock: clock);
        var result = investigator.Scan(new(Program("MusicBox")), [], progress =>
        {
            if (progress.Location == _paths.ProgramData) clock.Advance(TimeSpan.FromSeconds(2));
        }, default);
        Assert.Equal(ResidueInvestigationState.Partial, result.State);
        Assert.Contains(result.Coverage, source => source.Scope == _paths.ProgramData && source.State == ResidueSourceState.Limited);
        Assert.Contains(result.Candidates, item => item.Path == early);
        Assert.Contains(result.Candidates, item => item.Path == later);
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("expired")]
    [InlineData("incomplete")]
    public void SnapshotLimitationsDoNotStopLiveSources(string state)
    {
        var settings = FileAt(Folder(_paths.Roaming, "MusicBox"), "settings.json");
        var historical = Folder(_paths.Root, "Historical", "MusicBox");
        var snapshot = state == "absent" ? null : new ResidueIdentitySnapshot(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(),
            DateTimeOffset.UtcNow.AddDays(state == "expired" ? -8 : 0), "fixture", "MusicBox", null, null, false, Guid.Empty, 0,
            [new(ResidueIdentitySource.InstallLocation, ResidueIdentityKind.Directory, historical)],
            [new(ResidueIdentitySource.ExecutableMetadata, ResidueIdentityIssue.Unavailable)]);
        var result = Investigate(new(Program("MusicBox")) { IdentitySnapshot = snapshot });
        var expectedState = state == "incomplete" ? ResidueSourceState.Partial : ResidueSourceState.Unavailable;
        Assert.Contains(result.Coverage, coverage => coverage.Source == Key + "Snapshot" && coverage.State == expectedState);
        Assert.Contains(result.Candidates, item => item.Path == settings);
        Assert.Equal(state == "incomplete", result.Candidates.Any(item => item.Path == historical));
    }

    [Fact]
    public void ConcurrentReplacementIsReportedWithoutReplacingConfirmedSibling()
    {
        var install = Folder(_paths.ProgramFiles, "MusicBox");
        var executable = FileAt(install, "MusicBox.exe");
        var sibling = FileAt(install, "settings.json");
        var result = Investigate(new(Program("MusicBox", install, icon: executable)), progress: progress =>
        {
            if (progress.Location != _paths.Roaming) return;
            File.Delete(executable);
            File.WriteAllText(executable, "replacement");
        });
        var observed = At(result, executable);
        Assert.True(observed.Flags.HasFlag(ResidueInspectionFlags.Changed));
        Assert.Null(observed.Length);
        Assert.Contains(result.Candidates, item => item.Path == sibling && item.Length == 9);
        Assert.Equal("replacement", File.ReadAllText(executable));
    }

    [Fact]
    public async Task InventoryFailureDoesNotDiscardConfirmedFiles()
    {
        var data = FileAt(Folder(_paths.Roaming, "MusicBox"), "settings.json");
        var review = await Scanner().ScanAsync(new(Program("MusicBox")), new BrokenInventory(), default);
        Assert.Contains(review.NonEligibleItems, item => item.Location == data);
        Assert.Empty(review.Items);
        Assert.Contains(review.Investigation!.Coverage, entry => entry.Source == Key + "Inventory" && entry.State == ResidueSourceState.Unavailable);
    }

    [Fact]
    public async Task Stage13C_FocusedElectronTreeProvesCoverageBeyondInitialProbeAndDepthLimits()
    {
        const string product = "Stream fixture";
        var root = Folder(_paths.Local, "Programs", product);
        var deep = Folder(root, "Cache", "a", "b", "c", "d", "e", "f", "g", "h", "i");
        var deepest = FileAt(deep, "session.log");
        for (var index = 0; index < 4100; index++) FileAt(root, $"trace-{index}.log");

        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([Program(product, root)], default));
        var inventory = new FakeProgramInventory();
        var initial = await scanner.ScanAsync(target, inventory, default);
        var initialRoot = At(initial.Investigation!, root);
        Assert.Contains(initial.NonEligibleItems, item => item.Location == root);
        Assert.Contains(initial.Investigation!.Coverage, entry => entry.State == ResidueSourceState.Limited);
        var retained = GC.GetTotalMemory(forceFullCollection: true);
        var timer = Stopwatch.StartNew();
        var expanded = await scanner.ScanAsync(target with
        {
            InvestigationFocus = new(root, initialRoot.DirectoryIdentity!.Value),
        }, inventory, default);
        timer.Stop();

        var scan = expanded.Investigation!;
        Assert.Equal(scan.Candidates.Count, scan.Candidates.Select(item => item.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(expanded.Items, item => item.Location == root && item.Policy?.CanSelect == true);
        Assert.Contains(expanded.Items, item => item.Location == deepest);
        Assert.Equal(4112, scan.Candidates.Count);
        var deepScan = Assert.Single(scan.Coverage, entry => entry.Source == Key + "DeepScan");
        var validation = Assert.Single(scan.Coverage, entry => entry.Source == Key + "DeepValidation");
        Assert.Equal(ResidueSourceState.Completed, deepScan.State);
        Assert.Equal(ResidueSourceState.Completed, validation.State);
        var retainedDelta = GC.GetTotalMemory(forceFullCollection: true) - retained;
        Assert.InRange(retainedDelta, long.MinValue, 64L * 1024 * 1024);
        output.WriteLine($"initial={initial.Investigation.Candidates.Count} in {initial.Investigation.Duration.TotalMilliseconds:N0} ms; focused={scan.Candidates.Count} in {timer.ElapsedMilliseconds} ms, discovery={deepScan.Duration.TotalMilliseconds:N0} ms, validation={validation.Duration.TotalMilliseconds:N0} ms, retained delta={retainedDelta} bytes");

        var canary = FileAt(root, "personal.kdbx.bak");
        var changed = await scanner.ScanAsync(expanded.Target, inventory, default);
        Assert.DoesNotContain(changed.Items, item => item.Location == root || item.Location == canary);
        Assert.Contains(changed.Investigation!.Coverage, entry => entry.Source == Key + "DeepScan" &&
            entry.State == ResidueSourceState.Changed);
        Assert.True(File.Exists(canary));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stage13C_FocusedWorkReportsTimeoutOrCancellation(bool cancel)
    {
        var root = Folder(_paths.Local, "Programs", "Stream fixture");
        var old = FileAt(root, "before.log");
        var target = new PostUninstallTarget(Program("Stream fixture", root));
        var initial = Investigate(target);
        using var cancellation = new CancellationTokenSource();
        var clock = new ManualClock();
        var investigator = new ResidueFileInvestigator(_paths.Rules, [], TimeSpan.FromSeconds(1), clock: clock);
        var scan = investigator.Scan(target with { InvestigationFocus = new(root, At(initial, root).DirectoryIdentity!.Value) },
            [], progress =>
            {
                if (progress.Location != root || progress.Processed != 0) return;
                if (cancel) cancellation.Cancel();
                else clock.Advance(TimeSpan.FromSeconds(2));
            }, cancellation.Token);
        var deep = Assert.Single(scan.Coverage, item => item.Source == Key + "DeepScan");
        Assert.Equal(cancel ? ResidueSourceState.Canceled : ResidueSourceState.Limited, deep.State);
        Assert.Equal(cancel ? null : ResidueInvestigationLimit.Time, deep.Limit);
        Assert.Contains(scan.Candidates, item => item.Path == old);
    }

    [Fact]
    public async Task Stage13C_PersonalAndCredentialBackupsStayProtectedInsideProductScope()
    {
        var root = Folder(_paths.Local, "Programs", "Video fixture");
        var backup = Folder(root, "backups");
        var appData = FileAt(root, "session.log");
        var personal = new[] { "vault.kdbx.bak", "client.pfx.old.bak", "art.psd", "draft.odt",
            "clip.mkv", "settings.json", "unknown.bak" }.Select(name => FileAt(backup, name)).ToArray();
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([Program("Video fixture", root)], default));
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
        Assert.All(personal, path => Assert.Contains(review.NonEligibleItems,
            item => item.Location == path && item.Policy?.Reason == ResiduePolicyReason.Personal));
        Assert.DoesNotContain(review.Items, item => item.Location == root || item.Location == backup);
        Assert.Contains(review.Items, item => item.Location == appData && item.Policy?.RequiresAdditionalConsent == true);
    }

    private PostUninstallResidues Scanner(params PostUninstallShortcutRoot[] shortcutRoots) =>
        new(_paths.Rules, new FakeResidueRegistryReader(), new FakeQuarantineService(), _ => false, shortcutRoots: shortcutRoots);

    private ResidueFileInvestigation Investigate(PostUninstallTarget target, IReadOnlyList<InstalledProgram>? others = null,
        Action<ResidueScanProgress>? progress = null) =>
        new ResidueFileInvestigator(_paths.Rules, []).Scan(target, others ?? [], progress, default);

    private void PolicyMetrics(string scenario, PostUninstallReview review, int previouslyBlocked) =>
        output.WriteLine(JsonSerializer.Serialize(new
        {
            scenario, previouslyBlocked,
            counts = review.Items.Concat(review.NonEligibleItems).GroupBy(item => item.Policy?.Classification.ToString() ?? "Legacy")
                .ToDictionary(group => group.Key, group => group.Count()),
            items = review.Items.Concat(review.NonEligibleItems).Select(item => new
            {
                path = Path.GetRelativePath(_paths.Root, item.Location),
                classification = item.Policy?.Classification.ToString(),
                reason = item.Policy?.Reason.ToString(),
            }),
        }));

    private void Metrics(string scenario, TimeSpan before, PostUninstallReview baseline, ResidueFileInvestigation result)
    {
        output.WriteLine(JsonSerializer.Serialize(new
        {
            scenario,
            before = new { ms = before.TotalMilliseconds, candidates = baseline.Items.Count + baseline.NonEligibleItems.Count },
            after = new { ms = result.Duration.TotalMilliseconds, candidates = result.Candidates.Count,
                bytes = result.Candidates.Sum(item => item.Length ?? 0) },
            coverage = result.Coverage.Select(source => new { source.Source, state = source.State.ToString(), source.Probes,
                ms = source.Duration.TotalMilliseconds }),
            findings = result.Candidates.Select(item => new { path = Path.GetRelativePath(_paths.Root, item.Path),
                content = item.Content.ToString(), flags = item.Flags.ToString(), item.Length,
                basis = item.Associations.Select(evidence => evidence.Basis.ToString()).Distinct() }),
        }));
    }

    [Fact]
    public void DriveRootInstallLocationDoesNotFailPinningAndDistinguishesSnapshotAccessDenied()
    {
        var driveRoot = Path.GetPathRoot(_paths.Root)!;
        using (var pins = new WinCoreManager.Services.Startup.WindowsStartupFileMove.DirectoryPins())
            pins.Pin(driveRoot, forCleanup: true);

        var absentTopLevel = Path.Combine(driveRoot, "WinCoreAbsentFixture_" + Guid.NewGuid().ToString("N"));
        var snapshot = new ResidueIdentitySnapshot(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(),
            DateTimeOffset.UtcNow, "fixture", "DriveRootApp", "FixtureVendor", "1.0", false, Guid.Empty, 0,
            [], [new(ResidueIdentitySource.Services, ResidueIdentityIssue.AccessDenied)]);
        var result = Investigate(new(Program("DriveRootApp", location: absentTopLevel)) { IdentitySnapshot = snapshot });

        var installation = result.Coverage.Where(c => c.Source == Key + "Installation").ToArray();
        Assert.NotEmpty(installation);
        Assert.All(installation, entry => Assert.Equal(ResidueSourceState.Completed, entry.State));
        Assert.Contains(result.Coverage, c => c.Source == Key + "Snapshot" && c.State == ResidueSourceState.AccessDenied);

        // Verify partial transfer staging file is cleaned up on write/disk-full failure without touching source.
        var sourceFile = FileAt(_paths.Root, "transfer-source.bin", "payload-content");
        var staging = Path.Combine(_paths.Root, "transfer.staging");
        Assert.Throws<IOException>(() => ResidueFileTransfer.Digest(sourceFile, default, staging,
            afterWrite: () => throw new IOException("Simulated disk full")));
        Assert.False(File.Exists(staging));
        Assert.Equal("payload-content", File.ReadAllText(sourceFile));

        // A staging name that already exists belongs to someone else: the failed transfer must not delete it.
        File.WriteAllText(staging, "not-ours");
        Assert.Throws<IOException>(() => ResidueFileTransfer.Digest(sourceFile, default, staging));
        Assert.Equal("not-ours", File.ReadAllText(staging));

        // Pinning a drive root is only for reading its children. The root itself is never a candidate.
        Assert.DoesNotContain(Investigate(new(Program("DriveRootApp", location: driveRoot))).Candidates,
            item => item.Path.Length <= 3);
        Assert.False(_paths.Rules.IsInsideApprovedScope(driveRoot, driveRoot));
        Assert.False(_paths.Rules.IsInsideApprovedScope(absentTopLevel, driveRoot));
    }

    private static ResidueCandidateEvidence At(ResidueFileInvestigation result, string path) =>
        Assert.Single(result.Candidates, item => item.Path == path);

    private static InstalledProgram Program(string name, string location = "", string icon = "", string command = "",
        string quiet = "", ProgramKind kind = ProgramKind.Executable) => new()
        {
            Name = name, Publisher = "StudioCoast", RegistryPath = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + name,
            InstallLocation = location, DisplayIconRegistration = icon, UninstallString = command, QuietUninstallString = quiet, Kind = kind,
        };

    private static string Folder(string parent, params string[] segments) =>
        Directory.CreateDirectory(Path.Combine([parent, ..segments])).FullName;

    private static string FileAt(string directory, string name, string fixture = "synthetic")
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, fixture);
        return path;
    }

    private static string Quote(string path) => "\"" + path + "\"";

    internal static void CreateShortcut(string path, string target)
    {
        // A separate process owns the COM wrapper for these shortcuts, including during parallel test runs.
        var command = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
            { CreateNoWindow = true, UseShellExecute = false };
        var script = "$ErrorActionPreference='Stop'\n" +
            "$shell = New-Object -ComObject WScript.Shell\n" +
            "$link = $shell.CreateShortcut($env:WINCORE_TEST_SHORTCUT)\n" +
            "$link.TargetPath = $env:WINCORE_TEST_TARGET\n$link.Save()";
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand",
            Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)) })
            command.ArgumentList.Add(argument);
        command.Environment["WINCORE_TEST_SHORTCUT"] = path;
        command.Environment["WINCORE_TEST_TARGET"] = target;
        using var process = Process.Start(command)!;
        Assert.True(process.WaitForExit(15000));
        Assert.Equal(0, process.ExitCode);
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _stamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _stamp;
        internal void Advance(TimeSpan interval) => _stamp += interval.Ticks;
    }

    private sealed class BrokenInventory : IProgramInventoryService
    {
        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            throw new UnauthorizedAccessException();
    }

    public void Dispose() => _paths.Dispose();
}
