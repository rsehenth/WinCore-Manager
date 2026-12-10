using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed class PostRc24Etapa4ResidueTests : IDisposable
{
    private const string Product = "Orion Editor";
    private const string Publisher = "Northwind Labs";
    private const string Software = @"SOFTWARE\Orion Editor";
    private const string Run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RunOnce = @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce";
    private readonly ResidueTestEnvironment _paths = new("post-rc24-etapa4");
    private readonly FakeResidueRegistryReader _registry = new();

    private string Location => Path.Combine(_paths.Local, "Programs", Product);
    private string Executable => Path.Combine(Location, Product + ".exe");

    private InstalledProgram Program(bool includeLocation = true) => new()
    {
        Name = Product, Publisher = Publisher, Kind = ProgramKind.Msi, Is64Bit = true,
        MsiProductCode = new("19957e26-4090-4f70-82f9-fb9f99bd002a"),
        RegistryPath = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Orion Editor",
        InstallLocation = includeLocation ? Location : "", DisplayIconRegistration = Executable,
    };

    private PostUninstallResidues Scanner(params PostUninstallShortcutRoot[] shortcuts) =>
        new(_paths.Rules, _registry, new FakeQuarantineService(), _ => false, shortcutRoots: shortcuts);

    private void CreateExecutable()
    {
        Directory.CreateDirectory(Location);
        File.WriteAllText(Executable, "Synthetic fixture. This file is never executed.");
    }

    [Fact]
    public async Task Extra_directories_preserve_user_data_and_machine_components_without_install_location()
    {
        var roaming = Directory.CreateDirectory(Path.Combine(_paths.Roaming, Publisher, Product)).FullName;
        var localLow = Directory.CreateDirectory(Path.Combine(_paths.Rules.UserProfile, "AppData", "LocalLow", Product)).FullName;
        var machine = Directory.CreateDirectory(Path.Combine(_paths.ProgramData, Product)).FullName;
        var other = Directory.CreateDirectory(Path.Combine(_paths.ProgramFiles, Product + " Plus")).FullName;
        var file = Path.Combine(roaming, "Personal.project");
        File.WriteAllText(file, "fixture document");
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([Program(includeLocation: false)], default));
        var review = scanner.Scan(target, [], default);

        Assert.Empty(review.Items);
        Assert.Equal(new[] { roaming, localLow, machine }, review.NonEligibleItems.Select(item => item.Location));
        Assert.All(review.NonEligibleItems, item =>
        {
            Assert.Equal(ResidueConfidence.Protected, item.Confidence);
            Assert.True(item.Justifications.Count >= 2);
            Assert.False(item.IsEligibleForCleanup);
        });
        Assert.True(File.Exists(file));
        Assert.True(Directory.Exists(other));
    }

    [Theory]
    [InlineData("created", ResidueConfidence.Medium)]
    [InlineData("changed", ResidueConfidence.Medium)]
    [InlineData("foreign-path", ResidueConfidence.Low)]
    [InlineData("user-data", ResidueConfidence.Low)]
    public async Task Registry_requires_consistent_exclusive_evidence_before_and_after_uninstall(string scenario, ResidueConfidence confidence)
    {
        var program = Program();
        if (scenario != "created")
            AddKey(new Dictionary<string, string> { ["ProductCode"] = program.MsiProductCode.ToString() });
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([program], default));

        AddKey(new Dictionary<string, string> { ["ProductCode"] = program.MsiProductCode.ToString() });
        if (scenario == "changed") AddKey(new Dictionary<string, string> { ["InstallPath"] = Location });
        if (scenario == "foreign-path") AddKey(new Dictionary<string, string> { ["InstallPath"] = _paths.AppBase });
        if (scenario == "user-data") AddKey(new Dictionary<string, string> { ["RecentFile"] = @"D:\Documents\Private.project" });
        var review = scanner.Scan(target, [], default);

        Assert.Empty(review.Items);
        var candidate = Assert.Single(review.NonEligibleItems);
        Assert.Equal(confidence, candidate.Confidence);
        Assert.False(candidate.IsEligibleForCleanup);
        Assert.True(_registry.KeyExists(ResidueRegistryHive.CurrentUser, Software, true));

        void AddKey(Dictionary<string, string> values) => _registry.Add(ResidueRegistryHive.CurrentUser, Software, values);
    }

    [Fact]
    public async Task User_key_can_be_reviewed_while_identically_named_machine_keys_stay_protected()
    {
        var program = Program();
        var values = new Dictionary<string, string> { ["ProductCode"] = program.MsiProductCode.ToString(), ["InstallDir"] = Location };
        _registry.Add(ResidueRegistryHive.CurrentUser, Software, values);
        _registry.Add(ResidueRegistryHive.LocalMachine, Software, values);
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([program], default));
        var review = scanner.Scan(target, [], default);

        var eligible = Assert.Single(review.Items);
        Assert.Equal(@"HKEY_CURRENT_USER\" + Software, eligible.Location);
        Assert.True(eligible.IsEligibleForCleanup);
        Assert.Equal(Environment.Is64BitOperatingSystem ? 2 : 1, review.NonEligibleItems.Count);
        Assert.All(review.NonEligibleItems, item =>
        {
            Assert.Equal(@"HKEY_LOCAL_MACHINE\" + Software, item.Location);
            Assert.Equal(ResidueConfidence.Protected, item.Confidence);
            Assert.False(item.IsEligibleForCleanup);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Another_app_icon_or_quiet_command_preserves_shared_installation(bool icon)
    {
        CreateExecutable();
        var program = Program();
        var other = new InstalledProgram
        {
            Name = "Different product", DisplayIconRegistration = icon ? Executable : "",
            QuietUninstallString = icon ? "" : $"\"{Path.Combine(Location, "companion.exe")}\" /quiet",
        };
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([program], default)) with
        {
            InventoryBeforeUninstall = [program, other],
        };
        var review = scanner.Scan(target, [], default);

        Assert.Empty(review.Items);
        var candidate = Assert.Single(review.NonEligibleItems);
        Assert.Equal(Location, candidate.Location);
        Assert.Contains(LocalizationService.Source("Uninstaller.Residue.SharedEvidence"), candidate.Justifications);
    }

    [Fact]
    public async Task Run_references_are_read_only_and_block_executable_during_revalidation()
    {
        CreateExecutable();
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([Program()], default));
        var preview = scanner.Scan(target, [], default);
        Assert.Equal(Executable, Assert.Single(preview.Items).Location);

        _registry.Add(ResidueRegistryHive.CurrentUser, Run, new Dictionary<string, string>
        {
            [Product] = "\"C:\\Tools\\NotOrion.exe\"",
            ["Indirect"] = $"cmd.exe /c \"{Executable}\"",
            ["Ambiguous"] = Executable + " /start",
        });
        _registry.Add(ResidueRegistryHive.CurrentUser, RunOnce, new Dictionary<string, string>
        {
            ["Launch helper"] = $"\"{Executable}\" /start",
        });
        var review = scanner.Scan(target, [], default);

        Assert.Empty(preview.Intersect(review).Items);
        var entry = Assert.Single(review.NonEligibleItems, item => item.Category == ResidueCategory.RegistryValue);
        Assert.Equal("Launch helper", entry.ValueName);
        var row = new ResidueItemRow(entry, postUninstall: true) { IsSelected = true };
        Assert.Contains("Launch helper", row.Location, StringComparison.Ordinal);
        Assert.False(row.CanSelect);
        Assert.False(row.IsSelected);
        Assert.Contains(review.NonEligibleItems, item => item.Location == Executable && item.Confidence == ResidueConfidence.Protected);
        Assert.True(File.Exists(Executable));
    }

    [Fact]
    public async Task Startup_probe_failure_preserves_the_executable_and_surfaces_partial_analysis()
    {
        CreateExecutable();
        _registry.Add(ResidueRegistryHive.CurrentUser, Run);
        _registry.UnreadableKeys.Add(Run);
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([Program()], default));
        var review = scanner.Scan(target, [], default);

        Assert.Empty(review.Items);
        Assert.Equal("Uninstaller.Residue.ReadError", review.Limitation);
        Assert.Contains(review.NonEligibleItems, item => item.Location == Executable && !item.IsEligibleForCleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Real_shortcut_is_reported_by_direct_destination_with_or_without_target_file(bool removed)
    {
        CreateExecutable();
        var directory = Directory.CreateDirectory(Path.Combine(_paths.Root, "Shortcuts")).FullName;
        var destination = Directory.CreateDirectory(Path.Combine(directory, Product)).FullName;
        var match = Path.Combine(destination, "Open editor.lnk");
        var unrelated = Path.Combine(directory, Product + ".lnk");
        var other = Path.Combine(Location, "Other.exe");
        File.WriteAllText(other, "Other app");
        await StartupInventory.RunOnSta(() =>
        {
            CreateShortcut(match, Executable);
            CreateShortcut(unrelated, other);
            return true;
        }, default);
        var scanner = Scanner(new PostUninstallShortcutRoot(directory, "Uninstaller.Residue.StartMenuSource"));
        var target = Assert.Single(await scanner.CaptureAsync([Program(includeLocation: false)], default));
        if (removed) File.Delete(Executable);

        var review = await scanner.ScanAsync(target, new FakeProgramInventory(), default);

        var shortcut = Assert.Single(review.NonEligibleItems, item => item.Location.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(match, shortcut.Location);
        Assert.Equal(ResidueConfidence.Protected, shortcut.Confidence);
        Assert.Empty(review.Items);
        Assert.Equal(!removed, review.NonEligibleItems.Any(item => item.Location == Executable && item.Confidence == ResidueConfidence.Protected));
        Assert.True(File.Exists(unrelated));
    }

    [Fact]
    public async Task Cancel_during_expanded_scan_propagates_instead_of_reporting_no_residues()
    {
        var scanner = Scanner();
        var target = Assert.Single(await scanner.CaptureAsync([Program()], default));
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scanner.ScanAsync(target, new FakeProgramInventory(),
            progress =>
            {
                if (progress.Phase == ResidueScanPhase.Files) cancellation.Cancel();
            }, cancellation.Token));
    }

    private static void CreateShortcut(string path, string target)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        try
        {
            dynamic shortcut = shell.CreateShortcut(path);
            try
            {
                shortcut.TargetPath = target;
                shortcut.Save();
            }
            finally { Marshal.ReleaseComObject(shortcut); }
        }
        finally { Marshal.ReleaseComObject(shell); }
    }

    public void Dispose() => _paths.Dispose();
}
