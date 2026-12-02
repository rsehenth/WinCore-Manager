<# Exercises the official-CI gate against synthetic Git and GitHub replies. #>
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$gate = Join-Path $PSScriptRoot 'Assert-ReleaseGate.ps1'
$commit = 'a' * 40
$slug = 'rsehenth/WinCore-Manager'
$repoUrl = "https://github.com/$slug.git"
$run = @{
    id = 123; run_attempt = 2; run_number = 30; workflow_id = 789; path = '.github/workflows/ci.yml'
    repository = @{ full_name = $slug }; head_repository = @{ full_name = $slug }
    head_sha = $commit; head_branch = 'main'; event = 'push'; status = 'completed'; conclusion = 'success'
}
$job = @{
    id = 456; run_id = 123; run_attempt = 2; head_sha = $commit; head_branch = 'main'
    name = 'build-test'; status = 'completed'; conclusion = 'success'
}
$runReply = @{ total_count = 1; workflow_runs = @($run) }
$jobReply = @{ total_count = 1; jobs = @($job) }
$apiUnavailable = $false
$pages = $null
$changeOnSecondSnapshot = $false
$snapshotState = @{ Calls = 0 }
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
    if ($apiUnavailable) { $global:LASTEXITCODE = 1; return }
    if ($args -ccontains "repos/$slug/actions/workflows/ci.yml") { return (@{ id = 789; path = '.github/workflows/ci.yml' } | ConvertTo-Json) }
    if ($args -ccontains "repos/$slug/actions/workflows/ci.yml/runs" -and $args -ccontains 'per_page=100') {
        if ($args -match 'head_sha=|branch=|event=') { throw 'Runs must be retrieved without search filters.' }
        $pageArg = @($args | Where-Object { $_ -match '^page=\d+$' })
        if ($pageArg.Count -ne 1) { throw 'Explicit pagination required.' }
        $page = [int]($pageArg[0] -replace '^page=', '')
        if ($null -ne $pages) { return ($pages[$page - 1] | ConvertTo-Json -Depth 8) }
        if ($changeOnSecondSnapshot) {
            $snapshotState.Calls++
            if ($snapshotState.Calls -eq 2) {
                $changed = $run.Clone()
                $changed.run_attempt++
                return (@{total_count = 1; workflow_runs = @($changed)} | ConvertTo-Json -Depth 8)
            }
        }
        return ($runReply | ConvertTo-Json -Depth 8)
    }
    if ($args -ccontains "repos/$slug/actions/runs/123/attempts/2/jobs?per_page=100") {
        return ($jobReply | ConvertTo-Json -Depth 8)
    }
    throw "Unexpected synthetic GitHub invocation: $args"
}

# The whole gate runs against a fixture tree with an explicit version so the real
# checkout version cannot skew the legacy or signed paths.
$fixtureRoot = Join-Path ([IO.Path]::GetTempPath()) "wincore-gate-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path (Join-Path $fixtureRoot 'tools') | Out-Null
Copy-Item -LiteralPath $gate -Destination (Join-Path $fixtureRoot 'tools')
$fixtureGate = Join-Path $fixtureRoot 'tools/Assert-ReleaseGate.ps1'
function Set-FixtureVersion([string] $Version) {
    [IO.File]::WriteAllText((Join-Path $fixtureRoot 'Directory.Build.props'),
        "<Project><PropertyGroup><Version>$Version</Version></PropertyGroup></Project>")
}
try {
    Set-FixtureVersion '1.0.0-rc.14'

    function Assert-Gate([string] $Name, [string] $Failure, [switch] $Signed) {
        # The synthetic harness exercises the CI-evidence logic. Artifact, tag, SPKI and channel
        # contracts for signed publication are enforced by Test-ReleaseChecksums and Assert-ReleaseTag.
        try { $result = if ($Signed) { & $fixtureGate -Commit $commit } else { & $fixtureGate -Commit $commit -LegacyUnsigned } }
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
    $run.head_branch = 'feature'
    Assert-Gate 'wrong branch' 'Missing, ambiguous'
    $run.head_branch = 'main'
    $run.event = 'pull_request'
    Assert-Gate 'pull request is not main push' 'Missing, ambiguous'
    $run.event = 'push'
    $run.workflow_id = 999
    Assert-Gate 'wrong workflow id' 'unexpected official CI'
    $run.workflow_id = 789
    $run.repository = @{ full_name = 'other/repo' }
    Assert-Gate 'wrong repository' 'unexpected official CI'
    $run.repository = @{ full_name = $slug }
    $runReply.total_count = 2
    Assert-Gate 'incomplete response' 'Missing, ambiguous'
    $runReply.total_count = 1
    $snapshotState.Calls = 0
    $changeOnSecondSnapshot = $true
    Assert-Gate 'attempt changed between snapshots' 'Missing, ambiguous'
    $changeOnSecondSnapshot = $false
    $runReply.workflow_runs = @()
    $runReply.total_count = 0
    Assert-Gate 'empty response' 'Missing, ambiguous'
    $runReply.workflow_runs = @($run)
    $runReply.total_count = 1
    $runReply.workflow_runs = @($run, $run)
    $runReply.total_count = 2
    Assert-Gate 'duplicate response' 'Missing, ambiguous'
    $runReply.workflow_runs = @($run)
    $runReply.total_count = 1
    $apiUnavailable = $true
    Assert-Gate 'API unavailable' 'Could not query'
    $apiUnavailable = $false
    $otherRuns = @(1..100 | ForEach-Object { @{ id = 1000 + $_; run_attempt = 1; run_number = 100 + $_; workflow_id = 789; path = '.github/workflows/ci.yml'; repository = @{full_name = $slug}; head_repository = @{full_name = $slug}; head_sha = ('b' * 40); head_branch = 'main'; event = 'push'; status = 'completed'; conclusion = 'success' } })
    $pages = @(@{total_count=101; workflow_runs=$otherRuns}, @{total_count=101; workflow_runs=@($run)})
    Assert-Gate 'matching run on second page'
    $pages[1].total_count = 102
    Assert-Gate 'changing page totals' 'Missing, ambiguous'
    $pages[1].total_count = 101
    $pages[1].workflow_runs = @()
    Assert-Gate 'truncated second page' 'Missing, ambiguous'
    $pages = $null
    $runReply.total_count = 1000
    Assert-Gate 'inventory limit fails closed' 'Missing, ambiguous'
    $runReply.total_count = 1
    $newer = $run.Clone()
    $newer.id = 124
    $newer.run_number = 31
    $newer.run_attempt = 3
    $newer.conclusion = 'failure'
    $runReply.workflow_runs = @($run, $newer)
    $runReply.total_count = 2
    Assert-Gate 'newest run failed' 'did not succeed'
    $runReply.workflow_runs = @($run)
    $runReply.total_count = 1
    $job.run_attempt = 1
    Assert-Gate 'job from a different attempt' 'jobs are missing or unsuccessful'
    $job.run_attempt = 2
    $jobReply.jobs = @()
    $jobReply.total_count = 0
    Assert-Gate 'missing job' 'jobs are missing or unsuccessful'
    $jobReply.jobs = @($job)
    $jobReply.total_count = 1
    $job.conclusion = 'failure'
    Assert-Gate 'failed job' 'jobs are missing or unsuccessful'
    $job.conclusion = 'success'
    $run.conclusion = 'failure'
    Assert-Gate 'unsuccessful workflow' 'did not succeed'
    $run.run_attempt = 3
    Assert-Gate 'latest attempt failed' 'did not succeed'
    $run.run_attempt = 2
    $run.conclusion = 'success'
    $origin = 'https://github.com/other/WinCore-Manager.git'
    Assert-Gate 'wrong origin' 'official GitHub repository'
    $origin = $repoUrl
    $dirty = $true
    Assert-Gate 'dirty checkout' 'must be clean'
    $dirty = $false
    Set-FixtureVersion '1.0.0-rc.15'
    Assert-Gate 'signed publication path' -Signed

    foreach ($case in @(
        @{ Version = '1.0.0-notag'; Signed = $true; Failure = 'tag-coherent version' },
        @{ Version = '2.0.0'; Signed = $false; Failure = 'limited to unsigned versions' }
    )) {
        Set-FixtureVersion $case.Version
        try {
            if ($case.Signed) { $null = & $fixtureGate -Commit $commit } else { $null = & $fixtureGate -Commit $commit -LegacyUnsigned }
            throw "Expected version refusal: $($case.Version)"
        }
        catch {
            if ($_.Exception.Message -cnotmatch $case.Failure) { throw }
            Write-Host "PASS version $($case.Version) refused"
        }
    }
}
finally {
    $item = Get-Item -LiteralPath $fixtureRoot
    if ($item.Parent.FullName -ieq ([IO.Path]::GetTempPath()).TrimEnd('\') -and
        $item.Name -cmatch '^wincore-gate-[a-f0-9]{32}$' -and !($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $fixtureRoot -Recurse -Force
    }
}
