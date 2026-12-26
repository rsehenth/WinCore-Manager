<#
.SYNOPSIS
Runs the real x64 installer lifecycle on a disposable Windows machine.
.DESCRIPTION
The hosted CI runner is disposable. For a separate virtual machine, pass -DisposableWindows only from inside that
machine. The test refuses a preexisting WinCore installation and records every scenario in scenarios.json as PASS,
FAIL or NOT-RUN. A scenario is PASS only when it actually ran. Scenarios that need UAC consent, Administrator
Protection or a power cut run in a VM with Test-WinCoreInstallerInteractive.ps1 and the manual steps of the runbook.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+(?:-rc\.\d+)?$')] [string] $Version,
    [Parameter(Mandatory)] [string] $EvidenceDirectory,
    [string] $PreviousInstaller,
    [string] $DowngradeInstaller,
    [string] $Python = 'python',
    [switch] $DisposableWindows,
    [Alias('Stable100Installer')] [string] $PreviousStableInstaller,
    [string] $PreviousStableVersion = '1.0.0'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$hosted = $env:GITHUB_ACTIONS -ceq 'true' -and $env:RUNNER_ENVIRONMENT -ceq 'github-hosted'
if (!$hosted) {
    $system = Get-CimInstance Win32_ComputerSystem
    if (!$DisposableWindows -or $system.Model -notmatch 'Virtual Machine|VMware|VirtualBox|KVM|QEMU') {
        throw 'Run this lifecycle test inside a disposable Windows virtual machine.'
    }
}
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
try {
    if (!([Security.Principal.WindowsPrincipal]::new($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'The disposable machine test requires an elevated token.'
    }
} finally { $identity.Dispose() }

Add-Type -AssemblyName System.IO.Compression.FileSystem, UIAutomationClient, UIAutomationTypes
$release = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$logs = (New-Item -ItemType Directory -Path $EvidenceDirectory -Force).FullName
$setup = Join-Path $release "WinCoreManager-$Version-win-x64-setup.exe"
$zip = Join-Path $release "WinCoreManager-$Version-win-x64-portable.zip"
$install = Join-Path $env:ProgramFiles 'WinCore Manager'
$appExe = Join-Path $install 'WinCoreManager.exe'
$deployment = 'HKLM:\SOFTWARE\WinCoreManager\Deployment'
$entry = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{7E5B1C3A-9D42-4F6B-8A17-2C0E5D9B4F31}_is1'
$marker = Join-Path $install 'WinCoreManager.installed'
$pending = Join-Path $install 'WinCoreManager.installing'
$start = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'WinCore Manager.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'WinCore Manager.lnk'
$userData = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'WinCoreManager\Installed'
$runSubkey = 'Software\Microsoft\Windows\CurrentVersion\Run'
$approvalSubkey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
$installedValue = 'WinCoreManager.Installed'
$portableValue = 'WinCoreManager'
$utf8 = [Text.UTF8Encoding]::new($false)
if (@($install, $deployment, $entry, $start, $desktop, $userData) | Where-Object { Test-Path -LiteralPath $_ }) {
    throw 'The disposable machine must start without WinCore Manager files and registration.'
}
foreach ($key in "HKCU:\$runSubkey", "HKCU:\$approvalSubkey") {
    foreach ($name in $installedValue, $portableValue) {
        if (Get-ItemProperty -LiteralPath $key -Name $name -ErrorAction SilentlyContinue) {
            throw 'The disposable account already has a WinCore startup entry.'
        }
    }
}

# --- Results ---------------------------------------------------------------------------------------------------
$results = [ordered]@{}
function Save-Results {
    [IO.File]::WriteAllText((Join-Path $logs 'scenarios.json'), ($results | ConvertTo-Json -Depth 4), $utf8)
}
function Set-Result([string] $Id, [string] $Status, [string] $Detail) {
    $results[$Id] = [ordered]@{ status = $Status; detail = $Detail; at = (Get-Date).ToString('o') }
    Write-Host "$Status $Id $Detail"
    Save-Results
}
function Invoke-Scenario([string] $Id, [scriptblock] $Body) {
    try { $detail = (& $Body | Out-String).Trim(); Set-Result $Id 'PASS' $detail }
    catch { Set-Result $Id 'FAIL' $_.Exception.Message; throw }
}
foreach ($id in 'administrator-protection', 'update-via-app-with-uac', 'power-loss-interruption') {
    Set-Result $id 'NOT-RUN' 'Needs an interactive VM: Test-WinCoreInstallerInteractive.ps1 or the manual runbook.'
}
Set-Result 'elevated-pending-tests' 'NOT-RUN' 'Runs in the CI step "Run the two elevated laboratory tests" or in an elevated VM session.'

# --- Helpers ---------------------------------------------------------------------------------------------------
function Wait-Until([string] $Description, [scriptblock] $Condition, [int] $Seconds = 30) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $Seconds) {
        try { $value = & $Condition; if ($value) { return $value } }
        catch [System.Windows.Automation.ElementNotAvailableException] { }
        Start-Sleep -Milliseconds 200
    }
    throw "Timed out waiting for $Description."
}

function Start-Setup([string] $Name, [string] $Image, [string] $Arguments, [string] $Mode = '/VERYSILENT /SUPPRESSMSGBOXES') {
    $file = Join-Path $logs "$Name.log"
    $flags = '{0} /NORESTART /LOG="{1}" {2}' -f $Mode, $file, $Arguments
    return [pscustomobject]@{ Process = (Start-Process -FilePath $Image -ArgumentList $flags -PassThru -WindowStyle Hidden); Log = $file }
}

function Invoke-Setup([string] $Name, [string] $Image, [string] $Arguments, [bool] $ExpectSuccess = $true,
    [string] $Mode = '/VERYSILENT /SUPPRESSMSGBOXES') {
    $run = Start-Setup $Name $Image $Arguments $Mode
    try {
        if (!$run.Process.WaitForExit(240000)) { throw "Timed out in $Name." }
        if (($run.Process.ExitCode -eq 0) -ne $ExpectSuccess) { throw "$Name exited with $($run.Process.ExitCode)." }
        Write-Host "  $Name exit=$($run.Process.ExitCode)"
        return $run.Log
    } finally { $run.Process.Dispose() }
}

function Get-LogText([string] $Path) {
    if (!(Test-Path -LiteralPath $Path)) { return '' }
    $stream = [IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite, Delete')
    try { return [IO.StreamReader]::new($stream).ReadToEnd() } finally { $stream.Dispose() }
}

function Stop-Installers {
    Get-Process | Where-Object {
        $_.ProcessName -like 'WinCoreManager-*-setup*' -or $_.ProcessName -like 'unins0*' -or $_.ProcessName -like '_iu*'
    } | Stop-Process -Force -ErrorAction SilentlyContinue
}

function Stop-UninstallWorker([int] $Session, [datetime] $FirstPhaseStart) {
    # Inno performs removal in the protected copy of the uninstaller.
    $workers = @([Diagnostics.Process]::GetProcessesByName('_unins')) +
        @([Diagnostics.Process]::GetProcessesByName('_unins.tmp'))
    try {
        $phase = @($workers | Where-Object {
            !$_.HasExited -and $_.SessionId -eq $Session -and $_.StartTime -ge $FirstPhaseStart -and
            $_.MainModule.FileName -match '\\is-[^\\]+-uninstall\.tmp\\_unins\.tmp$'
        })
        if ($phase.Count -ne 1) { throw 'Could not identify the active second phase of the uninstaller.' }
        $phase[0].Kill()
        if (!$phase[0].WaitForExit(15000)) { throw 'The second phase did not terminate.' }
    } finally { $workers | ForEach-Object { $_.Dispose() } }
}

function Get-AppProcesses {
    @(Get-CimInstance -ClassName Win32_Process | Where-Object {
        $_.ExecutablePath -and $_.ExecutablePath.StartsWith($install + '\', [StringComparison]::OrdinalIgnoreCase)
    })
}

function Assert-InstalledFiles {
    $app = Get-ItemProperty -LiteralPath $entry
    if ($app.DisplayVersion -cne $Version -or $app.'Inno Setup: App Path' -ine $install -or
        (Get-ItemProperty -LiteralPath $deployment).Path -ine $install -or
        !(Test-Path -LiteralPath $marker) -or (Test-Path -LiteralPath $pending) -or !(Test-Path -LiteralPath $start)) {
        throw 'Unexpected installed application registration or state.'
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    $sha = [Security.Cryptography.SHA256]::Create()
    $count = 0
    try {
        foreach ($item in $archive.Entries) {
            $relative = $item.FullName.Substring('WinCoreManager/'.Length)
            if (!$item.Name -or $relative -match '^(Data|Recovery)/' -or
                $relative -cin @('settings.json', 'WinCoreManager.Update.exe', 'WinCoreManager.package.sha256',
                    'WinCoreManager.package.sha256.sig', 'RECUPERACAO-RECOVERY.md')) { continue }
            $content = $item.Open()
            try { $hash = [BitConverter]::ToString($sha.ComputeHash($content)).Replace('-', '') }
            finally { $content.Dispose() }
            if ((Get-FileHash -LiteralPath (Join-Path $install $relative)).Hash -cne $hash) {
                throw "Installed payload differs from portable ZIP: $relative"
            }
            $count++
        }
    } finally { $sha.Dispose(); $archive.Dispose() }
    if ($count -lt 100) { throw 'Incomplete application payload.' }
    return "$count shared payload files match the portable ZIP"
}

# Ephemeral standard accounts. They are removed with their profiles at the end.
$accounts = [Collections.Generic.List[object]]::new()
function New-TestAccount([string] $Prefix) {
    $name = $Prefix + [guid]::NewGuid().ToString('N').Substring(0, 10)
    $secure = ConvertTo-SecureString ('Wc9!' + [guid]::NewGuid().ToString('N')) -AsPlainText -Force
    $account = New-LocalUser -Name $name -Password $secure -Description 'Ephemeral WinCore installer test account'
    Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $account
    $credential = [pscredential]::new("$env:COMPUTERNAME\$name", $secure)
    $record = [pscustomobject]@{ Name = $name; Sid = $account.SID.Value; Credential = $credential; Profile = $null }
    $accounts.Add($record)
    # Create the profile once so the test can seed its settings before the first launch.
    $null = Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" -ArgumentList '/c exit 0' -Credential $credential `
        -LoadUserProfile -WorkingDirectory "$env:SystemRoot\System32" -WindowStyle Hidden -Wait -PassThru
    $record.Profile = (Get-CimInstance Win32_UserProfile -Filter "SID='$($record.Sid)'").LocalPath
    if (!$record.Profile) { throw "No profile for $name." }
    return $record
}

function Get-AccountData($Account) { Join-Path $Account.Profile 'AppData\Local\WinCoreManager\Installed' }

function Test-InteractiveDesktop {
    $session = (Get-Process -Id $PID).SessionId
    return $session -ne 0 -and @(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -eq $session).Count -gt 0
}

function Find-MainShell([Diagnostics.Process] $Process) {
    $Process.Refresh()
    if ($Process.HasExited -or $Process.MainWindowHandle -eq [IntPtr]::Zero) { return $null }
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($Process.MainWindowHandle)
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'SidebarToggle')
    return $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Start-InstalledApp($Account, [switch] $PreserveSettings) {
    if (!$PreserveSettings) {
        $data = Get-AccountData $Account
        $null = New-Item -ItemType Directory -Force -Path $data
        [IO.File]::WriteAllText((Join-Path $data 'settings.json'),
            '{"Language":"en-US","Theme":"Light","CheckUpdatesOnStartup":false,"AskBeforeClosing":true,"WelcomeBoardVersion":"999.0.0"}', $utf8)
    }
    # Own the launch handle through shutdown. A process looked up by PID can lose its exit code.
    $start = [Diagnostics.ProcessStartInfo]::new($appExe)
    $start.WorkingDirectory = $install
    $start.UserName = $Account.Name
    $start.Domain = $env:COMPUTERNAME
    $start.Password = $Account.Credential.Password
    $start.UseShellExecute = $false
    $start.LoadUserProfile = $true
    $process = [Diagnostics.Process]::Start($start)
    $null = Wait-Until 'the installed main window' {
        if ($process.HasExited) { throw "The installed app exited early with $($process.ExitCode)." }
        Find-MainShell $process
    } 90
    return $process
}

function Request-InstalledAppExit([Diagnostics.Process] $Process) {
    if (!$Process.CloseMainWindow()) { throw 'WM_CLOSE did not reach the installed main window.' }
    $automation = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]
    $owner = [System.Windows.Automation.PropertyCondition]::new($automation::ProcessIdProperty, $Process.Id)
    $exitButton = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'Exit completely'),
        [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button),
        [System.Windows.Automation.PropertyCondition]::new($automation::IsEnabledProperty, $true))
    $confirmation = Wait-Until 'the installed app to exit or offer Exit completely' {
        if ($Process.HasExited) { return 'not-shown' }
        foreach ($window in $automation::RootElement.FindAll($scope::Children, $owner)) {
            $button = $window.FindFirst($scope::Descendants, $exitButton)
            if ($button) {
                $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                return 'exit-completely'
            }
        }
    } 15
    if (!$Process.WaitForExit(40000)) { throw 'The installed app did not exit cleanly after the close request.' }
    $exitCode = $Process.ExitCode
    if ($null -eq $exitCode) { throw 'Windows did not report the installed app exit code.' }
    if ($exitCode -ne 0) { throw "The installed app exited with $exitCode." }
    return $confirmation
}

function Stop-InstalledApp($Process, $Account) {
    try {
        $confirmation = Request-InstalledAppExit $Process
    } finally { if (!$Process.HasExited) { $Process.Kill() }; $Process.Dispose() }
    $null = Wait-Until 'no residual installed processes' { @(Get-AppProcesses).Count -eq 0 } 20
    $data = Get-AccountData $Account
    if (Test-Path -LiteralPath (Join-Path $data 'Diagnostics\unhandled-errors.log')) { throw 'Unexpected unhandled error log.' }
    $database = Join-Path $data 'history.db'
    if (!(Test-Path -LiteralPath $database -PathType Leaf)) { throw 'The installed app did not create its history in the profile.' }
    if (!(Get-Command $Python -ErrorAction SilentlyContinue)) { return "confirmation=$confirmation exit=0 residual=0 sqlite=not-checked(no Python)" }
    $query = "import pathlib,sqlite3,sys; db=sqlite3.connect(pathlib.Path(sys.argv[1]).as_uri()+'?mode=ro',uri=True); " +
        "print(db.execute('PRAGMA integrity_check').fetchone()[0], db.execute('PRAGMA user_version').fetchone()[0]); db.close()"
    $sqlite = & $Python -X utf8 -c $query $database
    if ($LASTEXITCODE -ne 0 -or $sqlite -cne 'ok 1') { throw "Invalid SQLite history: $sqlite" }
    return "confirmation=$confirmation exit=0 residual=0 sqlite=ok user_version=1"
}

function Assert-AppRefusesToStart($Account) {
    $process = Start-Process -FilePath $appExe -WorkingDirectory $install -Credential $Account.Credential -LoadUserProfile -PassThru
    try {
        Start-Sleep -Seconds 12
        if (Find-MainShell $process) { throw 'The installed app opened an incomplete installation.' }
    } finally { if (!$process.HasExited) { $process.Kill() }; $process.Dispose() }
}

function Set-StartupEntries([string] $Hive, [string] $InstalledCommand, [string] $PortableCommand) {
    $approval = [byte[]]@(2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
    foreach ($key in "$Hive\$runSubkey", "$Hive\$approvalSubkey") {
        if (!(Test-Path -LiteralPath $key)) { $null = New-Item -Path $key -Force }
    }
    $null = New-ItemProperty -LiteralPath "$Hive\$runSubkey" -Name $installedValue -Value $InstalledCommand -PropertyType String -Force
    $null = New-ItemProperty -LiteralPath "$Hive\$runSubkey" -Name $portableValue -Value $PortableCommand -PropertyType String -Force
    $null = New-ItemProperty -LiteralPath "$Hive\$approvalSubkey" -Name $installedValue -Value $approval -PropertyType Binary -Force
    $null = New-ItemProperty -LiteralPath "$Hive\$approvalSubkey" -Name $portableValue -Value $approval -PropertyType Binary -Force
}

function Assert-StartupCleaned([string] $Hive, [string] $PortableCommand) {
    foreach ($key in "$Hive\$runSubkey", "$Hive\$approvalSubkey") {
        if (Get-ItemProperty -LiteralPath $key -Name $installedValue -ErrorAction SilentlyContinue) {
            throw "The installed startup entry survived uninstall in $Hive."
        }
    }
    if ((Get-ItemProperty -LiteralPath "$Hive\$runSubkey" -Name $portableValue).$portableValue -cne $PortableCommand -or
        !(Get-ItemProperty -LiteralPath "$Hive\$approvalSubkey" -Name $portableValue -ErrorAction SilentlyContinue)) {
        throw "Uninstall altered the portable startup entry in $Hive."
    }
}

# --- Lifecycle -------------------------------------------------------------------------------------------------
$sleeper = $null
try {
    if ($PreviousStableInstaller) {
        Invoke-Scenario "upgrade-stable-$PreviousStableVersion-to-$Version" {
            if ([version] $PreviousStableVersion -ge [version] $Version -or !(Test-InteractiveDesktop) -or !(Get-Command $Python -ErrorAction SilentlyContinue)) {
                throw 'The Stable upgrade test requires an older baseline, an interactive desktop and Python with SQLite.'
            }
            $previous = (Resolve-Path -LiteralPath $PreviousStableInstaller).Path
            $null = Invoke-Setup "install-stable-$PreviousStableVersion" $previous '/LANG=en /TASKS=desktopicon'
            $old = Get-ItemProperty -LiteralPath $entry
            if ($old.DisplayVersion -cne $PreviousStableVersion -or $old.'Inno Setup: App Path' -ine $install -or
                !(Test-Path -LiteralPath $marker)) { throw "Expected Stable $PreviousStableVersion in the default installation directory." }

            $account = New-TestAccount 'wcm-old-'
            $baselineExit = Stop-InstalledApp (Start-InstalledApp $account) $account
            $data = Get-AccountData $account
            $database = Join-Path $data 'history.db'
            $target = "WinCore $PreviousStableVersion upgrade fixture"
            # Startup applies the normal retention policy, so the fixture must represent a recent record.
            $timestamp = [DateTimeOffset]::UtcNow.ToString('O', [Globalization.CultureInfo]::InvariantCulture)
            $insert = @'
import sqlite3, sys
with sqlite3.connect(sys.argv[1]) as db:
    db.execute("INSERT INTO history (timestamp, type, target, status) VALUES (?, ?, ?, ?)",
               (sys.argv[3], 0, sys.argv[2], 0))
'@
            $insert | & $Python -X utf8 - $database $target $timestamp
            if ($LASTEXITCODE -ne 0) { throw 'Could not seed the previous Stable history.' }
            $hashes = @{}
            foreach ($relative in 'Backups/recovery.test', 'Quarantine/preserved.test') {
                $file = Join-Path $data $relative
                $null = New-Item -ItemType Directory -Path (Split-Path -Parent $file) -Force
                [IO.File]::WriteAllText($file, $relative, $utf8)
            }
            foreach ($relative in 'settings.json', 'history.db', 'Backups/recovery.test', 'Quarantine/preserved.test') {
                $hashes[$relative] = (Get-FileHash -LiteralPath (Join-Path $data $relative)).Hash
            }

            $null = Invoke-Setup "upgrade-stable-$Version" $setup '/WINCOREUPDATE /LANG=en'
            $payload = Assert-InstalledFiles
            foreach ($relative in $hashes.Keys) {
                if ((Get-FileHash -LiteralPath (Join-Path $data $relative)).Hash -cne $hashes[$relative]) {
                    throw "Upgrade altered profile data: $relative"
                }
            }
            $candidateExit = Stop-InstalledApp (Start-InstalledApp $account -PreserveSettings) $account
            $read = @'
import pathlib, sqlite3, sys
with sqlite3.connect(pathlib.Path(sys.argv[1]).as_uri() + "?mode=ro", uri=True) as db:
    print(db.execute("SELECT COUNT(*) FROM history WHERE target = ?", (sys.argv[2],)).fetchone()[0])
'@
            $rows = $read | & $Python -X utf8 - $database $target
            if ($LASTEXITCODE -ne 0) { throw 'Could not query the upgraded history.' }
            if ($rows -cne '1') { throw "Expected one previous Stable history row after upgrade, found: $rows." }

            # Restore the empty machine state for the independent fresh-install scenario.
            $uninstaller = (Get-ItemProperty -LiteralPath $entry).UninstallString.Trim('"')
            if ((Split-Path -Parent $uninstaller) -ine $install -or
                (Split-Path -Leaf $uninstaller) -notmatch '^unins\d+\.exe$') { throw 'Unexpected registered uninstaller.' }
            $log = Invoke-Setup 'uninstall-after-stable-upgrade' $uninstaller ''
            $null = Wait-Until 'the Stable upgrade uninstall to finish' {
                (Get-LogText $log) -match 'Uninstallation process succeeded\.'
            } 15
            if (@($install, $deployment, $entry, $start, $desktop) | Where-Object { Test-Path -LiteralPath $_ }) {
                throw 'The upgrade test did not restore the empty installation state.'
            }
            "$PreviousStableVersion to $Version in place; settings, SQLite, backup and quarantine SHA-256 unchanged; history row readable after launch; $payload; baseline ($baselineExit); candidate ($candidateExit)"
        }
    }

    Invoke-Scenario 'unsafe-directory-refused' {
        $unsafe = Join-Path $logs 'outside-program-files'
        $null = Invoke-Setup 'unsafe-directory-en' $setup ('/LANG=en /DIR="{0}"' -f $unsafe) $false
        if (Test-Path -LiteralPath $unsafe) { throw 'Unsafe destination was created.' }
        'outside Program Files refused, nothing created'
    }

    if ($PreviousInstaller) {
        Invoke-Scenario 'baseline-rc27-installed' {
            $previous = (Resolve-Path -LiteralPath $PreviousInstaller).Path
            $null = Invoke-Setup 'new-silent-rc27-en' $previous '/LANG=en /TASKS=desktopicon'
            if ((Get-ItemProperty -LiteralPath $entry).DisplayVersion -cne '1.0.0-rc.27') { throw 'Expected an installed RC.27 baseline.' }
            'lab RC.27 EXE installed'
        }
    } else {
        Invoke-Scenario 'fresh-install' {
            $null = Invoke-Setup 'new-silent-en' $setup '/LANG=en /TASKS=desktopicon'
            if (!(Test-Path -LiteralPath $desktop)) { throw 'The enabled desktop shortcut is missing.' }
            Assert-InstalledFiles
        }
    }

    if ($DowngradeInstaller -and !$PreviousInstaller) {
        Invoke-Scenario 'downgrade-refused' {
            $before = (Get-ItemProperty -LiteralPath $deployment).Version
            $log = Invoke-Setup 'downgrade-en' (Resolve-Path -LiteralPath $DowngradeInstaller).Path '/LANG=en' $false
            if ((Get-ItemProperty -LiteralPath $deployment).Version -cne $before -or
                (Get-ItemProperty -LiteralPath $entry).DisplayVersion -cne $Version) { throw 'The downgrade changed the installation.' }
            if ((Get-LogText $log) -notmatch 'older than the installed copy') { throw 'The downgrade message is missing from the Setup log.' }
            Assert-InstalledFiles
        }
    } else {
        Set-Result 'downgrade-refused' 'NOT-RUN' 'Pass -DowngradeInstaller with an older build of the same installer.'
    }

    $desktopSession = Test-InteractiveDesktop
    $standard = if ($desktopSession) { New-TestAccount 'wcm-std-' } else { $null }
    if ($desktopSession -and !$PreviousInstaller) {
        Invoke-Scenario 'installed-app-opens-as-standard-user' {
            $app = Start-InstalledApp $standard
            $owner = Invoke-CimMethod -InputObject (Get-CimInstance Win32_Process -Filter "ProcessId=$($app.Id)") -MethodName GetOwner
            if ($owner.User -ine $standard.Name) { throw "Unexpected app owner $($owner.User)." }
            $held = $false
            try { $probe = [IO.File]::Open($marker, 'Open', 'Read', 'None'); $probe.Dispose() }
            catch [IO.IOException] { $held = $true }
            if (!$held) { throw 'The running app does not hold its lease.' }
            "owner=$($standard.Name) lease=held " + (Stop-InstalledApp $app $standard)
        }
        Invoke-Scenario 'open-app-blocks-setup-and-uninstall' {
            $app = Start-InstalledApp $standard
            try {
                $null = Invoke-Setup 'running-app-ptbr' $setup '/LANG=ptbr' $false
                $uninstaller = (Get-ItemProperty -LiteralPath $entry).UninstallString.Trim('"')
                $null = Invoke-Setup 'running-app-uninstall' $uninstaller '' $false
                if (!(Test-Path -LiteralPath $appExe) -or !(Test-Path -LiteralPath $entry)) { throw 'Uninstall removed a running installation.' }
            } finally { $closed = Stop-InstalledApp $app $standard }
            "setup and uninstall refused while open; $closed; " + (Assert-InstalledFiles)
        }
    } else {
        $lease = [IO.File]::Open($marker, 'Open', 'Read', 'Read')
        try { $null = Invoke-Setup 'running-app-ptbr' $setup '/LANG=ptbr' $false } finally { $lease.Dispose() }
        $reason = if ($desktopSession) { 'Needs the Stable installation; this round starts from RC.27.' } else { 'No interactive desktop in this session.' }
        Set-Result 'installed-app-opens-as-standard-user' 'NOT-RUN' $reason
        Set-Result 'open-app-blocks-setup-and-uninstall' 'NOT-RUN' "$reason A file lease stood in for the running app."
    }

    foreach ($name in 'settings.json', 'History/history.db', 'Backups/recovery.test', 'Quarantine/preserved.test') {
        $file = Join-Path $userData $name
        $null = New-Item -ItemType Directory -Path (Split-Path -Parent $file) -Force
        [IO.File]::WriteAllText($file, "WinCore disposable fixture $name")
    }
    $unrelated = Join-Path $install 'preserve-test.txt'
    [IO.File]::WriteAllText($unrelated, 'Not part of the installation')

    Invoke-Scenario 'update-with-application-arguments' {
        # The application arguments of InstalledUpdate.Launch, silent here because the CI has no one to click the wizard.
        # The app elevates the verified EXE directly and a silent Setup never opens it.
        $null = Invoke-Setup 'update-app-arguments-ptbr' $setup '/WINCOREUPDATE /LANG=ptbr'
        Start-Sleep -Seconds 8
        if (@(Get-AppProcesses).Count) { throw 'Setup reopened the application after the update.' }
        'update accepted with the application arguments; no reopening; ' + (Assert-InstalledFiles)
    }

    Invoke-Scenario 'interrupted-install-repaired' {
        $interrupted = $false
        foreach ($copies in 25, 5, 1) {
            $run = Start-Setup "interrupt-install-$copies" $setup '/LANG=en'
            try {
                $null = Wait-Until 'Setup to copy files' {
                    $run.Process.HasExited -or ([regex]::Matches((Get-LogText $run.Log), 'Dest filename:').Count -ge $copies)
                } 120
                Stop-Installers
                $null = $run.Process.WaitForExit(15000)
            } finally { $run.Process.Dispose() }
            if (Test-Path -LiteralPath $pending) { $interrupted = $true; break }
        }
        if (!$interrupted) { throw 'Setup finished before it could be interrupted.' }
        if ($desktopSession -and !$PreviousInstaller) { Assert-AppRefusesToStart $standard }
        $null = Invoke-Setup 'repair-after-interrupted-install' $setup '/LANG=en'
        'interrupted with the pending marker; repaired; ' + (Assert-InstalledFiles)
    }

    Invoke-Scenario 'reinstall-es' { $null = Invoke-Setup 'reinstall-es' $setup '/LANG=es'; Assert-InstalledFiles }

    Invoke-Scenario 'legacy-registration-refused-then-proof-restores' {
        Remove-ItemProperty -LiteralPath $deployment -Name Path
        $proof = [IO.File]::ReadAllBytes($marker)
        Remove-Item -LiteralPath $marker -Force
        $log = Invoke-Setup 'legacy-registration-en' $setup '/LANG=en' $false
        if ((Get-LogText $log) -notmatch 'earlier WinCore Manager setup') { throw 'The legacy installation message is missing.' }
        [IO.File]::WriteAllBytes($marker, $proof)
        $null = Invoke-Setup 'repair-with-marker-proof-en' $setup '/LANG=en'
        'legacy message without proof; marker proof repaired Deployment\Path; ' + (Assert-InstalledFiles)
    }

    Invoke-Scenario 'interrupted-uninstall-recovery' {
        $uninstaller = (Get-ItemProperty -LiteralPath $entry).UninstallString.Trim('"')
        $run = Start-Setup 'interrupt-uninstall' $uninstaller ''
        try {
            $firstPhaseStart = $run.Process.StartTime
            $session = $run.Process.SessionId
            $timer = [Diagnostics.Stopwatch]::StartNew()
            # Inno can finish deleting the files within one ordinary Wait-Until polling interval.
            while (![IO.File]::Exists($pending) -and !$run.Process.HasExited -and $timer.Elapsed.TotalSeconds -lt 30) {
                [Threading.Thread]::Sleep(1)
            }
            if (![IO.File]::Exists($pending)) { throw 'The uninstaller did not reach an interruptible pending state.' }
            Stop-UninstallWorker $session $firstPhaseStart
            if (!$run.Process.WaitForExit(15000)) { throw 'The uninstaller launcher did not terminate.' }
        } finally { $run.Process.Dispose() }
        if (!(Test-Path -LiteralPath $pending) -or (Get-LogText $run.Log) -match 'Uninstallation process succeeded') {
            throw 'The uninstaller completed before interruption could be verified.'
        }
        if ($desktopSession -and !$PreviousInstaller -and (Test-Path -LiteralPath $appExe)) {
            Assert-AppRefusesToStart $standard
        }
        $pathKept = [bool](Get-ItemProperty -LiteralPath $deployment -Name Path -ErrorAction SilentlyContinue)
        $registered = Test-Path -LiteralPath $entry
        if ($pathKept -or $registered -and (Test-Path -LiteralPath $marker)) {
            $null = Invoke-Setup 'repair-after-interrupted-uninstall' $setup '/LANG=en /TASKS=desktopicon'
            "interrupted; ownership proof retained; repaired in place; " + (Assert-InstalledFiles)
        } else {
            $log = Invoke-Setup 'unregistered-interrupted-uninstall-refused' $setup '/LANG=en' $false
            if ((Get-LogText $log) -notmatch 'This folder already exists or contains a redirected path|earlier WinCore Manager setup') {
                throw 'Setup did not report that ownership of the interrupted installation could not be proven.'
            }
            if ((Get-Content -LiteralPath $unrelated -Raw) -cne 'Not part of the installation') {
                throw 'Setup changed the unrelated file while refusing to repair.'
            }
            $preserved = "$install interrupted $([guid]::NewGuid().ToString('N'))"
            [IO.Directory]::Move($install, $preserved)
            $null = Invoke-Setup 'clean-install-after-interrupted-uninstall' $setup '/LANG=en /TASKS=desktopicon'
            Copy-Item -LiteralPath (Join-Path $preserved 'preserve-test.txt') -Destination $unrelated
            "interrupted; unproven folder refused and preserved; clean install verified; " + (Assert-InstalledFiles)
        }
    }

    $portableApp = Join-Path $logs 'portable\WinCoreManager\WinCoreManager.exe'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, (Join-Path $logs 'portable'))
    if (!(Test-Path -LiteralPath $portableApp -PathType Leaf)) { throw 'Missing portable coexistence fixture.' }
    $installedCommand = '"{0}" --windows-startup' -f $appExe
    $portableCommand = '"{0}" --windows-startup' -f $portableApp
    Set-StartupEntries 'HKCU:' $installedCommand $portableCommand

    $second = $null
    try {
        $second = New-TestAccount 'wcm-two-'
        $sleeper = Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" `
            -ArgumentList '-NoProfile -NonInteractive -Command Start-Sleep -Seconds 1800' -Credential $second.Credential `
            -LoadUserProfile -WorkingDirectory "$env:SystemRoot\System32" -WindowStyle Hidden -PassThru
        $null = Wait-Until 'the second profile hive' { Test-Path -LiteralPath "Registry::HKEY_USERS\$($second.Sid)\Software" } 60
        Set-StartupEntries "Registry::HKEY_USERS\$($second.Sid)" $installedCommand $portableCommand
    } catch {
        Set-Result 'second-loaded-profile-startup-cleanup' 'FAIL' "Could not load a second profile: $($_.Exception.Message)"
        throw
    }

    Invoke-Scenario 'uninstall-without-deployment-path' {
        Remove-ItemProperty -LiteralPath $deployment -Name Path
        $registeredUninstaller = (Get-ItemProperty -LiteralPath $entry).UninstallString.Trim('"')
        if ((Split-Path -Parent $registeredUninstaller) -ine $install -or
            (Split-Path -Leaf $registeredUninstaller) -notmatch '^unins\d+\.exe$') { throw 'Unexpected registered uninstaller.' }
        $uninstallLog = Invoke-Setup 'uninstall' $registeredUninstaller ''
        $null = Wait-Until 'the Inno uninstall worker to finish' {
            (Get-LogText $uninstallLog) -match 'Uninstallation process succeeded\.'
        } 15
        $remaining = @(@($marker, $pending, $entry, $deployment, $desktop, $start, $appExe) |
            Where-Object { Test-Path -LiteralPath $_ })
        if ($remaining.Count) {
            throw "Owned files or registration survived uninstall: $($remaining -join ', ')."
        }
        if (!(Test-Path -LiteralPath $unrelated) -or
            @(Get-ChildItem -LiteralPath $userData -Recurse -File | Where-Object {
                [IO.File]::ReadAllText($_.FullName).StartsWith('WinCore disposable fixture ')
            }).Count -ne 4) { throw 'Uninstall altered unrelated files or personal data.' }
        'marker proof accepted; owned files removed; unrelated file and four profile fixtures kept'
    }

    Invoke-Scenario 'second-loaded-profile-startup-cleanup' {
        Assert-StartupCleaned 'HKCU:' $portableCommand
        Assert-StartupCleaned "Registry::HKEY_USERS\$($second.Sid)" $portableCommand
        if (!(Test-Path -LiteralPath $portableApp -PathType Leaf)) { throw 'Uninstall removed the portable executable.' }
        'installed entry removed from both loaded profiles; portable entry and executable kept'
    }
}
finally {
    Stop-Installers
    if ($sleeper -and !$sleeper.HasExited) { $sleeper.Kill() }
    foreach ($account in $accounts) {
        try {
            Get-Process -IncludeUserName -ErrorAction SilentlyContinue | Where-Object { $_.UserName -like "*\$($account.Name)" } |
                Stop-Process -Force -ErrorAction SilentlyContinue
            Start-Sleep -Seconds 2
            Get-CimInstance Win32_UserProfile -Filter "SID='$($account.Sid)'" | Remove-CimInstance -ErrorAction SilentlyContinue
            Remove-LocalUser -SID $account.Sid -ErrorAction SilentlyContinue
        } catch { Write-Warning "Could not remove the test account $($account.Name): $($_.Exception.Message)" }
    }
    Save-Results
}

$failed = @($results.Keys | Where-Object { $results[$_].status -eq 'FAIL' })
if ($failed.Count) { throw "Failed scenarios: $($failed -join ', ')" }
$executed = @($results.Keys | Where-Object { $results[$_].status -eq 'PASS' })
$notRun = @($results.Keys | Where-Object { $results[$_].status -eq 'NOT-RUN' })
Write-Host "PASS installed lifecycle: $($executed.Count) scenarios executed; NOT-RUN: $($notRun -join ', ')"
