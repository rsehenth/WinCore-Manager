#Requires -Version 5.1
<# Exercises the release checkout gate against disposable Git repositories and local remotes. #>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "wincore-checkout-$([guid]::NewGuid().ToString('N'))")).FullName
$checkoutGate = Join-Path $PSScriptRoot 'Assert-ReleaseCheckout.ps1'
$remote = Join-Path $root 'remote.git'
$seed = Join-Path $root 'seed'
$utf8 = [Text.UTF8Encoding]::new($false)

function Invoke-FixtureGit {
    $value = & git.exe @args
    if ($LASTEXITCODE -ne 0) { throw "Synthetic Git command failed: $($args -join ' ')" }
    $value
}

function Assert-Condition([bool] $Ok, [string] $Message) {
    if (!$Ok) { throw $Message }
}

function Write-FixtureFile([string] $Repository, [string] $RelativePath, [string] $Content) {
    $path = Join-Path $Repository $RelativePath
    $null = New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force
    [IO.File]::WriteAllText($path, $Content, $utf8)
}

function New-FixtureCommit([string] $Repository, [string] $Message) {
    $null = Invoke-FixtureGit -C $Repository add --all
    $null = Invoke-FixtureGit -C $Repository -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit --quiet -m $Message
    return (Invoke-FixtureGit -C $Repository rev-parse HEAD)
}

function New-Clone([string] $Name) {
    $path = Join-Path $root $Name
    $null = Invoke-FixtureGit -c core.autocrlf=false clone --quiet --branch main $remote $path
    $null = Invoke-FixtureGit -C $path config --local core.autocrlf false
    $null = Invoke-FixtureGit -C $path config --local core.hooksPath (Join-Path $root 'no-hooks')
    # Keep the configured origin exactly equal to the fixture remote used by every assertion.
    $null = Invoke-FixtureGit -C $path remote set-url origin $remote
    return $path
}

function Read-Checkout([string] $Repository, [string] $Remote, [switch] $FastForward) {
    & $checkoutGate -RepositoryDirectory $Repository -Remote $Remote -FastForward:$FastForward
}

function Assert-Refused([string] $Name, [string] $Repository, [string] $Remote, [string[]] $Patterns, [switch] $FastForward) {
    $failed = $false
    $message = ''
    try { $null = Read-Checkout $Repository $Remote -FastForward:$FastForward }
    catch { $failed = $true; $message = $_.Exception.Message }
    if (!$failed) { throw "Expected refusal: $Name" }
    foreach ($pattern in $Patterns) {
        if ($message -notmatch $pattern) { throw "Expected '$pattern' in refusal '$Name'. Actual: $message" }
    }
    Write-Host "PASS $Name"
}

try {
    $null = Invoke-FixtureGit init --quiet $seed
    $null = Invoke-FixtureGit -C $seed symbolic-ref HEAD refs/heads/main
    $null = Invoke-FixtureGit -C $seed config --local core.autocrlf false
    $null = Invoke-FixtureGit -C $seed config --local core.hooksPath (Join-Path $root 'no-hooks')
    Write-FixtureFile $seed 'Release-WinCore.ps1' '# fixture menu'
    Write-FixtureFile $seed 'tools/Assert-ReleaseGate.ps1' '# fixture gate'
    Write-FixtureFile $seed 'data.txt' "one`n"
    $base = New-FixtureCommit $seed 'base'

    $null = Invoke-FixtureGit init --bare --quiet $remote
    $null = Invoke-FixtureGit -C $remote symbolic-ref HEAD refs/heads/main
    $null = Invoke-FixtureGit -C $seed remote add origin $remote
    $null = Invoke-FixtureGit -C $seed push --quiet --set-upstream origin main

    $stale = New-Clone 'stale'
    $divergent = New-Clone 'divergent'
    $dirty = New-Clone 'dirty'
    $untracked = New-Clone 'untracked'
    $wrongBranch = New-Clone 'wrong branch'
    $detached = New-Clone 'detached'
    $wrongOrigin = New-Clone 'wrong origin'
    $network = New-Clone 'network'

    $result = Read-Checkout (New-Clone 'current') $remote
    Assert-Condition ($result.Status -ceq 'Current' -and !$result.Updated) 'The current checkout was not reported as current.'
    $result = Read-Checkout (New-Clone 'current fast-forward') $remote -FastForward
    Assert-Condition ($result.Status -ceq 'Current' -and !$result.Updated -and !$result.RestartRequired) 'A fast-forward on a current checkout was not a no-op.'
    Write-Host 'PASS current checkout and no-op fast-forward'

    # Advance the official main by one data commit.
    Write-FixtureFile $seed 'data.txt' "one`ntwo`n"
    $dataCommit = New-FixtureCommit $seed 'data'
    $null = Invoke-FixtureGit -C $seed push --quiet origin main
    $result = Read-Checkout $stale $remote
    Assert-Condition ($result.Status -ceq 'Stale' -and $result.Head -ceq $base -and $result.RemoteCommit -ceq $dataCommit) 'The stale checkout was not classified correctly.'
    Assert-Condition ((Invoke-FixtureGit -C $stale rev-parse HEAD) -ceq $base) 'Validating a stale checkout changed HEAD without authorization.'
    Write-Host 'PASS stale checkout is detected without changing the working tree'

    $result = Read-Checkout $stale $remote -FastForward
    Assert-Condition ($result.Status -ceq 'Updated' -and $result.PreviousHead -ceq $base -and $result.Head -ceq $dataCommit) 'The fast-forward did not report the previous and new commits.'
    Assert-Condition ((Invoke-FixtureGit -C $stale rev-parse HEAD) -ceq $dataCommit) 'The fast-forward did not reach the official commit.'
    Assert-Condition ((Invoke-FixtureGit -C $stale status --porcelain --untracked-files=all) -eq $null) 'The updated checkout is dirty.'
    Assert-Condition (@((Invoke-FixtureGit -C $stale rev-list --merges HEAD) | Where-Object { $_ }).Count -eq 0) 'The fast-forward created a merge commit.'
    Assert-Condition ((Invoke-FixtureGit -C $stale remote get-url origin) -ceq $remote) 'The fast-forward changed origin.'
    Assert-Condition (!$result.RestartRequired -and $result.ChangedScripts.Count -eq 0) "An app-only update requested a menu restart: RestartRequired=$($result.RestartRequired) Changed=$($result.ChangedScripts -join ',')."
    Write-Host 'PASS authorized fast-forward reaches the official commit without merge or origin changes'

    Write-FixtureFile $divergent 'local.txt' "local`n"
    $null = New-FixtureCommit $divergent 'local only'
    Assert-Refused 'divergent checkout' $divergent $remote @('diverge do main oficial', 'não é ancestral', 'reset')
    Assert-Condition ((Invoke-FixtureGit -C $divergent rev-parse HEAD) -ne $dataCommit) 'The divergent checkout was updated.'

    Add-Content -LiteralPath (Join-Path $dirty 'data.txt') -Value 'dirty'
    Assert-Refused 'modified working tree' $dirty $remote @('limpo', 'alterações')

    Write-FixtureFile $untracked 'untracked.txt' "new`n"
    Assert-Refused 'untracked working tree file' $untracked $remote @('limpo', 'não rastreados')

    $null = Invoke-FixtureGit -C $wrongBranch checkout --quiet -b feature
    Assert-Refused 'wrong branch' $wrongBranch $remote @('branch', 'feature')

    $null = Invoke-FixtureGit -C $detached checkout --quiet --detach
    Assert-Refused 'detached HEAD' $detached $remote @('branch main', 'HEAD destacado')

    $null = Invoke-FixtureGit -C $wrongOrigin remote set-url origin (Join-Path $root 'other.git')
    Assert-Refused 'incompatible origin' $wrongOrigin $remote @('origem remota', 'oficial')

    $missingRemote = Join-Path $root 'missing.git'
    $null = Invoke-FixtureGit -C $network remote set-url origin $missingRemote
    Assert-Refused 'network failure' $network $missingRemote @('Não foi possível consultar', 'conexão')

    # A remote that advertises a ref but cannot serve its commit object.
    $broken = Join-Path $root 'broken.git'
    $null = Invoke-FixtureGit init --bare --quiet $broken
    $null = Invoke-FixtureGit -C $broken symbolic-ref HEAD refs/heads/main
    $null = Invoke-FixtureGit -C $broken config user.name Fixture
    $null = Invoke-FixtureGit -C $broken config user.email fixture@example.invalid
    # Bring the fixture tree into the bare repository, then advertise a commit whose loose object is missing.
    $null = Invoke-FixtureGit -C $broken fetch --quiet $seed refs/heads/main
    $baseTree = Invoke-FixtureGit -C $seed rev-parse "$base^{tree}"
    if ($baseTree -cnotmatch '^[0-9a-f]{40}$') { throw 'Could not resolve the broken fixture tree.' }
    $brokenCommit = ('broken' | & git.exe --git-dir=$broken commit-tree $baseTree)
    if ($LASTEXITCODE -ne 0 -or $brokenCommit -cnotmatch '^[0-9a-f]{40}$') { throw 'Could not create the broken fixture commit.' }
    $null = Invoke-FixtureGit -C $broken update-ref refs/heads/main $brokenCommit
    $object = Join-Path $broken "objects/$($brokenCommit.Substring(0, 2))/$($brokenCommit.Substring(2))"
    Remove-Item -LiteralPath $object -Force
    $unavailable = New-Clone 'unavailable'
    $null = Invoke-FixtureGit -C $unavailable remote set-url origin $broken
    Assert-Refused 'commit unavailable after fetch' $unavailable $broken @('commit solicitado', 'não está disponível')

    # A release-script change during the update requires a safe menu restart.
    $restart = New-Clone 'restart'
    Write-FixtureFile $seed 'tools/Assert-ReleaseGate.ps1' '# updated fixture gate'
    $scriptCommit = New-FixtureCommit $seed 'automation scripts'
    $null = Invoke-FixtureGit -C $seed push --quiet origin main
    $result = Read-Checkout $restart $remote -FastForward
    Assert-Condition ($result.Status -ceq 'Updated' -and $result.RestartRequired) 'A changed automation script did not request a restart.'
    Assert-Condition (@($result.ChangedScripts | Where-Object { $_ -match 'Assert-ReleaseGate[.]ps1' }).Count -eq 1) 'The changed automation script was not reported.'
    Assert-Condition ((Invoke-FixtureGit -C $restart rev-parse HEAD) -ceq $scriptCommit) 'The restart fixture did not reach the script commit.'
    Write-Host 'PASS automation-script change after fast-forward requires a safe restart'
}
finally {
    $item = Get-Item -LiteralPath $root
    if ($item.Parent.FullName -ieq ([IO.Path]::GetTempPath()).TrimEnd('\') -and
        $item.Name -cmatch '^wincore-checkout-[a-f0-9]{32}$' -and !($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
