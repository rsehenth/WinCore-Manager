<#
.SYNOPSIS
Requires an eligible release mode, a clean checkout, a published commit and successful GitHub CI.
#>
[CmdletBinding()]
param(
    [ValidatePattern('^[0-9a-f]{40}$')] [string] $Commit,
    [switch] $LegacyUnsigned
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$slug = 'rsehenth/WinCore-Manager'

if (!$LegacyUnsigned) {
    throw 'Signed publication is blocked until F2 (authenticated UI readiness and rollback) and S4 (authenticated recovery) are implemented and verified.'
}
[xml] $props = Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw
$version = $props.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
if ($LegacyUnsigned -and $version -cnotmatch '^1\.0\.0-rc\.(?:[1-9]|1[0-4])$') {
    throw 'The legacy publication procedure is limited to unsigned versions through 1.0.0-rc.14.'
}

Push-Location -LiteralPath $repo
try {
    $head = @(git.exe rev-parse --verify 'HEAD^{commit}')
    if ($LASTEXITCODE -ne 0 -or $head.Count -ne 1 -or $head[0] -cnotmatch '^[0-9a-f]{40}$') { throw 'Could not resolve HEAD.' }
    $head = $head[0]
    if ($Commit -and $Commit -cne $head) { throw "HEAD ($head) is not the fixed release commit $Commit." }

    $dirty = @(git.exe -c core.quotepath=false status --porcelain --untracked-files=all)
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the working tree state.' }
    if ($dirty.Count -gt 0) { throw "Release checkout must be clean (untracked files included)." }

    $origin = @(git.exe remote get-url origin)
    if ($LASTEXITCODE -ne 0 -or $origin.Count -ne 1 -or $origin[0] -cnotin @(
        "https://github.com/$slug.git", "https://github.com/$slug", "git@github.com:$slug.git")) {
        throw 'The release origin must be the official GitHub repository.'
    }
    # Resolve the live main ref and verify ancestry without treating stale remote-tracking refs as evidence.
    $remoteHead = @(git.exe ls-remote --exit-code "https://github.com/$slug.git" refs/heads/main)
    if ($LASTEXITCODE -ne 0 -or $remoteHead.Count -ne 1 -or
        $remoteHead[0] -cnotmatch '^(?<oid>[0-9a-f]{40})\trefs/heads/main$') { throw 'Could not resolve official main.' }
    git.exe merge-base --is-ancestor $head $Matches.oid
    if ($LASTEXITCODE -ne 0) { throw "Cannot verify that $head is on official main. Fetch origin and verify the release revision." }

    $runsEndpoint = "repos/$slug/actions/workflows/ci.yml/runs"
    $response = @(gh api $runsEndpoint --hostname github.com --method GET -f "head_sha=$head" -f 'branch=main' -f 'event=push' -f 'per_page=100')
    if ($LASTEXITCODE -ne 0) { throw 'Could not query the official GitHub CI workflow.' }
    $data = ($response -join [Environment]::NewLine) | ConvertFrom-Json
    $runs = @($data.workflow_runs)
    if ($data.total_count -lt 1 -or $data.total_count -ne $runs.Count -or
        @($runs | Group-Object run_number | Where-Object Count -ne 1).Count -ne 0 -or
        @($runs | Where-Object {
            $_.path -cne '.github/workflows/ci.yml' -or $_.repository.full_name -ine $slug -or
            $_.head_repository.full_name -ine $slug -or $_.head_sha -cne $head -or
            $_.head_branch -cne 'main' -or $_.event -cne 'push' -or
            $_.id -le 0 -or $_.run_number -le 0 -or $_.run_attempt -le 0
        }).Count -ne 0) { throw 'Missing, ambiguous or unexpected official CI workflow evidence.' }
    $run = $runs | Sort-Object run_number -Descending | Select-Object -First 1
    if ($run.status -cne 'completed' -or $run.conclusion -cne 'success') {
        throw "The latest official CI run for $head did not succeed."
    }
    $jobsEndpoint = "repos/$slug/actions/runs/$($run.id)/attempts/$($run.run_attempt)/jobs?per_page=100"
    $response = @(gh api $jobsEndpoint --hostname github.com)
    if ($LASTEXITCODE -ne 0) { throw 'Could not query jobs from the verified CI attempt.' }
    $data = ($response -join [Environment]::NewLine) | ConvertFrom-Json
    $jobs = @($data.jobs)
    $build = @($jobs | Where-Object { $_.name -ceq 'build-test' })
    if ($jobs.Count -ne $data.total_count -or $build.Count -ne 1 -or $build[0].conclusion -cne 'success' -or
        @($jobs | Group-Object id | Where-Object Count -ne 1).Count -ne 0 -or
        @($jobs | Where-Object {
            $_.id -le 0 -or $_.run_id -ne $run.id -or $_.run_attempt -ne $run.run_attempt -or
            $_.head_sha -cne $head -or $_.head_branch -cne 'main' -or $_.status -cne 'completed' -or
            $_.conclusion -cnotin @('success', 'skipped', 'neutral')
        }).Count -ne 0) {
        throw "Required CI jobs are missing or unsuccessful for $head."
    }
    Write-Host "Official CI run $($run.id), attempt $($run.run_attempt), succeeded for $head."
    Write-Output $head
}
finally { Pop-Location }
