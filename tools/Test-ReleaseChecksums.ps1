<#
.SYNOPSIS
Verifies SHA256SUMS.txt against the release directory and returns the source commit recorded in the source ZIP.
.DESCRIPTION
Every listed asset must exist and match its SHA-256; every asset in the directory must be listed; the source ZIP must
carry SOURCE-COMMIT.txt. Throws on any divergence.
#>
[CmdletBinding()]
param([Parameter(Mandatory)] [string] $ReleaseDirectory)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$release = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$lines = @(Get-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') | Where-Object { $_ })
$listed = @{}
foreach ($line in $lines) {
    if ($line -cnotmatch '^(?<hash>[0-9a-f]{64})  (?<name>[^\\/:*?"<>|]+)$') { throw "Malformed SHA256SUMS line: $line" }
    $path = Join-Path $release $Matches.name
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Listed asset is missing: $($Matches.name)" }
    $actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -cne $Matches.hash) { throw "SHA-256 mismatch: $($Matches.name)" }
    $listed[$Matches.name] = $true
}

$assets = @(Get-ChildItem -LiteralPath $release -File | Where-Object { $_.Name -cne 'SHA256SUMS.txt' })
$unlisted = @($assets | Where-Object { !$listed.ContainsKey($_.Name) })
if ($unlisted) { throw "Assets not covered by SHA256SUMS.txt: $(($unlisted | ForEach-Object Name) -join ', ')" }

$source = @($assets | Where-Object { $_.Name -cmatch '-source\.zip$' })
if ($source.Count -ne 1) { throw 'Expected exactly one source ZIP.' }
$archive = [IO.Compression.ZipFile]::OpenRead($source[0].FullName)
try {
    $entry = @($archive.Entries | Where-Object { $_.FullName -cmatch '^[^/]+/SOURCE-COMMIT\.txt$' })
    if ($entry.Count -ne 1) { throw 'The source ZIP does not record SOURCE-COMMIT.txt.' }
    $reader = [IO.StreamReader]::new($entry[0].Open())
    try { $commit = $reader.ReadToEnd().Trim() } finally { $reader.Dispose() }
} finally { $archive.Dispose() }

Write-Host "SHA256SUMS.txt verified ($($lines.Count) assets); source commit $commit"
Write-Output $commit
