using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;
using WinCoreManager.Services.Uninstaller;
using Xunit.Abstractions;

namespace WinCoreManager.Tests;

public sealed class Rc27Stage08FallbacksTests(ITestOutputHelper output) : IDisposable
{
    private const string UninstallRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private readonly ResidueTestEnvironment _env = new("rc27-stage08");

    [Fact]
    public async Task InventoryDetectsInstallerTechnologiesAndPreservesLegacyExecutableContract()
    {
        var msiGuid = Guid.NewGuid();
        var bundleGuid = Guid.NewGuid();
        var keys = new IUninstallRegistryKey[]
        {
            new FakeUninstallKey("NsisApp", $@"HKEY_CURRENT_USER\{UninstallRoot}\NsisApp", true, new()
            {
                ["DisplayName"] = "Stream Studio",
                ["UninstallString"] = @"C:\Users\Test\AppData\Local\Programs\stream-studio\Uninstall Stream Studio.exe",
                ["QuietUninstallString"] = @"C:\Users\Test\AppData\Local\Programs\stream-studio\Uninstall Stream Studio.exe /S /currentuser",
            }),
            new FakeUninstallKey("NsisMarker", $@"HKEY_LOCAL_MACHINE\{UninstallRoot}\NsisMarker", true, new()
            {
                ["DisplayName"] = "Vector Tool",
                ["NSIS:Language"] = "1033",
                ["UninstallString"] = @"C:\Program Files\Vector Tool\uninstall.exe",
            }),
            new FakeUninstallKey("InnoApp_is1", $@"HKEY_LOCAL_MACHINE\{UninstallRoot}\InnoApp_is1", false, new()
            {
                ["DisplayName"] = "Audio Rack",
                ["UninstallString"] = @"D:\Apps\Audio Rack\unins000.exe",
                ["Inno Setup: App Path"] = @"D:\Apps\Audio Rack",
                ["Inno Setup: Icon Group"] = "Audio Rack Suite",
            }),
            new FakeUninstallKey("SquirrelApp", $@"HKEY_CURRENT_USER\{UninstallRoot}\SquirrelApp", true, new()
            {
                ["DisplayName"] = "Chat Pulse",
                ["UninstallString"] = @"C:\Users\Test\AppData\Local\ChatPulse\Update.exe --uninstall",
            }),
            new FakeUninstallKey("WixBundle", $@"HKEY_LOCAL_MACHINE\{UninstallRoot}\WixBundle", false, new()
            {
                ["DisplayName"] = "Studio Bundle",
                ["BundleProviderKey"] = bundleGuid.ToString("B"),
                ["BundleCachePath"] = $@"C:\ProgramData\Package Cache\{bundleGuid:B}\StudioSetup.exe",
                ["QuietUninstallString"] = $@"C:\ProgramData\Package Cache\{bundleGuid:B}\StudioSetup.exe /uninstall /quiet",
            }),
            new FakeUninstallKey("InstallShieldQuiet", $@"HKEY_LOCAL_MACHINE\{UninstallRoot}\InstallShieldQuiet", false, new()
            {
                ["DisplayName"] = "Legacy Deck",
                ["QuietUninstallString"] = $@"C:\Program Files (x86)\InstallShield Installation Information\{msiGuid:B}\setup.exe -runfromtemp",
            }),
            new FakeUninstallKey("MsiQuietOnly", $@"HKEY_LOCAL_MACHINE\{UninstallRoot}\MsiQuietOnly", true, new()
            {
                ["DisplayName"] = "Quiet MSI",
                ["QuietUninstallString"] = $"MsiExec.exe /X{msiGuid:B} /qn",
            }),
            new FakeUninstallKey("PlainExe", $@"HKEY_LOCAL_MACHINE\{UninstallRoot}\PlainExe", true, new()
            {
                ["DisplayName"] = "Plain App",
                ["UninstallString"] = @"C:\Program Files\Plain App\unins000.exe",
            }),
        };

        var scanner = new RegistryProgramScanner(new FakeUninstallView(keys));
        var programs = (await scanner.GetInstalledProgramsAsync()).ToDictionary(p => p.RegistryKeyName);

        Assert.Equal(ProgramKind.Nsis, programs["NsisApp"].Kind);
        Assert.True(programs["NsisApp"].Technologies.HasFlag(InstallerTechnology.Nsis | InstallerTechnology.PerUser));

        Assert.Equal(ProgramKind.Nsis, programs["NsisMarker"].Kind);
        Assert.True(programs["NsisMarker"].Technologies.HasFlag(InstallerTechnology.Nsis | InstallerTechnology.PerMachine));

        Assert.Equal(ProgramKind.InnoSetup, programs["InnoApp_is1"].Kind);
        Assert.Equal(@"D:\Apps\Audio Rack", programs["InnoApp_is1"].InnoAppPath);
        Assert.Equal("Audio Rack Suite", programs["InnoApp_is1"].InnoIconGroup);
        Assert.True(programs["InnoApp_is1"].Technologies.HasFlag(InstallerTechnology.InnoSetup));

        Assert.True(programs["SquirrelApp"].Technologies.HasFlag(InstallerTechnology.Squirrel | InstallerTechnology.PerUser));
        Assert.True(programs["WixBundle"].Technologies.HasFlag(InstallerTechnology.Wix | InstallerTechnology.PerMachine));
        Assert.Equal(ProgramKind.InstallShield, programs["InstallShieldQuiet"].Kind);
        Assert.Equal(ProgramKind.Msi, programs["MsiQuietOnly"].Kind);
        Assert.Equal(msiGuid, programs["MsiQuietOnly"].MsiProductCode);
        // Existing contract: plain unins000.exe without Inno markers stays Executable.
        Assert.Equal(ProgramKind.Executable, programs["PlainExe"].Kind);

        Assert.True(InstallerMetadataEnricher.IsSharedBootstrapperCache(@"C:\ProgramData\Package Cache\{11111111-1111-1111-1111-111111111111}\setup.exe"));
        Assert.True(InstallerMetadataEnricher.IsSharedBootstrapperCache(@"C:\Program Files (x86)\InstallShield Installation Information\{11111111-1111-1111-1111-111111111111}"));
        Assert.False(InstallerMetadataEnricher.IsSharedBootstrapperCache(@"D:\Apps\Audio Rack"));
    }

    [Fact]
    public async Task ElectronPackedAsarWithoutInstallLocationRecoversAliasAndPreservesNeighbors()
    {
        var install = Folder(_env.Local, "Programs", "streamlabs-obs");
        var uninstaller = Write(install, "Uninstall Streamlabs Desktop.exe", "nsis-uninstaller");
        var asar = Path.Combine(Folder(install, "resources"), "app.asar");
        WriteAsar(asar, """{"name":"slobs-client","productName":"Streamlabs Desktop"}""");
        var dataDir = Folder(_env.Roaming, "slobs-client");
        var prefs = Write(dataDir, "Preferences", "{}");
        var localState = Write(dataDir, "Local State", "{}");
        var personal = Write(dataDir, "family.pdf", "keep");
        var neighbor = Write(Folder(_env.Roaming, "slobs-client-extra"), "settings.json", "keep");

        var program = new InstalledProgram
        {
            Name = "Streamlabs Desktop 1.22.6",
            RegistryPath = $@"HKEY_CURRENT_USER\{UninstallRoot}\streamlabs-obs",
            RegistryKeyName = "streamlabs-obs",
            UninstallString = $"\"{uninstaller}\" /currentuser",
            QuietUninstallString = $"\"{uninstaller}\" /S /currentuser",
            Kind = ProgramKind.Nsis,
            Technologies = InstallerTechnology.Nsis | InstallerTechnology.PerUser,
        };

        using var legacyReg = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, legacyReg, new FakeQuarantineService(), _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var legacyBefore = scanner.Scan(target, [], default);
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

        // Before (legacy Scan): zero items and Metadata limitation.
        Assert.Empty(legacyBefore.Items);
        Assert.Equal("Uninstaller.Residue.Metadata", legacyBefore.Limitation);

        // After (Stage 08): packed app.asar recovers slobs-client alias, Preferences & Local State enter Class C,
        // uninstaller enters Class B, false Metadata limitation is cleared, personal/neighbor stay untouched.
        Assert.Contains(review.Items, item => item.Location == uninstaller && item.Policy?.Classification == ResiduePolicyClass.Review);
        Assert.Contains(review.Items, item => item.Location == prefs && item.Policy?.Classification == ResiduePolicyClass.AppData);
        Assert.Contains(review.Items, item => item.Location == localState && item.Policy?.Classification == ResiduePolicyClass.AppData);
        Assert.DoesNotContain(review.Items, item => item.Location == personal || item.Location == neighbor);
        Assert.Contains(review.Items, item => item.Location == asar &&
            item.Policy is { Classification: ResiduePolicyClass.Inconclusive, RequiresAdditionalConsent: true });
        Assert.Contains(review.NonEligibleItems, item => item.Location == personal && item.Policy?.Reason == ResiduePolicyReason.Personal);
        Assert.NotEqual("Uninstaller.Residue.Metadata", review.Limitation);
        Assert.Equal("Uninstaller.Investigation.Partial", review.Limitation);
        Assert.Contains(review.Investigation!.Coverage, c => c.Source == "Uninstaller.Investigation.Installation" && c.State == ResidueSourceState.Unavailable);
        output.WriteLine($"Streamlabs packed-ASAR: before={legacyBefore.Items.Count} (limitation={legacyBefore.Limitation}), after={review.Items.Count} selectable");
    }

    [Fact]
    public async Task CorruptedOrMismatchedAsarNeverGrantsOwnership()
    {
        var install = Folder(_env.Local, "Programs", "spoofed-app");
        var uninstaller = Write(install, "Uninstall Spoofed App.exe", "nsis");
        var asar = Path.Combine(Folder(install, "resources"), "app.asar");
        WriteAsar(asar, """{"name":"other-client","productName":"Completely Different App"}""");
        var foreignData = Write(Folder(_env.Roaming, "other-client"), "preferences.json", "keep");

        var program = new InstalledProgram
        {
            Name = "Spoofed App",
            RegistryPath = $@"HKEY_CURRENT_USER\{UninstallRoot}\SpoofedApp",
            RegistryKeyName = "SpoofedApp",
            UninstallString = $"\"{uninstaller}\" /S",
            Kind = ProgramKind.Nsis,
        };
        using var legacyReg = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, legacyReg, new FakeQuarantineService(), _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

        Assert.DoesNotContain(review.Items, item => item.Location == foreignData);
        Assert.DoesNotContain(review.Items.Concat(review.NonEligibleItems), item => item.Location == foreignData);
    }

    [Fact]
    public async Task SquirrelAppVersionSubdirectoryAndManifestCorroborateOwnershipWhileBareUpdateExeDoesNot()
    {
        var templatePe = typeof(ResidueItem).Assembly.Location;
        var peInfo = FileVersionInfo.GetVersionInfo(templatePe);
        var productName = Assert.IsType<string>(peInfo.ProductName);
        var publisher = peInfo.CompanyName ?? string.Empty;

        var install = Folder(_env.Local, "SquirrelPkg");
        var updateExe = Write(install, "Update.exe", "squirrel-update");
        var appVer = Folder(install, "app-2.4.0");
        var productExe = Path.Combine(appVer, "AppClient.exe");
        File.Copy(templatePe, productExe);
        var asar = Path.Combine(Folder(appVer, "resources"), "app.asar");
        WriteAsar(asar, $$$"""{"name":"squirrel-userdata","productName":"{{{productName}}}"}""");
        var settings = Write(Folder(_env.Roaming, "squirrel-userdata"), "settings.json", "{}");

        var program = new InstalledProgram
        {
            Name = productName,
            Publisher = publisher,
            RegistryPath = $@"HKEY_CURRENT_USER\{UninstallRoot}\SquirrelPkg",
            RegistryKeyName = "SquirrelPkg",
            UninstallString = $"\"{updateExe}\" --uninstall",
            Kind = ProgramKind.Executable,
            Technologies = InstallerTechnology.Squirrel | InstallerTechnology.PerUser,
        };
        using var legacyReg = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, legacyReg, new FakeQuarantineService(), _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

        Assert.Contains(review.Items, item => item.Location == productExe && item.Policy?.Classification == ResiduePolicyClass.Exclusive);
        Assert.Contains(review.Items, item => item.Location == settings && item.Policy?.Classification == ResiduePolicyClass.AppData);

        // Negative: bare Update.exe without PE or manifest corroboration never claims the folder.
        var bareRoot = Folder(_env.Local, "BareSquirrel");
        var bareUpdate = Write(bareRoot, "Update.exe", "just-update");
        var randomFile = Write(bareRoot, "notes.json", "keep");
        var bareProgram = new InstalledProgram
        {
            Name = "Unverified Squirrel",
            RegistryPath = $@"HKEY_CURRENT_USER\{UninstallRoot}\BareSquirrel",
            RegistryKeyName = "BareSquirrel",
            UninstallString = $"\"{bareUpdate}\" --uninstall",
            Technologies = InstallerTechnology.Squirrel | InstallerTechnology.PerUser,
        };
        var bareTarget = Assert.Single(await scanner.CaptureAsync([bareProgram], default));
        var bareReview = await scanner.ScanAsync(bareTarget, new FakeProgramInventory(), default);
        // Its name only allows a manual review with explicit consent: never ownership or bulk selection.
        Assert.All(bareReview.Items, item =>
        {
            Assert.Equal(ResiduePolicyReason.PlausibleName, item.Policy?.Reason);
            Assert.NotEqual(ResidueOwnership.Exclusive, item.Policy?.Ownership);
            Assert.False(item.Policy?.CanSelectInBulk);
        });
        Assert.Contains(bareReview.Items, item => item.Location == randomFile);
    }

    [Fact]
    public async Task InnoAppPathAndMissingInstallLocationRecoverCustomVolumeAndIsolateSharedCaches()
    {
        var templatePe = typeof(ResidueItem).Assembly.Location;
        var peInfo = FileVersionInfo.GetVersionInfo(templatePe);
        var productName = Assert.IsType<string>(peInfo.ProductName);
        var publisher = peInfo.CompanyName ?? string.Empty;

        var customInstall = Folder(_env.Root, "CustomApps", productName);
        var unins = Write(customInstall, "unins000.exe", "inno-unins");
        var exe = Path.Combine(customInstall, "Engine.exe");
        File.Copy(templatePe, exe);
        var config = Write(customInstall, "settings.json", "{}");

        var innoProgram = new InstalledProgram
        {
            Name = productName,
            Publisher = publisher,
            RegistryPath = $@"HKEY_CURRENT_USER\{UninstallRoot}\{productName}_is1",
            RegistryKeyName = $"{productName}_is1",
            InnoAppPath = customInstall,
            UninstallString = $"\"{unins}\"",
            Kind = ProgramKind.InnoSetup,
            Technologies = InstallerTechnology.InnoSetup | InstallerTechnology.PerUser,
        };
        using var legacyReg = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, legacyReg, new FakeQuarantineService(), _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([innoProgram], default));
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

        Assert.Contains(review.Items, item => item.Location == exe && item.Policy?.Classification == ResiduePolicyClass.Exclusive);
        Assert.Contains(review.Items, item => item.Location == unins && item.Policy?.Classification == ResiduePolicyClass.Review);
        Assert.Contains(review.Items, item => item.Location == config && item.Policy?.Classification == ResiduePolicyClass.AppData);

        // Negative: WiX Package Cache bootstrapper never pulls Package Cache into product roots.
        var cacheDir = Folder(_env.ProgramData, "Package Cache", "{11111111-2222-3333-4444-555555555555}");
        var bundleExe = Write(cacheDir, "setup.exe", "wix-bundle");
        var wixProgram = new InstalledProgram
        {
            Name = "WixOnlyApp",
            RegistryPath = $@"HKEY_LOCAL_MACHINE\{UninstallRoot}\WixOnlyApp",
            RegistryKeyName = "WixOnlyApp",
            UninstallString = $"\"{bundleExe}\" /uninstall /quiet",
            BundleCachePath = bundleExe,
            Technologies = InstallerTechnology.Wix | InstallerTechnology.PerMachine,
        };
        var wixTarget = Assert.Single(await scanner.CaptureAsync([wixProgram], default));
        var wixReview = await scanner.ScanAsync(wixTarget, new FakeProgramInventory(), default);
        Assert.DoesNotContain(wixReview.Items, item => item.Location.Contains("Package Cache", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(wixReview.Items.Concat(wixReview.NonEligibleItems),
            item => item.Location.Equals(cacheDir, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SparseArpMetadataRecoversProductViaConfigurationAndAppPathsFallbacks()
    {
        // The scanner also sees real processes. Use the test assembly's identity for the fixture.
        var templatePe = typeof(Rc27Stage08FallbacksTests).Assembly.Location;
        var peInfo = FileVersionInfo.GetVersionInfo(templatePe);
        var productName = Assert.IsType<string>(peInfo.ProductName);
        var compactExeName = productName.Replace(" ", "") + ".exe";

        var customDir = Folder(_env.Root, "SparseInstall", productName);
        var exe = Path.Combine(customDir, compactExeName);
        File.Copy(templatePe, exe);

        using var legacyReg = new FakeResidueRegistryReader();
        legacyReg.Add(ResidueRegistryHive.LocalMachine,
            $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{compactExeName}",
            new Dictionary<string, string> { [""] = $"\"{exe}\"" });
        legacyReg.Add(ResidueRegistryHive.CurrentUser, $@"SOFTWARE\{productName}",
            new Dictionary<string, string> { ["InstallPath"] = customDir });

        // ARP has NO InstallLocation, NO Publisher, NO DisplayIcon, NO UninstallString, NO QuietUninstallString, NO ProductCode.
        var sparseProgram = new InstalledProgram
        {
            Name = productName,
            RegistryPath = $@"HKEY_CURRENT_USER\{UninstallRoot}\SparseOnly",
            RegistryKeyName = "SparseOnly",
        };
        var scanner = new PostUninstallResidues(_env.Rules, legacyReg, new FakeQuarantineService(), _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([sparseProgram], default));
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

        Assert.Contains(target.IdentitySnapshot!.Observations, o => o.Source == ResidueIdentitySource.AppPaths && o.Location == exe);
        Assert.Contains(target.IdentitySnapshot!.Observations, o => o.Source == ResidueIdentitySource.Configuration && o.Location == customDir);
        Assert.Contains(review.Items, item => item.Location == exe && item.Policy?.Classification == ResiduePolicyClass.Exclusive);
    }

    [HkcuKtmFact]
    public async Task OrphanArpRealHkcuEntryRequiresIndividualConsentDeletesTransactionallyAndRestoresAllNativeTypes()
    {
        var keyName = "WinCoreStage08Orphan_" + Guid.NewGuid().ToString("N");
        var subPath = $@"{UninstallRoot}\{keyName}";
        var fullLogical = $@"HKEY_CURRENT_USER\{subPath}";
        var absentDir = Path.Combine(_env.Local, "AbsentOrphan_" + Guid.NewGuid().ToString("N"));
        var absentUninst = Path.Combine(absentDir, "uninstall.exe");
        var absentIcon = Path.Combine(absentDir, "OrphanApp.exe");

        using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default))
        using (var created = baseKey.CreateSubKey(subPath, writable: true)!)
        {
            created.SetValue("DisplayName", "WinCore Orphan Test App", RegistryValueKind.String);
            created.SetValue("DisplayVersion", "3.1.0", RegistryValueKind.String);
            created.SetValue("Publisher", "WinCore Test Lab", RegistryValueKind.String);
            created.SetValue("InstallLocation", absentDir, RegistryValueKind.String);
            created.SetValue("UninstallString", $"\"{absentUninst}\" /S", RegistryValueKind.String);
            created.SetValue("DisplayIcon", absentIcon, RegistryValueKind.ExpandString);
            created.SetValue("EstimatedSize", 2048, RegistryValueKind.DWord);
            created.SetValue("NoModify", 1, RegistryValueKind.DWord);
        }

        try
        {
            var program = new InstalledProgram
            {
                Name = "WinCore Orphan Test App",
                DisplayVersion = "3.1.0",
                Publisher = "WinCore Test Lab",
                InstallLocation = absentDir,
                UninstallString = $"\"{absentUninst}\" /S",
                DisplayIconRegistration = absentIcon,
                RegistryPath = fullLogical,
                RegistryKeyName = keyName,
                Is64Bit = true,
                Kind = ProgramKind.Nsis,
            };

            using var winReg = new WindowsResidueRegistry();
            var scanner = new PostUninstallResidues(_env.Rules, winReg, null,
                p => Registry.CurrentUser.OpenSubKey(subPath) is not null,
                registryInvestigationReader: new WindowsRegistryInvestigationReader());
            var target = Assert.Single(await scanner.CaptureAsync([program], default));
            var liveInventory = new FakeProgramInventory(program);
            var review = await scanner.ScanAsync(target, liveInventory, default);

            Assert.True(review.OrphanArpVerified);
            Assert.False(review.AbsenceVerified);
            var orphanItem = Assert.Single(review.Items, item => item.Location.Equals(fullLogical, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(ResiduePolicyClass.Review, orphanItem.Policy?.Classification);
            Assert.Equal(ResiduePolicyReason.OrphanArp, orphanItem.Policy?.Reason);
            Assert.False(orphanItem.Policy?.CanSelectInBulk);
            Assert.True(orphanItem.Policy?.RequiresAdditionalConsent);

            var journal = new SelectiveResidueJournal(Path.Combine(_env.Root, "OrphanJournal"), null);
            var executor = new SelectiveResidueExecution(journal, _env.Rules, new ResidueRegistryMutation(_env.Rules),
                new FakeHistoryService(), (_, _) => Registry.CurrentUser.OpenSubKey(subPath) is null);
            Assert.Null(executor.UnsupportedReason(orphanItem, target));

            var report = await executor.ExecuteAsync([new(target, orphanItem, ConsentGranted: true)],
                (t, ct) => scanner.ScanAsync(t, liveInventory, ct),
                (_, _, _) => throw new InvalidOperationException(), _ => { }, default);
            Assert.True(report.IsFullSuccess, string.Join(" | ", report.Results.Select(r => r.Message)));
            Assert.Null(Registry.CurrentUser.OpenSubKey(subPath));

            var receipt = Assert.Single(executor.GetReceipts());
            Assert.True(executor.IsRecoverable(receipt));

            // Collision blocks restore without overwriting.
            using (var conflict = Registry.CurrentUser.CreateSubKey(subPath, writable: true)!)
                conflict.SetValue("DisplayName", "Reinstalled App");
            Assert.Equal(QuarantineRestoreStatus.ConflictDestinationExists, executor.Restore(receipt.Id, default).Status);
            Registry.CurrentUser.DeleteSubKey(subPath);

            // Restore recreates all native types (REG_SZ, REG_EXPAND_SZ, REG_DWORD).
            var restored = executor.Restore(receipt.Id, default);
            Assert.Equal(QuarantineRestoreStatus.Restored, restored.Status);
            using var reopened = Registry.CurrentUser.OpenSubKey(subPath)!;
            Assert.Equal("WinCore Orphan Test App", reopened.GetValue("DisplayName"));
            Assert.Equal(RegistryValueKind.ExpandString, reopened.GetValueKind("DisplayIcon"));
            Assert.Equal(2048, reopened.GetValue("EstimatedSize"));
            Assert.Equal(1, reopened.GetValue("NoModify"));
        }
        finally
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(subPath, throwOnMissingSubKey: false); } catch { }
        }
    }

    [Theory]
    [InlineData("hklm-64-orphan", true)]
    [InlineData("hklm-32-orphan", true)]
    [InlineData("hklm-unprotected-key", false)]
    [InlineData("uninstaller-still-exists", false)]
    [InlineData("partial-install-files-present", false)]
    [InlineData("repair-modifypath-exists", false)]
    [InlineData("msi-still-installed", false)]
    [InlineData("msi-absent-orphan", true)]
    [InlineData("wix-bundle-cache-exists", false)]
    [InlineData("system-component", false)]
    [InlineData("no-remove", false)]
    [InlineData("volume-offline", false)]
    [InlineData("circular-no-paths", false)]
    [InlineData("other-live-version-installed", false)]
    public async Task OrphanArpMatrixEnforcesIndependentProofAcrossViewsAndPreservesValidInstallations(string scenario, bool expectedEligible)
    {
        var sid = WindowsSessionCapabilities.CurrentUserSid();
        var fixture = new Rc27RegistryInvestigationTests.RegistryFixture(true, sid);
        var is32 = scenario == "hklm-32-orphan";
        var view = is32 ? RegistryInvestigationView.Registry32 : RegistryInvestigationView.Registry64;
        var keyName = scenario == "msi-still-installed" || scenario == "msi-absent-orphan"
            ? "{ACE5943E-14B8-40F2-B103-F4754EF82193}" : "OrphanMatrixApp";
        var subPath = $@"{UninstallRoot}\{keyName}";
        var absentDir = Path.Combine(_env.ProgramFiles, "AbsentMatrix_" + scenario);
        var absentExe = Path.Combine(absentDir, "unins000.exe");
        var msiCode = Guid.Parse("{ACE5943E-14B8-40F2-B103-F4754EF82193}");

        var values = new List<RegistryInvestigationValue>
        {
            Val("DisplayName", "Matrix App"),
            Val("Publisher", "Matrix Labs"),
        };

        if (scenario == "uninstaller-still-exists")
        {
            Directory.CreateDirectory(absentDir);
            File.WriteAllText(absentExe, "live-uninstaller");
            values.Add(Val("InstallLocation", absentDir));
            values.Add(Val("UninstallString", $"\"{absentExe}\""));
        }
        else if (scenario == "partial-install-files-present")
        {
            Directory.CreateDirectory(absentDir);
            File.WriteAllText(Path.Combine(absentDir, "core.dll"), "still-present");
            values.Add(Val("InstallLocation", absentDir));
            values.Add(Val("UninstallString", $"\"{absentExe}\""));
        }
        else if (scenario == "repair-modifypath-exists")
        {
            var repairExe = Write(Folder(_env.ProgramFiles, "RepairTool_" + scenario), "repair.exe", "repair");
            values.Add(Val("InstallLocation", absentDir));
            values.Add(Val("UninstallString", $"\"{absentExe}\""));
            values.Add(Val("ModifyPath", $"\"{repairExe}\" /repair"));
        }
        else if (scenario is "msi-still-installed" or "msi-absent-orphan")
        {
            values.Add(DwordVal("WindowsInstaller", 1));
            values.Add(Val("InstallLocation", absentDir));
            values.Add(Val("UninstallString", $"MsiExec.exe /X{msiCode:B}"));
        }
        else if (scenario == "wix-bundle-cache-exists")
        {
            var cache = Write(Folder(_env.ProgramData, "Package Cache", "{11111111-1111-1111-1111-111111111111}"), "bundle.exe", "wix");
            values.Add(Val("InstallLocation", absentDir));
            values.Add(Val("UninstallString", $"\"{absentExe}\""));
            values.Add(Val("BundleCachePath", cache));
        }
        else if (scenario == "circular-no-paths")
        {
            // No InstallLocation, no UninstallString, no DisplayIcon -> cannot prove orphanhood.
        }
        else
        {
            values.Add(Val("InstallLocation", absentDir));
            values.Add(Val("UninstallString", $"\"{absentExe}\""));
            if (scenario == "system-component") values.Add(DwordVal("SystemComponent", 1));
            if (scenario == "no-remove") values.Add(DwordVal("NoRemove", 1));
        }

        fixture.Add(true, view, subPath, values.ToArray());

        var program = new InstalledProgram
        {
            Name = "Matrix App",
            Publisher = "Matrix Labs",
            InstallLocation = scenario == "circular-no-paths" ? string.Empty : absentDir,
            UninstallString = scenario == "circular-no-paths" ? string.Empty : $"\"{absentExe}\"",
            RegistryPath = $@"HKEY_LOCAL_MACHINE\{subPath}",
            RegistryKeyName = keyName,
            Is64Bit = !is32,
            Kind = scenario is "msi-still-installed" or "msi-absent-orphan" ? ProgramKind.Msi : ProgramKind.Executable,
            MsiProductCode = scenario is "msi-still-installed" or "msi-absent-orphan" ? msiCode : Guid.Empty,
            MsiContext = scenario is "msi-still-installed" or "msi-absent-orphan" ? WindowsMsiInventory.Machine : 0,
        };

        var livePrograms = new List<InstalledProgram> { program };
        if (scenario == "other-live-version-installed")
        {
            livePrograms.Add(new InstalledProgram
            {
                Name = "Matrix App 2.0",
                RegistryPath = $@"HKEY_LOCAL_MACHINE\{UninstallRoot}\MatrixAppV2",
                RegistryKeyName = "MatrixAppV2",
                Is64Bit = true,
            });
        }

        var verifier = new OrphanArpVerifier(
            _env.Rules,
            isMsiProductInstalled: (_, _) => scenario == "msi-absent-orphan" ? false : true,
            readMsiProperty: (_, _) => null,
            isProtectedMachineKey: (_, _) => scenario != "hklm-unprotected-key",
            isVolumeAvailable: _ => scenario != "volume-offline");

        using var legacyReg = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, legacyReg, null, _ => true,
            registryInvestigationReader: fixture, orphanArpVerifier: verifier);
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(livePrograms.ToArray()), default);

        if (expectedEligible)
        {
            Assert.True(review.OrphanArpVerified, $"Expected orphan ARP eligible for {scenario}");
            var item = Assert.Single(review.Items, i => i.Location.Equals($@"HKEY_LOCAL_MACHINE\{subPath}", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(ResiduePolicyClass.Review, item.Policy?.Classification);
            Assert.Equal(ResiduePolicyReason.OrphanArp, item.Policy?.Reason);
            Assert.Equal(view, item.RegistryInvestigation?.Scope.View);
        }
        else
        {
            Assert.Empty(review.Items);
            Assert.False(review.OrphanArpVerified);
        }
    }

    [Fact]
    public async Task HistoricalMachineSupportsMachineRegistryAnchorWithoutAppPathsAndOrphanArpAnchor()
    {
        var template = typeof(Rc27Stage08FallbacksTests).Assembly.Location;
        var metadata = FileVersionInfo.GetVersionInfo(template);
        var product = Assert.IsType<string>(metadata.ProductName);
        var executable = product.Replace(" ", "") + ".exe";
        var folder = Folder(_env.ProgramFilesX86, product);
        var image = Path.Combine(folder, executable);
        File.Copy(template, image);
        var publisher = Assert.IsType<string>(metadata.CompanyName);
        using var imgH = ResidueFileGuard.OpenCleanupFile(image, deleting: false);
        var fileId = ResidueFileGuard.ReadCleanupIdentity(imgH, image)!.Value;
        using var dirH = ResidueFileGuard.OpenCleanupFile(folder, deleting: false);
        var dirId = ResidueFileGuard.ReadCleanupDirectoryIdentity(dirH, folder)!.Value;
        imgH.Dispose();
        dirH.Dispose();

        // Anchor Type 2: Signed image + protected HKLM SOFTWARE\<Publisher>\<Product> (NO App Paths!).
        var regAnchor = new HistoricalMachineAnchor(
            image, fileId, dirId, "verified-digest",
            $@"SOFTWARE\{publisher}\{product}",
            $@"\REGISTRY\MACHINE\SOFTWARE\WOW6432Node\{publisher}\{product}",
            RegistryInvestigationView.Registry32, 42, "verified-ref",
            new(product, publisher, executable, Path.GetFileNameWithoutExtension(executable), "1.0"),
            HistoricalAnchorKind.SignedImageWithMachineRegistry, folder, publisher);

        var hint = new ResidueIdentitySnapshot(
            ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(), DateTimeOffset.UtcNow.AddDays(-2),
            WindowsSessionCapabilities.CurrentUserSid(), product, publisher, "1.0", true, Guid.Empty, 0,
            [
                new(ResidueIdentitySource.Arp, ResidueIdentityKind.RegistryKey, $@"HKLM\{UninstallRoot}\vMixLike") { Is64BitView = false },
                new(ResidueIdentitySource.ExecutableMetadata, ResidueIdentityKind.Executable, image),
            ], []);
        var target = PostUninstallResidues.ReconstructHistoricalTarget(hint, p => p == image ? regAnchor : null,
            WindowsSessionCapabilities.CurrentUserSid(), DateTimeOffset.UtcNow, default);
        Assert.NotNull(target);
        Assert.Equal(HistoricalAnchorKind.SignedImageWithMachineRegistry, target!.HistoricalAnchor?.Kind);

        using var legacyReg = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, legacyReg, null, _ => false, historicalAnchorForTest: _ => regAnchor);
        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
        Assert.Single(review.Items, i => i.Location == image);

        // Anchor Type 3: Historical orphan HKLM 32-bit ARP with zero files remaining.
        var sid = WindowsSessionCapabilities.CurrentUserSid();
        var fixture = new Rc27RegistryInvestigationTests.RegistryFixture(true, sid);
        var absentDir = Path.Combine(_env.ProgramFilesX86, "GoneHistoricalApp");
        var absentUnins = Path.Combine(absentDir, "unins000.exe");
        var arpPath = $@"{UninstallRoot}\GoneHistoricalApp";
        fixture.Add(true, RegistryInvestigationView.Registry32, arpPath,
            Val("DisplayName", "Gone Historical App"),
            Val("Publisher", "Old Vendor"),
            Val("DisplayVersion", "1.4"),
            Val("InstallLocation", absentDir),
            Val("UninstallString", $"\"{absentUnins}\""));
        var verifier = new OrphanArpVerifier(_env.Rules, isProtectedMachineKey: (_, _) => true, isVolumeAvailable: _ => true);
        var arpScanner = new PostUninstallResidues(_env.Rules, legacyReg, null, _ => true,
            registryInvestigationReader: fixture, orphanArpVerifier: verifier);
        var arpTarget = await arpScanner.TryReconstructHistoricalOrphanArpTargetAsync(
            new InstalledProgram { Name = "Gone Historical App", Publisher = "Old Vendor" },
            new FakeProgramInventory(new InstalledProgram
            {
                Name = "Gone Historical App", RegistryPath = $@"HKEY_LOCAL_MACHINE\{arpPath}",
                RegistryKeyName = "GoneHistoricalApp", Is64Bit = false,
            }), default);
        Assert.NotNull(arpTarget);
        Assert.Equal(HistoricalAnchorKind.OrphanMachineArp, arpTarget!.HistoricalAnchor?.Kind);
        var arpReview = await arpScanner.ScanAsync(arpTarget, new FakeProgramInventory(arpTarget.Program), default);
        Assert.True(arpReview.OrphanArpVerified);
        var arpItem = Assert.Single(arpReview.Items);
        Assert.Equal(ResiduePolicyReason.OrphanArp, arpItem.Policy?.Reason);
    }

    [Fact]
    public async Task HistoricalUserScopeReviewsCorroboratedElectronProfileWithoutTouchingMachinePaths()
    {
        if (Environment.IsPrivilegedProcess) return;
        var install = Folder(_env.Local, "Programs", "streamlabs-hist");
        var unins = Write(install, "Uninstall Streamlabs Hist.exe", "nsis");
        var asar = Path.Combine(Folder(install, "resources"), "app.asar");
        WriteAsar(asar, """{"name":"slobs-hist","productName":"Streamlabs Hist"}""");
        var prefs = Write(Folder(_env.Roaming, "slobs-hist"), "preferences.json", "{}");

        using var legacyReg = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, legacyReg, new FakeQuarantineService(), _ => false);
        var review = await scanner.ReviewHistoricalUserAsync(new InstalledProgram
        {
            Name = "Streamlabs Hist",
            InstallLocation = install,
            UninstallString = $"\"{unins}\"",
        }, new FakeProgramInventory(), default);

        Assert.NotNull(review);
        Assert.True(review!.AbsenceVerified);
        Assert.Contains(review.Items, item => item.Location == prefs && item.Policy?.Classification == ResiduePolicyClass.AppData);
        Assert.DoesNotContain(review.Items, item => _env.Rules.IsMachineCleanupPath(item.Location));

        // Negative: Machine path is strictly rejected by user-scope historical review.
        var machineDir = Folder(_env.ProgramFiles, "MachineApp");
        Write(machineDir, "app.exe", "x");
        var rejected = await scanner.ReviewHistoricalUserAsync(new InstalledProgram
        {
            Name = "MachineApp",
            InstallLocation = machineDir,
        }, new FakeProgramInventory(), default);
        Assert.Null(rejected);
    }

    [Fact]
    public async Task MsixAbsenceIsVerifiedAndReanalysisClearsStaleTransientLimitation()
    {
        var msix = new InstalledProgram
        {
            Name = "Store Mixer",
            Kind = ProgramKind.StoreApp,
            OptionalPackageFamily = "Studio.Mixer_123456789abcd",
            OptionalPackageFullName = "Studio.Mixer_1.0.0.0_x64__123456789abcd",
        };
        using var legacyReg = new FakeResidueRegistryReader();
        var scanner = new PostUninstallResidues(_env.Rules, legacyReg, null, _ => false);
        var target = Assert.Single(await scanner.CaptureAsync([msix], default));
        var absentReview = await scanner.ScanAsync(target, new FakeProgramInventory(), default);
        Assert.True(absentReview.AbsenceVerified);

        var installedReview = await scanner.ScanAsync(target, new FakeProgramInventory(msix), default);
        Assert.False(installedReview.AbsenceVerified);

        // Intersect clears stale transient limitation when fresh reanalysis completes cleanly.
        var priorWithTransientLimit = absentReview with { Limitation = "Uninstaller.Residue.Limit" };
        var reanalyzed = priorWithTransientLimit.Intersect(absentReview);
        Assert.Null(reanalyzed.Limitation);
    }

    [Fact]
    public void Stage08LocalizationKeysExistAndDifferInPtBrAndEnUs()
    {
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        var en = CultureInfo.GetCultureInfo("en-US");
        foreach (var key in new[] { "Uninstaller.RegistryDiscovery.Basis.OrphanArp", "Uninstaller.Ownership.Reason.OrphanArp" })
        {
            var ptText = LocalizationService.Resources.GetString(key, pt);
            var enText = LocalizationService.Resources.GetString(key, en);
            Assert.False(string.IsNullOrWhiteSpace(ptText));
            Assert.False(string.IsNullOrWhiteSpace(enText));
            Assert.NotEqual(ptText, enText);
        }
    }

    private static string Folder(params string[] parts) => Directory.CreateDirectory(Path.Combine(parts)).FullName;

    private static string Write(string parent, string name, string content)
    {
        var path = Path.Combine(parent, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static void WriteAsar(string path, string packageJson)
    {
        var body = Encoding.UTF8.GetBytes(packageJson);
        var headerJson = Encoding.UTF8.GetBytes("{\"files\":{\"package.json\":{\"size\":" + body.Length + ",\"offset\":\"0\"}}}");
        var paddedHeaderLen = (headerJson.Length + 3) & ~3;
        var headerPayloadSize = 4 + paddedHeaderLen;
        var headerPickleSize = 4 + headerPayloadSize;
        var buffer = new byte[8 + headerPickleSize + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(0, 4), 4u);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4, 4), (uint)headerPickleSize);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8, 4), (uint)headerPayloadSize);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(12, 4), (uint)headerJson.Length);
        headerJson.CopyTo(buffer.AsSpan(16));
        body.CopyTo(buffer.AsSpan(8 + headerPickleSize));
        File.WriteAllBytes(path, buffer);
    }

    private static RegistryInvestigationValue Val(string name, string value)
    {
        var bytes = Encoding.Unicode.GetBytes(value + "\0");
        return new(name, 1, [value], Fingerprint: Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private static RegistryInvestigationValue DwordVal(string name, int value)
    {
        var bytes = BitConverter.GetBytes(value);
        return new(name, 4, [], value, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private sealed class FakeUninstallView(IReadOnlyList<IUninstallRegistryKey> keys) : IUninstallRegistryView
    {
        public IReadOnlyList<IUninstallRegistryKey> GetUninstallKeys() => keys;
        public bool KeyExists(string hiveName, string subKeyPath, bool is64BitView) => false;
        public void Dispose() { }
    }

    private sealed class FakeUninstallKey(string keyName, string fullName, bool is64Bit, Dictionary<string, object> values) : IUninstallRegistryKey
    {
        public string KeyName => keyName;
        public string FullName => fullName;
        public bool Is64BitView => is64Bit;
        public string Origin => is64Bit ? "Registro (64 bits)" : "Registro (32 bits)";
        public string? GetString(string valueName) => values.TryGetValue(valueName, out var v) ? v as string : null;
        public int GetInt(string valueName, int fallback = 0) => values.TryGetValue(valueName, out var v) ? Convert.ToInt32(v) : fallback;
        public IReadOnlyList<string> GetValueNames() => values.Keys.ToArray();
        public void Dispose() { }
    }

    public void Dispose() => _env.Dispose();
}
