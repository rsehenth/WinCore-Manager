<#
.SYNOPSIS
Release gate: clean checkout, a fixed commit already on origin, and green GitHub CI for that exact commit.
.DESCRIPTION
Writes the verified 40-character commit SHA to the pipeline. Throws on a dirty tree (untracked files included),
an unpushed commit, pending or failed checks, a missing build-test run, or when CI cannot be queried.
There is deliberately no bypass switch: an unknown CI state is a failure, never an approval.
#>
[CmdletBinding()]
param(
    # The commit the release must be built from; HEAD must be exactly this commit.
    [ValidatePattern('^[0-9a-f]{40}$')] [string] $Commit,
    # Required GitHub check run (the ci.yml job).
    [string] $RequiredCheck = 'build-test'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path

Push-Location -LiteralPath $repo
try {
    $head = (git.exe rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $head -cnotmatch '^[0-9a-f]{40}$') { throw 'Could not resolve HEAD.' }
    if ($Commit -and $Commit -cne $head) { throw "HEAD ($head) is not the fixed release commit $Commit." }

    $dirty = @(git.exe -c core.quotepath=false status --porcelain --untracked-files=all)
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the working tree state.' }
    if ($dirty.Count -gt 0) {
        throw "A release requires a clean checkout (untracked files included):`n$($dirty -join "`n")"
    }

    $origin = (git.exe remote get-url origin).Trim()
    if ($origin -notmatch 'github\.com[:/](?<slug>[^/]+/[^/]+?)(?:\.git)?/?$') { throw "Unsupported origin: $origin" }
    $slug = $Matches.slug

    git.exe fetch --quiet origin
    if ($LASTEXITCODE -ne 0) { throw 'Could not fetch origin.' }
    if (!@(git.exe branch -r --contains $head)) { throw "Commit $head is not on origin; push it and wait for CI." }

    # Latest attempt per check name (a re-run supersedes the earlier attempt of the same job).
    # No double quotes in the filter: Windows PowerShell 5.1 would split the native argument.
    $query = '[.check_runs[]] | group_by(.name) | map(max_by(.id)) | .[] | [.name, .status, .conclusion] | @tsv'
    $rows = @(gh api "repos/$slug/commits/$head/check-runs?per_page=100" --jq $query)
    if ($LASTEXITCODE -ne 0) { throw 'Could not query GitHub CI (gh api). The gate never assumes success.' }

    $runs = @($rows | Where-Object { $_ } | ForEach-Object {
        $name, $status, $conclusion = $_ -split "`t"
        [pscustomobject]@{ Name = $name; Status = $status; Conclusion = $conclusion }
    })
    $runs | ForEach-Object { Write-Host "CI $($_.Name): $($_.Status)/$($_.Conclusion)" }

    if (!($runs | Where-Object { $_.Name -ceq $RequiredCheck -and $_.Conclusion -ceq 'success' })) {
        throw "Required CI check '$RequiredCheck' has not succeeded for $head."
    }
    $pending = @($runs | Where-Object { $_.Status -cne 'completed' })
    if ($pending) { throw "CI still running for ${head}: $(($pending | ForEach-Object Name) -join ', ')" }
    $red = @($runs | Where-Object { $_.Conclusion -cnotin @('success', 'skipped', 'neutral') })
    if ($red) { throw "CI is not green for ${head}: $(($red | ForEach-Object { "$($_.Name)=$($_.Conclusion)" }) -join ', ')" }

    Write-Output $head
}
finally {
    Pop-Location
}
