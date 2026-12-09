#Requires -Version 5.1
<#
.SYNOPSIS
Validates the dedicated release checkout against official main and optionally fast-forwards it.
.DESCRIPTION
The validation reads the live official main ref and fetches objects only. The checkout is changed exclusively by an
explicit fast-forward. No reset, clean, rebase, force push, origin change or development-worktree update is performed.
#>
[CmdletBinding()]
param(
    [string] $RepositoryDirectory = (Join-Path $PSScriptRoot '..'),
    [string] $Remote = 'https://github.com/rsehenth/WinCore-Manager.git',
    [string] $Branch = 'main',
    [switch] $FastForward
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$officialRemote = 'https://github.com/rsehenth/WinCore-Manager.git'
$acceptedOrigins = if ($Remote -ceq $officialRemote) {
    @($officialRemote, 'https://github.com/rsehenth/WinCore-Manager', 'git@github.com:rsehenth/WinCore-Manager.git')
} else {
    @($Remote)
}
$repository = [IO.Path]::GetFullPath((Resolve-Path -LiteralPath $RepositoryDirectory).Path).TrimEnd('\')

function Invoke-RepositoryGit {
    param([Parameter(Mandatory)] [string[]] $Arguments)
    # Native progress on stderr must not become a terminating error under ErrorActionPreference Stop.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $output = @(& git.exe -C $repository @Arguments 2>$null) }
    finally { $ErrorActionPreference = $previous }
    return [pscustomobject] @{ ExitCode = $LASTEXITCODE; Output = $output }
}

function Assert-RepositoryIdentity {
    $top = Invoke-RepositoryGit -Arguments @('rev-parse', '--show-toplevel')
    if ($top.ExitCode -ne 0 -or $top.Output.Count -ne 1 -or
        [IO.Path]::GetFullPath($top.Output[0]).TrimEnd('\') -ine $repository) {
        throw "Execute o Release Automation na raiz do checkout Git dedicado ($repository)."
    }
    $bare = Invoke-RepositoryGit -Arguments @('rev-parse', '--is-bare-repository')
    if ($bare.ExitCode -ne 0 -or $bare.Output.Count -ne 1 -or $bare.Output[0] -cne 'false') {
        throw 'O checkout dedicado não pode ser um repositório bare.'
    }
    $inside = Invoke-RepositoryGit -Arguments @('rev-parse', '--is-inside-work-tree')
    if ($inside.ExitCode -ne 0 -or $inside.Output.Count -ne 1 -or $inside.Output[0] -cne 'true') {
        throw 'O Release Automation deve ser executado em uma árvore de trabalho Git.'
    }
    $origin = Invoke-RepositoryGit -Arguments @('remote', 'get-url', 'origin')
    if ($origin.ExitCode -ne 0 -or $origin.Output.Count -ne 1) {
        throw 'O checkout dedicado deve ter a origem remota origin.'
    }
    if ($origin.Output[0] -cnotin $acceptedOrigins) {
        throw "A origem remota do checkout deve ser o repositório oficial rsehenth/WinCore-Manager. Origem encontrada: $($origin.Output[0])."
    }
    $branchResult = Invoke-RepositoryGit -Arguments @('symbolic-ref', '--quiet', '--short', 'HEAD')
    if ($branchResult.ExitCode -ne 0 -or $branchResult.Output.Count -ne 1) {
        throw "O checkout dedicado deve estar na branch $Branch; HEAD destacado não é aceito."
    }
    if ($branchResult.Output[0] -cne $Branch) {
        throw "O checkout dedicado está na branch '$($branchResult.Output[0])'; use '$Branch'."
    }
}

function Assert-CleanCheckout {
    $status = Invoke-RepositoryGit -Arguments @('-c', 'core.quotepath=false', 'status', '--porcelain', '--untracked-files=all')
    if ($status.ExitCode -ne 0) {
        throw 'Não foi possível verificar o estado do checkout dedicado.'
    }
    if ($status.Output.Count -gt 0) {
        throw "O checkout dedicado deve estar limpo, incluindo arquivos não rastreados. $($status.Output.Count) arquivo(s) pendente(s). Confirme, remova ou preserve as alterações antes de preparar a release."
    }
}

function Get-CheckoutHead {
    $head = Invoke-RepositoryGit -Arguments @('rev-parse', '--verify', 'HEAD^{commit}')
    if ($head.ExitCode -ne 0 -or $head.Output.Count -ne 1 -or $head.Output[0] -cnotmatch '^[0-9a-f]{40}$') {
        throw 'Não foi possível resolver o commit atual do checkout dedicado.'
    }
    return $head.Output[0]
}

function Get-RemoteHead {
    $ref = "refs/heads/$Branch"
    $remoteResult = Invoke-RepositoryGit -Arguments @('ls-remote', '--exit-code', $Remote, $ref)
    if ($remoteResult.ExitCode -ne 0) {
        throw "Não foi possível consultar $ref no repositório oficial. Verifique a conexão e execute novamente. Nenhum artefato foi preparado."
    }
    $pattern = '^(?<oid>[0-9a-f]{40})\t' + [regex]::Escape($ref) + '\z'
    if ($remoteResult.Output.Count -ne 1 -or $remoteResult.Output[0] -cnotmatch $pattern) {
        throw "A referência oficial $ref não foi encontrada de forma inequívoca."
    }
    return $Matches.oid
}

function Invoke-OfficialFetch([string] $ExpectedCommit) {
    $fetch = Invoke-RepositoryGit -Arguments @('fetch', '--prune', $Remote)
    if ($fetch.ExitCode -ne 0) {
        $available = Invoke-RepositoryGit -Arguments @('cat-file', '-e', "$ExpectedCommit^{commit}")
        if ($available.ExitCode -ne 0) {
            throw "O commit solicitado $ExpectedCommit não está disponível localmente após o fetch. Verifique a conexão e execute novamente. O checkout não foi alterado."
        }
        throw 'Não foi possível buscar o main oficial. Verifique a conexão e execute novamente. O checkout não foi alterado.'
    }
}

function Assert-RemoteCommitAvailable([string] $Commit) {
    $result = Invoke-RepositoryGit -Arguments @('cat-file', '-e', "$Commit^{commit}")
    if ($result.ExitCode -ne 0) {
        throw "O commit solicitado $Commit não está disponível localmente após o fetch. Verifique a conexão e execute novamente."
    }
}

function Test-Ancestor([string] $Ancestor, [string] $Descendant) {
    $result = Invoke-RepositoryGit -Arguments @('merge-base', '--is-ancestor', $Ancestor, $Descendant)
    if ($result.ExitCode -eq 0) { return $true }
    if ($result.ExitCode -eq 1) { return $false }
    throw 'Não foi possível verificar a relação entre o HEAD e o main oficial.'
}

function Get-AutomationHashes {
    $files = [Collections.Generic.List[string]]::new()
    foreach ($file in @(Get-ChildItem -LiteralPath $repository -Filter '*.ps1' -File -ErrorAction SilentlyContinue)) {
        $files.Add($file.Name)
    }
    $toolsDirectory = Join-Path $repository 'tools'
    foreach ($file in @(Get-ChildItem -LiteralPath $toolsDirectory -Filter '*.ps1' -File -ErrorAction SilentlyContinue)) {
        $files.Add("tools\$($file.Name)")
    }
    $hashes = @{}
    foreach ($relative in $files) {
        $path = Join-Path $repository $relative
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            $hashes[$relative] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
        }
    }
    return $hashes
}

function Get-ChangedAutomation([hashtable] $Before, [hashtable] $After) {
    $changed = [Collections.Generic.List[string]]::new()
    foreach ($key in $Before.Keys) {
        if (!$After.ContainsKey($key) -or $After[$key] -cne $Before[$key]) { $changed.Add($key) }
    }
    foreach ($key in $After.Keys) {
        if (!$Before.ContainsKey($key)) { $changed.Add($key) }
    }
    $changed.Sort()
    return $changed.ToArray()
}

Assert-RepositoryIdentity
Assert-CleanCheckout
$head = Get-CheckoutHead
$remoteHead = Get-RemoteHead

if ($head -ceq $remoteHead) {
    return [pscustomobject] @{
        Status = 'Current'; Branch = $Branch; Head = $head; RemoteCommit = $remoteHead
        PreviousHead = $head; Updated = $false; RestartRequired = $false; ChangedScripts = @()
    }
}

# Fetch objects to classify the checkout without changing HEAD, the index or the working tree.
Invoke-OfficialFetch $remoteHead
Assert-RemoteCommitAvailable $remoteHead
if (!(Test-Ancestor $head $remoteHead)) {
    throw "O checkout diverge do main oficial: $head não é ancestral de $remoteHead. Não use reset, clean ou rebase automático. Resolva o checkout dedicado manualmente e execute novamente."
}

if (!$FastForward) {
    return [pscustomobject] @{
        Status = 'Stale'; Branch = $Branch; Head = $head; RemoteCommit = $remoteHead
        PreviousHead = $head; Updated = $false; RestartRequired = $false; ChangedScripts = @()
    }
}

$before = Get-AutomationHashes
$merge = Invoke-RepositoryGit -Arguments @('merge', '--ff-only', $remoteHead)
if ($merge.ExitCode -ne 0) {
    throw "O fast-forward não foi aplicado. O checkout permanece em $head. Nenhum reset, clean ou rebase foi executado."
}
$newHead = Get-CheckoutHead
if ($newHead -cne $remoteHead) {
    throw "O fast-forward não resultou no commit oficial esperado ($remoteHead). O checkout está em $newHead."
}

# Repeat the identity checks on the updated checkout.
Assert-RepositoryIdentity
Assert-CleanCheckout
$after = Get-AutomationHashes
$changed = @(Get-ChangedAutomation $before $after)

return [pscustomobject] @{
    Status = 'Updated'; Branch = $Branch; Head = $newHead; RemoteCommit = $remoteHead
    PreviousHead = $head; Updated = $true; RestartRequired = ($changed.Count -gt 0); ChangedScripts = $changed
}
