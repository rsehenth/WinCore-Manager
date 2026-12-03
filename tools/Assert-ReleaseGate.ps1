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

[xml] $props = Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw
$version = $props.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
if ($LegacyUnsigned) {
    if ($version -cnotmatch '^1\.0\.0-rc\.(?:[1-9]|1[0-4])$') {
        throw 'The legacy publication procedure is limited to unsigned versions through 1.0.0-rc.14.'
    }
}
elseif ($version -cnotmatch '^\d+\.\d+\.\d+(?:-rc\.\d+)?$') {
    throw 'Signed publication requires a tag-coherent version (X.Y.Z or X.Y.Z-rc.N).'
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

    $workflowEndpoint = "repos/$slug/actions/workflows/ci.yml"
    $response = @(gh api $workflowEndpoint --hostname github.com)
    if ($LASTEXITCODE -ne 0) { throw 'Could not query the official GitHub CI workflow.' }
    $workflow = ($response -join [Environment]::NewLine) | ConvertFrom-Json
    if ($workflow.id -le 0 -or $workflow.path -cne '.github/workflows/ci.yml') {
        throw 'Missing, ambiguous or unexpected official CI workflow evidence.'
    }
    $runsEndpoint = "$workflowEndpoint/runs"
    function Get-WorkflowSnapshot {
        $all = [Collections.Generic.List[object]]::new()
        $total = $null
        for ($page = 1; $page -le 10; $page++) {
            # GitHub's filtered search can omit existing runs. Retrieve the complete workflow inventory.
            $response = @(gh api $runsEndpoint --hostname github.com --method GET -f 'per_page=100' -f "page=$page")
            if ($LASTEXITCODE -ne 0) { throw 'Could not query the official GitHub CI workflow.' }
            $data = ($response -join [Environment]::NewLine) | ConvertFrom-Json
            $items = @($data.workflow_runs)
            if ($null -eq $total) { $total = $data.total_count }
            if ($total -lt 1 -or $total -ge 1000 -or $data.total_count -ne $total -or
                $items.Count -ne [Math]::Min(100, $total - $all.Count)) {
                throw 'Missing, ambiguous or unexpected official CI workflow evidence.'
            }
            foreach ($item in $items) { $all.Add($item) }
            if ($all.Count -eq $total) { break }
        }
        if ($all.Count -ne $total -or
            @($all | Group-Object id | Where-Object Count -ne 1).Count -ne 0 -or
            @($all | Group-Object run_number | Where-Object Count -ne 1).Count -ne 0 -or
            @($all | Where-Object {
                $_.id -le 0 -or $_.run_number -le 0 -or $_.run_attempt -le 0 -or
                $_.workflow_id -ne $workflow.id -or $_.path -cne '.github/workflows/ci.yml' -or
                $_.repository.full_name -ine $slug
            }).Count -ne 0) { throw 'Missing, ambiguous or unexpected official CI workflow evidence.' }
        return $all.ToArray()
    }
    $inventory = @(Get-WorkflowSnapshot)
    $confirmation = @(Get-WorkflowSnapshot)
    # Refuse moving or inconsistent pagination, including a changed latest attempt or conclusion.
    $fields = @('id', 'run_number', 'run_attempt', 'workflow_id', 'path', 'head_sha', 'head_branch', 'event', 'status', 'conclusion',
        @{ Name = 'repository_name'; Expression = { $_.repository.full_name } },
        @{ Name = 'head_repository_name'; Expression = { $_.head_repository.full_name } })
    $before = @($inventory | Select-Object $fields | ConvertTo-Json -Compress)
    $after = @($confirmation | Select-Object $fields | ConvertTo-Json -Compress)
    if (($before -join '') -cne ($after -join '')) { throw 'Missing, ambiguous or unexpected official CI workflow evidence.' }
    $runs = @($inventory | Where-Object { $_.head_sha -ceq $head -and $_.head_branch -ceq 'main' -and $_.event -ceq 'push' })
    if ($runs.Count -eq 0 -or @($runs | Where-Object { $_.head_repository.full_name -ine $slug }).Count -ne 0) {
        throw 'Missing, ambiguous or unexpected official CI workflow evidence.'
    }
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
