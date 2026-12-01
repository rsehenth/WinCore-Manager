<#
.SYNOPSIS
Publishes a GitHub release only when the packaged commit, the tag and green CI all agree.
.DESCRIPTION
1. Release gate (Assert-ReleaseGate.ps1): clean checkout, HEAD pushed, CI green for HEAD.
2. SHA256SUMS.txt verified and the source ZIP's SOURCE-COMMIT.txt equal to that commit.
3. The tag v<version> exists, points to the same commit and is on origin.
Only then runs gh release create --verify-tag. No bypass switch; the P-256 signatures are uploaded untouched.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [string] $NotesFile
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path

[xml] $props = Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw
$version = $props.Project.PropertyGroup.Version.'#text'
$tag = "v$version"

$commit = & (Join-Path $PSScriptRoot 'Assert-ReleaseGate.ps1') | Select-Object -Last 1
$packaged = & (Join-Path $PSScriptRoot 'Test-ReleaseChecksums.ps1') -ReleaseDirectory $ReleaseDirectory | Select-Object -Last 1
if ($packaged -cne $commit) { throw "Artifacts were built from '$packaged', not from the CI-green commit $commit. Repackage." }

Push-Location -LiteralPath $repo
try {
    $tagged = (git.exe rev-parse --verify --quiet "refs/tags/$tag^{commit}")
    if ($LASTEXITCODE -ne 0 -or "$tagged".Trim() -cne $commit) { throw "Tag $tag must exist and point to $commit." }
    $remoteTag = @(git.exe ls-remote --tags origin "refs/tags/$tag")
    if ($LASTEXITCODE -ne 0 -or !$remoteTag) { throw "Push tag $tag to origin first." }
} finally { Pop-Location }

$release = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$assets = @(Get-ChildItem -LiteralPath $release -File | Sort-Object Name | ForEach-Object FullName)
$arguments = @('release', 'create', $tag, '--verify-tag', '--title', "WinCore Manager $version") + $assets
if ($version -cmatch '-') { $arguments += '--prerelease' }
if ($NotesFile) { $arguments += @('--notes-file', (Resolve-Path -LiteralPath $NotesFile).Path) } else { $arguments += '--generate-notes' }

Push-Location -LiteralPath $repo
try {
    & gh @arguments
    if ($LASTEXITCODE -ne 0) { throw "gh release create failed ($LASTEXITCODE)." }
} finally { Pop-Location }
