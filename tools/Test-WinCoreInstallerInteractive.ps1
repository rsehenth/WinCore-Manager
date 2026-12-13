<#
.SYNOPSIS
Interactive installed-distribution scenarios for a disposable Windows VM.
.DESCRIPTION
Run from the signed-in test account without elevation, after Test-WinCoreInstaller.ps1 or a manual Stable install.
UpdateViaUac reproduces InstalledUpdate.LaunchAsync: Setup starts without elevation, the operator answers the real UAC
prompt, the app closes only after Setup reports elevation, and Setup reopens it with the operator's standard token.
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
Add-Type -Namespace WinCoreInteractive -Name Native -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
public static extern System.IntPtr OpenEventW(uint access, bool inherit, string name);
[System.Runtime.InteropServices.DllImport("kernel32.dll")]
public static extern bool CloseHandle(System.IntPtr handle);
'@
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

function Test-Signal([string] $Name) {
    $handle = [WinCoreInteractive.Native]::OpenEventW(0x00100000, $false, $Name)
    $lastError = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
    if ($handle -ne [IntPtr]::Zero) { $null = [WinCoreInteractive.Native]::CloseHandle($handle); return $true }
    # Administrator Protection's account owns the event: it exists but denies this user.
    return $lastError -eq 5
}

function Write-Settings([string[]] $Accounts) {
    $null = New-Item -ItemType Directory -Force -Path $data
    $settings = [ordered]@{ Language = 'en-US'; Theme = 'Light'; CheckUpdatesOnStartup = $false; AskBeforeClosing = $false }
    if ($Accounts) { $settings.AdministratorStartupAccounts = $Accounts }
    [IO.File]::WriteAllText((Join-Path $data 'settings.json'), ($settings | ConvertTo-Json), $utf8)
}

try {
    if ($Scenario -eq 'UpdateViaUac') {
        if (!$Setup) { throw 'Pass -Setup with the candidate installer.' }
        Write-Settings @()
        $versionBefore = (Get-ItemProperty -LiteralPath $deployment).Version
        $app = Start-Process -FilePath $appExe -WorkingDirectory $install -PassThru
        $null = Wait-Until 'the installed app' { Get-Shell $app } 90
        $updates = New-Item -ItemType Directory -Force -Path (Join-Path $data 'Updates')
        $staged = Join-Path $updates.FullName ([guid]::NewGuid().ToString('N') + '.exe')
        Copy-Item -LiteralPath (Resolve-Path -LiteralPath $Setup).Path -Destination $staged
        $id = [guid]::NewGuid().ToString('N')
        $log = Join-Path $logs "update-via-uac-$($Consent.ToLowerInvariant()).log"
        $arguments = '/SILENT /NORESTART /WINCOREUPDATE /WINCOREUPDATEID={0} /LANG=en /LOG="{1}"' -f $id, $log
        $setupProcess = Start-Process -FilePath $staged -ArgumentList $arguments -WorkingDirectory "$env:SystemRoot\System32" -PassThru
        Write-Host "Answer the UAC prompt now: $Consent."
        $signal = "Local\WinCoreManager.UpdateSetup.$id"
        $outcome = Wait-Until 'Setup to report elevation or to end' {
            if (Test-Signal $signal) { 'Elevated' } elseif ($setupProcess.HasExited) { 'Exited' } else { $null }
        } 600
        if ($Consent -eq 'Refuse') {
            if ($outcome -ne 'Exited') { throw "A refused prompt reported $outcome." }
            if (!(Get-Shell $app)) { throw 'The app did not stay open after the refused prompt.' }
            Close-App $app
            if ((Get-ItemProperty -LiteralPath $deployment).Version -cne $versionBefore) { throw 'A refused update changed the installation.' }
            $result.detail = 'UAC refused: Setup ended first, the app stayed open and closed cleanly, installation unchanged'
        } else {
            if ($outcome -ne 'Elevated') { throw "An approved prompt reported $outcome." }
            Close-App $app
            if (!$setupProcess.WaitForExit(300000) -or $setupProcess.ExitCode -ne 0) { throw 'Setup did not complete.' }
            if ((Get-Content -LiteralPath $log -Raw) -notmatch 'Reopened WinCore Manager as the original user\.') { throw 'Setup did not reopen the app.' }
            $reopened = Wait-Until 'the reopened app' {
                Get-CimInstance Win32_Process -Filter "Name='WinCoreManager.exe'" | Where-Object {
                    $_.CommandLine -match '--setup-finish' -and (Invoke-CimMethod -InputObject $_ -MethodName GetOwnerSid).Sid -ceq $sid
                } | Select-Object -First 1
            } 60
            $process = Get-Process -Id $reopened.ProcessId
            # The app exits at once when --setup-finish receives a privileged token, so a live shell proves a standard token.
            $null = Wait-Until 'the reopened main window' { Get-Shell $process } 90
            Start-Sleep -Seconds 5
            if (!(Get-Shell $process)) { throw 'The reopened app did not stay open.' }
            Close-App $process
            $result.detail = "UAC approved: app closed after elevation, Setup exit=0, reopened as $sid with a standard token, clean exit"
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
