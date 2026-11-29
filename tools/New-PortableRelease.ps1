<#
.SYNOPSIS
Builds the release artifacts from one set of binaries: portable ZIP, installer and SHA256SUMS.txt.
.DESCRIPTION
The SensorHost administrative gate is always built closed. Nothing is installed on this computer.
Requires the .NET SDK from global.json, the Visual C++ build tools (native AOT) and Inno Setup 6.7 or newer.
#>
[CmdletBinding()]
param(
    [string] $Dotnet = 'dotnet',
    [string] $ReleaseDirectory,
    [string] $InnoCompiler,
    [string] $RuntimeVersion = '10.0.15'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$encoding = [Text.UTF8Encoding]::new($false)
[xml] $props = Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw
$version = $props.Project.PropertyGroup.Version.'#text'
if ($version -cnotmatch '^(\d+\.\d+\.\d+)(?:-rc\.(\d+))?$') { throw "Invalid version: $version" }
$numericVersion = '{0}.{1}' -f $Matches[1], $(if ($Matches[2]) { $Matches[2] } else { 0 })

if (!$InnoCompiler) {
    $InnoCompiler = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (!$InnoCompiler) { throw 'Inno Setup compiler not found. Pass -InnoCompiler.' }
# The native AOT link step locates the C++ tools through vswhere.
$env:PATH += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"

if (!$ReleaseDirectory) { $ReleaseDirectory = Join-Path $repo "artifacts/release-$version" }
$release = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReleaseDirectory)
$zipName = "WinCoreManager-$version-win-x64-portable.zip"
$zip = Join-Path $release $zipName
$setup = Join-Path $release "WinCoreManager-$version-win-x64-setup.exe"
$sums = Join-Path $release 'SHA256SUMS.txt'
foreach ($file in @($zip, $setup, $sums)) {
    if (Test-Path -LiteralPath $file) { throw "Release artifact already exists: $file" }
}
$null = New-Item -ItemType Directory -Force -Path $release
$scratch = (New-Item -ItemType Directory -Path (Join-Path $release ".build-$([guid]::NewGuid().ToString('N'))")).FullName
$portable = Join-Path $scratch 'WinCoreManager'

function Get-Sha256([string] $Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Publish-Project([string] $Name, [string] $Destination, [string[]] $ExtraArguments) {
    $options = @(
        '-c', 'Release', '-r', 'win-x64', '-warnaserror', '--nologo',
        '-p:DebugType=None', '-p:DebugSymbols=false', '-p:IncludeSourceRevisionInInformationalVersion=false',
        '-p:ContinuousIntegrationBuild=true', '-p:WinCoreSensorAdministrativeHomologated=false',
        '--artifacts-path', (Join-Path $scratch "build/$Name"), '-o', $Destination
    )
    & $Dotnet publish "src/$Name/$Name.csproj" @options @ExtraArguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $Name ($LASTEXITCODE)." }
}

function Assert-Exit([string] $Image, [int] $Expected, [string[]] $Arguments) {
    $start = @{ FilePath = $Image; WorkingDirectory = (Split-Path -Parent $Image); WindowStyle = 'Hidden'; PassThru = $true }
    if ($Arguments) { $start.ArgumentList = $Arguments }
    $process = Start-Process @start
    try {
        $null = $process.Handle
        if (!$process.WaitForExit(30000)) { throw "$Image timed out." }
        if ($process.ExitCode -ne $Expected) { throw "$Image $Arguments returned $($process.ExitCode), expected $Expected." }
    } finally { $process.Dispose() }
}

Push-Location -LiteralPath $repo
try {
    $selfContained = @('--self-contained', 'true', "-p:RuntimeFrameworkVersion=$RuntimeVersion")
    $hostDirectory = Join-Path $portable 'SensorHost'
    # SensorHost stays framework-dependent: it uses the machine-wide .NET runtime, serviced by Windows.
    Publish-Project 'WinCore.SensorHost' $hostDirectory @('--self-contained', 'false', '-p:PublishSingleFile=true')
    $hostPayload = [ordered]@{
        'WinCore.SensorHost.exe' = 'WinCoreSensorHostSha256'
        'MonoPosixHelper.dll'    = 'WinCoreSensorHostMonoSha256'
        'libMonoPosixHelper.dll' = 'WinCoreSensorHostLibMonoSha256'
    }
    $actual = @(Get-ChildItem -LiteralPath $hostDirectory -Recurse -File | ForEach-Object { $_.FullName.Substring($hostDirectory.Length + 1) })
    if (Compare-Object @($hostPayload.Keys) $actual -CaseSensitive) { throw 'Unexpected SensorHost payload.' }
    $pins = @(foreach ($name in $hostPayload.Keys) { "-p:$($hostPayload[$name])=$(Get-Sha256 (Join-Path $hostDirectory $name))" })

    $setupOutput = Join-Path $scratch 'sensor-setup'
    Publish-Project 'WinCore.SensorSetup' $setupOutput (@('-p:PublishAot=true', "-p:RuntimeFrameworkVersion=$RuntimeVersion") + $pins)
    $helperSetup = Join-Path $setupOutput 'WinCore.SensorSetup.exe'
    $null = New-Item -ItemType Directory -Force -Path $portable
    Copy-Item -LiteralPath $helperSetup -Destination $portable
    $pins += "-p:WinCoreSensorSetupSha256=$(Get-Sha256 $helperSetup)"

    Publish-Project 'WinCoreManager' $portable ($pins + $selfContained + '-p:WinCoreBuildChannel=Candidate')

    $updaterOutput = Join-Path $scratch 'updater'
    Publish-Project 'WinCoreManager.Update' $updaterOutput ($selfContained + @('-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:PublishTrimmed=true'))
    $updater = Join-Path $updaterOutput 'WinCoreManager.Update.exe'
    $null = New-Item -ItemType Directory -Path (Join-Path $portable 'Recovery'), (Join-Path $portable 'Data')
    Copy-Item -LiteralPath $updater -Destination $portable
    Copy-Item -LiteralPath $updater -Destination (Join-Path $portable 'Recovery/WinCoreManager.Recover.exe')
    Copy-Item -LiteralPath 'tasks/RECUPERACAO-RECOVERY.md' -Destination $portable
    [IO.File]::WriteAllText((Join-Path $portable 'settings.json'), '{"PortableMode":true}' + [char]10, $encoding)

    $excluded = @('settings.json', 'RECUPERACAO-RECOVERY.md', 'Recovery/WinCoreManager.Recover.exe')
    $paths = [string[]] @(Get-ChildItem -LiteralPath $portable -File -Recurse | ForEach-Object {
        $_.FullName.Substring($portable.Length + 1).Replace('\', '/')
    } | Where-Object { $_ -cnotin $excluded })
    [Array]::Sort($paths, [StringComparer]::Ordinal)
    $rows = foreach ($path in $paths) { "$(Get-Sha256 (Join-Path $portable $path))  $path" }
    [IO.File]::WriteAllLines((Join-Path $portable 'WinCoreManager.package.sha256'), [string[]] $rows, $encoding)

    $draftZip = Join-Path $scratch $zipName
    [IO.Compression.ZipFile]::CreateFromDirectory($portable, $draftZip, [IO.Compression.CompressionLevel]::Optimal, $true)
    & (Join-Path $PSScriptRoot 'Test-PortableReleaseFootprint.ps1') -Package $draftZip | Out-Host

    # Smoke the extracted ZIP: layout and hashes, SensorHost refusing a normal token, administrative gate closed.
    $smoke = Join-Path $scratch 'smoke'
    [IO.Compression.ZipFile]::ExtractToDirectory($draftZip, $smoke)
    $app = Join-Path $smoke 'WinCoreManager'
    Assert-Exit (Join-Path $app 'WinCoreManager.exe') 0 @('--verify-wincore-package', $version)
    Assert-Exit (Join-Path $app 'SensorHost/WinCore.SensorHost.exe') 3
    Assert-Exit (Join-Path $app 'SensorHost/WinCore.SensorHost.exe') 20 @('--sensor-service')
    foreach ($verb in 'install', 'repair', 'remove') {
        Assert-Exit (Join-Path $app 'WinCore.SensorSetup.exe') 20 @($verb, 'S-1-5-21-1-2-3-1001')
    }

    & $InnoCompiler '/Qp' "/DAppVersion=$version" "/DNumericVersion=$numericVersion" "/DSourceDir=$portable" "/DOutputDir=$scratch" `
        (Join-Path $repo 'installer/WinCoreManager.iss') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)." }
    $draftSetup = Join-Path $scratch ([IO.Path]::GetFileName($setup))

    Move-Item -LiteralPath $draftZip -Destination $zip
    Move-Item -LiteralPath $draftSetup -Destination $setup
    [IO.File]::WriteAllText($sums, (@(
        "$(Get-Sha256 $setup)  $([IO.Path]::GetFileName($setup))"
        "$(Get-Sha256 $zip)  $zipName"
    ) -join "`n") + "`n", $encoding)
    Get-Content -LiteralPath $sums | Out-Host
}
finally {
    Pop-Location
    $work = Get-Item -LiteralPath $scratch
    if ($work.Parent.FullName -ieq (Resolve-Path -LiteralPath $release).Path -and
        $work.Name -cmatch '^\.build-[a-f0-9]{32}$' -and
        !($work.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $work.FullName -Recurse -Force
    }
}
