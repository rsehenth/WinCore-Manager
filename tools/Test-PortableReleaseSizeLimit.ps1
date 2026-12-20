$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$footprint = Join-Path $PSScriptRoot 'Test-PortableReleaseFootprint.ps1'
$artifactGate = Join-Path $PSScriptRoot 'Test-ReleaseChecksums.ps1'
$temp = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path
$version = '1.1.5-rc.1'
$root = Join-Path $temp ('wincore-zip-size-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $root
$package = Join-Path $root "WinCoreManager-$version-win-x64-portable.zip"
$ceiling = 104857600

function Set-PackageLength([long] $Length) {
    $file = [IO.File]::OpenWrite($package)
    try { $file.SetLength($Length) }
    finally { $file.Dispose() }
}

function Assert-Rejected([string] $Name, [scriptblock] $Check, [string] $Message) {
    try { & $Check | Out-Null }
    catch {
        if (!$_.Exception.Message.Contains($Message)) { throw }
        Write-Host "PASS $Name"
        return
    }
    throw "Expected refusal: $Name"
}

$verifyArtifacts = @{
    ReleaseDirectory = $root
    Mode = 'UnsignedCandidate'
    Version = $version
    ExpectedCommit = ('0' * 40)
}

try {
    # Only the portable file should be subject to the ceiling. The fixture reaches the checksum check at the exact limit.
    $source = [IO.File]::Create((Join-Path $root "WinCoreManager-$version-source.zip"))
    try { $source.SetLength($ceiling + 1) }
    finally { $source.Dispose() }
    [IO.File]::WriteAllText((Join-Path $root 'SHA256SUMS.txt'), "fixture")

    Set-PackageLength ($ceiling - 1)
    & $footprint -Package $package -SizeOnly
    Write-Host "PASS footprint accepts $($ceiling - 1) bytes"

    Set-PackageLength $ceiling
    & $footprint -Package $package -SizeOnly
    Write-Host "PASS footprint accepts $ceiling bytes"
    Assert-Rejected 'artifact gate proceeds to checksums at the ceiling' {
        & $artifactGate @verifyArtifacts
    } 'SHA256SUMS.txt has an unexpected number of entries.'

    Set-PackageLength ($ceiling + 1)
    $sizeError = "Portable ZIP is $($ceiling + 1) bytes, above the $ceiling budget."
    Assert-Rejected 'packaging footprint rejects one byte over the ceiling' {
        & $footprint -Package $package -RequireWebView2
    } $sizeError
    Assert-Rejected 'artifact gate rejects one byte over the ceiling before checksums' {
        & $artifactGate @verifyArtifacts
    } $sizeError
}
finally {
    foreach ($path in @($package, (Join-Path $root "WinCoreManager-$version-source.zip"), (Join-Path $root 'SHA256SUMS.txt'))) {
        if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }
    }
    [IO.Directory]::Delete($root)
}
