<#
.SYNOPSIS
Interactive installed-distribution scenarios for a disposable Windows VM.
.DESCRIPTION
Run from the signed-in test account without elevation, after Test-WinCoreInstaller.ps1 or a manual Stable install.
UpdateViaUac reproduces InstalledUpdate.Launch: the verified EXE is elevated directly (runas) with the application
arguments, the operator answers the real UAC prompt and completes the wizard keeping "Open WinCore Manager when finished" selected, and the
app must open once, without elevation.
AdministratorProtection needs TypeOfAdminApprovalMode=2 and a restart. Each run writes <scenario>-<consent>.json.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidateSet('UpdateViaUac', 'AdministratorProtection')] [string] $Scenario,
    [Parameter(Mandatory)] [string] $EvidenceDirectory,
    [string] $Setup,
    [ValidateSet('Approve', 'Refuse')] [string] $Consent = 'Approve',
    [switch] $DisposableWindows
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$system = Get-CimInstance Win32_ComputerSystem
if (!$DisposableWindows -or $system.Model -notmatch 'Virtual Machine|VMware|VirtualBox|KVM|QEMU') {
    throw 'Run these interactive scenarios inside a disposable Windows virtual machine.'
}
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
try {
    if (([Security.Principal.WindowsPrincipal]::new($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run the interactive scenarios without elevation.'
    }
    $sid = $identity.User.Value
} finally { $identity.Dispose() }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$logs = (New-Item -ItemType Directory -Force -Path $EvidenceDirectory).FullName
$install = Join-Path $env:ProgramFiles 'WinCore Manager'
$appExe = Join-Path $install 'WinCoreManager.exe'
$deployment = 'HKLM:\SOFTWARE\WinCoreManager\Deployment'
$data = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'WinCoreManager\Installed'
$utf8 = [Text.UTF8Encoding]::new($false)
if (!(Test-Path -LiteralPath (Join-Path $install 'WinCoreManager.installed'))) { throw 'Install the Stable candidate first.' }
$result = [ordered]@{ scenario = $Scenario; consent = $Consent; status = 'FAIL'; detail = ''; at = (Get-Date).ToString('o') }

function Wait-Until([string] $Description, [scriptblock] $Condition, [int] $Seconds = 30) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $Seconds) {
        try { $value = & $Condition; if ($value) { return $value } }
        catch [System.Windows.Automation.ElementNotAvailableException] { }
        Start-Sleep -Milliseconds 200
    }
    throw "Timed out waiting for $Description."
}

function Find-Id($Scope, [string] $Id) {
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    $Scope.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Get-Shell([Diagnostics.Process] $Process) {
    $Process.Refresh()
    if ($Process.HasExited -or $Process.MainWindowHandle -eq [IntPtr]::Zero) { return $null }
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($Process.MainWindowHandle)
    if (Find-Id $window 'SidebarToggle') { return $window }
    return $null
}

function Close-App([Diagnostics.Process] $Process) {
    try {
        if (!$Process.CloseMainWindow() -or !$Process.WaitForExit(40000) -or $Process.ExitCode -ne 0) {
            throw 'The installed app did not close cleanly.'
        }
    } finally { if (!$Process.HasExited) { $Process.Kill() } }
}

function Write-Settings([string[]] $Accounts) {
    $null = New-Item -ItemType Directory -Force -Path $data
    $settings = [ordered]@{ Language = 'en-US'; Theme = 'Light'; CheckUpdatesOnStartup = $false; AskBeforeClosing = $false; WelcomeBoardVersion = '999.0.0' }
    if ($Accounts) { $settings.AdministratorStartupAccounts = $Accounts }
    [IO.File]::WriteAllText((Join-Path $data 'settings.json'), ($settings | ConvertTo-Json), $utf8)
}

try {
    if ($Scenario -eq 'UpdateViaUac') {
        if (!$Setup) { throw 'Pass -Setup with the candidate installer.' }
        Write-Settings @()
        $settingsHash = (Get-FileHash -LiteralPath (Join-Path $data 'settings.json')).Hash
        $versionBefore = (Get-ItemProperty -LiteralPath $deployment).Version
        $app = Start-Process -FilePath $appExe -WorkingDirectory $install -PassThru
        $null = Wait-Until 'the installed app' { Get-Shell $app } 90
        $updates = New-Item -ItemType Directory -Force -Path (Join-Path $data 'Updates')
        $staged = Join-Path $updates.FullName ([guid]::NewGuid().ToString('N') + '.exe')
        Copy-Item -LiteralPath (Resolve-Path -LiteralPath $Setup).Path -Destination $staged
        $log = Join-Path $logs "update-via-uac-$($Consent.ToLowerInvariant()).log"
        Write-Host "Answer the UAC prompt now: $Consent. When approved, complete the wizard and keep the option to open the app selected."
        $setupProcess = $null
        try {
            $setupProcess = Start-Process -FilePath $staged -Verb RunAs -WorkingDirectory "$env:SystemRoot\System32" -PassThru `
                -ArgumentList ('/WINCOREUPDATE /NORESTART /LANG=en /LOG="{0}"' -f $log)
        } catch { Write-Host "Elevation was not granted: $($_.Exception.Message)" }
        if ($Consent -eq 'Refuse') {
            if ($setupProcess) { throw 'A refused prompt started Setup.' }
            if (!(Get-Shell $app)) { throw 'The app did not stay open after the refused prompt.' }
            Close-App $app
            if ((Get-ItemProperty -LiteralPath $deployment).Version -cne $versionBefore) { throw 'A refused update changed the installation.' }
            $result.detail = 'UAC refused: no Setup started, the app stayed open and closed cleanly, installation unchanged'
        } else {
            if (!$setupProcess) { throw 'An approved prompt did not start Setup.' }
            # The app closes right after it hands the elevated Setup over; Setup waits for its lease.
            Close-App $app
            if (!$setupProcess.WaitForExit(900000) -or $setupProcess.ExitCode -ne 0) { throw 'Setup did not complete.' }
            # The elevated --setup-finish process hands over to the standard desktop user and ends.
            Start-Sleep -Seconds 10
            $opened = @(Get-Process WinCoreManager -ErrorAction SilentlyContinue)
            if ($opened.Count -ne 1) { throw "Setup should open the app exactly once; found $($opened.Count)." }
            $reopened = $opened[0]
            $null = Wait-Until 'the app opened by Setup' { Get-Shell $reopened } 90
            # An elevated process does not expose its token to this standard session.
            try { $null = $reopened.Handle } catch { throw 'The app opened by Setup is elevated.' }
            if ((Get-FileHash -LiteralPath (Join-Path $data 'settings.json')).Hash -cne $settingsHash) { throw 'The update changed the profile settings.' }
            Close-App $reopened
            $result.detail = 'UAC approved: verified EXE elevated directly, Setup exit=0, app opened once without elevation by the final page, profile kept, clean close'
        }
        if (Test-Path -LiteralPath $staged) { Remove-Item -LiteralPath $staged -Force }
    } else {
        $policy = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -ErrorAction SilentlyContinue).TypeOfAdminApprovalMode
        if ($policy -ne 2) {
            $result.status = 'NOT-RUN'
            $result.detail = 'Administrator Protection is off (TypeOfAdminApprovalMode is not 2).'
            return
        }
        $key = [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($sid))).Replace('-', '')
        Write-Settings @($key)
        $app = Start-Process -FilePath $appExe -WorkingDirectory $install -PassThru
        $notice = Wait-Until 'the Administrator Protection notice' {
            $root = [System.Windows.Automation.AutomationElement]::RootElement
            $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $app.Id)
            $root.FindAll([System.Windows.Automation.TreeScope]::Children, $condition) | Where-Object {
                $_.Current.ClassName -eq '#32770'
            } | Select-Object -First 1
        } 60
        if (@(Get-Process consent -ErrorAction SilentlyContinue).Count) { throw 'A UAC prompt appeared under Administrator Protection.' }
        $texts = $notice.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Text)) | ForEach-Object { $_.Current.Name }
        if (($texts -join ' ') -notmatch 'Administrator Protection') { throw "Unexpected notice: $($texts -join ' ')" }
        $ok = $notice.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Button))
        $ok.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $null = Wait-Until 'the main window in standard mode' { Get-Shell $app } 90
        $saved = Get-Content -LiteralPath (Join-Path $data 'settings.json') -Raw | ConvertFrom-Json
        if (@($saved.AdministratorStartupAccounts) -contains $key) { throw 'The preference stayed enabled.' }
        Close-App $app
        $again = Start-Process -FilePath $appExe -WorkingDirectory $install -PassThru
        $window = Wait-Until 'the second launch' { Get-Shell $again } 90
        if (@(Get-Process consent -ErrorAction SilentlyContinue).Count) { throw 'The second launch asked for elevation.' }
        $settingsItem = Wait-Until 'Settings navigation' {
            $condition = [System.Windows.Automation.AndCondition]::new(
                [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, 'Settings'),
                [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::RadioButton))
            $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        }
        $settingsItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $toggle = Wait-Until 'the administrator option' { Find-Id $window 'AlwaysRunAsAdministratorToggle' }
        if ($toggle.Current.IsEnabled) { throw 'The option can still be enabled under Administrator Protection.' }
        if (!(Find-Id $window 'AdministratorProtectionNotice')) { throw 'The Settings explanation is missing.' }
        Close-App $again
        $result.detail = 'notice shown once without UAC; preference removed; second launch silent; option disabled with explanation'
    }
    $result.status = 'PASS'
}
catch { $result.detail = $_.Exception.Message; throw }
finally {
    [IO.File]::WriteAllText((Join-Path $logs "$Scenario-$($Consent.ToLowerInvariant()).json"), ($result | ConvertTo-Json), $utf8)
    Write-Host "$($result.status) $Scenario $($result.detail)"
}
