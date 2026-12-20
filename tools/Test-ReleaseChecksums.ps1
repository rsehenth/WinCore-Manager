<#
.SYNOPSIS
Verifies the exact artifact set for an explicit release mode and returns its source commit.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory)] [ValidateSet('SignedCandidate', 'SignedPublished', 'UnsignedCandidate', 'LegacyUnsigned')] [string] $Mode,
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+(?:-rc\.\d+)?$')] [string] $Version,
    [Parameter(Mandatory)] [ValidatePattern('^[0-9a-f]{40}(?:-dirty)?$')] [string] $ExpectedCommit,
    [string] $PortablePublicKeyFile,
    [string] $ApprovedSpkiSha256,
    [string] $Dotnet = 'dotnet',
    [switch] $RequireDual
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$release = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$portableName = "WinCoreManager-$Version-win-x64-portable.zip"
$sourceRoot = "WinCoreManager-$Version-source"
$sourceName = "$sourceRoot.zip"
$setupName = "WinCoreManager-$Version-win-x64-setup.exe"
$distributionName = "WinCoreManager-$Version-win-x64-distribution.txt"
$checksumName = 'SHA256SUMS.txt'
$names = @($portableName, $sourceName)
$dual = $Mode -ne 'LegacyUnsigned' -and ($RequireDual -or $Version -cnotmatch '-rc\.' -or
    (Test-Path -LiteralPath (Join-Path $release $setupName)) -or
    (Test-Path -LiteralPath (Join-Path $release $distributionName)))
if ($dual) { $names += $setupName, $distributionName }

if ($Mode -in @('UnsignedCandidate', 'LegacyUnsigned')) {
    if ($PortablePublicKeyFile -or $ApprovedSpkiSha256 -or ($Mode -eq 'LegacyUnsigned' -and $Version -cnotmatch '^1\.0\.0-rc\.(?:[1-9]|1[0-4])$')) {
        throw 'The legacy publication procedure is limited to unsigned versions through 1.0.0-rc.14.'
    }
} else {
    if (!$PortablePublicKeyFile -or ($Mode -eq 'SignedPublished' -and $ApprovedSpkiSha256 -cnotmatch '^[a-fA-F0-9]{64}$')) {
        throw 'Signed releases require the SPKI file and published builds also require its approved SHA-256 fingerprint.'
    }
    $names += "$portableName.sig"
    if ($dual) { $names += "$setupName.sig", "$distributionName.sig" }
}
if ($Mode -in @('LegacyUnsigned', 'SignedPublished') -and $ExpectedCommit.EndsWith('-dirty')) {
    throw 'Publication requires an exact, clean commit.'
}

$items = @(Get-ChildItem -LiteralPath $release -Force)
if ($items.Count -ne ($names.Count + 1) -or
    @($items | Where-Object { $_ -isnot [IO.FileInfo] -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $_.Name -cnotin ($names + $checksumName) }).Count -ne 0) {
    throw "Expected exactly $($names -join ', ') and $checksumName as regular files."
}
$locks = @{}
$referencePath = $null
$source = $null
$reference = $null
function Get-ZipEntryHash($Entry) {
    $stream = $Entry.Open()
    $sha = [Security.Cryptography.SHA256]::Create()
    try { [Convert]::ToBase64String($sha.ComputeHash($stream)) }
    finally { $sha.Dispose(); $stream.Dispose() }
}

try {
    foreach ($name in ($names + $checksumName)) {
        $locks.Add($name, [IO.File]::OpenRead((Join-Path $release $name)))
    }
    & (Join-Path $PSScriptRoot 'Test-PortableReleaseFootprint.ps1') -Package (Join-Path $release $portableName) -SizeOnly
    $lines = @(Get-Content -LiteralPath (Join-Path $release $checksumName))
    if ($lines.Count -ne $names.Count) { throw 'SHA256SUMS.txt has an unexpected number of entries.' }
    $listed = @{}
    foreach ($line in $lines) {
        if ($line -cnotmatch '^(?<hash>[0-9a-f]{64})  (?<name>[^\\/:*?"<>|]+)$') {
            throw 'Malformed SHA256SUMS.txt entry.'
        }
        $name = $Matches.name
        if ($name -cnotin $names -or $listed.ContainsKey($name)) { throw "Unexpected or duplicate checksum: $name" }
        $actual = (Get-FileHash -LiteralPath (Join-Path $release $name) -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -cne $Matches.hash) { throw "SHA-256 mismatch: $name" }
        $listed.Add($name, $actual)
    }

    $source = [IO.Compression.ZipArchive]::new($locks[$sourceName], [IO.Compression.ZipArchiveMode]::Read, $true)
    $entries = [Collections.Generic.Dictionary[string,IO.Compression.ZipArchiveEntry]]::new([StringComparer]::Ordinal)
    foreach ($entry in $source.Entries) { $entries.Add($entry.FullName, $entry) }
    $marker = "$sourceRoot/SOURCE-COMMIT.txt"
    if (!$entries.ContainsKey($marker) -or ($entries[$marker].Length -lt 40) -or ($entries[$marker].Length -gt 48)) {
        throw 'The source ZIP must record its expected commit in SOURCE-COMMIT.txt.'
    }
    $reader = [IO.StreamReader]::new($entries[$marker].Open())
    try { $commit = $reader.ReadToEnd().TrimEnd([char]13, [char]10) }
    finally { $reader.Dispose() }
    if ($commit -cne $ExpectedCommit) { throw 'SOURCE-COMMIT.txt differs from the expected commit.' }

    if ($Mode -eq 'SignedPublished') {
        $referencePath = [IO.Path]::GetTempFileName()
        & git.exe -C $repo archive --format=zip "--prefix=$sourceRoot/" "--output=$referencePath" $ExpectedCommit
        if ($LASTEXITCODE -ne 0) { throw 'Could not archive the approved source commit.' }
        $reference = [IO.Compression.ZipFile]::OpenRead($referencePath)
        if ($reference.Entries.Count -ne ($entries.Count - 1) -or $null -ne $reference.GetEntry($marker)) {
            throw 'Source ZIP inventory differs from the approved commit.'
        }
        $entry = $null
        foreach ($expected in $reference.Entries) {
            if (!$entries.TryGetValue($expected.FullName, [ref] $entry) -or $entry.Length -ne $expected.Length -or
                $entry.ExternalAttributes -ne $expected.ExternalAttributes -or
                (Get-ZipEntryHash $entry) -cne (Get-ZipEntryHash $expected)) {
                throw "Source ZIP entry differs from the approved commit: $($expected.FullName)"
            }
        }
    }

    if ($dual) {
        $image = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $release $setupName))
        if (([string] $image.ProductVersion).TrimEnd(' ') -cne $Version -or
            ([string] $image.ProductName).TrimEnd(' ') -cne 'WinCore Manager') {
            throw 'Setup image identity differs from the expected release.'
        }
        $executable = $locks[$setupName]
        $reader = [IO.BinaryReader]::new($executable, [Text.Encoding]::ASCII, $true)
        try {
            if ($reader.ReadUInt16() -ne 0x5a4d) { throw 'Missing Setup DOS header.' }
            $executable.Position = 0x3c
            $peOffset = $reader.ReadUInt32()
            if ($peOffset -lt 0x40 -or $peOffset -gt ($executable.Length - 6)) { throw 'Invalid Setup PE header offset.' }
            $executable.Position = $peOffset
            if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) {
                throw 'The Setup image must be a Windows x64 PE.'
            }
        } finally { $reader.Dispose() }
        $expectedManifest = (@('wincore-distribution/1', "version=$Version", "commit=$ExpectedCommit") +
            @(foreach ($name in $setupName, $portableName, $sourceName) { "$($listed[$name])  $name" })) -join [char]10
        $path = Join-Path $release $distributionName
        if ($Mode -eq 'UnsignedCandidate' -and [IO.File]::ReadAllText($path) -cne ($expectedManifest + [char]10)) {
            throw 'Distribution manifest differs from the verified artifacts.'
        }
    }

    if ($Mode -in @('UnsignedCandidate', 'LegacyUnsigned')) {
        $zip = [IO.Compression.ZipArchive]::new($locks[$portableName], [IO.Compression.ZipArchiveMode]::Read, $true)
        try {
            if (@($zip.Entries | Where-Object { $_.Name -ieq 'WinCoreManager.package.sha256.sig' }).Count -ne 0) {
                throw 'The legacy release procedure rejects signed manifests.'
            }
        } finally { $zip.Dispose() }
    } else {
        if ($Dotnet -eq 'dotnet' -and (Test-Path -LiteralPath "$env:USERPROFILE\.dotnet\dotnet.exe")) {
            $required = (Get-Content -LiteralPath (Join-Path $repo 'global.json') -Raw | ConvertFrom-Json).sdk.version
            $sdks = @(& $Dotnet --list-sdks)
            if (!($sdks -match "^$([regex]::Escape($required))\s")) { $Dotnet = "$env:USERPROFILE\.dotnet\dotnet.exe" }
        }
        $channel = if ($Mode -eq 'SignedPublished') { 'Published' } else { 'Candidate' }
        $pin = if ($ApprovedSpkiSha256) { $ApprovedSpkiSha256 } else { '-' }
        $publicKey = (Resolve-Path -LiteralPath $PortablePublicKeyFile).Path
        $project = Join-Path $PSScriptRoot 'PortableReleaseVerifier/PortableReleaseVerifier.csproj'
        Push-Location -LiteralPath $repo
        try {
            $arguments = @((Join-Path $release $portableName), $publicKey, $pin, $Version, $ExpectedCommit, $channel)
            if ($dual) { $arguments += (Join-Path $release $setupName), (Join-Path $release $distributionName), (Join-Path $release $sourceName) }
            & $Dotnet run --project $project -c Release -- @arguments | Tee-Object -Variable verifierResult | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "Signed release verification failed. $($verifierResult -join ' ')" }
        } finally { Pop-Location }
    }
    # E15A-B04: NtRenameKey bugchecked Windows build 26300; no shipped binary may name a registry key rename.
    $latin1 = [Text.Encoding]::GetEncoding(28591)
    $forbiddenNames = foreach ($prefix in 'Reg', 'Nt', 'Zw') { $prefix + 'Rename' + 'Key' }
    $needles = foreach ($name in $forbiddenNames) { $name; $latin1.GetString([Text.Encoding]::Unicode.GetBytes($name)) }
    $binaryZip = [IO.Compression.ZipArchive]::new($locks[$portableName], [IO.Compression.ZipArchiveMode]::Read, $true)
    try {
        # The RC.27 updater refuses Spanish culture folders. Every package keeps them at the root, and every Stable
        # version must carry the Spanish satellite there, whatever its number.
        if (@($binaryZip.Entries | Where-Object { $_.FullName -match '^WinCoreManager/es(?:-ES)?/' }).Count -or
            ($Version -cnotmatch '-rc\.' -and !$binaryZip.GetEntry('WinCoreManager/WinCoreManager.resources.es.dll'))) {
            throw 'Spanish satellites must be at the package root for RC.27 update compatibility.'
        }
        $scanned = 0
        foreach ($entry in @($binaryZip.Entries | Where-Object { $_.Name -match '\.(dll|exe|sys)$' })) {
            $buffer = [IO.MemoryStream]::new()
            $entryStream = $entry.Open()
            try { $entryStream.CopyTo($buffer) } finally { $entryStream.Dispose() }
            $text = $latin1.GetString($buffer.ToArray())
            foreach ($needle in $needles) {
                if ($text.IndexOf($needle, [StringComparison]::Ordinal) -ge 0) { throw "Forbidden registry key rename named in $($entry.FullName)." }
            }
            $scanned++
        }
        Write-Host "No registry key rename named in $scanned portable binaries."
    } finally { $binaryZip.Dispose() }
    Write-Host "Verified $Mode artifacts for $Version, source $commit."
    Write-Output $commit
}
finally {
    if ($null -ne $reference) { $reference.Dispose() }
    if ($null -ne $source) { $source.Dispose() }
    if ($null -ne $referencePath) { Remove-Item -LiteralPath $referencePath -Force }
    foreach ($lock in $locks.Values) { $lock.Dispose() }
}
