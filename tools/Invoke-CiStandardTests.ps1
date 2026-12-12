[CmdletBinding(DefaultParameterSetName = 'Runner')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Standard')]
    [ValidatePattern('^S-1-5-21-(?:[0-9]+-){3}[0-9]+$')]
    [string] $ExpectedSid,
    [Parameter(Mandatory, ParameterSetName = 'Standard')]
    [string] $Dotnet
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
$isAdministrator = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if ($PSCmdlet.ParameterSetName -eq 'Standard') {
    if ($identity.User.Value -cne $ExpectedSid -or $isAdministrator) {
        throw 'The full CI suite requires the dedicated standard account.'
    }
    $registeredProfile = (Get-ItemProperty -LiteralPath (
        'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\' + $ExpectedSid
    ) -Name ProfileImagePath).ProfileImagePath
    $profilePath = [Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)
    $localAppData = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    if (!$profilePath -or $profilePath -ine [Environment]::ExpandEnvironmentVariables($registeredProfile) -or
        $env:USERPROFILE -ine $profilePath -or
        !$localAppData.StartsWith($profilePath + '\', [StringComparison]::OrdinalIgnoreCase) -or
        !(Test-Path -LiteralPath "Registry::HKEY_USERS\$ExpectedSid\Software")) {
        throw 'The standard account must have its own loaded Windows profile and HKCU.'
    }

    $env:TEMP = Join-Path $localAppData 'Temp'
    $env:TMP = $env:TEMP
    $null = New-Item -ItemType Directory -Path $env:TEMP -Force
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_CLI_UI_LANGUAGE = 'en'
    $env:DOTNET_NOLOGO = '1'
    $env:WINCORE_REAL_DISK_IO = '0'
    $env:WINCORE_STAGE13A_ELEVATED_FIXTURES = '0'
    Write-Host "Standard test account $($identity.Name); SID=$ExpectedSid; administrator=$isAdministrator; profile=$profilePath; HKCU loaded."
    # The runner account restored NuGet packages in its own profile. Launch the built suite with VSTest
    # so the alternate account does not depend on the runner's MSBuild restore paths.
    $assembly = Join-Path $repo 'tests\WinCoreManager.Tests\bin\Release\net10.0-windows\WinCoreManager.Tests.dll'
    if (!(Test-Path -LiteralPath $assembly -PathType Leaf)) { throw 'The built Release test assembly is missing.' }
    $results = Join-Path $env:TEMP ('WinCoreCiResults-' + [guid]::NewGuid().ToString('N'))
    $report = Join-Path $results 'standard.trx'
    $ErrorActionPreference = 'Continue'
    & $Dotnet test $assembly --results-directory $results --logger 'trx;LogFileName=standard.trx' -- xUnit.ParallelizeTestCollections=false
    $result = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($result -ne 0) { exit $result }
    if (!(Test-Path -LiteralPath $report -PathType Leaf)) { throw 'The standard suite produced no TRX report.' }
    [xml] $testRun = Get-Content -LiteralPath $report -Raw
    $counts = $testRun.TestRun.ResultSummary.Counters
    if ([int]$counts.executed -lt 1 -or [int]$counts.passed -lt 1 -or [int]$counts.failed -ne 0) {
        throw 'The standard suite produced no successful test execution.'
    }
    Write-Host "Standard suite total=$($counts.total); passed=$($counts.passed); failed=$($counts.failed); skipped=$($counts.notExecuted)."
    Select-String -LiteralPath $report -Pattern 'HKCU SOFTWARE read-only KTM=' | ForEach-Object { $_.Line.Trim() }
    exit 0
}

# This account is provisioned only on disposable GitHub-hosted runners.
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -cne 'github-hosted' -or !$isAdministrator) {
    throw 'The standard-account bootstrap requires a GitHub-hosted Windows administrator runner.'
}
Write-Host "Runner account $($identity.Name); SID=$($identity.User.Value); administrator=$isAdministrator; profile=$env:USERPROFILE."
$dotnetPath = (Get-Command dotnet.exe -CommandType Application).Source
$accountName = 'wincore-' + [guid]::NewGuid().ToString('N').Substring(0, 12)
$password = ConvertTo-SecureString ('Wc9!' + [guid]::NewGuid().ToString('N')) -AsPlainText -Force
$account = $null
$aclGranted = $false
try {
    $account = New-LocalUser -Name $accountName -Password $password -Description 'Ephemeral WinCore CI test account'
    $usersGroup = 'S-1-5-32-545'
    if (!(Get-LocalGroupMember -SID $usersGroup | Where-Object { $_.SID -eq $account.SID })) {
        Add-LocalGroupMember -SID $usersGroup -Member $account
    }
    # Inherit read and execute on the checkout. Test results and scratch files stay in the user's profile.
    $access = '*' + $account.SID.Value + ':(OI)(CI)RX'
    & "$env:SystemRoot\System32\icacls.exe" $repo /grant $access
    if ($LASTEXITCODE -ne 0) { throw 'Could not grant test account read access to the checkout.' }
    $aclGranted = $true

    $start = [Diagnostics.ProcessStartInfo]::new("$PSHOME\powershell.exe")
    $start.Arguments = '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "{0}" -ExpectedSid {1} -Dotnet "{2}"' -f $PSCommandPath, $account.SID.Value, $dotnetPath
    $start.WorkingDirectory = $repo
    $start.UserName = $account.Name
    $start.Domain = $env:COMPUTERNAME
    $start.Password = $password
    $start.UseShellExecute = $false
    $start.LoadUserProfile = $true
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    # Leave the environment unset so the alternate logon receives its own profile environment.
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $stdout.GetAwaiter().GetResult().TrimEnd().Split([char]10) | ForEach-Object { Write-Host "tests> $($_.TrimEnd())" }
        $stderr.GetAwaiter().GetResult().TrimEnd().Split([char]10) | ForEach-Object { Write-Host "stderr> $($_.TrimEnd())" }
        if ($process.ExitCode -ne 0) { throw "The standard-account suite exited with code $($process.ExitCode)." }
    } finally {
        $process.Dispose()
    }
} finally {
    try {
        if ($aclGranted) {
            & "$env:SystemRoot\System32\icacls.exe" $repo /remove:g ('*' + $account.SID.Value)
            if ($LASTEXITCODE -ne 0) { throw 'Could not remove the test account access rule.' }
        }
    } finally {
        try {
            if ($account) { Remove-LocalUser -SID $account.SID }
        } finally {
            $password.Dispose()
        }
    }
}
