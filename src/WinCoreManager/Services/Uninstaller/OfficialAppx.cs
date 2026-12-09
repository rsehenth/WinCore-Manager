using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using WinCoreManager.Models;

namespace WinCoreManager.Services.Uninstaller;

internal static class OfficialAppx
{
    internal const string LoadAppx = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        Import-Module "$PSHOME\Modules\Appx\Appx.psd1" -ErrorAction Stop
        function Get-CurrentPackages { @(Get-AppxPackage -PackageTypeFilter Main -ErrorAction Stop) }
        """;

    // Use the installed native catalog, as in StellarHub's debloat.py. This policy additionally
    // verifies publisher IDs, registration scope, dependencies and protection before deployment.
    internal const string PackagePolicy = """

        function Test-Admin {
            $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
            return ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
        }
        function Get-MainPackages($allUsers) {
            @(Get-AppxPackage -AllUsers:$allUsers -PackageTypeFilter Main -ErrorAction Stop)
        }
        function Get-InventoryPackages($allUsers) {
            @(Get-AppxPackage -AllUsers:$allUsers -PackageTypeFilter Main,Framework,Resource,Bundle,Optional -ErrorAction Stop)
        }
        function Test-Registered($p) {
            return @($p.PackageUserInformation | Where-Object InstallState -eq 'Installed').Count -gt 0
        }
        function Get-ExternalDependencies($packages) {
            $families = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            foreach ($p in $packages) {
                foreach ($dependency in $p.Dependencies) {
                    $family = [string]$dependency.PackageFamilyName
                    if (-not $family -and [string]$dependency -match '^([^_]+)_[^_]+_[^_]+_[^_]*_([^_]+)$') {
                        $family = "$($Matches[1])_$($Matches[2])"
                    }
                    # The app and its own bundle/language/scale packages can reference each other.
                    if ($family -and $family -ine $p.PackageFamilyName) { [void]$families.Add($family) }
                }
            }
            return ,$families
        }
        function Test-Identity($full, $family, $bundleAllowed) {
            if ([string]$full -notmatch '^([a-z0-9.-]+)_[0-9]+(\.[0-9]+){3}_(x64|x86|arm64|arm|neutral)_(~?)_([a-z0-9]+)$') { return $false }
            return "$($Matches[1])_$($Matches[5])" -ieq $family -and
                ($Matches[4] -eq '' -or ($bundleAllowed -and $Matches[3] -eq 'neutral'))
        }
        function Get-Protection($p, $dependencies, $bundleAllowed = $false) {
            if ($p.NonRemovable -ne $false) { return 'NonRemovable' }
            if ($p.IsFramework -ne $false -or $p.IsResourcePackage -ne $false -or
                ($p.IsBundle -and -not $bundleAllowed) -or
                -not (Test-Identity $p.PackageFullName $p.PackageFamilyName $bundleAllowed)) { return 'Metadata' }
            if ($p.IsPartiallyStaged -eq $true -or $p.IsDevelopmentMode -eq $true -or
                $p.SignatureKind -notin @('Store', 'System') -or $p.Status -ne 'Ok') { return 'Metadata' }
            if ($dependencies.Contains([string]$p.PackageFamilyName)) { return 'Dependency' }
            return ''
        }
        function Get-InboxFamilies {
            $families = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            $store = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore'
            foreach ($section in @('InboxApplications', 'Deprovisioned')) {
                $key = Join-Path $store $section
                if (-not (Test-Path -LiteralPath $key)) { continue }
                foreach ($item in @(Get-ChildItem -LiteralPath $key -ErrorAction SilentlyContinue)) {
                    $parts = $item.PSChildName.Split('_')
                    if ($parts.Count -eq 2) { [void]$families.Add($item.PSChildName) }
                    elseif ($parts.Count -eq 5) { [void]$families.Add("$($parts[0])_$($parts[4])") }
                }
            }
            return ,$families
        }
        function Get-ProvisionedPackages {
            Import-Module "$PSHOME\Modules\Dism\Dism.psd1" -ErrorAction Stop
            @(Get-AppxProvisionedPackage -Online -ErrorAction Stop)
        }
        function Select-Provisioned($packages, $family) {
            $name = $family.Split('_')[0]
            @($packages | Where-Object { $_.DisplayName -ieq $name -and (Test-Identity $_.PackageName $family $true) })
        }
        function Write-Details($err) {
            [Console]::Error.WriteLine(('{0}: {1} [0x{2:X8}]' -f $err.FullyQualifiedErrorId, $err.Exception.Message, $err.Exception.HResult))
            if ($err.ErrorDetails.Message) { [Console]::Error.WriteLine($err.ErrorDetails.Message) }
        }
        """;

    internal static string InventoryScript => BuildInventoryScript(false);

    internal static string BuildInventoryScript(bool includeAll) => PackagePolicy +
        (includeAll ? "\n$includeAll = $true\n" : "\n$includeAll = $false\n") + "\n$catalog = @(" +
        string.Join(", ", OptionalWindowsApps.Catalog.Select(app => $"'{app.Family}'")) + ")\n" + """

        function Get-IconIdentity($p) {
            try {
                $manifest = Get-AppxPackageManifest -Package $p.PackageFullName -ErrorAction Stop
                $elements = "//*[local-name()='Application']/*[local-name()='VisualElements' and @Square44x44Logo]"
                $visual = $manifest.SelectSingleNode("$elements[not(@AppListEntry='none')]")
                if ($null -eq $visual) { $visual = $manifest.SelectSingleNode($elements) }
                if ($null -eq $visual) { return $null }
                return "$($p.PackageFamilyName)!$($visual.ParentNode.GetAttribute('Id'))"
            } catch { return $null }
        }

        try {
            $current = @(Get-MainPackages $false)
            $localPackages = @(Get-InventoryPackages $false)
            $dependencies = Get-ExternalDependencies $localPackages
            $allUsersKnown = $false
            $machine = @()
            $provisioned = @()
            $machinePackages = @()
            if (Test-Admin) {
                try {
                    $machine = @(Get-MainPackages $true)
                    $machinePackages = @(Get-InventoryPackages $true)
                    $allUsersKnown = $true
                } catch { Write-Details $_ }
                try { $provisioned = @(Get-ProvisionedPackages) } catch { Write-Details $_ }
            }
            $inbox = Get-InboxFamilies
            $machineDependencies = Get-ExternalDependencies $machinePackages
            $currentNames = @{}
            foreach ($p in $current) { $currentNames[$p.PackageFullName] = $true }
            $seen = @{}
            $rows = @(foreach ($p in @($machine + $current)) {
                $family = [string]$p.PackageFamilyName
                if ((-not $includeAll -and $family -notin $catalog) -or -not (Test-Identity $p.PackageFullName $family $false) -or
                    $p.IsFramework -or $p.IsResourcePackage -or $p.IsBundle -or $p.IsPartiallyStaged -or
                    $seen.ContainsKey($p.PackageFullName)) { continue }
                $isCurrent = $currentNames.ContainsKey($p.PackageFullName)
                $registered = $isCurrent -or (Test-Registered $p)
                $provision = @(Select-Provisioned $provisioned $family)
                $inboxEvidence = $p.IsPartOfSystem -eq $true -or $inbox.Contains($family) -or $provision.Count -gt 0
                if (-not $registered -and $provision.Count -eq 0) { continue }
                if (-not $includeAll -and -not $inboxEvidence -and ($p.IsDevelopmentMode -or $p.SignatureKind -notin @('Store', 'System'))) { continue }
                $seen[$p.PackageFullName] = $true
                $protection = Get-Protection $p $dependencies
                $allProtection = @(foreach ($member in $machinePackages) {
                    if ($member.IsBundle -and $member.PackageFamilyName -ieq $family -and
                        ((Test-Registered $member) -or $member.PackageFullName -in @($provision | ForEach-Object PackageName))) {
                        $reason = Get-Protection $member $machineDependencies $true
                        if ($reason) { $reason }
                    }
                })
                $mainProtection = Get-Protection $p $machineDependencies
                if ($mainProtection) { $allProtection += $mainProtection }
                [pscustomobject]@{
                    Family = $family
                    FullName = [string]$p.PackageFullName
                    Publisher = [string]$p.Publisher
                    Version = [string]$p.Version
                    IsMain = $true
                    Eligible = ($protection -eq '')
                    Protection = $protection
                    InstallLocation = [string]$p.InstallLocation
                    IconIdentity = if ($isCurrent) { Get-IconIdentity $p } else { $null }
                    Current = $isCurrent
                    Registered = $registered
                    Provisioned = @($provision | ForEach-Object PackageName)
                    Inbox = $inboxEvidence
                    AllUsersKnown = $allUsersKnown
                    AllUsersProtection = if ($allProtection.Count -gt 0) { $allProtection[0] } else { $null }
                }
            })
            ConvertTo-Json -InputObject $rows -Depth 3 -Compress
        } catch { Write-Details $_; exit 29 }
        """;

    internal static Task<IReadOnlyList<OptionalPackage>?> ReadAsync(CancellationToken token) => ReadInventoryAsync(token, false);

    internal static Task<IReadOnlyList<OptionalPackage>?> ReadAllAsync(CancellationToken token) => ReadInventoryAsync(token, true);

    internal static string BuildCurrentBackgroundAppsScript(IReadOnlyCollection<string> families)
    {
        foreach (var family in families)
            if (!Services.WindowsFeatures.WindowsBackgroundAppsPlatform.ValidFamily(family))
                throw new ArgumentException("Invalid package family.", nameof(families));
        return PackagePolicy + "\n$targetFamilies = [Collections.Generic.HashSet[string]]::new([string[]]@(" +
            string.Join(", ", families.Select(family => $"'{family}'")) + "), [StringComparer]::OrdinalIgnoreCase)\n" + """
            function Get-BackgroundRuntime($package) {
                try {
                    $manifest = Get-AppxPackageManifest -Package $package.PackageFullName -ErrorAction Stop
                    $foundation = 'http://schemas.microsoft.com/appx/manifest/foundation/windows10'
                    $uap10 = 'http://schemas.microsoft.com/appx/manifest/uap/windows10/10'
                    $applications = $manifest.GetElementsByTagName('Application', $foundation)
                    $kinds = @(
                        foreach ($app in $applications) {
                            $runtime = $app.GetAttribute('RuntimeBehavior', $uap10)
                            $entry = $app.GetAttribute('EntryPoint')
                            if ($runtime -in @('packagedClassicApp', 'win32App') -or
                                $entry -in @('Windows.FullTrustApplication', 'Windows.PartialTrustApplication')) {
                                'PackagedDesktop'
                            } elseif ($runtime -eq 'windowsApp' -or ($runtime -eq '' -and $entry -match '^\w+(\.\w+)+$' -and
                                $entry -notlike 'Windows.*' -and $app.GetAttribute('HostId', $uap10) -eq '')) {
                                'Uwp'
                            } else {
                                'Unverified'
                            }
                        }
                    )
                    if ($kinds.Count -gt 0 -and @($kinds | Select-Object -Unique).Count -eq 1) { return $kinds[0] }
                } catch { return 'Unverified' }
                return 'Unverified'
            }
            try {
                $localPackages = @(Get-InventoryPackages $false)
                $dependencies = Get-ExternalDependencies $localPackages
                $seen = @{}
                $rows = @(foreach ($p in $localPackages) {
                    $family = [string]$p.PackageFamilyName
                    if (-not $targetFamilies.Contains($family) -or -not (Test-Identity $p.PackageFullName $family $false) -or
                        $p.IsFramework -or $p.IsResourcePackage -or $p.IsBundle -or $p.IsOptional -or $p.IsPartiallyStaged -or
                        $seen.ContainsKey($p.PackageFullName)) { continue }
                    $seen[$p.PackageFullName] = $true
                    $protection = Get-Protection $p $dependencies
                    [pscustomobject]@{
                        Family = $family
                        FullName = [string]$p.PackageFullName
                        Publisher = [string]$p.Publisher
                        Version = [string]$p.Version
                        IsMain = $true
                        Eligible = ($protection -eq '')
                        Protection = $protection
                        InstallLocation = [string]$p.InstallLocation
                        IconIdentity = $null
                        BackgroundRuntime = if ($protection -eq '') { Get-BackgroundRuntime $p } else { 'Unverified' }
                        Current = $true
                        Registered = $true
                        Provisioned = @()
                        Inbox = $false
                        AllUsersKnown = $false
                        AllUsersProtection = $null
                    }
                })
                ConvertTo-Json -InputObject $rows -Depth 3 -Compress
            } catch { Write-Details $_; exit 29 }
            """;
    }

    internal static Task<IReadOnlyList<OptionalPackage>?> ReadCurrentBackgroundAppsAsync(IReadOnlyCollection<string> families, CancellationToken token) =>
        RunInventoryScriptAsync(BuildCurrentBackgroundAppsScript(families), token);

    private static Task<IReadOnlyList<OptionalPackage>?> ReadInventoryAsync(CancellationToken token, bool includeAll) =>
        RunInventoryScriptAsync(BuildInventoryScript(includeAll), token);

    private static async Task<IReadOnlyList<OptionalPackage>?> RunInventoryScriptAsync(string script, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var run = await ProcessRunner.RunAsync(CreateStartInfo(LoadAppx + script),
            cancellationToken: deadline.Token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (run.Errors.Count > 0)
            DiagnosticTrace.Operation("uninstall.inventory.appx", new InvalidOperationException(string.Join(" ", run.Errors.Take(6))),
                "Windows reported an AppX inventory error");
        if (!run.HasExitCode || run.ExitCode != 0 || run.StartFailed || run.Cancelled || run.Interrupted || run.OutputIncomplete)
        {
            DiagnosticTrace.Operation("uninstall.inventory.appx",
                new System.ComponentModel.Win32Exception(run.StartErrorCode ?? (run.HasExitCode ? run.ExitCode : 1460)),
                "packaged inventory unavailable");
            return null;
        }
        try
        {
            var rows = JsonSerializer.Deserialize<OptionalPackage[]>(string.Join("", run.Output));
            return rows is not null && rows.All(row => row is { Family.Length: > 0, FullName.Length: > 0 }) ? rows : null;
        }
        catch (JsonException error)
        {
            DiagnosticTrace.Operation("uninstall.inventory.appx-response", error, "packaged inventory unavailable");
            return null;
        }
    }

    internal static ProcessStartInfo Removal(InstalledProgram program, WindowsAppScope scope = WindowsAppScope.CurrentUser,
        IReadOnlyList<string>? approvedTargets = null) =>
        CreateStartInfo(LoadAppx + BuildRemovalScript(program, scope, approvedTargets, WindowsSessionCapabilities.CurrentUserSid()));

    internal static string BuildRemovalScript(InstalledProgram program, WindowsAppScope scope,
        IReadOnlyList<string>? approvedTargets, string sid)
    {
        if (!OptionalWindowsApps.IsApprovedTarget(program) || !Enum.IsDefined(scope) ||
            sid.Any(ch => !char.IsAsciiDigit(ch) && ch is not ('S' or '-')))
            throw new ArgumentException(nameof(program));
        var family = program.OptionalPackageFamily!;
        var full = program.OptionalPackageFullName!;
        var targets = scope == WindowsAppScope.CurrentUser ? [full] : approvedTargets;
        if (targets is not { Count: > 0 and <= 32 } ||
            targets.Any(name => !OptionalWindowsApps.MatchesPackageIdentity(family, name, scope == WindowsAppScope.Provisioning)))
            throw new ArgumentException(nameof(approvedTargets));

        var exact = string.Join(", ", targets.Select(target => $"'{target}'"));
        var needsInbox = OptionalWindowsApps.Find(family)!.RequiresInboxEvidence ? "$true" : "$false";
        return PackagePolicy + $$"""

            $family = '{{family}}'
            $approved = @({{exact}})
            $scope = '{{scope}}'
            $expectedSid = '{{sid}}'
            $needsInbox = {{needsInbox}}
            """ + RemovalScript;
    }

    private const string RemovalScript = """

        function Get-ScopePackages {
            if ($scope -eq 'Provisioning') {
                @(Select-Provisioned @(Get-ProvisionedPackages) $family)
                return
            }
            @(Get-MainPackages ($scope -eq 'AllUsers') | Where-Object {
                $_.PackageFamilyName -ieq $family -and ($scope -eq 'CurrentUser' -or (Test-Registered $_))
            })
        }
        function Get-Registrations($packages) {
            if ($scope -eq 'Provisioning') { return @($packages | ForEach-Object PackageName) }
            foreach ($p in $packages) {
                if ($scope -eq 'CurrentUser') { $p.PackageFullName; continue }
                foreach ($user in @($p.PackageUserInformation | Where-Object InstallState -eq 'Installed')) {
                    "$($p.PackageFullName)|$($user.UserSecurityId)"
                }
            }
        }
        function Get-ErrorCode($err) {
            $details = "$($err.Exception.Message) $($err.ErrorDetails.Message) $($err.FullyQualifiedErrorId) 0x$('{0:X8}' -f $err.Exception.HResult)"
            if ($details -match '0x(80070005|800702E4)|UnauthorizedAccess' -or $err.CategoryInfo.Category -eq 'PermissionDenied') { return 23 }
            if ($details -match '0x80073D01') { return 22 }
            if ($details -match '0x80073CF3') { return 26 }
            if ($details -match '0x(80073CF1|80070002)') { return 25 }
            if ($details -match '0x(800704C7|80004004)') { return 31 }
            return 20
        }
        function Get-UserSid { [Security.Principal.WindowsIdentity]::GetCurrent().User.Value }

        try {
            if ((Get-UserSid) -ine $expectedSid -or ($scope -ne 'CurrentUser' -and -not (Test-Admin))) { exit 23 }
            $packages = @(Get-ScopePackages)
            if ($packages.Count -eq 0) { exit 25 }
            $names = if ($scope -eq 'Provisioning') { @($packages | ForEach-Object PackageName) }
                else { @($packages | ForEach-Object PackageFullName) }
            if (@($names | Where-Object { $_ -notin $approved }).Count -gt 0 -or
                @($approved | Where-Object { $_ -notin $names }).Count -gt 0) { exit 10 }

            if ($needsInbox -and $scope -ne 'Provisioning' -and
                @($packages | Where-Object IsPartOfSystem -eq $true).Count -eq 0 -and -not (Get-InboxFamilies).Contains($family)) {
                if (-not (Test-Admin) -or @(Select-Provisioned @(Get-ProvisionedPackages) $family).Count -eq 0) { exit 22 }
            }

            $allUsers = $scope -ne 'CurrentUser'
            $inventory = @(Get-InventoryPackages $allUsers)
            $dependencies = Get-ExternalDependencies $inventory
            $members = if ($scope -eq 'Provisioning') {
                @(Get-MainPackages $true | Where-Object PackageFamilyName -ieq $family)
            } else { $packages }
            if (@($members).Count -eq 0) { exit 22 }
            $bundles = @($inventory | Where-Object {
                $_.IsBundle -and $_.PackageFamilyName -ieq $family -and
                    ($scope -eq 'CurrentUser' -or (Test-Registered $_) -or ($scope -eq 'Provisioning' -and $_.PackageFullName -in $approved))
            })
            foreach ($p in @($members) + $bundles) {
                $reason = Get-Protection $p $dependencies $p.IsBundle
                if ($reason) { [Console]::Error.WriteLine("$($p.PackageFullName) is blocked by $reason.") }
                if ($reason -eq 'Dependency') { exit 26 }
                if ($reason) { exit 22 }
            }

            # The current-user cmdlet accepts the installed main package. AllUsers requires the
            # parent package. Refuse a mixed set if any user cannot be tied to a registered bundle.
            $targets = $approved
            if ($scope -eq 'AllUsers' -and $bundles.Count -gt 0) {
                $bundleUsers = @($bundles | ForEach-Object PackageUserInformation | Where-Object InstallState -eq 'Installed' |
                    ForEach-Object UserSecurityId)
                $mainUsers = @($members | ForEach-Object PackageUserInformation | Where-Object InstallState -eq 'Installed' |
                    ForEach-Object UserSecurityId)
                if (@($mainUsers | Where-Object { $_ -notin $bundleUsers }).Count -gt 0) { exit 10 }
                $targets = @($bundles | ForEach-Object PackageFullName | Select-Object -Unique)
            }
            $before = @(Get-Registrations $packages)
        } catch { Write-Details $_; exit 29 }

        $errorCode = 0
        foreach ($target in $targets) {
            try {
                if ($scope -eq 'Provisioning') {
                    Remove-AppxProvisionedPackage -Online -PackageName $target -ErrorAction Stop | Out-Null
                } else {
                    if ($scope -eq 'AllUsers') { Remove-AppxPackage -Package $target -AllUsers -ErrorAction Stop -Confirm:$false }
                    else { Remove-AppxPackage -Package $target -ErrorAction Stop -Confirm:$false }
                }
            } catch { Write-Details $_; $errorCode = Get-ErrorCode $_; break }
        }

        try {
            $after = @(Get-Registrations @(Get-ScopePackages))
            if ($after.Count -eq 0) {
                if ($errorCode -eq 0) { exit 0 }
                if ($errorCode -eq 25) { exit 25 }
                exit 27
            }
            if (@($before | Where-Object { $_ -notin $after }).Count -gt 0) { exit 27 }
            if ($errorCode -ne 0) { exit $errorCode }
            exit 20
        } catch { Write-Details $_; exit 24 }
        """;

    internal static ProcessStartInfo CreateStartInfo(string script)
    {
        var path = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0");
        var start = new ProcessStartInfo(Path.Combine(path, "powershell.exe"))
        {
            WorkingDirectory = path,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        start.Environment["PSModulePath"] = Path.Combine(path, "Modules");
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
            start.ArgumentList.Add(argument);
        return start;
    }
}
