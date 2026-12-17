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

function Read-GitHubPages([string] $Endpoint) {
    # Windows PowerShell treats redirected native stderr as an error record.
    $ErrorActionPreference = 'Continue'
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        $output = @(gh api --hostname github.com --paginate --slurp $Endpoint 2>&1)
        if ($LASTEXITCODE -eq 0) {
            foreach ($page in (ConvertFrom-Json -InputObject ($output -join "`n") -ErrorAction Stop)) {
                foreach ($entry in $page) { $entry }
            }
            return
        }
        if ($attempt -eq 3 -or ($output -join "`n") -notmatch '\(HTTP (?:502|503|504)\)|i/o timeout|TLS handshake timeout|connection reset by peer') {
            throw 'GitHub could not confirm the remote release state. Inspect it before attempting publication again.'
        }
        Start-Sleep -Seconds $attempt
    }
}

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
    if ([version]($version.Split('-')[0]) -gt [version]'1.1.0') {
        if (!$NotesFile) { throw 'Provide -NotesFile with the approved bilingual release notes.' }
        $approvedNotes = & (Join-Path $PSScriptRoot 'Get-ReleaseNotes.ps1') -RepositoryDirectory $repo -Version $version -Commit $approved
        $NotesFile = (Resolve-Path -LiteralPath $NotesFile).Path
        $notesLock = [IO.File]::OpenRead($NotesFile)
        $locks.Add($notesLock)
        $utf8 = [Text.UTF8Encoding]::new($false, $true)
        $reader = [IO.StreamReader]::new($notesLock, $utf8, $false, 4096, $true)
        try { $providedNotes = $reader.ReadToEnd().TrimStart([char]0xfeff) }
        finally { $reader.Dispose() }
        if ($providedNotes.Replace("`r`n", "`n") -cne $approvedNotes.Replace("`r`n", "`n")) { throw 'The supplied release notes differ from the approved commit.' }
    }

    # Hold the verified upload files without write/delete sharing until publication finishes.
    foreach ($asset in $assets) { $locks.Add([IO.File]::OpenRead($asset)) }
    $verification = @{
        ReleaseDirectory = $release; Mode = $mode; Version = $version; ExpectedCommit = $approved
        PortablePublicKeyFile = $PortablePublicKeyFile; RequireDual = !$LegacyUnsigned
    }
    if ($ApprovedSpkiSha256) { $verification.ApprovedSpkiSha256 = $ApprovedSpkiSha256 }
    $packaged = & (Join-Path $PSScriptRoot 'Test-ReleaseChecksums.ps1') @verification
    if (!$LegacyUnsigned) {
        & (Join-Path $PSScriptRoot 'Test-WinCoreInstallerParity.ps1') -PortableZip $assets[0] `
            -Installer (Join-Path $release $setup) -Version $version
        $audit = [IO.Path]::GetTempFileName()
        try {
            & python (Join-Path $PSScriptRoot 'distribution_runtime.py') check $assets[0] (Join-Path $release $setup) $audit
            if ($LASTEXITCODE -ne 0) { throw 'Final distribution security check failed. No release was published.' }
        } finally {
            Remove-Item -LiteralPath $audit -Force
        }
    }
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
    $endpoint = "repos/$slug/releases"
    if (@(Read-GitHubPages "${endpoint}?per_page=100" | Where-Object { $_.tag_name -ceq $tag }).Count -ne 0) {
        throw "GitHub already has a release or draft for $tag. Inspect it before trying again."
    }
    & gh @arguments
    if ($LASTEXITCODE -ne 0) { throw "Draft creation or asset upload failed ($LASTEXITCODE)." }

    $draft = @(Read-GitHubPages "${endpoint}?per_page=100" | Where-Object { $_.tag_name -ceq $tag })
    if ($draft.Count -ne 1 -or !$draft[0].draft -or $draft[0].id -notmatch '^\d+$') {
        throw "GitHub did not return one private draft for $tag."
    }
    $draftEndpoint = "$endpoint/$($draft[0].id)"
    $remoteAssets = @(Read-GitHubPages "$draftEndpoint/assets?per_page=100")
    if ($remoteAssets.Count -ne $assets.Count) { throw 'The draft has an unexpected number of assets.' }
    foreach ($asset in $assets) {
        $name = [IO.Path]::GetFileName($asset)
        $upload = @($remoteAssets | Where-Object { $_.name -ceq $name })
        $digest = (Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($upload.Count -ne 1 -or $upload[0].state -cne 'uploaded' -or $upload[0].digest -cne "sha256:$digest" -or
            $upload[0].size -ne (Get-Item -LiteralPath $asset).Length) {
            throw "GitHub did not confirm the verified bytes for $name. The draft remains private."
        }
    }

    # Promote the exact draft ID after rechecking the tag and CI.
    $null = & $gate -Commit $approved -LegacyUnsigned:$LegacyUnsigned
    & $tagGate -RepositoryDirectory $repo -Remote $remote -Tag $tag -Commit $packaged
    & gh api --hostname github.com --method PATCH $draftEndpoint -F draft=false --jq .html_url
    if ($LASTEXITCODE -ne 0) { throw "Draft publication failed ($LASTEXITCODE)." }
}
finally {
    foreach ($lock in $locks) { $lock.Dispose() }
}
