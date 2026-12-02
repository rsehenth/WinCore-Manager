<#
.SYNOPSIS
Exercises release tag verification using disposable Git repositories and synthetic objects only.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "wincore-tag-$([guid]::NewGuid().ToString('N'))")).FullName
$local = Join-Path $root 'local'
$remote = Join-Path $root 'remote.git'
$gate = Join-Path $PSScriptRoot 'Assert-ReleaseTag.ps1'
$tag = 'v1.0.0-rc.9999'
$ref = "refs/tags/$tag"
function Invoke-FixtureGit {
    $value = & git.exe @args
    if ($LASTEXITCODE -ne 0) { throw "Synthetic Git command failed: $($args -join ' ')" }
    $value
}
function Assert-Refused([string] $Name, [string] $Destination = $remote, [string] $Pattern = 'remote tag') {
    try { & $gate -RepositoryDirectory $local -Remote $Destination -Tag $tag -Commit $approved }
    catch {
        if ($_.Exception.Message -notmatch $Pattern) { throw }
        Write-Host "PASS $Name"
        return
    }
    throw "Expected refusal: $Name"
}
try {
    $null = Invoke-FixtureGit init --quiet $local
    $empty = Invoke-FixtureGit -C $local write-tree
    $identity = @('-c', 'user.name=Release Tag Fixture', '-c', 'user.email=fixture@example.invalid')
    $approved = Invoke-FixtureGit -C $local @identity commit-tree $empty -m approved
    $other = Invoke-FixtureGit -C $local @identity commit-tree $empty -m divergent -p $approved
    Invoke-FixtureGit -C $local update-ref refs/heads/fixture $other
    Invoke-FixtureGit -C $local update-ref $ref $approved
    $null = Invoke-FixtureGit clone --quiet --bare --no-hardlinks $local $remote
    & $gate -RepositoryDirectory $local -Remote $remote -Tag $tag -Commit $approved
    Write-Host 'PASS matching lightweight tag'

    Invoke-FixtureGit -C $remote update-ref $ref $other
    Assert-Refused 'divergent lightweight tag'
    foreach ($target in @($approved, $other)) {
        $annotation = @("object $target", 'type commit', "tag $tag", 'tagger Test <test@example.invalid> 1735689600 +0000', '', 'synthetic annotation')
        $annotationFile = Join-Path $root 'annotation'
        [IO.File]::WriteAllText($annotationFile, (($annotation -join [char]10) + [char]10), [Text.Encoding]::ASCII)
        $object = Invoke-FixtureGit -C $remote hash-object -t tag -w $annotationFile
        Invoke-FixtureGit -C $remote update-ref $ref $object
        if ($target -eq $approved) {
            & $gate -RepositoryDirectory $local -Remote $remote -Tag $tag -Commit $approved
            Write-Host 'PASS matching annotated tag'
        } else { Assert-Refused 'divergent annotated tag' }
    }

    Invoke-FixtureGit -C $remote update-ref -d $ref
    Assert-Refused 'missing remote tag'
    Assert-Refused 'unavailable remote' -Destination (Join-Path $root 'missing.git') -Pattern 'remote tag|repository'
    Invoke-FixtureGit -C $local update-ref $ref $other
    Assert-Refused 'divergent local tag' -Pattern 'Local tag'
}
finally {
    $item = Get-Item -LiteralPath $root
    if ($item.Parent.FullName -ieq (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\') -and
        $item.Name -cmatch '^wincore-tag-[a-f0-9]{32}$' -and !($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $item.FullName -Recurse -Force
    }
}
