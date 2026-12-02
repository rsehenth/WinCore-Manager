<# Exercises the official-CI gate against synthetic Git and GitHub replies. #>
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$gate = Join-Path $PSScriptRoot 'Assert-ReleaseGate.ps1'
$commit = 'a' * 40
$slug = 'rsehenth/WinCore-Manager'
$repoUrl = "https://github.com/$slug.git"
$run = @{
    id = 123; run_attempt = 2; run_number = 30; path = '.github/workflows/ci.yml'
    repository = @{ full_name = $slug }; head_repository = @{ full_name = $slug }
    head_sha = $commit; head_branch = 'main'; event = 'push'; status = 'completed'; conclusion = 'success'
}
$job = @{
    id = 456; run_id = 123; run_attempt = 2; head_sha = $commit; head_branch = 'main'
    name = 'build-test'; status = 'completed'; conclusion = 'success'
}
$runReply = @{ total_count = 1; workflow_runs = @($run) }
$jobReply = @{ total_count = 1; jobs = @($job) }
$dirty = $false
$origin = $repoUrl

function git.exe {
    $global:LASTEXITCODE = 0
    if ($args -contains 'rev-parse') { return $commit }
    if ($args -contains 'status') { if ($dirty) { return '?? fixture' }; return }
    if ($args -contains 'get-url') { return $origin }
    if ($args -contains 'ls-remote' -and $args -contains $repoUrl) { return "$commit`trefs/heads/main" }
    if ($args -contains 'merge-base' -and $args -contains '--is-ancestor') { return }
    throw "Unexpected synthetic Git invocation: $args"
}

function gh {
    if ($args -cnotcontains 'github.com') { throw 'GitHub host must be explicit.' }
    $global:LASTEXITCODE = 0
    if ($args -ccontains "repos/$slug/actions/workflows/ci.yml/runs" -and $args -ccontains "head_sha=$commit" -and
        $args -ccontains 'event=push' -and $args -ccontains 'branch=main') { return ($runReply | ConvertTo-Json -Depth 8) }
    if ($args -ccontains "repos/$slug/actions/runs/123/attempts/2/jobs?per_page=100") {
        return ($jobReply | ConvertTo-Json -Depth 8)
    }
    throw "Unexpected synthetic GitHub invocation: $args"
}

function Assert-Gate([string] $Name, [string] $Failure) {
    # The synthetic harness exercises the CI-evidence logic; the signed-publication
    # interlock stays closed, so the legacy switch is explicit here.
    try { $result = & $gate -Commit $commit -LegacyUnsigned }
    catch {
        if (!$Failure -or $_.Exception.Message -notmatch $Failure) { throw }
        Write-Host "PASS $Name"
        return
    }
    if ($Failure -or $result -cne $commit) { throw "Unexpected result: $Name" }
    Write-Host "PASS $Name"
}

Assert-Gate 'official workflow and attempt'
$run.path = '.github/workflows/other.yml'
Assert-Gate 'wrong workflow' 'unexpected official CI'
$run.path = '.github/workflows/ci.yml'
$run.head_repository = @{ full_name = 'other/WinCore-Manager' }
Assert-Gate 'wrong head repository' 'unexpected official CI'
$run.head_repository = @{ full_name = $slug }
$run.head_sha = 'b' * 40
Assert-Gate 'wrong workflow commit' 'unexpected official CI'
$run.head_sha = $commit
$runReply.total_count = 2
Assert-Gate 'incomplete response' 'Missing, ambiguous'
$runReply.total_count = 1
$job.run_attempt = 1
Assert-Gate 'job from a different attempt' 'jobs are missing or unsuccessful'
$job.run_attempt = 2
$run.conclusion = 'failure'
Assert-Gate 'unsuccessful workflow' 'did not succeed'
$run.conclusion = 'success'
$origin = 'https://github.com/other/WinCore-Manager.git'
Assert-Gate 'wrong origin' 'official GitHub repository'
$origin = $repoUrl
$dirty = $true
Assert-Gate 'dirty checkout' 'must be clean'
