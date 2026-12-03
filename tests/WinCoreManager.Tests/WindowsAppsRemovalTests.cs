using System.Security.Cryptography;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.Views;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class WindowsAppsRemovalTests
{
    private const string Family = "Microsoft.WindowsCalculator_8wekyb3d8bbwe";
    private const string FullName = "Microsoft.WindowsCalculator_11.1.0.0_x64__8wekyb3d8bbwe";
    private const string Bundle = "Microsoft.WindowsCalculator_2021.1.0.0_neutral_~_8wekyb3d8bbwe";
    private const string Sid = "S-1-5-21-1-2-3-1001";

    [Theory]
    [InlineData(Family + "!App", true)]
    [InlineData(Family + "!Microsoft.WindowsCalculator", true)]
    [InlineData("Microsoft.Paint_8wekyb3d8bbwe!App", false)]
    [InlineData(Family + "!..\\file", false)]
    [InlineData(Family + "!App!Other", false)]
    [InlineData(null, false)]
    public void App_icon_requires_an_exact_package_application_identity(string? identity, bool expected) =>
        Assert.Equal(expected, WindowsAppIcon.IsPackageApplication(Family, identity));

    [Fact]
    public async Task Installed_windows_apps_have_real_icons_when_read_only_probe_is_enabled()
    {
        if (Environment.GetEnvironmentVariable("WINCORE_PROBE_WINDOWS_APP_ICONS") != "1") return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var inventory = await OfficialAppx.ReadAsync(deadline.Token);
        Assert.NotNull(inventory);
        var apps = OptionalWindowsApps.Describe(inventory).Where(app => app.Current).ToArray();
        Assert.NotEmpty(apps);
        var missing = new List<string>();
        var images = new HashSet<string>();
        foreach (var app in apps)
        {
            var presentation = new WindowsAppPresentation(app, OptionalWindowsApps.Find(app.Family)!, WindowsAppScope.CurrentUser);
            var bitmap = await presentation.IconLoader(deadline.Token);
            if (bitmap is null) { missing.Add(app.Family); continue; }
            Assert.True(bitmap.IsFrozen);
            var stride = (bitmap.PixelWidth * bitmap.Format.BitsPerPixel + 7) / 8;
            var pixels = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyPixels(pixels, stride, 0);
            images.Add(Convert.ToHexString(SHA256.HashData(pixels)));
        }
        Console.WriteLine($"Windows app icons resolved: {apps.Length - missing.Count}/{apps.Length}, {images.Count} distinct images");
        Assert.True(missing.Count == 0, string.Join(", ", missing));
        Assert.Equal(apps.Length, images.Count);
    }

    private const string FakePlatform = """

        $ErrorActionPreference = 'Stop'
        # Load utility commands explicitly before installing the fake deployment cmdlets.
        $PSModuleAutoLoadingPreference = 'None'
        Import-Module Microsoft.PowerShell.Utility
        Import-Module Microsoft.PowerShell.Management

        $main = [pscustomobject]@{
            PackageFamilyName = 'Microsoft.WindowsCalculator_8wekyb3d8bbwe'
            PackageFullName = 'Microsoft.WindowsCalculator_11.1.0.0_x64__8wekyb3d8bbwe'
            NonRemovable = $false
            IsFramework = $false
            IsResourcePackage = $false
            IsBundle = $false
            SignatureKind = 'Store'
            Status = 'Ok'
            PackageUserInformation = @(
                [pscustomobject]@{ InstallState = 'Installed'; UserSecurityId = 'User1' },
                [pscustomobject]@{ InstallState = 'Installed'; UserSecurityId = 'User2' }
            )
        }
        $bundle = $main.PSObject.Copy()
        $bundle.IsBundle = $true
        $bundle.PackageFullName = 'Microsoft.WindowsCalculator_2021.1.0.0_neutral_~_8wekyb3d8bbwe'
        $resource = [pscustomobject]@{
            PackageFamilyName = $main.PackageFamilyName
            Dependencies = @($main)
        }
        $provisioned = [pscustomobject]@{
            DisplayName = 'Microsoft.WindowsCalculator'
            PackageName = $bundle.PackageFullName
        }
        $script:present = $scenario -ne 'missing'
        $script:stillProvisioned = $true
        $script:attempted = $false

        function Import-Module { param($Name, $ErrorAction) }
        function Get-AppxPackage {
            param([switch]$AllUsers, $PackageTypeFilter, $ErrorAction)
            if ($scenario -eq 'unverified' -and $script:attempted) { throw 'Registration unavailable' }
            if (-not $script:present) { return }
            if ($scenario -eq 'protected') { $main.NonRemovable = $true }
            if ($scenario -eq 'changed') { $main.PackageFullName = $main.PackageFullName.Replace('11.1', '11.2') }
            $main
            if ($PackageTypeFilter -contains 'Resource') {
                $resource
                if ($scenario -eq 'dependent') {
                    [pscustomobject]@{ PackageFamilyName = 'Test.Consumer_pub'; Dependencies = @($main) }
                }
                if ($AllUsers) { $bundle }
            }
        }
        function Remove-AppxPackage {
            param($Package, [switch]$AllUsers, $ErrorAction, $Confirm)
            $script:attempted = $true
            "REMOVE=$Package;ALL=$([bool]$AllUsers)"
            switch ($scenario) {
                'permission' { throw 'Deployment failed (0x80070005)' }
                'cancelled' { throw 'Deployment canceled (0x800704C7)' }
                'unchanged' { return }
                'partial' {
                    $main.PackageUserInformation = @($main.PackageUserInformation[0])
                    throw 'Deployment failed (0x80073CFA)'
                }
                default { $script:present = $false }
            }
        }
        function Get-AppxProvisionedPackage {
            param([switch]$Online, $ErrorAction)
            if ($script:stillProvisioned) { $provisioned }
            [pscustomobject]@{ DisplayName = $provisioned.DisplayName; PackageName = 'Microsoft.WindowsCalculator_1.0.0.0_x64__otherid' }
        }
        function Remove-AppxProvisionedPackage {
            param([switch]$Online, $PackageName, $ErrorAction)
            [Console]::WriteLine("DEPROVISION=$PackageName")
            $script:stillProvisioned = $false
        }
        """;

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Inventory_mode_includes_apps_outside_uninstaller_catalog_only_when_requested(bool allApps, bool expected)
    {
        var productionStart = OfficialAppx.CreateStartInfo(OfficialAppx.LoadAppx + OfficialAppx.BuildInventoryScript(allApps));
        Assert.True(productionStart.FileName.Length + productionStart.ArgumentList.Sum(arg => arg.Length + 3) < 32767);
        var production = OfficialAppx.BuildInventoryScript(allApps).ReplaceLineEndings("\n");
        const string entryPoint = "try {\n    $current = @(Get-MainPackages $false)";
        var index = production.IndexOf(entryPoint, StringComparison.Ordinal);
        Assert.True(index > 0);
        var setup = """
            $main.PackageFamilyName = 'Contoso.Demo_8wekyb3d8bbwe'
            $main.PackageFullName = 'Contoso.Demo_1.0.0.0_x64__8wekyb3d8bbwe'
            function Test-Admin { $false }
            function Get-InboxFamilies { return ,[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase) }
            function Get-IconIdentity($p) { $null }
            """;
        var script = "$scenario = 'inventory'\n" + FakePlatform + "\n" + production.Insert(index, setup + "\n");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"WinCore-AppxFixture-{Guid.NewGuid():N}.ps1");
        try
        {
            await System.IO.File.WriteAllTextAsync(file, script, System.Text.Encoding.UTF8);
            var start = OfficialAppx.CreateStartInfo("");
            start.ArgumentList.Clear();
            foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", file }) start.ArgumentList.Add(arg);
            var result = await ProcessRunner.RunAsync(start, cancellationToken: deadline.Token);
            Assert.True(!result.StartFailed && result.HasExitCode && result.ExitCode == 0, result.StartError + result.FullOutput);
            using var json = System.Text.Json.JsonDocument.Parse(string.Join("", result.Output));
            Assert.Equal(expected, json.RootElement.EnumerateArray().Any(row => row.GetProperty("Family").GetString() == "Contoso.Demo_8wekyb3d8bbwe"));
        }
        finally { System.IO.File.Delete(file); }
    }

    [Theory]
    [InlineData("removed", false, WindowsAppScope.CurrentUser, 0, true)]
    [InlineData("unchanged", false, WindowsAppScope.CurrentUser, 20, true)]
    [InlineData("protected", false, WindowsAppScope.CurrentUser, 22, false)]
    [InlineData("dependent", false, WindowsAppScope.CurrentUser, 26, false)]
    [InlineData("missing", false, WindowsAppScope.CurrentUser, 25, false)]
    [InlineData("changed", false, WindowsAppScope.CurrentUser, 10, false)]
    [InlineData("permission", false, WindowsAppScope.CurrentUser, 23, true)]
    [InlineData("cancelled", false, WindowsAppScope.CurrentUser, 31, true)]
    [InlineData("unverified", false, WindowsAppScope.CurrentUser, 24, true)]
    [InlineData("removed", false, WindowsAppScope.AllUsers, 23, false)]
    [InlineData("removed", false, WindowsAppScope.Provisioning, 23, false)]
    [InlineData("removed", true, WindowsAppScope.CurrentUser, 0, true)]
    [InlineData("removed", true, WindowsAppScope.AllUsers, 0, true)]
    [InlineData("partial", true, WindowsAppScope.AllUsers, 27, true)]
    [InlineData("removed", true, WindowsAppScope.Provisioning, 0, true)]
    public async Task Appx_script_validates_targets_and_verifies_the_actual_result(string scenario, bool admin,
        WindowsAppScope scope, int expectedExit, bool mutates)
    {
        var program = new InstalledProgram
        {
            Name = "Calculator", Kind = ProgramKind.StoreApp, OptionalPackageFamily = Family,
            OptionalPackageFullName = FullName, Origin = FullName,
        };
        var production = OfficialAppx.BuildRemovalScript(program, scope, [scope == WindowsAppScope.Provisioning ? Bundle : FullName], Sid)
            .ReplaceLineEndings("\n");
        const string entryPoint = "try {\n    if ((Get-UserSid)";
        var index = production.IndexOf(entryPoint, StringComparison.Ordinal);
        Assert.True(index > 0);
        var script = $"$scenario = '{scenario}'\n" + FakePlatform + "\n" + production.Insert(index,
            $"function Test-Admin {{ {(admin ? "$true" : "$false")} }}\nfunction Get-UserSid {{ '{Sid}' }}\n");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var result = await ProcessRunner.RunAsync(OfficialAppx.CreateStartInfo(script), cancellationToken: deadline.Token);
        Assert.True(result.HasExitCode && !result.Cancelled && expectedExit == result.ExitCode, result.FullOutput);
        if (!mutates)
            Assert.Empty(result.Output);
        else if (scope == WindowsAppScope.Provisioning)
            Assert.Equal($"DEPROVISION={Bundle}", Assert.Single(result.Output));
        else if (scope == WindowsAppScope.AllUsers)
            Assert.Equal($"REMOVE={Bundle};ALL=True", Assert.Single(result.Output));
        else
            Assert.Equal($"REMOVE={FullName};ALL=False", Assert.Single(result.Output));
    }

    [Fact]
    public void Catalog_intersects_installed_packages_with_exact_family_provisioning_and_protection()
    {
        var calc = new OptionalPackage(Family, FullName, "Microsoft", "11.1.0.0", true, AllUsersKnown: true);
        var outlook = Rc3FunctionalTests.Package("Microsoft.OutlookForWindows");
        var paint = Rc3FunctionalTests.Package("Microsoft.Paint") with { Current = false, AllUsersKnown = true };
        var clock = Rc3FunctionalTests.Package("Microsoft.WindowsAlarms") with
        {
            Current = false, Registered = false, AllUsersKnown = true,
            Provisioned = ["Microsoft.WindowsAlarms_11.1.0.0_neutral_~_8wekyb3d8bbwe"],
        };
        var rows = OptionalWindowsApps.Describe([
            calc, calc,
            calc with { Family = "Microsoft.WindowsCalculator_otherpublisher" },
            calc with { IsMain = false, Protection = "Resource" },
            Rc3FunctionalTests.Package("Microsoft.WindowsStore"),
            Rc3FunctionalTests.Package("Microsoft.DesktopAppInstaller"),
            Rc3FunctionalTests.Package("Microsoft.WindowsAppRuntime.1.8"),
            Rc3FunctionalTests.Package("Microsoft.VCLibs.140.00"),
            Rc3FunctionalTests.Package("Microsoft.UI.Xaml.2.8"),
            Rc3FunctionalTests.Package("Microsoft.Windows.StartMenuExperienceHost"),
            Rc3FunctionalTests.Package("Microsoft.AAD.BrokerPlugin"),
            Rc3FunctionalTests.Package("Microsoft.SecHealthUI"),
            Rc3FunctionalTests.Package("Microsoft.Office.Desktop"),
            new("Example.StoreApp_anyPublisher", "Example.StoreApp_1.0.0.0_x64__anyPublisher", "Third party", "1.0.0.0", true),
            Rc3FunctionalTests.Package("Microsoft.BingWeather") with { Current = false, Registered = false },
            outlook,
            paint,
            clock,
        ]);
        Assert.Equal(3, rows.Count);
        Assert.True(Assert.Single(rows, row => row.Family == calc.Family).CanRemove);
        Assert.True(Assert.Single(rows, row => row.Family == paint.Family) is { CanRemove: false, CanRemoveAllUsers: true });
        Assert.True(Assert.Single(rows, row => row.Family == clock.Family) is { CanRemove: false, CanRemoveProvisioning: true });
        Assert.True(Assert.Single(OptionalWindowsApps.Describe([outlook with { Inbox = true }])).CanRemove);
    }
}
