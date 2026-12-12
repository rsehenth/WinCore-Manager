<#
.SYNOPSIS
Runs the real x64 installer lifecycle on a disposable Windows machine.
.DESCRIPTION
The hosted CI runner is disposable. For a separate virtual machine, pass -DisposableWindows
only from inside that machine. The test refuses a preexisting WinCore installation.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+(?:-rc\.\d+)?$')] [string] $Version,
    [Parameter(Mandatory)] [string] $EvidenceDirectory,
    [switch] $DisposableWindows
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

Add-Type -AssemblyName System.IO.Compression.FileSystem
$release = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$logs = (New-Item -ItemType Directory -Path $EvidenceDirectory -Force).FullName
$setup = Join-Path $release "WinCoreManager-$Version-win-x64-setup.exe"
$zip = Join-Path $release "WinCoreManager-$Version-win-x64-portable.zip"
$install = Join-Path $env:ProgramFiles 'WinCore Manager'
$deployment = 'HKLM:\SOFTWARE\WinCoreManager\Deployment'
$entry = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{7E5B1C3A-9D42-4F6B-8A17-2C0E5D9B4F31}_is1'
$marker = Join-Path $install 'WinCoreManager.installed'
$pending = Join-Path $install 'WinCoreManager.installing'
$start = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'WinCore Manager.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'WinCore Manager.lnk'
$userData = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'WinCoreManager\Installed'
if (@($install, $deployment, $entry, $start, $desktop, $userData) | Where-Object { Test-Path -LiteralPath $_ }) {
    throw 'The disposable machine must start without WinCore Manager files and registration.'
}

function Invoke-Setup([string] $Name, [string] $Image, [string] $Arguments, [bool] $ExpectSuccess = $true) {
    $file = Join-Path $logs "$Name.log"
    $flags = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="{0}" {1}' -f $file, $Arguments
    $process = Start-Process -FilePath $Image -ArgumentList $flags -PassThru -WindowStyle Hidden
    try {
        if (!$process.WaitForExit(180000)) { throw "Timed out in $Name." }
        if (($process.ExitCode -eq 0) -ne $ExpectSuccess) { throw "$Name exited with $($process.ExitCode)." }
        Write-Host "PASS $Name exit=$($process.ExitCode)"
    } finally { $process.Dispose() }
}

function Assert-InstalledFiles {
    $app = Get-ItemProperty -LiteralPath $entry
    if ($app.DisplayVersion -cne $Version -or $app.'Inno Setup: App Path' -ine $install -or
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
    Write-Host "PASS $count shared payload files match the portable ZIP"
}

$unsafe = Join-Path $logs 'outside-program-files'
Invoke-Setup 'unsafe-directory-en' $setup ('/LANG=en /DIR="{0}"' -f $unsafe) $false
if (Test-Path -LiteralPath $unsafe) { throw 'Unsafe destination was created.' }
Invoke-Setup 'new-silent-en' $setup '/LANG=en /TASKS=desktopicon'
Assert-InstalledFiles
if (!(Test-Path -LiteralPath $desktop)) { throw 'The enabled desktop shortcut is missing.' }

$lease = [IO.File]::Open($marker, 'Open', 'Read', 'Read')
try { Invoke-Setup 'running-app-ptbr' $setup '/LANG=ptbr' $false }
finally { $lease.Dispose() }
Assert-InstalledFiles

foreach ($name in 'settings.json', 'History/history.db', 'Backups/recovery.test', 'Quarantine/preserved.test') {
    $file = Join-Path $userData $name
    $null = New-Item -ItemType Directory -Path (Split-Path -Parent $file) -Force
    [IO.File]::WriteAllText($file, "WinCore disposable fixture $name")
}
$unrelated = Join-Path $install 'preserve-test.txt'
[IO.File]::WriteAllText($unrelated, 'Not part of the installation')
[IO.File]::WriteAllText($pending, 'interruption fixture')
Invoke-Setup 'resume-update-ptbr' $setup '/WINCOREUPDATE /LANG=ptbr'
Assert-InstalledFiles
Invoke-Setup 'reinstall-es' $setup '/LANG=es'
Assert-InstalledFiles

$registeredUninstaller = (Get-ItemProperty -LiteralPath $entry).UninstallString.Trim('"')
if ((Split-Path -Parent $registeredUninstaller) -ine $install -or
    (Split-Path -Leaf $registeredUninstaller) -notmatch '^unins\d+\.exe$') {
    throw 'Unexpected registered uninstaller.'
}
Invoke-Setup 'uninstall' $registeredUninstaller ''
if (@($marker, $pending, $entry, $deployment, $desktop, $start, (Join-Path $install 'WinCoreManager.exe')) |
    Where-Object { Test-Path -LiteralPath $_ }) { throw 'Owned files or registration survived uninstall.' }
if (!(Test-Path -LiteralPath $unrelated) -or
    @(Get-ChildItem -LiteralPath $userData -Recurse -File | Where-Object {
        [IO.File]::ReadAllText($_.FullName).StartsWith('WinCore disposable fixture ')
    }).Count -ne 4) { throw 'Uninstall altered unrelated files or personal data.' }
Write-Host 'PASS installed lifecycle and preservation'
