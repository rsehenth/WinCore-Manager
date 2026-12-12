<#
.SYNOPSIS
Publishes verified artifacts after the owner approves the exact tag and CI-green commit.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory)] [ValidatePattern('^[0-9a-f]{40}$')] [string] $Commit,
    [string] $PortablePublicKeyFile,
    [ValidatePattern('^[0-9a-fA-F]{64}$')] [string] $ApprovedSpkiSha256,
    [switch] $LegacyUnsigned,
    [string] $NotesFile
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$slug = 'rsehenth/WinCore-Manager'
$remote = "https://github.com/$slug.git"

[xml] $props = Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw
$version = $props.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
$tag = "v$version"
$mode = if ($LegacyUnsigned) { 'LegacyUnsigned' } else { 'SignedPublished' }
$gate = Join-Path $PSScriptRoot 'Assert-ReleaseGate.ps1'
$tagGate = Join-Path $PSScriptRoot 'Assert-ReleaseTag.ps1'

$approved = & $gate -Commit $Commit -LegacyUnsigned:$LegacyUnsigned
$release = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$names = @("WinCoreManager-$version-win-x64-portable.zip", "WinCoreManager-$version-source.zip", 'SHA256SUMS.txt')
if (!$LegacyUnsigned) {
    $setup = "WinCoreManager-$version-win-x64-setup.exe"
    $distribution = "WinCoreManager-$version-win-x64-distribution.txt"
    $names += "$($names[0]).sig", $setup, "$setup.sig", $distribution, "$distribution.sig"
}
$assets = @($names | ForEach-Object { Join-Path $release $_ })
$locks = [Collections.Generic.List[IO.FileStream]]::new()
try {
    # Hold the verified upload files without write/delete sharing until publication finishes.
    foreach ($asset in $assets) { $locks.Add([IO.File]::OpenRead($asset)) }
    $verification = @{
        ReleaseDirectory = $release; Mode = $mode; Version = $version; ExpectedCommit = $approved
        PortablePublicKeyFile = $PortablePublicKeyFile; RequireDual = !$LegacyUnsigned
    }
    if ($ApprovedSpkiSha256) { $verification.ApprovedSpkiSha256 = $ApprovedSpkiSha256 }
    $packaged = & (Join-Path $PSScriptRoot 'Test-ReleaseChecksums.ps1') @verification
    & $tagGate -RepositoryDirectory $repo -Remote $remote -Tag $tag -Commit $packaged

    $confirmation = "$tag $approved"
    if ((Read-Host "Owner approval required. To publish $mode, enter $confirmation") -cne $confirmation) {
        throw 'Publication was not authorized.'
    }

    $arguments = @('release', 'create', $tag, '--repo', "github.com/$slug", '--verify-tag',
        '--title', "WinCore Manager $version", '--draft') + $assets
    if ($version -cmatch '-') { $arguments += '--prerelease' }
    if ($NotesFile) { $arguments += @('--notes-file', (Resolve-Path -LiteralPath $NotesFile).Path) }
    else { $arguments += '--generate-notes' }

    $null = & $gate -Commit $approved -LegacyUnsigned:$LegacyUnsigned
    & $tagGate -RepositoryDirectory $repo -Remote $remote -Tag $tag -Commit $packaged
    & gh @arguments
    if ($LASTEXITCODE -ne 0) { throw "Draft creation or asset upload failed ($LASTEXITCODE)." }

    # Uploads can take time. Refuse to publish the draft if the remote tag or CI changed meanwhile.
    $null = & $gate -Commit $approved -LegacyUnsigned:$LegacyUnsigned
    & $tagGate -RepositoryDirectory $repo -Remote $remote -Tag $tag -Commit $packaged
    & gh release edit $tag --repo "github.com/$slug" --draft=false --verify-tag
    if ($LASTEXITCODE -ne 0) { throw "Draft publication failed ($LASTEXITCODE)." }
}
finally {
    foreach ($lock in $locks) { $lock.Dispose() }
}
